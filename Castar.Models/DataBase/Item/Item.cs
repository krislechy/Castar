using System.Collections.ObjectModel;

namespace Castar.Models.DataBase
{
    public class Item : BaseDbModel, IItem
    {
        public Purchase? Purchase
        {
            get; set;
        }
        public Guid PurchaseId
        {
            get; set;
        }
        public string Name { get; set; } = string.Empty;
        public Guid? BudgetCategoryId
        {
            get; set;
        }
        public ItemCategoryState CategoryState { get; set; } = ItemCategoryState.Pending;
        public double Quantity
        {
            get; set;
        }
        public decimal Price
        {
            get; set;
        }
        public decimal Sum
        {
            get; set;
        }
        public string? Currency
        {
            get; set;
        }
        public ObservableCollection<User> Users { get; set; } = new();
    }
}
