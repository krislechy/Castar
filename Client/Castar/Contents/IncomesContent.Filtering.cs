using Castar.Extensions;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Globalization;

namespace Castar.Contents;

public partial class IncomesContent
{
    private readonly HashSet<Guid> expandedGroups = [];
    private string incomeSearch = "";
    private bool uncategorizedOnly;

    private void ClearIncomeSearch_Click(object sender, RoutedEventArgs e)
    {
        IncomeSearchBox.Clear();
        IncomeSearchBox.Focus();
    }

    private void IncomeSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        incomeSearch = (sender as TextBox)?.Text.Trim() ?? "";
        if (SearchPlaceholder is not null)
        {
            SearchPlaceholder.Visibility = incomeSearch.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        RefreshIncomeFilter();
    }

    internal void ShowUncategorized()
    {
        IncomeSearchBox.Clear();
        expandedGroups.Add(Guid.Empty);
        SetUncategorizedFilter(true);
        IncomesListView.UpdateLayout();
        foreach (var expander in IncomesListView.GetVisualDescendants<Expander>())
        {
            RestoreGroupState(expander);
        }
    }

    private void ClearUncategorizedFilter_Click(object sender, RoutedEventArgs e) => SetUncategorizedFilter(false);

    private void SetUncategorizedFilter(bool enabled)
    {
        if (uncategorizedOnly == enabled)
        {
            return;
        }

        uncategorizedOnly = enabled;
        UncategorizedFilterButton.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        RefreshIncomeFilter();
    }

    private void RefreshIncomeFilter()
    {
        if (Resources["IncomesSRC"] is CollectionViewSource { View: { } view })
        {
            view.Refresh();
        }

        if (EmptyIncomeText is not null)
        {
            EmptyIncomeText.Text = (incomeSearch.Length, uncategorizedOnly) switch
            {
                (not 0, _) => "Ничего не найдено",
                (0, true) => "Нет доходов без категории",
                _ => "Нет доходов"
            };
        }
    }

    private void Incomes_Filter(object sender, FilterEventArgs e)
    {
        if (e.Item is not IncomeDisplayRow row)
        {
            return;
        }

        e.Accepted = (!uncategorizedOnly || row.Income.CategoryId is null) &&
            (incomeSearch.Length == 0 || new[] { row.Income.Source, row.Category.Label, row.Income.User.Name, row.Amount.Primary, row.Amount.Original,
                row.DisplayDate.ToString("dd.MM.yyyy HH:mm", CultureInfo.CurrentCulture) }
            .Any(value => value?.Contains(incomeSearch, StringComparison.CurrentCultureIgnoreCase) == true));
    }

    private void IncomeGroup_Loaded(object sender, RoutedEventArgs e) => RestoreGroupState((Expander)sender);

    private void IncomeGroup_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e) =>
        RestoreGroupState((Expander)sender);

    private void RestoreGroupState(Expander expander) =>
        expander.SetCurrentValue(Expander.IsExpandedProperty,
            expander.DataContext is CollectionViewGroup { Name: IncomeCategoryGroup group } && expandedGroups.Contains(group.Id));

    private void IncomeGroup_Expanded(object sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(sender, e.OriginalSource) && sender is Expander { DataContext: CollectionViewGroup { Name: IncomeCategoryGroup group } })
        {
            expandedGroups.Add(group.Id);
        }
    }

    private void IncomeGroup_Collapsed(object sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(sender, e.OriginalSource) && sender is Expander { DataContext: CollectionViewGroup { Name: IncomeCategoryGroup group } })
        {
            expandedGroups.Remove(group.Id);
        }
    }
}
