namespace Castar.Models.DataBase
{
    public interface IIncome
    {
        public decimal Sum
        {
            get; set;
        }
        public string Source
        {
            get; set;
        }
        public long MessageId
        {
            get; set;
        }
    }
}
