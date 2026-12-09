using System.Xml.Serialization;

namespace Castar.Models.SettingsModel
{

    [Serializable]
    [XmlSerializerAssembly("Castar.Models.XmlSerializers")]
    public sealed class Systems : BaseSettingsModel
    {
        [XmlIgnore]
        private bool hideInTray = false;
        public bool IsHideInTray
        {
            get => this.hideInTray;
            set => SetField(ref hideInTray, value);
        }
        [XmlIgnore]
        private bool isAutoRun = false;
        public bool IsAutoRun
        {
            get => this.isAutoRun;
            set => SetField(ref isAutoRun, value);
        }
        [XmlIgnore]
        private bool isEnableTelegramBot = false;
        public bool IsEnableTelegramBot
        {
            get => this.isEnableTelegramBot;
            set => SetField(ref isEnableTelegramBot, value);
        }
        [XmlIgnore]
        private bool isEnableNalogFNS = false;
        public bool IsEnableNalogFNS
        {
            get => this.isEnableNalogFNS;
            set => SetField(ref isEnableNalogFNS, value);
        }
    }
}
