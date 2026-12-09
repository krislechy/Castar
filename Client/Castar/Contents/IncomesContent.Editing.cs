using Castar.Extensions;
using Castar.Api;
using Castar.Compontents;
using Castar.Currency;
using Castar.Models.DataBase;
using Castar.ServerConnection;
using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Castar.Contents;

public partial class IncomesContent
{
    private bool editingIncome;

    private async void IncomesListView_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || e.Handled)
        {
            return;
        }

        if (e.OriginalSource is DependencyObject original && original.FindAncestor<ButtonBase>() is not null)
        {
            return;
        }

        if (sender is ListViewItem { IsSelected: true, DataContext: IncomeDisplayRow row })
        {
            await EditIncomeRowAsync(row);
        }
    }

    private Task EditIncomeRowAsync(IncomeDisplayRow row, object? source = null)
    {
        var draft = row.Income.Clone<Income>();
        draft.AddedOn = row.DisplayDate;
        return EditIncomeAsync(draft, row.Income.AddedOn, source);
    }

    private async void EditIncomeMenu_Click(object sender, RoutedEventArgs e)
    {
        if (GetIncomeMenuRow(sender) is { } row)
        {
            await EditIncomeRowAsync(row, sender);
        }
    }

    private async void AddNewIncomeButton_Click(object sender, RoutedEventArgs e) =>
        await EditIncomeAsync(new Income { AddedOn = BudgetTime.InZone(DateTime.UtcNow, settings.DisplayTimeZone) }, source: sender);

    private async Task EditIncomeAsync(Income income, DateTime? instant = null, object? source = null)
    {
        if (editingIncome)
        {
            return;
        }

        editingIncome = true;
        try
        {
            var revision = incomeConnectionRevision;
            var initialDate = income.AddedOn;
            var isNew = income.Id == Guid.Empty;
            IncomePanel? editor = null;
            await ButtonLoading.RunAsync(source, async () =>
            {
                var currencyTask = LoadManualCurrencyAsync();
                var usersTask = server.GetUsersAsync();
                var categoriesTask = server.GetOperationCategoriesAsync(BudgetEvents.Income);
                await Task.WhenAll(currencyTask, usersTask, categoriesTask);
                if (revision != incomeConnectionRevision)
                {
                    return;
                }

                var currency = await currencyTask;
                if (isNew && currency is not null)
                {
                    income.Currency = currency.DefaultCurrency;
                }

                editor = new IncomePanel(income, currency?.Currencies, await categoriesTask) { Users = await usersTask };
            });
            if (editor is null || revision != incomeConnectionRevision)
            {
                return;
            }

            var accepted = await PopupDialog.Show(editor, PopupDialog.TypeDialogEnum.Confirm, options =>
            {
                options.Background = (SolidColorBrush)Application.Current.FindResource("Main.Background.lvl3");
                options.SuccessButton.SuccessConfirmButtonText = isNew ? "Добавить" : "Сохранить";
                options.AllowMissClick = false;
                options.Title = isNew ? "Новый доход" : "Изменить доход";
                options.EditorIcon = editor.EditorIcon;
                return options;
            }, () => ValidateIncome(income, editor));
            if (accepted != true || revision != incomeConnectionRevision)
            {
                return;
            }

            await ButtonLoading.RunAsync(source, async () =>
            {
                if (isNew)
                {
                    await server.AddIncomeAsync(income, editor.CategoryChange);
                }
                else
                {
                    await server.UpdateIncomeAsync(income, income.AddedOn == initialDate ? instant : null, editor.CategoryChange);
                }

                await RefreshAfterServerChangeAsync();
            });
        }
        catch (Exception error) when (CastarServerClient.IsConnectionError(error))
        {
            await PopupDialog.Show(CastarServerClient.DescribeError(error), PopupDialog.TypeDialogEnum.Default);
        }
        finally
        {
            editingIncome = false;
        }
    }

    private async Task<ManualCurrencySettingsDto?> LoadManualCurrencyAsync()
    {
        try
        {
            return (await server.GetServerSettingsAsync()).ManualCurrency;
        }
        catch (HttpRequestException error) when (error.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    private static ValidatePopupDialog ValidateIncome(Income income, IncomePanel editor)
    {
        if (income.User is null)
        {
            return new ValidatePopupDialog(false, "Выберите пользователя.");
        }

        if (string.IsNullOrWhiteSpace(income.Source))
        {
            return new ValidatePopupDialog(false, "Укажите источник.");
        }

        if (!editor.ValidateAmount() || income.Sum == 0)
        {
            return new ValidatePopupDialog(false, "Укажите ненулевую сумму.");
        }

        if (income.Id == Guid.Empty && !HistoricalExchangeRates.IsCurrencyCode(income.Currency))
        {
            return new ValidatePopupDialog(false, "Выберите валюту.");
        }

        if (!editor.ValidateDate() || income.AddedOn == default)
        {
            return new ValidatePopupDialog(false, "Введите дату и время в формате ДД.ММ.ГГГГ ЧЧ:ММ.");
        }

        return new ValidatePopupDialog(true, null);
    }

    private async void DeleteIncomeButton_Click(object sender, RoutedEventArgs e)
    {
        if (GetIncomeMenuRow(sender) is not { } row)
        {
            return;
        }

        var income = row.Income;
        var connection = settings.ServerConnection;
        var description = $"{income.Source} — {income.Sum.ToMoneyText(income.Currency)}";
        var accepted = await PopupDialog.Show(description, PopupDialog.TypeDialogEnum.Confirm,
            options =>
            {
                options.Title = "Удалить доход";
                options.SuccessButton.SuccessConfirmButtonText = "Удалить";
                options.SuccessButton.SuccessConfirmButtonForeground = Brushes.OrangeRed;
                return options;
            });
        if (accepted != true || connection != settings.ServerConnection)
        {
            return;
        }

        try
        {
            await ButtonLoading.RunAsync(sender, async () =>
            {
                await server.DeleteIncomeAsync(income.Id);
                await RefreshAfterServerChangeAsync();
            });
        }
        catch (Exception error) when (CastarServerClient.IsConnectionError(error))
        {
            await PopupDialog.Show(CastarServerClient.DescribeError(error), PopupDialog.TypeDialogEnum.Default);
            await RefreshAfterServerChangeAsync();
        }
    }

    private void Incomes_ContextMenuOpening(object sender, ContextMenuEventArgs e) => e.Handled = true;

    private void IncomeActions_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: IncomeDisplayRow row, ContextMenu: { } menu } button)
        {
            return;
        }

        menu.Tag = new IncomeMenuSnapshot(row, incomeConnectionRevision);
        menu.PlacementTarget = button;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
        e.Handled = true;
    }

    private sealed record IncomeMenuSnapshot(IncomeDisplayRow Row, long ConnectionRevision);

    private void IncomeSelection_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!applyingIncomes && ReferenceEquals(e.Source, sender))
        {
            UpdateIncomeSelection();
        }
    }

    private void UpdateIncomeSelection() =>
        SelectionAmount.Show(SelectionTotal, SelectionTotalText, IncomesListView.SelectedItems
            .OfType<IncomeDisplayRow>().Select(row => (row.AggregateAmount, row.AggregateCurrency)));

    private IncomeDisplayRow? GetIncomeMenuRow(object sender)
    {
        if (sender is not MenuItem { Parent: ContextMenu { Tag: IncomeMenuSnapshot snapshot } menu })
        {
            return null;
        }

        menu.IsOpen = false;
        return snapshot.ConnectionRevision == incomeConnectionRevision ? snapshot.Row : null;
    }
}
