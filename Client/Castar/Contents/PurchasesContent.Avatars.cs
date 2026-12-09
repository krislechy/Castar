using Castar.Api;
using Castar.ServerConnection;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Castar.Contents;

public partial class PurchasesContent
{
    private CancellationTokenSource? avatarRequest;

    private async Task RefreshOwnerAvatarsAsync(PurchaseDto[] rows)
    {
        var previous = avatarRequest;
        using var request = new CancellationTokenSource();
        avatarRequest = request;
        previous?.Cancel();
        try
        {
            var images = await LoadOwnerAvatarsAsync(rows, request.Token);
            if (request != avatarRequest || request.IsCancellationRequested)
            {
                return;
            }

            foreach (var row in purchases)
            {
                ApplyAvatar(row, images);
            }

            if (DetailsPanel.DataContext is PurchaseRow details)
            {
                ApplyAvatar(details, images);
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            return;
        }
        finally
        {
            if (request == avatarRequest)
            {
                avatarRequest = null;
            }
        }
    }

    private static void ApplyAvatar(PurchaseRow row, IReadOnlyDictionary<Guid, byte[]> images)
    {
        if (row.Source.Owner?.HasAvatar != true)
        {
            row.SetOwnerAvatar(null);
        }
        else if (images.TryGetValue(row.Source.UserId, out var image))
        {
            row.SetOwnerAvatar(image);
        }
    }

    private async Task<IReadOnlyDictionary<Guid, byte[]>> LoadOwnerAvatarsAsync(PurchaseDto[] rows, CancellationToken token)
    {
        var owners = rows.Where(row => row.Owner?.HasAvatar == true).Select(row => row.UserId).Distinct();
        var avatars = new ConcurrentDictionary<Guid, byte[]>();
        await Parallel.ForEachAsync(owners, new ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = 4 },
            async (owner, cancellation) =>
            {
                try
                {
                    if (await server.GetUserAvatarAsync(owner, cancellation) is { Length: > 0 } image)
                    {
                        avatars[owner] = image;
                    }
                }
                catch (Exception error) when (!cancellation.IsCancellationRequested && CastarServerClient.IsConnectionError(error))
                {
                    return;
                }
            });
        return avatars;
    }
}
