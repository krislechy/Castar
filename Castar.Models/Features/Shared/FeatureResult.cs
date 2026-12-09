namespace Castar.Backend.Features.Shared;

/// <summary>The application outcome, independent of HTTP or a particular host.</summary>
public sealed record FeatureResult(FeatureOutcome Outcome, object? Value = null, string? Title = null, string? Detail = null, string? Location = null);
