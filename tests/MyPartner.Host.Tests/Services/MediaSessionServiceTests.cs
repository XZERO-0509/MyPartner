using System.IO;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MyPartner.Core.Island;
using MyPartner.Host.Interop;
using MyPartner.Host.Services;
using MyPartner.Host.Windows;
using Windows.Media.Control;
using Xunit;

namespace MyPartner.Host.Tests.Services;

public sealed class MediaSessionServiceTests
{
    [Theory]
    [InlineData(GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing, "playing")]
    [InlineData(GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused, "paused")]
    [InlineData(GlobalSystemMediaTransportControlsSessionPlaybackStatus.Stopped, "stopped")]
    [InlineData(GlobalSystemMediaTransportControlsSessionPlaybackStatus.Closed, "stopped")]
    [InlineData(GlobalSystemMediaTransportControlsSessionPlaybackStatus.Opened, "stopped")]
    [InlineData(GlobalSystemMediaTransportControlsSessionPlaybackStatus.Changing, "paused")]
    public void MapPlaybackStatus_MapsAllWinRtStatesToUiContract(
        GlobalSystemMediaTransportControlsSessionPlaybackStatus status,
        string expected)
    {
        Assert.Equal(expected, MediaSessionService.MapPlaybackStatus(status));
    }

    [Fact]
    public void MapPlaybackStatus_ChangingPreservesPreviousPlayingOrPausedState()
    {
        Assert.Equal(
            "playing",
            MediaSessionService.MapPlaybackStatus(GlobalSystemMediaTransportControlsSessionPlaybackStatus.Changing, "playing"));
        Assert.Equal(
            "paused",
            MediaSessionService.MapPlaybackStatus(GlobalSystemMediaTransportControlsSessionPlaybackStatus.Changing, "paused"));
        Assert.Equal(
            "paused",
            MediaSessionService.MapPlaybackStatus(GlobalSystemMediaTransportControlsSessionPlaybackStatus.Changing, "stopped"));
    }

    [Fact]
    public void ComputeTimelineSeconds_ExtrapolatesOnlyWhenPlayingAndClampsToDuration()
    {
        var lastUpdated = new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);
        var now = lastUpdated.AddSeconds(12);

        // Playing with non-zero StartTime extrapolates elapsed 12s: (30 - 10) + 12 = 32s, duration = 200 - 10 = 190s.
        (double posPlaying, double durPlaying) = MediaSessionService.ComputeTimelineSeconds(
            startTime: TimeSpan.FromSeconds(10),
            endTime: TimeSpan.FromSeconds(200),
            position: TimeSpan.FromSeconds(30),
            lastUpdatedTime: lastUpdated,
            status: "playing",
            now: now);

        Assert.Equal(32.0, posPlaying, precision: 2);
        Assert.Equal(190.0, durPlaying, precision: 2);

        // Paused does NOT extrapolate elapsed time.
        (double posPaused, double durPaused) = MediaSessionService.ComputeTimelineSeconds(
            startTime: TimeSpan.Zero,
            endTime: TimeSpan.FromSeconds(120),
            position: TimeSpan.FromSeconds(45),
            lastUpdatedTime: lastUpdated,
            status: "paused",
            now: now);

        Assert.Equal(45.0, posPaused, precision: 2);
        Assert.Equal(120.0, durPaused, precision: 2);

        // Playing past EndTime clamps cleanly to durationSec.
        (double posClamped, double durClamped) = MediaSessionService.ComputeTimelineSeconds(
            startTime: TimeSpan.Zero,
            endTime: TimeSpan.FromSeconds(50),
            position: TimeSpan.FromSeconds(48),
            lastUpdatedTime: lastUpdated,
            status: "playing",
            now: now);

        Assert.Equal(50.0, posClamped, precision: 2);
        Assert.Equal(50.0, durClamped, precision: 2);

        // Invalid reversed bounds degrade safely to 0.
        (double posInvalid, double durInvalid) = MediaSessionService.ComputeTimelineSeconds(
            startTime: TimeSpan.FromSeconds(100),
            endTime: TimeSpan.FromSeconds(20),
            position: TimeSpan.FromSeconds(5),
            lastUpdatedTime: lastUpdated,
            status: "stopped",
            now: now);

        Assert.Equal(0.0, posInvalid, precision: 2);
        Assert.Equal(0.0, durInvalid, precision: 2);
    }

    [Fact]
    public void ExtractDominantAccentHex_ExtractsVibrantColorAndIgnoresDarkWhiteAndTransparentPixels()
    {
        byte[] solidCoral = CreatePngBytes(16, 16, (_, _) => (255, 69, 58, 255));
        Assert.Equal("#ff453a", MediaSessionService.ExtractDominantAccentHex(solidCoral));

        // 75% near-black + transparent background, 25% vibrant emerald (#30D158) -> emerald wins.
        byte[] emeraldOnDark = CreatePngBytes(16, 16, (x, y) =>
        {
            if (x < 8 && y < 8)
            {
                return (48, 209, 88, 255);
            }

            return y >= 12
                ? ((byte)255, (byte)0, (byte)0, (byte)0)
                : ((byte)12, (byte)12, (byte)14, (byte)255);
        });
        Assert.Equal("#30d158", MediaSessionService.ExtractDominantAccentHex(emeraldOnDark));

        // Pure black, pure white, fully transparent, null, or malformed fall back cleanly.
        byte[] pureBlack = CreatePngBytes(8, 8, (_, _) => (0, 0, 0, 255));
        byte[] pureWhite = CreatePngBytes(8, 8, (_, _) => (255, 255, 255, 255));
        byte[] transparent = CreatePngBytes(8, 8, (_, _) => (10, 132, 255, 0));

        Assert.Equal("#38bdf8", MediaSessionService.ExtractDominantAccentHex(pureBlack));
        Assert.Equal("#38bdf8", MediaSessionService.ExtractDominantAccentHex(pureWhite));
        Assert.Equal("#38bdf8", MediaSessionService.ExtractDominantAccentHex(transparent));
        Assert.Equal("#38bdf8", MediaSessionService.ExtractDominantAccentHex(null));
        Assert.Equal("#38bdf8", MediaSessionService.ExtractDominantAccentHex([1, 2, 3, 4]));
    }

    [Fact]
    public void BuildAlbumArtResult_SanitizesRasterThroughImageSanitizerAndRejectsSvgMarkup()
    {
        byte[] svgBytes = Encoding.UTF8.GetBytes("<svg xmlns='http://www.w3.org/2000/svg'><script>alert(1)</script></svg>");
        (string? svgDataUrl, string svgAccent) = MediaSessionService.BuildAlbumArtResult(svgBytes);
        Assert.Null(svgDataUrl);
        Assert.Equal("#38bdf8", svgAccent);

        byte[] rawBluePng = CreatePngBytes(32, 32, (_, _) => (10, 132, 255, 255));
        (string? cleanDataUrl, string blueAccent) = MediaSessionService.BuildAlbumArtResult(rawBluePng);
        Assert.NotNull(cleanDataUrl);
        Assert.StartsWith("data:image/png;base64,", cleanDataUrl!, StringComparison.Ordinal);
        Assert.Equal("#0a84ff", blueAccent);
    }

    [Fact]
    public void ExtractAlbumArtPalette_ExtractsDistinctPrimaryAndSecondaryHexColors()
    {
        byte[] twoTonePng = CreatePngBytes(32, 32, (x, _) =>
            x < 20 ? ((byte)239, (byte)68, (byte)68, (byte)255) : ((byte)56, (byte)189, (byte)248, (byte)255));

        (string primary, string secondary) = MediaSessionService.ExtractAlbumArtPalette(twoTonePng);
        Assert.Matches("^#[0-9a-f]{6}$", primary);
        Assert.Matches("^#[0-9a-f]{6}$", secondary);
        Assert.NotEqual(primary, secondary);
    }

    [Fact]
    public void BeatEnergyProcessor_DetectsBassImpulseAndDecaysDuringSilence()
    {
        var processor = new BeatEnergyProcessor();
        float[] silence = new float[960 * 2];
        MediaBeatPayload silentFrame = processor.ProcessInterleavedFloat(silence, channels: 2, sampleRate: 48000);
        Assert.Equal(0, silentFrame.Energy);
        Assert.Equal(0, silentFrame.Pulse);

        // Generate 80 Hz low-end stereo sine wave (~20ms block at 48kHz = 960 frames)
        float[] kick = new float[960 * 2];
        for (int i = 0; i < 960; i++)
        {
            float sample = 0.7f * MathF.Sin(2f * MathF.PI * 80f * i / 48000f);
            kick[i * 2] = sample;
            kick[(i * 2) + 1] = sample;
        }

        // Feed a couple blocks so the 1-pole low-pass charges cleanly
        MediaBeatPayload? active = null;
        for (int b = 0; b < 4; b++)
        {
            active = processor.ProcessInterleavedFloat(kick, channels: 2, sampleRate: 48000);
        }

        Assert.NotNull(active);
        Assert.True(active!.Energy > 0.25, $"Expected energy > 0.25, got {active.Energy}");
        Assert.True(active.Bass > 0.25, $"Expected bass > 0.25, got {active.Bass}");
        Assert.True(active.Pulse > 0.25, $"Expected pulse > 0.25, got {active.Pulse}");

        MediaBeatPayload decayed = active;
        for (int s = 0; s < 30; s++)
        {
            decayed = processor.ProcessSilence(0.03);
        }

        Assert.True(decayed.Pulse < active.Pulse);
        Assert.Equal(0, decayed.Pulse);
    }

    [Theory]
    [InlineData("Spotify", true)]
    [InlineData("Spotify.exe", true)]
    [InlineData("AppleMusic", true)]
    [InlineData("foobar2000", true)]
    [InlineData("vlc", true)]
    [InlineData("ytmdesktop", true)]
    [InlineData("notepad", false)]
    [InlineData("explorer", false)]
    [InlineData("chrome", false)]
    [InlineData(null, false)]
    public void MusicAppDetectorService_MatchesOnlyDedicatedMusicPlayers(string? processName, bool expected)
    {
        Assert.Equal(expected, MusicAppDetectorService.IsKnownMusicPlayerProcess(processName));
    }

    [Theory]
    [InlineData("off", true, true, false, false, false)]
    [InlineData("idleAndMusic", true, false, false, false, true)]
    [InlineData("idleAndMusic", false, true, false, false, true)]
    [InlineData("idleAndMusic", false, false, false, false, false)]
    [InlineData("musicOnly", true, false, false, false, false)]
    [InlineData("musicOnly", false, true, false, false, true)]
    [InlineData("always", false, false, false, false, true)]
    [InlineData("always", true, true, true, false, false)]
    [InlineData("idleAndMusic", true, true, true, false, false)]
    [InlineData("musicOnly", false, true, true, false, false)]
    [InlineData("always", true, true, false, true, true)]
    [InlineData("idleAndMusic", true, true, false, true, true)]
    [InlineData("musicOnly", true, true, false, true, true)]
    [InlineData("always", true, false, false, true, true)]
    [InlineData("idleAndMusic", true, false, false, true, false)]
    public void IslandAuraWindow_ShouldRenderRgbHalo_MatchesModes(
        string mode,
        bool isIdle,
        bool musicAppDetected,
        bool isExpanded,
        bool isIdleFaded,
        bool expected)
    {
        Assert.Equal(expected, IslandAuraWindow.ShouldRenderRgbHalo(mode, isIdle, musicAppDetected, isExpanded, isIdleFaded));
    }

    [Theory]
    [InlineData("Spotify - Google Chrome", "Spotify")]
    [InlineData("YouTube Music - Microsoft Edge", "YouTube Music")]
    [InlineData("Apple Music Web Player", "Apple Music")]
    [InlineData("MyPartner - Spotify", null)]
    [InlineData("Visual Studio Code", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void MusicAppDetectorService_MatchMusicWindowTitle_HandlesBrowserAndIgnoresMyPartner(
        string? windowTitle,
        string? expected)
    {
        Assert.Equal(expected, MusicAppDetectorService.MatchMusicWindowTitle(windowTitle));
    }

    [Fact]
    public void MusicAppDetectorService_SetDetectionEnabledFalse_SuppressesPresenceAndProcessTrimSucceeds()
    {
        List<MusicPlayerPresencePayload> emitted = [];
        using var detector = new MusicAppDetectorService((_, payload) =>
        {
            if (payload is MusicPlayerPresencePayload p)
            {
                emitted.Add(p);
            }
        });

        detector.SetHasActiveMediaSession(true, "Spotify.exe");
        Assert.Contains(emitted, p => p.MusicAppDetected && p.AppName == "Spotify");

        detector.SetDetectionEnabled(false);
        Assert.Equal(new MusicPlayerPresencePayload(false, null), emitted[^1]);

        detector.SetHasActiveMediaSession(true, "AppleMusic.exe");
        Assert.False(emitted[^1].MusicAppDetected);

        Exception? ex = Record.Exception(() => ProcessMemoryTrimmer.TrimWorkingSet(compactManagedHeap: false));
        Assert.Null(ex);
    }

    [Fact]
    public void IslandAuraWindow_BuildSilhouetteAndGeminiPalette_StayCoolBlueVioletPinkAndHollowOuterOnly()
    {
        Geometry pill = IslandAuraWindow.BuildSilhouetteGeometry(
            new HitRectDip(180, 10, 180, 30, CornerRadius: 15),
            isNotch: false,
            expandDip: 2.0);
        Assert.False(pill.Bounds.IsEmpty);
        Assert.True(pill.Bounds.Width >= 184);

        Geometry notch = IslandAuraWindow.BuildSilhouetteGeometry(
            new HitRectDip(160, 0, 220, 34, CornerRadius: 15, FlatTop: true, NotchEarDip: 12),
            isNotch: true,
            expandDip: 2.0);
        Assert.False(notch.Bounds.IsEmpty);
        Assert.Equal(0.0, notch.Bounds.Top, precision: 2);
        Assert.True(notch.Bounds.Width >= 224);

        Geometry outerClip = IslandAuraWindow.BuildOuterOnlyClipGeometry(
            canvasWidth: 540,
            canvasHeight: 520,
            innerRect: new HitRectDip(180, 10, 180, 30, CornerRadius: 15),
            isNotch: false);
        Assert.False(outerClip.Bounds.IsEmpty);
        Assert.False(outerClip.FillContains(new System.Windows.Point(270, 25)));
        Assert.True(outerClip.FillContains(new System.Windows.Point(170, 25)));

        for (double p = 0; p < 1.0; p += 0.125)
        {
            Color sampled = IslandAuraWindow.SampleGeminiPalette(p);
            Assert.False(sampled.R > 200 && sampled.G > 140 && sampled.B < 90);
        }
    }

    [Fact]
    public void IslandAuraWindow_ComputeRgbHaloMetrics_StaysCompactAtHalfRadius()
    {
        var idle = IslandAuraWindow.ComputeRgbHaloMetrics(musicAppDetected: false);
        var music = IslandAuraWindow.ComputeRgbHaloMetrics(musicAppDetected: true);

        Assert.True(idle.ExpandDip <= 1.2);
        Assert.True(idle.AmbientExtraDip <= 1.5);
        Assert.True(idle.GlowBlurRadius <= 9.5);
        Assert.True(idle.AmbientBlurRadius <= 14.5);
        Assert.True(idle.SilhouetteStrokeThickness <= 3.5);
        Assert.True(idle.AmbientStrokeThickness <= 6.5);

        Assert.True(music.ExpandDip <= 1.2);
        Assert.True(music.AmbientExtraDip <= 1.5);
        Assert.True(music.GlowBlurRadius <= 9.5);
        Assert.True(music.AmbientBlurRadius <= 14.5);
        Assert.True(music.SilhouetteStrokeThickness <= 3.5);
        Assert.True(music.AmbientStrokeThickness <= 6.5);

        Assert.True(music.ExpandDip > idle.ExpandDip);
        Assert.True(music.GlowBlurRadius > idle.GlowBlurRadius);
        Assert.True(music.AmbientBlurRadius > idle.AmbientBlurRadius);
        Assert.True(music.SilhouetteStrokeThickness > idle.SilhouetteStrokeThickness);
        Assert.True(music.AmbientStrokeThickness > idle.AmbientStrokeThickness);
    }

    [Fact]
    public void IslandAuraWindow_AnchorBoundsHelpers_PreferLiveIslandRectAndDetectDrift()
    {
        var live = new Win32Interop.RECT(690, 0, 1230, 520);
        var stale = new Win32Interop.RECT(0, 0, 540, 520);
        var empty = new Win32Interop.RECT(0, 0, 0, 0);

        Assert.True(IslandAuraWindow.TryResolveAnchorBoundsPx(live, stale, out Win32Interop.RECT resolvedLive));
        Assert.Equal(live, resolvedLive);

        Assert.True(IslandAuraWindow.TryResolveAnchorBoundsPx(null, stale, out Win32Interop.RECT resolvedFallback));
        Assert.Equal(stale, resolvedFallback);

        Assert.True(IslandAuraWindow.TryResolveAnchorBoundsPx(empty, stale, out Win32Interop.RECT resolvedEmptyLive));
        Assert.Equal(stale, resolvedEmptyLive);

        Assert.False(IslandAuraWindow.TryResolveAnchorBoundsPx(null, empty, out _));

        Assert.False(IslandAuraWindow.HasBoundsDrift(live, live));
        Assert.True(IslandAuraWindow.HasBoundsDrift(stale, live));
        Assert.True(IslandAuraWindow.HasBoundsDrift(new Win32Interop.RECT(691, 0, 1230, 520), live));
        Assert.True(IslandAuraWindow.HasBoundsDrift(new Win32Interop.RECT(690, 0, 1230, 521), live));
    }

    [Fact]
    public void UpdateSettings_DisablingMediaModuleEmitsStoppedState()
    {
        List<(string Type, object Payload)> pushes = [];
        using var service = new MediaSessionService((t, p) => pushes.Add((t, p)));

        service.UpdateSettings(HostSettingsSnapshot.Default with { ModuleMediaEnabled = false });

        Assert.Single(pushes);
        Assert.Equal("media:state", pushes[0].Type);
        MediaStatePayload payload = Assert.IsType<MediaStatePayload>(pushes[0].Payload);
        Assert.Equal("stopped", payload.Status);

        pushes.Clear();
        service.PublishCurrentState();
        Assert.Single(pushes);
        Assert.Equal("stopped", Assert.IsType<MediaStatePayload>(pushes[0].Payload).Status);
    }

    [Fact]
    public void SessionAttachmentCoordinator_ReplacesSessionWithSameAumidAndDetachesPrevious()
    {
        var session1 = new FakeSession("SpotifyAB.SpotifyMusic");
        var session2 = new FakeSession("SpotifyAB.SpotifyMusic");

        var coordinator = new MediaSessionService.SessionAttachmentCoordinator<FakeSession>(
            attachHandlers: s => s.Attach(),
            detachHandlers: s => s.Detach());

        Assert.True(coordinator.AttachOrReplace(session1));
        Assert.Equal(1, session1.AttachCount);
        Assert.Equal(0, session1.DetachCount);

        // Same AUMID, same reference -> no-op.
        Assert.False(coordinator.AttachOrReplace(session1));
        Assert.Equal(1, session1.AttachCount);

        // Same AUMID, new session instance -> must switch, detach session1, and attach session2.
        Assert.True(coordinator.AttachOrReplace(session2));
        Assert.Equal(1, session1.DetachCount);
        Assert.Equal(1, session2.AttachCount);
        Assert.Equal(0, session2.DetachCount);
        Assert.Same(session2, coordinator.Current);

        // Clearing active session detaches session2 and transitions cleanly to null.
        Assert.True(coordinator.AttachOrReplace(null));
        Assert.Equal(1, session2.DetachCount);
        Assert.Null(coordinator.Current);
        Assert.False(coordinator.AttachOrReplace(null));

        // Re-attaching after clearing works, and DetachAllAndDispose cleans up.
        Assert.True(coordinator.AttachOrReplace(session2));
        Assert.Equal(2, session2.AttachCount);
        coordinator.DetachAllAndDispose();
        Assert.Equal(2, session2.DetachCount);
        Assert.Null(coordinator.Current);
    }

    [Fact]
    public async Task SessionAttachmentCoordinator_ConcurrentAttachAndDisposeNeverLeavesDanglingHandlers()
    {
        var sessions = Enumerable.Range(0, 40)
            .Select(i => new FakeSession($"App.{i % 3}"))
            .ToArray();

        var coordinator = new MediaSessionService.SessionAttachmentCoordinator<FakeSession>(
            attachHandlers: s => s.Attach(),
            detachHandlers: s => s.Detach());

        Task workers = Task.WhenAll(Enumerable.Range(0, 4).Select(worker => Task.Run(() =>
        {
            for (int i = 0; i < sessions.Length; i++)
            {
                coordinator.AttachOrReplace(sessions[(i + worker) % sessions.Length]);
            }
        })));

        await Task.Delay(5);
        coordinator.DetachAllAndDispose();
        await workers;

        Assert.Null(coordinator.Current);
        foreach (FakeSession session in sessions)
        {
            Assert.Equal(session.AttachCount, session.DetachCount);
        }
    }

    [Fact]
    public async Task Dispose_DuringConcurrentUpdates_CompletesCleanlyWithoutObjectDisposedException()
    {
        for (int iteration = 0; iteration < 10; iteration++)
        {
            using var service = new MediaSessionService((_, _) => { });
            Task spam = Task.Run(() =>
            {
                for (int i = 0; i < 20; i++)
                {
                    service.UpdateSettings(HostSettingsSnapshot.Default with { ModuleMediaEnabled = i % 2 == 0 });
                    service.PublishCurrentState();
                }
            });

            service.Dispose();
            await spam;
        }
    }

    [Fact]
    public async Task RefreshCurrentSessionAsync_ConcurrentWithDispose_NeverThrowsObjectDisposedException()
    {
        for (int iteration = 0; iteration < 15; iteration++)
        {
            using var service = new MediaSessionService((_, _) => { });
            Task refreshes = Task.WhenAll(Enumerable.Range(0, 8).Select(i => Task.Run(() =>
                service.RefreshCurrentSessionAsync(
                    recheckSession: i % 2 == 0,
                    forceReloadArtwork: i % 3 == 0,
                    CancellationToken.None))));

            if (iteration % 2 == 0)
            {
                await Task.Yield();
            }

            service.Dispose();
            await refreshes;
        }
    }

    private sealed class FakeSession(string aumid)
    {
        public string SourceAppUserModelId { get; } = aumid;
        public int AttachCount { get; private set; }
        public int DetachCount { get; private set; }

        public void Attach() => AttachCount++;
        public void Detach() => DetachCount++;
    }

    private static byte[] CreatePngBytes(int width, int height, Func<int, int, (byte R, byte G, byte B, byte A)> pixelFactory)
    {
        int stride = width * 4;
        byte[] pixels = new byte[stride * height];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                (byte r, byte g, byte b, byte a) = pixelFactory(x, y);
                int offset = (y * stride) + (x * 4);
                pixels[offset] = b;
                pixels[offset + 1] = g;
                pixels[offset + 2] = r;
                pixels[offset + 3] = a;
            }
        }

        BitmapSource bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }
}
