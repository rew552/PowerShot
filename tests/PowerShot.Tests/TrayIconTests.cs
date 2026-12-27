using System.Reflection;
using System.Windows.Forms;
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

        [Fact]
        public void MenuTracksMonitoringAndInvokesExitWithoutStartingAViewer()
        {
            WpfTest.Run(() =>
            {
                using var watcher = Watcher();
                int exits = 0, opens = 0;
                using var tray = new TrayIcon(watcher, () => opens++, () => exits++);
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
        public void TrayDistinguishesHotkeyRegistrationFailureFromPauseAndRecovery()
        {
            WpfTest.Run(() =>
            {
                using var watcher = Watcher();
                using var tray = new TrayIcon(watcher, () => { }, () => { });
                var icon = tray.Notification;
                Assert.False(icon.Visible);
                Assert.Contains("クリップボード監視中", icon.Text);
                Assert.Contains("Shift+PrintScreen 登録失敗", icon.Text);
                Assert.Contains("再開", icon.Text);
                Assert.InRange(icon.Text.Length, 1, 63);
                var toggle = icon.ContextMenuStrip.Items["ToggleMonitoring"];
                toggle.PerformClick();
                Assert.DoesNotContain("失敗", icon.Text);
                Assert.Contains("一時停止中", icon.Text);
                toggle.PerformClick();
                Assert.Contains("登録失敗", icon.Text);
                Assert.DoesNotContain("失敗", TrayIcon.StatusText(false, true));
                Assert.Contains("ダブルクリック", TrayIcon.StatusText(false, true));
            });
        }

        [Fact]
        public void SavedImageMenuIsAvailableWhileMonitoringIsPaused()
        {
            WpfTest.Run(() =>
            {
                using var watcher = Watcher();
                using var tray = new TrayIcon(watcher, () => { }, () => { });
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
        public void ViewerMenuAndLeftDoubleClickUseTheUiThreadEvenWhilePaused()
        {
            WpfTest.Run(() =>
            {
                using var watcher = Watcher();
                var ui = Environment.CurrentManagedThreadId;
                var opened = new List<int>();
                using var tray = new TrayIcon(watcher, () => opened.Add(Environment.CurrentManagedThreadId), () => { });
                var menu = tray.Notification.ContextMenuStrip;
                var viewer = menu.Items["OpenViewer"];
                Assert.Contains("ビューア", viewer.Text);
                DoubleClick(tray.Notification, MouseButtons.Right);
                Assert.Empty(opened);
                viewer.PerformClick();
                menu.Items["ToggleMonitoring"].PerformClick();
                DoubleClick(tray.Notification, MouseButtons.Left);
                Assert.Equal(new[] { ui, ui }, opened);
                Assert.True(watcher.IsPaused);
                Assert.False(watcher.IsEditing);
            });
        }
    }
}
