using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using StackExchange.Redis;
using VirtoCommerce.Platform.Core.PushNotifications;
using VirtoCommerce.Platform.Data.PushNotifications;
using Xunit;

namespace VirtoCommerce.Platform.Tests.PushNotifications;

/// <summary>
/// Runs <see cref="RedisPushNotificationStorage"/> against a real Redis: the storage rules shared with the in-memory storage, and what only Redis does.
/// Each storage has its own connection, as separate platform instances would.
/// Redis: <c>VC_TEST_REDIS_CONNECTION_STRING</c>, default <c>127.0.0.1:6379,ssl=False</c>. Tests are skipped when Redis is not reachable.
/// Every test uses its own key prefix and deletes its keys.
/// </summary>
[Trait("Category", "IntegrationTest")]
public sealed class RedisPushNotificationStorageIntegrationTests : PushNotificationStorageContractTests, IAsyncLifetime
{
    private static readonly string ConnectionString =
        Environment.GetEnvironmentVariable("VC_TEST_REDIS_CONNECTION_STRING") ?? "127.0.0.1:6379,ssl=False";

    private readonly string _channelName = $"PushNotificationTests-{Guid.NewGuid():N}";
    private readonly List<ConnectionMultiplexer> _connections = [];

    public async ValueTask InitializeAsync()
    {
        var options = ConfigurationOptions.Parse(ConnectionString);
        options.AbortOnConnectFail = false;
        options.ConnectTimeout = 2000;

        var connection = await ConnectionMultiplexer.ConnectAsync(options);
        _connections.Add(connection);
        Assert.SkipUnless(connection.IsConnected, $"Redis is not reachable at '{ConnectionString}'. Set VC_TEST_REDIS_CONNECTION_STRING to run these tests.");
    }

    public async ValueTask DisposeAsync()
    {
        var connection = _connections[0];
        if (connection.IsConnected)
        {
            var db = connection.GetDatabase();
            foreach (var server in connection.GetServers())
            {
                foreach (var key in server.Keys(db.Database, $"{_channelName}:*"))
                {
                    await db.KeyDeleteAsync(key);
                }
            }
        }

        foreach (var item in _connections)
        {
            await item.DisposeAsync();
        }
    }

    protected override IPushNotificationStorage CreateStorage(int maxPerUser = 20, TimeSpan? retention = null)
    {
        var connection = ConnectionMultiplexer.Connect(ConnectionString);
        _connections.Add(connection);

        var options = new PushNotificationOptions
        {
            MaxNotificationsPerUser = maxPerUser,
            RetentionPeriod = retention ?? TimeSpan.FromHours(24),
            RedisBackplane = new PushNotificationRedisOptions { ChannelName = _channelName },
        };

        return new RedisPushNotificationStorage(connection, Options.Create(options), NullLogger<RedisPushNotificationStorage>.Instance, Clock);
    }

    [Fact]
    public async Task Notification_SavedOnOneInstance_IsSeenOnAnotherAndAfterRestart()
    {
        var notification = new StorageTestNotification("admin", "Indexation") { ProcessedCount = 7 };

        await CreateStorage().SavePushNotificationAsync(notification);

        var found = Search(CreateStorage(), "admin").NotifyEvents.Should().ContainSingle().Subject;
        found.Should().BeOfType<StorageTestNotification>().Which.Should().BeEquivalentTo(notification, x => x.Excluding(n => n.Created));
        found.Created.Should().BeCloseTo(notification.Created, TimeSpan.FromMilliseconds(1));
    }

    [Fact]
    public async Task Save_TrimsTheHashAndSetsKeyLifetime()
    {
        var storage = CreateStorage(maxPerUser: 3);
        await storage.SavePushNotificationAsync(new StorageTestNotification("admin", "old"));
        Clock.Advance(TimeSpan.FromHours(25));
        for (var i = 0; i < 5; i++)
        {
            Clock.Advance(TimeSpan.FromSeconds(1));
            await storage.SavePushNotificationAsync(new StorageTestNotification("admin", $"n{i}"));
        }

        (await Database.SortedSetLengthAsync(Key("admin", "index"))).Should().Be(3);
        (await Database.HashLengthAsync(Key("admin", "data"))).Should().Be(3, "removed notifications are deleted from the hash too");
        (await Database.KeyTimeToLiveAsync(Key("admin", "index"))).Should().BeCloseTo(TimeSpan.FromHours(24), TimeSpan.FromMinutes(1));
        (await Database.KeyTimeToLiveAsync(Key("admin", "data"))).Should().BeCloseTo(TimeSpan.FromHours(24), TimeSpan.FromMinutes(1));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task Notification_WithoutCreator_KeepsBothKeysUnderOneHashTag(string creator)
    {
        var storage = CreateStorage();
        await storage.SavePushNotificationAsync(new StorageTestNotification(creator, "system"));

        Search(storage, creator).NotifyEvents.Select(x => x.Title).Should().Equal("system");
        (await Database.KeyExistsAsync(Key("(none)", "index"))).Should().BeTrue();
        (await Database.KeyExistsAsync(Key("(none)", "data"))).Should().BeTrue();
    }

    [Fact]
    public async Task Search_SkipsEntriesThatCannotBeRead()
    {
        var storage = CreateStorage();
        await storage.SavePushNotificationAsync(new StorageTestNotification("admin", "good"));
        await Database.SortedSetAddAsync(Key("admin", "index"), "bad", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        await Database.HashSetAsync(Key("admin", "data"), "bad", """{"Type":"System.Uri","Assembly":"System.Private.Uri","Notification":"{}"}""");

        Search(storage, "admin").NotifyEvents.Select(x => x.Title).Should().Equal("good");
    }

    [Fact]
    public async Task Save_RetentionTurnedOff_RemovesTheLifetimeOfExistingKeys()
    {
        await CreateStorage(retention: TimeSpan.FromHours(24)).SavePushNotificationAsync(new StorageTestNotification("admin", "before"));
        (await Database.KeyTimeToLiveAsync(Key("admin", "index"))).Should().NotBeNull();

        await CreateStorage(retention: TimeSpan.Zero).SavePushNotificationAsync(new StorageTestNotification("admin", "after"));

        (await Database.KeyTimeToLiveAsync(Key("admin", "index"))).Should().BeNull("the old deadline must not drop the history");
        (await Database.KeyTimeToLiveAsync(Key("admin", "data"))).Should().BeNull();
    }

    [Fact]
    public async Task ManyNotifications_AreReadAndTrimmedBeyondTheLuaUnpackLimit()
    {
        // Lua's unpack() fails above about 8,000 values; fill the keys directly, then read and trim them through the scripts
        const int count = 9_000;
        var now = Clock.GetUtcNow().ToUnixTimeMilliseconds();
        var value = PushNotificationJsonSerializer.Serialize(new StorageTestNotification("admin", "bulk"));
        await Database.SortedSetAddAsync(Key("admin", "index"), Enumerable.Range(0, count).Select(i => new SortedSetEntry($"id{i}", now - count + i)).ToArray());
        await Database.HashSetAsync(Key("admin", "data"), Enumerable.Range(0, count).Select(i => new HashEntry($"id{i}", value)).ToArray());

        var all = await CreateStorage(maxPerUser: 0).SearchPushNotificationsAsync("admin", new PushNotificationSearchCriteria { Take = 1 }, TestContext.Current.CancellationToken);
        all.TotalCount.Should().Be(count);

        await CreateStorage(maxPerUser: 10).SavePushNotificationAsync(new StorageTestNotification("admin", "trim"));

        (await Database.SortedSetLengthAsync(Key("admin", "index"))).Should().Be(10);
        (await Database.HashLengthAsync(Key("admin", "data"))).Should().Be(10);
    }

    private IDatabase Database => _connections[0].GetDatabase();

    private RedisKey Key(string creator, string suffix) => $"{_channelName}:PushNotifications:{{{creator}}}:{suffix}";
}
