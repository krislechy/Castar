using Castar.Api;
using Castar.Models.DataBase;
using Castar.Settings;
using System;
using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Castar.ServerConnection;

public sealed partial class CastarServerClient
{
    private ConcurrentDictionary<(ServerConnectionSettings Connection, Guid Id), byte[]> avatars = new();

    internal void ClearAvatarCache() => Interlocked.Exchange(ref avatars, new());

    public async Task<ObservableCollection<User>> GetUsersAsync(CancellationToken cancellationToken = default)
    {
        var users = await SendAsync<UserDto[]>(HttpMethod.Get, "api/users", cancellationToken: cancellationToken);
        return new ObservableCollection<User>(users.Select(ToUser));
    }

    public async Task<User> AddUserAsync(User user) =>
        ToUser(await SendAsync<UserDto>(HttpMethod.Post, "api/users", UserWrite(user)));

    internal async Task<(User User, bool CanSetTelegramNotifications)> GetUserForEditingAsync(Guid id)
    {
        var user = await SendAsync<UserDto>(HttpMethod.Get, $"api/users/{id:D}");
        return (ToUser(user), user.TelegramNotificationsEnabled.HasValue);
    }

    internal Task<byte[]?> GetUserAvatarAsync(Guid id) => GetUserAvatarAsync(id, CancellationToken.None);

    internal async Task<byte[]?> GetUserAvatarAsync(Guid id, CancellationToken cancellationToken)
    {
        const int maxAvatarSize = 1024 * 1024;
        var cache = Volatile.Read(ref avatars);
        var connection = settings.ServerConnection;
        var key = (connection, id);
        if (cache.TryGetValue(key, out var image))
        {
            return image;
        }

        using var request = CreateRequest(HttpMethod.Get, ParseServerUrl(connection.ServerUrl), connection.ApiKey,
            $"api/users/{id:D}/avatar");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        using var response = await transport.SendForStreamingAsync(request, timeout.Token);
        if (response.StatusCode == HttpStatusCode.NotFound || response.Content.Headers.ContentLength > maxAvatarSize)
        {
            return null;
        }

        EnsureSuccess(response);
        await response.Content.LoadIntoBufferAsync(maxAvatarSize, timeout.Token);
        image = await response.Content.ReadAsByteArrayAsync(timeout.Token);
        cache.TryAdd(key, image);
        return image;
    }

    public async Task<User> UpdateUserAsync(User user, bool updateTelegramNotifications = false)
    {
        var input = UserWrite(user);
        if (updateTelegramNotifications)
        {
            input = input with
            {
                TelegramNotificationsEnabled = user.TelegramNotificationsEnabled
            };
        }

        return ToUser(await SendAsync<UserDto>(HttpMethod.Put, $"api/users/{user.Id:D}", input));
    }

    public Task<bool> DeleteUserAsync(Guid id) => DeleteAsync($"api/users/{id:D}");

    private static UserWriteDto UserWrite(User user) =>
        new(user.TelegramId, user.Name, user.Sex, user.ColorRaw, user.ImageRaw);

    private static User ToUser(UserDto dto) => new()
    {
        Id = dto.Id,
        TelegramId = dto.TelegramId,
        Name = dto.Name,
        Sex = dto.Sex,
        ColorRaw = dto.ColorRaw,
        ImageRaw = dto.ImageRaw,
        TelegramNotificationsEnabled = dto.TelegramNotificationsEnabled ?? true
    };
}
