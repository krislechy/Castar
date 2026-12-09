namespace Castar.Services.Receipts.Models
{
    public sealed class Operation
    {
        public string? date
        {
            get; set;
        }
        public int type
        {
            get; set;
        }
        public int sum
        {
            get; set;
        }
    }
}
