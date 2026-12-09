using System;
using System.Runtime.InteropServices;
using System.Windows;

namespace Castar.Compontents;

public partial class ApplicationErrorWindow : Window
{
    private string report = string.Empty;

    public ApplicationErrorWindow(Exception exception, string logPath)
    {
        InitializeComponent();
        SetError(exception, logPath);
    }

    public void SetError(Exception exception, string logPath)
    {
        ErrorMessage.Text = exception.GetBaseException().Message;
        ErrorDetails.Text = exception.ToString();
        ErrorLogPath.Text = logPath;
        report = $"{exception}{Environment.NewLine}{Environment.NewLine}Журнал: {logPath}";
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(report);
        }
        catch (ExternalException)
        {
            MessageBox.Show(this, "Буфер обмена занят. Повторите копирование.", "Castar",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
