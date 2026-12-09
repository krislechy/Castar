using Castar.Extensions;
using Castar.Api;
using Castar.Compontents;
using Castar.Currency;
using Castar.ServerConnection;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Castar.Contents;

public partial class PurchasesContent
{
    private CancellationTokenSource? purchaseAction;
    private (Guid Id, int Completed, int Total)? reclassificationProgress;

    private PurchaseRow? ReclassifiablePurchase =>
        DetailsPanel.DataContext is PurchaseRow { CanDelete: true, Source.ItemsDeferred: false } row
        && PurchasesList.SelectedItem is PurchaseRow current && current.Id == row.Id
        && current.Source.Revision == row.Source.Revision && row.Source.Items.Count > 0
            ? row : null;

    private void UpdatePurchaseClassificationButton()
    {
        var modelConfigured = categorization is not null && !string.IsNullOrWhiteSpace(settings.LocalAi.Model);
        var eligible = ReclassifiablePurchase is not null;
        ReclassifyPurchaseButton.IsAvailable = modelConfigured && eligible && purchaseAction is null;
        if (reclassificationProgress is { } progress &&
            PurchasesList.SelectedItem is PurchaseRow selected && selected.Id == progress.Id)
        {
            ReclassifyPurchaseButton.IsBusy = true;
            ReclassifyPurchaseButton.ShowProgress(progress.Completed, progress.Total);
        }
        else
        {
            ReclassifyPurchaseButton.IsBusy = false;
            ReclassifyPurchaseButton.ProgressText = "";
        }
        string? toolTip = null;
        if (eligible)
        {
            toolTip = modelConfigured
                ? "Повторить категоризацию покупки"
                : "Выберите модель в настройках автоматической категоризации.";
        }

        ReclassifyPurchaseButton.ToolTip = toolTip;
    }

    private async void ReclassifyPurchase_Click(object sender, RoutedEventArgs e)
    {
        if (categorization is null || !ReclassifyPurchaseButton.IsAvailable || ReclassifiablePurchase is not { } row)
        {
            return;
        }

        await RunPurchaseActionAsync(async token =>
        {
            var total = row.Source.Items.Count;
            reclassificationProgress = (row.Id, 0, total);
            UpdatePurchaseClassificationButton();
            var report = new Progress<int>(completed =>
            {
                if (token.IsCancellationRequested || purchaseAction?.Token != token || reclassificationProgress is null)
                {
                    return;
                }

                reclassificationProgress = (row.Id, completed, total);
                UpdatePurchaseClassificationButton();
            });
            var applied = false;
            string? message = null;
            try
            {
                applied = await categorization.ReclassifyPurchaseAsync(row.Source, token, report);
            }
            catch (InvalidOperationException error) when (!token.IsCancellationRequested)
            {
                message = error.Message;
            }
            finally
            {
                reclassificationProgress = null;
                UpdatePurchaseClassificationButton();
            }
            if (!token.IsCancellationRequested && !applied)
            {
                await ShowPurchaseActionMessageAsync(message ??
                    "Повторная категоризация недоступна. Проверьте версию Castar Server.");
            }
        });
    }

    private void Purchases_ContextMenuOpening(object sender, ContextMenuEventArgs e) => e.Handled = true;

    private void PurchaseActions_Click(object sender, RoutedEventArgs e)
    {
        if (purchaseAction is not null || sender is not Button { ContextMenu: { } menu, Tag: { } row } button ||
            row is not (PurchaseRow { CanDelete: true } or PurchaseRow { HasReceiptSource: true } or PurchaseItemRow))
        {
            return;
        }

        menu.DataContext = row;
        menu.Tag = new ActionMenuSnapshot(row, connectionRevision);
        menu.PlacementTarget = button;
        menu.IsOpen = true;
        e.Handled = true;
    }

    private T? GetMenuRow<T>(object sender) where T : class
    {
        if (sender is not MenuItem { Parent: ContextMenu { Tag: ActionMenuSnapshot snapshot } menu } ||
            snapshot.ConnectionRevision != connectionRevision)
        {
            return null;
        }

        menu.IsOpen = false;
        return snapshot.Row as T;
    }

    private sealed record ActionMenuSnapshot(object Row, long ConnectionRevision);

    private async void PurchaseRow_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || e.OriginalSource is DependencyObject origin && origin.FindAncestor<ButtonBase>() is not null || purchaseAction is not null ||
            sender is not ListViewItem { DataContext: PurchaseRow { Source.Revision: { } revision } row })
        {
            return;
        }

        e.Handled = true;
        await EditPurchaseRowAsync(row);
    }

    private async void EditPurchaseMenu_Click(object sender, RoutedEventArgs e)
    {
        if (GetMenuRow<PurchaseRow>(sender) is { } row)
        {
            await EditPurchaseRowAsync(row, sender);
        }
    }

    private Task EditPurchaseRowAsync(PurchaseRow row, object? source = null)
    {
        if (row.Source.Revision is not { } revision || purchaseAction is not null)
        {
            return Task.CompletedTask;
        }

        return RunPurchaseActionAsync(async token =>
        {
            PurchaseEditor? editor = null;
            await ButtonLoading.RunAsync(source, async () =>
            {
                var owners = row.Source.Owner is not null ? server.GetUsersAsync(token) : null;
                var users = owners is null ? null : await owners;
                token.ThrowIfCancellationRequested();
                editor = new PurchaseEditor(row.Source, owners: users);
            });
            if (editor is null || token.IsCancellationRequested)
            {
                return;
            }

            await ConfirmAndApplyAsync("Изменить покупку", editor, "Сохранить",
                request => server.EditPurchaseAsync(row.Id, revision, editor.Result!, request), token, editor.Validate, source: source,
                editorIcon: (Geometry)editor.FindResource("Lucide.pencil"));
        });
    }

    private async void PurchaseItemRow_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || e.OriginalSource is DependencyObject origin && origin.FindAncestor<ButtonBase>() is not null || purchaseAction is not null ||
            sender is not ListViewItem { DataContext: PurchaseItemRow row })
        {
            return;
        }

        e.Handled = true;
        await EditPurchaseItemRowAsync(row);
    }

    private async void EditPurchaseItemMenu_Click(object sender, RoutedEventArgs e)
    {
        if (GetMenuRow<PurchaseItemRow>(sender) is { } row)
        {
            await EditPurchaseItemRowAsync(row, sender);
        }
    }

    private Task EditPurchaseItemRowAsync(PurchaseItemRow row, object? source = null)
    {
        if (purchaseAction is not null)
        {
            return Task.CompletedTask;
        }

        if (row.Revision is not { } revision)
        {
            return RunPurchaseActionAsync(_ => ShowPurchaseActionMessageAsync(
                "Сервер не передал версию покупки. Обновите список и откройте товар снова.", "Редактирование товара недоступно"));
        }

        return ShowPurchaseItemEditorAsync(row.Source, row.Currency, row.SupportsCurrencyEdit, "Изменить товар", "Сохранить",
            null, source, (item, token) => server.EditPurchaseItemAsync(row.PurchaseId, row.Id, revision, item, token),
            amountsReadOnly: row.IsFiscalReceipt);
    }

    private Task ShowPurchaseItemEditorAsync(PurchaseItemDto item, string? currency, bool supportsCurrencyEdit, string title, string action,
        Func<PurchaseItemWriteDto, ValidatePopupDialog>? enqueue, object? source,
        Func<PurchaseItemWriteDto, CancellationToken, Task<bool>>? mutate = null, bool amountsReadOnly = false) =>
        RunPurchaseActionAsync(async token =>
        {
            IReadOnlyList<BudgetCategoryDto>? categories = null;
            ManualCurrencySettingsDto? currencies = null;
            string? currencyRestriction = null;
            await ButtonLoading.RunAsync(source, async () =>
            {
                var categoryRequest = server.GetOperationCategoriesAsync(BudgetEvents.Purchase, token);
                var settingsRequest = supportsCurrencyEdit && !amountsReadOnly ? server.GetServerSettingsAsync(token) : null;
                await Task.WhenAll(categoryRequest, settingsRequest ?? Task.CompletedTask);
                categories = await categoryRequest;
                if (amountsReadOnly)
                {
                    return;
                }

                if (settingsRequest is not null && await settingsRequest is { SupportsItemCurrencies: true } configuration)
                {
                    if (configuration.ManualCurrency is { Currencies: { } codes } policy && codes.Any(HistoricalExchangeRates.IsCurrencyCode))
                    {
                        currencies = policy;
                    }
                    else
                    {
                        currencyRestriction = "Список валют пуст. Проверьте разрешённые валюты в настройках сервера.";
                    }
                }
                else
                {
                    currencyRestriction = "Выбор валюты товара недоступен на этой версии сервера. Обновите Castar Server.";
                }
            });
            token.ThrowIfCancellationRequested();

            var editor = new PurchaseItemEditor(item, currency, usePurchaseFormStyle: true, categories: categories,
                allowedCurrencies: currencies?.Currencies, defaultCurrency: currencies?.DefaultCurrency,
                currencyReadOnly: currencies is null, preserveInheritedCurrency: item.Id != Guid.Empty,
                amountsReadOnly: amountsReadOnly, currencyRestriction: currencyRestriction);
            if (enqueue is not null)
            {
                var accepted = await PopupDialog.Show(editor, PopupDialog.TypeDialogEnum.Confirm, options =>
                {
                    options.Title = title;
                    options.EditorIcon = (Geometry)editor.FindResource("Lucide.package");
                    options.PreferredWidth = 480;
                    options.SuccessButton.SuccessConfirmButtonText = action;
                    options.AllowMissClick = false;
                    return options;
                }, () =>
                {
                    var validation = editor.Validate();
                    if (!validation.Result)
                    {
                        return validation;
                    }

                    return token.IsCancellationRequested
                        ? new(false, "Соединение изменилось. Откройте покупку заново.")
                        : enqueue(editor.Result!);
                });
                if (accepted == true)
                {
                    _ = ProcessPurchaseItemQueueAsync();
                }

                return;
            }
            var saved = await PopupDialog.Show(editor, PopupDialog.TypeDialogEnum.Confirm, options =>
            {
                options.Title = title;
                options.EditorIcon = (Geometry)editor.FindResource("Lucide.package");
                options.PreferredWidth = 487;
                options.SuccessButton.SuccessConfirmButtonText = action;
                options.AllowMissClick = false;
                options.ConfirmAsync = async () =>
                {
                    try
                    {
                        return await mutate!(editor.Result!, token) ? new(true, null) : new(false, "Товар больше недоступен.");
                    }
                    catch (Exception error) when (CastarServerClient.IsConnectionError(error))
                    {
                        return new(false, CastarServerClient.DescribeError(error));
                    }
                };
                return options;
            }, editor.Validate);
            if (saved == true)
            {
                await RefreshAfterPurchaseMutationAsync(token);
            }
        });

    private async void DeletePurchase_Click(object sender, RoutedEventArgs e)
    {
        if (GetMenuRow<PurchaseRow>(sender) is not { Source.Revision: { } revision } row)
        {
            return;
        }

        await ConfirmMutationAsync("Удалить покупку", $"«{row.Name}» и все её товары будут удалены.", "Удалить",
            token => server.DeletePurchaseAsync(row.Id, revision, token), foreground: Brushes.OrangeRed, source: sender);
    }

    private async void DeletePurchaseItem_Click(object sender, RoutedEventArgs e)
    {
        if (GetMenuRow<PurchaseItemRow>(sender) is not { CanDelete: true, Revision: { } revision } row)
        {
            return;
        }

        var message = $"Товар «{row.Name}» будет удалён.";
        await ConfirmMutationAsync("Удалить товар", message, "Удалить",
            token => server.DeletePurchaseItemAsync(row.PurchaseId, row.Id, revision, token), foreground: Brushes.OrangeRed, source: sender);
    }

    private Task ConfirmMutationAsync(string title, object content, string action, Func<CancellationToken, Task<bool>> mutate,
        Func<ValidatePopupDialog>? validate = null, Brush? foreground = null, object? source = null, Geometry? editorIcon = null) =>
        RunPurchaseActionAsync(token => ConfirmAndApplyAsync(title, content, action, mutate, token, validate, foreground, source, editorIcon));

    private async Task ConfirmAndApplyAsync(string title, object content, string action,
        Func<CancellationToken, Task<bool>> mutate, CancellationToken token,
        Func<ValidatePopupDialog>? validate = null, Brush? foreground = null, object? source = null,
        Geometry? editorIcon = null)
    {
        var accepted = await PopupDialog.Show(content, PopupDialog.TypeDialogEnum.Confirm, options =>
        {
            options.Title = title;
            options.EditorIcon = editorIcon;
            options.SuccessButton.SuccessConfirmButtonText = action;
            if (foreground is not null)
            {
                options.SuccessButton.SuccessConfirmButtonForeground = foreground;
            }

            options.AllowMissClick = false;
            return options;
        }, validate);
        if (accepted != true || token.IsCancellationRequested)
        {
            return;
        }

        bool? updated = null;
        await ButtonLoading.RunAsync(source, async () =>
        {
            updated = await mutate(token);
            await RefreshAfterPurchaseMutationAsync(token);
        });
        if (updated == false && !token.IsCancellationRequested)
        {
            await ShowPurchaseActionMessageAsync("Покупка или позиция уже удалена.");
        }
    }

    private static Task<bool?> ShowPurchaseActionMessageAsync(string message, string title = "Расходы") =>
        PopupDialog.Show(message, PopupDialog.TypeDialogEnum.Default, options =>
        {
            options.Title = title;
            return options;
        });

    private async void ShowReceiptSource_Click(object sender, RoutedEventArgs e)
    {
        if (GetMenuRow<PurchaseRow>(sender) is not { HasReceiptSource: true } row)
        {
            return;
        }

        await RunPurchaseActionAsync(async token =>
        {
            object? content = null;
            await ButtonLoading.RunAsync(sender, async () =>
            {
                var source = await server.GetPurchaseReceiptSourceAsync(row.Id, token);
                token.ThrowIfCancellationRequested();
                content = source?.Content is { Length: > 0 } raw
                    ? new ReceiptSourcePanel(raw, source.IsLegacy)
                    : "Исходные данные для этой покупки недоступны.";
            });
            if (content is null || token.IsCancellationRequested)
            {
                return;
            }

            await PopupDialog.Show(content, PopupDialog.TypeDialogEnum.Default, options =>
            {
                options.Title = "Исходные данные";
                options.Background = (SolidColorBrush)Application.Current.FindResource("Main.Background.lvl3");
                options.DefaultButton.DefaultButtonText = "Закрыть";
                return options;
            });
        });
    }

    private async Task RunPurchaseActionAsync(Func<CancellationToken, Task> action)
    {
        if (purchaseAction is not null)
        {
            return;
        }

        using var request = new CancellationTokenSource();
        purchaseAction = request;
        UpdatePurchaseClassificationButton();
        try
        {
            await action(request.Token);
        }
        catch (HttpRequestException error) when (!request.IsCancellationRequested &&
            error.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.PreconditionFailed)
        {
            await RefreshAfterPurchaseMutationAsync(request.Token);
            if (!request.IsCancellationRequested)
            {
                await ShowPurchaseActionMessageAsync("Покупка изменилась. Проверьте обновлённый список.");
            }
        }
        catch (Exception error) when (CastarServerClient.IsConnectionError(error))
        {
            if (!request.IsCancellationRequested)
            {
                await ShowPurchaseActionMessageAsync(CastarServerClient.DescribeError(error));
            }
        }
        finally
        {
            purchaseAction = null;
            UpdatePurchaseClassificationButton();
        }
    }

    private async Task RefreshAfterPurchaseMutationAsync(CancellationToken token)
    {
        if (token.IsCancellationRequested || !listeningForChanges)
        {
            return;
        }

        await RefreshAsync();
    }
}
