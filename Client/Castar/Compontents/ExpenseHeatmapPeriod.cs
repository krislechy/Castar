using Castar.Settings;
using System;
using System.Collections.Generic;

namespace Castar.Compontents;

internal sealed record ExpenseHeatmapPeriod(DateOnly Start, string Currency, ExpenseHeatmapGranularity Granularity,
    IReadOnlyList<ExpenseHeatmapCell> Cells, decimal Maximum, decimal? Average, ClientSettings Preferences, Action<DateOnly> Open)
{
    public bool IsGrouped => Granularity != ExpenseHeatmapGranularity.Day;

    public string ColorSensitivityProperty => Granularity switch
    {
        ExpenseHeatmapGranularity.Year => nameof(ClientSettings.YearlyHeatmapColorSensitivity),
        ExpenseHeatmapGranularity.Month => nameof(ClientSettings.MonthlyHeatmapColorSensitivity),
        _ => nameof(ClientSettings.DailyHeatmapColorSensitivity)
    };

    public int ColorSensitivity
    {
        get => Granularity switch
        {
            ExpenseHeatmapGranularity.Year => Preferences.YearlyHeatmapColorSensitivity,
            ExpenseHeatmapGranularity.Month => Preferences.MonthlyHeatmapColorSensitivity,
            _ => Preferences.DailyHeatmapColorSensitivity
        };
        set
        {
            switch (Granularity)
            {
                case ExpenseHeatmapGranularity.Year:
                    Preferences.YearlyHeatmapColorSensitivity = value;
                    break;
                case ExpenseHeatmapGranularity.Month:
                    Preferences.MonthlyHeatmapColorSensitivity = value;
                    break;
                default:
                    Preferences.DailyHeatmapColorSensitivity = value;
                    break;
            }
        }
    }
}
