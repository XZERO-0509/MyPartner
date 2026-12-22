using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Windows.ApplicationModel;

namespace MyPartner.Host.Services;

internal enum StartupTaskOutcome
{
    Enabled,
    Disabled,
    DisabledByUser,
    DisabledByPolicy,
    EnabledByPolicy,
    UnpackagedOrUnavailable,
    DeniedBySystem,
}

internal sealed record StartupToggleResult(
    bool Success,
    bool Enabled,
    StartupTaskOutcome Outcome,
    string? Message);

internal sealed record StartupTaskStatus(
    bool IsAvailable,
    bool IsEnabled,
    StartupTaskOutcome Outcome,
    string? Message)
{
    public bool IsPackaged =>
        IsAvailable &&
        Outcome is StartupTaskOutcome.Enabled
            or StartupTaskOutcome.EnabledByPolicy
            or StartupTaskOutcome.Disabled
            or StartupTaskOutcome.DisabledByUser
            or StartupTaskOutcome.DisabledByPolicy;
}

internal interface IStartupTaskBackend
{
    Task<StartupTaskStatus> GetStatusAsync(string taskId, CancellationToken cancellationToken);
    Task<StartupToggleResult> SetEnabledAsync(string taskId, bool enabled, CancellationToken cancellationToken);
}

/// <summary>
/// Wraps WinRT <see cref="StartupTask"/> for MSIX/Sparse Package auto-start registration,
/// automatically falling back to <c>HKCU\Software\Microsoft\Windows\CurrentVersion\Run</c>
/// when running as an unpackaged standalone <c>.exe</c> installer build.
/// </summary>
internal sealed class StartupTaskService
{
    public const string DefaultStartupTaskId = "MyPartnerStartup";

    private readonly string _taskId;
    private readonly IStartupTaskBackend _backend;

    public StartupTaskService(string taskId = DefaultStartupTaskId)
        : this(new WinRtStartupTaskBackend(new RegistryStartupTaskBackend()), taskId)
    {
    }

    internal StartupTaskService(IStartupTaskBackend backend, string taskId = DefaultStartupTaskId)
    {
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
        _taskId = string.IsNullOrWhiteSpace(taskId)
            ? throw new ArgumentException("Startup task ID cannot be empty.", nameof(taskId))
            : taskId.Trim();
    }

    public Task<StartupTaskStatus> GetStatusAsync(CancellationToken cancellationToken = default) =>
        _backend.GetStatusAsync(_taskId, cancellationToken);

    public Task<StartupToggleResult> SetEnabledAsync(bool enabled, CancellationToken cancellationToken = default) =>
        _backend.SetEnabledAsync(_taskId, enabled, cancellationToken);

    internal sealed class RegistryStartupTaskBackend : IStartupTaskBackend
    {
        internal const string DefaultRunSubKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        internal const string DefaultValueName = "MyPartner";

        private readonly string _subKeyPath;
        private readonly string _valueName;
        private readonly Func<string?> _exePathProvider;

        public RegistryStartupTaskBackend(
            string subKeyPath = DefaultRunSubKey,
            string valueName = DefaultValueName,
            Func<string?>? exePathProvider = null)
        {
            _subKeyPath = string.IsNullOrWhiteSpace(subKeyPath) ? DefaultRunSubKey : subKeyPath;
            _valueName = string.IsNullOrWhiteSpace(valueName) ? DefaultValueName : valueName;
            _exePathProvider = exePathProvider ?? (() => Environment.ProcessPath);
        }

        public Task<StartupTaskStatus> GetStatusAsync(string taskId, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using RegistryKey? key = Registry.CurrentUser.OpenSubKey(_subKeyPath, writable: false);
                string? value = key?.GetValue(_valueName) as string;
                bool enabled = !string.IsNullOrWhiteSpace(value);
                return Task.FromResult(new StartupTaskStatus(
                    IsAvailable: true,
                    IsEnabled: enabled,
                    Outcome: enabled ? StartupTaskOutcome.Enabled : StartupTaskOutcome.Disabled,
                    Message: null));
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
            {
                return Task.FromResult(new StartupTaskStatus(false, false, StartupTaskOutcome.DeniedBySystem, ex.Message));
            }
        }

        public Task<StartupToggleResult> SetEnabledAsync(string taskId, bool enabled, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using RegistryKey key = Registry.CurrentUser.CreateSubKey(_subKeyPath, writable: true);
                if (enabled)
                {
                    string? exePath = _exePathProvider();
                    if (string.IsNullOrWhiteSpace(exePath))
                    {
                        return Task.FromResult(new StartupToggleResult(
                            false,
                            false,
                            StartupTaskOutcome.UnpackagedOrUnavailable,
                            "Unable to resolve MyPartner executable path for Windows Startup."));
                    }

                    key.SetValue(_valueName, $"\"{exePath}\"", RegistryValueKind.String);
                    return Task.FromResult(new StartupToggleResult(true, true, StartupTaskOutcome.Enabled, null));
                }

                key.DeleteValue(_valueName, throwOnMissingValue: false);
                return Task.FromResult(new StartupToggleResult(true, false, StartupTaskOutcome.Disabled, null));
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
            {
                return Task.FromResult(new StartupToggleResult(false, false, StartupTaskOutcome.DeniedBySystem, ex.Message));
            }
        }
    }

    private sealed class WinRtStartupTaskBackend : IStartupTaskBackend
    {
        private readonly IStartupTaskBackend _fallback;

        public WinRtStartupTaskBackend(IStartupTaskBackend fallback)
        {
            _fallback = fallback;
        }

        public async Task<StartupTaskStatus> GetStatusAsync(string taskId, CancellationToken cancellationToken)
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                StartupTask task = await StartupTask.GetAsync(taskId).AsTask(cancellationToken).ConfigureAwait(false);
                StartupTaskOutcome outcome = MapState(task.State);
                bool enabled = outcome is StartupTaskOutcome.Enabled or StartupTaskOutcome.EnabledByPolicy;
                return new StartupTaskStatus(true, enabled, outcome, null);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex) when (IsUnpackagedOrUnavailableException(ex))
            {
                return await _fallback.GetStatusAsync(taskId, cancellationToken).ConfigureAwait(false);
            }
        }

        public async Task<StartupToggleResult> SetEnabledAsync(string taskId, bool enabled, CancellationToken cancellationToken)
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                StartupTask task = await StartupTask.GetAsync(taskId).AsTask(cancellationToken).ConfigureAwait(false);
                StartupTaskState state = task.State;

                if (enabled)
                {
                    switch (state)
                    {
                        case StartupTaskState.Enabled:
                            return new StartupToggleResult(true, true, StartupTaskOutcome.Enabled, null);

                        case StartupTaskState.EnabledByPolicy:
                            return new StartupToggleResult(true, true, StartupTaskOutcome.EnabledByPolicy, null);

                        case StartupTaskState.DisabledByUser:
                            return new StartupToggleResult(
                                false,
                                false,
                                StartupTaskOutcome.DisabledByUser,
                                "Windows Startup is disabled by user preference. Re-enable MyPartner in Windows Settings > Apps > Startup.");

                        case StartupTaskState.DisabledByPolicy:
                            return new StartupToggleResult(
                                false,
                                false,
                                StartupTaskOutcome.DisabledByPolicy,
                                "Windows Startup is disabled by system administrator policy.");

                        case StartupTaskState.Disabled:
                        default:
                            StartupTaskState next = await task.RequestEnableAsync().AsTask(cancellationToken).ConfigureAwait(false);
                            StartupTaskOutcome nextOutcome = MapState(next);
                            bool nowEnabled = nextOutcome is StartupTaskOutcome.Enabled or StartupTaskOutcome.EnabledByPolicy;
                            return nowEnabled
                                ? new StartupToggleResult(true, true, nextOutcome, null)
                                : new StartupToggleResult(
                                    false,
                                    false,
                                    nextOutcome,
                                    "Windows declined enabling Startup automatically. Check Windows Settings > Apps > Startup.");
                    }
                }

                if (state == StartupTaskState.EnabledByPolicy)
                {
                    return new StartupToggleResult(
                        false,
                        true,
                        StartupTaskOutcome.EnabledByPolicy,
                        "Windows Startup is enforced by system administrator policy and cannot be disabled here.");
                }

                if (state == StartupTaskState.Enabled)
                {
                    task.Disable();
                }

                return new StartupToggleResult(true, false, StartupTaskOutcome.Disabled, null);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex) when (IsUnpackagedOrUnavailableException(ex))
            {
                return await _fallback.SetEnabledAsync(taskId, enabled, cancellationToken).ConfigureAwait(false);
            }
        }

        private static StartupTaskOutcome MapState(StartupTaskState state) => state switch
        {
            StartupTaskState.Enabled => StartupTaskOutcome.Enabled,
            StartupTaskState.EnabledByPolicy => StartupTaskOutcome.EnabledByPolicy,
            StartupTaskState.DisabledByUser => StartupTaskOutcome.DisabledByUser,
            StartupTaskState.DisabledByPolicy => StartupTaskOutcome.DisabledByPolicy,
            _ => StartupTaskOutcome.Disabled,
        };

        private static bool IsUnpackagedOrUnavailableException(Exception ex) =>
            ex is InvalidOperationException
                or COMException
                or UnauthorizedAccessException
                or FileNotFoundException
                or PlatformNotSupportedException
                or TypeLoadException;
    }
}
