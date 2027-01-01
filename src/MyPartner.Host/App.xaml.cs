using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Data.Sqlite;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;
using MyPartner.Core.Bridge;
using MyPartner.Core.Island;
using MyPartner.Core.Repositories;
using MyPartner.Core.Storage;
using MyPartner.Host.Interop;
using MyPartner.Host.Services;
using MyPartner.Host.Services.Ai;
using MyPartner.Host.Services.Captions;
using MyPartner.Host.Tray;
using MyPartner.Host.Windows;
using WpfApplication = System.Windows.Application;
using WpfMessageBox = System.Windows.MessageBox;

namespace MyPartner.Host;

/// <summary>
/// Native Windows 10/11 desktop host entry point managing single-instance locking,
/// Evergreen WebView2 runtime validation, SQLite persistence, Island/Settings windows,
/// global hotkeys, fullscreen auto-hide, and the system tray menu.
/// </summary>
public partial class App : WpfApplication
{
    private const string SingleInstanceMutexName = @"Local\MyPartner.SingleInstance.Mutex";
    private const string SingleInstanceActivateEventName = @"Local\MyPartner.SingleInstance.Activate";

    private Mutex? _singleInstanceMutex;
    private bool _ownsMutex;
    private EventWaitHandle? _activateEvent;
    private RegisteredWaitHandle? _activateWaitHandle;

    private SqliteConnection? _dbConnection;
    private readonly SemaphoreSlim _dbGate = new(1, 1);
    private readonly CancellationTokenSource _shutdownCts = new();
    private CoreWebView2Environment? _webViewEnvironment;
    private HostSessionCoordinator? _coordinator;
    private IslandWindow? _islandWindow;
    private IslandAuraWindow? _islandAuraWindow;
    private DesktopWidgetsWindow? _desktopWidgetsWindow;
    private KineticLyricsWindow? _kineticLyricsWindow;
    private SettingsWindow? _settingsWindow;
    private AiStudioWindow? _aiStudioWindow;
    private TrayIconManager? _trayIconManager;
    private FullscreenDetector? _fullscreenDetector;
    private GlobalHotkeyManager? _hotkeyManager;
    private MediaSessionService? _mediaSessionService;
    private AudioBeatAnalyzerService? _audioBeatAnalyzerService;
    private MusicAppDetectorService? _musicAppDetectorService;
    private LyricsService? _lyricsService;
    private AudioBrightnessService? _audioBrightnessService;
    private SystemStatusService? _systemStatusService;
    private PrivacyIndicatorService? _privacyIndicatorService;
    private ClipboardWatcherService? _clipboardWatcherService;
    private FileShelfService? _fileShelfService;
    private LocalFileDropService? _localFileDropService;
    private SettingsRepository? _settingsRepo;
    private MediaStatePayload? _latestMediaPayload;
    private MediaLyricsPayload? _latestLyricsPayload;
    private SystemPulsePayload? _latestPulsePayload;
    private NotificationBridgeService? _notificationBridgeService;
    private SchedulerService? _schedulerService;
    private StartupTaskService? _startupTaskService;
    private GeminiAiProvider? _geminiAiProvider;
    private OpenAiCompatibleProvider? _openAiCompatibleProvider;
    private OllamaLocalProvider? _ollamaLocalProvider;
    private AiProviderRouter? _aiProviderRouter;
    private AiOrchestratorService? _aiOrchestratorService;
    private KeylessTranslatorService? _translatorService;
    private WeatherService? _weatherService;
    private NotebookHostService? _notebookHostService;
    private LiveCaptionCoordinatorService? _liveCaptionService;
    private SelectToTranslateService? _selectToTranslateService;
    private AppUpdateService? _appUpdateService;

    private IReadOnlyList<DisplayMonitorInfo> _monitors = [];
    private DisplayMonitorInfo? _targetMonitor;
    private HostSettingsSnapshot _currentSettings = HostSettingsSnapshot.Default;
    private bool _isManuallyHidden;
    private bool _isSummonedOverFullscreen;
    private bool _isLyricsStageOpen;
    private volatile bool _isWindowsSessionEnding;
    private int _exitCleanupRan;
    private HostSettingsSnapshot? _pendingSettingsApply;
    private int _settingsApplyQueued;
    private string _lastHotkeyKey = string.Empty;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool createdNew);
        _ownsMutex = createdNew;
        if (!createdNew)
        {
            try
            {
                if (EventWaitHandle.TryOpenExisting(SingleInstanceActivateEventName, out EventWaitHandle? existingEvent))
                {
                    using (existingEvent)
                    {
                        existingEvent.Set();
                    }
                }
            }
            catch (Exception ex) when (ex is WaitHandleCannotBeOpenedException or UnauthorizedAccessException or IOException)
            {
                // Best-effort wake signal; proceed with clean exit.
            }

            Shutdown(0);
            return;
        }

        _activateEvent = new EventWaitHandle(
            initialState: false,
            EventResetMode.AutoReset,
            SingleInstanceActivateEventName);
        _activateWaitHandle = ThreadPool.RegisterWaitForSingleObject(
            _activateEvent,
            static (state, timedOut) =>
            {
                if (!timedOut && state is App app && !app._shutdownCts.IsCancellationRequested)
                {
                    app.HandleSecondInstanceActivated();
                }
            },
            this,
            Timeout.Infinite,
            executeOnlyOnce: false);

        if (!IsWebView2RuntimeAvailable(out _))
        {
            WpfMessageBox.Show(
                "MyPartner requires the Microsoft Edge WebView2 Runtime (Evergreen) to display the Dynamic Island on Windows 10 and Windows 11.\n\n" +
                "Please install the Evergreen WebView2 Runtime from:\n" +
                "https://developer.microsoft.com/en-us/microsoft-edge/webview2/\n\n" +
                "After installing, launch MyPartner again.",
                "Microsoft Edge WebView2 Runtime Required — MyPartner",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            Shutdown(1);
            return;
        }

        try
        {
            await InitializeHostAsync();
        }
        catch (Exception ex)
        {
            WpfMessageBox.Show(
                $"MyPartner failed to initialize native host services.\n\n{ex.Message}",
                "MyPartner Startup Error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        // Never block Windows restart/shutdown/logoff and release global hooks immediately.
        e.Cancel = false;
        _isWindowsSessionEnding = true;
        PrepareImmediateRelease();
        base.OnSessionEnding(e);
        Shutdown(0);
    }

    private void PrepareImmediateRelease()
    {
        try
        {
            _shutdownCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Already disposed.
        }

        _systemStatusService?.UnhookKeyboardHookImmediate();

        _hotkeyManager?.Dispose();
        _hotkeyManager = null;

        _trayIconManager?.Dispose();
        _trayIconManager = null;

        _fullscreenDetector?.Dispose();
        _fullscreenDetector = null;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (Interlocked.Exchange(ref _exitCleanupRan, 1) != 0)
        {
            base.OnExit(e);
            return;
        }

        bool fast = _isWindowsSessionEnding;
        PrepareImmediateRelease();

        // Unsubscribing Microsoft.Win32.SystemEvents inside WM_ENDSESSION can deadlock Windows shutdown.
        if (!fast)
        {
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        }

        if (fast)
        {
            _aiStudioWindow?.PrepareFastShutdown();
            _settingsWindow?.PrepareFastShutdown();
            _islandWindow?.PrepareFastShutdown();
            _desktopWidgetsWindow?.PrepareFastShutdown();
            _kineticLyricsWindow?.PrepareFastShutdown();
        }

        // Stop any active ephemeral LAN file-drop TCP listener immediately during exit.
        LocalFileDropService? localFileDrop = _localFileDropService;
        _localFileDropService = null;
        if (fast)
        {
            localFileDrop?.Dispose();
        }

        // Close all top-level HWNDs early so Windows sees every window dismissed promptly.
        _kineticLyricsWindow?.Close();
        _kineticLyricsWindow = null;

        _desktopWidgetsWindow?.Close();
        _desktopWidgetsWindow = null;

        _aiStudioWindow?.Close();
        _aiStudioWindow = null;

        _settingsWindow?.Close();
        _settingsWindow = null;

        _islandWindow?.Close();
        _islandWindow = null;

        _islandAuraWindow?.Close();
        _islandAuraWindow = null;

        // Grab and clear service references on the UI thread before disposing.
        AudioBrightnessService? audioBrightness = _audioBrightnessService;
        _audioBrightnessService = null;
        if (audioBrightness is not null)
        {
            audioBrightness.StateUpdated -= OnAudioBrightnessStateUpdated;
        }

        SystemStatusService? systemStatus = _systemStatusService;
        _systemStatusService = null;

        ClipboardWatcherService? clipboardWatcher = _clipboardWatcherService;
        _clipboardWatcherService = null;

        PrivacyIndicatorService? privacyIndicator = _privacyIndicatorService;
        _privacyIndicatorService = null;

        IDisposable?[] backgroundDisposables =
        [
            _mediaSessionService,
            _audioBeatAnalyzerService,
            _musicAppDetectorService,
            _lyricsService,
            _schedulerService,
            _notificationBridgeService,
            _aiOrchestratorService,
            _weatherService,
            _translatorService,
            _liveCaptionService,
            _appUpdateService,
            localFileDrop,
            _aiProviderRouter,
            _geminiAiProvider,
            _openAiCompatibleProvider,
            _ollamaLocalProvider,
        ];
        _mediaSessionService = null;
        _audioBeatAnalyzerService = null;
        _musicAppDetectorService = null;
        _lyricsService = null;
        _schedulerService = null;
        _notificationBridgeService = null;
        _aiOrchestratorService = null;
        _weatherService = null;
        _translatorService = null;
        _liveCaptionService = null;
        _appUpdateService = null;
        _aiProviderRouter = null;
        _geminiAiProvider = null;
        _openAiCompatibleProvider = null;
        _ollamaLocalProvider = null;
        _notebookHostService = null;

        static void SafeDispose(IDisposable? item)
        {
            if (item is null)
            {
                return;
            }

            try
            {
                item.Dispose();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Shutdown dispose error ({item.GetType().Name}): {ex.Message}");
            }
        }

        if (fast)
        {
            // During Windows restart/shutdown, release system hooks & HWNDs cleanly without blocking UI thread.
            systemStatus?.Dispose(skipSystemEventsUnsubscribe: true, fastShutdown: true);
            clipboardWatcher?.Dispose(skipSystemEventsUnsubscribe: true, fastShutdown: true);
            audioBrightness?.Dispose(fastShutdown: true);
            privacyIndicator?.Dispose(fastShutdown: true);

            _ = Task.Run(() =>
            {
                foreach (IDisposable? svc in backgroundDisposables)
                {
                    SafeDispose(svc);
                }
            });
        }
        else
        {
            clipboardWatcher?.Dispose(skipSystemEventsUnsubscribe: false, fastShutdown: false);
            Task[] parallelTasks = new Task[backgroundDisposables.Length + 3];
            parallelTasks[0] = Task.Run(() => systemStatus?.Dispose(skipSystemEventsUnsubscribe: false, fastShutdown: false));
            parallelTasks[1] = Task.Run(() => audioBrightness?.Dispose(fastShutdown: false));
            parallelTasks[2] = Task.Run(() => privacyIndicator?.Dispose(fastShutdown: false));
            for (int i = 0; i < backgroundDisposables.Length; i++)
            {
                IDisposable? svc = backgroundDisposables[i];
                parallelTasks[i + 3] = Task.Run(() => SafeDispose(svc));
            }

            try
            {
                _ = Task.WhenAll(parallelTasks).Wait(TimeSpan.FromMilliseconds(600));
            }
            catch (Exception ex) when (ex is AggregateException or OperationCanceledException)
            {
                // Bounded shutdown wait elapsed; continue cleanly.
            }
        }

        bool drained = fast || (_coordinator?.Drain(TimeSpan.FromMilliseconds(500)) ?? true);

        if (_dbConnection is not null)
        {
            try
            {
                SqliteConnection.ClearPool(_dbConnection);
            }
            catch
            {
                // Best-effort SQLite pool flush.
            }

            _dbConnection.Dispose();
            _dbConnection = null;
        }

        if (!fast && drained)
        {
            _dbGate.Dispose();
            _shutdownCts.Dispose();
        }

        _activateWaitHandle?.Unregister(null);
        _activateWaitHandle = null;
        _activateEvent?.Dispose();
        _activateEvent = null;

        if (_singleInstanceMutex is not null)
        {
            if (_ownsMutex)
            {
                try
                {
                    _singleInstanceMutex.ReleaseMutex();
                }
                catch (ApplicationException)
                {
                    // Mutex already released.
                }
            }

            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
        }

        base.OnExit(e);
    }

    internal static bool IsWebView2RuntimeAvailable(out string? version)
    {
        version = null;
        try
        {
            version = CoreWebView2Environment.GetAvailableBrowserVersionString();
            return !string.IsNullOrWhiteSpace(version);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            return false;
        }
        catch (Exception ex) when (ex is DllNotFoundException or FileNotFoundException or BadImageFormatException or COMException)
        {
            return false;
        }
    }

    private async Task InitializeHostAsync()
    {
        AppStoragePaths storagePaths = AppStoragePaths.Resolve();
        _dbConnection = await MyPartnerDatabase.InitializeAsync(storagePaths.DbPath);

        var settingsRepo = new SettingsRepository(_dbConnection);
        _settingsRepo = settingsRepo;
        var productivityRepo = new ProductivityRepository(_dbConnection);
        var calendarRepo = new CalendarRepository(_dbConnection);
        var shelfClipboardRepo = new ShelfClipboardRepository(_dbConnection, storagePaths.ClipboardImagesDir);
        var aiRepo = new AiRepository(_dbConnection);
        var notebookRepo = new NotebookRepository(_dbConnection);
        var backupService = new BackupService(_dbConnection);

        _startupTaskService = new StartupTaskService();
        _clipboardWatcherService = new ClipboardWatcherService(
            shelfClipboardRepo,
            storagePaths.ClipboardImagesDir,
            PostToIslandSafely,
            Dispatcher,
            _dbGate);
        _fileShelfService = new FileShelfService(
            shelfClipboardRepo,
            Dispatcher,
            getDialogOwner: GetActiveDialogOwner,
            getDragSource: () => _islandWindow,
            dbGate: _dbGate);
        _notificationBridgeService = new NotificationBridgeService(PostToIslandSafely);
        _schedulerService = new SchedulerService(
            productivityRepo,
            calendarRepo,
            PostToIslandSafely,
            dbGate: _dbGate);

        var systemActions = new HostSystemActions(
            Dispatcher,
            setHitRects: HandleSetHitRects,
            requestFocus: () => _islandWindow?.RequestFocus(),
            releaseFocus: () => _islandWindow?.ReleaseFocus(),
            openSettingsWindowAsync: OpenOrFocusSettingsWindowAsync,
            getDialogOwner: GetActiveDialogOwner,
            startupTaskService: _startupTaskService,
            onBeforeClipboardWrite: () => _clipboardWatcherService?.NotifyHostCopyStarting(),
            onAfterClipboardWrite: seq => _clipboardWatcherService?.NotifyHostCopyCompleted(seq),
            localDataDir: storagePaths.BaseDir,
            openAiStudioAsync: OpenOrFocusAiStudioWindowAsync,
            openLyricsStageAsync: ToggleOrOpenKineticLyricsStageAsync);

        var dispatcher = new HostCommandDispatcher(
            settingsRepo,
            productivityRepo,
            calendarRepo,
            shelfClipboardRepo,
            backupService,
            fileShelfActions: _fileShelfService,
            systemWindowActions: systemActions,
            clipboardImagesDir: storagePaths.ClipboardImagesDir,
            dbGate: _dbGate);

        _lyricsService = new LyricsService(storagePaths.BaseDir, PostToIslandSafely);
        _mediaSessionService = new MediaSessionService(PostToIslandSafely, _lyricsService);
        _audioBeatAnalyzerService = new AudioBeatAnalyzerService();
        _musicAppDetectorService = new MusicAppDetectorService(PostToIslandSafely);
        _audioBrightnessService = new AudioBrightnessService(PostToIslandSafely);
        _audioBrightnessService.StateUpdated += OnAudioBrightnessStateUpdated;
        _systemStatusService = new SystemStatusService(PostToIslandSafely, Dispatcher);
        _privacyIndicatorService = new PrivacyIndicatorService(PostToIslandSafely);

        dispatcher.BindMediaControlService(_mediaSessionService);
        dispatcher.BindAudioControlService(_audioBrightnessService);
        dispatcher.BindDisplayBrightnessService(_audioBrightnessService);
        dispatcher.BindAlarmActions(_schedulerService);
        dispatcher.BindScheduleDocumentScanner(new DocumentScheduleScannerService(Dispatcher, GetActiveDialogOwner));
        _localFileDropService = new LocalFileDropService(status => PostToIslandSafely("shelf:lanShareStatus", status));
        dispatcher.BindLocalFileDropService(_localFileDropService);

        _geminiAiProvider = new GeminiAiProvider();
        _openAiCompatibleProvider = new OpenAiCompatibleProvider();
        _ollamaLocalProvider = new OllamaLocalProvider();
        _aiProviderRouter = new AiProviderRouter(_geminiAiProvider, _openAiCompatibleProvider, _ollamaLocalProvider);

        var snipService = new ScreenSnipService(Dispatcher, GetActiveDialogOwner);
        var exportService = new DocumentExportService(Dispatcher, () => _webViewEnvironment, GetActiveDialogOwner);
        _selectToTranslateService = new SelectToTranslateService(Dispatcher, _clipboardWatcherService);
        _translatorService = new KeylessTranslatorService();

        _aiOrchestratorService = new AiOrchestratorService(
            aiRepo,
            _aiProviderRouter,
            _ollamaLocalProvider,
            snipService,
            exportService,
            getSettings: () => _currentSettings,
            openAiStudio: OpenOrFocusAiStudioWindowAsync,
            pushToWindow: (targetWindow, type, payload) =>
            {
                if (targetWindow == "aiStudio")
                {
                    PostToWindowSafely(() => _aiStudioWindow, (w, t, p) => w.PostPushMessage(t, p), type, payload);
                }
                else if (targetWindow == "settings")
                {
                    PostToWindowSafely(() => _settingsWindow, (w, t, p) => w.PostPushMessage(t, p), type, payload);
                }
                else
                {
                    PostToIslandSafely(type, payload);
                }
            },
            broadcastAll: (type, payload) =>
            {
                PostToIslandSafely(type, payload);
                PostToWindowSafely(() => _settingsWindow, (w, t, p) => w.PostPushMessage(t, p), type, payload);
                PostToWindowSafely(() => _aiStudioWindow, (w, t, p) => w.PostPushMessage(t, p), type, payload);
            },
            dbGate: _dbGate,
            translator: _translatorService);

        _weatherService = new WeatherService(
            settingsRepo,
            getSettings: () => _currentSettings,
            onSettingsUpdated: ApplySettingsToHost,
            broadcastWeather: (type, payload) =>
            {
                PostToIslandSafely(type, payload);
                PostToWindowSafely(() => _settingsWindow, (w, t, p) => w.PostPushMessage(t, p), type, payload);
                PostToWindowSafely(() => _aiStudioWindow, (w, t, p) => w.PostPushMessage(t, p), type, payload);
                if (payload is MyPartner.Core.Weather.WeatherSnapshot weatherSnap)
                {
                    if (!Dispatcher.HasShutdownStarted && !Dispatcher.HasShutdownFinished)
                    {
                        _ = Dispatcher.BeginInvoke(() => _desktopWidgetsWindow?.UpdateWeather(weatherSnap));
                    }
                }
            },
            dbGate: _dbGate);

        _notebookHostService = new NotebookHostService(
            notebookRepo,
            Dispatcher,
            GetActiveDialogOwner,
            _dbGate);

        _liveCaptionService = new LiveCaptionCoordinatorService(
            settingsRepo,
            _dbGate,
            _translatorService,
            storagePaths);
        _liveCaptionService.StateChanged += captionState =>
        {
            PostToIslandSafely("captions:state", captionState);
            PostToWindowSafely(() => _aiStudioWindow, (w, t, p) => w.PostPushMessage(t, p), "captions:state", captionState);
        };
        _liveCaptionService.LineEmitted += captionLine =>
        {
            PostToIslandSafely("captions:line", captionLine);
            PostToWindowSafely(() => _aiStudioWindow, (w, t, p) => w.PostPushMessage(t, p), "captions:line", captionLine);
        };
        _liveCaptionService.AudioLevelChanged += level =>
        {
            PostToWindowSafely(() => _aiStudioWindow, (w, t, p) => w.PostPushMessage(t, p), "captions:level", new { audioLevel = level });
        };

        _appUpdateService = new AppUpdateService(
            settingsRepo,
            _dbGate,
            requestAppShutdown: () => Dispatcher.BeginInvoke(() => Shutdown(0)));
        _appUpdateService.StateChanged += updateState =>
        {
            PostToIslandSafely("app:updateState", updateState);
            PostToWindowSafely(() => _settingsWindow, (w, t, p) => w.PostPushMessage(t, p), "app:updateState", updateState);
        };

        dispatcher.BindAiHostService(_aiOrchestratorService);
        dispatcher.BindWeatherHostService(_weatherService);
        dispatcher.BindNotebookHostService(_notebookHostService);
        dispatcher.BindLiveCaptionService(_liveCaptionService);
        dispatcher.BindAppUpdateService(_appUpdateService);
        dispatcher.BindStudioWindowActions(new StudioWindowActionsAdapter(
            Dispatcher,
            () => _aiStudioWindow,
            settingsRepo,
            () => _coordinator));

        Volatile.Write(ref _monitors, MonitorHelper.EnumerateMonitors());
        _coordinator = new HostSessionCoordinator(
            dispatcher,
            settingsRepo,
            shelfClipboardRepo,
            pushToIsland: (type, payload) => _islandWindow?.PostPushMessage(type, payload),
            pushToSettings: (type, payload) => _settingsWindow?.PostPushMessage(type, payload),
            getMonitors: () => Volatile.Read(ref _monitors),
            onSettingsChanged: ApplySettingsToHost,
            dbGate: _dbGate,
            onPomodoroLogged: (phase, completed) => _schedulerService?.NotifyPomodoroLogged(phase, completed),
            onScheduleDataChanged: () => _schedulerService?.TriggerImmediateRefresh(),
            getHostActivities: () => _schedulerService?.GetCurrentActivitiesSnapshot() ?? [],
            productivityRepository: productivityRepo,
            startupTaskService: _startupTaskService,
            getAudioBrightnessState: () => _audioBrightnessService?.GetCurrentSnapshot(),
            shutdownToken: _shutdownCts.Token,
            pushToAiStudio: (type, payload) => _aiStudioWindow?.PostPushMessage(type, payload),
            getAiStatusSnapshotAsync: async ct => _aiOrchestratorService is not null
                ? await _aiOrchestratorService.GetProviderStatusAsync(ct)
                : null,
            listAiSessionsAsync: async ct => _aiOrchestratorService is not null
                ? await _aiOrchestratorService.ListSessionsAsync(ct)
                : Array.Empty<object>(),
            getWeatherSnapshot: () => _weatherService?.LatestSnapshot);

        _currentSettings = await _coordinator.ReconcileAndLoadSettingsAsync();
        _targetMonitor = MonitorHelper.SelectTargetMonitor(Volatile.Read(ref _monitors), _currentSettings.TargetMonitorId);

        var webViewOptions = new CoreWebView2EnvironmentOptions(
            additionalBrowserArguments:
                "--disable-background-networking " +
                "--disable-component-update " +
                "--disable-domain-reliability " +
                "--disable-sync " +
                "--disable-default-apps " +
                "--disable-extensions " +
                "--disable-breakpad " +
                "--metrics-recording-only " +
                "--no-first-run " +
                "--disk-cache-size=16777216 " +
                "--media-cache-size=8388608 " +
                "--renderer-process-limit=2 " +
                "--js-flags=\"--max-old-space-size=192 --optimize-for-size\"");
        _webViewEnvironment = await CoreWebView2Environment.CreateAsync(
            browserExecutableFolder: null,
            userDataFolder: storagePaths.WebView2DataDir,
            options: webViewOptions);

        _islandWindow = new IslandWindow();
        _islandAuraWindow = new IslandAuraWindow();
        _islandWindow.Show();

        if (_targetMonitor is not null)
        {
            Win32Interop.RECT initialBounds = IslandWindowLayout.ComputeWindowBoundsPx(_targetMonitor, _currentSettings.ScalePercent);
            _islandWindow.ApplyMonitorPlacement(_targetMonitor, _currentSettings.ScalePercent);
            _islandAuraWindow.SyncMonitorBounds(initialBounds, _islandWindow.WindowHandle, _targetMonitor.DpiScale);
        }

        // Show aura strictly after anchor bounds and Island HWND are known so it never flashes at a random spot.
        _islandAuraWindow.Show();

        _islandWindow.MonitorPlacementUpdated += (bounds, dpiScale) =>
            _islandAuraWindow?.SyncMonitorBounds(bounds, _islandWindow?.WindowHandle ?? 0, dpiScale);
        _islandWindow.HitRectsUpdated += rects =>
            _islandAuraWindow?.UpdateHitRects(rects);
        _islandWindow.TopmostRestored += () =>
            _islandAuraWindow?.EnsureBehindIsland(_islandWindow?.WindowHandle ?? 0);
        _islandWindow.PointerHoverChanged += hovered =>
            _islandAuraWindow?.SetPointerHovered(hovered);
        _islandWindow.ExpandedStateChanged += expanded =>
            _systemStatusService?.SetIslandExpanded(expanded);

        _mediaSessionService.MediaStateChanged += payload =>
        {
            bool isPlaying = string.Equals(payload.Status, "playing", StringComparison.Ordinal);
            bool hasSession = !string.Equals(payload.Status, "stopped", StringComparison.Ordinal);
            _audioBeatAnalyzerService?.SetPlaybackActive(isPlaying);
            _musicAppDetectorService?.SetHasActiveMediaSession(hasSession);
            if (!Dispatcher.HasShutdownStarted && !Dispatcher.HasShutdownFinished)
            {
                _ = Dispatcher.BeginInvoke(() => _islandAuraWindow?.UpdateMediaState(payload));
            }
        };

        _audioBeatAnalyzerService.BeatSampled += beat =>
        {
            if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
            {
                return;
            }

            _ = Dispatcher.BeginInvoke(() =>
            {
                _islandWindow?.PostPushMessage("media:beat", beat);
                _islandAuraWindow?.PushBeat(beat.Energy, beat.Bass, beat.Pulse);
                _kineticLyricsWindow?.PushBeat(beat.Energy, beat.Bass);
            });
        };

        _musicAppDetectorService.PresenceChanged += presence =>
        {
            if (!Dispatcher.HasShutdownStarted && !Dispatcher.HasShutdownFinished)
            {
                _ = Dispatcher.BeginInvoke(() => _islandAuraWindow?.UpdateMusicAppPresence(presence.MusicAppDetected));
            }
        };

        _fullscreenDetector = new FullscreenDetector();
        _fullscreenDetector.SetTargetMonitor(_targetMonitor);
        _fullscreenDetector.SetExcludedHandles(
            _islandWindow.WindowHandle,
            _islandWindow.DropOverlayHandle,
            _islandAuraWindow.WindowHandle);
        _fullscreenDetector.FullscreenChanged += OnFullscreenChanged;

        _hotkeyManager = new GlobalHotkeyManager();
        if (HwndSource.FromHwnd(_islandWindow.WindowHandle) is HwndSource islandHwndSource)
        {
            _hotkeyManager.Attach(islandHwndSource);
            _hotkeyManager.HotkeyPressed += OnHotkeyPressed;
        }

        _trayIconManager = new TrayIconManager(
            onToggleShowHide: ToggleManualHideFromHost,
            onToggleDnd: () => RunGuardedAsync(() => _coordinator?.ToggleDndFromHostAsync() ?? Task.CompletedTask),
            onTogglePrivacyMode: () => RunGuardedAsync(() => _coordinator?.TogglePrivacyModeFromHostAsync() ?? Task.CompletedTask),
            onOpenSettings: () => RunGuardedAsync(OpenOrFocusSettingsWindowAsync),
            onQuit: () => Shutdown(0),
            onOpenInstallFolder: () => RunGuardedAsync(() => systemActions.OpenAppLocationAsync("install")),
            onOpenAiStudio: () => RunGuardedAsync(() => OpenOrFocusAiStudioWindowAsync()));

        ApplySettingsToHost(_currentSettings);
        _mediaSessionService.Start();
        _musicAppDetectorService.Start();
        _audioBrightnessService.Start();
        _systemStatusService.Start();
        _privacyIndicatorService.Start();
        _clipboardWatcherService.Start();
        _notificationBridgeService.Start();
        _schedulerService.Start();
        _weatherService.Start();
        RunGuardedAsync(() => _weatherService.GetWeatherAsync(forceRefresh: false, _shutdownCts.Token));
        if (_liveCaptionService is not null)
        {
            RunGuardedAsync(() => _liveCaptionService.InitializeAsync(_shutdownCts.Token));
        }
        _appUpdateService?.Start();
        _fullscreenDetector.Start();
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

        string uiDistPath = Path.Combine(AppContext.BaseDirectory, "ui-dist");
        await _islandWindow.InitializeBridgeAsync(
            _webViewEnvironment,
            uiDistPath,
            (rawJson, ct) => _coordinator.HandleWebMessageAsync(rawJson, HostOriginWindow.Island, ct),
            onInitialLoadCompletedAsync: async () =>
            {
                if (_coordinator is null)
                {
                    return;
                }

                object bootstrap = await _coordinator.BuildBootstrapPayloadAsync();
                _islandWindow?.PostPushMessage("app:bootstrap", bootstrap);
                _mediaSessionService?.PublishCurrentState();
                _musicAppDetectorService?.PublishCurrentState();
                _lyricsService?.PublishCurrentState();
                _audioBrightnessService?.PublishCurrentState();
                _privacyIndicatorService?.PublishCurrentState();
                _systemStatusService?.PublishCurrentState();
                if (_aiOrchestratorService is not null)
                {
                    await _aiOrchestratorService.BroadcastStatusAsync(_shutdownCts.Token);
                }

                if (_liveCaptionService is not null)
                {
                    var captionState = await _liveCaptionService.GetStateAsync(_shutdownCts.Token);
                    _islandWindow?.PostPushMessage("captions:state", captionState);
                }

                if (_appUpdateService is not null)
                {
                    var updateState = await _appUpdateService.GetStateAsync(_shutdownCts.Token);
                    _islandWindow?.PostPushMessage("app:updateState", updateState);
                }

                if (_fullscreenDetector?.IsFullscreen == true)
                {
                    _islandWindow?.PostPushMessage("fullscreen:state", new { isFullscreen = true });
                }
            },
            onFilesDroppedAsync: files => _coordinator.HandleDroppedFilesAsync(files),
            shutdownToken: _shutdownCts.Token);

        ProcessMemoryTrimmer.ScheduleTrim(12000, compactManagedHeap: false, _shutdownCts.Token);
    }

    private void HandleSetHitRects(IReadOnlyList<HitRectDip> rects)
    {
        if (_islandWindow is null)
        {
            return;
        }

        _islandWindow.UpdateHitRects(rects);
        if (rects.Count == 0 && _fullscreenDetector?.IsFullscreen == true && _currentSettings.FullscreenAutoHide)
        {
            _isSummonedOverFullscreen = false;
            _islandWindow.SetFullscreenHidden(true);
            _islandAuraWindow?.SetHiddenState(true);
        }
    }

    private async Task OpenOrFocusSettingsWindowAsync()
    {
        if (_webViewEnvironment is null || _coordinator is null)
        {
            return;
        }

        if (_settingsWindow is not null)
        {
            if (_settingsWindow.WindowState == WindowState.Minimized)
            {
                _settingsWindow.WindowState = WindowState.Normal;
            }

            _settingsWindow.Show();
            _ = _settingsWindow.Activate();
            return;
        }

        var settingsWindow = new SettingsWindow();
        settingsWindow.Closed += (_, _) =>
        {
            _settingsWindow = null;
            UpdateExcludedHandles();
            ProcessMemoryTrimmer.ScheduleTrim(1200, compactManagedHeap: false, _shutdownCts.Token);
        };

        _settingsWindow = settingsWindow;
        settingsWindow.Show();
        UpdateExcludedHandles();

        string uiDistPath = Path.Combine(AppContext.BaseDirectory, "ui-dist");
        await settingsWindow.InitializeBridgeAsync(
            _webViewEnvironment,
            uiDistPath,
            (rawJson, ct) => _coordinator.HandleWebMessageAsync(rawJson, HostOriginWindow.Settings, ct),
            onInitialLoadCompletedAsync: async () =>
            {
                object bootstrap = await _coordinator.BuildSettingsBootstrapPayloadAsync();
                settingsWindow.PostPushMessage("app:bootstrap", bootstrap);
                if (_aiOrchestratorService is not null)
                {
                    var aiStatus = await _aiOrchestratorService.GetProviderStatusAsync(_shutdownCts.Token);
                    settingsWindow.PostPushMessage("ai:status", aiStatus);
                }
                if (_appUpdateService is not null)
                {
                    var updateState = await _appUpdateService.GetStateAsync(_shutdownCts.Token);
                    settingsWindow.PostPushMessage("app:updateState", updateState);
                }
            },
            shutdownToken: _shutdownCts.Token);
    }

    private async Task OpenOrFocusAiStudioWindowAsync(
        string? initialView = null,
        string? initialSessionId = null,
        string? initialText = null)
    {
        if (_webViewEnvironment is null || _coordinator is null)
        {
            return;
        }

        if (_aiStudioWindow is not null)
        {
            if (_aiStudioWindow.WindowState == WindowState.Minimized)
            {
                _aiStudioWindow.WindowState = WindowState.Normal;
            }

            _aiStudioWindow.Show();
            _ = _aiStudioWindow.Activate();
            _aiStudioWindow.PostPushMessage("studio:handoff", new
            {
                initialView,
                initialSessionId,
                initialText,
            });
            return;
        }

        var studioWindow = new AiStudioWindow
        {
            Topmost = _currentSettings.AiStudioTopmost,
        };
        studioWindow.ApplyTheme(_currentSettings.AiStudioTheme);
        studioWindow.ApplyBackdrop(_currentSettings.AiStudioBackdrop);
        studioWindow.Closed += (_, _) =>
        {
            _aiStudioWindow = null;
            UpdateExcludedHandles();
            ProcessMemoryTrimmer.ScheduleTrim(1200, compactManagedHeap: false, _shutdownCts.Token);
        };

        _aiStudioWindow = studioWindow;
        studioWindow.Show();
        UpdateExcludedHandles();

        string uiDistPath = Path.Combine(AppContext.BaseDirectory, "ui-dist");
        await studioWindow.InitializeBridgeAsync(
            _webViewEnvironment,
            uiDistPath,
            (rawJson, ct) => _coordinator.HandleWebMessageAsync(rawJson, HostOriginWindow.AiStudio, ct),
            onInitialLoadCompletedAsync: async () =>
            {
                object bootstrap = await _coordinator.BuildAiStudioBootstrapPayloadAsync(
                    initialView,
                    initialSessionId,
                    initialText,
                    _shutdownCts.Token);
                studioWindow.PostPushMessage("app:bootstrap", bootstrap);
                if (_liveCaptionService is not null)
                {
                    var captionState = await _liveCaptionService.GetStateAsync(_shutdownCts.Token);
                    studioWindow.PostPushMessage("captions:state", captionState);
                }
            },
            shutdownToken: _shutdownCts.Token);
    }

    private void ApplySettingsToHost(HostSettingsSnapshot settings)
    {
        if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
        {
            return;
        }

        if (!Dispatcher.CheckAccess())
        {
            Volatile.Write(ref _pendingSettingsApply, settings);
            if (Interlocked.Exchange(ref _settingsApplyQueued, 1) == 0)
            {
                _ = Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() =>
                {
                    Interlocked.Exchange(ref _settingsApplyQueued, 0);
                    HostSettingsSnapshot? pending = Interlocked.Exchange(ref _pendingSettingsApply, null);
                    if (pending is not null)
                    {
                        ApplySettingsToHostCore(pending);
                    }
                }));
            }

            return;
        }

        ApplySettingsToHostCore(settings);
    }

    private void ApplySettingsToHostCore(HostSettingsSnapshot settings)
    {
        if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
        {
            return;
        }

        _currentSettings = settings;
        IReadOnlyList<DisplayMonitorInfo> monitors = MonitorHelper.EnumerateMonitors();
        Volatile.Write(ref _monitors, monitors);
        _targetMonitor = MonitorHelper.SelectTargetMonitor(monitors, settings.TargetMonitorId);

        _islandWindow?.ApplyMonitorPlacement(_targetMonitor, settings.ScalePercent);
        _islandWindow?.SetShelfModuleEnabled(settings.ModuleShelfClipboardEnabled);

        if (_fullscreenDetector is not null)
        {
            _fullscreenDetector.SetTargetMonitor(_targetMonitor);
            if (!settings.FullscreenAutoHide)
            {
                _isSummonedOverFullscreen = false;
            }

            _islandWindow?.SetFullscreenHidden(ShouldHideIsland());
        }

        bool isFullscreenHidden = ShouldHideIsland();
        _islandAuraWindow?.UpdateSettings(settings, _isManuallyHidden, isFullscreenHidden);

        string hotkeyKey = string.Join('|',
            settings.HotkeyToggleExpand,
            settings.HotkeyToggleHide,
            settings.HotkeyToggleFocus,
            settings.HotkeyQuickNote,
            settings.HotkeyPrivacyMode,
            settings.HotkeyCalculator,
            settings.HotkeyAiQuickOverlay,
            settings.HotkeySelectTranslate,
            settings.HotkeyScreenSnip);
        if (!string.Equals(_lastHotkeyKey, hotkeyKey, StringComparison.Ordinal))
        {
            _lastHotkeyKey = hotkeyKey;
            _ = _hotkeyManager?.RegisterBindings(settings.ToHotkeyBindings());
        }
        _trayIconManager?.UpdateState(_isManuallyHidden, settings.DndMode, settings.PrivacyMode);

        _mediaSessionService?.UpdateSettings(settings);
        _audioBeatAnalyzerService?.UpdateSettings(settings);
        _musicAppDetectorService?.SetDetectionEnabled(!string.Equals(settings.RgbHaloMode, "off", StringComparison.OrdinalIgnoreCase));
        _lyricsService?.UpdateSettings(settings);
        _audioBrightnessService?.UpdateSettings(settings);
        _audioBrightnessService?.SetTargetMonitorHandle(_targetMonitor?.Handle ?? nint.Zero);
        _systemStatusService?.UpdateSettings(settings);
        _privacyIndicatorService?.UpdateSettings(settings);
        _clipboardWatcherService?.UpdateSettings(settings);
        _notificationBridgeService?.UpdateSettings(settings);
        _schedulerService?.UpdateSettings(settings);
        _schedulerService?.SetVisibilityFlags(_fullscreenDetector?.IsFullscreen == true, _isManuallyHidden);
        _appUpdateService?.UpdateSettings(settings);
        _aiStudioWindow?.ApplyTheme(settings.AiStudioTheme);
        _aiStudioWindow?.ApplyBackdrop(settings.AiStudioBackdrop);
        if (_aiStudioWindow is not null && _aiStudioWindow.Topmost != settings.AiStudioTopmost)
        {
            _aiStudioWindow.Topmost = settings.AiStudioTopmost;
        }

        SyncDesktopWidgetsWindow(settings, _isLyricsStageOpen || (_fullscreenDetector?.IsFullscreen == true && settings.FullscreenAutoHide));
        if (_kineticLyricsWindow is not null)
        {
            _kineticLyricsWindow.ApplySettings(settings);
            _kineticLyricsWindow.PlaceOnMonitor(_targetMonitor);
        }

        if (_aiOrchestratorService is not null)
        {
            _ = _aiOrchestratorService.BroadcastStatusAsync(_shutdownCts.Token);
        }
    }

    private void UpdateExcludedHandles()
    {
        if (_fullscreenDetector is null || _islandWindow is null)
        {
            return;
        }

        _fullscreenDetector.SetExcludedHandles(
            _islandWindow.WindowHandle,
            _islandWindow.DropOverlayHandle,
            _islandAuraWindow?.WindowHandle ?? nint.Zero,
            _desktopWidgetsWindow?.WindowHandle ?? nint.Zero,
            _settingsWindow?.WindowHandle ?? nint.Zero,
            _aiStudioWindow?.WindowHandle ?? nint.Zero);
    }

    private void OnFullscreenChanged(object? sender, bool isFullscreen)
    {
        if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
        {
            return;
        }

        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.BeginInvoke(() => OnFullscreenChanged(sender, isFullscreen));
            return;
        }

        _isSummonedOverFullscreen = false;
        _schedulerService?.SetVisibilityFlags(isFullscreen, _isManuallyHidden);
        bool fullscreenHidden = ShouldHideIsland();
        _islandWindow?.SetFullscreenHidden(fullscreenHidden);
        _islandAuraWindow?.SetHiddenState(_isManuallyHidden || fullscreenHidden);
        _desktopWidgetsWindow?.SetFullscreenPaused(_isLyricsStageOpen || (isFullscreen && _currentSettings.FullscreenAutoHide));
        _islandWindow?.PostPushMessage("fullscreen:state", new { isFullscreen });
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        _ = Dispatcher.BeginInvoke(() =>
        {
            IReadOnlyList<DisplayMonitorInfo> monitors = MonitorHelper.EnumerateMonitors();
            Volatile.Write(ref _monitors, monitors);
            _targetMonitor = MonitorHelper.SelectTargetMonitor(monitors, _currentSettings.TargetMonitorId);
            _islandWindow?.ApplyMonitorPlacement(_targetMonitor, _currentSettings.ScalePercent);
            _fullscreenDetector?.SetTargetMonitor(_targetMonitor);
            _audioBrightnessService?.SetTargetMonitorHandle(_targetMonitor?.Handle ?? nint.Zero);
            if (_desktopWidgetsWindow is not null)
            {
                _desktopWidgetsWindow.ApplySettings(_currentSettings, _targetMonitor);
            }
            _kineticLyricsWindow?.PlaceOnMonitor(_targetMonitor);

            if (_coordinator is not null)
            {
                object payload = new
                {
                    monitors = monitors.Select(static m => m.ToBridgeDescriptor()).ToArray(),
                };
                _islandWindow?.PostPushMessage("app:bootstrap", payload);
                _settingsWindow?.PostPushMessage("app:bootstrap", payload);
            }
        });
    }

    private void OnHotkeyPressed(object? sender, HotkeyAction action)
    {
        switch (action)
        {
            case HotkeyAction.ToggleExpand:
                if (_fullscreenDetector?.IsFullscreen == true && _currentSettings.FullscreenAutoHide)
                {
                    if (!_isSummonedOverFullscreen)
                    {
                        _isSummonedOverFullscreen = true;
                        _islandWindow?.SetFullscreenHidden(false);
                        _islandWindow?.PostPushMessage("island:command", new { command = "summonOverFullscreen" });
                    }
                    else
                    {
                        _isSummonedOverFullscreen = false;
                        _islandWindow?.PostPushMessage("island:command", new { command = "toggleExpand" });
                    }
                }
                else
                {
                    _islandWindow?.PostPushMessage("island:command", new { command = "toggleExpand" });
                }

                break;

            case HotkeyAction.ToggleHide:
                ToggleManualHideFromHost();
                break;

            case HotkeyAction.ToggleFocus:
                if (_fullscreenDetector?.IsFullscreen == true &&
                    _currentSettings.FullscreenAutoHide &&
                    !_isSummonedOverFullscreen)
                {
                    _isSummonedOverFullscreen = true;
                    _islandWindow?.SetFullscreenHidden(false);
                    _islandWindow?.PostPushMessage("island:command", new { command = "summonOverFullscreen" });
                }

                _islandWindow?.PostPushMessage("island:command", new { command = "openTab", tab = "focus" });
                break;

            case HotkeyAction.QuickNote:
                if (_fullscreenDetector?.IsFullscreen == true &&
                    _currentSettings.FullscreenAutoHide &&
                    !_isSummonedOverFullscreen)
                {
                    _isSummonedOverFullscreen = true;
                    _islandWindow?.SetFullscreenHidden(false);
                    _islandWindow?.PostPushMessage("island:command", new { command = "summonOverFullscreen" });
                }

                _islandWindow?.PostPushMessage("island:command", new { command = "openTab", tab = "notes" });
                break;

            case HotkeyAction.PrivacyMode:
                if (_coordinator is not null)
                {
                    RunGuardedAsync(() => _coordinator.TogglePrivacyModeFromHostAsync());
                }

                break;

            case HotkeyAction.Calculator:
                if (!_currentSettings.ModuleCalculatorEnabled)
                {
                    break;
                }

                SummonOverFullscreenIfNeeded();
                _islandWindow?.PostPushMessage("island:command", new { command = "toggleCalculator" });
                break;

            case HotkeyAction.AiQuickOverlay:
                if (!_currentSettings.ModuleAiEnabled)
                {
                    break;
                }

                SummonOverFullscreenIfNeeded();
                _islandWindow?.PostPushMessage("island:command", new { command = "toggleAiOverlay" });
                break;

            case HotkeyAction.SelectTranslate:
                if (!_currentSettings.ModuleAiEnabled || _selectToTranslateService is null)
                {
                    break;
                }

                RunGuardedAsync(async () =>
                {
                    string? selected = await _selectToTranslateService.CaptureSelectedTextAsync(_shutdownCts.Token);
                    SummonOverFullscreenIfNeeded();
                    _islandWindow?.PostPushMessage("island:command", new
                    {
                        command = "openAiOverlay",
                        mode = "translate",
                        text = selected ?? string.Empty,
                    });
                });
                break;

            case HotkeyAction.ScreenSnip:
                if (!_currentSettings.ModuleAiEnabled || _aiOrchestratorService is null)
                {
                    break;
                }

                RunGuardedAsync(async () =>
                {
                    var snip = await _aiOrchestratorService.CaptureSnipAsync("island", _shutdownCts.Token);
                    if (snip.Cancelled)
                    {
                        return;
                    }

                    SummonOverFullscreenIfNeeded();
                    _islandWindow?.PostPushMessage("island:command", new
                    {
                        command = "openAiOverlay",
                        mode = "snip",
                        snip,
                    });
                });
                break;
        }
    }

    private void SummonOverFullscreenIfNeeded()
    {
        if (_fullscreenDetector?.IsFullscreen == true &&
            _currentSettings.FullscreenAutoHide &&
            !_isSummonedOverFullscreen)
        {
            _isSummonedOverFullscreen = true;
            _islandWindow?.SetFullscreenHidden(false);
            _islandAuraWindow?.SetHiddenState(_isManuallyHidden);
            _islandWindow?.PostPushMessage("island:command", new { command = "summonOverFullscreen" });
        }
    }

    private void OnAudioBrightnessStateUpdated(SystemAudioBrightnessPayload payload) =>
        PostToIslandSafely("system:audioBrightness", payload);

    private void PostToIslandSafely(string type, object payload)
    {
        if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
        {
            return;
        }

        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.BeginInvoke(() => PostToIslandSafely(type, payload));
            return;
        }

        _islandWindow?.PostPushMessage(type, payload);

        switch (type)
        {
            case "media:state" when payload is MediaStatePayload media:
                _latestMediaPayload = media;
                _desktopWidgetsWindow?.UpdateMedia(media);
                _kineticLyricsWindow?.UpdateMedia(media);
                break;
            case "media:lyrics" when payload is MediaLyricsPayload lyrics:
                _latestLyricsPayload = lyrics;
                _kineticLyricsWindow?.UpdateLyrics(lyrics);
                break;
            case "system:pulse" when payload is SystemPulsePayload pulse:
                _latestPulsePayload = pulse;
                _desktopWidgetsWindow?.UpdateSystemPulse(pulse);
                break;
        }
    }

    private void SyncDesktopWidgetsWindow(HostSettingsSnapshot settings, bool fullscreenPaused)
    {
        if (!settings.DesktopWidgetsEnabled)
        {
            if (_desktopWidgetsWindow is not null)
            {
                DesktopWidgetsWindow existing = _desktopWidgetsWindow;
                _desktopWidgetsWindow = null;
                existing.PrepareFastShutdown();
                existing.Close();
                UpdateExcludedHandles();
                ProcessMemoryTrimmer.ScheduleTrim(800, compactManagedHeap: false, _shutdownCts.Token);
            }

            return;
        }

        if (_desktopWidgetsWindow is null)
        {
            var widgets = new DesktopWidgetsWindow(
                onLayoutChanged: json => PersistWidgetSettingAsync("desktopWidgetsLayoutJson", json),
                onRequestLock: () => PersistWidgetSettingAsync("desktopWidgetsLocked", true));
            widgets.Closed += (_, _) =>
            {
                if (ReferenceEquals(_desktopWidgetsWindow, widgets))
                {
                    _desktopWidgetsWindow = null;
                    UpdateExcludedHandles();
                }
            };
            _desktopWidgetsWindow = widgets;
            widgets.Show();
            UpdateExcludedHandles();

            if (_latestMediaPayload is not null)
            {
                widgets.UpdateMedia(_latestMediaPayload);
            }

            if (_weatherService?.LatestSnapshot is { } weather)
            {
                widgets.UpdateWeather(weather);
            }

            if (_latestPulsePayload is not null)
            {
                widgets.UpdateSystemPulse(_latestPulsePayload);
            }
        }

        _desktopWidgetsWindow.ApplySettings(settings, _targetMonitor);
        _desktopWidgetsWindow.SetFullscreenPaused(fullscreenPaused);
    }

    private void PersistWidgetSettingAsync(string key, object value)
    {
        if (_settingsRepo is null || _coordinator is null || _shutdownCts.IsCancellationRequested)
        {
            return;
        }

        RunGuardedAsync(async () =>
        {
            string rawJson = System.Text.Json.JsonSerializer.Serialize(value);
            using var doc = System.Text.Json.JsonDocument.Parse(rawJson);
            await _dbGate.WaitAsync(_shutdownCts.Token);
            try
            {
                await _settingsRepo.SetAsync(key, doc.RootElement.Clone(), _shutdownCts.Token);
            }
            finally
            {
                _dbGate.Release();
            }

            _ = await _coordinator.LoadSettingsAsync(_shutdownCts.Token);
            _islandWindow?.PostPushMessage("settings:updated", new { key, value });
            _settingsWindow?.PostPushMessage("settings:updated", new { key, value });
        });
    }

    private bool ShouldHideIsland() =>
        _isLyricsStageOpen ||
        (_fullscreenDetector?.IsFullscreen == true &&
         _currentSettings.FullscreenAutoHide &&
         !_isSummonedOverFullscreen);

    private Task ToggleOrOpenKineticLyricsStageAsync()
    {
        if (_kineticLyricsWindow is not null)
        {
            _kineticLyricsWindow.Close();
            _kineticLyricsWindow = null;
            return Task.CompletedTask;
        }

        var stage = new KineticLyricsWindow(
            onMediaAction: action =>
            {
                if (_mediaSessionService is null)
                {
                    return;
                }

                RunGuardedAsync(action switch
                {
                    "previous" => () => _mediaSessionService.PreviousAsync(_shutdownCts.Token),
                    "next" => () => _mediaSessionService.NextAsync(_shutdownCts.Token),
                    _ => () => _mediaSessionService.PlayPauseAsync(_shutdownCts.Token),
                });
            },
            onSeek: targetSec =>
            {
                if (_mediaSessionService is null)
                {
                    return;
                }

                RunGuardedAsync(() => _mediaSessionService.SeekAsync(targetSec, _shutdownCts.Token));
            },
            onCloseRequested: () => _kineticLyricsWindow?.Close(),
            onSettingChanged: PersistWidgetSettingAsync);

        stage.Closed += (_, _) =>
        {
            if (ReferenceEquals(_kineticLyricsWindow, stage))
            {
                _kineticLyricsWindow = null;
            }

            _isLyricsStageOpen = false;
            bool hideIsland = ShouldHideIsland();
            _islandWindow?.SetFullscreenHidden(hideIsland);
            _islandAuraWindow?.SetHiddenState(_isManuallyHidden || hideIsland);
            _desktopWidgetsWindow?.SetFullscreenPaused(_fullscreenDetector?.IsFullscreen == true && _currentSettings.FullscreenAutoHide);

            ProcessMemoryTrimmer.ScheduleTrim(800, compactManagedHeap: false, _shutdownCts.Token);
        };

        stage.ApplySettings(_currentSettings);
        stage.PlaceOnMonitor(_targetMonitor);
        if (_latestMediaPayload is not null)
        {
            stage.UpdateMedia(_latestMediaPayload);
        }

        if (_latestLyricsPayload is not null)
        {
            stage.UpdateLyrics(_latestLyricsPayload);
        }

        _isLyricsStageOpen = true;
        _islandWindow?.SetFullscreenHidden(true);
        _islandAuraWindow?.SetHiddenState(true);
        _desktopWidgetsWindow?.SetFullscreenPaused(true);

        _kineticLyricsWindow = stage;
        stage.Show();
        _ = stage.Activate();
        return Task.CompletedTask;
    }

    private void RunGuardedAsync(Func<Task> asyncAction)
    {
        if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
        {
            return;
        }

        _ = Dispatcher.InvokeAsync(async () =>
        {
            try
            {
                await asyncAction();
            }
            catch (OperationCanceledException)
            {
                // Host is shutting down.
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"MyPartner host async operation failed: {ex.Message}");
            }
        });
    }

    private void ToggleManualHideFromHost()
    {
        _isManuallyHidden = !_isManuallyHidden;
        bool fullscreenHidden = ShouldHideIsland();
        _islandAuraWindow?.SetHiddenState(_isManuallyHidden || fullscreenHidden);
        _schedulerService?.SetVisibilityFlags(_fullscreenDetector?.IsFullscreen == true, _isManuallyHidden);
        _trayIconManager?.UpdateState(_isManuallyHidden, _currentSettings.DndMode, _currentSettings.PrivacyMode);
        _islandWindow?.PostPushMessage("island:command", new { command = "toggleHide" });
    }

    private void HandleSecondInstanceActivated()
    {
        if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
        {
            return;
        }

        _ = Dispatcher.BeginInvoke(() =>
        {
            if (_isManuallyHidden)
            {
                ToggleManualHideFromHost();
            }

            SummonOverFullscreenIfNeeded();
            RunGuardedAsync(() => OpenOrFocusAiStudioWindowAsync());
        });
    }

    private void PostToWindowSafely<TWindow>(
        Func<TWindow?> getWindow,
        Action<TWindow, string, object> post,
        string type,
        object payload)
        where TWindow : class
    {
        if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
        {
            return;
        }

        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.BeginInvoke(() => PostToWindowSafely(getWindow, post, type, payload));
            return;
        }

        TWindow? win = getWindow();
        if (win is not null)
        {
            post(win, type, payload);
        }
    }

    private Window? GetActiveDialogOwner()
    {
        if (_aiStudioWindow is { IsVisible: true, IsActive: true })
        {
            return _aiStudioWindow;
        }

        if (_settingsWindow is { IsVisible: true })
        {
            return _settingsWindow;
        }

        if (_aiStudioWindow is { IsVisible: true })
        {
            return _aiStudioWindow;
        }

        return null;
    }

    private sealed class StudioWindowActionsAdapter(
        System.Windows.Threading.Dispatcher dispatcher,
        Func<AiStudioWindow?> getStudioWindow,
        SettingsRepository settingsRepository,
        Func<HostSessionCoordinator?> getCoordinator) : IStudioWindowActions
    {
        public async Task ApplyWindowControlAsync(
            string action,
            string? stringValue = null,
            bool? boolValue = null,
            CancellationToken cancellationToken = default)
        {
            await dispatcher.InvokeAsync(() =>
            {
                AiStudioWindow? studio = getStudioWindow();
                studio?.ApplyWindowControl(action, stringValue, boolValue);
            }, System.Windows.Threading.DispatcherPriority.Normal, cancellationToken).Task.ConfigureAwait(false);

            if (action == "setTopmost" && boolValue.HasValue)
            {
                using var doc = System.Text.Json.JsonDocument.Parse(boolValue.Value ? "true" : "false");
                await settingsRepository.SetAsync("aiStudioTopmost", doc.RootElement.Clone(), cancellationToken).ConfigureAwait(false);
                HostSessionCoordinator? coord = getCoordinator();
                if (coord is not null)
                {
                    _ = await coord.LoadSettingsAsync(cancellationToken).ConfigureAwait(false);
                }
            }
            else if (action == "setBackdrop" && stringValue is "acrylic" or "mica" or "clear" or "bubble")
            {
                using var doc = System.Text.Json.JsonDocument.Parse($"\"{stringValue}\"");
                await settingsRepository.SetAsync("aiStudioBackdrop", doc.RootElement.Clone(), cancellationToken).ConfigureAwait(false);
                HostSessionCoordinator? coord = getCoordinator();
                if (coord is not null)
                {
                    _ = await coord.LoadSettingsAsync(cancellationToken).ConfigureAwait(false);
                }
            }
            else if (action == "setTheme" && stringValue is "light" or "dark")
            {
                using var doc = System.Text.Json.JsonDocument.Parse($"\"{stringValue}\"");
                await settingsRepository.SetAsync("aiStudioTheme", doc.RootElement.Clone(), cancellationToken).ConfigureAwait(false);
                HostSessionCoordinator? coord = getCoordinator();
                if (coord is not null)
                {
                    _ = await coord.LoadSettingsAsync(cancellationToken).ConfigureAwait(false);
                }
            }
        }
    }
}
