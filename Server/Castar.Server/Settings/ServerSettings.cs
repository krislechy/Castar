using System.Text.Json;
using System.Text.Json.Serialization;
using Castar.Api;
using Castar.Models.SettingsModel;
using Castar.Services.Receipts;

namespace Castar.Server;

internal sealed class ServerSettings : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly SettingsModel settings;
    private readonly string path;
    private readonly string? defaultTelegramToken;
    private readonly TelegramPreferencesDto defaultTelegramPreferences;
    private readonly NalogCredentialsWriteDto? defaultNalogCredentials;
    private readonly Dictionary<string, IReceiptProvider> providers;
    private readonly SemaphoreSlim writes = new(1);
    private StoredSettings current;
    private readonly BudgetEventPublisher? events;
    public event Action? Changed;

    public ServerSettings(IConfiguration configuration, SettingsModel settings, IEnumerable<IReceiptProvider> providers,
        BudgetEventPublisher? events = null)
    {
        this.settings = settings;
        this.events = events;
        path = CastarData.GetSqlitePath(configuration) + ".settings.json";
        defaultTelegramToken = settings.TelegramBot.TelegramBotApi_KEY;
        var telegram = settings.TelegramBot;
        defaultTelegramPreferences = new(telegram.IncomeCreateEmoji ?? "", telegram.IncomeUpdateEmoji ?? "",
            telegram.IncomeDeleteEmoji ?? "", telegram.PurchaseCreateEmoji ?? "", telegram.PurchaseUpdateEmoji ?? "",
            telegram.PurchaseDeleteEmoji ?? "", telegram.ItemEmoji ?? "", telegram.TestChatId);
        if (!string.IsNullOrWhiteSpace(settings.NalogFNS.INN) && !string.IsNullOrWhiteSpace(settings.NalogFNS.Password))
        {
            defaultNalogCredentials = new(settings.NalogFNS.INN, settings.NalogFNS.Password);
        }

        this.providers = providers.OrderBy(provider => provider.Id, StringComparer.Ordinal)
            .ToDictionary(provider => provider.Id, StringComparer.OrdinalIgnoreCase);
        current = new(settings.Systems.IsEnableTelegramBot, settings.Receipts.IsEnabled, settings.Receipts.Provider,
            Random.Shared.Next(1, int.MaxValue));
    }

    public async Task InitializeAsync()
    {
        await using var input = OpenSavedSettings();
        if (input is not null)
        {
            var saved = await JsonSerializer.DeserializeAsync<StoredSettings>(input, JsonOptions);
            var provider = FindProvider(saved?.ReceiptProvider);
            if (saved is null || saved.Revision <= 0 || provider is null ||
                saved.ReceiptRetryMinutes is { } minutes && !ReceiptSettings.IsValidRetryMinutes(minutes) ||
                ServerSettingsValidation.ValidateCredentials(saved.TelegramToken, saved.NalogCredentials) is not null ||
                !HasValidSavedAuthentication(saved) || saved.TelegramPreferences is { } savedTelegram && !savedTelegram.IsValid())
            {
                throw new InvalidDataException($"Invalid server settings in {path}.");
            }

            var policy = settings.ManualCurrencies;
            if (saved.ManualCurrency is { } savedCurrency)
            {
                if (!ManualCurrencySettings.TryCreate(savedCurrency.DefaultCurrency, savedCurrency.Currencies,
                    out var savedPolicy, out _))
                {
                    throw new InvalidDataException($"Invalid manual currency settings in {path}.");
                }

                policy = savedPolicy;
            }

            Apply(saved with
            {
                ReceiptProvider = provider.Id,
                ManualCurrency = ToDto(policy)
            }, policy);
            return;
        }

        if (current.TelegramEnabled && !HasTelegramToken(current))
        {
            throw new InvalidDataException("Set Castar__Telegram__Token when enabling the Telegram bot.");
        }

        var configuredProvider = FindProvider(current.ReceiptProvider);
        if (current.ReceiptsEnabled && configuredProvider is null)
        {
            throw new InvalidDataException("Castar__Receipts__Provider does not match any registered receipt provider.");
        }

        var initialPolicy = settings.ManualCurrencies;
        Apply(current with
        {
            ReceiptProvider = configuredProvider?.Id ?? SerbiaReceiptProvider.ProviderId,
            ManualCurrency = ToDto(initialPolicy)
        }, initialPolicy);
    }

    private FileStream? OpenSavedSettings()
    {
        try
        {
            return File.OpenRead(path);
        }
        catch (IOException error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    public ServerSettingsDto Read() => ToDto(Volatile.Read(ref current));

    public RecurringPurchaseNotificationsDto ReadRecurringPurchaseNotifications() =>
        new(Volatile.Read(ref current).RecurringPurchaseNotificationsEnabled ?? true);

    public async Task<RecurringPurchaseNotificationsDto> UpdateRecurringPurchaseNotificationsAsync(
        RecurringPurchaseNotificationsDto requested, CancellationToken cancellationToken)
    {
        await writes.WaitAsync(cancellationToken);
        try
        {
            if (requested == ReadRecurringPurchaseNotifications())
            {
                return requested;
            }

            var next = current with
            {
                RecurringPurchaseNotificationsEnabled = requested.Enabled ? null : false,
                Revision = checked(current.Revision + 1)
            };
            await SaveAsync(next, cancellationToken);
            Volatile.Write(ref current, next);
            events?.QueueSynchronization(ServerSynchronization.Settings, next.Revision);
            return requested;
        }
        finally
        {
            writes.Release();
        }
    }

    public async Task<IResult> UpdateAsync(ServerSettingsWriteDto requested, CancellationToken cancellationToken)
    {
        await writes.WaitAsync(cancellationToken);
        try
        {
            if (requested.Revision != current.Revision)
            {
                return Results.Problem(statusCode: StatusCodes.Status409Conflict,
                    detail: "Настройки изменились на сервере. Обновите их и повторите попытку.");
            }

            if (PrepareUpdate(requested, out var next, out var policy) is { } validationError)
            {
                return Invalid(validationError);
            }

            if (next == current)
            {
                return Results.Ok(ToDto(current));
            }

            next = next with
            {
                Revision = checked(current.Revision + 1)
            };
            await SaveAsync(next, cancellationToken);
            Apply(next, policy);
            events?.QueueSynchronization(ServerSynchronization.Settings, next.Revision);
            return Results.Ok(ToDto(next));
        }
        finally
        {
            writes.Release();
        }
    }

    private string? PrepareUpdate(ServerSettingsWriteDto requested, out StoredSettings next, out ManualCurrencySettings policy)
    {
        policy = settings.ManualCurrencies;
        next = current;
        var provider = FindProvider(requested.ReceiptProvider);
        if (provider is null)
        {
            return "Выберите доступного поставщика чеков.";
        }

        if (requested.ReceiptRetryMinutes is { } minutes && !ReceiptSettings.IsValidRetryMinutes(minutes))
        {
            return $"Укажите интервал повтора от 1 до {ReceiptSettings.MaxRetryMinutes} минут.";
        }

        if (ServerSettingsValidation.ValidateCredentials(requested.TelegramToken, requested.NalogCredentials) is { } error)
        {
            return error;
        }

        if (requested.TelegramPreferences is { } telegram && !telegram.IsValid())
        {
            return "Укажите по одному значку в поле и допустимый ID тестового чата.";
        }

        var manualCurrency = current.ManualCurrency;
        if (requested.ManualCurrency is { } requestedCurrency)
        {
            if (!ManualCurrencySettings.TryCreate(requestedCurrency.DefaultCurrency, requestedCurrency.Currencies,
                out var requestedPolicy, out var currencyError))
            {
                return currencyError!;
            }

            if (requestedPolicy.DefaultCurrency != policy.DefaultCurrency ||
                !requestedPolicy.Currencies.SequenceEqual(policy.Currencies, StringComparer.Ordinal))
            {
                policy = requestedPolicy;
                manualCurrency = ToDto(policy);
            }
        }

        next = current with
        {
            TelegramEnabled = requested.TelegramEnabled,
            ReceiptsEnabled = requested.ReceiptsEnabled,
            ReceiptProvider = provider.Id,
            ReceiptRetryMinutes = requested.ReceiptRetryMinutes ?? current.ReceiptRetryMinutes,
            TelegramToken = requested.TelegramToken ?? current.TelegramToken,
            NalogCredentials = requested.NalogCredentials ?? current.NalogCredentials,
            ManualCurrency = manualCurrency,
            TelegramPreferences = requested.TelegramPreferences is { } preferences && preferences != EffectiveTelegramPreferences(current)
                ? preferences : current.TelegramPreferences
        };
        var (authenticated, authenticationError) = PrepareReceiptAuthentication(next, provider, requested);
        if (authenticationError is not null)
        {
            return authenticationError;
        }

        next = authenticated;

        if (next.TelegramEnabled && !HasTelegramToken(next))
        {
            return "На сервере не задан токен Telegram.";
        }

        if (next.ReceiptsEnabled && !GetAuthentication(next, provider).UseAnonymous &&
            provider.Authentication.Fields.Any(field => field.Required) && !HasCredentials(next, provider))
        {
            return "Установите данные для входа выбранного поставщика чеков.";
        }

        return null;
    }

    private static (StoredSettings Next, string? Error) PrepareReceiptAuthentication(
        StoredSettings next, IReceiptProvider provider, ServerSettingsWriteDto requested)
    {
        if (requested.ReceiptAuthentication is not { } authentication)
        {
            return (next, null);
        }

        if (ServerSettingsValidation.ValidateAuthentication(provider.Authentication, authentication) is { } error)
        {
            return (next, error);
        }

        if (provider.Id != Nalog.ProviderId)
        {
            return (WithAuthentication(next, provider, authentication), null);
        }

        if (authentication.Values is not { } values)
        {
            return (next, null);
        }

        if (requested.NalogCredentials is not null)
        {
            return (next, "Передайте данные входа поставщика одним способом.");
        }

        var credentials = new NalogCredentialsWriteDto(values["inn"].Trim(), values["password"]);
        var credentialsError = ServerSettingsValidation.ValidateCredentials(null, credentials);
        if (credentialsError is not null)
        {
            return (next, credentialsError);
        }

        return (next with { NalogCredentials = credentials }, null);
    }

    private IReceiptProvider? FindProvider(string? id) =>
        id is null ? null : providers.GetValueOrDefault(id.Trim());

    private static IResult Invalid(string detail) =>
        Results.Problem(statusCode: StatusCodes.Status400BadRequest, detail: detail);

    private bool HasValidSavedAuthentication(StoredSettings value) =>
        value.ReceiptAuthenticationByProvider is not { } saved ||
        saved.All(profile => FindProvider(profile.Key) is not { } provider ||
            profile.Value is { } authentication && ServerSettingsValidation.SupportsMode(provider.Authentication, authentication.UseAnonymous)
            && (authentication.Values is null || provider.Authentication.SupportsCredentials &&
                ServerSettingsValidation.ValidateCredentialFields(provider.Authentication, authentication.Values) is null));

    private static ReceiptAuthenticationWriteDto GetAuthentication(StoredSettings value, IReceiptProvider provider) =>
        value.ReceiptAuthenticationByProvider?.GetValueOrDefault(provider.Id) ?? new(provider.Authentication.SupportsAnonymous);

    private bool HasCredentials(StoredSettings value, IReceiptProvider provider) =>
        provider.Id == Nalog.ProviderId ? EffectiveNalogCredentials(value) is not null :
            GetAuthentication(value, provider).Values is { Count: > 0 };

    private static StoredSettings WithAuthentication(StoredSettings value, IReceiptProvider provider,
        ReceiptAuthenticationWriteDto requested)
    {
        var previous = GetAuthentication(value, provider);
        var credentials = requested.Values is { } submitted
            ? new Dictionary<string, string>(submitted, StringComparer.Ordinal)
            : previous.Values;
        if (requested.UseAnonymous == previous.UseAnonymous && SameValues(credentials, previous.Values))
        {
            return value;
        }

        var profiles = value.ReceiptAuthenticationByProvider is { } saved
            ? new Dictionary<string, ReceiptAuthenticationWriteDto>(saved, StringComparer.Ordinal)
            : new Dictionary<string, ReceiptAuthenticationWriteDto>(StringComparer.Ordinal);
        profiles[provider.Id] = new(requested.UseAnonymous, credentials);
        return value with
        {
            ReceiptAuthenticationByProvider = profiles
        };
    }

    private static bool SameValues(Dictionary<string, string>? first, Dictionary<string, string>? second) =>
        ReferenceEquals(first, second) || (first is not null && second is not null
            && first.Count == second.Count && first.All(item => second.TryGetValue(item.Key, out var value) && value == item.Value));

    private bool HasTelegramToken(StoredSettings value) =>
        !string.IsNullOrWhiteSpace(value.TelegramToken ?? defaultTelegramToken);

    private TelegramPreferencesDto EffectiveTelegramPreferences(StoredSettings value) =>
        value.TelegramPreferences ?? defaultTelegramPreferences;

    private NalogCredentialsWriteDto? EffectiveNalogCredentials(StoredSettings value) =>
        value.NalogCredentials ?? defaultNalogCredentials;

    private ServerSettingsDto ToDto(StoredSettings value) => new(
        value.TelegramEnabled, HasTelegramToken(value), value.ReceiptsEnabled, value.ReceiptProvider,
        providers.Values.Select(provider => provider.Id).ToArray(), value.Revision)
    {
        NalogConfigured = EffectiveNalogCredentials(value) is not null,
        SupportsItemCurrencies = true,
        ReceiptRetryMinutes = value.ReceiptRetryMinutes ?? ReceiptSettings.DefaultRetryMinutes,
        TelegramPreferences = EffectiveTelegramPreferences(value),
        ManualCurrency = value.ManualCurrency is { } currency
            ? currency with
            {
                Currencies = currency.Currencies.ToArray()
            }
            : null,
        ReceiptAuthenticationProfiles = providers.Values.Select(provider => new ReceiptAuthenticationProfileDto(
            provider.Id, provider.Authentication.SupportsAnonymous, provider.Authentication.SupportsCredentials,
            GetAuthentication(value, provider).UseAnonymous, HasCredentials(value, provider),
            provider.Authentication.Fields.Select(field =>
                new ReceiptCredentialFieldDto(field.Key, field.Label, field.Required, field.Secret)).ToArray())).ToArray()
    };

    private static ManualCurrencySettingsDto ToDto(ManualCurrencySettings policy) =>
        new(policy.DefaultCurrency, policy.Currencies.ToArray());

    private Task SaveAsync(StoredSettings value, CancellationToken cancellationToken) =>
        PrivateServerFile.ReplaceJsonAsync(path, value, JsonOptions, cancellationToken);

    private void Apply(StoredSettings value, ManualCurrencySettings policy)
    {
        settings.ManualCurrencies = policy;
        var credentials = EffectiveNalogCredentials(value);
        settings.NalogFNS = new()
        {
            INN = credentials?.Inn,
            Password = credentials?.Password
        };
        foreach (var provider in providers.Values)
        {
            var authentication = GetAuthentication(value, provider);
            var values = provider.Id == Nalog.ProviderId && credentials is not null
                ? new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["inn"] = credentials.Inn,
                    ["password"] = credentials.Password
                }
                : authentication.Values;
            provider.ConfigureAuthentication(new ReceiptAuthenticationSettings(authentication.UseAnonymous, values));
        }
        settings.Receipts = new ReceiptSettings
        {
            IsEnabled = value.ReceiptsEnabled,
            Provider = value.ReceiptProvider,
            RetryMinutes = value.ReceiptRetryMinutes ?? ReceiptSettings.DefaultRetryMinutes
        };
        if (!value.TelegramEnabled)
        {
            settings.Systems.IsEnableTelegramBot = false;
        }

        var telegram = settings.TelegramBot;
        var preferences = EffectiveTelegramPreferences(value);
        telegram.IncomeCreateEmoji = preferences.IncomeCreateEmoji;
        telegram.IncomeUpdateEmoji = preferences.IncomeUpdateEmoji;
        telegram.IncomeDeleteEmoji = preferences.IncomeDeleteEmoji;
        telegram.PurchaseCreateEmoji = preferences.PurchaseCreateEmoji;
        telegram.PurchaseUpdateEmoji = preferences.PurchaseUpdateEmoji;
        telegram.PurchaseDeleteEmoji = preferences.PurchaseDeleteEmoji;
        telegram.ItemEmoji = preferences.ItemEmoji;
        telegram.TestChatId = preferences.TestChatId;
        telegram.TelegramBotApi_KEY = value.TelegramToken ?? defaultTelegramToken;
        if (value.TelegramEnabled)
        {
            settings.Systems.IsEnableTelegramBot = true;
        }

        Volatile.Write(ref current, value);
        Changed?.Invoke();
    }

    public void Dispose() => writes.Dispose();

    private sealed record StoredSettings(
        [property: JsonRequired] bool TelegramEnabled,
        [property: JsonRequired] bool ReceiptsEnabled,
        [property: JsonRequired] string ReceiptProvider,
        [property: JsonRequired] long Revision)
    {
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? TelegramToken
        {
            get; init;
        }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public TelegramPreferencesDto? TelegramPreferences
        {
            get; init;
        }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? RecurringPurchaseNotificationsEnabled
        {
            get; init;
        }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? ReceiptRetryMinutes
        {
            get; init;
        }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public NalogCredentialsWriteDto? NalogCredentials
        {
            get; init;
        }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public ManualCurrencySettingsDto? ManualCurrency
        {
            get; init;
        }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public Dictionary<string, ReceiptAuthenticationWriteDto>? ReceiptAuthenticationByProvider
        {
            get; init;
        }
    }
}
