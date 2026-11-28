using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FLAC_Tag_Editor.Models;
using FLAC_Tag_Editor.Services.Implementations;
using Xunit;

namespace FLAC_Tag_Editor.Tests.Services;

public sealed class CustomTagDefinitionServiceTests
{
    [Fact]
    public async Task SaveAndLoadAsync_RoundTripsIsSearchableFlags()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"flac-tag-editor-custom-tags-{Guid.NewGuid():N}");
        var filePath = Path.Combine(tempDir, "custom_tags.toml");

        try
        {
            var definitions = new[]
            {
                new CustomTagDefinition("LYRICIST", "作詞者", IsVisible: true, IsSearchable: true),
                new CustomTagDefinition("CATALOGNUMBER", "規格品番", IsVisible: true, IsSearchable: false),
                new CustomTagDefinition("INTERNAL_ID", string.Empty, IsVisible: false, IsSearchable: false)
            };

            using var service = new CustomTagDefinitionService(filePath);
            await service.SaveAsync(definitions);

            Assert.True(File.Exists(filePath));

            var loaded = await service.LoadAsync();
            Assert.True(loaded.IsLoadedFromFile);
            Assert.False(loaded.HasLoadError);
            Assert.Equal(0, loaded.SkippedEntryCount);
            Assert.Equal(definitions, loaded.Definitions);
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
    public async Task LoadAsync_WhenLegacyTomlOmitsIsSearchable_DefaultsIsSearchableToTrue()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"flac-tag-editor-custom-tags-legacy-{Guid.NewGuid():N}");
        var filePath = Path.Combine(tempDir, "custom_tags.toml");

        try
        {
            using var service = new CustomTagDefinitionService(filePath);
            await service.SaveAsync(
            [
                new CustomTagDefinition("LYRICIST", "作詞者", IsVisible: true, IsSearchable: false),
                new CustomTagDefinition("COMPOSER", "作曲者", IsVisible: false, IsSearchable: false)
            ]);

            // 既存の custom_tags.toml を再現するため、IsSearchable / is_searchable フィールドを除去して書き戻す
            var savedLines = await File.ReadAllLinesAsync(filePath);
            var legacyLines = savedLines
                .Where(line => !line.Contains("searchable", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            Assert.True(legacyLines.Length < savedLines.Length, "保存された TOML に IsSearchable フィールドが含まれている前提です。");
            await File.WriteAllLinesAsync(filePath, legacyLines);

            var loaded = await service.LoadAsync();
            Assert.True(loaded.IsLoadedFromFile);
            Assert.False(loaded.HasLoadError);
            Assert.Equal(2, loaded.Definitions.Count);
            Assert.Equal(new CustomTagDefinition("LYRICIST", "作詞者", IsVisible: true, IsSearchable: true), loaded.Definitions[0]);
            Assert.Equal(new CustomTagDefinition("COMPOSER", "作曲者", IsVisible: false, IsSearchable: true), loaded.Definitions[1]);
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
