using System.ComponentModel;
using System.Runtime;

namespace MyPartner.Host.Interop;

/// <summary>
/// Reclaims unused managed/LOH heap pages and OS working-set pages after startup
/// and after heavy modals or native models are released.
/// </summary>
internal static class ProcessMemoryTrimmer
{
    private const long MinTrimIntervalMs = 5000;
    private static long _lastTrimTickMs;

    public static void TrimWorkingSet(bool compactManagedHeap = false)
    {
        try
        {
            if (compactManagedHeap)
            {
                GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
                GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
                GC.WaitForPendingFinalizers();
            }

            _ = Win32Interop.SetProcessWorkingSetSize(
                Win32Interop.GetCurrentProcess(),
                new nint(-1),
                new nint(-1));
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or PlatformNotSupportedException)
        {
            // Best-effort OS working-set trim.
        }
    }

    public static void ScheduleTrim(int delayMs, bool compactManagedHeap = false, CancellationToken ct = default)
    {
        long now = Environment.TickCount64;
        long prev = Volatile.Read(ref _lastTrimTickMs);
        if (!compactManagedHeap && prev != 0 && now - prev < MinTrimIntervalMs)
        {
            return;
        }

        Volatile.Write(ref _lastTrimTickMs, now);
        int boundedDelay = Math.Max(0, delayMs);

        _ = Task.Run(async () =>
        {
            try
            {
                if (boundedDelay > 0)
                {
                    await Task.Delay(boundedDelay, ct).ConfigureAwait(false);
                }

                if (!ct.IsCancellationRequested)
                {
                    TrimWorkingSet(compactManagedHeap);
                }
            }
            catch (OperationCanceledException)
            {
                // Ignore during shutdown.
            }
        }, CancellationToken.None);
    }
}
