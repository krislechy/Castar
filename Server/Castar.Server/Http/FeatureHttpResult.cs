namespace Castar.Server;

internal static class FeatureHttpResult
{
    internal static IResult ToHttp(this FeatureResult result)
    {
        return result.Outcome switch
        {
            FeatureOutcome.Ok => Results.Ok(result.Value),
            FeatureOutcome.Created => Results.Created(result.Location!, result.Value),
            FeatureOutcome.NoContent => Results.NoContent(),
            FeatureOutcome.NotFound => Results.NotFound(),
            FeatureOutcome.Invalid => Results.Problem(statusCode: StatusCodes.Status400BadRequest,
                title: result.Title, detail: result.Detail),
            FeatureOutcome.Conflict => Results.Problem(statusCode: StatusCodes.Status409Conflict,
                title: result.Title, detail: result.Detail),
            _ => throw new ArgumentOutOfRangeException(nameof(result))
        };
    }
}
