using System.Xml.Serialization;

namespace Castar.Models.SettingsModel
{

    [Serializable]
    [XmlSerializerAssembly("Castar.Models.XmlSerializers")]
    public sealed class NalogFNS : BaseSettingsModel
    {
        [XmlIgnore]
        private string? inn;
        public string? INN
        {
            get => this.inn;
            set => SetField(ref inn, value);
        }
        [XmlIgnore]
        private string? password;
        public string? Password
        {
            get => this.password;
            set => SetField(ref password, value);
        }
    }
}
