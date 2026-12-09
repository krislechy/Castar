using System.Text.Json.Serialization;

namespace Castar.Api;

public sealed record RecurringPurchaseNotificationsDto([property: JsonRequired] bool Enabled);
