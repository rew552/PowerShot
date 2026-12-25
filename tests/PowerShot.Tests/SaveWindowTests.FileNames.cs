using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PowerShot.Models;
using Xunit;

namespace PowerShot.Tests
{
    public partial class SaveWindowTests
    {
        private static ListViewItem ExplorerRow(Window window, string name)
        {
            var list = (ListView)window.FindName("ExplorerListView");
            var content = (FrameworkElement)window.Content;
            var size = new Size(window.MinWidth, window.MinHeight);
            content.Measure(size);
            content.Arrange(new Rect(size));
            content.UpdateLayout();
            var item = list.Items.Cast<ExplorerItem>().Single(i => i.Name == name);
            return Assert.IsType<ListViewItem>(list.ItemContainerGenerator.ContainerFromItem(item));
        }

        [Fact]
        public void SelectingAndClearingAFileKeepsTheTypedNameAndNextSessionPrefix()
        {
            File.WriteAllText(Output("記録_014.png"), "existing");
            WithEditor((window, _) =>
            {
                var list = (ListView)window.FindName("ExplorerListView");
                var delete = (Button)window.FindName("DeleteButton");
                var preview = (TextBlock)window.FindName("FileNamePreview");
                ((TextBox)window.FindName("PrefixTextBox")).Text = "手順";
                ((TextBox)window.FindName("SequenceTextBox")).Text = "007";

                list.SelectedIndex = 0;
                Assert.True(delete.IsEnabled);
                Assert.True(((ExplorerItem)list.SelectedItem).IsCurrent());
                Assert.Equal("手順_007.png", preview.Text);
                list.UnselectAll();
                Assert.False(delete.IsEnabled);
                Assert.Equal("手順_007.png", preview.Text);
            });

            Assert.Equal("手順", _session.LastPrefix);
            WithEditor((window, _) =>
            {
                var preview = (TextBlock)window.FindName("FileNamePreview");
                Assert.Equal("手順_001.png", preview.Text);
                ((ListView)window.FindName("ExplorerListView")).SelectedIndex = 0;
                Assert.Equal("記録_015.png", preview.Text);
            });
        }

        [Theory]
        [InlineData("手順", "手順_006.png")]
        [InlineData("", "SS_20261220_101112.png")]
        public void EditingOnlyThePrefixStillAllowsAutomaticNumberRefresh(string prefix, string expected)
        {
            _session.LastPrefix = "前回";
            File.WriteAllText(Output("other_42.jpg"), "existing");
            WithEditor((window, _) =>
            {
                ((TextBox)window.FindName("PrefixTextBox")).Text = prefix;
                File.WriteAllText(Output("手順_005.png"), "new");
                RefreshList(window);
                var list = (ListView)window.FindName("ExplorerListView");
                list.SelectedItem = list.Items.Cast<ExplorerItem>().Single(i => i.Name == "other_42.jpg");
                Assert.Equal(expected, ((TextBlock)window.FindName("FileNamePreview")).Text);
            });
        }

        [Fact]
        public void ReclickingTheSameRowAfterEditingOnlyTheNumberSavesExactlyThatNumber()
        {
            File.WriteAllText(Output("記録_014.jpg"), "existing");
            WithEditor((window, editor) =>
            {
                var list = (ListView)window.FindName("ExplorerListView");
                var row = ExplorerRow(window, "記録_014.jpg");
                list.SelectedItem = row.Content;
                var number = (TextBox)window.FindName("SequenceTextBox");
                Assert.Equal("015", number.Text);
                number.Text = "007";
                row.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                    { RoutedEvent = Mouse.PreviewMouseUpEvent });
                Assert.Equal("007", number.Text);
                Save(window);
                Assert.True(editor.Saved);
                Assert.True(File.Exists(Output("記録_007.png")));
            });
        }

        [Theory]
        [InlineData("記録_0014.jpg", "記録_0019.png")]
        [InlineData("撮影_20251201_120000_02.jpg", "撮影_20261220_101112.png")]
        public void ExplicitReuseUsesTheTargetRowOnceAndKeepsTheOutputFormat(string source, string expected)
        {
            Directory.CreateDirectory(Output("folder"));
            File.WriteAllText(Output(source), "target");
            File.WriteAllText(Output("記録_0018.png"), "latest");
            File.WriteAllText(Output("other_03.png"), "other");
            WithEditor((window, _) =>
            {
                var list = (ListView)window.FindName("ExplorerListView");
                var preview = (TextBlock)window.FindName("FileNamePreview");
                var other = ExplorerRow(window, "other_03.png");
                var row = ExplorerRow(window, source);
                Assert.Null(ExplorerRow(window, "folder").ContextMenu);
                ((TextBox)window.FindName("PrefixTextBox")).Text = "手順";
                list.SelectedItems.Add(other.Content);
                list.SelectedItems.Add(row.Content);
                var menu = Assert.IsType<ContextMenu>(row.ContextMenu);
                menu.PlacementTarget = row;
                var command = Assert.IsType<MenuItem>(window.FindName("ReuseFileNameMenuItem"));
                Assert.Contains(command, menu.Items.Cast<object>());
                Assert.Equal("この名前を引き継ぐ", command.Header);
                Assert.Equal("手順_001.png", preview.Text);
                command.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Assert.Equal(expected, preview.Text);
                list.SelectedItems.Remove(row.Content);
                Assert.Equal(expected, preview.Text);
            });
        }

        [Fact]
        public void AMenuFromARemovedRowCannotApplyAnotherFilesNameAfterRefresh()
        {
            File.WriteAllText(Output("前_003.jpg"), "old");
            WithEditor((window, _) =>
            {
                ((TextBox)window.FindName("PrefixTextBox")).Text = "手順";
                var row = ExplorerRow(window, "前_003.jpg");
                var menu = row.ContextMenu;
                menu.PlacementTarget = row;
                File.Move(Output("前_003.jpg"), Output("後_004.jpg"));
                RefreshList(window);
                ((ListView)window.FindName("ExplorerListView")).SelectedIndex = 0;
                ((MenuItem)window.FindName("ReuseFileNameMenuItem")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Assert.Equal("手順_001.png", ((TextBlock)window.FindName("FileNamePreview")).Text);
            });
        }

        [Theory]
        [InlineData(false, "手順_009.png")]
        [InlineData(true, "手順_007.png")]
        public void FileNameNavigationRecalculatesOnlyAutomaticNumbers(bool manual, string expected)
        {
            string folder = Directory.CreateDirectory(Output("sub")).FullName;
            File.WriteAllText(Path.Combine(folder, "手順_008.jpg"), "existing");
            WithEditor((window, _) =>
            {
                ((TextBox)window.FindName("PrefixTextBox")).Text = "手順";
                if (manual) ((TextBox)window.FindName("SequenceTextBox")).Text = "007";
                var list = (ListView)window.FindName("ExplorerListView");
                list.SelectedIndex = 0;
                list.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                    { RoutedEvent = Control.MouseDoubleClickEvent });
                Assert.Equal(folder, ((TextBlock)window.FindName("PathDisplay")).ToolTip);
                Assert.Equal(expected, ((TextBlock)window.FindName("FileNamePreview")).Text);
            });
        }

        [Fact]
        public void SelectingAnotherFileKeepsTheConflictWarningAndSuggestedName()
        {
            _session.LastPrefix = "手順";
            File.WriteAllText(Output("手順_007.png"), "original");
            File.WriteAllText(Output("other_42.jpg"), "other");
            WithEditor((window, editor) =>
            {
                ((TextBox)window.FindName("SequenceTextBox")).Text = "007";
                Save(window);
                Assert.False(editor.Saved);
                var list = (ListView)window.FindName("ExplorerListView");
                list.SelectedItem = ExplorerRow(window, "other_42.jpg").Content;
                Assert.Equal("手順_008.png", ((TextBlock)window.FindName("FileNamePreview")).Text);
                Assert.Equal(Visibility.Visible, ((TextBlock)window.FindName("NameConflictMessage")).Visibility);
                Save(window);
                Assert.True(editor.Saved);
                Assert.True(File.Exists(Output("手順_008.png")));
                Assert.Equal("original", File.ReadAllText(Output("手順_007.png")));
            });
        }
    }
}
