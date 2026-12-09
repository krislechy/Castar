using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Castar.Server;

internal static class DatabaseHttpErrors
{
    internal static async ValueTask<object?> HandleAsync(
        EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        context.HttpContext.Response.Headers.CacheControl = "no-store";
        try
        {
            return await next(context);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Results.Problem(statusCode: StatusCodes.Status409Conflict,
                title: "Запись уже изменилась", detail: "Обновите данные и повторите действие.");
        }
        catch (OverflowException) when (context.HttpContext.Request.Path.StartsWithSegments("/api/purchases"))
        {
            return ApiInput.InvalidInput("Итог покупки выходит за допустимый диапазон.").ToHttp();
        }
        catch (Exception error) when (IsForeignKeyConflict(error) || IsForeignKeyConflict(error.InnerException))
        {
            return Results.Problem(statusCode: StatusCodes.Status409Conflict,
                title: "Связанные записи", detail: "Проверьте пользователя и связанные с ним покупки или начисления.");
        }
    }

    private static bool IsForeignKeyConflict(Exception? error) =>
        error is SqliteException { SqliteExtendedErrorCode: 787 };

}
