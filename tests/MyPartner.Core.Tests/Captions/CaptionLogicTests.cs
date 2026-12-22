using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using MyPartner.Core.Bridge;
using MyPartner.Core.Captions;
using MyPartner.Core.Repositories;
using MyPartner.Core.Storage;
using Xunit;

namespace MyPartner.Core.Tests.Captions;

public sealed class CaptionLogicTests : IDisposable
{
    private readonly List<string> _tempDirs = [];

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (string dir in _tempDirs)
        {
            if (Directory.Exists(dir))
            {
                try { Directory.Delete(dir, recursive: true); } catch { }
            }
        }
    }

    [Theory]
    [InlineData("[BLANK_AUDIO]", 0.05, "")]
    [InlineData("[Music] ♪♪", 0.05, "")]
    [InlineData("Thank you for watching.", 0.01, "")]
    [InlineData("Terima kasih telah menonton!", 0.015, "")]
    [InlineData("ご視聴ありがとうございました", 0.01, "")]
    [InlineData("ok ok ok ok ok ok", 0.08, "")]
    [InlineData("thank you thank you thank you thank you", 0.08, "")]
    [InlineData("[Music] Halo semua selamat datang di live hari ini", 0.07, "Halo semua selamat datang di live hari ini")]
    [InlineData("みなさんこんにちは！", 0.08, "みなさんこんにちは！")]
    public void SanitizeTranscript_FiltersHallucinationsAndPreservesSpeech(string raw, double rms, string expected)
    {
        Assert.Equal(expected, CaptionTextCleaner.SanitizeTranscript(raw, rms));
    }

    [Theory]
    [InlineData("indonesian", "id", "ID")]
    [InlineData("English", "en", "EN")]
    [InlineData("japanese", "ja", "JA")]
    [InlineData("zh-CN", "zh-CN", "ZH")]
    [InlineData("auto", "auto", "AUTO")]
    public void NormalizeLanguageCode_AndBadge_MapConsistently(string input, string expectedCode, string expectedBadge)
    {
        Assert.Equal(expectedCode, CaptionTextCleaner.NormalizeLanguageCode(input));
        Assert.Equal(expectedBadge, CaptionTextCleaner.ToLanguageBadge(input));
    }

    [Fact]
    public void AreSameBaseLanguage_DetectsEquivalentBaseCodes()
    {
        Assert.True(CaptionTextCleaner.AreSameBaseLanguage("en", "en-US"));
        Assert.True(CaptionTextCleaner.AreSameBaseLanguage("zh-CN", "zh"));
        Assert.False(CaptionTextCleaner.AreSameBaseLanguage("id", "en"));
        Assert.False(CaptionTextCleaner.AreSameBaseLanguage("auto", "en"));
    }

    [Fact]
    public void FormatSrt_BuildsValidSubRipWithBilingualLines()
    {
        var lines = new[]
        {
            new CaptionLineEntry("1", 10000, "Halo semua", "Hello everyone", "id", "ID", true, 2000, 0.96),
            new CaptionLineEntry("2", 12500, "Terima kasih sudah hadir", "Thank you for coming", "id", "ID", true, 2200, 0.95),
        };

        string srt = CaptionTextCleaner.FormatSrt(lines);
        Assert.Contains("00:00:00,000 --> 00:00:02,000", srt);
        Assert.Contains("Halo semua", srt);
        Assert.Contains("Hello everyone", srt);
        Assert.Contains("2\r\n00:00:02,500 --> 00:00:04,700", srt);
    }

    [Fact]
    public void ConvertToMono16kFloat_Downsamples48kStereoTo16kMonoPreservingAmplitude()
    {
        int srcRate = 48000;
        int frames = 4800; // 100 ms -> expects 1600 mono frames
        float[] interleaved = new float[frames * 2];
        for (int i = 0; i < frames; i++)
        {
            float sample = 0.4f * MathF.Sin(2f * MathF.PI * 220f * i / srcRate);
            interleaved[i * 2] = sample;
            interleaved[(i * 2) + 1] = sample;
        }

        byte[] rawBytes = new byte[interleaved.Length * 4];
        Buffer.BlockCopy(interleaved, 0, rawBytes, 0, rawBytes.Length);

        float[] mono16k = CaptionAudioDsp.ConvertToMono16kFloat(rawBytes, channels: 2, sampleRate: srcRate, isIeeeFloat: true, blockAlign: 8);
        Assert.Equal(1600, mono16k.Length);
        (double rms, _, _) = CaptionAudioDsp.ComputeRmsAndDbfs(mono16k);
        Assert.InRange(rms, 0.20, 0.35);
    }

    [Fact]
    public void MixStreamsSoftClip_AndEncodeWav16k_ProduceValidAudio()
    {
        float[] a = [0.7f, -0.7f, 0.2f];
        float[] b = [0.7f, -0.7f, 0.3f];
        float[] mixed = new float[3];
        CaptionAudioDsp.MixStreamsSoftClip(a, b, mixed);

        Assert.InRange(mixed[0], 0.85f, 1.0f);
        Assert.InRange(mixed[1], -1.0f, -0.85f);
        Assert.Equal(0.5f, mixed[2], 3);

        byte[] wav = CaptionAudioDsp.EncodeWav16kPcm16(mixed);
        Assert.Equal("RIFF", Encoding.ASCII.GetString(wav, 0, 4));
        Assert.Equal("WAVE", Encoding.ASCII.GetString(wav, 8, 4));
        Assert.Equal(44 + 6, wav.Length);
    }

    [Fact]
    public void SpeechUtteranceChunker_IncludesPreRollAndSplitsOnSilencePause()
    {
        var chunker = new SpeechUtteranceChunker(silenceThresholdDb: -35, chunkPauseMs: 300, maxSegmentSeconds: 5.0);

        // 200ms pre-roll low non-silent room tone + 500ms strong voice + 350ms silence
        float[] pre = new float[3200];
        Array.Fill(pre, 0.002f);
        var chunks0 = chunker.AppendSamples(pre, emitInterims: false);
        Assert.Empty(chunks0);

        float[] voice = new float[8000];
        for (int i = 0; i < voice.Length; i++)
        {
            voice[i] = 0.25f * MathF.Sin(2f * MathF.PI * 300f * i / 16000f);
        }
        _ = chunker.AppendSamples(voice, emitInterims: false);

        float[] silence = new float[5600]; // 350 ms > 300 ms pause
        var emitted = chunker.AppendSamples(silence, emitInterims: false);
        Assert.Single(emitted);
        Assert.False(emitted[0].IsInterim);
        // Should include pre-roll + voice + capped trailing silence
        Assert.True(emitted[0].Samples.Length >= voice.Length);
    }

    [Fact]
    public void SpeechUtteranceChunker_SupportsFourSecondPauseWithoutEarlyCut()
    {
        var chunker = new SpeechUtteranceChunker(silenceThresholdDb: -35, chunkPauseMs: 4000, maxSegmentSeconds: 8.0, fastInterimMode: true);

        float[] voice = new float[16000]; // 1.0 s voice
        for (int i = 0; i < voice.Length; i++)
        {
            voice[i] = 0.25f * MathF.Sin(2f * MathF.PI * 300f * i / 16000f);
        }

        _ = chunker.AppendSamples(voice, emitInterims: false);

        // 2.0 s silence should NOT finalize yet when pause target is 4.0 s.
        float[] pause2s = new float[32000];
        var partial = chunker.AppendSamples(pause2s, emitInterims: false);
        Assert.Empty(partial);

        // Total 4.2 s silence finalizes the utterance cleanly.
        float[] pauseRest = new float[35200];
        var finalized = chunker.AppendSamples(pauseRest, emitInterims: false);
        Assert.Single(finalized);
        Assert.False(finalized[0].IsInterim);
    }

    [Fact]
    public void SplitIntoWordChunks_GroupsWordsAndCjkCleanly()
    {
        Assert.Equal(["Halo", "semuanya", "selamat", "datang"], CaptionTextCleaner.SplitIntoWordChunks("Halo semuanya selamat datang", 1));
        Assert.Equal(["Halo semuanya", "selamat datang", "sekarang"], CaptionTextCleaner.SplitIntoWordChunks("Halo semuanya selamat datang sekarang", 2));
        Assert.Equal(["皆さんこ", "んにちは", "！"], CaptionTextCleaner.SplitIntoWordChunks("皆さんこんにちは！", 2));
    }

    [Fact]
    public void NormalizeForSpeech_BoostsQuietAudioWithoutClipping()
    {
        float[] quiet = new float[1600];
        for (int i = 0; i < quiet.Length; i++)
        {
            quiet[i] = 0.02f * MathF.Sin(2f * MathF.PI * 220f * i / 16000f);
        }

        float[] normalized = CaptionAudioDsp.NormalizeForSpeech(quiet);
        (double rmsBefore, _, _) = CaptionAudioDsp.ComputeRmsAndDbfs(quiet);
        (double rmsAfter, _, _) = CaptionAudioDsp.ComputeRmsAndDbfs(normalized);
        Assert.True(rmsAfter > rmsBefore * 4.0);
        Assert.All(normalized, static s => Assert.InRange(s, -0.95f, 0.95f));
    }

    [Fact]
    public void RefineDetectedLanguage_FixesMislabeledIndonesianAndCjk()
    {
        Assert.Equal("id", CaptionTextCleaner.RefineDetectedLanguage("ms", "Halo semuanya selamat datang di live hari ini ya", null));
        Assert.Equal("id", CaptionTextCleaner.RefineDetectedLanguage("en", "Aku sudah makan tapi belum ngantuk banget nih", null));
        Assert.Equal("en", CaptionTextCleaner.RefineDetectedLanguage("nl", "Welcome everyone today we are testing the live stream", null));
        Assert.Equal("ja", CaptionTextCleaner.RefineDetectedLanguage("en", "みなさん、こんにちは！", null));
        Assert.Equal("ko", CaptionTextCleaner.RefineDetectedLanguage("en", "안녕하세요 여러분", null));
        Assert.Equal("zh", CaptionTextCleaner.RefineDetectedLanguage("en", "大家好欢迎来到直播间", null));
        Assert.Equal("id", CaptionTextCleaner.RefineDetectedLanguage("auto", "Oke", "id"));
    }

    [Fact]
    public void SpeechUtteranceChunker_EmitsFirstInterimQuickFlushAndLosslessFinalChunk()
    {
        var chunker = new SpeechUtteranceChunker(silenceThresholdDb: -35, chunkPauseMs: 4000, maxSegmentSeconds: 8.0, fastInterimMode: true);

        // 0.8 s voice is below the 1.2 s context threshold, so no premature interim fires yet
        float[] voice0_8s = new float[12800];
        for (int i = 0; i < voice0_8s.Length; i++)
        {
            voice0_8s[i] = 0.25f * MathF.Sin(2f * MathF.PI * 300f * i / 16000f);
        }

        Assert.Empty(chunker.AppendSamples(voice0_8s, emitInterims: true));

        // Crossing 1.2 s emits the first interim with solid phonetic/language context
        float[] voice0_5s = new float[8000];
        for (int i = 0; i < voice0_5s.Length; i++)
        {
            voice0_5s[i] = 0.25f * MathF.Sin(2f * MathF.PI * 300f * i / 16000f);
        }

        var firstBatch = chunker.AppendSamples(voice0_5s, emitInterims: true);
        Assert.Single(firstBatch);
        Assert.True(firstBatch[0].IsInterim);
        Assert.False(firstBatch[0].IsQuickFlush);

        // Add another 0.4 s of speech so new speech awaits quick-flush
        float[] voice0_4s = new float[6400];
        for (int i = 0; i < voice0_4s.Length; i++)
        {
            voice0_4s[i] = 0.25f * MathF.Sin(2f * MathF.PI * 300f * i / 16000f);
        }
        _ = chunker.AppendSamples(voice0_4s, emitInterims: true);

        // 2.5 s of silence emits exactly ONE quick-flush interim (IsQuickFlush = true) at ~280ms and NO further interims
        float[] silence2_5s = new float[40000];
        var duringSilence = chunker.AppendSamples(silence2_5s, emitInterims: true);
        Assert.Single(duringSilence);
        Assert.True(duringSilence[0].IsInterim);
        Assert.True(duringSilence[0].IsQuickFlush);
        Assert.False(duringSilence[0].IsFinalizeOnly);

        // Additional 1.0 s still inside 4.0s pause emits ZERO interims
        var midPause = chunker.AppendSamples(new float[16000], emitInterims: true);
        Assert.Empty(midPause);

        // Crossing 4.0s pause ALWAYS emits the complete lossless final audio chunk for Beam Search decoding
        var finalized = chunker.AppendSamples(new float[16000], emitInterims: true);
        Assert.Single(finalized);
        Assert.False(finalized[0].IsInterim);
        Assert.False(finalized[0].IsFinalizeOnly);
        Assert.True(finalized[0].Samples.Length >= 25000);
    }

    [Fact]
    public void StreamingResampler16k_Resamples44_1kHzAcrossSmallPacketsWithoutGlitchesAndSupportsPcm24()
    {
        const int srcRate = 44100;
        const int packetFrames = 441; // 10 ms @ 44.1 kHz
        const int totalPackets = 10;
        var resampler = new StreamingResampler16k(srcRate);
        List<float> allOut = [];
        int globalFrame = 0;

        for (int p = 0; p < totalPackets; p++)
        {
            byte[] raw = new byte[packetFrames * 2 * 4]; // stereo float32
            for (int f = 0; f < packetFrames; f++)
            {
                float s = 0.5f * MathF.Sin(2f * MathF.PI * 440f * globalFrame / srcRate);
                int bits = BitConverter.SingleToInt32Bits(s);
                System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(raw.AsSpan((f * 8), 4), bits);
                System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(raw.AsSpan((f * 8) + 4, 4), bits);
                globalFrame++;
            }

            allOut.AddRange(resampler.ProcessRawBytes(raw, channels: 2, bitsPerSample: 32, isIeeeFloat: true, blockAlign: 8));
        }

        // Expect ~1600 output samples for 100 ms @ 16 kHz, smooth continuity across packet boundaries
        Assert.InRange(allOut.Count, 1595, 1605);
        double maxStep = 0;
        for (int i = 20; i < allOut.Count; i++)
        {
            double step = Math.Abs(allOut[i] - allOut[i - 1]);
            if (step > maxStep) maxStep = step;
        }
        // 440 Hz @ 16 kHz peak slope is ~0.5 * 2*pi*440/16000 ~= 0.086 per sample
        Assert.InRange(maxStep, 0.01, 0.14);

        // Verify 24-bit signed PCM decoding
        var pcm24Resampler = new StreamingResampler16k(16000);
        byte[] pcm24 = new byte[6]; // 2 mono 24-bit samples: +0.5 and -0.5
        int pos = 4194304;
        int neg = -4194304;
        pcm24[0] = (byte)(pos & 0xFF);
        pcm24[1] = (byte)((pos >> 8) & 0xFF);
        pcm24[2] = (byte)((pos >> 16) & 0xFF);
        pcm24[3] = (byte)(neg & 0xFF);
        pcm24[4] = (byte)((neg >> 8) & 0xFF);
        pcm24[5] = (byte)((neg >> 16) & 0xFF);
        float[] decoded24 = pcm24Resampler.ProcessRawBytes(pcm24, channels: 1, bitsPerSample: 24, isIeeeFloat: false, blockAlign: 3);
        Assert.Equal(2, decoded24.Length);
        Assert.Equal(0.5f, decoded24[0], precision: 2);
        Assert.Equal(-0.5f, decoded24[1], precision: 2);

        // Verify NormalizeForSpeech strips DC offset
        float[] withDc = new float[1600];
        for (int i = 0; i < withDc.Length; i++)
        {
            withDc[i] = 0.25f + (0.04f * MathF.Sin(2f * MathF.PI * 300f * i / 16000f));
        }
        float[] cleaned = CaptionAudioDsp.NormalizeForSpeech(withDc);
        double avgTail = cleaned.Skip(800).Average();
        Assert.InRange(Math.Abs(avgTail), 0.0, 0.015);
    }

    [Fact]
    public void CaptionConfig_Normalize_ClampsInvalidRangesAndColors()
    {
        var dirty = new CaptionConfig(
            Engine: "unknown",
            WhisperModel: "nonexistent",
            AudioSource: "BOTH",
            SilenceThresholdDb: -120,
            ChunkPauseMs: 50,
            MaxSegmentSeconds: 99,
            OverlayPort: 80,
            Style: new CaptionOverlayStyle(
                Theme: "weird",
                FontSizePx: 120,
                MaxVisibleLines: 9,
                HighlightColor: "red",
                BackgroundOpacity: 999,
                VerticalPosition: "invalid",
                TextAlign: "justify",
                DisplayMode: "WORDS",
                WordsPerChunk: 50,
                AutoHideAfterSec: 1));

        CaptionConfig norm = dirty.Normalize();
        Assert.Equal("whisperLocal", norm.Engine);
        Assert.Equal(CaptionModelCatalog.DefaultModelId, norm.WhisperModel);
        Assert.Equal("both", norm.AudioSource);
        Assert.Equal(-65.0, norm.SilenceThresholdDb);
        Assert.Equal(300, norm.ChunkPauseMs);
        Assert.Equal(20.0, norm.MaxSegmentSeconds);
        Assert.Equal(18765, norm.OverlayPort);
        Assert.Equal("spotify", norm.Style!.Theme);
        Assert.Equal(64, norm.Style.FontSizePx);
        Assert.Equal(3, norm.Style.MaxVisibleLines);
        Assert.Equal("#ffffff", norm.Style.HighlightColor);
        Assert.Equal(85, norm.Style.BackgroundOpacity);
        Assert.Equal("bottom", norm.Style.VerticalPosition);
        Assert.Equal("center", norm.Style.TextAlign);
        Assert.Equal("words", norm.Style.DisplayMode);
        Assert.Equal(12, norm.Style.WordsPerChunk);
        Assert.Equal(3, norm.Style.AutoHideAfterSec);
    }

    [Fact]
    public async Task HostCommandDispatcher_RoutesAllCaptionCommands()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"mp-cap-disp-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        _tempDirs.Add(dir);
        AppStoragePaths paths = AppStoragePaths.Resolve(dir);
        await using SqliteConnection conn = await MyPartnerDatabase.InitializeAsync(paths.DbPath);

        var dispatcher = new HostCommandDispatcher(
            new SettingsRepository(conn),
            new ProductivityRepository(conn),
            new CalendarRepository(conn),
            new ShelfClipboardRepository(conn, paths.ClipboardImagesDir),
            new BackupService(conn));
        var fakeCaptions = new FakeLiveCaptionService();
        dispatcher.BindLiveCaptionService(fakeCaptions);

        BridgeResponse startRes = await dispatcher.DispatchAsync(
            new BridgeEnvelope("c1", "captions:start", JsonDocument.Parse("{}").RootElement.Clone()),
            CommandSource.WebViewUi);
        Assert.True(startRes.Ok);
        Assert.True(fakeCaptions.Running);

        BridgeResponse testRes = await dispatcher.DispatchAsync(
            new BridgeEnvelope("c2", "captions:sendTest", JsonDocument.Parse("{}").RootElement.Clone()),
            CommandSource.WebViewUi);
        Assert.True(testRes.Ok);
        Assert.Equal(1, fakeCaptions.TestCount);

        BridgeResponse badKeyRes = await dispatcher.DispatchAsync(
            new BridgeEnvelope("c3", "captions:saveApiKey", JsonDocument.Parse("""{"provider":"invalid","apiKey":"abc"}""").RootElement.Clone()),
            CommandSource.WebViewUi);
        Assert.False(badKeyRes.Ok);

        BridgeResponse goodKeyRes = await dispatcher.DispatchAsync(
            new BridgeEnvelope("c4", "captions:saveApiKey", JsonDocument.Parse("""{"provider":"groq","apiKey":"gsk_123"}""").RootElement.Clone()),
            CommandSource.WebViewUi);
        Assert.True(goodKeyRes.Ok);
        Assert.Equal("gsk_123", fakeCaptions.LastSavedGroqKey);
    }

    private sealed class FakeLiveCaptionService : ILiveCaptionService
    {
        public bool Running { get; private set; }
        public int TestCount { get; private set; }
        public string? LastSavedGroqKey { get; private set; }

        private CaptionStatusSnapshot Snapshot() => new(
            Running,
            Running ? "listening" : "idle",
            null,
            "whisperLocal",
            "Vulkan GPU",
            "mic",
            0,
            "auto",
            "http://127.0.0.1:18765/subtitle-overlay",
            0,
            null,
            null,
            !string.IsNullOrEmpty(LastSavedGroqKey),
            false,
            CaptionConfig.Default,
            [],
            [],
            []);

        public Task<CaptionStatusSnapshot> GetStateAsync(CancellationToken cancellationToken = default) => Task.FromResult(Snapshot());
        public Task<CaptionStatusSnapshot> StartAsync(CancellationToken cancellationToken = default) { Running = true; return Task.FromResult(Snapshot()); }
        public Task<CaptionStatusSnapshot> StopAsync(CancellationToken cancellationToken = default) { Running = false; return Task.FromResult(Snapshot()); }
        public Task<CaptionStatusSnapshot> UpdateConfigAsync(CaptionConfig config, CancellationToken cancellationToken = default) => Task.FromResult(Snapshot());
        public Task<CaptionStatusSnapshot> DownloadModelAsync(string modelId, CancellationToken cancellationToken = default) => Task.FromResult(Snapshot());
        public Task<CaptionStatusSnapshot> DeleteModelAsync(string modelId, CancellationToken cancellationToken = default) => Task.FromResult(Snapshot());
        public Task<CaptionStatusSnapshot> SaveApiKeyAsync(string provider, string apiKey, CancellationToken cancellationToken = default)
        {
            if (provider == "groq")
            {
                LastSavedGroqKey = apiKey;
            }
            return Task.FromResult(Snapshot());
        }
        public Task<CaptionStatusSnapshot> ClearHistoryAsync(CancellationToken cancellationToken = default) => Task.FromResult(Snapshot());
        public Task<CaptionLineEntry> SendTestCaptionAsync(CancellationToken cancellationToken = default)
        {
            TestCount++;
            return Task.FromResult(new CaptionLineEntry("t1", 1000, "Test line", "Baris tes", "en", "EN", true, 2000, 0.99));
        }
    }
}
