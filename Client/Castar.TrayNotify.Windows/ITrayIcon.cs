namespace Castar.TrayNotify.Windows
{

    public interface ITrayIcon
    {
        public void Show();
        public void Notify(string message);
        public void Dispose();
    }
}
