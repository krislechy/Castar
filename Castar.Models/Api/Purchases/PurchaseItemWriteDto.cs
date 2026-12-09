namespace Castar.Api;

public sealed record PurchaseItemWriteDto(string Name, double Quantity, decimal Price)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Currency
    {
        get; init;
    }
    public CategorySelectionDto? Category
    {
        get; init;
    }
}
