using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FLAC_Tag_Editor.Models;
using FLAC_Tag_Editor.Services.Implementations;
using FLAC_Tag_Editor.Services.Interfaces;
using FLAC_Tag_Editor.ViewModels;
using Xunit;

namespace FLAC_Tag_Editor.Tests.ViewModels;

public sealed class BulkTagEditorViewModelTests
{
    [Fact]
    public void UpdateSelection_AggregatesCommonEmptyAndMixedValuesAcrossStandardAndCustomFields()
    {
        using var catalog = new CustomTagCatalogViewModel(initialDefinitions:
        [
            new CustomTagDefinition("LABEL", "レーベル", IsVisible: true),
            new CustomTagDefinition("COMPOSER", "作曲者", IsVisible: true),
            new CustomTagDefinition("CATALOGNUMBER", "品番", IsVisible: true)
        ]);
        using var editor = new BulkTagEditorViewModel(customTagCatalog: catalog);

        var track1 = CreateTrackVm(new FlacTrack
        {
            FilePath = @"C:\Music\01.flac",
            FileName = "01.flac",
            Title = "Song 1",
            Artist = "Artist A; Artist B",
            Album = "Common Album",
            AlbumArtist = "Album Artist A",
            TrackNumber = 1,
            TrackCount = 12,
            DiscNumber = 1,
            DiscCount = 2,
            Year = 2026,
            Genre = "Electronic; Ambient",
            Comment = "Line 1\nLine 2",
            CustomTags =
            [
                new CustomTagEntry("LABEL", "Studio X"),
                new CustomTagEntry("COMPOSER", "Composer 1")
            ]
        }, catalog);

        var track2 = CreateTrackVm(new FlacTrack
        {
            FilePath = @"C:\Music\02.flac",
            FileName = "02.flac",
            Title = "Song 2",
            Artist = "Artist C",
            Album = "Common Album",
            AlbumArtist = "Album Artist A",
            TrackNumber = 2,
            TrackCount = 12,
            DiscNumber = 2,
            DiscCount = 2,
            Year = 0,
            Genre = string.Empty,
            Comment = "Line 1\nLine 2",
            CustomTags =
            [
                new CustomTagEntry("LABEL", "Studio X"),
                new CustomTagEntry("COMPOSER", "Composer 2")
            ]
        }, catalog);

        editor.UpdateSelection([track1, track2]);

        Assert.Equal(2, editor.SelectedCount);
        Assert.False(editor.HasPendingChanges);
        Assert.Equal(0, editor.PendingChangeCount);
        Assert.False(editor.ApplyCommand.CanExecute(null));

        // 共通値フィールド
        Assert.False(editor.Album.HasMixedValues);
        Assert.Equal("Common Album", editor.Album.Text);
        Assert.Equal(BulkTagEditState.Unchanged, editor.Album.State);
        Assert.True(editor.Album.ShowClearButton);
        Assert.False(editor.Album.ShowResetButton);

        Assert.False(editor.TrackCount.HasMixedValues);
        Assert.Equal("12", editor.TrackCount.Text);
        Assert.False(editor.DiscCount.HasMixedValues);
        Assert.Equal("2", editor.DiscCount.Text);
        Assert.False(editor.Comment.HasMixedValues);
        Assert.Equal("Line 1\nLine 2", editor.Comment.Text);

        // 不一致フィールド（フル幅 vs コンパクト幅）
        Assert.True(editor.Artist.HasMixedValues);
        Assert.Equal(string.Empty, editor.Artist.Text);
        Assert.Equal(BulkTagFieldViewModel.FullMixedPlaceholder, editor.Artist.PlaceholderText);
        Assert.True(editor.Artist.ShowClearButton);

        Assert.True(editor.DiscNumber.HasMixedValues);
        Assert.Equal(string.Empty, editor.DiscNumber.Text);
        Assert.Equal(BulkTagFieldViewModel.CompactMixedPlaceholder, editor.DiscNumber.PlaceholderText);

        Assert.True(editor.Year.HasMixedValues);
        Assert.Equal(BulkTagFieldViewModel.CompactMixedPlaceholder, editor.Year.PlaceholderText);

        // 独自タグ（共通値・不一致・全空）
        var labelField = editor.DefinedCustomTags.Single(f => f.Definition?.Key == "LABEL");
        var composerField = editor.DefinedCustomTags.Single(f => f.Definition?.Key == "COMPOSER");
        var catalogNumberField = editor.DefinedCustomTags.Single(f => f.Definition?.Key == "CATALOGNUMBER");

        Assert.False(labelField.HasMixedValues);
        Assert.Equal("Studio X", labelField.Text);
        Assert.True(labelField.ShowClearButton);

        Assert.True(composerField.HasMixedValues);
        Assert.Equal(string.Empty, composerField.Text);
        Assert.Equal(BulkTagFieldViewModel.FullMixedPlaceholder, composerField.PlaceholderText);
        Assert.True(composerField.ShowClearButton);

        Assert.False(catalogNumberField.HasMixedValues);
        Assert.Equal(string.Empty, catalogNumberField.Text);
        Assert.False(catalogNumberField.CanClear);
        Assert.False(catalogNumberField.ShowClearButton);
    }

    [Fact]
    public void FieldEditing_MixedVsUniformTransitions_DistinguishesUnchangedModifiedAndCleared()
    {
        using var editor = new BulkTagEditorViewModel();
        var track1 = CreateTrackVm(CreateSimpleTrack("01.flac", artist: "Artist 1", album: "Shared Album"));
        var track2 = CreateTrackVm(CreateSimpleTrack("02.flac", artist: "Artist 2", album: "Shared Album"));

        editor.UpdateSelection([track1, track2]);

        // 1) 不一致項目: 入力で Modified、全文字バックスペースで安全に Unchanged (<複数の値>) へ戻る
        editor.Artist.Text = "Unified Artist A; Unified Artist B";
        Assert.Equal(BulkTagEditState.Modified, editor.Artist.State);
        Assert.True(editor.Artist.HasMultipleValues);
        Assert.Equal(2, editor.Artist.MultiValueCount);
        Assert.Equal(1, editor.PendingChangeCount);

        editor.Artist.Text = string.Empty;
        Assert.Equal(BulkTagEditState.Unchanged, editor.Artist.State);
        Assert.Equal(BulkTagFieldViewModel.FullMixedPlaceholder, editor.Artist.PlaceholderText);
        Assert.Equal(0, editor.PendingChangeCount);

        // 不一致項目の明示クリアは ClearCommand (×) で行う
        Assert.True(editor.Artist.ClearCommand.CanExecute(null));
        editor.Artist.ClearCommand.Execute(null);
        Assert.Equal(BulkTagEditState.Cleared, editor.Artist.State);
        Assert.Equal(BulkTagFieldViewModel.FullClearedPlaceholder, editor.Artist.PlaceholderText);
        Assert.True(editor.Artist.ShowResetButton);
        Assert.Equal(1, editor.PendingChangeCount);

        // ResetCommand (↺) で元の不一致未変更へ戻る
        editor.Artist.ResetCommand.Execute(null);
        Assert.Equal(BulkTagEditState.Unchanged, editor.Artist.State);
        Assert.Equal(BulkTagFieldViewModel.FullMixedPlaceholder, editor.Artist.PlaceholderText);
        Assert.Equal(0, editor.PendingChangeCount);

        // 2) 共通非空項目: 全文字削除または ClearCommand で Cleared、元の文字列再入力で Unchanged
        editor.Album.Text = string.Empty;
        Assert.Equal(BulkTagEditState.Cleared, editor.Album.State);
        Assert.Equal(BulkTagFieldViewModel.FullClearedPlaceholder, editor.Album.PlaceholderText);
        Assert.Equal(1, editor.PendingChangeCount);

        editor.Album.Text = "Shared Album";
        Assert.Equal(BulkTagEditState.Unchanged, editor.Album.State);
        Assert.Equal(0, editor.PendingChangeCount);
    }

    [Fact]
    public void NumericFields_SanitizeNonDigits_SemanticEqualityAndDiscCombinedBadge()
    {
        using var editor = new BulkTagEditorViewModel();
        var track1 = CreateTrackVm(CreateSimpleTrack("01.flac", year: 2026, discNumber: 1, discCount: 2));
        var track2 = CreateTrackVm(CreateSimpleTrack("02.flac", year: 2026, discNumber: 2, discCount: 2));

        editor.UpdateSelection([track1, track2]);

        // 非数字混入はサニタイズされる
        editor.Year.Text = "20a27!";
        Assert.Equal("2027", editor.Year.Text);
        Assert.Equal(BulkTagEditState.Modified, editor.Year.State);

        // 先頭ゼロ付きでも数値として元の共通値 2026 と等しければ Unchanged 扱い
        editor.Year.Text = "02026";
        Assert.Equal("02026", editor.Year.Text);
        Assert.Equal(BulkTagEditState.Unchanged, editor.Year.State);

        // ディスク番号（変更）＋ディスク総数（クリア）の複合バッジ確認
        editor.DiscNumber.Text = "1";
        Assert.Equal("● 変更", editor.DiscStateBadgeText);

        editor.DiscCount.ClearCommand.Execute(null);
        Assert.Equal(BulkTagFieldViewModel.CompactClearedPlaceholder, editor.DiscCount.PlaceholderText);
        Assert.Equal("● 変更・クリア", editor.DiscStateBadgeText);

        editor.DiscNumber.ResetCommand.Execute(null);
        Assert.True(editor.IsDiscClearedOnly);
        Assert.Equal("● クリア", editor.DiscStateBadgeText);
    }

    [Fact]
    public void ApplyCommand_AppliesOnlyPendingFields_PreservesIndividualAndUntouchedCustomTags()
    {
        using var catalog = new CustomTagCatalogViewModel(initialDefinitions:
        [
            new CustomTagDefinition("COMPOSER", "作曲者", IsVisible: true),
            new CustomTagDefinition("LABEL", "レーベル", IsVisible: true)
        ]);

        BulkTagApplyResult? capturedResult = null;
        using var editor = new BulkTagEditorViewModel(
            customTagCatalog: catalog,
            onApplied: r => capturedResult = r);

        var track1 = CreateTrackVm(new FlacTrack
        {
            FilePath = @"C:\Music\01.flac",
            FileName = "01.flac",
            Title = "Individual Title 1",
            Artist = "Old Artist 1",
            Album = "Old Album",
            TrackNumber = 1,
            TrackCount = 10,
            Year = 2020,
            Comment = "Keep Me 1",
            CustomTags =
            [
                // 未変更のまま保持されるべき複数値エントリ（大文字小文字混在キー含む）
                new CustomTagEntry("Composer", "Comp A"),
                new CustomTagEntry("Composer", "Comp B"),
                new CustomTagEntry("LABEL", "Old Label 1"),
                new CustomTagEntry("UNREGISTERED_KEY", "Secret 1")
            ]
        }, catalog);

        var track2 = CreateTrackVm(new FlacTrack
        {
            FilePath = @"C:\Music\02.flac",
            FileName = "02.flac",
            Title = "Individual Title 2",
            Artist = "Old Artist 2",
            Album = "Old Album",
            TrackNumber = 2,
            TrackCount = 10,
            Year = 2021,
            Comment = "Keep Me 2",
            CustomTags =
            [
                new CustomTagEntry("COMPOSER", "Comp C"),
                new CustomTagEntry("LABEL", "Old Label 2"),
                new CustomTagEntry("UNREGISTERED_KEY", "Secret 2")
            ]
        }, catalog);

        editor.UpdateSelection([track1, track2]);

        // Album を上書き、Year を明示クリア、LABEL 独自タグを上書き（Artist / Comment / COMPOSER は未変更のまま）
        editor.Album.Text = "New Unified Album";
        editor.Year.ClearCommand.Execute(null);
        var labelField = editor.DefinedCustomTags.Single(f => f.Definition?.Key == "LABEL");
        labelField.Text = "New Label; Sub Label";

        Assert.Equal(3, editor.PendingChangeCount);
        Assert.Equal("選択中 2 曲へ適用 (3 項目)", editor.ApplyButtonText);
        Assert.False(track1.IsDirty);
        Assert.False(track2.IsDirty);

        editor.ApplyCommand.Execute(null);

        Assert.NotNull(capturedResult);
        Assert.Equal(new BulkTagApplyResult(SelectedTrackCount: 2, AppliedFieldCount: 3, UpdatedTrackCount: 2), capturedResult);

        // 適用後はドラフトがリセットされ、新しい共通値がベースラインになる
        Assert.Equal(0, editor.PendingChangeCount);
        Assert.False(editor.HasPendingChanges);
        Assert.Equal(2, editor.SelectedDirtyCount);
        Assert.Equal("New Unified Album", editor.Album.Text);
        Assert.Equal(string.Empty, editor.Year.Text);
        Assert.False(editor.Year.HasMixedValues);

        // 変更・クリア指定した項目が全選択トラックへ反映されていること
        Assert.Equal("New Unified Album", track1.Album);
        Assert.Equal("New Unified Album", track2.Album);
        Assert.Equal(0u, track1.Year);
        Assert.Equal(0u, track2.Year);
        Assert.Equal("New Label; Sub Label", track1.GetCustomTagValue("LABEL"));
        Assert.Equal("New Label; Sub Label", track2.GetCustomTagValue("LABEL"));

        // 個別項目（Title / TrackNumber）および未変更の不一致項目（Artist / Comment）が完全に保持されていること
        Assert.Equal("Individual Title 1", track1.Title);
        Assert.Equal("Individual Title 2", track2.Title);
        Assert.Equal(1u, track1.TrackNumber);
        Assert.Equal(2u, track2.TrackNumber);
        Assert.Equal("Old Artist 1", track1.Artist);
        Assert.Equal("Old Artist 2", track2.Artist);
        Assert.Equal("Keep Me 1", track1.Comment);
        Assert.Equal("Keep Me 2", track2.Comment);

        // 未変更の定義済み独自タグ（COMPOSER）の元エントリ構造＆未登録独自タグが壊れていないこと
        var savedTrack1 = track1.BuildEditedTrack();
        var savedComposer1 = savedTrack1.CustomTags
            .Where(e => string.Equals(e.Key, "COMPOSER", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        Assert.Equal(2, savedComposer1.Length);
        Assert.Equal("Composer", savedComposer1[0].Key);
        Assert.Equal("Comp A", savedComposer1[0].Value);
        Assert.Equal("Comp B", savedComposer1[1].Value);
        Assert.Contains(savedTrack1.CustomTags, e => e.Key == "UNREGISTERED_KEY" && e.Value == "Secret 1");
    }

    [Fact]
    public void VisibilityChanges_HidingStandardOrCustomField_AutomaticallyResetsPendingDraft()
    {
        using var detailPane = new DetailPaneLayoutViewModel();
        using var catalog = new CustomTagCatalogViewModel(initialDefinitions:
        [
            new CustomTagDefinition("LABEL", "レーベル", IsVisible: true)
        ]);
        using var editor = new BulkTagEditorViewModel(detailPane: detailPane, customTagCatalog: catalog);

        var track1 = CreateTrackVm(CreateSimpleTrack("01.flac", album: "Album 1"), catalog);
        var track2 = CreateTrackVm(CreateSimpleTrack("02.flac", album: "Album 2"), catalog);
        editor.UpdateSelection([track1, track2]);

        editor.Album.Text = "Draft Album";
        var labelField = editor.DefinedCustomTags.Single();
        labelField.Text = "Draft Label";
        Assert.Equal(2, editor.PendingChangeCount);

        // 標準タグ「アルバム」を非表示化 -> ドラフトが自動破棄されて残り 1 件になる
        detailPane.Album.IsVisible = false;
        Assert.Equal(BulkTagEditState.Unchanged, editor.Album.State);
        Assert.Equal(1, editor.PendingChangeCount);

        // 再表示しても破棄済みなので勝手に復活しない
        detailPane.Album.IsVisible = true;
        Assert.Equal(BulkTagEditState.Unchanged, editor.Album.State);
        Assert.Equal(1, editor.PendingChangeCount);

        // 独自タグ「LABEL」を非表示化 -> ドラフトが自動破棄されて残り 0 件になる
        catalog.Definitions[0].IsVisible = false;
        Assert.Equal(BulkTagEditState.Unchanged, labelField.State);
        Assert.Equal(0, editor.PendingChangeCount);
        Assert.False(editor.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public void SyncCustomTagDefinitions_PreservesExistingDraftOnLabelUpdateAndLoadsNewKeys()
    {
        using var catalog = new CustomTagCatalogViewModel(initialDefinitions:
        [
            new CustomTagDefinition("LABEL", "旧ラベル名", IsVisible: true)
        ]);
        using var editor = new BulkTagEditorViewModel(customTagCatalog: catalog);

        var track1 = CreateTrackVm(new FlacTrack
        {
            FilePath = @"C:\Music\01.flac",
            FileName = "01.flac",
            CustomTags = [new CustomTagEntry("LABEL", "L1"), new CustomTagEntry("LYRICIST", "Writer Common")]
        }, catalog);
        var track2 = CreateTrackVm(new FlacTrack
        {
            FilePath = @"C:\Music\02.flac",
            FileName = "02.flac",
            CustomTags = [new CustomTagEntry("LABEL", "L2"), new CustomTagEntry("LYRICIST", "Writer Common")]
        }, catalog);

        editor.UpdateSelection([track1, track2]);
        editor.DefinedCustomTags[0].Text = "Edited Label Draft";
        Assert.Equal(1, editor.PendingChangeCount);

        // LABEL の表示名変更＋LYRICIST 新規追加
        catalog.ApplyDefinitions(
        [
            new CustomTagDefinition("LABEL", "新ラベル名", IsVisible: true),
            new CustomTagDefinition("LYRICIST", "作詞者", IsVisible: true)
        ]);
        track1.RefreshCustomTagDefinitions();
        track2.RefreshCustomTagDefinitions();
        editor.SyncCustomTagDefinitions(catalog.Definitions, [track1, track2]);

        Assert.Equal(2, editor.DefinedCustomTags.Count);
        var updatedLabel = editor.DefinedCustomTags[0];
        var addedLyricist = editor.DefinedCustomTags[1];

        Assert.Equal("新ラベル名", updatedLabel.Definition?.DisplayLabel);
        Assert.Equal(BulkTagEditState.Modified, updatedLabel.State);
        Assert.Equal("Edited Label Draft", updatedLabel.Text);

        Assert.Equal("Writer Common", addedLyricist.Text);
        Assert.Equal(BulkTagEditState.Unchanged, addedLyricist.State);
        Assert.Equal(1, editor.PendingChangeCount);
    }

    [Fact]
    public async Task MainWindowIntegration_ApplyRevertAndSaveSelected_WorksSeamlessly()
    {
        using var harness = await CreateLoadedHarnessAsync(
            new FlacTrack
            {
                FilePath = @"C:\Music\01.flac",
                FileName = "01.flac",
                Title = "Track 1",
                Artist = "Artist 1",
                Album = "Original Album",
                TrackNumber = 1,
                Year = 2024,
                Duration = TimeSpan.FromMinutes(3)
            },
            new FlacTrack
            {
                FilePath = @"C:\Music\02.flac",
                FileName = "02.flac",
                Title = "Track 2",
                Artist = "Artist 2",
                Album = "Original Album",
                TrackNumber = 2,
                Year = 2025,
                Duration = TimeSpan.FromMinutes(4)
            },
            new FlacTrack
            {
                FilePath = @"C:\Music\03.flac",
                FileName = "03.flac",
                Title = "Track 3",
                Artist = "Artist 3",
                Album = "Other Album",
                TrackNumber = 3,
                Year = 2025,
                Duration = TimeSpan.FromMinutes(3)
            });

        var vm = harness.ViewModel;
        var first = vm.Tracks[0];
        var second = vm.Tracks[1];

        SelectTracks(vm, primary: first, first, second);
        Assert.True(vm.HasMultipleSelectedTracks);
        Assert.Equal(2, vm.BulkTagEditor.SelectedCount);
        Assert.Equal("Original Album", vm.BulkTagEditor.Album.Text);
        Assert.True(vm.BulkTagEditor.Artist.HasMixedValues);

        // 1) ドラフト入力中はまだ各トラックが IsDirty にならない（明示適用モード）
        vm.BulkTagEditor.Artist.Text = "Unified Artist";
        vm.BulkTagEditor.Album.Text = "Updated Album";
        Assert.False(first.IsDirty);
        Assert.False(second.IsDirty);
        Assert.Equal(0, vm.DirtyTrackCount);

        // 2) 一括適用を実行すると選択 2 曲が IsDirty になり、コマンド状態とステータスが更新される
        Assert.True(vm.BulkTagEditor.ApplyCommand.CanExecute(null));
        vm.BulkTagEditor.ApplyCommand.Execute(null);

        Assert.True(first.IsDirty);
        Assert.True(second.IsDirty);
        Assert.Equal(2, vm.DirtyTrackCount);
        Assert.Equal(2, vm.BulkTagEditor.SelectedDirtyCount);
        Assert.True(vm.SaveSelectedCommand.CanExecute(null));
        Assert.True(vm.RevertSelectedCommand.CanExecute(null));
        Assert.Contains("選択中 2 曲へ 2 項目を一括適用しました（未保存）", vm.StatusMessage);

        // 3) さらに未適用ドラフトを入力した状態で「選択破棄」を実行すると、トラック変更と未適用ドラフトの両方が破棄される
        vm.BulkTagEditor.Genre.Text = "Temporary Draft Genre";
        Assert.True(vm.BulkTagEditor.HasPendingChanges);

        vm.RevertSelectedCommand.Execute(null);

        Assert.False(first.IsDirty);
        Assert.False(second.IsDirty);
        Assert.Equal("Artist 1", first.Artist);
        Assert.Equal("Artist 2", second.Artist);
        Assert.False(vm.BulkTagEditor.HasPendingChanges);
        Assert.True(vm.BulkTagEditor.Artist.HasMixedValues);

        // 4) 再度一括適用してから「選択保存」を実行すると、複数選択を維持したまま保存完了する
        vm.BulkTagEditor.Album.Text = "Saved Bulk Album";
        vm.BulkTagEditor.ApplyCommand.Execute(null);
        Assert.Equal(2, vm.BulkTagEditor.SelectedDirtyCount);

        await vm.SaveSelectedCommand.ExecuteAsync(null);

        Assert.False(first.IsDirty);
        Assert.False(second.IsDirty);
        Assert.Equal("Saved Bulk Album", first.Album);
        Assert.Equal("Saved Bulk Album", second.Album);
        Assert.Equal(0, vm.BulkTagEditor.SelectedDirtyCount);
        Assert.Equal([first, second], vm.SelectedTracks.ToArray());
    }

    [Fact]
    public async Task MainWindowIntegration_WhenFilterActive_BulkApplyReevaluatesDisplayedTracks()
    {
        using var harness = await CreateLoadedHarnessAsync(
            CreateSimpleTrack("01.flac", album: "Target Album"),
            CreateSimpleTrack("02.flac", album: "Target Album"),
            CreateSimpleTrack("03.flac", album: "Target Album"));

        var vm = harness.ViewModel;
        vm.SearchReplace.OpenFindCommand.Execute(null);
        vm.SearchReplace.SearchPattern = "Target";
        vm.SearchReplace.FilterMatchingOnly = true;
        Assert.Equal(3, vm.DisplayedTracks.Count);

        var first = vm.Tracks[0];
        var second = vm.Tracks[1];
        var third = vm.Tracks[2];
        SelectTracks(vm, primary: first, first, second);

        vm.BulkTagEditor.Album.Text = "Renamed Album";
        vm.BulkTagEditor.ApplyCommand.Execute(null);

        Assert.Equal([third], vm.DisplayedTracks.ToArray());
    }

    private static FlacTrack CreateSimpleTrack(
        string fileName,
        string artist = "Artist",
        string album = "Album",
        uint year = 2026,
        uint discNumber = 1,
        uint discCount = 1)
    {
        return new FlacTrack
        {
            FilePath = $@"C:\Music\{fileName}",
            FileName = fileName,
            Title = fileName,
            Artist = artist,
            Album = album,
            Year = year,
            DiscNumber = discNumber,
            DiscCount = discCount,
            Duration = TimeSpan.FromMinutes(3)
        };
    }

    private static TrackItemViewModel CreateTrackVm(
        FlacTrack track,
        CustomTagCatalogViewModel? catalog = null)
    {
        return new TrackItemViewModel(track, catalog);
    }

    private static void SelectTracks(
        MainWindowViewModel viewModel,
        TrackItemViewModel primary,
        params TrackItemViewModel[] selected)
    {
        viewModel.SelectedTrack = primary;
        viewModel.SelectedTracks.ReplaceAll(selected);
    }

    private static async Task<TestHarness> CreateLoadedHarnessAsync(params FlacTrack[] tracks)
    {
        var flacTagService = new FakeFlacTagService(tracks);
        var fileDialogService = new FakeFileDialogService(@"C:\Music");
        var audioPlayerService = new FakeAudioPlayerService();
        var viewModel = new MainWindowViewModel(
            flacTagService: flacTagService,
            fileDialogService: fileDialogService,
            dialogService: new FakeDialogService(),
            artworkService: new FakeArtworkService(),
            clipboardService: new FakeClipboardService(),
            tsvPasteService: new TsvPasteService(),
            textSearchReplaceService: new TextSearchReplaceService(),
            appSettingsService: new FakeAppSettingsService(),
            customTagDefinitionService: new FakeCustomTagDefinitionService(),
            audioPlayerService: audioPlayerService,
            mediaPathClassifierService: new MediaPathClassifierService());

        await viewModel.OpenFolderCommand.ExecuteAsync(null);
        return new TestHarness(viewModel, audioPlayerService);
    }

    private sealed class TestHarness(MainWindowViewModel viewModel, FakeAudioPlayerService audioPlayerService) : IDisposable
    {
        public MainWindowViewModel ViewModel { get; } = viewModel;

        public void Dispose()
        {
            ViewModel.Dispose();
            audioPlayerService.Dispose();
        }
    }

    private sealed class FakeFlacTagService(IReadOnlyList<FlacTrack> tracksToLoad) : IFlacTagService
    {
        public Task<FlacTrack> LoadTrackAsync(string filePath, CancellationToken cancellationToken = default) =>
            Task.FromResult(tracksToLoad.First(t => string.Equals(t.FilePath, filePath, StringComparison.OrdinalIgnoreCase)));

        public Task<TrackLoadResult> LoadTracksFromFilesAsync(IEnumerable<string> filePaths, CancellationToken cancellationToken = default) =>
            Task.FromResult(new TrackLoadResult { Tracks = tracksToLoad });

        public Task<TrackLoadResult> LoadTracksFromFolderAsync(
            string folderPath,
            bool includeSubdirectories = true,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new TrackLoadResult { Tracks = tracksToLoad });

        public Task<FlacTrack> SaveTrackAsync(FlacTrack track, CancellationToken cancellationToken = default) =>
            Task.FromResult(track);

        public Task<TrackSaveResult> SaveTracksAsync(IEnumerable<FlacTrack> tracks, CancellationToken cancellationToken = default)
        {
            var list = tracks.ToList();
            return Task.FromResult(new TrackSaveResult
            {
                SavedTracks = list,
                SavedEntries = list.Select(t => new SavedTrackEntry(t.FilePath, t)).ToList()
            });
        }
    }

    private sealed class FakeFileDialogService(string folderPath) : IFileDialogService
    {
        public Task<string?> OpenFolderAsync(string title) => Task.FromResult<string?>(folderPath);
        public Task<IReadOnlyList<string>> OpenFlacFilesAsync(string title) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<IReadOnlyList<string>> OpenConvertibleMediaFilesAsync(string title) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<string?> OpenImageFileAsync(string title) => Task.FromResult<string?>(null);
        public Task<IReadOnlyList<string>> OpenImageFilesAsync(string title) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<string?> OpenFfmpegExecutableAsync(string title) => Task.FromResult<string?>(null);
    }

    private sealed class FakeDialogService : IDialogService
    {
        public Task<UnsavedChangesAction> ConfirmUnsavedChangesAsync(UnsavedChangesPromptContext context) =>
            Task.FromResult(UnsavedChangesAction.Cancel);

        public Task<CustomTagManagerResult?> ShowCustomTagManagerAsync(
            IReadOnlyList<CustomTagDefinition> currentDefinitions,
            IReadOnlyList<string>? savedCustomColumnKeys = null) =>
            Task.FromResult<CustomTagManagerResult?>(null);

        public Task<ReplayGainDialogResult?> ShowReplayGainAsync(ReplayGainDialogContext context) =>
            Task.FromResult<ReplayGainDialogResult?>(null);

        public Task<FilenameFormatDialogResult?> ShowFilenameFormatReplaceAsync(FilenameFormatDialogContext context) =>
            Task.FromResult<FilenameFormatDialogResult?>(null);

        public Task<FlacConversionDialogResult?> ShowFlacConversionAsync(FlacConversionDialogContext context) =>
            Task.FromResult<FlacConversionDialogResult?>(null);
    }

    private sealed class FakeArtworkService : IArtworkService
    {
        public Task<ArtworkImage> LoadFromFileAsync(string filePath, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ArtworkImage> DownloadFromUrlAsync(string imageUrl, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ArtworkImage> ResolveFromDropAsync(ArtworkDropPayload payload, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class FakeClipboardService : IClipboardService
    {
        public Task<string?> GetTextAsync() => Task.FromResult<string?>(null);
    }

    private sealed class FakeAppSettingsService : IAppSettingsService
    {
        public string SettingsFilePath => "settings.toml";

        public Task<AppSettingsLoadResult> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new AppSettingsLoadResult(AppSettings.CreateDefault(), IsLoadedFromFile: false, HasLoadError: false));

        public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task UpdateAsync(Action<AppSettings> update, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class FakeCustomTagDefinitionService : ICustomTagDefinitionService
    {
        public string DefinitionsFilePath => "custom_tags.toml";

        public Task<CustomTagDefinitionLoadResult> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new CustomTagDefinitionLoadResult([], IsLoadedFromFile: false, HasLoadError: false, SkippedEntryCount: 0));

        public Task SaveAsync(IReadOnlyList<CustomTagDefinition> definitions, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class FakeAudioPlayerService : IAudioPlayerService
    {
        public AudioPlaybackState State => AudioPlaybackState.Stopped;
        public string? CurrentFilePath => null;
        public TimeSpan CurrentPosition => TimeSpan.Zero;
        public TimeSpan Duration => TimeSpan.Zero;
        public double Volume { get; set; } = AudioPlayerSettings.DefaultVolume;
        public bool IsMuted { get; set; }

#pragma warning disable CS0067
        public event EventHandler<AudioPlaybackState>? StateChanged;
        public event EventHandler<AudioPlaybackStoppedEventArgs>? PlaybackStopped;
#pragma warning restore CS0067

        public void Load(string filePath) { }
        public void Play() { }
        public void Pause() { }
        public void Stop() { }
        public void Seek(TimeSpan position) { }
        public void ReleaseFile() { }
        public void Dispose() { }
    }
}
