using System.Security.Cryptography;
using System.Text;

namespace MyPartner.Core.Storage;

/// <summary>
/// Encrypts and decrypts sensitive text and binary payloads at rest via Windows DPAPI (CurrentUser scope).
/// </summary>
public static class DpapiProtector
{
    private static readonly byte[] AppEntropy = "MyPartner.Core.DPAPI.v1"u8.ToArray();

    /// <summary>
    /// Encrypts a UTF-8 string using DPAPI scoped to the current Windows user.
    /// </summary>
    public static byte[] ProtectText(string plainText)
    {
        ArgumentNullException.ThrowIfNull(plainText);
        byte[] plainBytes = Encoding.UTF8.GetBytes(plainText);
        return ProtectBytes(plainBytes);
    }

    /// <summary>
    /// Decrypts DPAPI-protected bytes back into a UTF-8 string.
    /// </summary>
    public static string UnprotectText(byte[] cipherBytes)
    {
        ArgumentNullException.ThrowIfNull(cipherBytes);
        byte[] plainBytes = UnprotectBytes(cipherBytes);
        return Encoding.UTF8.GetString(plainBytes);
    }

    /// <summary>
    /// Encrypts raw bytes using DPAPI scoped to the current Windows user.
    /// </summary>
    public static byte[] ProtectBytes(byte[] plainBytes)
    {
        ArgumentNullException.ThrowIfNull(plainBytes);
        return ProtectedData.Protect(plainBytes, AppEntropy, DataProtectionScope.CurrentUser);
    }

    /// <summary>
    /// Decrypts DPAPI-protected raw bytes scoped to the current Windows user.
    /// </summary>
    public static byte[] UnprotectBytes(byte[] cipherBytes)
    {
        ArgumentNullException.ThrowIfNull(cipherBytes);
        return ProtectedData.Unprotect(cipherBytes, AppEntropy, DataProtectionScope.CurrentUser);
    }
}
