using System.Net;
using Castar.Backend.Features.Database;

namespace Castar.Server;

internal static class DatabaseBackup
{
    internal const string ContentType = "application/vnd.sqlite3";

    internal static async Task DownloadAsync(CreateDatabaseBackupHandler handler, HttpContext context, ILoggerFactory loggerFactory)
    {
        var remoteAddress = context.Connection.RemoteIpAddress;
        if (remoteAddress?.IsIPv4MappedToIPv6 == true)
        {
            remoteAddress = remoteAddress.MapToIPv4();
        }

        if (!context.Request.IsHttps && (remoteAddress is null || !IPAddress.IsLoopback(remoteAddress)))
        {
            await Results.Problem(statusCode: StatusCodes.Status403Forbidden,
                detail: "Скачивайте резервную копию через HTTPS. Для локального сервера доступен HTTP.").ExecuteAsync(context);
            return;
        }

        var cancellationToken = context.RequestAborted;
        cancellationToken.ThrowIfCancellationRequested();
        var temporary = Directory.CreateTempSubdirectory("castar-backup-");
        try
        {
            var path = Path.Combine(temporary.FullName, "castar.sqlite");
            await handler.WriteAsync(path, cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();
            context.Response.Headers.CacheControl = "no-store";
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                bufferSize: 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
            await Results.File(stream, ContentType, $"Castar-backup-{DateTime.UtcNow:yyyyMMdd-HHmmss}.sqlite").ExecuteAsync(context);
        }
        finally
        {
            try
            {
                temporary.Delete(recursive: true);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                loggerFactory.CreateLogger("Castar.Castar.Server.TestsBackup")
                    .LogWarning("Could not remove the temporary SQLite snapshot ({ErrorType}).", error.GetType().Name);
            }
        }
    }
}
