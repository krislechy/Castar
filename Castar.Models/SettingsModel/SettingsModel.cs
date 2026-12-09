using System.Xml.Serialization;

namespace Castar.Models.SettingsModel
{

    public class SettingsModel
    {
        private ReceiptSettings receipts = new();
        private NalogFNS nalogFNS = new();
        private ManualCurrencySettings manualCurrencies = ManualCurrencySettings.Default;

        public Systems Systems { get; set; } = new();
        public TelegramBot TelegramBot { get; set; } = new();
        public NalogFNS NalogFNS
        {
            get => Volatile.Read(ref nalogFNS);
            set => Volatile.Write(ref nalogFNS, value);
        }
        public ReceiptSettings Receipts
        {
            get => Volatile.Read(ref receipts);
            set => Volatile.Write(ref receipts, value);
        }

        [XmlIgnore]
        public ManualCurrencySettings ManualCurrencies
        {
            get => Volatile.Read(ref manualCurrencies);
            set => Volatile.Write(ref manualCurrencies, value);
        }
    }
}
