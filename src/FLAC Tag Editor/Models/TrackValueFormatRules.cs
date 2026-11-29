using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace FLAC_Tag_Editor.Models;

/// <summary>
/// トラックのタグ値（数値・カウンタ・単一行文字列）および技術情報（ファイルサイズ・時間・オーディオ仕様）の純粋な変換・整形ルール。
/// </summary>
public static class TrackValueFormatRules
{
    public const char CounterSeparator = '/';
    public const string MissingCounterPlaceholder = "-";

    private const double BytesPerKilobyte = 1024.0;
    private const double BytesPerMegabyte = 1024.0 * 1024.0;
    private const double HzPerKilohertz = 1000.0;

    public static string FormatByteSize(long bytes)
    {
        if (bytes >= BytesPerMegabyte)
        {
            return $"{bytes / BytesPerMegabyte:F2} MB";
        }

        if (bytes >= BytesPerKilobyte)
        {
            return $"{bytes / BytesPerKilobyte:F1} KB";
        }

        return $"{bytes} B";
    }

    public static string FormatTrackDuration(TimeSpan duration)
    {
        return duration.TotalHours >= 1
            ? duration.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture)
            : duration.ToString(@"mm\:ss", CultureInfo.InvariantCulture);
    }

    public static string FormatAudioSpec(int sampleRate, int bitsPerSample, int channels, int bitrate)
    {
        var parts = new List<string>(4);
        if (sampleRate > 0)
        {
            var khz = sampleRate / HzPerKilohertz;
            parts.Add($"{khz:0.#} kHz");
        }

        if (bitsPerSample > 0)
        {
            parts.Add($"{bitsPerSample}-bit");
        }

        if (channels > 0)
        {
            parts.Add($"{channels}ch");
        }

        if (bitrate > 0)
        {
            parts.Add($"{bitrate} kbps");
        }

        return string.Join(" / ", parts);
    }

    public static string FormatUIntOrEmpty(uint value)
    {
        return value > 0 ? value.ToString(CultureInfo.InvariantCulture) : string.Empty;
    }

    public static string NormalizeSingleLineText(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        return value
            .Replace("\r\n", " ", StringComparison.Ordinal)
            .Replace('\n', ' ')
            .Replace('\r', ' ');
    }

    public static string SanitizeNumericText(string? input, out uint parsed)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            parsed = 0;
            return string.Empty;
        }

        var digits = new string(input.Where(char.IsAsciiDigit).ToArray());
        if (digits.Length == 0)
        {
            parsed = 0;
            return string.Empty;
        }

        if (uint.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out parsed))
        {
            return digits;
        }

        parsed = uint.MaxValue;
        return uint.MaxValue.ToString(CultureInfo.InvariantCulture);
    }

    public static uint ParseUIntOrZero(string? text)
    {
        SanitizeNumericText(text, out var parsed);
        return parsed;
    }

    public static bool TryParseCounter(string? raw, out uint number, out uint total)
    {
        number = 0;
        total = 0;

        if (string.IsNullOrWhiteSpace(raw))
        {
            return true;
        }

        var trimmed = raw.Trim();
        var parts = trimmed.Split(CounterSeparator);
        if (parts.Length == 1)
        {
            return TryParseCounterPart(parts[0], out number);
        }

        if (parts.Length == 2)
        {
            return TryParseCounterPart(parts[0], out number)
                   && TryParseCounterPart(parts[1], out total);
        }

        return false;
    }

    public static string FormatCounter(uint number, uint total, bool padTwoDigits)
    {
        if (number == 0 && total == 0)
        {
            return string.Empty;
        }

        var format = padTwoDigits ? "D2" : "D";
        var numText = number > 0
            ? number.ToString(format, CultureInfo.InvariantCulture)
            : MissingCounterPlaceholder;
        return total > 0
            ? $"{numText}{CounterSeparator}{total.ToString(format, CultureInfo.InvariantCulture)}"
            : numText;
    }

    private static bool TryParseCounterPart(string part, out uint value)
    {
        var trimmed = part.Trim();
        if (trimmed.Length == 0 || string.Equals(trimmed, MissingCounterPlaceholder, StringComparison.Ordinal))
        {
            value = 0;
            return true;
        }

        return uint.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }
}
