namespace MyPartner.Core.Security;

/// <summary>
/// Filters out sensitive clipboard payloads marked with Windows exclusion formats
/// (such as password-manager entries and Windows Hello/OTP markers) before reading or persisting content.
/// </summary>
public static class ClipboardFormatFilter
{
    public const string ExcludeFromMonitorFormat = "ExcludeClipboardContentFromMonitorProcessing";
    public const string CanIncludeInClipboardHistoryFormat = "CanIncludeInClipboardHistory";
    public const string ClipboardViewerIgnoreFormat = "Clipboard Viewer Ignore";

    /// <summary>
    /// Returns <see langword="true"/> when clipboard data contains an exclusion format marker
    /// or specifies <c>CanIncludeInClipboardHistory == 0</c>.
    /// </summary>
    public static bool ShouldIgnore(IEnumerable<string>? formatNames, int? canIncludeFlag)
    {
        if (canIncludeFlag == 0)
        {
            return true;
        }

        if (formatNames is null)
        {
            return false;
        }

        foreach (string formatName in formatNames)
        {
            if (string.IsNullOrWhiteSpace(formatName))
            {
                continue;
            }

            string trimmed = formatName.Trim();
            if (string.Equals(trimmed, ExcludeFromMonitorFormat, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(trimmed, ClipboardViewerIgnoreFormat, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
