using System;

namespace Castar.Compontents
{

    /// <summary>
    /// Логика взаимодействия для SelectorRangeDates.xaml
    /// </summary>
    public class RangeDate : EventArgs
    {
        public DateTime StartDate
        {
            get; set;
        }
        public DateTime EndDate
        {
            get; set;
        }

        public RangeDate(DateTime startDate, DateTime endDate)
        {
            this.StartDate = startDate;
            this.EndDate = endDate.Date.AddTicks(TimeSpan.TicksPerDay - 1);
        }
    }
}
