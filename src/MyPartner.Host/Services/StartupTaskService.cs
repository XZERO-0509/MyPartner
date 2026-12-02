using System.IO;
using System.Runtime.InteropServices;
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
/// degrading cleanly with actionable feedback when running unpackaged in development.
/// </summary>
internal sealed class StartupTaskService
{
    public const string DefaultStartupTaskId = "MyPartnerStartup";

    private readonly string _taskId;
    private readonly IStartupTaskBackend _backend;

    public StartupTaskService(string taskId = DefaultStartupTaskId)
        : this(new WinRtStartupTaskBackend(), taskId)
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

    private sealed class WinRtStartupTaskBackend : IStartupTaskBackend
    {
        private const string UnpackagedHint =
            "Windows Startup requires Sparse Package identity. Run packaging/Register-SparsePackage.ps1 first, or toggle once packaged.";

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
                return new StartupTaskStatus(false, false, StartupTaskOutcome.UnpackagedOrUnavailable, UnpackagedHint);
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
                return new StartupToggleResult(false, false, StartupTaskOutcome.UnpackagedOrUnavailable, UnpackagedHint);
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
