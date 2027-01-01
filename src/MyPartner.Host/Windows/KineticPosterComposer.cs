namespace MyPartner.Host.Windows;

internal enum PosterTemplate
{
    HeroMonument,
    StackedTower,
}

internal sealed record PosterSegment(
    string Text,
    double SizeScale,
    bool IsBold,
    bool IsHero,
    bool IsSecondaryCase,
    double StartRatio,
    double EndRatio);

internal sealed record ComposedPoster(
    PosterTemplate Template,
    string HeroWord,
    IReadOnlyList<PosterSegment> Segments);

/// <summary>
/// Pure deterministic layout composer for Drapeo-style full-screen kinetic poster lyrics.
/// Alternates between <see cref="PosterTemplate.HeroMonument"/> (crisp left-aligned lead-in lines
/// over a monumental display hero word) and <see cref="PosterTemplate.StackedTower"/> (tightly
/// stacked editorial tiers with contrasting scales and weights).
/// </summary>
internal static class KineticPosterComposer
{
    public static ComposedPoster Compose(string? rawLine, int lineIndex, bool uppercase)
    {
        string trimmed = string.IsNullOrWhiteSpace(rawLine) ? string.Empty : rawLine.Trim();
        if (trimmed.Length == 0)
        {
            return new ComposedPoster(
                PosterTemplate.HeroMonument,
                "♪",
                [new PosterSegment("♪", 2.35, IsBold: true, IsHero: true, IsSecondaryCase: false, 0.0, 1.0)]);
        }

        string[] words = trimmed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return new ComposedPoster(
                PosterTemplate.HeroMonument,
                "♪",
                [new PosterSegment("♪", 2.35, IsBold: true, IsHero: true, IsSecondaryCase: false, 0.0, 1.0)]);
        }

        // Choose HeroMonument for even lines or short lines (<= 3 words); alternate StackedTower for >= 4 words.
        bool useHeroMonument = words.Length <= 3 || (Math.Abs(lineIndex) % 2 == 0);
        return useHeroMonument
            ? ComposeHeroMonument(words, uppercase)
            : ComposeStackedTower(words, uppercase);
    }

    private static ComposedPoster ComposeHeroMonument(string[] words, bool uppercase)
    {
        if (words.Length == 1)
        {
            string heroOnly = FormatCase(words[0], uppercase, secondaryCase: false);
            return new ComposedPoster(
                PosterTemplate.HeroMonument,
                heroOnly,
                [new PosterSegment(heroOnly, 2.65, IsBold: true, IsHero: true, IsSecondaryCase: false, 0.0, 1.0)]);
        }

        int heroIndex = SelectHeroWordIndex(words);
        string heroWordRaw = words[heroIndex];
        string heroWord = FormatCase(heroWordRaw, uppercase, secondaryCase: false);

        // Build lead-in lines from all remaining words (keeping original order before hero,
        // and appending any trailing short words if hero wasn't the very last token).
        List<string> leadWords = new(words.Length - 1);
        for (int i = 0; i < words.Length; i++)
        {
            if (i != heroIndex)
            {
                leadWords.Add(words[i]);
            }
        }

        List<(string Text, double SizeScale, bool IsBold, bool IsHero, bool IsSecondaryCase)> draft = [];
        if (leadWords.Count <= 3)
        {
            draft.Add((FormatCase(string.Join(' ', leadWords), uppercase, secondaryCase: false), 0.62, false, false, false));
        }
        else
        {
            // Split lead-in cleanly into 2 balanced editorial lines.
            int split = (leadWords.Count + 1) / 2;
            string line1 = string.Join(' ', leadWords.Take(split));
            string line2 = string.Join(' ', leadWords.Skip(split));
            draft.Add((FormatCase(line1, uppercase, secondaryCase: false), 0.62, false, false, false));
            draft.Add((FormatCase(line2, uppercase, secondaryCase: false), 0.62, false, false, false));
        }

        draft.Add((heroWord, 2.65, true, true, false));
        return new ComposedPoster(PosterTemplate.HeroMonument, heroWord, AssignTimingRatios(draft));
    }

    private static ComposedPoster ComposeStackedTower(string[] words, bool uppercase)
    {
        // Distribute >= 4 words into 3–5 contrasting editorial tiers (Drapeo Stacked Tower rhythm).
        List<string> tiers = BuildEditorialTiers(words);
        int heroIdx = tiers.Count - 1;
        string heroWord = FormatCase(ExtractAnchorWord(tiers[heroIdx]), uppercase, secondaryCase: false);

        // Contrasting weight/scale templates matching Drapeo's `I'LL BE / with you / FROM DUSK / 'TIL / DAWN`.
        List<(string Text, double SizeScale, bool IsBold, bool IsHero, bool IsSecondaryCase)> draft = new(tiers.Count);
        for (int i = 0; i < tiers.Count; i++)
        {
            string rawTier = tiers[i];
            if (tiers.Count == 5)
            {
                switch (i)
                {
                    case 0:
                        draft.Add((FormatCase(rawTier, uppercase, false), 0.95, false, false, false));
                        break;
                    case 1:
                        draft.Add((FormatCase(rawTier, uppercase, true), 0.58, false, false, true));
                        break;
                    case 2:
                        draft.Add((FormatCase(rawTier, uppercase, false), 0.72, false, false, false));
                        break;
                    case 3:
                        draft.Add((FormatCase(rawTier, uppercase, false), 1.55, true, false, false));
                        break;
                    default:
                        draft.Add((FormatCase(rawTier, uppercase, false), 1.15, true, true, false));
                        break;
                }
            }
            else if (tiers.Count == 4)
            {
                switch (i)
                {
                    case 0:
                        draft.Add((FormatCase(rawTier, uppercase, false), 0.95, false, false, false));
                        break;
                    case 1:
                        draft.Add((FormatCase(rawTier, uppercase, true), 0.60, false, false, true));
                        break;
                    case 2:
                        draft.Add((FormatCase(rawTier, uppercase, false), 0.78, false, false, false));
                        break;
                    default:
                        draft.Add((FormatCase(rawTier, uppercase, false), 1.55, true, true, false));
                        break;
                }
            }
            else
            {
                switch (i)
                {
                    case 0:
                        draft.Add((FormatCase(rawTier, uppercase, false), 0.92, false, false, false));
                        break;
                    case 1:
                        draft.Add((FormatCase(rawTier, uppercase, true), 0.64, false, false, true));
                        break;
                    default:
                        draft.Add((FormatCase(rawTier, uppercase, false), 1.52, true, true, false));
                        break;
                }
            }
        }

        return new ComposedPoster(PosterTemplate.StackedTower, heroWord, AssignTimingRatios(draft));
    }

    private static int SelectHeroWordIndex(string[] words)
    {
        int lastIdx = words.Length - 1;
        string lastClean = TrimPunctuation(words[lastIdx]);
        if (lastClean.Length > 2 || words.Length < 3)
        {
            return lastIdx;
        }

        // If the last word is very short (<= 2 chars), pick the longest anchor word instead.
        int bestIdx = lastIdx;
        int bestLen = lastClean.Length;
        for (int i = 0; i < words.Length; i++)
        {
            int len = TrimPunctuation(words[i]).Length;
            if (len >= bestLen)
            {
                bestLen = len;
                bestIdx = i;
            }
        }

        return bestIdx;
    }

    private static List<string> BuildEditorialTiers(string[] words)
    {
        int count = words.Length;
        if (count == 4)
        {
            return
            [
                words[0],
                $"{words[1]} {words[2]}",
                words[3],
            ];
        }

        if (count == 5)
        {
            return
            [
                $"{words[0]} {words[1]}",
                words[2],
                words[3],
                words[4],
            ];
        }

        if (count == 6)
        {
            return
            [
                $"{words[0]} {words[1]}",
                $"{words[2]} {words[3]}",
                words[4],
                words[5],
            ];
        }

        if (count == 7)
        {
            return
            [
                $"{words[0]} {words[1]}",
                $"{words[2]} {words[3]}",
                $"{words[4]} {words[5]}",
                words[6],
            ];
        }

        // For 8+ words, build 5 balanced tiers matching Drapeo's monumental poster stack.
        int tier0End = Math.Max(1, count / 5);
        int tier1End = Math.Max(tier0End + 1, (count * 2) / 5);
        int tier2End = Math.Max(tier1End + 1, (count * 3) / 5);
        int tier3End = Math.Max(tier2End + 1, count - 1);

        List<string> result =
        [
            string.Join(' ', words[..tier0End]),
            string.Join(' ', words[tier0End..tier1End]),
            string.Join(' ', words[tier1End..tier2End]),
            string.Join(' ', words[tier2End..tier3End]),
            string.Join(' ', words[tier3End..]),
        ];
        return result;
    }

    private static string ExtractAnchorWord(string tier)
    {
        string[] parts = tier.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return tier;
        }

        string best = parts[^1];
        foreach (string p in parts)
        {
            if (TrimPunctuation(p).Length > TrimPunctuation(best).Length)
            {
                best = p;
            }
        }

        return best;
    }

    private static string TrimPunctuation(string word) =>
        word.Trim(' ', '\t', '.', ',', '!', '?', ';', ':', '"', '\'', '(', ')', '[', ']');

    private static string FormatCase(string text, bool uppercase, bool secondaryCase)
    {
        if (!uppercase)
        {
            return text;
        }

        return secondaryCase ? text.ToLowerInvariant() : text.ToUpperInvariant();
    }

    private static IReadOnlyList<PosterSegment> AssignTimingRatios(
        List<(string Text, double SizeScale, bool IsBold, bool IsHero, bool IsSecondaryCase)> draft)
    {
        double totalWeight = 0;
        double[] weights = new double[draft.Count];
        for (int i = 0; i < draft.Count; i++)
        {
            double w = Math.Max(2.0, draft[i].Text.Length);
            weights[i] = w;
            totalWeight += w;
        }

        if (totalWeight <= 0)
        {
            totalWeight = 1.0;
        }

        var segments = new List<PosterSegment>(draft.Count);
        double cursor = 0.0;
        for (int i = 0; i < draft.Count; i++)
        {
            double start = cursor;
            double end = i == draft.Count - 1 ? 1.0 : Math.Min(1.0, cursor + (weights[i] / totalWeight));
            cursor = end;
            var item = draft[i];
            segments.Add(new PosterSegment(
                item.Text,
                item.SizeScale,
                item.IsBold,
                item.IsHero,
                item.IsSecondaryCase,
                start,
                end));
        }

        return segments;
    }
}
