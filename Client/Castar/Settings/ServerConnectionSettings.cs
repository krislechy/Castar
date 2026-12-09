using System;
using System.Security.Cryptography;
using System.Text;

namespace Castar.Settings;

internal readonly record struct ServerConnectionSettings(string ServerUrl, string? ProtectedApiKey)
{
    internal string ApiKey
    {
        get
        {
            if (string.IsNullOrEmpty(ProtectedApiKey))
            {
                return "";
            }

            try
            {
                var encrypted = Convert.FromBase64String(ProtectedApiKey);
                var decrypted = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
                try
                {
                    return Encoding.UTF8.GetString(decrypted);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(decrypted);
                }
            }
            catch (Exception error) when (error is CryptographicException or FormatException)
            {
                return "";
            }
        }
    }
}
