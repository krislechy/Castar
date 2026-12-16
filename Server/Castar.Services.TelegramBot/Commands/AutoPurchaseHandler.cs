using Castar.Services.Receipts.Barcode;
using Telegram.Bot;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Types;
using BudgetUser = Castar.Models.DataBase.User;

namespace Castar.Services.TelegramBot.Commands;

public sealed partial class CommandHandler
{
    private async Task ImportReceiptsAsync(
        ITelegramBotClient bot, Message message, BudgetUser user, string[] sources, CancellationToken cancellationToken)
    {
        var receiptSettings = settings.Receipts;
        if (!receiptSettings.IsEnabled)
        {
            await ReplyAsync(bot, message, "Импорт чеков отключён в настройках.", cancellationToken);
            return;
        }

        if (message.Photo is { Length: > 0 } || message.Document is not null)
        {
            if (message.Document?.FileSize > QrCode.MaxImageBytes)
            {
                await ReplyAsync(bot, message, "Отправьте изображение размером до 20 МБ.", cancellationToken);
                return;
            }

            var code = await DecodeImageAsync(bot, message, cancellationToken);
            if (code is null)
            {
                await ReplyAsync(bot, message,
                    "QR-код чека не удалось прочитать. Отправьте изображение как файл или пришлите ссылку из QR-кода.",
                    cancellationToken);
                return;
            }

            sources = [code];
        }

        foreach (var source in sources.DistinctBy(source => source.Trim(), StringComparer.Ordinal))
        {
            var request = new ReceiptRetryRequest(source, user.Id, user.TelegramId, message.Chat.Id, message.MessageId);
            var result = await receiptQueue.SubmitAsync(request, cancellationToken);
            if (!result.Queued)
            {
                await ReplyAsync(bot, message, result.Error ?? "QR-код чека не поддерживается.", cancellationToken);
            }
        }
    }

    private static async Task<string?> DecodeImageAsync(
        ITelegramBotClient bot, Message message, CancellationToken cancellationToken)
    {
        IEnumerable<(string Id, long? Size)> files = message.Document is { } document
            ? [(document.FileId, document.FileSize)]
            : (message.Photo ?? []).OrderByDescending(photo => (long)photo.Width * photo.Height)
                .Take(3).Select(photo => (photo.FileId, photo.FileSize));

        var decoder = new QrCode();
        foreach (var (fileId, size) in files)
        {
            if (size > QrCode.MaxImageBytes)
            {
                continue;
            }

            using var stream = new ImageBuffer();
            try
            {
                await bot.GetInfoAndDownloadFile(fileId, stream, cancellationToken);
            }
            catch (RequestException error) when (error.InnerException is InvalidDataException)
            {
                continue;
            }
            catch (RequestException) when (cancellationToken.IsCancellationRequested)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            stream.Position = 0;
            var code = decoder.Decode(stream, cancellationToken);
            if (!string.IsNullOrWhiteSpace(code))
            {
                return code;
            }
        }

        return null;
    }

    private sealed class ImageBuffer : MemoryStream
    {
        public override void Write(byte[] buffer, int offset, int count)
        {
            CheckLength(count);
            base.Write(buffer, offset, count);
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            CheckLength(buffer.Length);
            base.Write(buffer);
        }

        private void CheckLength(int count)
        {
            if (Position + count > QrCode.MaxImageBytes)
            {
                throw new InvalidDataException("Файл Telegram превышает допустимый размер.");
            }
        }
    }
}
