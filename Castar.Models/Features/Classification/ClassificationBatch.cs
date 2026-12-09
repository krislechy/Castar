using Castar.Backend.Features.Shared;

namespace Castar.Backend.Features.Classification;

public sealed record ClassificationBatch(FeatureResult Result, int? PendingCount = null);
