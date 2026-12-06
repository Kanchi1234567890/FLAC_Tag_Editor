using System;
using System.IO;
using FLAC_Tag_Editor.Services.Implementations;
using Xunit;

namespace FLAC_Tag_Editor.Tests.Services;

public sealed class FfmpegProcessServiceTests
{
    [Fact]
    public void TryParseAudioStreamInfo_ParsesPcm24AndAlac24AsLossless24Bit()
    {
        const string pcm24Output = """
            Input #0, wav, from 'C:\Music\01.wav':
              Duration: 00:03:45.12, bitrate: 4608 kb/s
              Stream #0:0: Audio: pcm_s24le ([1][0][0][0] / 0x0001), 96000 Hz, 2 channels, s32 (24 bit), 4608 kb/s
            """;

        Assert.True(FfmpegProcessService.TryParseAudioStreamInfo(pcm24Output, out var pcmInfo));
        Assert.NotNull(pcmInfo);
        Assert.Equal("pcm_s24le", pcmInfo!.CodecName);
        Assert.Equal("s32", pcmInfo.SampleFormat);
        Assert.Equal(96_000, pcmInfo.SampleRateHz);
        Assert.Equal(24, pcmInfo.EffectiveBitsPerSample);
        Assert.True(pcmInfo.IsLosslessSource);

        const string alacOutput = """
            Input #0, mov,mp4,m4a,3gp,3g2,mj2, from 'C:\Music\01.m4a':
              Stream #0:0[0x1](und): Audio: alac (alac / 0x63616C61), 48000 Hz, stereo, s32p (24 bit), 1650 kb/s (default)
            """;

        Assert.True(FfmpegProcessService.TryParseAudioStreamInfo(alacOutput, out var alacInfo));
        Assert.NotNull(alacInfo);
        Assert.Equal("alac", alacInfo!.CodecName);
        Assert.Equal("s32p", alacInfo.SampleFormat);
        Assert.Equal(48_000, alacInfo.SampleRateHz);
        Assert.Equal(24, alacInfo.EffectiveBitsPerSample);
        Assert.True(alacInfo.IsLosslessSource);
    }

    [Fact]
    public void TryParseAudioStreamInfo_ParsesMp3AndVideoAacFloatAsLossy16Bit()
    {
        const string mp3Output = """
            Input #0, mp3, from 'C:\Music\01.mp3':
              Stream #0:0: Audio: mp3 (mp3float), 44100 Hz, stereo, fltp, 320 kb/s
              Stream #0:1: Video: mjpeg (Baseline), yuvj420p(pc, bt470bg/unknown/unknown), 600x600, 90k tbr
            """;

        Assert.True(FfmpegProcessService.TryParseAudioStreamInfo(mp3Output, out var mp3Info));
        Assert.NotNull(mp3Info);
        Assert.Equal("mp3", mp3Info!.CodecName);
        Assert.Equal("fltp", mp3Info.SampleFormat);
        Assert.Equal(44_100, mp3Info.SampleRateHz);
        Assert.Equal(16, mp3Info.EffectiveBitsPerSample);
        Assert.False(mp3Info.IsLosslessSource);

        const string mp4Output = """
            Input #0, mov,mp4,m4a,3gp,3g2,mj2, from 'C:\Videos\live.mp4':
              Stream #0:0[0x1](und): Video: h264 (High) (avc1 / 0x31637661), yuv420p(tv, bt709), 1920x1080, 8000 kb/s, 29.97 fps
              Stream #0:1[0x2](jpn): Audio: aac (LC) (mp4a / 0x6134706D), 48000 Hz, stereo, fltp, 256 kb/s (default)
            """;

        Assert.True(FfmpegProcessService.TryParseAudioStreamInfo(mp4Output, out var aacInfo));
        Assert.NotNull(aacInfo);
        Assert.Equal("aac", aacInfo!.CodecName);
        Assert.Equal(48_000, aacInfo.SampleRateHz);
        Assert.Equal(16, aacInfo.EffectiveBitsPerSample);
        Assert.False(aacInfo.IsLosslessSource);
    }

    [Fact]
    public void TryParseAudioStreamInfo_ParsesDsdStreamAsLossless24BitWithHighSampleRate()
    {
        const string dsdOutput = """
            Input #0, dsf, from 'C:\Music\01.dsf':
              Stream #0:0: Audio: dsd_lsbf_planar, 2822400 Hz, stereo, fltp, 5644 kb/s
            """;

        Assert.True(FfmpegProcessService.TryParseAudioStreamInfo(dsdOutput, out var dsdInfo));
        Assert.NotNull(dsdInfo);
        Assert.Equal("dsd_lsbf_planar", dsdInfo!.CodecName);
        Assert.Equal(2_822_400, dsdInfo.SampleRateHz);
        Assert.Equal(24, dsdInfo.EffectiveBitsPerSample);
        Assert.True(dsdInfo.IsLosslessSource);
    }

    [Fact]
    public void ResolveFfmpegPath_AcceptsExplicitExecutableOrDirectoryAndRejectsMissingPath()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"flac-tag-editor-ffmpeg-path-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var fakeExePath = Path.Combine(tempDir, "ffmpeg.exe");
        File.WriteAllBytes(fakeExePath, [0x4D, 0x5A]);

        try
        {
            var service = new FfmpegProcessService();

            var fromExe = service.ResolveFfmpegPath($"\"{fakeExePath}\"");
            Assert.True(fromExe.Found);
            Assert.False(fromExe.IsAutoDetected);
            Assert.Equal(Path.GetFullPath(fakeExePath), fromExe.ResolvedPath);

            var fromDir = service.ResolveFfmpegPath(tempDir);
            Assert.True(fromDir.Found);
            Assert.Equal(Path.GetFullPath(fakeExePath), fromDir.ResolvedPath);

            var missing = service.ResolveFfmpegPath(Path.Combine(tempDir, "nonexistent", "ffmpeg.exe"));
            Assert.False(missing.Found);
            Assert.Null(missing.ResolvedPath);
            Assert.NotNull(missing.ErrorMessage);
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
