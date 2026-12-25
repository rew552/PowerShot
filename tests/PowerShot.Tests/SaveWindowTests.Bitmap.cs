using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;
using PowerShot.Controllers;
using PowerShot.Utils;
using Xunit;

namespace PowerShot.Tests
{
    public partial class SaveWindowTests
    {
        [Fact]
        public void PreviewRespectsBottomUpRowsAndIsIndependentOfTheInputBuffer()
        {
            WpfTest.Run(() =>
            {
                // A bottom-up DIB starts at the last row in memory. Extra guard rows
                // let the test detect a positive step without reading outside the buffer.
                const int stride = 12;
                var buffer = Marshal.AllocHGlobal(5 * stride);
                BitmapSource preview;
                try
                {
                    for (int offset = 0; offset < 5 * stride; offset += 4)
                        Marshal.WriteInt32(buffer, offset, Color.Purple.ToArgb());
                    using var image = new Bitmap(2, 3, -stride, PixelFormat.Format32bppArgb,
                        IntPtr.Add(buffer, 2 * stride));
                    image.SetPixel(0, 0, Color.Red);
                    image.SetPixel(0, 1, Color.Green);
                    image.SetPixel(0, 2, Color.Blue);
                    var window = XamlLoader.LoadWindow(AppContext.BaseDirectory, "MainWindow");
                    try
                    {
                        new MainWindowController(window, image, _root.FullName, _settings, _session, CapturedAt);
                        preview = Preview(window);
                        image.SetPixel(0, 0, Color.Black);
                    }
                    finally { window.Close(); }
                }
                finally { Marshal.FreeHGlobal(buffer); }

                Assert.True(preview.IsFrozen);
                Assert.Equal(Color.Red.ToArgb(), At(preview, 0, 0).ToArgb());
                Assert.Equal(Color.Green.ToArgb(), At(preview, 0, 1).ToArgb());
                Assert.Equal(Color.Blue.ToArgb(), At(preview, 0, 2).ToArgb());
            });
        }
    }
}
