using Castar.Compontents;
using Castar.Logger;
using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace Castar;

public partial class App
{
    private ApplicationErrorWindow? unhandledErrorWindow;
    private int presentingUnhandledError;
    private int fatalErrorReported;

    private void CurrentDomain_UnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        var exception = e.ExceptionObject as Exception ?? new Exception(e.ExceptionObject?.ToString());
        WriteUnhandledError(exception, $"Необработанное исключение процесса. Завершение: {e.IsTerminating}.");
        if (e.IsTerminating)
        {
            ShowFatalError(exception);
        }
        else
        {
            QueueErrorWindow(exception);
        }
    }

    private void TaskScheduler_UnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        e.SetObserved();
        WriteUnhandledError(e.Exception, "Необработанное исключение фоновой задачи.");
        QueueErrorWindow(e.Exception);
    }

    private void Application_DispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        WriteUnhandledError(e.Exception, "Необработанное исключение интерфейса.");
        e.Handled = e.Exception is not (OutOfMemoryException or AccessViolationException);
        if (e.Handled)
        {
            QueueErrorWindow(e.Exception);
        }
        else
        {
            ShowFatalError(e.Exception);
        }
    }

    private void WriteUnhandledError(Exception exception, string context)
    {
        try
        {
            cLogger.Log<App>($"{context}{Environment.NewLine}{exception}", TypeLog.Critical);
        }
        catch
        {
            return;
        }
    }

    private void QueueErrorWindow(Exception exception)
    {
        if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
        {
            ShowNativeError(exception, false);
            return;
        }
        if (!Dispatcher.CheckAccess())
        {
            try
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(() => QueueErrorWindow(exception)));
            }
            catch (InvalidOperationException)
            {
                ShowNativeError(exception, false);
            }
            return;
        }
        if (Interlocked.Exchange(ref presentingUnhandledError, 1) != 0)
        {
            return;
        }
        try
        {
            if (unhandledErrorWindow is null)
            {
                var window = new ApplicationErrorWindow(exception, LogPath);
                window.Closed += (_, _) => unhandledErrorWindow = null;
                unhandledErrorWindow = window;
                window.Show();
            }
            else
            {
                unhandledErrorWindow.SetError(exception, LogPath);
            }
            unhandledErrorWindow.Activate();
        }
        catch (Exception presentationError)
        {
            unhandledErrorWindow = null;
            WriteUnhandledError(presentationError, "Не удалось показать окно ошибки.");
            ShowNativeError(exception, false);
        }
        finally
        {
            Volatile.Write(ref presentingUnhandledError, 0);
        }
    }

    private void ShowFatalError(Exception exception)
    {
        if (Interlocked.Exchange(ref fatalErrorReported, 1) == 0)
        {
            // A terminating thread cannot wait for an async WPF dialog or depend on its dispatcher.
            ShowNativeError(exception, true);
        }
    }

    private static void ShowNativeError(Exception exception, bool terminating)
    {
        var action = terminating ? "Castar будет закрыт. Ошибка записана в журнал." : "Действие не завершено.";
        var message = $"Произошла ошибка.{Environment.NewLine}{action}{Environment.NewLine}{Environment.NewLine}" +
            $"{exception.GetType().Name}: {exception.GetBaseException().Message}{Environment.NewLine}{Environment.NewLine}" +
            $"Журнал: {LogPath}";
        NativeErrorBox(IntPtr.Zero, message, "Ошибка Castar", 0x10 | 0x10000 | 0x2000);
    }

    [DllImport("user32.dll", EntryPoint = "MessageBoxW", CharSet = CharSet.Unicode)]
    private static extern int NativeErrorBox(IntPtr owner, string text, string caption, uint options);
}
