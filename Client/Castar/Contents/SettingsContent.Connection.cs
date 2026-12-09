using Castar.Api;
using Castar.Compontents;
using Castar.ServerConnection;
using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Castar.Contents;

public partial class SettingsContent
{
    private bool checkingConnection;
    private string savedConnectionStatus = "";
    private string pendingKey = "";

    internal Task RetryUnavailableDataAsync()
    {
        if (!preloadStarted)
        {
            return PreloadAsync();
        }

        if (settings.ApiKey.Length == 0)
        {
            return Task.CompletedTask;
        }

        return Task.WhenAll(
            context.ServerConfiguration.HasSettings ? Task.CompletedTask : context.ServerConfiguration.ReloadAsync(),
            context.UsersAvailable && context.UsersStatus.Length == 0 ? Task.CompletedTask : LoadUsersAsync());
    }

    private async void Server_ConnectionChanged(object? sender, EventArgs e)
    {
        context.HasSavedConnection = settings.ApiKey.Length != 0;
        backupRequest?.Cancel();
        SetSavedConnectionStatus(context.HasSavedConnection ? CastarServerClient.ConnectionNotEstablished : "");
        ResetUsers();
        if (preloadStarted)
        {
            await Task.WhenAll(LoadServerSettingsAsync(), LoadUsersAsync(verifyConnection: !checkingConnection));
        }
    }

    private async void ConnectionSynchronized()
    {
        SetSavedConnectionStatus("");
        await Task.WhenAll(context.ServerConfiguration.MarkChangedAsync(), LoadUsersAsync(verifyConnection: false));
    }

    private void ConnectionLost()
    {
        SetSavedConnectionStatus("Канал событий недоступен. Ожидание восстановления связи.");
    }

    private async void Configuration_Changed(ServerSynchronizationDto change)
    {
        switch (change.Kind)
        {
            case ServerSynchronization.Users:
                await LoadUsersAsync(verifyConnection: false);
                break;
            case ServerSynchronization.Settings:
                await context.ServerConfiguration.MarkChangedAsync(change.Revision);
                break;
        }
    }

    private void ApiKey_PasswordChanged(object sender, RoutedEventArgs e)
    {
        pendingKey = ((PasswordBox)sender).Password.Trim();
        RefreshConnectionStatus();
    }

    private void RevealApiKey_Click(object sender, RoutedEventArgs e)
    {
        context.IsApiKeyEditorVisible = true;
        ApiKeyInput.Focus();
    }

    private async void DisconnectServer_Click(object sender, RoutedEventArgs e)
    {
        var connection = settings.ServerConnection;
        if (!context.HasSavedConnection || await PopupDialog.Show("Отключиться от Castar Server?",
            PopupDialog.TypeDialogEnum.Confirm, options =>
            {
                options.SuccessButton.SuccessConfirmButtonText = "Отключиться";
                options.SuccessButton.SuccessConfirmButtonForeground = Brushes.OrangeRed;
                return options;
            }) != true || connection != settings.ServerConnection)
        {
            return;
        }

        try
        {
            settings.Disconnect();
            ApiKeyInput.Clear();
            context.IsApiKeyEditorVisible = false;
            context.ConnectionStatus = "";
            RevealApiKeyButton.Focus();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException)
        {
            context.ConnectionStatus = "Не удалось сохранить настройки подключения.";
        }
    }

    private async void SaveServerConnection_Click(object sender, RoutedEventArgs e) =>
        await ButtonLoading.RunAsync(sender, async () =>
        {
            checkingConnection = true;
            var addressInput = context.ServerAddress;
            var enteredKey = pendingKey;
            bool IsCurrentInput() => context.ServerAddress == addressInput && pendingKey == enteredKey;
            Uri? address = null;
            try
            {
                address = CastarServerClient.ParseServerUrl(addressInput);
                var key = enteredKey;
                var savedConnection = settings.ServerConnection;
                if (key.Length == 0 && Uri.TryCreate(savedConnection.ServerUrl, UriKind.Absolute, out var saved) && saved == address)
                {
                    key = savedConnection.ApiKey;
                }

                context.ConnectionStatus = "Проверка подключения…";
                await server.TestConnectionAsync(address, key);
                if (!IsCurrentInput())
                {
                    return;
                }

                var currentConnection = settings.ServerConnection;
                if (!Uri.TryCreate(currentConnection.ServerUrl, UriKind.Absolute, out var previous) ||
                    previous != address || currentConnection.ApiKey != key)
                {
                    settings.SaveConnection(address, key);
                }
                else
                {
                    _ = Task.WhenAll(context.ServerConfiguration.MarkChangedAsync(), LoadUsersAsync(verifyConnection: false));
                }

                ApiKeyInput.Clear();
                pendingKey = "";
                context.IsApiKeyEditorVisible = false;
                savedConnectionStatus = "";
                context.ConnectionStatus = "";
                DisconnectServerButton.Focus();
            }
            catch (Exception error) when (CastarServerClient.IsConnectionError(error))
            {
                if (IsCurrentInput())
                {
                    context.ConnectionStatus = CastarServerClient.DescribeConnectionFailure(error, address);
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException)
            {
                context.ConnectionStatus = "Не удалось сохранить настройки подключения.";
            }
            finally
            {
                checkingConnection = false;
                if (!IsCurrentInput())
                {
                    RefreshConnectionStatus();
                }
            }
        });

    private bool DisplaysSavedConnection => pendingKey.Length == 0
        && Uri.TryCreate(context.ServerAddress.Trim().TrimEnd('/') + "/", UriKind.Absolute, out var shown)
        && Uri.TryCreate(settings.ServerUrl, UriKind.Absolute, out var saved)
        && shown == saved;

    private void RefreshConnectionStatus()
    {
        if (!checkingConnection)
        {
            context.ConnectionStatus = DisplaysSavedConnection
                ? savedConnectionStatus : "";
        }
    }

    private void SetSavedConnectionStatus(string status)
    {
        savedConnectionStatus = status;
        if (!checkingConnection && DisplaysSavedConnection)
        {
            context.ConnectionStatus = status;
        }
    }
}
