using System.Windows.Input;

namespace Castar.Commands
{
    public static class MenuSelector
    {
        public static readonly RoutedUICommand MenuSelect = new RoutedUICommand("Select Menu with Content as Parameter", "MenuSelector", typeof(MainWindow));
    }
}
