using System.Collections.Frozen;

namespace MyPartner.Core.Security;

/// <summary>
/// Validates WebView2 IPC origin, command allowlist, and external link schemes.
/// </summary>
public static class BridgeSecurityGuard
{
    private static readonly FrozenSet<string> AllowedCommands = FrozenSet.ToFrozenSet(
        [
            "island:setHitRects",
            "island:requestFocus",
            "island:releaseFocus",
            "media:control",
            "media:openLyricsStage",
            "audio:setVolume",
            "audio:toggleMute",
            "audio:listOutputs",
            "audio:setDefaultOutput",
            "audio:listAppSessions",
            "audio:setAppSessionVolume",
            "audio:setAppSessionMute",
            "system:quickAction",
            "display:setBrightness",
            "shelf:startDragOut",
            "shelf:openFile",
            "shelf:revealFile",
            "shelf:removeItem",
            "shelf:pickFiles",
            "shelf:startLanShare",
            "shelf:stopLanShare",
            "shelf:getLanShareStatus",
            "clipboard:copyItem",
            "clipboard:togglePin",
            "clipboard:deleteItem",
            "clipboard:clearUnpinned",
            "data:crud",
            "calendar:importIcs",
            "calendar:scanDocument",
            "alarm:snooze",
            "alarm:dismiss",
            "app:openSettingsWindow",
            "app:openAiStudio",
            "app:setStartup",
            "app:exportBackup",
            "app:importBackup",
            "app:openExternalLink",
            "app:openAppLocation",
            "app:runUpdate",
            "app:getUpdateState",
            "app:checkUpdate",
            "app:installUpdate",
            "app:deferUpdate",
            "ai:sendPrompt",
            "ai:translate",
            "ai:promoteToStudio",
            "ai:cancelRequest",
            "ai:captureSnip",
            "ai:listSessions",
            "ai:getSession",
            "ai:deleteSession",
            "ai:renameSession",
            "ai:exportDocument",
            "ai:getProviderStatus",
            "ai:listOllamaModels",
            "ai:listProviderModels",
            "ai:saveProviderSecret",
            "ai:deleteProviderSecret",
            "ai:testProviderConnection",
            "studio:windowControl",
            "weather:get",
            "weather:searchCities",
            "weather:setLocation",
            "notebook:list",
            "notebook:get",
            "notebook:create",
            "notebook:update",
            "notebook:delete",
            "notebook:pickFiles",
            "notebook:addNote",
            "notebook:updateNote",
            "notebook:addLink",
            "notebook:deleteSource",
            "notebook:openSource",
            "notebook:revealSource",
            "notebook:pickCover",
            "notebook:readPreview",
            "captions:getState",
            "captions:start",
            "captions:stop",
            "captions:updateConfig",
            "captions:downloadModel",
            "captions:deleteModel",
            "captions:saveApiKey",
            "captions:clearHistory",
            "captions:sendTest",
        ],
        StringComparer.Ordinal);

    /// <summary>
    /// Verifies that <paramref name="sourceUri"/> belongs to the exact scheme, host, and port of <paramref name="expectedOrigin"/>.
    /// </summary>
    public static bool IsTrustedSource(string? sourceUri, string? expectedOrigin)
    {
        if (string.IsNullOrWhiteSpace(sourceUri) || string.IsNullOrWhiteSpace(expectedOrigin))
        {
            return false;
        }

        if (!Uri.TryCreate(sourceUri, UriKind.Absolute, out Uri? source) ||
            !Uri.TryCreate(expectedOrigin, UriKind.Absolute, out Uri? expected))
        {
            return false;
        }

        if (!string.IsNullOrEmpty(source.UserInfo) || !string.IsNullOrEmpty(expected.UserInfo))
        {
            return false;
        }

        if (string.IsNullOrEmpty(source.Host) || string.IsNullOrEmpty(expected.Host))
        {
            return false;
        }

        return string.Equals(source.Scheme, expected.Scheme, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(source.Host, expected.Host, StringComparison.OrdinalIgnoreCase) &&
               source.Port == expected.Port;
    }

    /// <summary>
    /// Checks whether <paramref name="commandType"/> is in the spec §7.2 UI-to-Host command allowlist.
    /// </summary>
    public static bool IsAllowedCommand(string? commandType)
    {
        return !string.IsNullOrEmpty(commandType) && AllowedCommands.Contains(commandType);
    }

    /// <summary>
    /// Allows strictly <c>http</c> and <c>https</c> external URLs with a non-empty host.
    /// </summary>
    public static bool IsAllowedExternalLink(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return false;
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri))
        {
            return false;
        }

        bool isHttpOrHttps =
            string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);

        return isHttpOrHttps && !string.IsNullOrEmpty(uri.Host);
    }
}
