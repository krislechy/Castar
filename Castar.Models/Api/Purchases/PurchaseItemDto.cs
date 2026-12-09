namespace Castar.Api;

public sealed record PurchaseItemDto(Guid Id, string Name, int? Category, double Quantity, decimal Price, decimal Sum)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Currency
    {
        get; init;
    }
    public Guid? BudgetCategoryId
    {
        get; init;
    }
    public string? BudgetCategoryName
    {
        get; init;
    }
    public string? BudgetCategoryIconKey
    {
        get; init;
    }
    public bool CategoryConfirmed
    {
        get; init;
    }
    public bool IsEdited
    {
        get; init;
    }
}
