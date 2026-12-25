using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media.Imaging;
using PixelFormats = System.Windows.Media.PixelFormats;

namespace PowerShot.Utils
{
    // WPF and GDI+ use the same byte order for straight-alpha BGRA pixels.
    // Both conversions return independent images. No lock survives the call.
    internal static class BitmapInterop
    {
        internal static BitmapSource ToSource(Bitmap bitmap)
        {
            var bounds = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
            var data = bitmap.LockBits(bounds, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                BitmapSource source;
                if (data.Stride > 0)
                {
                    // WPF copies the locked pixels directly. Avoid another managed image-sized buffer.
                    source = BitmapSource.Create(data.Width, data.Height, 96, 96, PixelFormats.Bgra32,
                        null, data.Scan0, checked(data.Stride * data.Height), data.Stride);
                }
                else
                {
                    // Scan0 is the first logical row, not the lowest address, for a bottom-up DIB.
                    int rowSize = checked(data.Width * 4);
                    byte[] rows = new byte[checked(rowSize * data.Height)];
                    for (int y = 0; y < data.Height; y++)
                        Marshal.Copy(IntPtr.Add(data.Scan0, checked(y * data.Stride)), rows, y * rowSize, rowSize);
                    source = BitmapSource.Create(data.Width, data.Height, 96, 96, PixelFormats.Bgra32,
                        null, rows, rowSize);
                }
                source.Freeze();
                return source;
            }
            finally { bitmap.UnlockBits(data); }
        }

        internal static Bitmap ToBitmap(BitmapSource source)
        {
            if (source.Format != PixelFormats.Bgra32)
                source = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);

            var bounds = new Rectangle(0, 0, source.PixelWidth, source.PixelHeight);
            var bitmap = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
            try
            {
                var data = bitmap.LockBits(bounds, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                try
                {
                    source.CopyPixels(Int32Rect.Empty, data.Scan0, checked(data.Height * data.Stride), data.Stride);
                }
                finally { bitmap.UnlockBits(data); }
                return bitmap;
            }
            catch
            {
                bitmap.Dispose();
                throw;
            }
        }
    }
}
