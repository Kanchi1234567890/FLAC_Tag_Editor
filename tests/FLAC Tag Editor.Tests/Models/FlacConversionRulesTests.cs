using System.IO;
using FLAC_Tag_Editor.Models;
using Xunit;

namespace FLAC_Tag_Editor.Tests.Models;

public sealed class FlacConversionRulesTests
{
    [Theory]
    [InlineData(-5, 0)]
    [InlineData(0, 0)]
    [InlineData(8, 8)]
    [InlineData(12, 12)]
    [InlineData(99, 12)]
    public void ClampCompressionLevel_ClampsBetweenZeroAndTwelve(int input, int expected)
    {
        Assert.Equal(expected, FlacConversionRules.ClampCompressionLevel(input));
    }

    [Theory]
    [InlineData(0, false, false, 0)]
    [InlineData(3, false, false, 3)]
    [InlineData(3, true, false, 6)]
    [InlineData(3, false, true, 6)]
    [InlineData(3, true, true, 9)]
    public void CalculateTotalProgressSteps_ComputesExpectedStepCounts(
        int itemCount,
        bool applyReplayGain,
        bool deleteSource,
        int expectedTotalSteps)
    {
        var options = new FlacConversionOptions
        {
            ApplyReplayGain = applyReplayGain,
            DeleteSourceAfterConversion = deleteSource
        };

        Assert.Equal(expectedTotalSteps, FlacConversionRules.CalculateTotalProgressSteps(itemCount, options));
    }

    [Fact]
    public void ResolveParallelism_AutoAndExplicitModes_RespectBounds()
    {
        Assert.Equal(1, FlacConversionRules.ResolveParallelism(0, processorCount: 1));
        Assert.Equal(2, FlacConversionRules.ResolveParallelism(0, processorCount: 4));
        Assert.Equal(4, FlacConversionRules.ResolveParallelism(0, processorCount: 16));

        Assert.Equal(1, FlacConversionRules.ResolveParallelism(1, processorCount: 16));
        Assert.Equal(8, FlacConversionRules.ResolveParallelism(8, processorCount: 4));
        Assert.Equal(16, FlacConversionRules.ResolveParallelism(64, processorCount: 4));
    }

    [Theory]
    [InlineData("pcm_s16le", true)]
    [InlineData("pcm_s24le", true)]
    [InlineData("dsd_lsbf_planar", true)]
    [InlineData("alac", true)]
    [InlineData("wavpack", true)]
    [InlineData("ape", true)]
    [InlineData("mp3", false)]
    [InlineData("aac", false)]
    [InlineData("vorbis", false)]
    [InlineData("opus", false)]
    [InlineData("", false)]
    public void IsLosslessCodec_ClassifiesLosslessAndLossyAccurately(string codecName, bool expected)
    {
        Assert.Equal(expected, FlacConversionRules.IsLosslessCodec(codecName));
    }

    [Fact]
    public void ResolveTargetBitDepth_AutoMode_Keeps24BitOnlyForLossless24BitPlusSources()
    {
        var lossless24Probe = new FfmpegAudioProbeInfo("pcm_s24le", "s32", 96_000, 24, IsLosslessSource: true);
        var lossless32Probe = new FfmpegAudioProbeInfo("pcm_f32le", "flt", 48_000, 32, IsLosslessSource: true);
        var lossless16Probe = new FfmpegAudioProbeInfo("pcm_s16le", "s16", 44_100, 16, IsLosslessSource: true);
        var lossyFloatProbe = new FfmpegAudioProbeInfo("mp3", "fltp", 44_100, 16, IsLosslessSource: false);
        var videoAacProbe = new FfmpegAudioProbeInfo("aac", "fltp", 48_000, 16, IsLosslessSource: false);

        Assert.Equal(24, FlacConversionRules.ResolveTargetBitDepth(
            FlacConversionBitDepthMode.Auto, MediaSourceKind.ConvertibleAudio, @"C:\Music\hi.wav", lossless24Probe));
        Assert.Equal(24, FlacConversionRules.ResolveTargetBitDepth(
            FlacConversionBitDepthMode.Auto, MediaSourceKind.ConvertibleAudio, @"C:\Music\float.wav", lossless32Probe));
        Assert.Equal(16, FlacConversionRules.ResolveTargetBitDepth(
            FlacConversionBitDepthMode.Auto, MediaSourceKind.ConvertibleAudio, @"C:\Music\cd.wav", lossless16Probe));
        Assert.Equal(16, FlacConversionRules.ResolveTargetBitDepth(
            FlacConversionBitDepthMode.Auto, MediaSourceKind.ConvertibleAudio, @"C:\Music\song.mp3", lossyFloatProbe));
        Assert.Equal(16, FlacConversionRules.ResolveTargetBitDepth(
            FlacConversionBitDepthMode.Auto, MediaSourceKind.ConvertibleVideo, @"C:\Videos\live.mp4", videoAacProbe));

        // プローブ失敗時のフォールバック: DSF/DFF は 24-bit、通常音声・動画は 16-bit
        Assert.Equal(24, FlacConversionRules.ResolveTargetBitDepth(
            FlacConversionBitDepthMode.Auto, MediaSourceKind.ConvertibleAudio, @"C:\Music\track.dsf", probe: null));
        Assert.Equal(16, FlacConversionRules.ResolveTargetBitDepth(
            FlacConversionBitDepthMode.Auto, MediaSourceKind.ConvertibleAudio, @"C:\Music\track.wav", probe: null));
        Assert.Equal(16, FlacConversionRules.ResolveTargetBitDepth(
            FlacConversionBitDepthMode.Auto, MediaSourceKind.ConvertibleVideo, @"C:\Videos\movie.mkv", probe: null));

        // 明示指定モード
        Assert.Equal(16, FlacConversionRules.ResolveTargetBitDepth(
            FlacConversionBitDepthMode.Bit16, MediaSourceKind.ConvertibleAudio, @"C:\Music\hi.wav", lossless24Probe));
        Assert.Equal(24, FlacConversionRules.ResolveTargetBitDepth(
            FlacConversionBitDepthMode.Bit24, MediaSourceKind.ConvertibleVideo, @"C:\Videos\live.mp4", videoAacProbe));
    }

    [Fact]
    public void ResolveTargetSampleRateHz_HandlesOriginalDsdFallbackAndExplicitRates()
    {
        var normalProbe = new FfmpegAudioProbeInfo("pcm_s24le", "s32", 96_000, 24, IsLosslessSource: true);
        var dsd64Probe = new FfmpegAudioProbeInfo("dsd_lsbf_planar", "fltp", 2_822_400, 24, IsLosslessSource: true);
        var dsd48MultipleProbe = new FfmpegAudioProbeInfo("dsd_lsbf_planar", "fltp", 3_072_000, 24, IsLosslessSource: true);

        Assert.Null(FlacConversionRules.ResolveTargetSampleRateHz(FlacConversionSampleRateMode.Original, normalProbe));
        Assert.Equal(176_400, FlacConversionRules.ResolveTargetSampleRateHz(FlacConversionSampleRateMode.Original, dsd64Probe));
        Assert.Equal(192_000, FlacConversionRules.ResolveTargetSampleRateHz(FlacConversionSampleRateMode.Original, dsd48MultipleProbe));
        Assert.Equal(44_100, FlacConversionRules.ResolveTargetSampleRateHz(FlacConversionSampleRateMode.Hz44100, normalProbe));
        Assert.Equal(48_000, FlacConversionRules.ResolveTargetSampleRateHz(FlacConversionSampleRateMode.Hz48000, normalProbe));
        Assert.Equal(96_000, FlacConversionRules.ResolveTargetSampleRateHz(FlacConversionSampleRateMode.Hz96000, normalProbe));
    }

    [Fact]
    public void CountDistinctSourceRoots_NormalizesCaseAndSeparators_AndIgnoresEmptyOrInvalidRoots()
    {
        Assert.Equal(0, FlacConversionRules.CountDistinctSourceRoots([]));

        var itemsWithoutValidRoots = new[]
        {
            new ConvertibleMediaItem(@"C:\Music\01.wav", MediaSourceKind.ConvertibleAudio, SourceRootDirectoryPath: null),
            new ConvertibleMediaItem(@"C:\Music\02.wav", MediaSourceKind.ConvertibleAudio, SourceRootDirectoryPath: "   "),
            new ConvertibleMediaItem(@"C:\Music\03.wav", MediaSourceKind.ConvertibleAudio, SourceRootDirectoryPath: "C:\0Invalid")
        };
        Assert.Equal(0, FlacConversionRules.CountDistinctSourceRoots(itemsWithoutValidRoots));

        var itemsWithDuplicatesAndMultipleRoots = new[]
        {
            new ConvertibleMediaItem(@"C:\Music\AlbumA\01.wav", MediaSourceKind.ConvertibleAudio, @"C:\Music\AlbumA"),
            new ConvertibleMediaItem(@"C:\Music\AlbumA\02.wav", MediaSourceKind.ConvertibleAudio, @"c:\music\albuma\"),
            new ConvertibleMediaItem(@"D:\Videos\Live\01.mp4", MediaSourceKind.ConvertibleVideo, @"D:\Videos\Live"),
            new ConvertibleMediaItem(@"C:\Music\Single.wav", MediaSourceKind.ConvertibleAudio, SourceRootDirectoryPath: null)
        };
        Assert.Equal(2, FlacConversionRules.CountDistinctSourceRoots(itemsWithDuplicatesAndMultipleRoots));
    }

    [Fact]
    public void BuildOutputDirectoryPath_SupportsSameAsSourceAndCustomDirectoryWithSubfolderPreservation()
    {
        var item = new ConvertibleMediaItem(
            @"C:\Library\Rock\AlbumA\Disc1\01.wav",
            MediaSourceKind.ConvertibleAudio,
            SourceRootDirectoryPath: @"C:\Library\Rock");

        var sameAsSourceOptions = new FlacConversionOptions
        {
            OutputDirectoryMode = FlacConversionOutputDirectoryMode.SameAsSource
        };
        Assert.Equal(
            Path.GetFullPath(@"C:\Library\Rock\AlbumA\Disc1"),
            FlacConversionRules.BuildOutputDirectoryPath(item, sameAsSourceOptions));

        // 単一ルートフォルダ + サブフォルダ構造を維持
        var customPreserveSingleRoot = new FlacConversionOptions
        {
            OutputDirectoryMode = FlacConversionOutputDirectoryMode.CustomDirectory,
            CustomOutputDirectory = @"D:\Converted",
            PreserveSubfolderStructure = true
        };
        Assert.Equal(
            Path.GetFullPath(@"D:\Converted\AlbumA\Disc1"),
            FlacConversionRules.BuildOutputDirectoryPath(item, customPreserveSingleRoot, distinctSourceRootCount: 1));

        // 複数ルートフォルダ混在時 + サブフォルダ構造を維持 -> ルートフォルダ名 (Rock) も付与して衝突回避
        Assert.Equal(
            Path.GetFullPath(@"D:\Converted\Rock\AlbumA\Disc1"),
            FlacConversionRules.BuildOutputDirectoryPath(item, customPreserveSingleRoot, distinctSourceRootCount: 2));

        // サブフォルダ構造を維持しないフラット出力
        var customFlat = customPreserveSingleRoot with { PreserveSubfolderStructure = false };
        Assert.Equal(
            Path.GetFullPath(@"D:\Converted"),
            FlacConversionRules.BuildOutputDirectoryPath(item, customFlat, distinctSourceRootCount: 2));
    }

    [Fact]
    public void BuildFfmpegEncodeArguments_IncludesSafeAudioOnlyFlagsBitDepthAndCompression()
    {
        var args24 = FlacConversionRules.BuildFfmpegEncodeArguments(
            inputFilePath: @"C:\Videos\Live Concert.mp4",
            tempOutputFlacPath: @"C:\Videos\.tmp_01.flac",
            compressionLevel: 8,
            targetBitDepth: 24,
            targetSampleRateHz: 48_000,
            preserveMetadata: true);

        Assert.Contains("-vn", args24);
        Assert.Contains("-sn", args24);
        Assert.Contains("-dn", args24);
        Assert.Contains("0:a:0", args24);
        Assert.Contains("s32", args24);
        Assert.Contains("24", args24);
        Assert.Contains("48000", args24);
        Assert.Equal(@"C:\Videos\.tmp_01.flac", args24[^1]);

        var args16NoMeta = FlacConversionRules.BuildFfmpegEncodeArguments(
            inputFilePath: @"C:\Music\01.mp3",
            tempOutputFlacPath: @"C:\Music\.tmp_01.flac",
            compressionLevel: 5,
            targetBitDepth: 16,
            targetSampleRateHz: null,
            preserveMetadata: false);

        Assert.Contains("s16", args16NoMeta);
        Assert.DoesNotContain("-bits_per_raw_sample", args16NoMeta);
        Assert.DoesNotContain("-ar", args16NoMeta);
        Assert.Contains("-1", args16NoMeta);
    }

    [Fact]
    public void CanSafelyDeleteSourceFile_EnforcesAllThreeStrictSafetyConditions()
    {
        const string sourceWav = @"C:\Music\01.wav";
        const string outputFlac = @"C:\Music\01.flac";

        // 3条件すべて満たす -> true
        Assert.True(FlacConversionRules.CanSafelyDeleteSourceFile(
            sourceWav,
            outputFlac,
            ffmpegSucceeded: true,
            conversionStatus: FlacConversionItemStatus.Converted,
            outputFileExists: true,
            outputFileSizeBytes: 1024,
            applyReplayGain: true,
            replayGainWriteSucceeded: true));

        // 条件①違反: FFmpeg 失敗 / 0バイト / 未存在 / スキップ
        Assert.False(FlacConversionRules.CanSafelyDeleteSourceFile(
            sourceWav, outputFlac, ffmpegSucceeded: false, FlacConversionItemStatus.Failed, true, 1024, false, false));
        Assert.False(FlacConversionRules.CanSafelyDeleteSourceFile(
            sourceWav, outputFlac, ffmpegSucceeded: true, FlacConversionItemStatus.Converted, true, 0, false, false));
        Assert.False(FlacConversionRules.CanSafelyDeleteSourceFile(
            sourceWav, outputFlac, ffmpegSucceeded: true, FlacConversionItemStatus.Converted, false, 1024, false, false));
        Assert.False(FlacConversionRules.CanSafelyDeleteSourceFile(
            sourceWav, outputFlac, ffmpegSucceeded: true, FlacConversionItemStatus.SkippedConflict, true, 1024, false, false));

        // 条件②違反: ReplayGain 適用指定ありなのに書き込み失敗
        Assert.False(FlacConversionRules.CanSafelyDeleteSourceFile(
            sourceWav, outputFlac, ffmpegSucceeded: true, FlacConversionItemStatus.Converted, true, 1024,
            applyReplayGain: true, replayGainWriteSucceeded: false));

        // 条件③違反: 入出力同一パス、または入力が .flac
        Assert.False(FlacConversionRules.CanSafelyDeleteSourceFile(
            outputFlac, outputFlac, ffmpegSucceeded: true, FlacConversionItemStatus.Converted, true, 1024, false, false));
        Assert.False(FlacConversionRules.CanSafelyDeleteSourceFile(
            @"C:\Music\Other.FLAC", outputFlac, ffmpegSucceeded: true, FlacConversionItemStatus.Converted, true, 1024, false, false));
    }
}
