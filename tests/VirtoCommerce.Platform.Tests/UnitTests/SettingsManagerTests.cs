using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MockQueryable.Moq;
using Moq;
using VirtoCommerce.Platform.Core.Caching;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.Domain;
using VirtoCommerce.Platform.Core.Events;
using VirtoCommerce.Platform.Core.Exceptions;
using VirtoCommerce.Platform.Core.Settings;
using VirtoCommerce.Platform.Core.Settings.Events;
using VirtoCommerce.Platform.Data.Model;
using VirtoCommerce.Platform.Data.Repositories;
using VirtoCommerce.Platform.Data.Settings;
using VirtoCommerce.Platform.Tests.Common;
using Xunit;

namespace VirtoCommerce.Platform.Tests.UnitTests
{
    [Trait("Category", "Unit")]
    public class SettingsManagerTests
    {
        // Records the name set passed to each DB load, so a test can assert which names actually hit the DB.
        private readonly List<string[]> _loadCalls = new();
        private readonly Mock<ILogger<SettingsManager>> _loggerMock = new();
        private readonly Mock<IEventPublisher> _eventPublisherMock = new();
        private readonly Mock<IUnitOfWork> _unitOfWorkMock = new();

        [Fact]
        public async Task GetObjectSettingsAsync_PerNameCache_SecondOverlappingRequestLoadsOnlyMissingNames()
        {
            // Arrange
            var sut = CreateManager();
            sut.RegisterSettings([Descriptor("A"), Descriptor("B"), Descriptor("C")]);

            // Act
            var first = (await sut.GetObjectSettingsAsync(["A", "B"])).ToArray();
            var second = (await sut.GetObjectSettingsAsync(["A", "C"])).ToArray();

            // Assert — each request returns exactly its names (set semantics; order not guaranteed)
            Assert.Equal(["A", "B"], first.Select(x => x.Name).OrderBy(x => x));
            Assert.Equal(["A", "C"], second.Select(x => x.Name).OrderBy(x => x));

            // The per-name cache means the second (overlapping) request re-loads ONLY the missing name.
            // With the previous per-name-SET cache key, "A;C" was a distinct key and BOTH A and C reloaded.
            Assert.Equal(2, _loadCalls.Count);
            Assert.Equal(["A", "B"], _loadCalls[0].OrderBy(x => x));
            Assert.Equal(["C"], _loadCalls[1]);
        }

        [Fact]
        public async Task GetObjectSettingsAsync_ReturnsAllRequestedSettings()
        {
            var sut = CreateManager();
            sut.RegisterSettings([Descriptor("A"), Descriptor("B"), Descriptor("C")]);

            var result = (await sut.GetObjectSettingsAsync(["C", "A", "B"])).ToArray();

            // Per-name cache has set semantics (deduped, order not guaranteed) — assert membership, not order.
            Assert.Equal(["A", "B", "C"], result.Select(x => x.Name).OrderBy(x => x));
        }

        [Fact]
        public async Task GetObjectSettingsAsync_RequestedNameCasing_DiffersFromRegistered_ResolvesAndCachesPerName()
        {
            var sut = CreateManager();
            sut.RegisterSettings([Descriptor("Setting-A")]);

            // Request with different casing than the registered/canonical name.
            var first = (await sut.GetObjectSettingsAsync(["setting-a"])).Single();
            Assert.Equal("Setting-A", first.Name); // canonical name from the descriptor, not the request casing

            // A second differently-cased request must hit the same per-name cache entry (no reload).
            var second = (await sut.GetObjectSettingsAsync(["SETTING-A"])).Single();
            Assert.Equal("Setting-A", second.Name);
            Assert.Single(_loadCalls);
        }

        [Fact]
        public async Task GetObjectSettingsAsync_ExpireSetting_InvalidatesPerNameEntry()
        {
            var sut = CreateManager();
            sut.RegisterSettings([Descriptor("A")]);

            var first = (await sut.GetObjectSettingsAsync(["A"])).Single();
            await sut.GetObjectSettingsAsync(["A"]); // warm hit — must not reload
            Assert.Single(_loadCalls);

            // Expiring the setting's own change token is exactly what SaveObjectSettingsAsync does via ClearCache.
            SettingsCacheRegion.ExpireSetting(first);

            await sut.GetObjectSettingsAsync(["A"]);
            Assert.Equal(2, _loadCalls.Count); // per-name entry was invalidated -> reloaded
        }

        [Fact]
        public async Task GetObjectSettingAsync_StoredValueTypeDriftedFromDescriptor_CoercesToDeclaredType()
        {
            // The vcst-qa dashboard outage: descriptor declares Boolean, the persisted row says ShortText.
            // Before the fix this string reached an unguarded (bool) cast and 500'd the whole endpoint.
            var sut = CreateManager(_ => new SettingValueEntity().SetValue(SettingValueType.ShortText, "True"));
            sut.RegisterSettings([BooleanDescriptor("Order.DashboardStatistics.Enable")]);

            var setting = await sut.GetObjectSettingAsync("Order.DashboardStatistics.Enable");

            Assert.IsType<bool>(setting.Value);
            Assert.Equal(true, setting.Value);
        }

        [Fact]
        public async Task GetObjectSettingAsync_StoredValueUnconvertible_FallsBackToDescriptorDefault()
        {
            var sut = CreateManager(_ => new SettingValueEntity().SetValue(SettingValueType.ShortText, "yes"));
            sut.RegisterSettings([BooleanDescriptor("A")]);

            var setting = await sut.GetObjectSettingAsync("A");

            Assert.Equal(true, setting.Value); // the descriptor's DefaultValue, not an exception
        }

        [Fact]
        public async Task GetObjectSettingAsync_ValueTypeDrift_LogsSingleWarningPerCacheLoad()
        {
            var sut = CreateManager(_ => new SettingValueEntity().SetValue(SettingValueType.ShortText, "True"));
            sut.RegisterSettings([BooleanDescriptor("A")]);

            await sut.GetObjectSettingAsync("A");
            await sut.GetObjectSettingAsync("A"); // cache hit — must not re-warn
            await sut.GetObjectSettingAsync("A");

            Assert.Single(_loadCalls);
            Assert.Equal(1, WarningCount());
        }

        [Fact]
        public async Task GetObjectSettingAsync_StoredValueTypeMatchesDescriptor_LogsNoWarning()
        {
            var sut = CreateManager(); // default factory stores ShortText, matching the ShortText descriptor
            sut.RegisterSettings([Descriptor("A")]);

            var setting = await sut.GetObjectSettingAsync("A");

            Assert.Equal("val-A", setting.Value);
            Assert.Equal(0, WarningCount());
        }

        [Theory]
        [InlineData("True", true)]
        [InlineData("1", true)]
        [InlineData("0", false)]
        public async Task GetObjectSettingAsync_FixedSettingConfiguredAsText_ConvertsToDeclaredType(string configured, bool expected)
        {
            // Fixed settings come from appsettings.json, so a boolean arrives as text — including "1"/"0",
            // which Convert.ToBoolean rejects.
            var sut = CreateManager(fixedSettings: [FixedSetting("A", SettingValueType.Boolean, configured, defaultValue: false)]);

            var setting = await sut.GetObjectSettingAsync("A");

            Assert.IsType<bool>(setting.Value);
            Assert.Equal(expected, setting.Value);
        }

        [Fact]
        public async Task GetObjectSettingAsync_FixedSettingValueUnconvertible_FallsBackToConvertedDefault()
        {
            // The default is configured as text too, so it must be converted before it can serve as the fallback —
            // otherwise Value ends up holding the raw string.
            var sut = CreateManager(fixedSettings: [FixedSetting("A", SettingValueType.Boolean, "yes", defaultValue: "true")]);

            var setting = await sut.GetObjectSettingAsync("A");

            Assert.IsType<bool>(setting.Value);
            Assert.Equal(true, setting.Value);
            Assert.Equal(true, setting.DefaultValue);
            Assert.Equal(1, WarningCount());
        }

        [Fact]
        public async Task GetObjectSettingAsync_FixedSettingWithoutValue_KeepsEmptyValueSemantics()
        {
            // Long-standing behaviour: a missing fixed value materializes as the declared type's empty value.
            var sut = CreateManager(fixedSettings: [FixedSetting("A", SettingValueType.Boolean, value: null, defaultValue: null)]);

            var setting = await sut.GetObjectSettingAsync("A");

            Assert.Equal(false, setting.Value);
            Assert.Equal(0, WarningCount());
        }

        [Fact]
        public async Task SaveObjectSettingsAsync_PerObjectSetting_ReadsOnlyThatObjectsRows()
        {
            List<SettingEntity> rows = [Row("A", "User", "u2", "old-2"), Row("A", "User", "u1", "old-1")];
            var (sut, added, scopes) = CreateSavingManager(rows);

            await sut.SaveObjectSettingsAsync([Entry("A", "User", "u1", "new-1")]);

            // by name alone, the save would load every user's row for "A"
            Assert.Equal([("User", "u1")], scopes);
            Assert.Equal("new-1", rows[1].SettingValues.Single().GetValue());
            Assert.Equal("old-2", rows[0].SettingValues.Single().GetValue());
            Assert.Empty(added);
        }

        [Fact]
        public async Task SaveObjectSettingsAsync_ObjectWithoutRow_AddsOneAndLeavesOthersAlone()
        {
            List<SettingEntity> rows = [Row("A", "User", "u1", "old-1")];
            var (sut, added, _) = CreateSavingManager(rows);

            await sut.SaveObjectSettingsAsync([Entry("A", "User", "u3", "new-3")]);

            var row = Assert.Single(added);
            Assert.Equal("u3", row.ObjectId);
            Assert.Equal("new-3", row.SettingValues.Single().GetValue());
            Assert.Equal("old-1", rows[0].SettingValues.Single().GetValue());
        }

        [Fact]
        public async Task SaveObjectSettingsAsync_GlobalSetting_UpdatesTheGlobalRow()
        {
            List<SettingEntity> rows = [Row("A", null, null, "old-global"), Row("A", "User", "u1", "old-1")];
            var (sut, added, scopes) = CreateSavingManager(rows);

            await sut.SaveObjectSettingsAsync([Entry("A", null, null, "new-global")]);

            Assert.Equal([(null, null)], scopes);
            Assert.Equal("new-global", rows[0].SettingValues.Single().GetValue());
            Assert.Equal("old-1", rows[1].SettingValues.Single().GetValue());
            Assert.Empty(added);
        }

        [Fact]
        public async Task SaveObjectSettingsAsync_SecureStringWithMaskedValue_KeepsStoredValue()
        {
            List<SettingEntity> rows = [Row("Secret", "Store", "s1", "real-secret")];
            var (sut, added, _) = CreateSavingManager(rows, SecureDescriptor("Secret"));

            await sut.SaveObjectSettingsAsync([SecureEntry("Secret", "Store", "s1", SecureSettingValues.Mask)]);

            Assert.Equal("real-secret", rows[0].SettingValues.Single().GetValue());
            Assert.Empty(added);
        }

        [Fact]
        public async Task SaveObjectSettingsAsync_SecureStringWithMaskedValue_DoesNotCreateRow()
        {
            List<SettingEntity> rows = [];
            var (sut, added, _) = CreateSavingManager(rows, SecureDescriptor("Secret"));

            await sut.SaveObjectSettingsAsync([SecureEntry("Secret", "Store", "s1", SecureSettingValues.Mask)]);

            Assert.Empty(added);
        }

        [Fact]
        public async Task SaveObjectSettingsAsync_SecureStringTypeSentAsShortText_StillKeepsStoredValue()
        {
            // the registered descriptor decides, not the value type the caller sends
            List<SettingEntity> rows = [Row("Secret", "Store", "s1", "real-secret")];
            var (sut, _, _) = CreateSavingManager(rows, SecureDescriptor("Secret"));

            var entry = SecureEntry("Secret", "Store", "s1", SecureSettingValues.Mask);
            entry.ValueType = SettingValueType.ShortText;
            await sut.SaveObjectSettingsAsync([entry]);

            Assert.Equal("real-secret", rows[0].SettingValues.Single().GetValue());
        }

        [Fact]
        public async Task SaveObjectSettingsAsync_SecureStringWithNewValue_SavesIt()
        {
            List<SettingEntity> rows = [Row("Secret", "Store", "s1", "real-secret")];
            var (sut, _, _) = CreateSavingManager(rows, SecureDescriptor("Secret"));

            await sut.SaveObjectSettingsAsync([SecureEntry("Secret", "Store", "s1", "new-secret")]);

            Assert.Equal("new-secret", rows[0].SettingValues.Single().GetValue());
        }

        [Fact]
        public async Task SaveObjectSettingsAsync_SecureStringCleared_RemovesStoredValue()
        {
            List<SettingEntity> rows = [Row("Secret", "Store", "s1", "real-secret")];
            var (sut, _, _) = CreateSavingManager(rows, SecureDescriptor("Secret"));

            await sut.SaveObjectSettingsAsync([SecureEntry("Secret", "Store", "s1", string.Empty)]);

            Assert.True(string.IsNullOrEmpty(rows[0].SettingValues.SingleOrDefault()?.GetValue() as string));
        }

        [Fact]
        public async Task SaveObjectSettingsAsync_NotSecureSettingWithMaskText_SavesIt()
        {
            List<SettingEntity> rows = [Row("A", null, null, "old")];
            var (sut, _, _) = CreateSavingManager(rows);

            await sut.SaveObjectSettingsAsync([Entry("A", null, null, SecureSettingValues.Mask)]);

            Assert.Equal(SecureSettingValues.Mask, rows[0].SettingValues.Single().GetValue());
        }

        [Fact]
        public async Task SaveObjectSettingsAsync_PublishesChangingEvent_WithOldAndNewValues_BeforeTheCommit()
        {
            var (sut, _, _) = CreateSavingManager([Row("A", null, null, "old")]);
            ObjectSettingChangingEvent published = null;
            _eventPublisherMock
                .Setup(x => x.Publish(It.IsAny<ObjectSettingChangingEvent>(), It.IsAny<CancellationToken>()))
                .Callback((ObjectSettingChangingEvent message, CancellationToken _) =>
                {
                    published = message;
                    _unitOfWorkMock.Verify(x => x.CommitAsync(), Times.Never);
                })
                .Returns(Task.CompletedTask);

            await sut.SaveObjectSettingsAsync([Entry("A", null, null, "new")]);

            var change = Assert.Single(published.ChangedEntries);
            Assert.Equal("old", change.OldEntry.Value);
            Assert.Equal("new", change.NewEntry.Value);
            _unitOfWorkMock.Verify(x => x.CommitAsync(), Times.Once);
        }

        [Fact]
        public async Task SaveObjectSettingsAsync_WhenAChangingHandlerThrows_NothingIsCommitted()
        {
            var (sut, _, _) = CreateSavingManager([Row("A", null, null, "old")]);
            RefuseChanges();

            var exception = await Assert.ThrowsAsync<PlatformException>(() => sut.SaveObjectSettingsAsync([Entry("A", null, null, "new")]));

            Assert.Equal("refused", exception.Message);
            _unitOfWorkMock.Verify(x => x.CommitAsync(), Times.Never);
            _eventPublisherMock.Verify(x => x.Publish(It.IsAny<ObjectSettingChangedEvent>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task RemoveObjectSettingsAsync_WhenAChangingHandlerThrows_NothingIsCommitted()
        {
            var (sut, _, _) = CreateSavingManager([Row("A", null, null, "old")]);
            RefuseChanges();

            await Assert.ThrowsAsync<PlatformException>(() => sut.RemoveObjectSettingsAsync([Entry("A", null, null, null)]));

            _unitOfWorkMock.Verify(x => x.CommitAsync(), Times.Never);
        }

        [Fact]
        public async Task RemoveObjectSettingsAsync_PublishesTheStoredValue_BeforeAndAfterTheCommit()
        {
            var (sut, _, _) = CreateSavingManager([Row("A", "Store", "s1", "stored")]);
            var published = new List<GenericChangedEntryEvent<ObjectSettingEntry>>();
            _eventPublisherMock.Setup(x => x.Publish(It.IsAny<ObjectSettingChangingEvent>(), It.IsAny<CancellationToken>()))
                .Callback((ObjectSettingChangingEvent message, CancellationToken _) => published.Add(message)).Returns(Task.CompletedTask);
            _eventPublisherMock.Setup(x => x.Publish(It.IsAny<ObjectSettingChangedEvent>(), It.IsAny<CancellationToken>()))
                .Callback((ObjectSettingChangedEvent message, CancellationToken _) => published.Add(message)).Returns(Task.CompletedTask);

            await sut.RemoveObjectSettingsAsync([Entry("A", "Store", "s1", null)]);

            Assert.Equal(2, published.Count);
            Assert.All(published, message =>
            {
                var change = Assert.Single(message.ChangedEntries);
                Assert.Equal(EntryState.Deleted, change.EntryState);
                Assert.Equal("stored", change.NewEntry.Value);
                Assert.Equal("s1", change.NewEntry.ObjectId);
            });
        }

        [Fact]
        public async Task ReplaceObjectSettingsAsync_PublishesOneChange_AndCommitsOnce()
        {
            var (sut, _, _) = CreateSavingManager([Row("A", null, null, "old"), Row("B", null, null, "removed")], Descriptor("B"));
            var published = new List<ObjectSettingChangingEvent>();
            _eventPublisherMock.Setup(x => x.Publish(It.IsAny<ObjectSettingChangingEvent>(), It.IsAny<CancellationToken>()))
                .Callback((ObjectSettingChangingEvent message, CancellationToken _) => published.Add(message)).Returns(Task.CompletedTask);

            await sut.ReplaceObjectSettingsAsync([Entry("A", null, null, "new")], [Entry("B", null, null, null)]);

            var states = Assert.Single(published).ChangedEntries.ToDictionary(x => x.NewEntry.Name, x => x.EntryState);
            Assert.Equal(EntryState.Modified, states["A"]);
            Assert.Equal(EntryState.Deleted, states["B"]);
            _unitOfWorkMock.Verify(x => x.CommitAsync(), Times.Once);
        }

        [Fact]
        public async Task ReplaceObjectSettingsAsync_WhenAChangingHandlerThrows_NothingIsCommitted()
        {
            var (sut, _, _) = CreateSavingManager([Row("A", null, null, "old"), Row("B", null, null, "removed")], Descriptor("B"));
            RefuseChanges();

            await Assert.ThrowsAsync<PlatformException>(() => sut.ReplaceObjectSettingsAsync([Entry("A", null, null, "new")], [Entry("B", null, null, null)]));

            _unitOfWorkMock.Verify(x => x.CommitAsync(), Times.Never);
        }

        [Fact]
        public async Task CheckObjectSettingsAsync_PublishesTheChange_AndSavesNothing()
        {
            var (sut, _, _) = CreateSavingManager([Row("A", null, null, "old")]);
            ObjectSettingChangingEvent published = null;
            _eventPublisherMock
                .Setup(x => x.Publish(It.IsAny<ObjectSettingChangingEvent>(), It.IsAny<CancellationToken>()))
                .Callback((ObjectSettingChangingEvent message, CancellationToken _) => published = message)
                .Returns(Task.CompletedTask);

            await sut.CheckObjectSettingsAsync([Entry("A", null, null, "new")]);

            var change = Assert.Single(published.ChangedEntries);
            Assert.Equal("old", change.OldEntry.Value);
            Assert.Equal("new", change.NewEntry.Value);
            _unitOfWorkMock.Verify(x => x.CommitAsync(), Times.Never);
            _eventPublisherMock.Verify(x => x.Publish(It.IsAny<ObjectSettingChangedEvent>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task DeepCheckSettingsAsync_WhenAChangingHandlerThrows_ThrowsTheRefusal()
        {
            var (sut, _, _) = CreateSavingManager([]);
            RefuseChanges();
            var owner = new Mock<IHasSettings>();
            owner.Setup(x => x.TypeName).Returns("Store");
            owner.Setup(x => x.Id).Returns("s1");
            owner.Setup(x => x.Settings).Returns([Entry("A", null, null, "new")]);

            var exception = await Assert.ThrowsAsync<PlatformException>(() => sut.DeepCheckSettingsAsync([owner.Object]));

            Assert.Equal("refused", exception.Message);
            _unitOfWorkMock.Verify(x => x.CommitAsync(), Times.Never);
        }

        private void RefuseChanges()
        {
            _eventPublisherMock
                .Setup(x => x.Publish(It.IsAny<ObjectSettingChangingEvent>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new PlatformException("refused"));
        }

        // a manager over a fixed set of setting rows; returns the rows it adds and the (ObjectType, ObjectId) scopes it read
        private (SettingsManager, List<SettingEntity>, List<(string, string)>) CreateSavingManager(List<SettingEntity> rows, params SettingDescriptor[] extraDescriptors)
        {
            var added = new List<SettingEntity>();
            var scopes = new List<(string, string)>();
            var repositoryMock = new Mock<IPlatformRepository>();
            repositoryMock
                .Setup(x => x.GetObjectSettingsByNamesAsync(It.IsAny<string[]>(), It.IsAny<string>(), It.IsAny<string>()))
                .Returns((string[] names, string objectType, string objectId) =>
                {
                    scopes.Add((objectType, objectId));
                    return Task.FromResult(rows.Where(x => names.Contains(x.Name) && x.ObjectType == objectType && x.ObjectId == objectId).ToArray());
                });
            repositoryMock.Setup(x => x.UnitOfWork).Returns(_unitOfWorkMock.Object);
            repositoryMock.Setup(x => x.Settings).Returns(rows.BuildMockDbSet().Object);
            repositoryMock.Setup(x => x.Add(It.IsAny<SettingEntity>())).Callback<SettingEntity>(added.Add);

            var sut = NewManager(repositoryMock);
            sut.RegisterSettings([Descriptor("A"), .. extraDescriptors]);
            return (sut, added, scopes);
        }

        private static SettingEntity Row(string name, string objectType, string objectId, string value)
        {
            return new SettingEntity
            {
                Id = Guid.NewGuid().ToString(),
                Name = name,
                ObjectType = objectType,
                ObjectId = objectId,
                SettingValues = [new SettingValueEntity().SetValue(SettingValueType.ShortText, value)],
            };
        }

        private static ObjectSettingEntry Entry(string name, string objectType, string objectId, string value)
        {
            return new ObjectSettingEntry(Descriptor(name)) { ObjectType = objectType, ObjectId = objectId, Value = value };
        }

        private SettingsManager CreateManager(Func<string, SettingValueEntity> valueFactory = null, ObjectSettingEntry[] fixedSettings = null)
        {
            valueFactory ??= name => new SettingValueEntity().SetValue(SettingValueType.ShortText, $"val-{name}");

            var repositoryMock = new Mock<IPlatformRepository>();
            repositoryMock
                .Setup(x => x.GetObjectSettingsByNamesAsync(It.IsAny<string[]>(), It.IsAny<string>(), It.IsAny<string>()))
                .Returns((string[] names, string objectType, string objectId) =>
                {
                    _loadCalls.Add(names);
                    var rows = names.Select(name => new SettingEntity
                    {
                        Name = name,
                        ObjectType = objectType,
                        ObjectId = objectId,
                        SettingValues = [valueFactory(name)],
                    }).ToArray();

                    return Task.FromResult(rows);
                });

            return NewManager(repositoryMock, fixedSettings);
        }

        private SettingsManager NewManager(Mock<IPlatformRepository> repositoryMock, ObjectSettingEntry[] fixedSettings = null)
        {
            var overrideProvider = new Mock<ISettingsOverrideProvider>(); // no overrides (TryGet* default to false)

            return new SettingsManager(
                () => repositoryMock.Object,
                MemoryCacheMockHelper.GetPlatformMemoryCache(),
                _eventPublisherMock.Object,
                Options.Create(new FixedSettings { Settings = fixedSettings ?? [] }),
                overrideProvider.Object,
                _loggerMock.Object);
        }

        private static SettingDescriptor Descriptor(string name)
        {
            return new SettingDescriptor { Name = name, ValueType = SettingValueType.ShortText };
        }

        private static SettingDescriptor SecureDescriptor(string name)
        {
            return new SettingDescriptor { Name = name, ValueType = SettingValueType.SecureString };
        }

        private static ObjectSettingEntry SecureEntry(string name, string objectType, string objectId, string value)
        {
            return new ObjectSettingEntry(SecureDescriptor(name)) { ObjectType = objectType, ObjectId = objectId, Value = value };
        }

        private static SettingDescriptor BooleanDescriptor(string name)
        {
            return new SettingDescriptor { Name = name, ValueType = SettingValueType.Boolean, DefaultValue = true };
        }

        private static ObjectSettingEntry FixedSetting(string name, SettingValueType valueType, object value, object defaultValue)
        {
            return new ObjectSettingEntry { Name = name, ValueType = valueType, Value = value, DefaultValue = defaultValue };
        }

        private int WarningCount()
        {
            return _loggerMock.Invocations.Count(x => x.Method.Name == nameof(ILogger.Log) && (LogLevel)x.Arguments[0] == LogLevel.Warning);
        }
    }
}
