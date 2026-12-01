using System;
using System.Threading;
using System.Windows;
using Wpf.Ui.Appearance;

namespace NexusTools;

public partial class App : Application
{
    private static Mutex? _singleInstanceMutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        bool isOnlyInstance;
        try
        {
            _singleInstanceMutex = new Mutex(true, SingleInstanceHelper.MutexName, out isOnlyInstance);
        }
        catch (AbandonedMutexException)
        {
            isOnlyInstance = true;
        }

        if (!isOnlyInstance)
        {
            // Notificar a la instancia existente para que pase al frente y salir
            SingleInstanceHelper.PostShowMessage();
            Shutdown(0);
            return;
        }

        base.OnStartup(e);
        // Sincronizar con el tema del sistema (Oscuro o Claro de Windows)
        try
        {
            ApplicationThemeManager.ApplySystemTheme();
        }
        catch { }

        AppDomain.CurrentDomain.UnhandledException += (s, args) =>
        {
            try
            {
                string logPath = GetCrashLogPath();
                string log = $"[{System.DateTime.Now:yyyy-MM-dd HH:mm:ss}] [FATAL AppDomain] {args.ExceptionObject}\n\n";
                System.IO.File.AppendAllText(logPath, log);
            }
            catch { }
        };

        DispatcherUnhandledException += (s, args) =>
        {
            try
            {
                string logPath = GetCrashLogPath();
                string log = $"[{System.DateTime.Now:yyyy-MM-dd HH:mm:ss}] [CRITICAL Dispatcher] {args.Exception}\n\n";
                System.IO.File.AppendAllText(logPath, log);
            }
            catch { }

            MessageBox.Show(
                $"Se produjo un error no controlado en NexusToolbox:\n\n{args.Exception.Message}\n\nLa aplicación se cerrará para prevenir corrupción de datos. El detalle técnico se guardó en nexus_crash.log.",
                "Error Crítico - NexusToolbox",
                MessageBoxButton.OK,
                MessageBoxImage.Error);

            args.Handled = true;
            Current?.Shutdown(1);
        };
    }

    private static string GetCrashLogPath()
    {
        try
        {
            string baseDir = System.AppDomain.CurrentDomain.BaseDirectory;
            return System.IO.Path.Combine(baseDir, "nexus_crash.log");
        }
        catch
        {
            return "nexus_crash.log";
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            _singleInstanceMutex?.ReleaseMutex();
            _singleInstanceMutex?.Dispose();
            _singleInstanceMutex = null;
        }
        catch { }

        base.OnExit(e);
    }
}
