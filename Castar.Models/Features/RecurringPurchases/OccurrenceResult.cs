using Castar.Models.DataBase;

namespace Castar.Backend.Features.RecurringPurchases;

public sealed record OccurrenceResult(bool Processed, Purchase? Purchase, bool Notify);
