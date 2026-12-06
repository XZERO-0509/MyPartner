namespace MyPartner.Core.Ai;

/// <summary>
/// Verified external HTTPS citation returned by grounded web research.
/// </summary>
public sealed record AiCitation(string Title, string Url);

/// <summary>
/// AI-proposed productivity action rendered as a 1-click user confirmation card.
/// </summary>
public sealed record AiProposedAction(
    string Kind,
    string Label,
    IReadOnlyDictionary<string, string> Params);

/// <summary>
/// Non-secret metadata persisted per AI message.
/// </summary>
public sealed record AiMessageMetadata(
    string ProviderId,
    string ModelName,
    bool UsedWebSearch,
    bool WebSearchDegraded,
    bool UsedOfflineFallback,
    bool HasImageSnip);

/// <summary>
/// Summary header of a persisted AI conversation or workspace session.
/// </summary>
public sealed record AiSessionSummary(
    string Id,
    string Title,
    string Mode,
    string ProviderId,
    string ModelName,
    bool Pinned,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string? Preview = null);

/// <summary>
/// Single persisted AI message (decrypted from DPAPI ciphertext when loaded).
/// </summary>
public sealed record AiMessageRecord(
    string Id,
    string SessionId,
    string Role,
    string Content,
    IReadOnlyList<AiCitation> Citations,
    IReadOnlyList<AiProposedAction> ProposedActions,
    AiMessageMetadata? Metadata,
    DateTimeOffset CreatedAt);

/// <summary>
/// Full AI session detail containing metadata and ordered conversation messages.
/// </summary>
public sealed record AiSessionDetail(
    AiSessionSummary Session,
    IReadOnlyList<AiMessageRecord> Messages);

/// <summary>
/// Masked representation of a DPAPI-protected provider API key returned safely to Settings UI.
/// </summary>
public sealed record AiProviderSecretInfo(
    string ProviderId,
    bool HasKey,
    string KeyHint);

/// <summary>
/// Availability status for a capability-tiered AI mode based on the user's configured provider,
/// subscription/API key models, or locally installed Ollama models.
/// </summary>
public sealed record AiTierAvailability(
    string TierId,
    string ModelId,
    string DisplayModel,
    string ProviderId,
    bool Unlocked,
    string? LockReason = null);

/// <summary>
/// Live AI routing and provider availability snapshot pushed to UI surfaces.
/// </summary>
public sealed record AiProviderStatusSnapshot(
    bool NetworkOnline,
    string ActiveProvider,
    string ActiveModel,
    string RoutingMode,
    bool OllamaRunning,
    IReadOnlyList<string> OllamaModels,
    AiProviderSecretInfo GeminiSecret,
    AiProviderSecretInfo OpenAiSecret,
    string StateBadge,
    string ActiveTier = "auto",
    IReadOnlyList<string>? DetectedCloudModels = null,
    IReadOnlyList<AiTierAvailability>? Tiers = null);

/// <summary>
/// Metadata and RAM token returned by Screen-Snip Vision capture.
/// </summary>
public sealed record AiSnipCaptureResult(
    bool Cancelled,
    string? SnipId,
    string? PreviewDataUrl,
    int Width,
    int Height);

/// <summary>
/// Worksheet specification for multi-sheet Excel exports.
/// </summary>
public sealed record AiExportSheet(
    string Name,
    IReadOnlyList<string> Headers,
    IReadOnlyList<IReadOnlyList<string>> Rows);

/// <summary>
/// Input request for exporting AI summaries, translations, or spreadsheets.
/// </summary>
public sealed record AiExportDocumentRequest(
    string Format,
    string Title,
    string Content,
    IReadOnlyList<AiCitation>? Citations = null,
    IReadOnlyList<AiExportSheet>? Sheets = null);

/// <summary>
/// Native export outcome returned to AI Studio.
/// </summary>
public sealed record AiExportResult(
    bool Cancelled,
    bool Success,
    string? SavedPath,
    string Format,
    string? ErrorMessage = null);

/// <summary>
/// Streaming delta push payload sent from C# Host to Island or AI Studio WebView2.
/// </summary>
public sealed record AiStreamDeltaEvent(
    string RequestId,
    string? SessionId,
    string DeltaText,
    bool Done,
    IReadOnlyList<AiCitation>? Citations,
    IReadOnlyList<AiProposedAction>? ProposedActions,
    string UsedProvider,
    string UsedModel,
    bool IsOfflineFallback,
    bool WebSearchDegraded = false,
    string? ErrorCode = null,
    string? ErrorMessage = null);
