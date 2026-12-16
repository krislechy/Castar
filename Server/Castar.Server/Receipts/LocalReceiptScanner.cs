using Castar.Backend.Features.Users;
using Castar.Models.SettingsModel;
using Castar.Services.TelegramBot;

namespace Castar.Server;

internal sealed class LocalReceiptScanner(
    UserQueries users, SettingsModel settings, ReceiptImportQueue queue)
{
    internal async Task<object> HandleAsync(string verb, string argument, CancellationToken token)
    {
        if (verb == "scan-result")
        {
            return new { result = queue.GetScanResult(argument) };
        }

        if (!settings.Receipts.IsEnabled)
        {
            return new { error = "Импорт чеков отключён в настройках сервера." };
        }

        if (verb == "owners")
        {
            var owners = await users.ListAsync(cancellationToken: token);
            return new { owners = owners.OrderBy(user => user.Name).Select(user => new { user.Id, user.Name }) };
        }

        if (argument.Length < 38 || argument[36] != ' ' || !Guid.TryParseExact(argument[..36], "D", out var id))
        {
            return new { error = "Выберите пользователя заново." };
        }

        var request = new ReceiptRetryRequest(argument[37..], id, 0, 0, 0);
        var result = await queue.SubmitAsync(request, token);
        if (result.Key is not null)
        {
            return new { queued = result.Queued, key = result.Key };
        }
        if (result.Error is not null)
        {
            return new { error = result.Error };
        }
        return new { ignored = true };
    }
}
