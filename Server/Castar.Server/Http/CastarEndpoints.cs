using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Castar.Api;

namespace Castar.Server;

public static partial class CastarEndpoints
{
    private static readonly SemaphoreSlim UserWrites = new(1);
    private static readonly JsonSerializerOptions SummaryJson = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault
    };

    public static RouteGroupBuilder MapCastarApi(this IEndpointRouteBuilder endpoints)
    {
        var api = endpoints.MapGroup("/api");
        api.AddEndpointFilter(DatabaseHttpErrors.HandleAsync);
        api.MapExchangeRates();
        MapRecurringPurchases(api);
        api.MapPost("/backup", DatabaseBackup.DownloadAsync);
        api.MapGet("/settings", (ServerSettings settings) => Results.Ok(settings.Read()));
        api.MapPut("/settings", UpdateServerSettingsAsync);
        api.MapGet("/users", GetUsers);
        api.MapGet("/users/{id:guid}", GetUser);
        api.MapGet("/users/{id:guid}/avatar", GetUserAvatar);
        api.MapPost("/users", CreateUser).AddEndpointFilter(SerializeUserWrites);
        api.MapPut("/users/{id:guid}", UpdateUser).AddEndpointFilter(SerializeUserWrites);
        api.MapDelete("/users/{id:guid}", DeleteUser);

        api.MapGet("/categories", GetCategories);
        api.MapPost("/categories", CreateCategory);
        api.MapPut("/categories/{id:guid}", UpdateCategory);
        api.MapDelete("/categories/{id:guid}", DeleteCategory);

        api.MapGet("/incomes", GetIncomes);
        api.MapGet("/incomes/{id:guid}", GetIncome);
        api.MapPost("/incomes", CreateIncome);
        api.MapPut("/incomes/{id:guid}", UpdateIncome);
        api.MapDelete("/incomes/{id:guid}", DeleteIncome);
        api.MapGet("/incomes/classification/count", CountUncategorizedIncomes);
        api.MapGet("/incomes/classification/pending", GetPendingIncomeClassification);
        api.MapPost("/incomes/classification/queue", QueueUncategorizedIncomes);
        api.MapPost("/incomes/{id:guid}/classification", ApplyIncomeClassification);

        api.MapGet("/purchases", GetPurchases);
        api.MapGet("/purchases/summary", GetPurchaseSummaries);
        api.MapGet("/purchases/classification/pending", GetPendingPurchaseClassification);
        api.MapGet("/purchases/classification/count", CountUncategorizedPurchases);
        api.MapPost("/purchases/classification/queue", QueueUncategorizedPurchaseItems);
        api.MapPost("/purchases/{purchaseId:guid}/classification", ApplyPurchaseClassification);
        api.MapPost("/purchases/{purchaseId:guid}/reclassification", ReclassifyPurchase);
        api.MapGet("/purchases/{purchaseId:guid}", GetPurchaseDetails);
        api.MapGet("/budget/operations", GetBudgetOperations);
        api.MapGet("/budget/category-breakdown", GetBudgetCategoryBreakdown);
        api.MapPost("/purchases", CreatePurchase);
        api.MapGet("/purchases/{purchaseId:guid}/receipt-source", GetPurchaseReceiptSource);
        api.MapPut("/purchases/{purchaseId:guid}", EditPurchase);
        api.MapPut("/purchases/{purchaseId:guid}/items/{itemId:guid}", EditPurchaseItem);
        api.MapPost("/purchases/{purchaseId:guid}/items", AddPurchaseItem);
        api.MapPost("/purchases/{purchaseId:guid}/merge", MergePurchases);
        api.MapDelete("/purchases/{purchaseId:guid}", DeletePurchase);
        api.MapDelete("/purchases/{purchaseId:guid}/items/{itemId:guid}", DeletePurchaseItem);
        return api;
    }

    private static async Task<UserDto[]> GetUsers(ListUsersHandler handler, CancellationToken token) =>
        await handler.HandleAsync(token);

    private static async Task<IResult> GetUser(Guid id, GetUserHandler handler, CancellationToken cancellationToken) =>
        (await handler.HandleAsync(id, cancellationToken)).ToHttp();

    private static async Task<IResult> CreateUser(UserWriteDto input, CreateUserProfileHandler handler, CancellationToken cancellationToken) =>
        (await handler.HandleAsync(input, cancellationToken)).ToHttp();

    private static async Task<IResult> UpdateUser(Guid id, UserWriteDto input, UpdateUserProfileHandler handler, CancellationToken cancellationToken) =>
        (await handler.HandleAsync(id, input, cancellationToken)).ToHttp();

    private static async Task<IResult> DeleteUser(Guid id, DeleteUserProfileHandler handler, CancellationToken cancellationToken) =>
        (await handler.HandleAsync(id, cancellationToken)).ToHttp();

    private static async Task<IResult> GetIncomes(DateTime start, DateTime finish, DateTimeOffset? startUtc, DateTimeOffset? finishUtc, ListIncomesHandler handler, CancellationToken token) =>
        (await handler.HandleAsync(start, finish, startUtc, finishUtc, token)).ToHttp();

    private static async Task<IResult> GetIncome(Guid id, GetIncomeHandler handler, CancellationToken cancellationToken) =>
        (await handler.HandleAsync(id, cancellationToken)).ToHttp();

    private static async Task<IResult> CreateIncome(IncomeWriteDto input, CreateIncomeHandler handler, CancellationToken cancellationToken) =>
        (await handler.HandleAsync(input, cancellationToken)).ToHttp();

    private static async Task<IResult> UpdateIncome(Guid id, IncomeWriteDto input, UpdateIncomeHandler handler, CancellationToken cancellationToken) =>
        (await handler.HandleAsync(id, input, cancellationToken)).ToHttp();

    private static async Task<IResult> DeleteIncome(Guid id, DeleteIncomeHandler handler, CancellationToken cancellationToken) =>
        await handler.DeleteAsync(id, cancellationToken) ? Results.NoContent() : Results.NotFound();

    private static async Task<IResult> GetPurchases(DateTime start, DateTime finish, DateTimeOffset? startUtc, DateTimeOffset? finishUtc, HttpRequest request, ListPurchasesHandler handler, CancellationToken token) =>
        (await handler.HandleAsync(start, finish, startUtc, finishUtc, SupportsItemCurrency(request), token)).ToHttp();

    private static async Task<IResult> GetPurchaseSummaries(DateTime start, DateTime finish, DateTimeOffset? startUtc, DateTimeOffset? finishUtc, HttpRequest request, GetPurchaseSummariesHandler handler, CancellationToken token) =>
        SummaryResult(await handler.HandleAsync(start, finish, startUtc, finishUtc, SupportsItemCurrency(request), token));

    private static async Task<IResult> GetPurchaseDetails(Guid purchaseId, HttpRequest request, GetPurchaseDetailsHandler handler, CancellationToken token) =>
        (await handler.HandleAsync(purchaseId, SupportsItemCurrency(request), token)).ToHttp();

    private static async Task<IResult> GetPurchaseReceiptSource(Guid purchaseId, GetPurchaseReceiptSourceHandler handler, CancellationToken token) =>
        (await handler.HandleAsync(purchaseId, token)).ToHttp();

    private static async Task<IResult> MergePurchases(Guid purchaseId, PurchaseRevisionDto?[] selection, MergePurchasesHandler handler, CancellationToken token) =>
        (await handler.HandleAsync(purchaseId, selection, token)).ToHttp();

    private static async Task<IResult> DeletePurchase(Guid purchaseId, long revision, HttpRequest request,
        DeletePurchaseHandler handler, CancellationToken token)
    {
        if (revision < 0)
        {
            return InvalidInput("Укажите версию покупки.");
        }
        var result = await handler.DeletePurchaseAsync(purchaseId, revision, token, SupportsItemCurrency(request));
        return PurchaseModel.PurchaseMutation(result).ToHttp();
    }

    private static async Task<IResult> DeletePurchaseItem(Guid purchaseId, Guid itemId, long revision, HttpRequest request,
        DeletePurchaseItemHandler handler, CancellationToken token)
    {
        if (revision < 0)
        {
            return InvalidInput("Укажите версию покупки.");
        }
        var result = await handler.DeletePurchaseItemAsync(purchaseId, itemId, revision, token, SupportsItemCurrency(request));
        return PurchaseModel.PurchaseMutation(result).ToHttp();
    }

    private static async Task<IResult> EditPurchase(Guid purchaseId, long revision, PurchaseWriteDto input, HttpRequest request, EditPurchaseHeaderHandler handler, CancellationToken token) =>
        (await handler.HandleAsync(purchaseId, revision, input, SupportsItemCurrency(request), token)).ToHttp();

    private static async Task<IResult> EditPurchaseItem(Guid purchaseId, Guid itemId, long revision, PurchaseItemWriteDto input, HttpRequest request, EditPurchaseItemHandler handler, CancellationToken token) =>
        (await handler.HandleAsync(purchaseId, itemId, revision, input, SupportsItemCurrency(request), token)).ToHttp();

    private static async Task<IResult> CreatePurchase(PurchaseCreateDto input, HttpRequest request, CreateManualPurchaseHandler handler, CancellationToken token) =>
        (await handler.HandleAsync(input, SupportsItemCurrency(request), token)).ToHttp();

    private static async Task<IResult> AddPurchaseItem(Guid purchaseId, long revision, PurchaseItemWriteDto input, HttpRequest request, AddPurchaseItemHandler handler, CancellationToken token) =>
        (await handler.HandleAsync(purchaseId, revision, input, SupportsItemCurrency(request), token)).ToHttp();

    private static async Task<IResult> GetUserAvatar(Guid id, GetUserAvatarHandler handler,
        HttpContext context, CancellationToken cancellationToken)
    {
        var image = await handler.HandleAsync(id, cancellationToken);
        if (image is not { Length: > 0 })
        {
            return Results.NotFound();
        }

        context.Response.Headers.XContentTypeOptions = "nosniff";
        return Results.Stream(new MemoryStream(image, writable: false), AvatarContentType(image));
    }

    private static string AvatarContentType(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith((ReadOnlySpan<byte>)[137, 80, 78, 71, 13, 10, 26, 10]))
        {
            return "image/png";
        }

        if (bytes.StartsWith((ReadOnlySpan<byte>)[255, 216, 255]))
        {
            return "image/jpeg";
        }

        if (bytes.StartsWith("GIF87a"u8) || bytes.StartsWith("GIF89a"u8))
        {
            return "image/gif";
        }

        if (bytes.StartsWith("BM"u8))
        {
            return "image/bmp";
        }

        return "application/octet-stream";
    }

    private static bool SupportsItemCurrency(HttpRequest request) => request.Headers["X-Castar-Item-Currency"] == "1";

    private static IResult SummaryResult(FeatureResult result)
    {
        if (result.Outcome == FeatureOutcome.Ok)
        {
            return Results.Json(result.Value, SummaryJson);
        }
        return result.ToHttp();
    }
    private static Task<IResult> UpdateServerSettingsAsync(ServerSettings settings, ServerSettingsWriteDto requested,
        HttpContext context, CancellationToken token)
    {
        if ((requested.TelegramToken is not null || requested.NalogCredentials is not null ||
            requested.ReceiptAuthentication?.Values is not null) && !context.Request.IsHttps)
        {
            var address = context.Connection.RemoteIpAddress;
            if (address?.IsIPv4MappedToIPv6 == true)
            {
                address = address.MapToIPv4();
            }

            if (address is null || !IPAddress.IsLoopback(address))
            {
                return Task.FromResult(Results.Problem(statusCode: StatusCodes.Status403Forbidden,
                    detail: "Для передачи токена или пароля подключитесь по HTTPS."));
            }
        }

        return settings.UpdateAsync(requested, token);
    }

    private static async ValueTask<object?> SerializeUserWrites(
        EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        await UserWrites.WaitAsync(context.HttpContext.RequestAborted);
        try
        {
            return await next(context);
        }
        finally
        {
            UserWrites.Release();
        }
    }


    private static IResult InvalidInput(string message) => ApiInput.InvalidInput(message).ToHttp();
}
