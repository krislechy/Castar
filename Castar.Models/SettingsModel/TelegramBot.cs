using System.Xml.Serialization;

namespace Castar.Models.SettingsModel
{

    [Serializable]
    [XmlSerializerAssembly("Castar.Models.XmlSerializers")]
    public sealed class TelegramBot : BaseSettingsModel
    {
        private long testChatId;

        [XmlIgnore]
        public long? TestChatId
        {
            get
            {
                var value = Interlocked.Read(ref testChatId);
                return value == 0 ? null : value;
            }
            set
            {
                var next = value.GetValueOrDefault();
                if (Interlocked.Exchange(ref testChatId, next) != next)
                {
                    OnPropertyChanged(nameof(TestChatId));
                }
            }
        }

        [XmlIgnore]
        private string? telegramBotApi_KEY;
        public string? TelegramBotApi_KEY
        {
            get => this.telegramBotApi_KEY;
            set => SetField(ref telegramBotApi_KEY, value);
        }
        [XmlIgnore]
        private string? status;
        [XmlIgnore]
        public string? Status
        {
            get => this.status;
            set => SetField(ref status, value);
        }
        [XmlIgnore]
        private string? incomeCreateEmoji = "⭐️";
        public string? IncomeCreateEmoji
        {
            get => this.incomeCreateEmoji;
            set => SetField(ref incomeCreateEmoji, value);
        }
        [XmlIgnore]
        private string? incomeUpdateEmoji = "♻️";
        public string? IncomeUpdateEmoji
        {
            get => this.incomeUpdateEmoji;
            set => SetField(ref incomeUpdateEmoji, value);
        }
        [XmlIgnore]
        private string? incomeDeleteEmoji = "❌";
        public string? IncomeDeleteEmoji
        {
            get => this.incomeDeleteEmoji;
            set => SetField(ref incomeDeleteEmoji, value);
        }
        [XmlIgnore]
        private string? purchaseCreateEmoji = "🔸";
        public string? PurchaseCreateEmoji
        {
            get => this.purchaseCreateEmoji;
            set => SetField(ref purchaseCreateEmoji, value);
        }
        [XmlIgnore]
        private string? purchaseUpdateEmoji = "♻️";
        public string? PurchaseUpdateEmoji
        {
            get => this.purchaseUpdateEmoji;
            set => SetField(ref purchaseUpdateEmoji, value);
        }
        [XmlIgnore]
        private string? purchaseDeleteEmoji = "❌";
        public string? PurchaseDeleteEmoji
        {
            get => this.purchaseDeleteEmoji;
            set => SetField(ref purchaseDeleteEmoji, value);
        }
        [XmlIgnore]
        private string? itemEmoji = "🔸";
        public string? ItemEmoji
        {
            get => this.itemEmoji;
            set => SetField(ref itemEmoji, value);
        }
    }
}
