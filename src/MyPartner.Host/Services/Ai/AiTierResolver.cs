using System.Globalization;
using System.Text.RegularExpressions;
using MyPartner.Core.Ai;

namespace MyPartner.Host.Services.Ai;

/// <summary>
/// Evaluates which AI capability tiers (<c>auto</c>, <c>everyday</c>, <c>deep</c>, <c>complex</c>)
/// are unlocked on this device based on the user's configured provider, live API key / subscription
/// models, and locally installed Ollama models.
/// </summary>
internal static partial class AiTierResolver
{
    public static IReadOnlyList<AiTierAvailability> ResolveTiers(
        HostSettingsSnapshot settings,
        bool networkOnline,
        bool geminiHasKey,
        bool geminiLiveOk,
        IReadOnlyList<string> liveGeminiModels,
        bool openAiHasKey,
        bool openAiLiveOk,
        IReadOnlyList<string> liveOpenAiModels,
        bool ollamaRunning,
        IReadOnlyList<string> ollamaModels)
    {
        ArgumentNullException.ThrowIfNull(settings);

        string effectiveProvider = DetermineEffectiveProvider(
            settings,
            networkOnline,
            geminiHasKey,
            openAiHasKey,
            ollamaRunning);

        return ResolveTiersForProvider(
            effectiveProvider,
            settings,
            geminiHasKey,
            geminiLiveOk,
            liveGeminiModels,
            openAiHasKey,
            openAiLiveOk,
            liveOpenAiModels,
            ollamaRunning,
            ollamaModels);
    }

    public static IReadOnlyList<AiTierAvailability> ResolveTiersForProvider(
        string providerId,
        HostSettingsSnapshot settings,
        bool geminiHasKey,
        bool geminiLiveOk,
        IReadOnlyList<string> liveGeminiModels,
        bool openAiHasKey,
        bool openAiLiveOk,
        IReadOnlyList<string> liveOpenAiModels,
        bool ollamaRunning,
        IReadOnlyList<string> ollamaModels)
    {
        (AiTierAvailability everyday, AiTierAvailability deep, AiTierAvailability complex) = providerId switch
        {
            "gemini" => ResolveGeminiTiers(settings, geminiHasKey, geminiLiveOk, liveGeminiModels),
            "openaiCompat" => ResolveOpenAiTiers(settings, openAiHasKey, openAiLiveOk, liveOpenAiModels),
            _ => ResolveOllamaTiers(ollamaRunning, ollamaModels),
        };

        bool anyUnlocked = everyday.Unlocked || deep.Unlocked || complex.Unlocked;
        string autoModelId = deep.Unlocked && !string.IsNullOrWhiteSpace(deep.ModelId)
            ? deep.ModelId
            : (everyday.Unlocked ? everyday.ModelId : complex.ModelId);

        var autoTier = new AiTierAvailability(
            TierId: "auto",
            ModelId: autoModelId,
            DisplayModel: "Beradaptasi dengan kebutuhan...",
            ProviderId: providerId,
            Unlocked: anyUnlocked,
            LockReason: anyUnlocked ? null : everyday.LockReason);

        return [autoTier, everyday, deep, complex];
    }

    public static string ResolveModelForPrompt(
        HostSettingsSnapshot settings,
        string providerId,
        IReadOnlyList<AiTierAvailability> tiers,
        string mode,
        string prompt,
        bool webSearch,
        bool hasImage)
    {
        ArgumentNullException.ThrowIfNull(settings);

        string configuredFallback = providerId switch
        {
            "openaiCompat" => settings.AiOpenAiModel,
            "ollama" => settings.AiOllamaModel,
            _ => settings.AiGeminiModel,
        };

        string selectedTier = settings.AiModelTier;
        if (string.Equals(selectedTier, "custom", StringComparison.OrdinalIgnoreCase))
        {
            return configuredFallback;
        }

        IReadOnlyList<AiTierAvailability> providerTiers = tiers.Where(t => t.ProviderId == providerId).ToArray();
        if (selectedTier is "everyday" or "deep" or "complex")
        {
            AiTierAvailability? match = providerTiers.FirstOrDefault(t =>
                t.TierId == selectedTier && t.Unlocked && !string.IsNullOrWhiteSpace(t.ModelId));
            if (match is not null)
            {
                return match.ModelId;
            }

            AiTierAvailability? bestAvailable =
                providerTiers.FirstOrDefault(t => t.TierId == "deep" && t.Unlocked && !string.IsNullOrWhiteSpace(t.ModelId)) ??
                providerTiers.FirstOrDefault(t => t.TierId == "everyday" && t.Unlocked && !string.IsNullOrWhiteSpace(t.ModelId)) ??
                providerTiers.FirstOrDefault(t => t.TierId == "complex" && t.Unlocked && !string.IsNullOrWhiteSpace(t.ModelId));
            return bestAvailable?.ModelId ?? configuredFallback;
        }

        // Smart Auto routing ("auto")
        string recommendedTier = ClassifyPromptTier(mode, prompt, webSearch, hasImage);
        string[] preferenceOrder = recommendedTier switch
        {
            "complex" => ["complex", "deep", "everyday"],
            "deep" => ["deep", "everyday", "complex"],
            _ => ["everyday", "deep", "complex"],
        };

        foreach (string tierKey in preferenceOrder)
        {
            AiTierAvailability? candidate = providerTiers.FirstOrDefault(t =>
                t.TierId == tierKey && t.Unlocked && !string.IsNullOrWhiteSpace(t.ModelId));
            if (candidate is not null)
            {
                return candidate.ModelId;
            }
        }

        return configuredFallback;
    }

    public static string FormatModelDisplayName(string rawModelId)
    {
        if (string.IsNullOrWhiteSpace(rawModelId))
        {
            return string.Empty;
        }

        string trimmed = rawModelId.Trim();
        if (!trimmed.Contains('-', StringComparison.Ordinal) &&
            !trimmed.Contains(':', StringComparison.Ordinal))
        {
            return trimmed.Length <= 24 ? CultureInfo.InvariantCulture.TextInfo.ToTitleCase(trimmed) : trimmed;
        }

        string withoutPreview = Regex.Replace(trimmed, @"-preview$", string.Empty, RegexOptions.IgnoreCase);
        if (withoutPreview.Contains(':', StringComparison.Ordinal))
        {
            return trimmed;
        }

        string[] parts = withoutPreview.Split('-', StringSplitOptions.RemoveEmptyEntries);
        List<string> formatted = new(parts.Length);
        foreach (string part in parts)
        {
            if (double.TryParse(part, NumberStyles.Any, CultureInfo.InvariantCulture, out _))
            {
                formatted.Add(part);
                continue;
            }

            string lower = part.ToLowerInvariant();
            formatted.Add(lower switch
            {
                "gpt" => "GPT",
                "o1" => "o1",
                "o3" => "o3",
                "o4" => "o4",
                "r1" => "R1",
                _ => char.ToUpperInvariant(part[0]) + part[1..],
            });
        }

        return string.Join(' ', formatted);
    }

    public static bool IsLoopbackUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out Uri? uri))
        {
            return false;
        }

        return uri.IsLoopback ||
               string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(uri.Host, "127.0.0.1", StringComparison.Ordinal);
    }

    private static string DetermineEffectiveProvider(
        HostSettingsSnapshot settings,
        bool networkOnline,
        bool geminiHasKey,
        bool openAiHasKey,
        bool ollamaRunning)
    {
        if (settings.AiRoutingMode == "offlineOnly")
        {
            return "ollama";
        }

        if (settings.AiRoutingMode == "auto")
        {
            if (!networkOnline)
            {
                return "ollama";
            }

            if (settings.AiActiveCloudProvider == "gemini" && !geminiHasKey && ollamaRunning)
            {
                return "ollama";
            }

            if (settings.AiActiveCloudProvider == "openaiCompat" &&
                !openAiHasKey &&
                !IsLoopbackUrl(settings.AiOpenAiBaseUrl) &&
                ollamaRunning)
            {
                return "ollama";
            }
        }

        return settings.AiActiveCloudProvider;
    }

    private static (AiTierAvailability Everyday, AiTierAvailability Deep, AiTierAvailability Complex) ResolveGeminiTiers(
        HostSettingsSnapshot settings,
        bool hasKey,
        bool liveOk,
        IReadOnlyList<string> liveModels)
    {
        if (!hasKey)
        {
            const string lockMsg = "Masukkan Gemini API key di Settings";
            return (
                new AiTierAvailability("everyday", string.Empty, "Gemini Flash", "gemini", false, lockMsg),
                new AiTierAvailability("deep", string.Empty, "Gemini Mid / Pro", "gemini", false, lockMsg),
                new AiTierAvailability("complex", string.Empty, "Gemini Pro / Complex", "gemini", false, lockMsg));
        }

        IReadOnlyList<string> rawAvailable = liveOk && liveModels.Count > 0
            ? liveModels
            : [settings.AiGeminiModel];

        string[] filtered = rawAvailable.Where(GeminiAiProvider.IsChatCapableGeminiModel).ToArray();
        IReadOnlyList<string> available = filtered.Length > 0 ? filtered : rawAvailable;

        string? everydayModel = FindBestMatch(
            available,
            m => m.Contains("3.5-flash-lite", StringComparison.OrdinalIgnoreCase),
            m => m.Contains("3.1-flash-lite", StringComparison.OrdinalIgnoreCase),
            m => m.Contains("flash-lite", StringComparison.OrdinalIgnoreCase),
            m => m.Contains("hydrogen", StringComparison.OrdinalIgnoreCase),
            m => m.Contains("3.6-flash", StringComparison.OrdinalIgnoreCase),
            m => m.Contains("3.5-flash", StringComparison.OrdinalIgnoreCase),
            m => m.Contains("2.5-flash", StringComparison.OrdinalIgnoreCase),
            m => m.Contains("flash", StringComparison.OrdinalIgnoreCase),
            _ => true);

        string? deepModel = FindBestMatch(
            available,
            m => m.Contains("3.6-flash", StringComparison.OrdinalIgnoreCase),
            m => m.Contains("3.5-flash", StringComparison.OrdinalIgnoreCase) && !m.Contains("lite", StringComparison.OrdinalIgnoreCase),
            m => m.Contains("neon", StringComparison.OrdinalIgnoreCase),
            m => m.Contains("argon", StringComparison.OrdinalIgnoreCase),
            m => m.Contains("3.8-flash", StringComparison.OrdinalIgnoreCase),
            m => m.Contains("2.5-flash", StringComparison.OrdinalIgnoreCase) && !m.Contains("lite", StringComparison.OrdinalIgnoreCase),
            m => m.Contains("3-flash", StringComparison.OrdinalIgnoreCase) && !m.Contains("lite", StringComparison.OrdinalIgnoreCase),
            m => m.Contains("2.5-pro", StringComparison.OrdinalIgnoreCase),
            m => m.Contains("thinking", StringComparison.OrdinalIgnoreCase),
            m => m.Contains("pro", StringComparison.OrdinalIgnoreCase) && !m.Contains("pro-vision", StringComparison.OrdinalIgnoreCase),
            m => !m.Contains("lite", StringComparison.OrdinalIgnoreCase));

        string? complexModel = FindBestMatch(
            available,
            m => m.Contains("carbon", StringComparison.OrdinalIgnoreCase),
            m => m.Contains("ultra", StringComparison.OrdinalIgnoreCase),
            m => m.Contains("argon", StringComparison.OrdinalIgnoreCase),
            m => m.Contains("gemini-3-pro", StringComparison.OrdinalIgnoreCase) || m.Contains("3.1-pro", StringComparison.OrdinalIgnoreCase),
            m => m.Contains("2.5-pro", StringComparison.OrdinalIgnoreCase),
            m => m.Contains("gemini-4", StringComparison.OrdinalIgnoreCase),
            m => m.Contains("pro", StringComparison.OrdinalIgnoreCase) && !m.Contains("pro-vision", StringComparison.OrdinalIgnoreCase));

        var everyday = !string.IsNullOrWhiteSpace(everydayModel)
            ? new AiTierAvailability("everyday", everydayModel, FormatModelDisplayName(everydayModel), "gemini", true)
            : new AiTierAvailability("everyday", string.Empty, "Gemini Flash", "gemini", false, "Tidak ada model ringan terdeteksi");

        var deep = !string.IsNullOrWhiteSpace(deepModel)
            ? new AiTierAvailability("deep", deepModel, FormatModelDisplayName(deepModel), "gemini", true)
            : new AiTierAvailability("deep", string.Empty, "Gemini Mid / Pro", "gemini", false, "Model analisis lebih dalam belum tersedia pada API key ini");

        var complex = !string.IsNullOrWhiteSpace(complexModel)
            ? new AiTierAvailability("complex", complexModel, FormatModelDisplayName(complexModel), "gemini", true)
            : new AiTierAvailability("complex", string.Empty, "Pro / Complex", "gemini", false, "Model Pro/Complex tidak tersedia pada API key ini");

        return (everyday, deep, complex);
    }

    private static (AiTierAvailability Everyday, AiTierAvailability Deep, AiTierAvailability Complex) ResolveOpenAiTiers(
        HostSettingsSnapshot settings,
        bool hasKey,
        bool liveOk,
        IReadOnlyList<string> liveModels)
    {
        bool isLocalEndpoint = IsLoopbackUrl(settings.AiOpenAiBaseUrl);
        if (!hasKey && !isLocalEndpoint)
        {
            const string lockMsg = "Masukkan API key / endpoint di Settings";
            return (
                new AiTierAvailability("everyday", string.Empty, "Fast / Mini", "openaiCompat", false, lockMsg),
                new AiTierAvailability("deep", string.Empty, "Standard / Neon", "openaiCompat", false, lockMsg),
                new AiTierAvailability("complex", string.Empty, "Pro / Reasoning", "openaiCompat", false, lockMsg));
        }

        IReadOnlyList<string> available = liveOk && liveModels.Count > 0
            ? liveModels
            : [settings.AiOpenAiModel];

        string? everydayModel = FindBestMatch(
            available,
            m => m.Contains("hydrogen", StringComparison.OrdinalIgnoreCase),
            m => m.Contains("mini", StringComparison.OrdinalIgnoreCase) || m.Contains("nano", StringComparison.OrdinalIgnoreCase),
            m => m.Contains("haiku", StringComparison.OrdinalIgnoreCase) || m.Contains("flash", StringComparison.OrdinalIgnoreCase) || m.Contains("instant", StringComparison.OrdinalIgnoreCase),
            m => m.Contains("7b", StringComparison.OrdinalIgnoreCase) || m.Contains("8b", StringComparison.OrdinalIgnoreCase),
            m => m.Contains("deepseek-chat", StringComparison.OrdinalIgnoreCase),
            _ => true);

        string? deepModel = FindBestMatch(
            available,
            m => m.Contains("neon", StringComparison.OrdinalIgnoreCase),
            m => m.Contains("gpt-4o", StringComparison.OrdinalIgnoreCase) && !m.Contains("mini", StringComparison.OrdinalIgnoreCase),
            m => m.Contains("gpt-4.1", StringComparison.OrdinalIgnoreCase) && !m.Contains("mini", StringComparison.OrdinalIgnoreCase) && !m.Contains("nano", StringComparison.OrdinalIgnoreCase),
            m => m.Contains("gpt-5", StringComparison.OrdinalIgnoreCase) && !m.Contains("mini", StringComparison.OrdinalIgnoreCase) && !m.Contains("nano", StringComparison.OrdinalIgnoreCase) && !m.Contains("pro", StringComparison.OrdinalIgnoreCase),
            m => m.Contains("sonnet", StringComparison.OrdinalIgnoreCase),
            m => m.Contains("deepseek-chat", StringComparison.OrdinalIgnoreCase),
            m => m.Contains("70b", StringComparison.OrdinalIgnoreCase) || m.Contains("72b", StringComparison.OrdinalIgnoreCase),
            m => available.Count > 1 && !string.Equals(m, everydayModel, StringComparison.OrdinalIgnoreCase));

        string? complexModel = FindBestMatch(
            available,
            m => m.Contains("carbon", StringComparison.OrdinalIgnoreCase),
            m => m.Contains("opus", StringComparison.OrdinalIgnoreCase),
            m => m.Contains("gpt-5-pro", StringComparison.OrdinalIgnoreCase),
            m => m.Contains("o3", StringComparison.OrdinalIgnoreCase) || m.Contains("o4", StringComparison.OrdinalIgnoreCase) || m.Contains("o1", StringComparison.OrdinalIgnoreCase),
            m => m.Contains("reasoner", StringComparison.OrdinalIgnoreCase) || m.Contains("deepseek-r1", StringComparison.OrdinalIgnoreCase) || m.Contains("qwq", StringComparison.OrdinalIgnoreCase),
            m => m.Contains("codex", StringComparison.OrdinalIgnoreCase) || m.Contains("coder-32b", StringComparison.OrdinalIgnoreCase),
            m => m.Contains("claude-4", StringComparison.OrdinalIgnoreCase) || m.Contains("claude-3-7", StringComparison.OrdinalIgnoreCase) || m.Contains("claude-3.7", StringComparison.OrdinalIgnoreCase));

        var everyday = !string.IsNullOrWhiteSpace(everydayModel)
            ? new AiTierAvailability("everyday", everydayModel, FormatModelDisplayName(everydayModel), "openaiCompat", true)
            : new AiTierAvailability("everyday", string.Empty, "Fast / Mini", "openaiCompat", false, "Model ringan belum tersedia di endpoint ini");

        var deep = !string.IsNullOrWhiteSpace(deepModel)
            ? new AiTierAvailability("deep", deepModel, FormatModelDisplayName(deepModel), "openaiCompat", true)
            : new AiTierAvailability("deep", string.Empty, "Standard / Neon", "openaiCompat", false, "Model standar/menengah belum tersedia di endpoint ini");

        var complex = !string.IsNullOrWhiteSpace(complexModel)
            ? new AiTierAvailability("complex", complexModel, FormatModelDisplayName(complexModel), "openaiCompat", true)
            : new AiTierAvailability("complex", string.Empty, "Pro / Reasoning", "openaiCompat", false, "Endpoint ini belum menyediakan model reasoning/kompleks");

        return (everyday, deep, complex);
    }

    private static (AiTierAvailability Everyday, AiTierAvailability Deep, AiTierAvailability Complex) ResolveOllamaTiers(
        bool ollamaRunning,
        IReadOnlyList<string> ollamaModels)
    {
        if (!ollamaRunning || ollamaModels.Count == 0)
        {
            const string lockMsg = "Jalankan Ollama lokal & pull model (mis. ollama pull gemma3:4b)";
            return (
                new AiTierAvailability("everyday", string.Empty, "Ollama Lokal (<7B)", "ollama", false, lockMsg),
                new AiTierAvailability("deep", string.Empty, "Ollama ≥7B", "ollama", false, lockMsg),
                new AiTierAvailability("complex", string.Empty, "Ollama ≥14B / Coder", "ollama", false, lockMsg));
        }

        List<(string Name, double ParamB, bool IsComplexFamily)> parsed = ollamaModels
            .Select(m => (Name: m, ParamB: ParseParamSizeBillions(m), IsComplexFamily: IsComplexLocalFamily(m)))
            .ToList();

        string everydayModel = parsed
            .OrderBy(p => p.ParamB > 0 ? p.ParamB : 99.0)
            .First()
            .Name;

        string? deepModel = parsed
            .Where(p => p.ParamB >= 7.0)
            .OrderBy(p => p.ParamB)
            .Select(p => p.Name)
            .FirstOrDefault();

        string? complexModel = parsed
            .Where(p => p.ParamB >= 14.0 || p.IsComplexFamily)
            .OrderByDescending(p => p.ParamB)
            .ThenByDescending(p => p.IsComplexFamily)
            .Select(p => p.Name)
            .FirstOrDefault();

        var everyday = new AiTierAvailability("everyday", everydayModel, everydayModel, "ollama", true);
        var deep = !string.IsNullOrWhiteSpace(deepModel)
            ? new AiTierAvailability("deep", deepModel, deepModel, "ollama", true)
            : new AiTierAvailability("deep", string.Empty, "Ollama ≥7B", "ollama", false, "Pull model lokal ≥7B di Ollama (mis. qwen2.5:7b)");
        var complex = !string.IsNullOrWhiteSpace(complexModel)
            ? new AiTierAvailability("complex", complexModel, complexModel, "ollama", true)
            : new AiTierAvailability("complex", string.Empty, "Ollama ≥14B / Coder", "ollama", false, "Pull model lokal ≥14B / coder / r1 di Ollama");

        return (everyday, deep, complex);
    }

    private static string? FindBestMatch(IReadOnlyList<string> models, params Func<string, bool>[] predicates)
    {
        foreach (Func<string, bool> pred in predicates)
        {
            foreach (string model in models)
            {
                if (pred(model))
                {
                    return model;
                }
            }
        }

        return null;
    }

    private static double ParseParamSizeBillions(string modelName)
    {
        Match match = ParamSizeRegex().Match(modelName);
        if (match.Success &&
            double.TryParse(match.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out double size))
        {
            return size;
        }

        return 0;
    }

    private static bool IsComplexLocalFamily(string modelName)
    {
        string lower = modelName.ToLowerInvariant();
        return lower.Contains("coder", StringComparison.Ordinal) ||
               lower.Contains("codestral", StringComparison.Ordinal) ||
               lower.Contains("r1", StringComparison.Ordinal) ||
               lower.Contains("qwq", StringComparison.Ordinal) ||
               lower.Contains("deepseek", StringComparison.Ordinal);
    }

    private static string ClassifyPromptTier(string mode, string prompt, bool webSearch, bool hasImage)
    {
        string trimmed = prompt ?? string.Empty;
        string lower = trimmed.ToLowerInvariant();

        if (trimmed.Contains("```", StringComparison.Ordinal) ||
            trimmed.Length > 600 ||
            ContainsAny(
                lower,
                "function ",
                "class ",
                "async ",
                "await ",
                "exception",
                "stack trace",
                "refactor",
                "debug",
                "algorithm",
                "algoritma",
                "kode",
                "coding",
                "sql",
                "regex",
                "bug"))
        {
            return "complex";
        }

        if (webSearch ||
            hasImage ||
            mode == "document" ||
            trimmed.Length > 180 ||
            ContainsAny(
                lower,
                "analisis",
                "bandingkan",
                "compare",
                "explain",
                "jelaskan",
                "research",
                "riset",
                "ringkas",
                "detail",
                "mendalam"))
        {
            return "deep";
        }

        return "everyday";
    }

    private static bool ContainsAny(string haystack, params string[] needles)
    {
        foreach (string needle in needles)
        {
            if (haystack.Contains(needle, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    [GeneratedRegex(@"(\d+(?:\.\d+)?)b\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ParamSizeRegex();
}
