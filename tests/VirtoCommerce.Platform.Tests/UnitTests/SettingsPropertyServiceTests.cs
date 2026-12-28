using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using Newtonsoft.Json;
using VirtoCommerce.Platform.Core.Settings;
using VirtoCommerce.Platform.Data.Settings;
using VirtoCommerce.Platform.Web.Model;
using Xunit;

namespace VirtoCommerce.Platform.Tests.UnitTests
{
    /// <summary>
    /// Pin behaviour of the optional <c>moduleId</c> filter on
    /// <see cref="SettingsPropertyService.GetValuesAsync"/>.
    ///
    /// Why this matters: the <c>useModuleSettings</c> composable in
    /// frontend modules (e.g. vc-module-system-operations) used to do
    /// a paired <c>/schema?moduleId=…</c> + <c>/values</c> round-trip
    /// and filter the values blob client-side to just settings owned
    /// by the requesting module. Adding the same <c>moduleId</c> filter
    /// to <c>/values</c> lets the composable drop the schema fetch
    /// entirely (one round-trip instead of two), so this test ensures
    /// both that the filter narrows correctly and that null/empty
    /// keeps the legacy "everything in scope" behaviour the existing
    /// admin Settings UI relies on.
    /// </summary>
    public class SettingsPropertyServiceTests
    {
        private const string ModuleA = "VirtoCommerce.ModuleA";
        private const string ModuleB = "VirtoCommerce.ModuleB";

        [Fact]
        public async Task GetValuesAsync_FilteredByModuleId_OnlyReturnsThatModulesSettings()
        {
            // Arrange: two modules contribute settings; the service must
            // only return ModuleA's values when filtered by moduleId.
            var descriptors = new[]
            {
                NewDescriptor("VirtoCommerce.ModuleA.Foo", ModuleA, defaultValue: 1),
                NewDescriptor("VirtoCommerce.ModuleA.Bar", ModuleA, defaultValue: "x"),
                NewDescriptor("VirtoCommerce.ModuleB.Baz", ModuleB, defaultValue: true),
            };

            var service = NewService(descriptors);

            // Act
            var result = await service.GetValuesAsync(moduleId: ModuleA);

            // Assert: ModuleA only, defaults filled in (modifiedOnly=false).
            result.Keys.Should().BeEquivalentTo(
                "VirtoCommerce.ModuleA.Foo",
                "VirtoCommerce.ModuleA.Bar");
            result["VirtoCommerce.ModuleA.Foo"].Should().Be(1);
            result["VirtoCommerce.ModuleA.Bar"].Should().Be("x");
        }

        [Fact]
        public async Task SaveValuesAsync_ReplaceAll_SavesAndResetsInOneCall()
        {
            var manager = new Mock<ISettingsManager>();
            var descriptors = new[] { NewDescriptor("Kept", ModuleA, defaultValue: "x"), NewDescriptor("Omitted", ModuleA, defaultValue: "x") };
            manager.Setup(x => x.AllRegisteredSettings).Returns(descriptors);
            manager.Setup(x => x.GetSettingTypeAssignments()).Returns(new Dictionary<string, string[]>());
            manager
                .Setup(x => x.GetObjectSettingsAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<string>(), It.IsAny<string>()))
                .ReturnsAsync(() => descriptors.Select(x => new ObjectSettingEntry(x) { Value = "stored" }).ToList());

            await new SettingsPropertyService(manager.Object, Mock.Of<ISettingsOverrideProvider>())
                .SaveValuesAsync(new Dictionary<string, object> { ["Kept"] = "new" }, replaceAll: true);

            manager.Verify(x => x.ReplaceObjectSettingsAsync(
                It.Is<IEnumerable<ObjectSettingEntry>>(s => s.Single().Name == "Kept" && (string)s.Single().Value == "new"),
                It.Is<IEnumerable<ObjectSettingEntry>>(s => s.Single().Name == "Omitted")), Times.Once);
            manager.Verify(x => x.SaveObjectSettingsAsync(It.IsAny<IEnumerable<ObjectSettingEntry>>()), Times.Never);
            manager.Verify(x => x.RemoveObjectSettingsAsync(It.IsAny<IEnumerable<ObjectSettingEntry>>()), Times.Never);
        }

        [Fact]
        public async Task GetValuesAsync_NullModuleId_ReturnsAllAsBefore()
        {
            // Regression guard: existing callers (admin Settings UI,
            // SettingsManager.SaveValuesAsync's replaceAll diff) pass no
            // moduleId and rely on the full-scope listing. Adding the
            // optional parameter must not change that.
            var descriptors = new[]
            {
                NewDescriptor("VirtoCommerce.ModuleA.Foo", ModuleA, defaultValue: 1),
                NewDescriptor("VirtoCommerce.ModuleB.Baz", ModuleB, defaultValue: true),
            };

            var service = NewService(descriptors);

            var result = await service.GetValuesAsync();

            result.Keys.Should().BeEquivalentTo(
                "VirtoCommerce.ModuleA.Foo",
                "VirtoCommerce.ModuleB.Baz");
        }

        [Fact]
        public async Task GetValuesAsync_EmptyModuleId_ReturnsAllAsBefore()
        {
            // An empty string from a query-param shortcut should behave
            // identically to null — i.e. "no filter", not "match the empty
            // string moduleId" which would return nothing.
            var descriptors = new[]
            {
                NewDescriptor("VirtoCommerce.ModuleA.Foo", ModuleA, defaultValue: 1),
                NewDescriptor("VirtoCommerce.ModuleB.Baz", ModuleB, defaultValue: true),
            };

            var service = NewService(descriptors);

            var result = await service.GetValuesAsync(moduleId: string.Empty);

            result.Should().HaveCount(2);
        }

        [Fact]
        public async Task GetValuesAsync_FilteredByModuleId_UnknownModule_ReturnsEmpty()
        {
            // A moduleId that doesn't match any registered descriptor must
            // return an empty dictionary, not throw and not fall back to
            // "everything". The composable treats an empty result as "this
            // module has no settings yet" — which is the correct UX.
            var descriptors = new[]
            {
                NewDescriptor("VirtoCommerce.ModuleA.Foo", ModuleA, defaultValue: 1),
            };

            var service = NewService(descriptors);

            var result = await service.GetValuesAsync(moduleId: "VirtoCommerce.DoesNotExist");

            result.Should().BeEmpty();
        }

        [Fact]
        public async Task GetValuesAsync_DictionarySetting_ReturnsAllowedValuesArray()
        {
            var descriptors = new[]
            {
                NewDictionaryDescriptor("VirtoCommerce.ModuleA.Roles", ModuleA, "role-a", "role-b"),
            };

            var service = NewService(descriptors);

            var result = await service.GetValuesAsync();

            result["VirtoCommerce.ModuleA.Roles"].Should().BeEquivalentTo(new object[] { "role-a", "role-b" });
        }

        [Fact]
        public async Task GetValuesAsync_DictionarySetting_ModifiedOnly_ExcludesUnchangedFromDefault()
        {
            var descriptors = new[]
            {
                NewDictionaryDescriptor("VirtoCommerce.ModuleA.Roles", ModuleA, "role-a", "role-b"),
            };

            var service = NewService(descriptors);

            var result = await service.GetValuesAsync(modifiedOnly: true);

            result.Should().NotContainKey("VirtoCommerce.ModuleA.Roles");
        }

        [Fact]
        public async Task GetValuesAsync_DictionarySetting_ModifiedOnly_ExcludesEquivalentButDistinctArrayInstance()
        {
            var descriptors = new[]
            {
                NewDictionaryDescriptor("VirtoCommerce.ModuleA.Roles", ModuleA, "role-a", "role-b"),
            };

            var service = NewService(
                descriptors,
                allowedValueOverrides: new Dictionary<string, object[]> { ["VirtoCommerce.ModuleA.Roles"] = ["role-b", "role-a"] });

            var result = await service.GetValuesAsync(modifiedOnly: true);

            result.Should().NotContainKey("VirtoCommerce.ModuleA.Roles");
        }

        [Fact]
        public async Task GetValuesAsync_DictionarySetting_ModifiedOnly_IncludesOverriddenSubset()
        {
            var descriptors = new[]
            {
                NewDictionaryDescriptor("VirtoCommerce.ModuleA.Roles", ModuleA, "role-a", "role-b"),
            };

            var service = NewService(
                descriptors,
                allowedValueOverrides: new Dictionary<string, object[]> { ["VirtoCommerce.ModuleA.Roles"] = ["role-a"] });

            var result = await service.GetValuesAsync(modifiedOnly: true);

            result["VirtoCommerce.ModuleA.Roles"].Should().BeEquivalentTo(new object[] { "role-a" });
        }

        [Fact]
        public async Task SaveValuesAsync_DictionarySetting_SavesAsAllowedValues_NotValue()
        {
            var descriptors = new[]
            {
                NewDictionaryDescriptor("VirtoCommerce.ModuleA.Roles", ModuleA, "role-a", "role-b"),
            };

            List<ObjectSettingEntry> savedEntries = null;
            var service = NewService(descriptors, onSave: entries => savedEntries = entries.ToList());

            await service.SaveValuesAsync(new Dictionary<string, object>
            {
                ["VirtoCommerce.ModuleA.Roles"] = new object[] { "role-a" },
            });

            savedEntries.Should().ContainSingle();
            savedEntries[0].AllowedValues.Should().BeEquivalentTo(new object[] { "role-a" });
            savedEntries[0].Value.Should().BeNull();
        }

        // --- tenant scope (e.g. the user's own "me" values, saved for tenant type UserProfile) ---

        private const string ThemeSetting = "VirtoCommerce.Platform.UI.Theme";
        private const string StoreSetting = "VirtoCommerce.ModuleA.StoreOnly";
        private const string GlobalSetting = "VirtoCommerce.ModuleA.GlobalOnly";

        private static readonly Dictionary<string, string[]> TenantAssignments = new(StringComparer.OrdinalIgnoreCase)
        {
            [ThemeSetting] = ["UserProfile"],
            [StoreSetting] = ["Store"],
        };

        private static SettingDescriptor[] TenantDescriptors() =>
        [
            NewDescriptor(ThemeSetting, "Platform", "system"),
            NewDescriptor(StoreSetting, ModuleA, "a"),
            NewDescriptor(GlobalSetting, ModuleA, "g"),
        ];

        [Fact]
        public async Task SaveValuesAsync_SettingRegisteredForTenantType_IsSavedForThatTenant()
        {
            List<ObjectSettingEntry> savedEntries = null;
            var service = NewService(TenantDescriptors(), onSave: entries => savedEntries = entries.ToList(), typeAssignments: TenantAssignments);

            await service.SaveValuesAsync(new Dictionary<string, object> { [ThemeSetting] = "dark" }, "UserProfile", "user-1");

            savedEntries.Should().ContainSingle();
            savedEntries[0].ObjectType.Should().Be("UserProfile");
            savedEntries[0].ObjectId.Should().Be("user-1");
            savedEntries[0].Value.Should().Be("dark");
        }

        [Fact]
        public async Task SaveValuesAsync_SettingRegisteredOnlyForAnotherTenantType_IsRejected()
        {
            var saved = false;
            var service = NewService(TenantDescriptors(), onSave: _ => saved = true, typeAssignments: TenantAssignments);

            var act = () => service.SaveValuesAsync(new Dictionary<string, object> { [StoreSetting] = "b" }, "UserProfile", "user-1");

            await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*not registered for tenant type 'UserProfile'*");
            saved.Should().BeFalse();
        }

        [Fact]
        public async Task SaveValuesAsync_GlobalOnlySettingWithTenantScope_IsRejected()
        {
            var service = NewService(TenantDescriptors(), typeAssignments: TenantAssignments);

            var act = () => service.SaveValuesAsync(new Dictionary<string, object> { [GlobalSetting] = "x" }, "UserProfile", "user-1");

            await act.Should().ThrowAsync<InvalidOperationException>();
        }

        [Theory]
        [InlineData("2026-10-13T04:50:13.1680059Z", 1680059)]
        [InlineData("2026-10-13T06:50:13+02:00", 0)]
        [InlineData("2026-10-13T04:50:13", 0)] // no zone: UTC, as MVC's DateTimeZoneHandling.Utc reads it
        public async Task SaveValuesAsync_DateTimeSetting_KeepsTheInstant(string sent, long extraTicks)
        {
            List<ObjectSettingEntry> savedEntries = null;
            var service = NewService([NewDescriptor("VirtoCommerce.ModuleA.Since", ModuleA, DateTime.MinValue)], onSave: entries => savedEntries = entries.ToList());

            await service.SaveValuesAsync(BindBody($"{{\"VirtoCommerce.ModuleA.Since\":\"{sent}\"}}"));

            savedEntries.Should().ContainSingle();
            savedEntries[0].Value.Should().Be(new DateTime(2026, 10, 13, 4, 50, 13, DateTimeKind.Utc).AddTicks(extraTicks));
            ((DateTime)savedEntries[0].Value).Kind.Should().Be(DateTimeKind.Utc);
        }

        [Theory]
        [InlineData("2026-10-13T04:50:13Z")]
        [InlineData("2026-10-13T06:50:13+02:00")]
        [InlineData("2026-10-13T06:50:13")]
        [InlineData("2026-10-13T04:50:13.100Z")]
        [InlineData("2026-10-13T04:50:13.1680059-05:30")]
        public async Task SaveValuesAsync_TextSettingThatLooksLikeADate_KeepsTheText(string sent)
        {
            List<ObjectSettingEntry> savedEntries = null;
            var service = NewService([NewDescriptor("VirtoCommerce.ModuleA.Note", ModuleA, "")], onSave: entries => savedEntries = entries.ToList());

            await service.SaveValuesAsync(BindBody($"{{\"VirtoCommerce.ModuleA.Note\":\"{sent}\"}}"));

            savedEntries.Should().ContainSingle();
            savedEntries[0].Value.Should().Be(sent);
        }

        [Fact]
        public async Task SaveValuesAsync_OtherValues_BindAsBefore()
        {
            List<ObjectSettingEntry> savedEntries = null;
            var service = NewService(
                [NewDescriptor("VirtoCommerce.ModuleA.Count", ModuleA, 0), NewDescriptor("VirtoCommerce.ModuleA.Enabled", ModuleA, false)],
                onSave: entries => savedEntries = entries.ToList());

            await service.SaveValuesAsync(BindBody("{\"VirtoCommerce.ModuleA.Count\":5,\"VirtoCommerce.ModuleA.Enabled\":true}"));

            savedEntries.Select(x => x.Value).Should().Equal(5, true);
        }

        // --- helpers ---

        // the body as the v2 save endpoints bind it: SettingValues through MVC's Newtonsoft settings (platform Startup)
        private static SettingValues BindBody(string json) =>
            JsonConvert.DeserializeObject<SettingValues>(json, new JsonSerializerSettings { DateTimeZoneHandling = DateTimeZoneHandling.Utc });

        private static SettingDescriptor NewDescriptor(string name, string moduleId, object defaultValue) => new()
        {
            Name = name,
            ModuleId = moduleId,
            ValueType = defaultValue switch
            {
                int => SettingValueType.Integer,
                bool => SettingValueType.Boolean,
                DateTime => SettingValueType.DateTime,
                _ => SettingValueType.ShortText,
            },
            DefaultValue = defaultValue,
            GroupName = $"{moduleId}|Default",
        };

        private static SettingDescriptor NewDictionaryDescriptor(string name, string moduleId, params object[] allowedValues) => new()
        {
            Name = name,
            ModuleId = moduleId,
            ValueType = SettingValueType.ShortText,
            IsDictionary = true,
            AllowedValues = allowedValues,
            GroupName = $"{moduleId}|Default",
        };

        /// <summary>
        /// Build a <see cref="SettingsPropertyService"/> with the given
        /// descriptors as the registered universe. The settings manager
        /// returns the descriptors unmodified for any <c>GetObjectSettingsAsync</c>
        /// call (i.e. nothing persisted, all values come from defaults),
        /// which is the behaviour we need to assert the moduleId filter
        /// against without standing up a database.
        /// </summary>
        /// <param name="allowedValueOverrides">
        /// Per-setting-name AllowedValues to return instead of the descriptor's own default —
        /// simulates a saved per-object override for a dictionary setting.
        /// </param>
        /// <param name="onSave">Captures the entries passed to SaveObjectSettingsAsync, if set.</param>
        /// <param name="typeAssignments">Setting name to the tenant types it is registered for (none by default).</param>
        private static SettingsPropertyService NewService(
            IEnumerable<SettingDescriptor> descriptors,
            Dictionary<string, object[]> allowedValueOverrides = null,
            Action<IEnumerable<ObjectSettingEntry>> onSave = null,
            Dictionary<string, string[]> typeAssignments = null)
        {
            var all = descriptors.ToList();

            var settingsManager = new Mock<ISettingsManager>();
            settingsManager.SetupGet(x => x.AllRegisteredSettings).Returns(all);
            settingsManager.Setup(x => x.GetSettingTypeAssignments())
                .Returns(typeAssignments ?? new Dictionary<string, string[]>());
            settingsManager.Setup(x => x.GetSettingsForType(It.IsAny<string>()))
                .Returns(Enumerable.Empty<SettingDescriptor>());

            // Materialise descriptors as ObjectSettingEntry copies — Value
            // unset, so SettingsPropertyService.GetValuesAsync falls back
            // to DefaultValue (the path our tests exercise), unless an
            // AllowedValues override was supplied for that setting name.
            settingsManager
                .Setup(x => x.GetObjectSettingsAsync(
                    It.IsAny<IEnumerable<string>>(),
                    It.IsAny<string>(),
                    It.IsAny<string>()))
                .ReturnsAsync((IEnumerable<string> names, string _, string __) =>
                    names.Select(n =>
                    {
                        var d = all.First(x => x.Name == n);
                        var entry = new ObjectSettingEntry(d);
                        if (allowedValueOverrides != null && allowedValueOverrides.TryGetValue(n, out var overrideValues))
                        {
                            entry.AllowedValues = overrideValues;
                        }
                        return entry;
                    }).ToList());

            settingsManager
                .Setup(x => x.SaveObjectSettingsAsync(It.IsAny<IEnumerable<ObjectSettingEntry>>()))
                .Callback<IEnumerable<ObjectSettingEntry>>(entries => onSave?.Invoke(entries.ToList()))
                .Returns(Task.CompletedTask);

            var overrideProvider = new Mock<ISettingsOverrideProvider>();
            object _ = null;
            overrideProvider
                .Setup(x => x.TryGetCurrentValue(
                    It.IsAny<SettingDescriptor>(),
                    It.IsAny<string>(),
                    It.IsAny<string>(),
                    out _))
                .Returns(false);

            return new SettingsPropertyService(settingsManager.Object, overrideProvider.Object);
        }
    }
}
