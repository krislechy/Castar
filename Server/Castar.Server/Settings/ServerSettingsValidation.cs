using Castar.Api;
using Castar.Services.Receipts;

namespace Castar.Server;

internal static class ServerSettingsValidation
{
    internal static string? ValidateCredentials(string? telegramToken, NalogCredentialsWriteDto? credentials)
    {
        if (telegramToken is { } token)
        {
            var separator = token.IndexOf(':');
            if (separator is < 1 or > 20 || token.Length - separator is < 21 or > 129
                || token[..separator].Any(character => !char.IsAsciiDigit(character))
                || token[(separator + 1)..].Any(character => !char.IsAsciiLetterOrDigit(character) && character is not '_' and not '-'))
            {
                return "Некорректный формат токена Telegram.";
            }
        }

        if (credentials is not null &&
            (credentials.Inn is not { Length: 10 or 12 } || credentials.Inn.Any(character => !char.IsAsciiDigit(character))
             || string.IsNullOrWhiteSpace(credentials.Password) || credentials.Password.Length > 1024
             || credentials.Password.Any(char.IsControl)))
        {
            return "Укажите ИНН и пароль ФНС в допустимом формате.";
        }

        return null;
    }

    internal static string? ValidateAuthentication(ReceiptProviderAuthentication capabilities,
        ReceiptAuthenticationWriteDto authentication)
    {
        if (!SupportsMode(capabilities, authentication.UseAnonymous))
        {
            return "Поставщик чеков не поддерживает выбранный режим входа.";
        }

        if (authentication.Values is not { } values)
        {
            return null;
        }

        return authentication.UseAnonymous ? "При анонимном входе данные для входа не требуются." :
            ValidateCredentialFields(capabilities, values);
    }

    internal static bool SupportsMode(ReceiptProviderAuthentication capabilities, bool useAnonymous) =>
        useAnonymous ? capabilities.SupportsAnonymous : capabilities.SupportsCredentials;

    internal static string? ValidateCredentialFields(ReceiptProviderAuthentication capabilities,
        Dictionary<string, string> values)
    {
        if (values.Any(item => !capabilities.Fields.Any(field => field.Key == item.Key)
            || string.IsNullOrWhiteSpace(item.Value) || item.Value.Length > 1024 || item.Value.Any(char.IsControl)))
        {
            return "Введите допустимые данные для входа поставщика чеков.";
        }

        return capabilities.Fields.Any(field => field.Required && !values.ContainsKey(field.Key))
            ? "Заполните обязательные поля поставщика чеков."
            : null;
    }
}
