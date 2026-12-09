namespace Castar.Backend.Features.Shared;

public static class FeatureResults
{
    public static FeatureResult Ok(object? value) => new(FeatureOutcome.Ok, value);
    public static FeatureResult Created(
        string location,
        object? value) => new(FeatureOutcome.Created, value, Location: location);
    public static FeatureResult NoContent() => new(FeatureOutcome.NoContent);
    public static FeatureResult NotFound() => new(FeatureOutcome.NotFound);
    public static FeatureResult Invalid(
        string detail,
        string title = "Проверьте данные") => new(FeatureOutcome.Invalid, Title: title, Detail: detail);
    public static FeatureResult Conflict(
        string title,
        string detail) => new(FeatureOutcome.Conflict, Title: title, Detail: detail);
}
