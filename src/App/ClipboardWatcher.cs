using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using PowerShot.Models;
using PowerShot.Utils;
using PowerShot.Controllers;


namespace PowerShot.App
{
    public class ClipboardWatcher : IDisposable
    {
        private const int MonitorCaptureHotkeyId = 1;

        private HwndSource _hwndSource;
        private bool _listening;
        private bool _hotkeyRegistered;
        private readonly Func<uint> _readSequence;

        private uint _lastClipboardSequence;
        private bool _isWindowOpen;

        internal bool IsPaused { get; private set; }
        internal bool IsEditing { get { return _isWindowOpen; } }

        private AppSettings _settings;
        private string _scriptPath;
        private SessionState _session;

        public ClipboardWatcher(string scriptPath, AppSettings settings, SessionState session)
            : this(scriptPath, settings, session, NativeMethods.GetClipboardSequenceNumber)
        {
        }

        internal ClipboardWatcher(string scriptPath, AppSettings settings, SessionState session, Func<uint> readSequence)
        {
            _scriptPath = scriptPath;
            _settings = settings;
            _session = session;
            _readSequence = readSequence;
        }

        public void Start()
        {
            if (_hwndSource != null) return;
            // Create a hidden window for clipboard message hooking
            var parameters = new HwndSourceParameters("PowerShotClipboardHook")
            {
                Width = 0,
                Height = 0,
                WindowStyle = 0 // invisible
            };
            _hwndSource = new HwndSource(parameters);
            _hwndSource.AddHook(WndProc);
            if (!IsPaused) StartListening();
        }

        internal void SetPaused(bool paused)
        {
            if (IsPaused == paused) return;
            if (paused)
            {
                IsPaused = true;
                StopListening();
                return;
            }

            StartListening();
            // Ignore delayed notifications for the last copy made while monitoring was off.
            _lastClipboardSequence = _readSequence();
            IsPaused = false;
        }

        private void StartListening()
        {
            if (_hwndSource == null) return;
            if (!_listening && !NativeMethods.AddClipboardFormatListener(_hwndSource.Handle))
                throw new System.ComponentModel.Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error());
            _listening = true;

            // Hardcoded Shift+PrintScreen for active-monitor capture.
            // Failure here just means another app owns the combo — not fatal.
            if (_hotkeyRegistered) return;
            _hotkeyRegistered = NativeMethods.RegisterHotKey(
                _hwndSource.Handle, MonitorCaptureHotkeyId,
                NativeMethods.MOD_SHIFT, NativeMethods.VK_SNAPSHOT);
            if (!_hotkeyRegistered)
            {
                Console.WriteLine("  [Warn] Shift+PrintScreen の登録に失敗しました (他アプリと競合の可能性)。");
            }
        }

        private void StopListening()
        {
            if (_hwndSource == null) return;
            if (_hotkeyRegistered && NativeMethods.UnregisterHotKey(_hwndSource.Handle, MonitorCaptureHotkeyId))
                _hotkeyRegistered = false;
            if (_listening && NativeMethods.RemoveClipboardFormatListener(_hwndSource.Handle))
                _listening = false;
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (IsPaused) return IntPtr.Zero;
            if (msg == NativeMethods.WM_CLIPBOARDUPDATE)
            {
                handled = true;
                ProcessClipboard();
            }
            else if (msg == NativeMethods.WM_HOTKEY && wParam.ToInt32() == MonitorCaptureHotkeyId)
            {
                handled = true;
                CaptureActiveMonitor();
            }
            return IntPtr.Zero;
        }

        private void CaptureActiveMonitor()
        {
            if (_isWindowOpen) return;

            try
            {
                var cursor = System.Windows.Forms.Cursor.Position;
                var screen = System.Windows.Forms.Screen.FromPoint(cursor);
                var bounds = screen.Bounds;

                using (var bmp = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb))
                {
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.CopyFromScreen(bounds.X, bounds.Y, 0, 0, bounds.Size, CopyPixelOperation.SourceCopy);
                    }

                    // Push to clipboard; this fires WM_CLIPBOARDUPDATE and the normal save flow takes over.
                    IntPtr hBitmap = bmp.GetHbitmap();
                    try
                    {
                        var src = Imaging.CreateBitmapSourceFromHBitmap(
                            hBitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                        src.Freeze();
                        System.Windows.Clipboard.SetImage(src);
                    }
                    finally
                    {
                        NativeMethods.DeleteObject(hBitmap);
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("  [Error] アクティブモニターのキャプチャに失敗: " + ex.Message);
            }
        }

        private void ProcessClipboard()
        {
            try
            {
                DateTime capturedAt = DateTime.Now;
                var bitmapSource = ReadNewImage(_readSequence(), Clipboard.GetDataObject);
                if (bitmapSource == null) return;

                Bitmap bitmap = BitmapSourceToBitmap(bitmapSource);
                if (bitmap == null) return;

                ShowMainWindow(bitmap, capturedAt);
            }
            catch (Exception ex)
            {
                Console.WriteLine("  [Error] クリップボード処理中にエラーが発生しました: " + ex.Message);
            }
        }

        internal BitmapSource ReadNewImage(uint sequence, Func<IDataObject> getData)
        {
            // Re-copying the same pixels is a new action. Ignore only repeated notifications.
            if (IsPaused || _isWindowOpen || (sequence != 0 && sequence == _lastClipboardSequence)) return null;

            // Check the formats and read the image from the same clipboard data object.
            IDataObject data = getData();
            if (data == null || !data.GetDataPresent(DataFormats.Bitmap)) return null;
            string[] formats = data.GetFormats();
            if (formats != null && Array.Exists(formats,
                fmt => fmt.IndexOf("XML Spreadsheet", StringComparison.OrdinalIgnoreCase) >= 0))
                return null;

            var source = data.GetData(DataFormats.Bitmap) as BitmapSource;
            if (source == null || (source.PixelWidth < 20 && source.PixelHeight < 20)) return null;
            _lastClipboardSequence = sequence;
            return source;
        }

        private void ShowMainWindow(Bitmap bitmap, DateTime capturedAt)
        {
            _isWindowOpen = true;

            try
            {
                Window mainWindow = XamlLoader.LoadWindow(_scriptPath, "MainWindow");
                if (mainWindow == null)
                    throw new FileNotFoundException("MainWindow.xaml が見つかりません。");

                new MainWindowController(mainWindow, bitmap, _scriptPath, _settings, _session, capturedAt);

                mainWindow.Closed += (s, e) =>
                {
                    // Normal mode ignores copies made during editing, including queued notifications.
                    // Never clear the clipboard: it may now belong to another application.
                    _lastClipboardSequence = _readSequence();
                    _isWindowOpen = false;
                    bitmap.Dispose();
                };

                mainWindow.Show();
            }
            catch (Exception ex)
            {
                _isWindowOpen = false;
                bitmap.Dispose();
                MessageBox.Show(
                    string.Format("UIの表示に失敗しました:\n{0}", ex.Message),
                    "PowerShot", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private static Bitmap BitmapSourceToBitmap(BitmapSource source)
        {
            Bitmap bitmap = null;
            try
            {
                int width = source.PixelWidth;
                int height = source.PixelHeight;

                // Ensure Bgra32 format
                BitmapSource converted = source;
                if (source.Format != System.Windows.Media.PixelFormats.Bgra32)
                {
                    var converter = new FormatConvertedBitmap();
                    converter.BeginInit();
                    converter.Source = source;
                    converter.DestinationFormat = System.Windows.Media.PixelFormats.Bgra32;
                    converter.EndInit();
                    converted = converter;
                }

                bitmap = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                var bmpData = bitmap.LockBits(
                    new Rectangle(0, 0, width, height),
                    ImageLockMode.WriteOnly,
                    System.Drawing.Imaging.PixelFormat.Format32bppArgb);

                try
                {
                    converted.CopyPixels(Int32Rect.Empty, bmpData.Scan0, bmpData.Height * bmpData.Stride, bmpData.Stride);
                }
                finally
                {
                    bitmap.UnlockBits(bmpData);
                }
                return bitmap;
            }
            catch (Exception ex)
            {
                if (bitmap != null) bitmap.Dispose();
                Console.WriteLine("  [Error] Bitmap への変換に失敗しました: " + ex.Message);
                return null;
            }
        }

        public void Dispose()
        {
            if (_hwndSource != null)
            {
                StopListening();
                _hwndSource.RemoveHook(WndProc);
                _hwndSource.Dispose();
                _hwndSource = null;
            }
        }
    }
}

