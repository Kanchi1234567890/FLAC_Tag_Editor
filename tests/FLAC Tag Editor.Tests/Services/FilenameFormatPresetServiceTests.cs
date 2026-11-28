using System;
using System.IO;
using System.Threading.Tasks;
using FLAC_Tag_Editor.Models;
using FLAC_Tag_Editor.Services.Implementations;
using Xunit;

namespace FLAC_Tag_Editor.Tests.Services;

public sealed class FilenameFormatPresetServiceTests
{
    [Fact]
    public async Task LoadAsync_WhenFileDoesNotExist_ReturnsDefaultPresetsWithoutError()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"flac-tag-editor-format-presets-{Guid.NewGuid():N}");
        var filePath = Path.Combine(tempDir, "filename_formats.toml");

        try
        {
            using var service = new FilenameFormatPresetService(filePath);
            var loaded = await service.LoadAsync();

            Assert.False(loaded.IsLoadedFromFile);
            Assert.False(loaded.HasLoadError);
            Assert.NotEmpty(loaded.Presets);
            Assert.Equal(loaded.Presets[0].Id, loaded.SelectedPresetId);
            Assert.Equal(InvalidFileNameCharMode.ConvertToFullWidth, loaded.InvalidCharMode);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task SaveAndLoadAsync_RoundTripsPresetsSegmentsSelectionAndInvalidCharMode()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"flac-tag-editor-format-presets-{Guid.NewGuid():N}");
        var filePath = Path.Combine(tempDir, "filename_formats.toml");

        try
        {
            var customPreset = new FilenameFormatPreset(
                Id: "custom-preset-1",
                Name: "カスタム書式",
                Segments:
                [
                    FilenameFormatSegment.ForStandardTag(FilenameStandardTagKind.DiscNumber, 2),
                    FilenameFormatSegment.ForLiteral("-"),
                    FilenameFormatSegment.ForStandardTag(FilenameStandardTagKind.TrackNumber, 3),
                    FilenameFormatSegment.ForLiteral(" "),
                    FilenameFormatSegment.ForCustomTag("LYRICIST"),
                    FilenameFormatSegment.ForLiteral(" - "),
                    FilenameFormatSegment.ForStandardTag(FilenameStandardTagKind.Title)
                ]);

            using var service = new FilenameFormatPresetService(filePath);
            await service.SaveAsync(
                presets: [customPreset],
                selectedPresetId: customPreset.Id,
                invalidCharMode: InvalidFileNameCharMode.ReplaceWithUnderscore);

            Assert.True(File.Exists(filePath));

            var loaded = await service.LoadAsync();
            Assert.True(loaded.IsLoadedFromFile);
            Assert.False(loaded.HasLoadError);
            Assert.Equal(InvalidFileNameCharMode.ReplaceWithUnderscore, loaded.InvalidCharMode);
            Assert.Equal("custom-preset-1", loaded.SelectedPresetId);
            var preset = Assert.Single(loaded.Presets);
            Assert.Equal("カスタム書式", preset.Name);
            Assert.Equal(7, preset.Segments.Count);
            Assert.Equal(FilenameFormatSegmentKind.StandardTag, preset.Segments[0].Kind);
            Assert.Equal(FilenameStandardTagKind.DiscNumber, preset.Segments[0].StandardTag);
            Assert.Equal(2, preset.Segments[0].ZeroPadDigits);
            Assert.Equal(FilenameFormatSegmentKind.CustomTag, preset.Segments[4].Kind);
            Assert.Equal("LYRICIST", preset.Segments[4].CustomTagKey);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task LoadAsync_WhenTomlIsMalformed_ReturnsFallbackDefaultsWithLoadError()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"flac-tag-editor-format-presets-{Guid.NewGuid():N}");
        var filePath = Path.Combine(tempDir, "filename_formats.toml");

        try
        {
            Directory.CreateDirectory(tempDir);
            await File.WriteAllTextAsync(filePath, "selected_preset_id = [broken");

            using var service = new FilenameFormatPresetService(filePath);
            var loaded = await service.LoadAsync();

            Assert.False(loaded.IsLoadedFromFile);
            Assert.True(loaded.HasLoadError);
            Assert.False(string.IsNullOrWhiteSpace(loaded.ErrorMessage));
            Assert.NotEmpty(loaded.Presets);
            Assert.Equal(InvalidFileNameCharMode.ConvertToFullWidth, loaded.InvalidCharMode);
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
