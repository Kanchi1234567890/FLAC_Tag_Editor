using System;
using System.Collections.Generic;
using System.Linq;

namespace FLAC_Tag_Editor.Models;

/// <summary>
/// アプリケーション全体の設定ルートモデル（TOML 永続化対象・UI非依存POCO）。
/// </summary>
public sealed class AppSettings
{
    public MainWindowSettings MainWindow { get; set; } = MainWindowSettings.CreateDefault();
    public TrackGridSettings TrackGrid { get; set; } = new();
    public DetailPaneSettings DetailPane { get; set; } = new();
    public AudioPlayerSettings AudioPlayer { get; set; } = new();
    public ReplayGainSettings ReplayGain { get; set; } = new();
    public FlacConversionSettings FlacConversion { get; set; } = FlacConversionSettings.CreateDefault();

    /// <summary>
    /// 既定値で初期化された <see cref="AppSettings"/> を生成する。
    /// </summary>
    public static AppSettings CreateDefault()
    {
        return new AppSettings
        {
            MainWindow = MainWindowSettings.CreateDefault(),
            TrackGrid = TrackGridSettings.CreateDefault(),
            DetailPane = DetailPaneSettings.CreateDefault(),
            AudioPlayer = AudioPlayerSettings.CreateDefault(),
            ReplayGain = ReplayGainSettings.CreateDefault(),
            FlacConversion = FlacConversionSettings.CreateDefault()
        };
    }
}

/// <summary>
/// メインウィンドウの表示状態・通常表示時サイズの永続化設定モデル。
/// </summary>
public sealed class MainWindowSettings
{
    public const double DefaultWidth = 1280.0;
    public const double DefaultHeight = 760.0;
    public const double MinWidth = 1000.0;
    public const double MinHeight = 540.0;
    public const double MaxDimension = 10000.0;
    public const bool DefaultIsMaximized = true;

    public double Width { get; set; } = DefaultWidth;
    public double Height { get; set; } = DefaultHeight;
    public bool IsMaximized { get; set; } = DefaultIsMaximized;

    public static MainWindowSettings CreateDefault()
    {
        return new MainWindowSettings
        {
            Width = DefaultWidth,
            Height = DefaultHeight,
            IsMaximized = DefaultIsMaximized
        };
    }

    public static double ClampWidth(double width)
    {
        if (!double.IsFinite(width))
        {
            return DefaultWidth;
        }

        return Math.Clamp(Math.Round(width), MinWidth, MaxDimension);
    }

    public static double ClampHeight(double height)
    {
        if (!double.IsFinite(height))
        {
            return DefaultHeight;
        }

        return Math.Clamp(Math.Round(height), MinHeight, MaxDimension);
    }
}

/// <summary>
/// ReplayGain 計算および FLAC 変換で共有する FFmpeg 実行ファイル設定モデル。
/// </summary>
public sealed class ReplayGainSettings
{
    /// <summary>
    /// 明示指定された FFmpeg 実行ファイルパス（空欄時はアプリフォルダ・環境変数 PATH から自動検出）。
    /// </summary>
    public string FfmpegPath { get; set; } = string.Empty;

    public static ReplayGainSettings CreateDefault()
    {
        return new ReplayGainSettings
        {
            FfmpegPath = string.Empty
        };
    }
}

/// <summary>
/// 非FLAC音声・動画の FLAC 変換ダイアログ用の永続化設定モデル。
/// 誤削除防止のため、「元ファイルを削除する」の ON/OFF 状態自体は永続化せず（常に OFF で起動）、
/// 削除方式（ごみ箱／完全削除）および変換オプションのみを記憶する。
/// </summary>
public sealed class FlacConversionSettings
{
    public int CompressionLevel { get; set; } = FlacConversionRules.DefaultCompressionLevel;
    public string BitDepthMode { get; set; } = nameof(FlacConversionBitDepthMode.Auto);
    public string SampleRateMode { get; set; } = nameof(FlacConversionSampleRateMode.Original);
    public string OutputDirectoryMode { get; set; } = nameof(FlacConversionOutputDirectoryMode.SameAsSource);
    public string CustomOutputDirectory { get; set; } = string.Empty;
    public bool PreserveSubfolderStructure { get; set; } = true;
    public string ConflictMode { get; set; } = nameof(FlacConversionConflictMode.Skip);
    public bool PreserveMetadata { get; set; } = true;
    public bool PreserveArtwork { get; set; } = true;
    public int MaxParallelism { get; set; }
    public bool ApplyReplayGain { get; set; }
    public string ReplayGainMode { get; set; } = nameof(ReplayGainCalculationMode.TrackAndAlbum);
    public string ReplayGainAlbumGrouping { get; set; } = nameof(ReplayGainAlbumGroupingMode.ByAlbumTag);
    public string SourceDeletionMode { get; set; } = nameof(FlacSourceDeletionMode.RecycleBin);
    public bool AutoAppendToTrackList { get; set; } = true;

    public static FlacConversionSettings CreateDefault()
    {
        return new FlacConversionSettings();
    }

    public FlacConversionBitDepthMode GetParsedBitDepthMode() =>
        Enum.TryParse<FlacConversionBitDepthMode>(BitDepthMode, ignoreCase: true, out var parsed)
            ? parsed
            : FlacConversionBitDepthMode.Auto;

    public FlacConversionSampleRateMode GetParsedSampleRateMode() =>
        Enum.TryParse<FlacConversionSampleRateMode>(SampleRateMode, ignoreCase: true, out var parsed)
            ? parsed
            : FlacConversionSampleRateMode.Original;

    public FlacConversionOutputDirectoryMode GetParsedOutputDirectoryMode() =>
        Enum.TryParse<FlacConversionOutputDirectoryMode>(OutputDirectoryMode, ignoreCase: true, out var parsed)
            ? parsed
            : FlacConversionOutputDirectoryMode.SameAsSource;

    public FlacConversionConflictMode GetParsedConflictMode() =>
        Enum.TryParse<FlacConversionConflictMode>(ConflictMode, ignoreCase: true, out var parsed)
            ? parsed
            : FlacConversionConflictMode.Skip;

    public ReplayGainCalculationMode GetParsedReplayGainMode() =>
        Enum.TryParse<ReplayGainCalculationMode>(ReplayGainMode, ignoreCase: true, out var parsed)
            ? parsed
            : ReplayGainCalculationMode.TrackAndAlbum;

    public ReplayGainAlbumGroupingMode GetParsedReplayGainAlbumGrouping() =>
        Enum.TryParse<ReplayGainAlbumGroupingMode>(ReplayGainAlbumGrouping, ignoreCase: true, out var parsed)
            ? parsed
            : ReplayGainAlbumGroupingMode.ByAlbumTag;

    public FlacSourceDeletionMode GetParsedSourceDeletionMode() =>
        Enum.TryParse<FlacSourceDeletionMode>(SourceDeletionMode, ignoreCase: true, out var parsed)
            ? parsed
            : FlacSourceDeletionMode.RecycleBin;

    public int GetNormalizedCompressionLevel() =>
        FlacConversionRules.ClampCompressionLevel(CompressionLevel);

    public int GetNormalizedMaxParallelism() =>
        MaxParallelism <= 0
            ? 0
            : FlacConversionRules.ResolveParallelism(MaxParallelism);
}

/// <summary>
/// 簡易 FLAC プレーヤーの永続化設定モデル。
/// </summary>
public sealed class AudioPlayerSettings
{
    public const double MinVolume = 0.0;
    public const double MaxVolume = 1.0;
    public const double DefaultVolume = 0.8;

    public double Volume { get; set; } = DefaultVolume;
    public bool IsMuted { get; set; }

    public static AudioPlayerSettings CreateDefault()
    {
        return new AudioPlayerSettings
        {
            Volume = DefaultVolume,
            IsMuted = false
        };
    }

    public static double ClampVolume(double volume)
    {
        if (double.IsNaN(volume) || double.IsInfinity(volume))
        {
            return DefaultVolume;
        }

        return Math.Clamp(volume, MinVolume, MaxVolume);
    }
}

/// <summary>
/// トラック一覧 DataGrid の表示設定モデル。
/// </summary>
public sealed class TrackGridSettings
{
    public string GroupBy { get; set; } = TrackGridGroupingKey.NoneSettingKey;
    public string TsvPasteReadOnlyColumnMode { get; set; } = TsvPasteReadOnlyColumnModeExtensions.DefaultSettingKey;
    public List<TrackGridColumnSettings> Columns { get; set; } = [];

    public static TrackGridSettings CreateDefault()
    {
        return new TrackGridSettings
        {
            GroupBy = TrackGridGroupingKey.NoneSettingKey,
            TsvPasteReadOnlyColumnMode = TsvPasteReadOnlyColumnModeExtensions.DefaultSettingKey,
            Columns = TrackGridColumnKindExtensions.AllDefinitions
                .Select(def => new TrackGridColumnSettings
                {
                    Key = def.Key,
                    IsVisible = def.DefaultVisible,
                    DisplayIndex = def.DefaultDisplayIndex,
                    Width = def.DefaultWidth
                })
                .ToList()
        };
    }
}

/// <summary>
/// トラック一覧 DataGrid の 1 列分の永続化設定。
/// </summary>
public sealed class TrackGridColumnSettings
{
    public string Key { get; set; } = string.Empty;
    public bool IsVisible { get; set; } = true;
    public int DisplayIndex { get; set; }
    public double Width { get; set; }
}

/// <summary>
/// 右ペイン（詳細パネル）の表示項目設定モデル。
/// </summary>
public sealed class DetailPaneSettings
{
    public List<DetailPaneFieldSettings> Fields { get; set; } = [];

    public static DetailPaneSettings CreateDefault()
    {
        return new DetailPaneSettings
        {
            Fields = DetailPaneFieldKindExtensions.AllDefinitions
                .Select(def => new DetailPaneFieldSettings
                {
                    Key = def.Key,
                    IsVisible = def.DefaultVisible
                })
                .ToList()
        };
    }
}

/// <summary>
/// 右ペイン表示項目 1 件分の永続化設定。
/// </summary>
public sealed class DetailPaneFieldSettings
{
    public string Key { get; set; } = string.Empty;
    public bool IsVisible { get; set; } = true;
}

/// <summary>
/// 設定ファイルの読み込み結果。
/// </summary>
public sealed record AppSettingsLoadResult(
    AppSettings Settings,
    bool IsLoadedFromFile,
    bool HasLoadError,
    string? ErrorMessage = null);
