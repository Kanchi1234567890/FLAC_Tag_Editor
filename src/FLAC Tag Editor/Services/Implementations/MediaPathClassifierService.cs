using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FLAC_Tag_Editor.Models;
using FLAC_Tag_Editor.Services.Interfaces;

namespace FLAC_Tag_Editor.Services.Implementations;

/// <summary>
/// ローカルのファイル・フォルダパス群を再帰走査してFLACと非FLAC変換対象メディアに振り分けるサービス実装。
/// </summary>
public sealed class MediaPathClassifierService : IMediaPathClassifierService
{
    private const string AllFilesSearchPattern = "*";

    public Task<DroppedMediaClassificationResult> ClassifyPathsAsync(
        IEnumerable<string> paths,
        bool includeSubdirectories = true,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(paths);

        var snapshot = paths.ToList();
        if (snapshot.Count == 0)
        {
            return Task.FromResult(new DroppedMediaClassificationResult());
        }

        return Task.Run(
            () => ClassifyInternal(snapshot, includeSubdirectories, cancellationToken),
            cancellationToken);
    }

    private static DroppedMediaClassificationResult ClassifyInternal(
        IReadOnlyList<string> rawPaths,
        bool includeSubdirectories,
        CancellationToken cancellationToken)
    {
        var flacSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var convertibleByPath = new Dictionary<string, ConvertibleMediaItem>(StringComparer.OrdinalIgnoreCase);
        var unsupportedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var validSourcePaths = new List<string>();
        var validSourceSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var missingPathCount = 0;

        var enumerationOptions = new EnumerationOptions
        {
            RecurseSubdirectories = includeSubdirectories,
            IgnoreInaccessible = true,
            MatchCasing = MatchCasing.CaseInsensitive
        };

        foreach (var rawPath in rawPaths)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (string.IsNullOrWhiteSpace(rawPath))
            {
                continue;
            }

            if (!TryNormalizeFullPath(rawPath, out var normalizedPath))
            {
                missingPathCount++;
                continue;
            }

            if (Directory.Exists(normalizedPath))
            {
                if (validSourceSet.Add(normalizedPath))
                {
                    validSourcePaths.Add(normalizedPath);
                }

                IEnumerable<string> files;
                try
                {
                    files = Directory.EnumerateFiles(normalizedPath, AllFilesSearchPattern, enumerationOptions);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    missingPathCount++;
                    continue;
                }

                foreach (var file in files)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (TryNormalizeFullPath(file, out var normalizedFile))
                    {
                        ClassifySingleFile(
                            normalizedFile,
                            sourceRootDirectoryPath: normalizedPath,
                            flacSet,
                            convertibleByPath,
                            unsupportedSet);
                    }
                }
            }
            else if (File.Exists(normalizedPath))
            {
                if (validSourceSet.Add(normalizedPath))
                {
                    validSourcePaths.Add(normalizedPath);
                }

                ClassifySingleFile(
                    normalizedPath,
                    sourceRootDirectoryPath: null,
                    flacSet,
                    convertibleByPath,
                    unsupportedSet);
            }
            else
            {
                missingPathCount++;
            }
        }

        var sortedFlacPaths = flacSet
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var sortedConvertibleItems = convertibleByPath.Values
            .OrderBy(item => item.FilePath, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var sortedConvertiblePaths = sortedConvertibleItems
            .Select(item => item.FilePath)
            .ToList();

        return new DroppedMediaClassificationResult
        {
            FlacFilePaths = sortedFlacPaths,
            ConvertibleItems = sortedConvertibleItems,
            ConvertibleMediaFilePaths = sortedConvertiblePaths,
            ValidSourcePaths = validSourcePaths,
            UnsupportedFileCount = unsupportedSet.Count,
            MissingPathCount = missingPathCount
        };
    }

    private static void ClassifySingleFile(
        string normalizedFilePath,
        string? sourceRootDirectoryPath,
        HashSet<string> flacSet,
        Dictionary<string, ConvertibleMediaItem> convertibleByPath,
        HashSet<string> unsupportedSet)
    {
        var kind = MediaFileFormatCatalog.ClassifyByPath(normalizedFilePath);
        switch (kind)
        {
            case MediaSourceKind.Flac:
                flacSet.Add(normalizedFilePath);
                break;

            case MediaSourceKind.ConvertibleAudio:
            case MediaSourceKind.ConvertibleVideo:
                if (!convertibleByPath.TryGetValue(normalizedFilePath, out var existing))
                {
                    convertibleByPath[normalizedFilePath] = new ConvertibleMediaItem(
                        normalizedFilePath,
                        kind,
                        sourceRootDirectoryPath);
                }
                else if (sourceRootDirectoryPath is not null
                         && (existing.SourceRootDirectoryPath is null
                             || sourceRootDirectoryPath.Length < existing.SourceRootDirectoryPath.Length))
                {
                    convertibleByPath[normalizedFilePath] = existing with
                    {
                        SourceRootDirectoryPath = sourceRootDirectoryPath
                    };
                }

                break;

            default:
                unsupportedSet.Add(normalizedFilePath);
                break;
        }
    }

    private static bool TryNormalizeFullPath(string path, out string normalizedPath)
    {
        try
        {
            var fullPath = Path.GetFullPath(path.Trim());
            normalizedPath = Path.TrimEndingDirectorySeparator(fullPath);
            return !string.IsNullOrWhiteSpace(normalizedPath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            normalizedPath = string.Empty;
            return false;
        }
    }
}
