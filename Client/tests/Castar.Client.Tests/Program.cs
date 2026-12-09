using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Castar.Compontents;

namespace Castar.Client.Tests;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        try
        {
            if (!Environment.GetCommandLineArgs().Contains("--local-preview"))
            {
                throw new InvalidOperationException("Run with --local-preview to keep test errors out of the installed profile.");
            }

            ServerConnectionSettingsTests.Run();
            ReleaseUpdatesTests.RunAsync().GetAwaiter().GetResult();
            var app = new App();
            app.InitializeComponent();
            BudgetScreenTests.Run();
            VisualTreeExtensionTests.Run();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var owner = new Window();
            app.MainWindow = owner;
            InvokeUiError(app, "[Тест] Ошибка при скрытом главном окне");
            var error = app.Windows.OfType<ApplicationErrorWindow>().Single();
            Check(error.IsVisible && !owner.IsVisible, "hidden owner does not suppress error window");
            Check(((TextBox)error.FindName("ErrorMessage")).Text.Contains("скрытом"), "exception message is visible");
            Check(((TextBox)error.FindName("ErrorDetails")).Text.Contains("InvalidOperationException"), "technical details include exception type");
            InvokeUiError(app, "[Тест] Повторная ошибка");
            Check(app.Windows.OfType<ApplicationErrorWindow>().Count() == 1, "repeated errors reuse one window");
            var background = new UnobservedTaskExceptionEventArgs(new AggregateException(new Exception("[Тест] Фоновая ошибка")));
            typeof(App).GetMethod("TaskScheduler_UnobservedTaskException", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(app, [null, background]);
            Check(background.Observed, "background exception is observed and shown");
            Check(((TextBox)error.FindName("ErrorMessage")).Text.Contains("Фоновая"), "background exception reaches UI");
            error.UpdateLayout();
            var image = new RenderTargetBitmap((int)error.ActualWidth, (int)error.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            image.Render(error);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using (var file = File.Create(Path.Combine(AppContext.BaseDirectory, "error-window.png")))
            {
                encoder.Save(file);
            }

            error.Close();
            owner.Close();
            app.MainWindow = null;
            InvokeUiError(app, "[Тест] Ошибка без главного окна");
            Check(app.Windows.OfType<ApplicationErrorWindow>().Single().IsVisible, "startup error without main window is shown");
            app.Windows.OfType<ApplicationErrorWindow>().Single().Close();
            app.Shutdown();
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }
    private static void InvokeUiError(App app, string message)
    {
        var arguments = (DispatcherUnhandledExceptionEventArgs)Activator.CreateInstance(typeof(DispatcherUnhandledExceptionEventArgs),
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null,
            [app.Dispatcher], null)!;
        typeof(DispatcherUnhandledExceptionEventArgs).GetMethod("Initialize", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(arguments, [new InvalidOperationException(message), false]);
        typeof(App).GetMethod("Application_DispatcherUnhandledException", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(app, [app, arguments]);
        Check(arguments.Handled, "recoverable UI exception does not terminate application");
    }
    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new Exception(message);
        }

        Console.WriteLine("PASS " + message);
    }
}
