using System.Reflection;
using System.Windows.Forms;
using System.Windows.Threading;
using PowerShot.App;
using PowerShot.Models;
using Xunit;

namespace PowerShot.Tests
{
    public class TrayIconTests
    {
        private static ClipboardWatcher Watcher() =>
            new ClipboardWatcher(AppContext.BaseDirectory, AppSettings.Default(), new SessionState(), () => 80);

        private static void DoubleClick(NotifyIcon icon, MouseButtons button)
        {
            var method = typeof(NotifyIcon).GetMethod("OnMouseDoubleClick", BindingFlags.Instance | BindingFlags.NonPublic);
            method.Invoke(icon, new object[] { new MouseEventArgs(button, 2, 0, 0, 0) });
        }

        private static void WaitFor(Func<bool> complete)
        {
            var frame = new DispatcherFrame();
            var end = DateTime.UtcNow.AddSeconds(5);
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
            timer.Tick += (_, _) =>
            {
                if (complete() || DateTime.UtcNow > end) frame.Continue = false;
            };
            timer.Start();
            try { Dispatcher.PushFrame(frame); }
            finally { timer.Stop(); }
            Assert.True(complete());
        }

        [Fact]
        public void MenuTracksMonitoringAndInvokesExitWithoutStartingAViewer()
        {
            WpfTest.Run(() =>
            {
                using var watcher = Watcher();
                int exits = 0, opens = 0;
                using var tray = new TrayIcon(watcher, () => "view.html", _ => opens++, () => exits++);
                var icon = tray.Notification;
                Assert.False(icon.Visible); // Leave the real notification area alone in unit tests.
                var menu = icon.ContextMenuStrip;
                var pause = menu.Items["ToggleMonitoring"];
                var active = icon.Icon;
                Assert.NotNull(active);
                Assert.Contains("監視中", icon.Text);
                Assert.Contains("一時停止", pause.Text);
                pause.PerformClick();
                Assert.True(watcher.IsPaused);
                Assert.Contains("一時停止中", icon.Text);
                Assert.Contains("再開", pause.Text);
                Assert.NotSame(active, icon.Icon);
                Assert.True(menu.Items["OpenViewer"].Enabled);
                pause.PerformClick();
                Assert.False(watcher.IsPaused);
                Assert.Same(active, icon.Icon);
                menu.Items["Exit"].PerformClick();
                Assert.Equal(1, exits);
                Assert.Equal(0, opens);
                tray.Dispose();
                Assert.True(menu.IsDisposed);
            });
        }

        [Fact]
        public void SavedImageMenuIsAvailableWhileMonitoringIsPaused()
        {
            WpfTest.Run(() =>
            {
                using var watcher = Watcher();
                using var tray = new TrayIcon(watcher, () => "view.html", _ => { }, () => { });
                var menu = tray.Notification.ContextMenuStrip;
                var open = Assert.IsType<ToolStripMenuItem>(menu.Items["OpenImage"]);
                Assert.Contains("画像を開いて編集", open.Text);
                void RefreshMenu()
                {
                    var method = typeof(ToolStripDropDown).GetMethod("OnOpening",
                        BindingFlags.Instance | BindingFlags.NonPublic);
                    method.Invoke(menu, new object[] { new System.ComponentModel.CancelEventArgs() });
                }

                menu.Items["ToggleMonitoring"].PerformClick();
                RefreshMenu();
                Assert.True(watcher.IsPaused);
                Assert.True(open.Enabled);
                watcher.OpenSavedImage(_ =>
                {
                    RefreshMenu();
                    Assert.False(open.Enabled);
                    Assert.True(menu.Items["OpenViewer"].Enabled);
                    return null;
                });
                RefreshMenu();
                Assert.True(open.Enabled);
                Assert.True(watcher.IsPaused);
            });
        }

        [Fact]
        public void ViewerRunsOffTheUiThreadAndCanBeOpenedAgainWhilePaused()
        {
            WpfTest.Run(() =>
            {
                using var watcher = Watcher();
                var ui = Environment.CurrentManagedThreadId;
                int scans = 0, scanThread = 0, launchThread = 0;
                var pages = new List<string>();
                using var release = new ManualResetEventSlim();
                using var tray = new TrayIcon(watcher, () =>
                {
                    scanThread = Environment.CurrentManagedThreadId;
                    release.Wait(TimeSpan.FromSeconds(5));
                    return $"page-{Interlocked.Increment(ref scans)}";
                }, path =>
                {
                    launchThread = Environment.CurrentManagedThreadId;
                    pages.Add(path);
                }, () => { });

                var icon = tray.Notification;
                var menu = icon.ContextMenuStrip;
                var viewer = menu.Items["OpenViewer"];
                Assert.Contains("ビューア", viewer.Text);
                DoubleClick(icon, MouseButtons.Right);
                Assert.True(viewer.Enabled);
                viewer.PerformClick();
                Assert.False(viewer.Enabled);
                DoubleClick(icon, MouseButtons.Left);
                menu.Items["ToggleMonitoring"].PerformClick();
                Assert.True(watcher.IsPaused);
                release.Set();
                WaitFor(() => viewer.Enabled);
                Assert.Equal(new[] { "page-1" }, pages);
                Assert.NotEqual(ui, scanThread);
                Assert.Equal(ui, launchThread);

                DoubleClick(icon, MouseButtons.Left);
                WaitFor(() => viewer.Enabled);
                Assert.Equal(new[] { "page-1", "page-2" }, pages);
                Assert.True(watcher.IsPaused);
            });
        }
    }
}
