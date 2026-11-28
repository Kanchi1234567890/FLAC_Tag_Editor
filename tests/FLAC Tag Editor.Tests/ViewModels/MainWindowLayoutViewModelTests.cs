using System;
using System.IO;
using System.Threading.Tasks;
using FLAC_Tag_Editor.Models;
using FLAC_Tag_Editor.Services.Implementations;
using FLAC_Tag_Editor.ViewModels;
using Xunit;

namespace FLAC_Tag_Editor.Tests.ViewModels;

public sealed class MainWindowLayoutViewModelTests
{
    [Fact]
    public async Task LoadAsync_WhenSettingsFileMissing_UsesDefaultMaximizedAndRaisesPlacementRequested()
    {
        var tempDir = CreateTempDirectory();
        var filePath = Path.Combine(tempDir, "settings.toml");
        try
        {
            using var service = new AppSettingsService(filePath);
            using var vm = new MainWindowLayoutViewModel(service);
            var placementRequestedCount = 0;
            vm.PlacementRequested += (_, _) => placementRequestedCount++;

            await vm.LoadAsync();

            Assert.True(vm.IsInitialized);
            Assert.True(vm.IsMaximized);
            Assert.Equal(MainWindowSettings.DefaultWidth, vm.NormalWidth);
            Assert.Equal(MainWindowSettings.DefaultHeight, vm.NormalHeight);
            Assert.Equal(1, placementRequestedCount);
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    [Fact]
    public async Task LoadAsync_WhenSettingsFileExists_AppliesSavedPlacement()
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
                    Width = 1080,
                    Height = 640,
                    IsMaximized = false
                };
                await writer.SaveAsync(settings);
            }

            using var service = new AppSettingsService(filePath);
            using var vm = new MainWindowLayoutViewModel(service);
            var placementRequestedCount = 0;
            vm.PlacementRequested += (_, _) => placementRequestedCount++;

            await vm.LoadAsync();

            Assert.True(vm.IsInitialized);
            Assert.False(vm.IsMaximized);
            Assert.Equal(1080, vm.NormalWidth);
            Assert.Equal(640, vm.NormalHeight);
            Assert.Equal(1, placementRequestedCount);
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    [Fact]
    public void UpdateFromWindow_BeforeInitialization_IsIgnored()
    {
        var tempDir = CreateTempDirectory();
        var filePath = Path.Combine(tempDir, "settings.toml");
        try
        {
            using var service = new AppSettingsService(filePath);
            using var vm = new MainWindowLayoutViewModel(service);

            vm.UpdateFromWindow(1000, 600, isMaximized: false, immediate: true);
            vm.FlushPendingSaveSync();

            Assert.True(vm.IsMaximized);
            Assert.Equal(MainWindowSettings.DefaultWidth, vm.NormalWidth);
            Assert.Equal(MainWindowSettings.DefaultHeight, vm.NormalHeight);
            Assert.False(File.Exists(filePath));
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    [Fact]
    public async Task UpdateFromWindow_WhenMaximized_PreservesNormalDimensions()
    {
        var tempDir = CreateTempDirectory();
        var filePath = Path.Combine(tempDir, "settings.toml");
        try
        {
            using var service = new AppSettingsService(filePath);
            using var vm = new MainWindowLayoutViewModel(service);
            await vm.LoadAsync();

            // 通常表示でサイズ変更
            vm.UpdateFromWindow(1120, 690, isMaximized: false);
            // 最大化（モニタサイズ 1920x1080 が渡されても通常サイズは上書きしない）
            vm.UpdateFromWindow(1920, 1080, isMaximized: true);
            vm.FlushPendingSaveSync();

            Assert.True(vm.IsMaximized);
            Assert.Equal(1120, vm.NormalWidth);
            Assert.Equal(690, vm.NormalHeight);

            using var verifier = new AppSettingsService(filePath);
            var loaded = await verifier.LoadAsync();
            Assert.True(loaded.IsLoadedFromFile);
            Assert.True(loaded.Settings.MainWindow.IsMaximized);
            Assert.Equal(1120, loaded.Settings.MainWindow.Width);
            Assert.Equal(690, loaded.Settings.MainWindow.Height);
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    [Fact]
    public async Task UpdateFromWindow_WhenNormalResized_DebouncesAndPersistsOnFlush()
    {
        var tempDir = CreateTempDirectory();
        var filePath = Path.Combine(tempDir, "settings.toml");
        try
        {
            using var service = new AppSettingsService(filePath);
            using var vm = new MainWindowLayoutViewModel(service);
            await vm.LoadAsync();

            vm.UpdateFromWindow(1050, 620, isMaximized: false);
            vm.UpdateFromWindow(1180, 710, isMaximized: false);
            vm.FlushPendingSaveSync();

            Assert.False(vm.IsMaximized);
            Assert.Equal(1180, vm.NormalWidth);
            Assert.Equal(710, vm.NormalHeight);

            using var verifier = new AppSettingsService(filePath);
            var loaded = await verifier.LoadAsync();
            Assert.True(loaded.IsLoadedFromFile);
            Assert.False(loaded.Settings.MainWindow.IsMaximized);
            Assert.Equal(1180, loaded.Settings.MainWindow.Width);
            Assert.Equal(710, loaded.Settings.MainWindow.Height);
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
