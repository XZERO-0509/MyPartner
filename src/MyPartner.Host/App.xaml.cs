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

    private Mutex? _singleInstanceMutex;
    private bool _ownsMutex;

    private SqliteConnection? _dbConnection;
    private CoreWebView2Environment? _webViewEnvironment;
    private HostSessionCoordinator? _coordinator;
    private IslandWindow? _islandWindow;
    private SettingsWindow? _settingsWindow;
    private TrayIconManager? _trayIconManager;
    private FullscreenDetector? _fullscreenDetector;
    private GlobalHotkeyManager? _hotkeyManager;
    private MediaSessionService? _mediaSessionService;
    private AudioBrightnessService? _audioBrightnessService;
    private SystemStatusService? _systemStatusService;
    private PrivacyIndicatorService? _privacyIndicatorService;

    private IReadOnlyList<DisplayMonitorInfo> _monitors = [];
    private DisplayMonitorInfo? _targetMonitor;
    private HostSettingsSnapshot _currentSettings = HostSettingsSnapshot.Default;
    private bool _isManuallyHidden;
    private bool _isSummonedOverFullscreen;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool createdNew);
        _ownsMutex = createdNew;
        if (!createdNew)
        {
            Shutdown(0);
            return;
        }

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

    protected override void OnExit(ExitEventArgs e)
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;

        _hotkeyManager?.Dispose();
        _hotkeyManager = null;

        _mediaSessionService?.Dispose();
        _mediaSessionService = null;

        _audioBrightnessService?.Dispose();
        _audioBrightnessService = null;

        _systemStatusService?.Dispose();
        _systemStatusService = null;

        _privacyIndicatorService?.Dispose();
        _privacyIndicatorService = null;

        _fullscreenDetector?.Dispose();
        _fullscreenDetector = null;

        _trayIconManager?.Dispose();
        _trayIconManager = null;

        _settingsWindow?.Close();
        _settingsWindow = null;

        _islandWindow?.Close();
        _islandWindow = null;

        _dbConnection?.Dispose();
        _dbConnection = null;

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
        var productivityRepo = new ProductivityRepository(_dbConnection);
        var calendarRepo = new CalendarRepository(_dbConnection);
        var shelfClipboardRepo = new ShelfClipboardRepository(_dbConnection, storagePaths.ClipboardImagesDir);
        var backupService = new BackupService(_dbConnection);

        var systemActions = new HostSystemActions(
            Dispatcher,
            setHitRects: HandleSetHitRects,
            requestFocus: () => _islandWindow?.RequestFocus(),
            releaseFocus: () => _islandWindow?.ReleaseFocus(),
            openSettingsWindowAsync: OpenOrFocusSettingsWindowAsync,
            getDialogOwner: GetActiveDialogOwner,
            getDragSource: () => _islandWindow);

        var dispatcher = new HostCommandDispatcher(
            settingsRepo,
            productivityRepo,
            calendarRepo,
            shelfClipboardRepo,
            backupService,
            fileShelfActions: systemActions,
            systemWindowActions: systemActions,
            clipboardImagesDir: storagePaths.ClipboardImagesDir);

        _mediaSessionService = new MediaSessionService(PostToIslandSafely);
        _audioBrightnessService = new AudioBrightnessService(PostToIslandSafely);
        _systemStatusService = new SystemStatusService(PostToIslandSafely, Dispatcher);
        _privacyIndicatorService = new PrivacyIndicatorService(PostToIslandSafely);

        dispatcher.BindMediaControlService(_mediaSessionService);
        dispatcher.BindAudioControlService(_audioBrightnessService);
        dispatcher.BindDisplayBrightnessService(_audioBrightnessService);

        Volatile.Write(ref _monitors, MonitorHelper.EnumerateMonitors());
        _coordinator = new HostSessionCoordinator(
            dispatcher,
            settingsRepo,
            shelfClipboardRepo,
            pushToIsland: (type, payload) => _islandWindow?.PostPushMessage(type, payload),
            pushToSettings: (type, payload) => _settingsWindow?.PostPushMessage(type, payload),
            getMonitors: () => Volatile.Read(ref _monitors),
            onSettingsChanged: ApplySettingsToHost);

        _currentSettings = await _coordinator.LoadSettingsAsync();
        _targetMonitor = MonitorHelper.SelectTargetMonitor(Volatile.Read(ref _monitors), _currentSettings.TargetMonitorId);

        _webViewEnvironment = await CoreWebView2Environment.CreateAsync(
            browserExecutableFolder: null,
            userDataFolder: storagePaths.WebView2DataDir);

        _islandWindow = new IslandWindow();
        _islandWindow.ApplyMonitorPlacement(_targetMonitor, _currentSettings.ScalePercent);
        _islandWindow.Show();

        _fullscreenDetector = new FullscreenDetector();
        _fullscreenDetector.SetTargetMonitor(_targetMonitor);
        _fullscreenDetector.SetExcludedHandles(_islandWindow.WindowHandle, _islandWindow.DropOverlayHandle);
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
            onQuit: () => Shutdown(0));

        ApplySettingsToHost(_currentSettings);
        _mediaSessionService.Start();
        _audioBrightnessService.Start();
        _systemStatusService.Start();
        _privacyIndicatorService.Start();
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
                _privacyIndicatorService?.PublishCurrentState();
                _systemStatusService?.PublishCurrentState();
                if (_fullscreenDetector?.IsFullscreen == true)
                {
                    _islandWindow?.PostPushMessage("fullscreen:state", new { isFullscreen = true });
                }
            },
            onFilesDroppedAsync: files => _coordinator.HandleDroppedFilesAsync(files));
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
                object bootstrap = await _coordinator.BuildBootstrapPayloadAsync();
                settingsWindow.PostPushMessage("app:bootstrap", bootstrap);
            });
    }

    private void ApplySettingsToHost(HostSettingsSnapshot settings)
    {
        if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
        {
            return;
        }

        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.BeginInvoke(() => ApplySettingsToHost(settings));
            return;
        }

        _currentSettings = settings;
        IReadOnlyList<DisplayMonitorInfo> monitors = MonitorHelper.EnumerateMonitors();
        Volatile.Write(ref _monitors, monitors);
        _targetMonitor = MonitorHelper.SelectTargetMonitor(monitors, settings.TargetMonitorId);

        _islandWindow?.ApplyMonitorPlacement(_targetMonitor, settings.ScalePercent);

        if (_fullscreenDetector is not null)
        {
            _fullscreenDetector.SetTargetMonitor(_targetMonitor);
            if (!settings.FullscreenAutoHide)
            {
                _isSummonedOverFullscreen = false;
            }

            _islandWindow?.SetFullscreenHidden(
                _fullscreenDetector.IsFullscreen &&
                settings.FullscreenAutoHide &&
                !_isSummonedOverFullscreen);
        }

        _ = _hotkeyManager?.RegisterBindings(settings.ToHotkeyBindings());
        _trayIconManager?.UpdateState(_isManuallyHidden, settings.DndMode, settings.PrivacyMode);

        _mediaSessionService?.UpdateSettings(settings);
        _audioBrightnessService?.UpdateSettings(settings);
        _audioBrightnessService?.SetTargetMonitorHandle(_targetMonitor?.Handle ?? nint.Zero);
        _systemStatusService?.UpdateSettings(settings);
        _privacyIndicatorService?.UpdateSettings(settings);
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
            _settingsWindow?.WindowHandle ?? nint.Zero);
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
        _islandWindow?.SetFullscreenHidden(isFullscreen && _currentSettings.FullscreenAutoHide);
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
        }
    }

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
        _trayIconManager?.UpdateState(_isManuallyHidden, _currentSettings.DndMode, _currentSettings.PrivacyMode);
        _islandWindow?.PostPushMessage("island:command", new { command = "toggleHide" });
    }

    private Window? GetActiveDialogOwner()
    {
        if (_settingsWindow is { IsVisible: true })
        {
            return _settingsWindow;
        }

        return null;
    }
}
