using Castar.Compontents;
using Castar.Models.DataBase;
using Castar.ServerConnection;
using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Castar.Contents;

public partial class SettingsContent
{
    private CancellationTokenSource? usersRequest;
    private bool usersReloadPending;
    private bool editingUser;

    private async Task LoadUsersAsync(bool verifyConnection = true)
    {
        if (!preloadStarted)
        {
            return;
        }

        if (usersRequest is not null)
        {
            if (!verifyConnection)
            {
                usersReloadPending = true;
            }

            return;
        }

        var connection = settings.ServerConnection;
        var key = connection.ApiKey;
        if (key.Length == 0)
        {
            SetSavedConnectionStatus("");
            return;
        }

        using var current = new CancellationTokenSource();
        usersRequest = current;
        Uri? address = null;
        var verifiedConnection = !verifyConnection;
        try
        {
            if (verifyConnection)
            {
                address = CastarServerClient.ParseServerUrl(connection.ServerUrl);
                await server.TestConnectionAsync(address, key, current.Token);
                if (usersRequest != current || connection != settings.ServerConnection)
                {
                    return;
                }

                verifiedConnection = true;
            }
            SetSavedConnectionStatus("");
            var users = await server.GetUsersAsync(current.Token);
            if (usersRequest != current || connection != settings.ServerConnection)
            {
                return;
            }

            if (context.Users.Count != users.Count || !context.Users.Zip(users).All(pair =>
                pair.First.Id == pair.Second.Id && pair.First.Name == pair.Second.Name
                && pair.First.TelegramId == pair.Second.TelegramId && pair.First.Sex == pair.Second.Sex
                && pair.First.TelegramNotificationsEnabled == pair.Second.TelegramNotificationsEnabled
                && pair.First.ColorRaw.AsSpan().SequenceEqual(pair.Second.ColorRaw)
                && pair.First.ImageRaw.AsSpan().SequenceEqual(pair.Second.ImageRaw)))
            {
                context.Users = users;
            }
            context.UsersAvailable = true;
            context.UsersStatus = "";
        }
        catch (Exception error) when (CastarServerClient.IsConnectionError(error))
        {
            if (usersRequest == current && connection == settings.ServerConnection)
            {
                if (!verifiedConnection || error is HttpRequestException { StatusCode: HttpStatusCode.Unauthorized })
                {
                    SetSavedConnectionStatus(CastarServerClient.DescribeConnectionFailure(error, address));
                }

                if (error is HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden })
                {
                    context.UsersAvailable = false;
                    context.Users = [];
                }
                context.UsersStatus = CastarServerClient.DescribeError(error);
            }
        }
        finally
        {
            if (usersRequest == current)
            {
                usersRequest = null;
                if (usersReloadPending)
                {
                    usersReloadPending = false;
                    _ = LoadUsersAsync(verifyConnection: false);
                }
            }
        }
    }

    private void ResetUsers()
    {
        var previous = usersRequest;
        usersRequest = null;
        usersReloadPending = false;
        previous?.Cancel();
        context.UsersAvailable = false;
        context.UsersStatus = CastarServerClient.ConnectionNotEstablished;
        if (context.Users.Count > 0)
        {
            context.Users = [];
        }
    }

    private async void UsersListView_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && ((ListView)sender).SelectedValue is User user)
        {
            await EditUserAsync(user);
        }
    }

    private async void NewUserButton_Click(object sender, RoutedEventArgs e) => await EditUserAsync(new User(), sender);

    private async Task EditUserAsync(User user, object? source = null)
    {
        if (!context.UsersAvailable || editingUser)
        {
            return;
        }

        var connection = settings.ServerConnection;
        bool IsCurrent() => IsVisible && context.UsersAvailable && connection == settings.ServerConnection;
        var isNew = user.Id == Guid.Empty;
        editingUser = true;
        try
        {
            var canSetTelegramNotifications = false;
            if (!isNew)
            {
                await ButtonLoading.RunAsync(source, async () =>
                    (user, canSetTelegramNotifications) = await server.GetUserForEditingAsync(user.Id));
                if (!IsCurrent())
                {
                    return;
                }
            }

            var initialNotifications = user.TelegramNotificationsEnabled;
            var editor = new UserInfoPanel
            {
                IsEditContent = true,
                CanSetTelegramNotifications = canSetTelegramNotifications,
                SizeImage = 100,
                DataContext = user
            };
            var accepted = await PopupDialog.Show(editor, PopupDialog.TypeDialogEnum.Confirm, options =>
            {
                options.Background = (SolidColorBrush)Application.Current.FindResource("Main.Background.lvl3");
                options.SuccessButton.SuccessConfirmButtonText = isNew ? "Создать" : "Сохранить";
                options.AllowMissClick = false;
                options.Title = isNew ? "Новый пользователь" : "Изменить пользователя";
                return options;
            });
            if (accepted != true || !IsCurrent())
            {
                return;
            }

            user.Name = string.IsNullOrWhiteSpace(user.Name) ? "NONAME" : user.Name.Trim();
            await ButtonLoading.RunAsync(source, async () =>
            {
                if (isNew)
                {
                    await server.AddUserAsync(user);
                }
                else
                {
                    await server.UpdateUserAsync(user, canSetTelegramNotifications &&
                        user.TelegramNotificationsEnabled != initialNotifications);
                }

                if (events is not { IsSynchronized: true, SupportsConfigurationEvents: true })
                {
                    await LoadUsersAsync(verifyConnection: false);
                }
            });
        }
        catch (Exception error) when (CastarServerClient.IsConnectionError(error))
        {
            if (IsCurrent())
            {
                await PopupDialog.Show(CastarServerClient.DescribeError(error), PopupDialog.TypeDialogEnum.Default);
            }
        }
        finally
        {
            editingUser = false;
        }
    }

    private async void DeleteUserButton_Click(object sender, RoutedEventArgs e)
    {
        var menu = (ContextMenu)((MenuItem)sender).Parent;
        if (!context.UsersAvailable || ((ListView)menu.PlacementTarget).SelectedItem is not User user)
        {
            return;
        }

        var connection = settings.ServerConnection;
        var accepted = await PopupDialog.Show($"Удалить «{user.Name}»?",
            PopupDialog.TypeDialogEnum.Confirm, options =>
            {
                options.SuccessButton.SuccessConfirmButtonText = "Удалить";
                options.SuccessButton.SuccessConfirmButtonForeground = Brushes.OrangeRed;
                return options;
            });
        if (accepted != true || !context.UsersAvailable || connection != settings.ServerConnection)
        {
            return;
        }

        try
        {
            await ButtonLoading.RunAsync(sender, async () =>
            {
                await server.DeleteUserAsync(user.Id);
                if (events is not { IsSynchronized: true, SupportsConfigurationEvents: true })
                {
                    await LoadUsersAsync(verifyConnection: false);
                }
            });
        }
        catch (Exception error) when (CastarServerClient.IsConnectionError(error))
        {
            await PopupDialog.Show(CastarServerClient.DescribeError(error), PopupDialog.TypeDialogEnum.Default);
        }
    }
}
