using MyPartner.Host.Services;
using Xunit;

namespace MyPartner.Host.Tests.Services;

public sealed class NotificationBridgeServiceTests
{
    [Fact]
    public void EvaluateBatch_IgnoresBaselineAndDeduplicatesByIdInRam()
    {
        var state = new NotificationBridgeState();
        HostSettingsSnapshot settings = HostSettingsSnapshot.Default;

        var initial = new[]
        {
            new BridgedNotificationCandidate(101, "WhatsApp", "WhatsApp.AUMID", "Old", "Pre-existing", DateTimeOffset.UtcNow.AddMinutes(-5)),
        };

        // Baseline pass records pre-existing IDs without emitting transient toasts.
        IReadOnlyList<TransientHudPayload> baselineEmits = state.EvaluateBatch(initial, settings, isBaselinePass: true);
        Assert.Empty(baselineEmits);

        // Re-scanning same ID still emits nothing; newly arrived ID emits once.
        var secondScan = new[]
        {
            initial[0],
            new BridgedNotificationCandidate(102, "Slack", "Slack.AUMID", "Alice", "Deploy finished", DateTimeOffset.UtcNow),
        };
        IReadOnlyList<TransientHudPayload> secondEmits = state.EvaluateBatch(secondScan, settings, isBaselinePass: false);
        Assert.Single(secondEmits);
        Assert.Equal("notification", secondEmits[0].Kind);
        Assert.Equal("Slack", secondEmits[0].AppName);
        Assert.Equal("Alice", secondEmits[0].Title);
        Assert.Equal("Deploy finished", secondEmits[0].Body);

        // Third scan with same ID does not repeat.
        Assert.Empty(state.EvaluateBatch(secondScan, settings, isBaselinePass: false));
    }

    [Fact]
    public void EvaluateBatch_RespectsModuleToggleDndMutedAppsAndPrivacyModeRedaction()
    {
        var state = new NotificationBridgeState();
        var batch = new[]
        {
            new BridgedNotificationCandidate(1, "Discord", "com.squirrel.Discord.Discord", "General", "Secret token 9999", DateTimeOffset.UtcNow),
            new BridgedNotificationCandidate(2, "WhatsApp", "5319275A.WhatsAppDesktop", "Budi", "OTP code 4321", DateTimeOffset.UtcNow),
        };

        // Bridge disabled -> no emissions.
        Assert.Empty(state.EvaluateBatch(
            batch,
            HostSettingsSnapshot.Default with { NotificationsBridgeEnabled = false },
            isBaselinePass: false));

        // Reset with fresh state for DND check.
        var dndState = new NotificationBridgeState();
        Assert.Empty(dndState.EvaluateBatch(
            batch,
            HostSettingsSnapshot.Default with { DndMode = true },
            isBaselinePass: false));

        // Muted app filtering + Privacy Mode redaction.
        var filteredState = new NotificationBridgeState();
        HostSettingsSnapshot privacyAndMuted = HostSettingsSnapshot.Default with
        {
            PrivacyMode = true,
            MutedNotificationApps = ["discord"],
        };

        IReadOnlyList<TransientHudPayload> emitted = filteredState.EvaluateBatch(batch, privacyAndMuted, isBaselinePass: false);
        Assert.Single(emitted);
        TransientHudPayload whatsApp = emitted[0];
        Assert.Equal("notification", whatsApp.Kind);
        Assert.Equal("WhatsApp", whatsApp.AppName);
        Assert.Null(whatsApp.Title);
        Assert.Equal("New message from WhatsApp", whatsApp.Body);
        Assert.DoesNotContain("OTP", whatsApp.Body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("4321", whatsApp.Body, StringComparison.Ordinal);
    }

    [Fact]
    public void ServiceStartAndDispose_NeverCrashesUnpackagedWithoutPackageIdentity()
    {
        using var service = new NotificationBridgeService((_, _) => { });
        service.Start();
        service.UpdateSettings(HostSettingsSnapshot.Default with { PrivacyMode = true });
        service.Dispose();
        service.Dispose();
    }
}
