namespace Castar.Models.DataBase
{
    public interface IItem
    {
        Guid PurchaseId
        {
            get; set;
        }
        string Name
        {
            get; set;
        }
        public double Quantity
        {
            get; set;
        }
        public decimal Price
        {
            get; set;
        }
    }
}
