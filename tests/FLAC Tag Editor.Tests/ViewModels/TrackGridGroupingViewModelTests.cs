using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FLAC_Tag_Editor.Models;
using FLAC_Tag_Editor.Services.Implementations;
using FLAC_Tag_Editor.ViewModels;
using Xunit;

namespace FLAC_Tag_Editor.Tests.ViewModels;

public sealed class TrackGridGroupingViewModelTests
{
    [Fact]
    public void SyncCustomTagDefinitions_AddsReordersAndRemovesCustomTagOptions()
    {
        using var vm = new TrackGridGroupingViewModel();

        Assert.Equal(7, vm.StandardOptions.Count);
        Assert.Equal(7, vm.Options.Count);
        Assert.Empty(vm.CustomTagOptions);
        Assert.False(vm.HasCustomTagOptions);

        vm.SyncCustomTagDefinitions(
        [
            new CustomTagDefinition("LABEL", "レーベル", IsVisible: true),
            new CustomTagDefinition("LYRICIST", "作詞者", IsVisible: false)
        ]);

        Assert.True(vm.HasCustomTagOptions);
        Assert.Equal(2, vm.CustomTagOptions.Count);
        Assert.Equal(9, vm.Options.Count);
        Assert.Equal(["Custom:LABEL", "Custom:LYRICIST"], vm.CustomTagOptions.Select(o => o.Key).ToArray());
        Assert.Equal("レーベル (LABEL)", vm.CustomTagOptions[0].DisplayName);
        Assert.Equal("作詞者 (LYRICIST)", vm.CustomTagOptions[1].DisplayName);

        var originalLabelOption = vm.CustomTagOptions[0];
        var originalLyricistOption = vm.CustomTagOptions[1];

        // 並び替え時は順序を追従しつつ既存 Option VM インスタンスを再利用する
        vm.SyncCustomTagDefinitions(
        [
            new CustomTagDefinition("LYRICIST", "作詞者", IsVisible: true),
            new CustomTagDefinition("LABEL", "レーベル", IsVisible: true)
        ]);

        Assert.Equal(["Custom:LYRICIST", "Custom:LABEL"], vm.CustomTagOptions.Select(o => o.Key).ToArray());
        Assert.Same(originalLyricistOption, vm.CustomTagOptions[0]);
        Assert.Same(originalLabelOption, vm.CustomTagOptions[1]);

        // 全削除時
        vm.SyncCustomTagDefinitions([]);

        Assert.False(vm.HasCustomTagOptions);
        Assert.Empty(vm.CustomTagOptions);
        Assert.Equal(7, vm.Options.Count);
    }

    [Fact]
    public void SyncCustomTagDefinitions_WhenSelectedCustomTagLabelChanges_UpdatesToolbarAndRaisesGroupingChanged()
    {
        using var vm = new TrackGridGroupingViewModel();
        vm.SyncCustomTagDefinitions(
        [
            new CustomTagDefinition("LABEL", "レーベル", IsVisible: true)
        ]);

        vm.CustomTagOptions[0].SelectCommand.Execute(null);
        Assert.Equal(TrackGridGroupingKey.ForCustomTag("LABEL"), vm.CurrentKey);
        Assert.Equal("グループ: レーベル (LABEL)", vm.ToolbarButtonText);
        Assert.Equal("(レーベル未設定)", vm.CurrentDefinition.EmptyGroupLabel);

        var groupingChangedCount = 0;
        var changedProps = new List<string>();
        vm.GroupingChanged += (_, _) => groupingChangedCount++;
        vm.PropertyChanged += (_, e) =>
        {
            if (!string.IsNullOrEmpty(e.PropertyName))
            {
                changedProps.Add(e.PropertyName);
            }
        };

        vm.SyncCustomTagDefinitions(
        [
            new CustomTagDefinition("LABEL", "販売元", IsVisible: true)
        ]);

        Assert.Equal(1, groupingChangedCount);
        Assert.Equal(TrackGridGroupingKey.ForCustomTag("LABEL"), vm.CurrentKey);
        Assert.True(vm.CustomTagOptions[0].IsSelected);
        Assert.Equal("グループ: 販売元 (LABEL)", vm.ToolbarButtonText);
        Assert.Equal("(販売元未設定)", vm.CurrentDefinition.EmptyGroupLabel);
        Assert.Contains(nameof(TrackGridGroupingViewModel.ToolbarButtonText), changedProps);
        Assert.Contains(nameof(TrackGridGroupingViewModel.CurrentDefinition), changedProps);
    }

    [Fact]
    public async Task SyncCustomTagDefinitions_WhenSelectedCustomTagRemoved_FallsBackToNoneAndSavesSettings()
    {
        var tempDir = CreateTempDirectory();
        var filePath = Path.Combine(tempDir, "settings.toml");
        try
        {
            using var service = new AppSettingsService(filePath);
            var statuses = new List<string>();
            using var vm = new TrackGridGroupingViewModel(service, reportStatus: statuses.Add);

            vm.SyncCustomTagDefinitions(
            [
                new CustomTagDefinition("LABEL", "レーベル", IsVisible: true)
            ]);
            await vm.LoadAsync();

            vm.CustomTagOptions[0].SelectCommand.Execute(null);
            vm.FlushPendingSaveSync();
            Assert.Equal(TrackGridGroupingKey.ForCustomTag("LABEL"), vm.CurrentKey);

            var groupingChangedCount = 0;
            vm.GroupingChanged += (_, _) => groupingChangedCount++;

            vm.SyncCustomTagDefinitions([]);
            vm.FlushPendingSaveSync();

            Assert.Equal(1, groupingChangedCount);
            Assert.Equal(TrackGridGroupingKey.None, vm.CurrentKey);
            Assert.False(vm.IsGrouped);
            Assert.True(vm.StandardOptions[0].IsSelected);
            Assert.Contains(statuses, s => s.Contains("レーベル (LABEL)", StringComparison.Ordinal));

            var reloaded = await service.LoadAsync();
            Assert.False(reloaded.HasLoadError);
            Assert.Equal(TrackGridGroupingKey.NoneSettingKey, reloaded.Settings.TrackGrid?.GroupBy);
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    [Fact]
    public async Task LoadAsync_WhenSavedKeyIsRegisteredCustomTag_RestoresCustomTagGrouping()
    {
        var tempDir = CreateTempDirectory();
        var filePath = Path.Combine(tempDir, "settings.toml");
        try
        {
            using (var writer = new AppSettingsService(filePath))
            {
                var settings = AppSettings.CreateDefault();
                settings.TrackGrid ??= TrackGridSettings.CreateDefault();
                settings.TrackGrid.GroupBy = "custom:label";
                await writer.SaveAsync(settings);
            }

            using var service = new AppSettingsService(filePath);
            using var vm = new TrackGridGroupingViewModel(service);
            vm.SyncCustomTagDefinitions(
            [
                new CustomTagDefinition("LABEL", "レーベル", IsVisible: true)
            ]);

            var groupingChangedCount = 0;
            vm.GroupingChanged += (_, _) => groupingChangedCount++;

            await vm.LoadAsync();

            Assert.Equal(1, groupingChangedCount);
            Assert.True(vm.IsGrouped);
            Assert.Equal(TrackGridGroupingKey.ForCustomTag("LABEL"), vm.CurrentKey);
            Assert.Equal("グループ: レーベル (LABEL)", vm.ToolbarButtonText);
            Assert.True(vm.CustomTagOptions[0].IsSelected);
            Assert.False(vm.StandardOptions[0].IsSelected);
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    [Fact]
    public async Task LoadAsync_WhenSavedKeyIsDeletedCustomTag_FallsBackToNoneSafely()
    {
        var tempDir = CreateTempDirectory();
        var filePath = Path.Combine(tempDir, "settings.toml");
        try
        {
            using (var writer = new AppSettingsService(filePath))
            {
                var settings = AppSettings.CreateDefault();
                settings.TrackGrid ??= TrackGridSettings.CreateDefault();
                settings.TrackGrid.GroupBy = "Custom:DELETED_TAG";
                await writer.SaveAsync(settings);
            }

            using var service = new AppSettingsService(filePath);
            using var vm = new TrackGridGroupingViewModel(service);
            vm.SyncCustomTagDefinitions(
            [
                new CustomTagDefinition("LABEL", "レーベル", IsVisible: true)
            ]);

            await vm.LoadAsync();

            Assert.Equal(TrackGridGroupingKey.None, vm.CurrentKey);
            Assert.False(vm.IsGrouped);
            Assert.Equal("グループ", vm.ToolbarButtonText);
            Assert.True(vm.StandardOptions[0].IsSelected);
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    [Fact]
    public async Task SelectCustomTagOption_PersistsCustomSettingKeyToSettingsToml()
    {
        var tempDir = CreateTempDirectory();
        var filePath = Path.Combine(tempDir, "settings.toml");
        try
        {
            using var service = new AppSettingsService(filePath);
            using var vm = new TrackGridGroupingViewModel(service);
            vm.SyncCustomTagDefinitions(
            [
                new CustomTagDefinition("LABEL", "レーベル", IsVisible: true)
            ]);
            await vm.LoadAsync();

            vm.CustomTagOptions[0].SelectCommand.Execute(null);
            vm.FlushPendingSaveSync();

            var reloaded = await service.LoadAsync();
            Assert.False(reloaded.HasLoadError);
            Assert.Equal("Custom:LABEL", reloaded.Settings.TrackGrid?.GroupBy);
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    [Fact]
    public void TrackItemViewModel_GetGroupKey_CustomTag_HandlesValueTrimEmptyMultiValueAndUpdates()
    {
        using var catalog = new CustomTagCatalogViewModel(initialDefinitions:
        [
            new CustomTagDefinition("LABEL", "レーベル", IsVisible: true),
            new CustomTagDefinition("MOOD", "ムード", IsVisible: true),
            new CustomTagDefinition("CATALOGNO", string.Empty, IsVisible: false)
        ]);

        var flacTrack = new FlacTrack
        {
            FilePath = @"C:\Music\01.flac",
            FileName = "01.flac",
            CustomTags =
            [
                new CustomTagEntry("LABEL", "  Sample Records  "),
                new CustomTagEntry("MOOD", "Calm"),
                new CustomTagEntry("MOOD", "Acoustic")
            ]
        };

        using var track = new TrackItemViewModel(flacTrack, catalog);
        var labelDef = TrackGridGroupingExtensions.CreateCustomTagGroupingDefinition(
            new CustomTagDefinition("LABEL", "レーベル", IsVisible: true));
        var moodDef = TrackGridGroupingExtensions.CreateCustomTagGroupingDefinition(
            new CustomTagDefinition("MOOD", "ムード", IsVisible: true));
        var catalogNoDef = TrackGridGroupingExtensions.CreateCustomTagGroupingDefinition(
            new CustomTagDefinition("CATALOGNO", string.Empty, IsVisible: false));

        // 値あり（前後空白トリム・大文字小文字無視）
        Assert.Equal("Sample Records", track.GetGroupKey(labelDef.GroupingKey, labelDef.EmptyGroupLabel));
        Assert.Equal("Sample Records", track.GetGroupKey(TrackGridGroupingKey.ForCustomTag("label"), labelDef.EmptyGroupLabel));

        // 複数値（"; " 区切り）
        Assert.Equal("Calm; Acoustic", track.GetGroupKey(moodDef.GroupingKey, moodDef.EmptyGroupLabel));

        // 未設定時は EmptyGroupLabel にフォールバック
        Assert.Equal("(CATALOGNO未設定)", track.GetGroupKey(catalogNoDef.GroupingKey, catalogNoDef.EmptyGroupLabel));

        // 値更新後の反映（空・空白のみの場合は未設定ラベルへ）
        Assert.True(track.SetCustomTagValue("LABEL", "   "));
        Assert.Equal("(レーベル未設定)", track.GetGroupKey(labelDef.GroupingKey, labelDef.EmptyGroupLabel));

        Assert.True(track.SetCustomTagValue("CATALOGNO", "CAT-001"));
        Assert.Equal("CAT-001", track.GetGroupKey(catalogNoDef.GroupingKey, catalogNoDef.EmptyGroupLabel));
    }

    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "FlacTagEditorTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
            // テスト後のクリーンアップ失敗は無視
        }
    }
}
