using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.SignalR;
using Moq;
using VirtoCommerce.Platform.Core.PushNotifications;
using VirtoCommerce.Platform.Web.PushNotifications;
using Xunit;

namespace VirtoCommerce.Platform.Web.Tests.PushNotifications
{
    public class PushNotificationManagerTests
    {
        [Fact]
        public async Task SendAsync_BroadcastsOnlyToCreatorGroup()
        {
            var userProxy = new Mock<IClientProxy>();
            var groupProxy = new Mock<IClientProxy>();
            var clients = new Mock<IHubClients>();
            clients.Setup(x => x.User("alice")).Returns(userProxy.Object);
            clients.Setup(x => x.Group(PushNotificationHub.GetCreatorGroupName("alice"))).Returns(groupProxy.Object);

            var hubContext = new Mock<IHubContext<PushNotificationHub>>();
            hubContext.SetupGet(x => x.Clients).Returns(clients.Object);

            var manager = new PushNotificationManager(Mock.Of<IPushNotificationStorage>(), hubContext.Object);
            var notification = new TestPushNotification("alice");

            await manager.SendAsync(notification);

            userProxy.Verify(x => x.SendCoreAsync("Send", It.Is<object[]>(a => ReferenceEquals(a[0], notification)), It.IsAny<CancellationToken>()), Times.Once);
            clients.Verify(x => x.Group(PushNotificationHub.GetCreatorGroupName("alice")), Times.Once);
            clients.Verify(x => x.Groups(It.IsAny<IReadOnlyList<string>>()), Times.Never);
            groupProxy.Verify(x => x.SendCoreAsync("SendSystemEvents", It.Is<object[]>(a => ReferenceEquals(a[0], notification)), It.IsAny<CancellationToken>()), Times.Once);
            clients.VerifyGet(x => x.All, Times.Never);
        }

        [Fact]
        public async Task SendAsync_NoCreator_SendsNothing()
        {
            var hubContext = new Mock<IHubContext<PushNotificationHub>>(MockBehavior.Strict);
            var manager = new PushNotificationManager(Mock.Of<IPushNotificationStorage>(), hubContext.Object);

            await manager.SendAsync(new TestPushNotification(null));

            hubContext.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task SendAsync_HubFails_SavesAndDoesNotThrow()
        {
            // With the Redis backplane, a Redis outage fails the publish; the job that reports must not fail with it
            var failingProxy = new Mock<IClientProxy>();
            failingProxy
                .Setup(x => x.SendCoreAsync(It.IsAny<string>(), It.IsAny<object[]>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new System.TimeoutException("Redis is not reachable"));
            var clients = new Mock<IHubClients>();
            clients.Setup(x => x.User(It.IsAny<string>())).Returns(failingProxy.Object);
            clients.Setup(x => x.Group(It.IsAny<string>())).Returns(failingProxy.Object);
            var hubContext = new Mock<IHubContext<PushNotificationHub>>();
            hubContext.SetupGet(x => x.Clients).Returns(clients.Object);

            var storage = new Mock<IPushNotificationStorage>();
            var manager = new PushNotificationManager(storage.Object, hubContext.Object);
            var notification = new TestPushNotification("alice");

            await manager.SendAsync(notification);
            manager.Send(notification);

            storage.Verify(x => x.SavePushNotificationAsync(notification), Times.Exactly(2));
        }

        private sealed class TestPushNotification(string creator) : PushNotification(creator);
    }
}
