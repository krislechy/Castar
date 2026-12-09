using Castar.Currency;
using Castar.Models.DataBase;
using Castar.Models.SettingsModel;
using Castar.Settings;
using System;
using System.Collections.ObjectModel;
using System.Linq;

namespace Castar.Contents;

internal sealed class SettingsViewModel(ClientSettings settings, ServerSettingsViewModel serverConfiguration) : BaseSettingsModel
{
    private string address = settings.ServerUrl;
    private string connectionStatus = "";
    private bool hasSavedConnection = settings.ApiKey.Length != 0;
    private bool isApiKeyEditorVisible;
    private bool clientUpdateAvailable;
    private bool isInstallingClientUpdate;
    private string updateStatus = "";
    private int updateDownloadPercent;
    private bool isDownloadingUpdate;
    private bool usersAvailable;
    private string usersStatus = "";
    private ObservableCollection<User> users = [];

    public ClientSettings Settings { get; } = settings;
    public ObservableCollection<CurrencyOption> CurrencyOptions { get; } = [new("", "Исходная валюта")];
    public NotificationOption<NotificationMode>[] NotificationModes
    {
        get;
    } =
    [
        new(NotificationMode.Windows, "Системные Windows"),
        new(NotificationMode.Castar, "Castar")
    ];
    public NotificationOption<NotificationCorner>[] NotificationCorners
    {
        get;
    } =
    [
        new(NotificationCorner.TopLeft, "Сверху слева"),
        new(NotificationCorner.TopRight, "Сверху справа"),
        new(NotificationCorner.BottomLeft, "Снизу слева"),
        new(NotificationCorner.BottomRight, "Снизу справа")
    ];
    public int[] NotificationCounts { get; } = [1, 2, 3, 4, 5];

    public void RefreshCurrencyOptions()
    {
        var configured = ServerConfiguration.SavedManualCurrency?.Currencies ?? HistoricalExchangeRates.SupportedCurrencies;
        var codes = configured.Append(Settings.DisplayCurrency).Where(HistoricalExchangeRates.IsCurrencyCode)
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        foreach (var code in codes)
        {
            if (CurrencyOptions.Any(option => option.Code == code))
            {
                continue;
            }

            var index = 1 + CurrencyOptions.Skip(1).TakeWhile(option => string.CompareOrdinal(option.Code, code) < 0).Count();
            CurrencyOptions.Insert(index, new CurrencyOption(code, code));
        }

        foreach (var option in CurrencyOptions.Skip(1).Where(option => !codes.Contains(option.Code)).ToArray())
        {
            CurrencyOptions.Remove(option);
        }
    }
    public ServerSettingsViewModel ServerConfiguration { get; } = serverConfiguration;
    public string ServerAddress
    {
        get => address;
        set => SetField(ref address, value);
    }
    public string ConnectionStatus
    {
        get => connectionStatus;
        set => SetField(ref connectionStatus, value);
    }
    public bool HasSavedConnection
    {
        get => hasSavedConnection;
        set => SetField(ref hasSavedConnection, value);
    }
    public bool IsApiKeyEditorVisible
    {
        get => isApiKeyEditorVisible;
        set => SetField(ref isApiKeyEditorVisible, value);
    }
    public bool ClientUpdateAvailable
    {
        get => clientUpdateAvailable;
        set => SetField(ref clientUpdateAvailable, value);
    }
    public bool IsInstallingClientUpdate
    {
        get => isInstallingClientUpdate;
        set
        {
            if (SetField(ref isInstallingClientUpdate, value))
            {
                OnPropertyChanged(nameof(CanInstallClientUpdate));
            }
        }
    }
    public bool CanInstallClientUpdate => !ClientSettings.IsLocalPreview && !IsInstallingClientUpdate;
    public string UpdateStatus
    {
        get => updateStatus;
        set => SetField(ref updateStatus, value);
    }
    public int UpdateDownloadPercent
    {
        get => updateDownloadPercent;
        set => SetField(ref updateDownloadPercent, value);
    }
    public bool IsDownloadingUpdate
    {
        get => isDownloadingUpdate;
        set => SetField(ref isDownloadingUpdate, value);
    }
    public bool UsersAvailable
    {
        get => usersAvailable;
        set => SetField(ref usersAvailable, value);
    }
    public string UsersStatus
    {
        get => usersStatus;
        set => SetField(ref usersStatus, value);
    }
    public ObservableCollection<User> Users
    {
        get => users;
        set => SetField(ref users, value);
    }

    internal sealed record CurrencyOption(string Code, string Label);
    internal sealed record NotificationOption<T>(T Value, string Label);
}
