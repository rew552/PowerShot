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
        private readonly Action<Window, Bitmap, DateTime, SavedImageSource> _openWindow;
        private readonly AppSettings _settings;
        private readonly string _scriptPath;

        private uint _lastClipboardSequence;
        private bool _isWindowOpen;
        private bool _choosingImage;

        internal bool IsPaused { get; private set; }
        internal bool IsEditing { get { return _isWindowOpen || _choosingImage; } }

        public ClipboardWatcher(string scriptPath, AppSettings settings, SessionState session)
            : this(scriptPath, settings, session, NativeMethods.GetClipboardSequenceNumber)
        {
        }

        internal ClipboardWatcher(string scriptPath, AppSettings settings, SessionState session,
            Func<uint> readSequence, Action<Window, Bitmap, DateTime, SavedImageSource> openWindow = null)
        {
            _scriptPath = scriptPath;
            _settings = settings;
            _readSequence = readSequence;
            _openWindow = openWindow ?? ((window, bitmap, capturedAt, source) =>
            {
                new MainWindowController(window, bitmap, scriptPath, settings, session, capturedAt, null, source);
                window.Show();
            });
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
            try
            {
                if (msg == NativeMethods.WM_CLIPBOARDUPDATE)
                {
                    handled = true;
                    ProcessClipboard();
                }
                else if (msg == NativeMethods.WM_HOTKEY && wParam.ToInt32() == MonitorCaptureHotkeyId)
                {
                    handled = true;
                    CaptureActiveMonitor(CopyActiveMonitor);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("画像を開けませんでした。\n" + ex.Message,
                    "PowerShot", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            return IntPtr.Zero;
        }

        // A file picker pumps messages too. Reserve the editor before showing it, even while paused.
        internal void OpenSavedImage(Func<string, string> chooseImage)
        {
            if (IsEditing) return;
            _choosingImage = true;
            try
            {
                string folder = SettingsManager.ResolveSaveFolder(_scriptPath, _settings.SaveFolder);
                string path = chooseImage(folder);
                if (string.IsNullOrEmpty(path)) return;
                SavedImageSource source;
                Bitmap bitmap = ReadSavedImage(Path.GetFullPath(path), folder, out source);
                ShowMainWindow(bitmap, DateTime.Now, source);
            }
            finally
            {
                _choosingImage = false;
                if (!_isWindowOpen) _lastClipboardSequence = _readSequence();
            }
        }

        private static Bitmap ReadSavedImage(string path, string folder, out SavedImageSource source)
        {
            string extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension != ".png" && extension != ".jpg" && extension != ".jpeg")
                throw new NotSupportedException("PNG または JPEG の画像を選んでください。");

            // Decode only the requested format and copy its pixels into an editable 32-bit bitmap.
            // Indexed PNGs cannot be drawn on directly. Never keep the input stream in the editor.
            using (var stream = File.OpenRead(path))
            {
                source = new SavedImageSource(stream, folder);
                try
                {
                    const BitmapCreateOptions options = BitmapCreateOptions.PreservePixelFormat;
                    BitmapDecoder decoder;
                    if (extension == ".png")
                        decoder = new PngBitmapDecoder(stream, options, BitmapCacheOption.OnLoad);
                    else
                        decoder = new JpegBitmapDecoder(stream, options, BitmapCacheOption.OnLoad);
                    return BitmapSourceToBitmap(decoder.Frames[0]);
                }
                catch (Exception ex)
                {
                    if (!(ex is FileFormatException || ex is NotSupportedException ||
                        ex is System.Runtime.InteropServices.COMException)) throw;
                    throw new InvalidDataException("PNG・JPEG の形式と拡張子が合っているか、ファイルが破損していないか確認してください。", ex);
                }
            }
        }

        internal void CaptureActiveMonitor(Func<Bitmap> capture)
        {
            if (IsPaused || IsEditing) return;
            DateTime capturedAt = DateTime.Now;
            ShowMainWindow(capture(), capturedAt);
        }

        private static Bitmap CopyActiveMonitor()
        {
            var cursor = System.Windows.Forms.Cursor.Position;
            var bounds = System.Windows.Forms.Screen.FromPoint(cursor).Bounds;
            // Screen pixels are opaque. The high byte from CopyFromScreen is not an alpha channel.
            var bitmap = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppRgb);
            try
            {
                using (var g = Graphics.FromImage(bitmap))
                    g.CopyFromScreen(bounds.X, bounds.Y, 0, 0, bounds.Size, CopyPixelOperation.SourceCopy);
                return bitmap;
            }
            catch
            {
                bitmap.Dispose();
                throw;
            }
        }

        private void ProcessClipboard()
        {
            DateTime capturedAt = DateTime.Now;
            Bitmap bitmap;
            try
            {
                var bitmapSource = ReadNewImage(_readSequence(), Clipboard.GetDataObject);
                if (bitmapSource == null) return;
                bitmap = BitmapSourceToBitmap(bitmapSource);
            }
            catch (Exception ex)
            {
                Console.WriteLine("  [Error] クリップボード処理中にエラーが発生しました: " + ex.Message);
                return;
            }

            ShowMainWindow(bitmap, capturedAt);
        }

        internal BitmapSource ReadNewImage(uint sequence, Func<IDataObject> getData)
        {
            // Re-copying the same pixels is a new action. Ignore only repeated notifications.
            if (IsPaused || IsEditing || (sequence != 0 && sequence == _lastClipboardSequence)) return null;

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

        // All sources transfer ownership here. The editor still needs the original after Show returns.
        private void ShowMainWindow(Bitmap bitmap, DateTime capturedAt, SavedImageSource source = null)
        {
            _isWindowOpen = true;
            Window window = null;
            try
            {
                window = XamlLoader.LoadWindow(_scriptPath, "MainWindow");
                if (window == null)
                    throw new FileNotFoundException("MainWindow.xaml が見つかりません。");

                window.Closed += (s, e) =>
                {
                    // Ignore queued notifications for copies made during editing, including our own.
                    try { _lastClipboardSequence = _readSequence(); }
                    finally
                    {
                        _isWindowOpen = false;
                        bitmap.Dispose();
                    }
                };
                _openWindow(window, bitmap, capturedAt, source);
            }
            catch
            {
                try
                {
                    // Release any directory watcher or timers created before the display failed.
                    if (window != null && _isWindowOpen) window.Close();
                }
                finally
                {
                    if (_isWindowOpen)
                    {
                        _isWindowOpen = false;
                        bitmap.Dispose();
                    }
                }
                throw;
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
            catch
            {
                if (bitmap != null) bitmap.Dispose();
                throw;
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

