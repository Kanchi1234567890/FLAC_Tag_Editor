using System;
using System.IO;
using TomlSettings;
using TomlSettings.Exceptions;
using TomlSettings.Serialization;
using TomlSettings.Storage;

namespace FLAC_Tag_Editor.Services.Implementations;

/// <summary>
/// TOML 設定ストア（<c>settings.toml</c> / <c>custom_tags.toml</c> / <c>filename_formats.toml</c>）の共通初期化および読み込みエラー整形ヘルパー。
/// </summary>
internal static class TomlSettingsStoreHelper
{
    public static ISettingsStore<T> CreateFixedPathStore<T>(string filePath)
        where T : class, new()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        var serializerOptions = new TomlynSettingsSerializerOptions
        {
            AppendTrailingNewLine = true,
            UseInlineArrayOfTables = true
        };

        var serializer = new TomlynSettingsSerializer<T>(serializerOptions);
        var fileStoreOptions = new FileSettingsStoreOptions
        {
            CreateDirectoryIfNotExists = true,
            OverwriteExistingFile = true
        };

        var fileStore = new FileSettingsStore<T>(serializer, fileStoreOptions);
        return new FixedPathSettingsStore<T>(fileStore, filePath);
    }

    public static bool IsFileNotFound(Exception? exception)
    {
        return exception is SettingsFileNotFoundException
            or SettingsNotFoundException
            or FileNotFoundException;
    }

    public static string BuildLoadErrorMessage(Exception? exception)
    {
        return exception switch
        {
            SettingsParseException parseEx when parseEx.Line.HasValue =>
                $"TOML構文エラー ({parseEx.Line.Value}行目): {parseEx.ParseErrorDetails}",
            SettingsParseException parseEx =>
                $"TOML構文エラー: {parseEx.ParseErrorDetails}",
            SettingsStorageException storageEx =>
                storageEx.InnerException?.Message ?? storageEx.Message,
            not null => exception.Message,
            _ => "不明な読み込みエラーが発生しました。"
        };
    }
}
