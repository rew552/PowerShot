using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using PowerShot.App;
using PowerShot.Controllers;

// Compiled in the Pester fixture only, using the same C# compiler and framework as the launcher.
public static class ViewerProbe
{
    public static void Check(string src)
    {
        var settings = Program.LoadViewerSettings(src, false);
        var viewer = new ViewerController(src, settings, () => true,
            data => { throw new InvalidOperationException("Unexpected clipboard write"); });
        Window window = viewer.Window;
        try
        {
            var list = (ListView)window.FindName("ExplorerListView");
            var search = (TextBox)window.FindName("ViewerSearch");
            var recursive = (CheckBox)window.FindName("IncludeSubfolders");
            WaitFor(() => list.Items.Count == 1);
            if (recursive.IsChecked == true || viewer.CurrentPath != null || window.Topmost ||
                window.WindowState != WindowState.Maximized) throw new Exception("Unexpected initial state");
            search.Text = "sHoT #1 %20";
            recursive.IsChecked = true;
            WaitFor(() => viewer.CurrentPath != null);
            if (list.Items.Count != 2 || Path.GetFileName(viewer.CurrentPath) != "Shot #1 %20.png")
                throw new Exception("Wrong search scope");
            var save = (Button)window.FindName("SaveButton");
            var folder = Path.GetDirectoryName(viewer.CurrentPath);
            var screenshots = Path.Combine(Path.GetDirectoryName(src), "Screenshots");
            var renamed = Path.Combine(screenshots, "renamed");
            if (folder != Path.Combine(screenshots, "共通") || Directory.Exists(renamed))
                throw new Exception("Unexpected test folder");
            ((CheckBox)window.FindName("CropEnableCheckBox")).IsChecked = true;
            Directory.Move(folder, renamed);
            try
            {
                save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (Directory.Exists(folder) || !viewer.Editor.HasUnsavedEdits)
                    throw new Exception("Saving to a missing source folder must keep the edit");
            }
            finally
            {
                if (!Directory.Exists(folder)) Directory.Move(renamed, folder);
            }
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            WaitFor(() => list.Items.Count == 3);
            if (viewer.Editor.HasUnsavedEdits) throw new Exception("Save after restoring folder failed");
        }
        finally { window.Close(); }
        File.WriteAllText(Path.Combine(src, "probe.txt"), Thread.CurrentThread.GetApartmentState() + "/OK");
    }

    private static void WaitFor(Func<bool> ready)
    {
        DateTime limit = DateTime.UtcNow.AddSeconds(6);
        while (!ready())
        {
            if (DateTime.UtcNow > limit) throw new TimeoutException("Viewer did not update.");
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
            Thread.Sleep(10);
        }
    }
}
