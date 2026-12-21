using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Core.Security.Search;
using VirtoCommerce.Platform.Security;
using VirtoCommerce.Platform.Web.Security.BackgroundJobs;
using Xunit;

namespace VirtoCommerce.Platform.Web.Tests.Security
{
    public class AutoAccountLockoutJobTests
    {
        private static (Mock<IUserSearchService> SearchService, Mock<IUserLockoutService> LockoutService, AutoAccountLockoutJob Job)
            BuildJob(LockoutOptionsExtended options)
        {
            var searchService = new Mock<IUserSearchService>();

            var lockoutService = new Mock<IUserLockoutService>();

            var optionsAccessor = new Mock<IOptions<LockoutOptionsExtended>>();
            optionsAccessor.Setup(x => x.Value).Returns(options);

            var logger = new Mock<ILogger<AutoAccountLockoutJob>>();

            var job = new AutoAccountLockoutJob(searchService.Object, lockoutService.Object, optionsAccessor.Object, logger.Object);
            return (searchService, lockoutService, job);
        }

        private static ApplicationUser User(string id) => new ApplicationUser { Id = id, UserName = "user-" + id };

        private static UserSearchResult PageOf(IEnumerable<ApplicationUser> users)
        {
            var list = users.ToList();
            return new UserSearchResult { Results = list, TotalCount = list.Count };
        }

        [Fact]
        public async Task Process_BatchSizePositive_FetchesOnePageOfThatSize()
        {
            // Arrange
            var (search, lockoutService, job) = BuildJob(new LockoutOptionsExtended { AutoAccountsLockoutJobBatchSize = 5 });

            UserSearchCriteria captured = null;
            search.Setup(s => s.SearchUsersAsync(It.IsAny<UserSearchCriteria>()))
                .Callback<UserSearchCriteria>(c => captured = c)
                .ReturnsAsync(PageOf(Enumerable.Range(1, 5).Select(i => User(i.ToString()))));
            lockoutService.Setup(u => u.LockAsync(It.IsAny<ApplicationUser>()))
                .ReturnsAsync(IdentityResult.Success);

            // Act
            await job.Process(CancellationToken.None);

            // Assert
            Assert.Equal(5, captured.Take);
            Assert.Equal(0, captured.Skip);
            Assert.True(captured.OnlyUnlocked);
            search.Verify(s => s.SearchUsersAsync(It.IsAny<UserSearchCriteria>()), Times.Once);
            lockoutService.Verify(u => u.LockAsync(It.IsAny<ApplicationUser>()), Times.Exactly(5));
        }

        [Fact]
        public async Task Process_BatchSizeZero_PaginatesUntilEmpty()
        {
            // Arrange
            var (search, lockoutService, job) = BuildJob(new LockoutOptionsExtended { AutoAccountsLockoutJobBatchSize = 0 });

            var page1 = Enumerable.Range(1, 100).Select(i => User("p1-" + i)).ToList();
            var page2 = Enumerable.Range(1, 47).Select(i => User("p2-" + i)).ToList();
            var queue = new Queue<UserSearchResult>(new[]
            {
                PageOf(page1),
                PageOf(page2),
                PageOf(Array.Empty<ApplicationUser>()),
            });

            search.Setup(s => s.SearchUsersAsync(It.IsAny<UserSearchCriteria>()))
                .ReturnsAsync(() => queue.Dequeue());
            lockoutService.Setup(u => u.LockAsync(It.IsAny<ApplicationUser>()))
                .ReturnsAsync(IdentityResult.Success);

            // Act
            await job.Process(CancellationToken.None);

            // Assert
            lockoutService.Verify(u => u.LockAsync(It.IsAny<ApplicationUser>()), Times.Exactly(147));
            search.Verify(s => s.SearchUsersAsync(It.IsAny<UserSearchCriteria>()), Times.Exactly(3));
        }

        [Fact]
        public async Task Process_BatchSizeZero_AdvancesSkipPastFailedUsers()
        {
            // Arrange
            var (search, lockoutService, job) = BuildJob(new LockoutOptionsExtended { AutoAccountsLockoutJobBatchSize = 0 });

            var capturedCriterias = new List<UserSearchCriteria>();
            var page1 = new[] { User("ok-1"), User("bad"), User("ok-2") };
            var page2 = new[] { User("ok-3"), User("ok-4") };
            var queue = new Queue<UserSearchResult>(new[]
            {
                PageOf(page1),
                PageOf(page2),
                PageOf(Array.Empty<ApplicationUser>()),
            });

            search.Setup(s => s.SearchUsersAsync(It.IsAny<UserSearchCriteria>()))
                .Callback<UserSearchCriteria>(c => capturedCriterias.Add(new UserSearchCriteria
                {
                    OnlyUnlocked = c.OnlyUnlocked,
                    LoginEndDate = c.LoginEndDate,
                    Skip = c.Skip,
                    Take = c.Take,
                }))
                .ReturnsAsync(() => queue.Dequeue());
            lockoutService.Setup(u => u.LockAsync(It.Is<ApplicationUser>(x => x.Id == "bad")))
                .ThrowsAsync(new InvalidOperationException("boom"));
            lockoutService.Setup(u => u.LockAsync(It.Is<ApplicationUser>(x => x.Id != "bad")))
                .ReturnsAsync(IdentityResult.Success);

            // Act
            await job.Process(CancellationToken.None);

            // Assert
            Assert.Equal(3, capturedCriterias.Count);
            Assert.Equal(0, capturedCriterias[0].Skip);
            Assert.Equal(1, capturedCriterias[1].Skip);
            Assert.Equal(1, capturedCriterias[2].Skip);
        }

        [Fact]
        public async Task Process_SessionsNotTerminated_DoesNotSkipNextUsers()
        {
            // Arrange
            var (search, lockoutService, job) = BuildJob(new LockoutOptionsExtended { AutoAccountsLockoutJobBatchSize = 0 });

            var capturedSkips = new List<int>();
            var queue = new Queue<UserSearchResult>(new[]
            {
                PageOf(new[] { User("ok-1"), User("sessions"), User("ok-2") }),
                PageOf(new[] { User("ok-3") }),
                PageOf(Array.Empty<ApplicationUser>()),
            });

            search.Setup(s => s.SearchUsersAsync(It.IsAny<UserSearchCriteria>()))
                .Callback<UserSearchCriteria>(c => capturedSkips.Add(c.Skip))
                .ReturnsAsync(() => queue.Dequeue());
            lockoutService.Setup(u => u.LockAsync(It.Is<ApplicationUser>(x => x.Id == "sessions")))
                .ReturnsAsync(IdentityResult.Failed(CommonErrorDescriber.SessionsNotTerminated()));
            lockoutService.Setup(u => u.LockAsync(It.Is<ApplicationUser>(x => x.Id != "sessions")))
                .ReturnsAsync(IdentityResult.Success);

            // Act
            await job.Process(CancellationToken.None);

            // Assert
            Assert.Equal(new[] { 0, 0, 0 }, capturedSkips);
        }

        [Fact]
        public async Task Process_PerUserExceptionDoesNotAbortRun()
        {
            // Arrange
            var (search, lockoutService, job) = BuildJob(new LockoutOptionsExtended { AutoAccountsLockoutJobBatchSize = 10 });

            var users = new[] { User("a"), User("b"), User("c") };
            search.Setup(s => s.SearchUsersAsync(It.IsAny<UserSearchCriteria>()))
                .ReturnsAsync(PageOf(users));
            lockoutService.Setup(u => u.LockAsync(It.Is<ApplicationUser>(x => x.Id == "b")))
                .ThrowsAsync(new InvalidOperationException("boom"));
            lockoutService.Setup(u => u.LockAsync(It.Is<ApplicationUser>(x => x.Id != "b")))
                .ReturnsAsync(IdentityResult.Success);

            // Act
            await job.Process(CancellationToken.None);

            // Assert
            lockoutService.Verify(u => u.LockAsync(It.Is<ApplicationUser>(x => x.Id == "a")), Times.Once);
            lockoutService.Verify(u => u.LockAsync(It.Is<ApplicationUser>(x => x.Id == "b")), Times.Once);
            lockoutService.Verify(u => u.LockAsync(It.Is<ApplicationUser>(x => x.Id == "c")), Times.Once);
        }

        [Fact]
        public async Task Process_IdentityResultFailed_DoesNotAbortRun()
        {
            // Arrange
            var (search, lockoutService, job) = BuildJob(new LockoutOptionsExtended { AutoAccountsLockoutJobBatchSize = 10 });

            var users = new[] { User("a"), User("rejected"), User("c") };
            search.Setup(s => s.SearchUsersAsync(It.IsAny<UserSearchCriteria>()))
                .ReturnsAsync(PageOf(users));
            lockoutService.Setup(u => u.LockAsync(It.Is<ApplicationUser>(x => x.Id == "rejected")))
                .ReturnsAsync(IdentityResult.Failed(new IdentityError { Code = "X", Description = "nope" }));
            lockoutService.Setup(u => u.LockAsync(It.Is<ApplicationUser>(x => x.Id != "rejected")))
                .ReturnsAsync(IdentityResult.Success);

            // Act
            await job.Process(CancellationToken.None);

            // Assert
            lockoutService.Verify(u => u.LockAsync(It.IsAny<ApplicationUser>()), Times.Exactly(3));
        }

        [Fact]
        public async Task Process_CancellationRequested_StopsBeforeProcessingNextUser()
        {
            // Arrange
            var (search, lockoutService, job) = BuildJob(new LockoutOptionsExtended { AutoAccountsLockoutJobBatchSize = 10 });

            using var cts = new CancellationTokenSource();

            var users = new[] { User("a"), User("b"), User("c") };
            search.Setup(s => s.SearchUsersAsync(It.IsAny<UserSearchCriteria>()))
                .ReturnsAsync(PageOf(users));
            lockoutService.Setup(u => u.LockAsync(It.IsAny<ApplicationUser>()))
                .Callback(() => cts.Cancel())
                .ReturnsAsync(IdentityResult.Success);

            // Act, Assert
            await Assert.ThrowsAsync<OperationCanceledException>(() => job.Process(cts.Token));
            lockoutService.Verify(u => u.LockAsync(It.IsAny<ApplicationUser>()), Times.Once);
        }
    }
}
