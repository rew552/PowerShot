using System;
using System.IO;
using System.Threading;
using System.Windows;

using PowerShot.Models;
using PowerShot.Controllers;
using PowerShot.Utils;

namespace PowerShot.App
{
    public static class Program
    {
        private const string MutexName = "PowerShot_SingleInstance_v3";
        private static SessionState _session = new SessionState();

        public static void Run(string scriptPath)
        {
            bool createdNew;
            var mutex = new Mutex(true, MutexName, out createdNew);
            if (!createdNew)
            {
                MessageBox.Show(
                    "PowerShot はすでに起動しています。\nタスクトレイのアイコンを右クリックしてください。",
                    "PowerShot", MessageBoxButton.OK, MessageBoxImage.Information);
                mutex.Dispose();
                return;
            }

            try
            {
                RunInternal(scriptPath);
            }
            finally
            {
                mutex.ReleaseMutex();
                mutex.Dispose();
            }
        }

        private static void RunInternal(string scriptPath)
        {
            ConfigureDpiAwareness();

            var app = new Application();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            string settingsPath = Path.Combine(scriptPath, "settings.json");
            var settings = LoadStartupSettings(settingsPath, dialog => dialog.ShowDialog());
            if (settings == null)
            {
                app.Shutdown();
                return;
            }

            try
            {
                SettingsManager.PrepareSaveFolder(scriptPath, settings.SaveFolder);
            }
            catch (Exception ex)
            {
                MessageBox.Show("保存先を開けません。設定で保存先を選び直してください。\n" + ex.Message,
                    "PowerShot", MessageBoxButton.OK, MessageBoxImage.Warning);
                Window window = XamlLoader.LoadWindow(scriptPath, "SettingsWindow");
                if (window == null || !new SettingsWindowController(window, settings, settingsPath, 3).ShowDialog())
                {
                    app.Shutdown();
                    return;
                }
            }

            using (var watcher = new ClipboardWatcher(scriptPath, settings, _session))
            using (var tray = new TrayIcon(watcher, () => ViewerController.BuildPage(scriptPath, settings.SaveFolder),
                ViewerController.OpenPage, () => RequestExit(app, watcher)))
            {
                watcher.Start();
                tray.Notification.Visible = true;

                // A direct PowerShell launch may still have a console. Shut down on the UI thread.
                ConsoleCancelEventHandler cancel = (sender, e) =>
                {
                    e.Cancel = true;
                    app.Dispatcher.BeginInvoke(new Action(() => RequestExit(app, watcher)));
                };
                Console.CancelKeyPress += cancel;
                try { app.Run(); }
                finally { Console.CancelKeyPress -= cancel; }
            }
        }

        // Do not start the watcher or any automatic saves until the destination is confirmed.
        internal static AppSettings LoadStartupSettings(string settingsPath, Action<Window> showDialog)
        {
            var onMissing = MissingSettings.Create;
            while (true)
            {
                try
                {
                    return SettingsManager.Load(settingsPath, onMissing);
                }
                catch (SettingsLoadException ex)
                {
                    var window = XamlLoader.LoadWindow(Path.GetDirectoryName(settingsPath), "SettingsWindow");
                    if (window == null) throw;
                    var replacement = AppSettings.Default();
                    var dialog = new SettingsWindowController(window, replacement, settingsPath, 3, ex);
                    showDialog(window);
                    if (dialog.SettingsChanged)
                    {
                        MessageBox.Show("元の設定ファイルを退避しました。\n" + dialog.BackupPath, "PowerShot",
                            MessageBoxButton.OK, MessageBoxImage.Information);
                        return replacement;
                    }
                    if (!dialog.RetryRequested) return null;
                    if (!ex.CreatingFile) onMissing = MissingSettings.ReportError;
                }
            }
        }

        private static void ConfigureDpiAwareness()
        {
            // Per-Monitor V2: Windows 10 1703+ で WPF がモニターごとの DPI に自動追従する。
            // 旧 Windows では EntryPointNotFoundException が出るので System DPI Aware にフォールバック。
            try
            {
                if (!NativeMethods.SetProcessDpiAwarenessContext(
                        NativeMethods.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2))
                    NativeMethods.SetProcessDPIAware();
            }
            catch (EntryPointNotFoundException)
            {
                NativeMethods.SetProcessDPIAware();
            }
        }

        private static void RequestExit(Application app, ClipboardWatcher watcher)
        {
            if (watcher.IsEditing && TrayIcon.ShowMessage(
                "画像を編集中です。保存せずに PowerShot を終了しますか？",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;

            app.Shutdown();
        }
    }
}


