using Castar.Api;
using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Castar.ServerConnection;

public sealed partial class CastarServerClient
{
    internal async Task DownloadDatabaseBackupAsync(string fileName, CancellationToken cancellationToken)
    {
        var connection = settings.ServerConnection;
        using var request = CreateRequest(HttpMethod.Post, ParseServerUrl(connection.ServerUrl), connection.ApiKey, "api/backup");
        using var response = await transport.SendForStreamingAsync(request, cancellationToken);
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed)
        {
            throw new HttpRequestException("Сервер не поддерживает резервное копирование.", null, response.StatusCode);
        }

        EnsureSuccess(response);
        if (response.Content.Headers.ContentType?.MediaType != "application/vnd.sqlite3"
            || response.Content.Headers.ContentLength is not > 0)
        {
            throw new HttpRequestException("Сервер вернул неверный формат резервной копии.");
        }

        var destination = Path.GetFullPath(fileName);
        var temporary = Path.Combine(Path.GetDirectoryName(destination)!, $".castar-backup-{Guid.NewGuid():N}.part");
        var created = false;
        try
        {
            await using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                bufferSize: 81920, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                created = true;
                await response.Content.CopyToAsync(file, cancellationToken);
                if (file.Length != response.Content.Headers.ContentLength)
                {
                    throw new HttpRequestException("Соединение оборвалось до получения полной резервной копии.");
                }

                await file.FlushAsync(cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, destination, overwrite: true);
            created = false;
        }
        finally
        {
            if (created)
            {
                File.Delete(temporary);
            }
        }
    }

    public Task<ServerSettingsDto> GetServerSettingsAsync(CancellationToken cancellationToken = default) =>
        SendAsync<ServerSettingsDto>(HttpMethod.Get, "api/settings", cancellationToken: cancellationToken);

    public Task<ServerSettingsDto> SaveServerSettingsAsync(ServerSettingsWriteDto settings, CancellationToken cancellationToken = default) =>
        SendAsync<ServerSettingsDto>(HttpMethod.Put, "api/settings", settings, cancellationToken, readProblemDetails: true);
}
