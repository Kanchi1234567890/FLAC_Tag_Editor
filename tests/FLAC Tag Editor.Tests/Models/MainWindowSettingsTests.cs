using System;
using System.IO;
using System.Threading.Tasks;
using FLAC_Tag_Editor.Models;
using FLAC_Tag_Editor.Services.Implementations;
using Xunit;

namespace FLAC_Tag_Editor.Tests.Models;

public sealed class MainWindowSettingsTests
{
    [Fact]
    public void CreateDefault_ReturnsMaximizedWithDefaultDimensions()
    {
        var settings = MainWindowSettings.CreateDefault();

        Assert.True(settings.IsMaximized);
        Assert.Equal(MainWindowSettings.DefaultWidth, settings.Width);
        Assert.Equal(MainWindowSettings.DefaultHeight, settings.Height);
    }

    [Theory]
    [InlineData(double.NaN, MainWindowSettings.DefaultWidth)]
    [InlineData(double.PositiveInfinity, MainWindowSettings.DefaultWidth)]
    [InlineData(double.NegativeInfinity, MainWindowSettings.DefaultWidth)]
    [InlineData(0.0, MainWindowSettings.MinWidth)]
    [InlineData(500.0, MainWindowSettings.MinWidth)]
    [InlineData(1123.6, 1124.0)]
    [InlineData(20000.0, MainWindowSettings.MaxDimension)]
    public void ClampWidth_NormalizesValue(double input, double expected)
    {
        Assert.Equal(expected, MainWindowSettings.ClampWidth(input));
    }

    [Theory]
    [InlineData(double.NaN, MainWindowSettings.DefaultHeight)]
    [InlineData(double.PositiveInfinity, MainWindowSettings.DefaultHeight)]
    [InlineData(double.NegativeInfinity, MainWindowSettings.DefaultHeight)]
    [InlineData(-10.0, MainWindowSettings.MinHeight)]
    [InlineData(300.0, MainWindowSettings.MinHeight)]
    [InlineData(680.4, 680.0)]
    [InlineData(15000.0, MainWindowSettings.MaxDimension)]
    public void ClampHeight_NormalizesValue(double input, double expected)
    {
        Assert.Equal(expected, MainWindowSettings.ClampHeight(input));
    }

    [Fact]
    public async Task AppSettingsService_RoundTripsMainWindowSettings()
    {
        var tempDir = CreateTempDirectory();
        var filePath = Path.Combine(tempDir, "settings.toml");
        try
        {
            using (var writer = new AppSettingsService(filePath))
            {
                var settings = AppSettings.CreateDefault();
                settings.MainWindow = new MainWindowSettings
                {
                    Width = 1140,
                    Height = 680,
                    IsMaximized = false
                };

                await writer.SaveAsync(settings);
            }

            using (var reader = new AppSettingsService(filePath))
            {
                var loaded = await reader.LoadAsync();

                Assert.True(loaded.IsLoadedFromFile);
                Assert.False(loaded.HasLoadError);
                Assert.NotNull(loaded.Settings.MainWindow);
                Assert.Equal(1140, loaded.Settings.MainWindow.Width);
                Assert.Equal(680, loaded.Settings.MainWindow.Height);
                Assert.False(loaded.Settings.MainWindow.IsMaximized);
            }
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    [Fact]
    public async Task AppSettingsService_WhenMainWindowSectionMissing_UsesDefaultMaximized()
    {
        var tempDir = CreateTempDirectory();
        var filePath = Path.Combine(tempDir, "settings.toml");
        try
        {
            await File.WriteAllTextAsync(
                filePath,
                """
                [audio_player]
                volume = 0.75
                is_muted = false
                """);

            using var service = new AppSettingsService(filePath);
            var loaded = await service.LoadAsync();

            Assert.True(loaded.IsLoadedFromFile);
            Assert.False(loaded.HasLoadError);
            Assert.NotNull(loaded.Settings.MainWindow);
            Assert.True(loaded.Settings.MainWindow.IsMaximized);
            Assert.Equal(MainWindowSettings.DefaultWidth, loaded.Settings.MainWindow.Width);
            Assert.Equal(MainWindowSettings.DefaultHeight, loaded.Settings.MainWindow.Height);
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    private static string CreateTempDirectory()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"FlacTagEditorTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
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
            // テスト後片付け失敗は無視
        }
    }
}
