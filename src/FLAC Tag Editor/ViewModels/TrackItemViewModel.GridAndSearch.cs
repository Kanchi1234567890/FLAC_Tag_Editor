using System;
using System.Collections.Generic;
using System.Globalization;
using FLAC_Tag_Editor.Models;
using FLAC_Tag_Editor.Services.Interfaces;

namespace FLAC_Tag_Editor.ViewModels;

/// <summary>
/// DataGrid セルへの値適用結果。
/// </summary>
public enum GridCellApplyResult
{
    Applied,
    SkippedReadOnly,
    SkippedInvalid
}

/// <summary>
/// 1トラックに対する検索・置換の適用結果。
/// </summary>
public sealed record TrackReplaceOutcome(int ReplacedFieldCount, int MatchCount, bool SkippedInvalidFileName);

public sealed partial class TrackItemViewModel
{
    /// <summary>
    /// 指定されたグループ化基準に対応するグループヘッダ表示用キー文字列を返す。
    /// </summary>
    public string GetGroupKey(TrackGridGroupingKey groupingKey, string? emptyGroupLabel = null)
    {
        var fallbackLabel = string.IsNullOrEmpty(emptyGroupLabel)
            ? TrackGridGroupingExtensions.GetEmptyGroupLabel(groupingKey)
            : emptyGroupLabel;

        return groupingKey.Kind switch
        {
            TrackGridGroupingKind.None => string.Empty,
            TrackGridGroupingKind.Album => NormalizeGroupText(Album, fallbackLabel),
            TrackGridGroupingKind.Folder => NormalizeGroupText(DirectoryPath, fallbackLabel),
            TrackGridGroupingKind.AlbumArtist => NormalizeGroupText(AlbumArtist, fallbackLabel),
            TrackGridGroupingKind.Artist => NormalizeGroupText(Artist, fallbackLabel),
            TrackGridGroupingKind.Genre => NormalizeGroupText(Genre, fallbackLabel),
            TrackGridGroupingKind.Year => Year > 0 ? Year.ToString(CultureInfo.InvariantCulture) : fallbackLabel,
            TrackGridGroupingKind.CustomTag => NormalizeGroupText(GetCustomTagValue(groupingKey.CustomTagKey), fallbackLabel),
            _ => fallbackLabel
        };
    }

    /// <summary>
    /// 指定列へ貼り付け値を適用する。読み取り専用列や書式不正値は書き込みをスキップする。
    /// </summary>
    public GridCellApplyResult ApplyGridCellValue(TrackGridColumnId columnId, string rawValue)
    {
        if (_disposed || !columnId.IsEditable)
        {
            return GridCellApplyResult.SkippedReadOnly;
        }

        var normalized = rawValue ?? string.Empty;

        switch (columnId.Kind)
        {
            case TrackGridColumnKind.Track:
                if (!TrackValueFormatRules.TryParseCounter(normalized, out _, out _))
                {
                    return GridCellApplyResult.SkippedInvalid;
                }

                TrackDisplay = normalized;
                return GridCellApplyResult.Applied;

            case TrackGridColumnKind.Title:
                Title = TrackValueFormatRules.NormalizeSingleLineText(normalized);
                return GridCellApplyResult.Applied;

            case TrackGridColumnKind.Artist:
                Artist = TrackValueFormatRules.NormalizeSingleLineText(normalized);
                return GridCellApplyResult.Applied;

            case TrackGridColumnKind.Album:
                Album = TrackValueFormatRules.NormalizeSingleLineText(normalized);
                return GridCellApplyResult.Applied;

            case TrackGridColumnKind.AlbumArtist:
                AlbumArtist = TrackValueFormatRules.NormalizeSingleLineText(normalized);
                return GridCellApplyResult.Applied;

            case TrackGridColumnKind.Disc:
                if (!TrackValueFormatRules.TryParseCounter(normalized, out _, out _))
                {
                    return GridCellApplyResult.SkippedInvalid;
                }

                DiscDisplay = normalized;
                return GridCellApplyResult.Applied;

            case TrackGridColumnKind.Year:
                var trimmedYear = normalized.Trim();
                if (trimmedYear.Length > 0
                    && !uint.TryParse(trimmedYear, NumberStyles.None, CultureInfo.InvariantCulture, out _))
                {
                    return GridCellApplyResult.SkippedInvalid;
                }

                YearText = trimmedYear;
                return GridCellApplyResult.Applied;

            case TrackGridColumnKind.Genre:
                Genre = TrackValueFormatRules.NormalizeSingleLineText(normalized);
                return GridCellApplyResult.Applied;

            case TrackGridColumnKind.Comment:
                Comment = normalized;
                return GridCellApplyResult.Applied;

            case TrackGridColumnKind.CustomTag:
                if (string.IsNullOrWhiteSpace(columnId.CustomTagKey))
                {
                    return GridCellApplyResult.SkippedReadOnly;
                }

                return SetCustomTagValue(columnId.CustomTagKey, TrackValueFormatRules.NormalizeSingleLineText(normalized))
                    ? GridCellApplyResult.Applied
                    : GridCellApplyResult.SkippedReadOnly;

            default:
                return GridCellApplyResult.SkippedReadOnly;
        }
    }

    /// <summary>
    /// ReplayGain 解析用の入力スナップショットを生成する（現在編集中のアルバム情報を反映）。
    /// </summary>
    public ReplayGainTrackInput ToReplayGainInput()
    {
        return new ReplayGainTrackInput(
            FilePath: FilePath,
            FileName: FileName,
            DirectoryPath: DirectoryPath,
            Album: Album,
            AlbumArtist: AlbumArtist,
            SampleRate: _originalTrack.SampleRate,
            BitsPerSample: _originalTrack.BitsPerSample,
            Channels: _originalTrack.Channels,
            HasReplayGainTags: HasReplayGainTags);
    }

    /// <summary>
    /// ファイル名書式置換ダイアログ用の入力スナップショットを生成する（現在編集中のファイル名・標準タグ・独自タグを反映）。
    /// </summary>
    public FilenameFormatTrackInput ToFilenameFormatInput()
    {
        var customTagMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var field in DefinedCustomTags)
        {
            if (!string.IsNullOrWhiteSpace(field.Key) && !string.IsNullOrEmpty(field.Value))
            {
                customTagMap[field.Key.Trim()] = field.Value;
            }
        }

        foreach (var item in UnregisteredCustomTags)
        {
            var trimmedKey = item.Key?.Trim();
            if (!string.IsNullOrEmpty(trimmedKey)
                && !string.IsNullOrEmpty(item.Value)
                && !customTagMap.ContainsKey(trimmedKey))
            {
                customTagMap[trimmedKey] = item.Value;
            }
        }

        return new FilenameFormatTrackInput
        {
            OriginalFilePath = FilePath,
            DirectoryPath = DirectoryPath,
            CurrentFileName = FileName,
            Title = Title,
            Artist = Artist,
            Album = Album,
            AlbumArtist = AlbumArtist,
            Year = Year,
            TrackNumber = TrackNumber,
            TrackCount = TrackCount,
            DiscNumber = DiscNumber,
            DiscCount = DiscCount,
            Genre = Genre,
            Comment = Comment,
            CustomTags = customTagMap
        };
    }

    /// <summary>
    /// ファイル名書式置換の確定結果を未保存状態（<see cref="FileName"/>）として適用する。
    /// </summary>
    public bool ApplyFormattedFileName(string newFileName)
    {
        if (_disposed || string.IsNullOrWhiteSpace(newFileName))
        {
            return false;
        }

        if (string.Equals(FileName, newFileName, StringComparison.Ordinal))
        {
            return false;
        }

        var validation = FlacFileNameValidator.Validate(newFileName);
        if (!validation.IsValid)
        {
            return false;
        }

        FileName = newFileName;
        return true;
    }

    /// <summary>
    /// 検索条件に一致する総件数を返す。
    /// </summary>
    public int CountSearchMatches(SearchReplaceQuery query, ITextSearchReplaceService searchReplaceService)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(searchReplaceService);

        if (_disposed || !query.HasSearchPattern)
        {
            return 0;
        }

        var total = 0;

        if (query.IncludesTarget(SearchReplaceTarget.FileName))
        {
            total += searchReplaceService.CountMatches(FileName, query, isFileName: true);
        }

        if (query.IncludesTarget(SearchReplaceTarget.Title))
        {
            total += searchReplaceService.CountMatches(Title, query);
        }

        if (query.IncludesTarget(SearchReplaceTarget.Artist))
        {
            total += searchReplaceService.CountMatches(Artist, query);
        }

        if (query.IncludesTarget(SearchReplaceTarget.Album))
        {
            total += searchReplaceService.CountMatches(Album, query);
        }

        if (query.IncludesTarget(SearchReplaceTarget.AlbumArtist))
        {
            total += searchReplaceService.CountMatches(AlbumArtist, query);
        }

        if (query.IncludesTarget(SearchReplaceTarget.Genre))
        {
            total += searchReplaceService.CountMatches(Genre, query);
        }

        if (query.IncludesTarget(SearchReplaceTarget.Comment))
        {
            total += searchReplaceService.CountMatches(Comment, query);
        }

        if (query.IncludesCustomTags)
        {
            foreach (var field in DefinedCustomTags)
            {
                if (query.ShouldProcessDefinedCustomTag(field.Key, field.Definition.IsSearchable)
                    && !string.IsNullOrEmpty(field.Value))
                {
                    total += searchReplaceService.CountMatches(field.Value, query);
                }
            }

            foreach (var customTag in UnregisteredCustomTags)
            {
                if (query.MatchesCustomTagKey(customTag.Key))
                {
                    total += searchReplaceService.CountMatches(customTag.Value, query);
                }
            }
        }

        return total;
    }

    /// <summary>
    /// 置換一覧プレビュー項目を生成する（変更が生じる項目のみ）。
    /// </summary>
    public IReadOnlyList<SearchReplacePreviewItem> BuildReplacePreviews(
        SearchReplaceQuery query,
        ITextSearchReplaceService searchReplaceService,
        out string? proposedFileName)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(searchReplaceService);

        proposedFileName = null;
        if (_disposed || !query.HasSearchPattern)
        {
            return [];
        }

        var items = new List<SearchReplacePreviewItem>();

        if (query.IncludesTarget(SearchReplaceTarget.FileName))
        {
            var result = searchReplaceService.Replace(FileName, query, isFileName: true);
            if (result.IsChanged)
            {
                var validation = searchReplaceService.ValidateFileName(result.ReplacedText);
                if (validation.IsValid)
                {
                    proposedFileName = result.ReplacedText;
                }

                items.Add(new SearchReplacePreviewItem
                {
                    TrackFilePath = FilePath,
                    TrackDisplayName = FileName,
                    FieldTarget = SearchReplaceTarget.FileName,
                    FieldDisplayName = SearchReplaceTargetCatalog.FileNameDisplayName,
                    BeforeValue = FileName,
                    AfterValue = result.ReplacedText,
                    MatchCount = result.MatchCount,
                    WarningMessage = validation.IsValid ? null : validation.ErrorMessage
                });
            }
        }

        AddSingleLineTagPreview(items, SearchReplaceTarget.Title, SearchReplaceTargetCatalog.TitleDisplayName, Title, query, searchReplaceService);
        AddSingleLineTagPreview(items, SearchReplaceTarget.Artist, SearchReplaceTargetCatalog.ArtistDisplayName, Artist, query, searchReplaceService);
        AddSingleLineTagPreview(items, SearchReplaceTarget.Album, SearchReplaceTargetCatalog.AlbumDisplayName, Album, query, searchReplaceService);
        AddSingleLineTagPreview(items, SearchReplaceTarget.AlbumArtist, SearchReplaceTargetCatalog.AlbumArtistDisplayName, AlbumArtist, query, searchReplaceService);
        AddSingleLineTagPreview(items, SearchReplaceTarget.Genre, SearchReplaceTargetCatalog.GenreDisplayName, Genre, query, searchReplaceService);

        if (query.IncludesTarget(SearchReplaceTarget.Comment))
        {
            var result = searchReplaceService.Replace(Comment, query);
            if (result.IsChanged)
            {
                items.Add(new SearchReplacePreviewItem
                {
                    TrackFilePath = FilePath,
                    TrackDisplayName = FileName,
                    FieldTarget = SearchReplaceTarget.Comment,
                    FieldDisplayName = SearchReplaceTargetCatalog.CommentDisplayName,
                    BeforeValue = Comment,
                    AfterValue = result.ReplacedText,
                    MatchCount = result.MatchCount
                });
            }
        }

        if (query.IncludesCustomTags)
        {
            var fieldTarget = query.Target == SearchReplaceTarget.SpecificCustomTag
                ? SearchReplaceTarget.SpecificCustomTag
                : SearchReplaceTarget.CustomTags;

            foreach (var field in DefinedCustomTags)
            {
                if (!query.ShouldProcessDefinedCustomTag(field.Key, field.Definition.IsSearchable)
                    || string.IsNullOrEmpty(field.Value))
                {
                    continue;
                }

                var result = searchReplaceService.Replace(field.Value, query);
                if (!result.IsChanged)
                {
                    continue;
                }

                items.Add(new SearchReplacePreviewItem
                {
                    TrackFilePath = FilePath,
                    TrackDisplayName = FileName,
                    FieldTarget = fieldTarget,
                    FieldDisplayName = SearchReplaceTargetCatalog.FormatCustomTagFieldDisplayName(field.Definition.Key, field.Definition.Label),
                    BeforeValue = field.Value,
                    AfterValue = result.ReplacedText,
                    MatchCount = result.MatchCount
                });
            }

            foreach (var customTag in UnregisteredCustomTags)
            {
                if (!query.MatchesCustomTagKey(customTag.Key))
                {
                    continue;
                }

                var result = searchReplaceService.Replace(customTag.Value, query);
                if (!result.IsChanged)
                {
                    continue;
                }

                items.Add(new SearchReplacePreviewItem
                {
                    TrackFilePath = FilePath,
                    TrackDisplayName = FileName,
                    FieldTarget = fieldTarget,
                    FieldDisplayName = SearchReplaceTargetCatalog.FormatCustomTagFieldDisplayName(customTag.Key),
                    BeforeValue = customTag.Value,
                    AfterValue = result.ReplacedText,
                    MatchCount = result.MatchCount
                });
            }
        }

        return items;
    }

    /// <summary>
    /// 検索・置換条件をこのトラックへ適用する（未保存状態へ反映）。
    /// </summary>
    public TrackReplaceOutcome ApplySearchReplace(
        SearchReplaceQuery query,
        ITextSearchReplaceService searchReplaceService,
        bool allowFileNameReplace = true)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(searchReplaceService);

        if (_disposed || !query.HasSearchPattern)
        {
            return new TrackReplaceOutcome(0, 0, false);
        }

        var replacedFields = 0;
        var totalMatches = 0;
        var skippedInvalidFileName = false;

        if (query.IncludesTarget(SearchReplaceTarget.FileName))
        {
            var result = searchReplaceService.Replace(FileName, query, isFileName: true);
            if (result.IsChanged)
            {
                var validation = searchReplaceService.ValidateFileName(result.ReplacedText);
                if (allowFileNameReplace && validation.IsValid)
                {
                    FileName = result.ReplacedText;
                    replacedFields++;
                    totalMatches += result.MatchCount;
                }
                else
                {
                    skippedInvalidFileName = true;
                }
            }
        }

        ApplySingleLineTagReplace(SearchReplaceTarget.Title, Title, v => Title = v, query, searchReplaceService, ref replacedFields, ref totalMatches);
        ApplySingleLineTagReplace(SearchReplaceTarget.Artist, Artist, v => Artist = v, query, searchReplaceService, ref replacedFields, ref totalMatches);
        ApplySingleLineTagReplace(SearchReplaceTarget.Album, Album, v => Album = v, query, searchReplaceService, ref replacedFields, ref totalMatches);
        ApplySingleLineTagReplace(SearchReplaceTarget.AlbumArtist, AlbumArtist, v => AlbumArtist = v, query, searchReplaceService, ref replacedFields, ref totalMatches);
        ApplySingleLineTagReplace(SearchReplaceTarget.Genre, Genre, v => Genre = v, query, searchReplaceService, ref replacedFields, ref totalMatches);

        if (query.IncludesTarget(SearchReplaceTarget.Comment))
        {
            var result = searchReplaceService.Replace(Comment, query);
            if (result.IsChanged)
            {
                Comment = result.ReplacedText;
                replacedFields++;
                totalMatches += result.MatchCount;
            }
        }

        if (query.IncludesCustomTags)
        {
            foreach (var field in DefinedCustomTags)
            {
                if (!query.ShouldProcessDefinedCustomTag(field.Key, field.Definition.IsSearchable)
                    || string.IsNullOrEmpty(field.Value))
                {
                    continue;
                }

                var result = searchReplaceService.Replace(field.Value, query);
                if (result.IsChanged)
                {
                    field.Value = result.ReplacedText;
                    replacedFields++;
                    totalMatches += result.MatchCount;
                }
            }

            foreach (var customTag in UnregisteredCustomTags)
            {
                if (!query.MatchesCustomTagKey(customTag.Key))
                {
                    continue;
                }

                var result = searchReplaceService.Replace(customTag.Value, query);
                if (result.IsChanged)
                {
                    customTag.Value = result.ReplacedText;
                    replacedFields++;
                    totalMatches += result.MatchCount;
                }
            }
        }

        return new TrackReplaceOutcome(replacedFields, totalMatches, skippedInvalidFileName);
    }

    private static string NormalizeGroupText(string? value, string fallbackLabel)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? fallbackLabel : trimmed;
    }

    private void AddSingleLineTagPreview(
        List<SearchReplacePreviewItem> items,
        SearchReplaceTarget fieldTarget,
        string fieldLabel,
        string currentValue,
        SearchReplaceQuery query,
        ITextSearchReplaceService searchReplaceService)
    {
        if (!query.IncludesTarget(fieldTarget))
        {
            return;
        }

        var result = searchReplaceService.Replace(currentValue, query);
        if (result.MatchCount == 0)
        {
            return;
        }

        var normalizedAfter = TrackValueFormatRules.NormalizeSingleLineText(result.ReplacedText);
        if (string.Equals(currentValue, normalizedAfter, StringComparison.Ordinal))
        {
            return;
        }

        items.Add(new SearchReplacePreviewItem
        {
            TrackFilePath = FilePath,
            TrackDisplayName = FileName,
            FieldTarget = fieldTarget,
            FieldDisplayName = fieldLabel,
            BeforeValue = currentValue,
            AfterValue = normalizedAfter,
            MatchCount = result.MatchCount
        });
    }

    private static void ApplySingleLineTagReplace(
        SearchReplaceTarget fieldTarget,
        string currentValue,
        Action<string> setter,
        SearchReplaceQuery query,
        ITextSearchReplaceService searchReplaceService,
        ref int replacedFields,
        ref int totalMatches)
    {
        if (!query.IncludesTarget(fieldTarget))
        {
            return;
        }

        var result = searchReplaceService.Replace(currentValue, query);
        if (result.MatchCount == 0)
        {
            return;
        }

        var normalizedAfter = TrackValueFormatRules.NormalizeSingleLineText(result.ReplacedText);
        if (string.Equals(currentValue, normalizedAfter, StringComparison.Ordinal))
        {
            return;
        }

        setter(normalizedAfter);
        replacedFields++;
        totalMatches += result.MatchCount;
    }
}
