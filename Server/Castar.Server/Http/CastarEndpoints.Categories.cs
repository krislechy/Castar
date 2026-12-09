using Castar.Api;
using Castar.Backend.Features.Categories;

namespace Castar.Server;

public static partial class CastarEndpoints
{
    private static async Task<IResult> GetCategories(ListCategoriesHandler handler, CancellationToken token) =>
        (await handler.HandleAsync(token)).ToHttp();

    private static async Task<IResult> CreateCategory(BudgetCategoryWriteDto input, CreateCategoryHandler handler,
        CancellationToken token) => (await handler.HandleAsync(input, token)).ToHttp();

    private static async Task<IResult> UpdateCategory(Guid id, BudgetCategoryWriteDto input,
        UpdateCategoryHandler handler, CancellationToken token) => (await handler.HandleAsync(id, input, token)).ToHttp();

    private static async Task<IResult> DeleteCategory(Guid id, DeleteCategoryHandler handler, CancellationToken token) =>
        (await handler.HandleAsync(id, token)).ToHttp();
}
