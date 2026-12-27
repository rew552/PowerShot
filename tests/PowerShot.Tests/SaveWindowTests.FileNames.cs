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

        private static MenuItem OpenNameMenu(Window window, ListViewItem row)
        {
            var menu = Assert.IsType<ContextMenu>(row.ContextMenu);
            menu.PlacementTarget = row;
            menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
            var command = Assert.IsType<MenuItem>(window.FindName("ReuseFileNameMenuItem"));
            Assert.Contains(command, menu.Items.Cast<object>());
            return command;
        }

        [Fact]
        public void ANewPrefixSeesFilesAddedBeforeTheWatcherRefresh()
        {
            WithEditor((window, editor) =>
            {
                File.WriteAllText(Output("記録_021.png"), "new");
                ((TextBox)window.FindName("PrefixTextBox")).Text = "記録";
                Assert.Equal("記録_022.png", editor.Destination.Names.GetFileName());
            });
        }

        [Fact]
        public void ReusingAJpegNameContinuesAcrossAllEditableExtensions()
        {
            File.WriteAllText(Output("手順_006.jpg"), "");
            File.WriteAllText(Output("手順_014.JpEg"), "");
            WithEditor((window, editor) =>
            {
                var list = (ListView)window.FindName("ExplorerListView");
                list.SelectedItem = list.Items.Cast<ExplorerItem>().Single(row => row.Name == "手順_014.JpEg");
                Assert.Equal("手順_015.png", editor.Destination.Names.GetFileName());
            });
        }

        [Theory]
        [InlineData(Key.Enter)]
        [InlineData(Key.Escape)]
        public void HoldingAKeyCannotAcceptAConflictOrDiscardTheEditor(Key key)
        {
            _session.LastPrefix = "記録";
            WithEditor((window, editor) =>
            {
                File.WriteAllText(Output("記録_001.png"), "other");
                Save(window);
                Assert.Equal("記録_002.png", editor.Destination.Names.GetFileName());
                using var source = new System.Windows.Interop.HwndSource(
                    new System.Windows.Interop.HwndSourceParameters("PowerShot.RepeatTest") { WindowStyle = 0 });
                var repeat = new KeyEventArgs(Keyboard.PrimaryDevice, source, 1, key)
                    { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                // WPF only sets this flag when dispatching a physical keyboard message.
                typeof(KeyEventArgs).GetMethod("SetRepeat", System.Reflection.BindingFlags.NonPublic |
                    System.Reflection.BindingFlags.Instance).Invoke(repeat, new object[] { true });
                Assert.True(repeat.IsRepeat);
                window.RaiseEvent(repeat);
                Assert.True(repeat.Handled);
                Assert.False(editor.Saved);
                Assert.False(File.Exists(Output("記録_002.png")));
                Save(window);
                Assert.True(editor.Saved);
            });
        }

        [Fact]
        public void LargeSequenceNeverWrapsToANegativeNameAndRechecksAfterAConflict()
        {
            _session.LastPrefix = "記録";
            File.WriteAllText(Output("記録_2147483647.png"), "before");
            WithEditor((window, editor) =>
            {
                var preview = (TextBlock)window.FindName("FileNamePreview");
                Assert.Equal("記録_2147483648.png", preview.Text);
                File.WriteAllText(Output(preview.Text), "other");
                Save(window);
                Assert.False(editor.Saved);
                Assert.Equal("記録_2147483649.png", preview.Text);
                Save(window);
                Assert.True(editor.Saved);
                Assert.True(File.Exists(Output("記録_2147483649.png")));
                Assert.Equal("other", File.ReadAllText(Output("記録_2147483648.png")));
            });
        }

        [Fact]
        public void AutomaticNumberUsesOrdinalCaseMatchingEvenWithTurkishCulture()
        {
            File.WriteAllText(Output("IMAGE_002.PNG"), "before");
            _session.LastPrefix = "image";
            WithEditor((window, editor) =>
            {
                var previous = System.Globalization.CultureInfo.CurrentCulture;
                try
                {
                    System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("tr-TR");
                    RefreshList(window);
                    Assert.Equal("image_003.png", ((TextBlock)window.FindName("FileNamePreview")).Text);
                }
                finally { System.Globalization.CultureInfo.CurrentCulture = previous; }
            });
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
                var command = OpenNameMenu(window, row);
                Assert.Equal("この名前を引き継ぐ", command.Header);
                Assert.Equal("手順_001.png", preview.Text);
                command.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Assert.Equal(expected, preview.Text);
                list.SelectedItems.Remove(row.Content);
                Assert.Equal(expected, preview.Text);
            });
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void OpenNameMenuFollowsItsUnchangedFileAcrossWatcherRefresh(bool selected)
        {
            File.WriteAllText(Output("先頭_003.png"), "first");
            File.WriteAllText(Output("対象_014.jpg"), "target");
            WithEditor((window, _) =>
            {
                var list = (ListView)window.FindName("ExplorerListView");
                ((TextBox)window.FindName("PrefixTextBox")).Text = "手順";
                var target = ExplorerRow(window, "対象_014.jpg");
                list.SelectedItems.Add(ExplorerRow(window, "先頭_003.png").Content);
                if (selected) list.SelectedItems.Add(target.Content);
                var command = OpenNameMenu(window, target);

                File.WriteAllText(Output("対象_016.png"), "new");
                WaitFor(() => list.Items.Count == 3);
                var preview = (TextBlock)window.FindName("FileNamePreview");
                Assert.Equal("手順_001.png", preview.Text);
                command.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Assert.Equal("対象_017.png", preview.Text);
            });
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void OpenNameMenuRejectsAReplacementWithTheSameMetadata(bool refresh)
        {
            string path = Output("対象_014.jpg");
            File.WriteAllText(path, "original");
            WithEditor((window, _) =>
            {
                ((TextBox)window.FindName("PrefixTextBox")).Text = "手順";
                var row = ExplorerRow(window, "対象_014.jpg");
                ((ListView)window.FindName("ExplorerListView")).SelectedItem = row.Content;
                var command = OpenNameMenu(window, row);
                ReplaceWithSameMetadata(path);
                if (refresh) RefreshList(window);

                command.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Assert.Equal("手順_001.png", ((TextBlock)window.FindName("FileNamePreview")).Text);
            });
        }

        [Fact]
        public void OpeningTheNameMenuDoesNotRetargetASelectionAfterReplacement()
        {
            string path = Output("対象_014.jpg");
            File.WriteAllText(path, "original");
            WithEditor((window, _) =>
            {
                ((TextBox)window.FindName("PrefixTextBox")).Text = "手順";
                var row = ExplorerRow(window, "対象_014.jpg");
                var selected = (ExplorerItem)row.Content;
                ((ListView)window.FindName("ExplorerListView")).SelectedItem = selected;
                ReplaceWithSameMetadata(path);
                var command = OpenNameMenu(window, row);

                Assert.False(selected.IsCurrent());
                command.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Assert.Equal("手順_001.png", ((TextBlock)window.FindName("FileNamePreview")).Text);
            });
        }

        [Fact]
        public void OpenNameMenuIgnoresDeletionBeforeTheWatcherRefreshes()
        {
            string path = Output("対象_014.jpg");
            File.WriteAllText(path, "original");
            WithEditor((window, _) =>
            {
                ((TextBox)window.FindName("PrefixTextBox")).Text = "手順";
                var command = OpenNameMenu(window, ExplorerRow(window, "対象_014.jpg"));
                File.Delete(path);
                command.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Assert.Equal("手順_001.png", ((TextBlock)window.FindName("FileNamePreview")).Text);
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
                var command = OpenNameMenu(window, row);
                File.Move(Output("前_003.jpg"), Output("後_004.jpg"));
                RefreshList(window);
                ((ListView)window.FindName("ExplorerListView")).SelectedIndex = 0;
                command.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Assert.Equal("手順_001.png", ((TextBlock)window.FindName("FileNamePreview")).Text);
            });
        }

        private static void DoubleClick(ListView list, DependencyObject source)
        {
            list.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                { RoutedEvent = Control.MouseDoubleClickEvent, Source = source });
        }

        [Fact]
        public void DoubleClickingEmptySpaceDoesNotEnterThePreviouslySelectedFolder()
        {
            Directory.CreateDirectory(Output("sub"));
            WithEditor((window, _) =>
            {
                var list = (ListView)window.FindName("ExplorerListView");
                list.SelectedIndex = 0;
                DoubleClick(list, list);
                Assert.Equal(_settings.SaveFolder, ((TextBlock)window.FindName("PathDisplay")).ToolTip);
                var row = ExplorerRow(window, "sub");
                DoubleClick(list, row);
                Assert.Equal(Output("sub"), ((TextBlock)window.FindName("PathDisplay")).ToolTip);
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
                DoubleClick(list, ExplorerRow(window, "sub"));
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
