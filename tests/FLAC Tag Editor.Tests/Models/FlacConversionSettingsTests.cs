using System;
using System.IO;
using System.Threading.Tasks;
using FLAC_Tag_Editor.Models;
using FLAC_Tag_Editor.Services.Implementations;
using Xunit;

namespace FLAC_Tag_Editor.Tests.Models;

public sealed class FlacConversionSettingsTests
{
    [Fact]
    public void CreateDefault_UsesExpectedSafeDefaults()
    {
        var defaults = FlacConversionSettings.CreateDefault();

        Assert.Equal(8, defaults.CompressionLevel);
        Assert.Equal(FlacConversionBitDepthMode.Auto, defaults.GetParsedBitDepthMode());
        Assert.Equal(FlacConversionSampleRateMode.Original, defaults.GetParsedSampleRateMode());
        Assert.Equal(FlacConversionOutputDirectoryMode.SameAsSource, defaults.GetParsedOutputDirectoryMode());
        Assert.True(defaults.PreserveSubfolderStructure);
        Assert.Equal(FlacConversionConflictMode.Skip, defaults.GetParsedConflictMode());
        Assert.True(defaults.PreserveMetadata);
        Assert.True(defaults.PreserveArtwork);
        Assert.Equal(0, defaults.MaxParallelism);
        Assert.False(defaults.ApplyReplayGain);
        Assert.Equal(ReplayGainCalculationMode.TrackAndAlbum, defaults.GetParsedReplayGainMode());
        Assert.Equal(ReplayGainAlbumGroupingMode.ByAlbumTag, defaults.GetParsedReplayGainAlbumGrouping());
        Assert.Equal(FlacSourceDeletionMode.RecycleBin, defaults.GetParsedSourceDeletionMode());
        Assert.True(defaults.AutoAppendToTrackList);
    }

    [Theory]
    [InlineData("99")]
    [InlineData("-1")]
    [InlineData("UnknownOption")]
    [InlineData("")]
    public void GetParsedModes_WhenUndefinedNumericOrInvalidString_FallsBackToSafeDefaults(string invalidValue)
    {
        var settings = new FlacConversionSettings
        {
            BitDepthMode = invalidValue,
            SampleRateMode = invalidValue,
            OutputDirectoryMode = invalidValue,
            ConflictMode = invalidValue,
            ReplayGainMode = invalidValue,
            ReplayGainAlbumGrouping = invalidValue,
            SourceDeletionMode = invalidValue
        };

        Assert.Equal(FlacConversionBitDepthMode.Auto, settings.GetParsedBitDepthMode());
        Assert.Equal(FlacConversionSampleRateMode.Original, settings.GetParsedSampleRateMode());
        Assert.Equal(FlacConversionOutputDirectoryMode.SameAsSource, settings.GetParsedOutputDirectoryMode());
        Assert.Equal(FlacConversionConflictMode.Skip, settings.GetParsedConflictMode());
        Assert.Equal(ReplayGainCalculationMode.TrackAndAlbum, settings.GetParsedReplayGainMode());
        Assert.Equal(ReplayGainAlbumGroupingMode.ByAlbumTag, settings.GetParsedReplayGainAlbumGrouping());
        Assert.Equal(FlacSourceDeletionMode.RecycleBin, settings.GetParsedSourceDeletionMode());
    }

    [Fact]
    public async Task AppSettingsService_RoundTripsFlacConversionSettings_AndNeverPersistsDeleteToggle()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"flac-tag-editor-conv-settings-{Guid.NewGuid():N}");
        var settingsPath = Path.Combine(tempDir, "settings.toml");

        try
        {
            using var service = new AppSettingsService(settingsPath);
            await service.UpdateAsync(settings =>
            {
                settings.FlacConversion = new FlacConversionSettings
                {
                    CompressionLevel = 11,
                    BitDepthMode = nameof(FlacConversionBitDepthMode.Bit24),
                    SampleRateMode = nameof(FlacConversionSampleRateMode.Hz48000),
                    OutputDirectoryMode = nameof(FlacConversionOutputDirectoryMode.CustomDirectory),
                    CustomOutputDirectory = @"D:\Music\Out",
                    PreserveSubfolderStructure = false,
                    ConflictMode = nameof(FlacConversionConflictMode.RenameWithNumber),
                    PreserveMetadata = false,
                    PreserveArtwork = false,
                    MaxParallelism = 4,
                    ApplyReplayGain = true,
                    ReplayGainMode = nameof(ReplayGainCalculationMode.TrackOnly),
                    ReplayGainAlbumGrouping = nameof(ReplayGainAlbumGroupingMode.ByFolder),
                    SourceDeletionMode = nameof(FlacSourceDeletionMode.PermanentDelete),
                    AutoAppendToTrackList = false
                };
            });

            var tomlContent = await File.ReadAllTextAsync(settingsPath);
            Assert.DoesNotContain("delete_source_after_conversion", tomlContent, StringComparison.OrdinalIgnoreCase);

            var loaded = await service.LoadAsync();
            Assert.False(loaded.HasLoadError);
            var fc = loaded.Settings.FlacConversion;
            Assert.Equal(11, fc.GetNormalizedCompressionLevel());
            Assert.Equal(FlacConversionBitDepthMode.Bit24, fc.GetParsedBitDepthMode());
            Assert.Equal(FlacConversionSampleRateMode.Hz48000, fc.GetParsedSampleRateMode());
            Assert.Equal(FlacConversionOutputDirectoryMode.CustomDirectory, fc.GetParsedOutputDirectoryMode());
            Assert.Equal(@"D:\Music\Out", fc.CustomOutputDirectory);
            Assert.False(fc.PreserveSubfolderStructure);
            Assert.Equal(FlacConversionConflictMode.RenameWithNumber, fc.GetParsedConflictMode());
            Assert.False(fc.PreserveMetadata);
            Assert.False(fc.PreserveArtwork);
            Assert.Equal(4, fc.GetNormalizedMaxParallelism());
            Assert.True(fc.ApplyReplayGain);
            Assert.Equal(ReplayGainCalculationMode.TrackOnly, fc.GetParsedReplayGainMode());
            Assert.Equal(ReplayGainAlbumGroupingMode.ByFolder, fc.GetParsedReplayGainAlbumGrouping());
            Assert.Equal(FlacSourceDeletionMode.PermanentDelete, fc.GetParsedSourceDeletionMode());
            Assert.False(fc.AutoAppendToTrackList);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
