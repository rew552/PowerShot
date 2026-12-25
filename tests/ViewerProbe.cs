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
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            WaitFor(() => list.Items.Count == 3);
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
