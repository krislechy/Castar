using Castar.Api;
using Castar.Compontents;
using Castar.Currency;
using Castar.Models.DataBase;
using Castar.ServerConnection;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;

namespace Castar.Contents;

public partial class PurchasesContent
{
    private Func<bool, Task>? refreshRecurringPurchases;

    internal void RefreshRecurringPurchasesAfterServerChange(bool notificationsOnly = false)
    {
        if (refreshRecurringPurchases is { } refresh)
        {
            _ = refresh(notificationsOnly);
        }
    }

    private async void RecurringPurchases_Click(object sender, RoutedEventArgs e)
    {
        await RunPurchaseActionAsync(async token =>
        {
            var panel = new RecurringPurchasesPanel(settings.DisplayTimeZone);
            using var session = CancellationTokenSource.CreateLinkedTokenSource(token);
            var request = session.Token;
            var busy = true;
            var refreshNeeded = false;
            var refreshNotificationsNeeded = false;

            Task RefreshAsync(bool notificationsOnly)
            {
                refreshNeeded |= !notificationsOnly;
                refreshNotificationsNeeded = true;
                return RefreshPendingAsync();
            }

            async Task RefreshPendingAsync()
            {
                if (busy || request.IsCancellationRequested)
                {
                    return;
                }

                busy = true;
                panel.SetNotificationPreferenceRefreshing(true);
                try
                {
                    while ((refreshNeeded || refreshNotificationsNeeded) && !request.IsCancellationRequested)
                    {
                        var rows = refreshNeeded;
                        var notifications = refreshNotificationsNeeded;
                        refreshNeeded = false;
                        refreshNotificationsNeeded = false;
                        await Task.WhenAll(rows ? LoadRecurringRowsAsync(panel, request) : Task.CompletedTask,
                            notifications ? LoadRecurringNotificationPreferenceAsync(panel, request) : Task.CompletedTask);
                    }
                }
                catch (Exception error) when (CastarServerClient.IsConnectionError(error))
                {
                    if (!request.IsCancellationRequested)
                    {
                        panel.SetError(CastarServerClient.DescribeError(error));
                    }
                }
                finally
                {
                    busy = false;
                    if (!request.IsCancellationRequested)
                    {
                        panel.SetNotificationPreferenceRefreshing(false);
                    }
                }
            }

            void ActionRequested(RecurringPurchaseAction action, RecurringPurchaseDto? schedule) =>
                _ = RunPanelActionAsync(() => ApplyRecurringPurchaseActionAsync(panel, action, schedule, request),
                    "Подписка изменилась. Проверьте обновлённый список.");

            void NotificationPreferenceRequested(bool enabled) => _ = RunPanelActionAsync(async () =>
            {
                var saved = await server.SaveRecurringPurchaseNotificationsAsync(enabled, request);
                if (!request.IsCancellationRequested)
                {
                    panel.SetNotificationPreference(saved);
                }

                return false;
            }, "Настройка уведомлений недоступна. Проверьте подключение к серверу.");

            async Task RunPanelActionAsync(Func<Task<bool>> apply, string conflictMessage)
            {
                if (busy || request.IsCancellationRequested)
                {
                    return;
                }

                busy = true;
                panel.SetBusy(true);
                panel.SetError(null);
                try
                {
                    if (await apply())
                    {
                        refreshNeeded = true;
                    }
                }
                catch (HttpRequestException error) when (!request.IsCancellationRequested &&
                    error.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.NotFound or HttpStatusCode.PreconditionFailed)
                {
                    refreshNeeded = true;
                    refreshNotificationsNeeded = true;
                    panel.SetError(conflictMessage);
                }
                catch (Exception error) when (CastarServerClient.IsConnectionError(error))
                {
                    if (!request.IsCancellationRequested)
                    {
                        panel.SetError(CastarServerClient.DescribeError(error));
                    }
                }
                finally
                {
                    busy = false;
                    if (!request.IsCancellationRequested)
                    {
                        await RefreshPendingAsync();
                        if (!request.IsCancellationRequested)
                        {
                            panel.SetBusy(false);
                        }
                    }
                }
            }

            panel.ActionRequested += ActionRequested;
            panel.NotificationPreferenceRequested += NotificationPreferenceRequested;
            refreshRecurringPurchases = RefreshAsync;
            try
            {
                try
                {
                    await ButtonLoading.RunAsync(sender, () => Task.WhenAll(LoadRecurringRowsAsync(panel, request),
                        LoadRecurringNotificationPreferenceAsync(panel, request)));
                }
                catch (HttpRequestException error) when (error.StatusCode is HttpStatusCode.NotFound
                    or HttpStatusCode.MethodNotAllowed)
                {
                    await ShowPurchaseActionMessageAsync("Обновите Castar Server для работы с подписками.");
                    return;
                }
                finally
                {
                    busy = false;
                }

                await RefreshPendingAsync();
                request.ThrowIfCancellationRequested();
                await PopupDialog.Show(panel, PopupDialog.TypeDialogEnum.Default, options =>
                {
                    options.Title = "Подписки";
                    options.EditorIcon = (Geometry)FindResource("Lucide.repeat");
                    options.DefaultButton.DefaultButtonText = "Закрыть";
                    return options;
                });
            }
            finally
            {
                refreshRecurringPurchases = null;
                panel.ActionRequested -= ActionRequested;
                panel.NotificationPreferenceRequested -= NotificationPreferenceRequested;
                await session.CancelAsync();
            }
        });
    }

    private async Task LoadRecurringNotificationPreferenceAsync(RecurringPurchasesPanel panel, CancellationToken token)
    {
        try
        {
            var enabled = await server.GetRecurringPurchaseNotificationsAsync(token);
            if (!token.IsCancellationRequested)
            {
                panel.SetNotificationPreference(enabled);
            }
        }
        catch (Exception error) when (CastarServerClient.IsConnectionError(error))
        {
            if (!token.IsCancellationRequested)
            {
                panel.SetError("Не удалось загрузить настройку уведомлений. " + CastarServerClient.DescribeError(error));
            }
        }
    }

    private async Task LoadRecurringRowsAsync(RecurringPurchasesPanel panel, CancellationToken token)
    {
        var subscriptions = await server.GetRecurringPurchasesAsync(token);
        var target = settings.DisplayCurrency;
        var quotes = new Dictionary<string, CurrencyRateDto>(StringComparer.Ordinal);
        if (HistoricalExchangeRates.IsCurrencyCode(target))
        {
            var date = BudgetTime.BelgradeDate(DateTime.UtcNow);
            var sources = subscriptions.SelectMany(subscription =>
            {
                var template = subscription.Schedule.Template;
                return template.Items.Select(item => item.Currency ?? template.Purchase.Currency);
            }).OfType<string>().Where(code => code != target && HistoricalExchangeRates.IsCurrencyCode(code))
                .ToHashSet(StringComparer.Ordinal);
            try
            {
                foreach (var batch in sources.Chunk(512))
                {
                    var rates = await server.GetExchangeRatesAsync(target,
                        batch.Select(code => new CurrencyRateKeyDto(code, date)).ToArray(), token);
                    foreach (var quote in rates)
                    {
                        if (quote is { Rate: > 0 } && quote.Date == date && sources.Contains(quote.Currency)
                            && date.DayNumber - quote.QuotedOn.DayNumber is >= 0 and <= 7)
                        {
                            quotes[quote.Currency] = quote;
                        }
                    }
                }
            }
            catch (Exception error) when (!token.IsCancellationRequested && CastarServerClient.IsConnectionError(error))
            {
                System.Diagnostics.Trace.TraceInformation("Quotes for recurring purchases are temporarily unavailable ({0}).", error.GetType().Name);
            }
        }

        token.ThrowIfCancellationRequested();
        panel.SetRows(subscriptions, target, quotes);
    }

    private async Task<bool> ApplyRecurringPurchaseActionAsync(RecurringPurchasesPanel panel,
        RecurringPurchaseAction action, RecurringPurchaseDto? schedule, CancellationToken token)
    {
        if (action is RecurringPurchaseAction.Add or RecurringPurchaseAction.Edit)
        {
            var (editor, error) = await LoadManualPurchaseEditorAsync(null, token, schedule, startRecurring: true);
            if (editor is null)
            {
                panel.SetError(error);
                return false;
            }

            var saved = await PopupDialog.ShowNested(panel, editor, options =>
            {
                options.Title = schedule is null ? "Добавить подписку" : "Изменить подписку";
                options.EditorIcon = (Geometry)FindResource("Lucide.repeat");
                options.SuccessButton.SuccessConfirmButtonText = "Сохранить";
                options.AllowMissClick = false;
                options.ConfirmAsync = () => SaveManualPurchaseAsync(editor, schedule, token);
                return options;
            }, editor.Validate);
            return saved == true && !token.IsCancellationRequested;
        }

        if (schedule is null)
        {
            return false;
        }

        if (action is RecurringPurchaseAction.Delete or RecurringPurchaseAction.Skip)
        {
            var delete = action == RecurringPurchaseAction.Delete;
            var confirmation = delete
                ? $"Удалить подписку «{schedule.Schedule.Template.Purchase.Name}»? Уже созданные покупки останутся в расходах."
                : "Пропустить ближайшую покупку по этой подписке?";
            var accepted = await PopupDialog.ShowNested(panel, confirmation, options =>
            {
                options.Title = delete ? "Удалить подписку" : "Пропустить покупку";
                options.SuccessButton.SuccessConfirmButtonText = delete ? "Удалить" : "Пропустить";
                if (delete)
                {
                    options.SuccessButton.SuccessConfirmButtonForeground = Brushes.OrangeRed;
                }

                options.AllowMissClick = false;
                return options;
            });
            if (accepted != true || token.IsCancellationRequested)
            {
                return false;
            }
        }

        if (action == RecurringPurchaseAction.Delete)
        {
            await server.DeleteRecurringPurchaseAsync(schedule, token);
        }
        else
        {
            await server.ChangeRecurringPurchaseAsync(schedule, action switch
            {
                RecurringPurchaseAction.Pause => "pause",
                RecurringPurchaseAction.Resume => "resume",
                RecurringPurchaseAction.Skip => "skip",
                _ => throw new ArgumentOutOfRangeException(nameof(action))
            }, token);
        }

        return true;
    }
}
