using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Imaging;
using PowerShot.Controllers;
using Xunit;
using Color = System.Drawing.Color;

namespace PowerShot.Tests
{
    public partial class SaveWindowTests
    {
        private static void SelectTool(Window window, string name)
        {
            ((ToggleButton)window.FindName(name)).IsChecked = true;
        }

        private static void Draw(MainWindowController editor, double x, double y, double endX, double endY)
        {
            editor.Annotations.BeginDrag(new Point(x, y));
            editor.Annotations.DragTo(new Point(endX, endY));
            editor.Annotations.Commit();
        }

        private static BitmapSource Preview(Window window) =>
            (BitmapSource)((Image)window.FindName("PreviewImage")).Source;

        private static Color At(BitmapSource image, int x, int y)
        {
            var pixel = new byte[4];
            image.CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
            return Color.FromArgb(pixel[3], pixel[2], pixel[1], pixel[0]);
        }

        private static void AssertRed(Color color) =>
            Assert.True(color.A == 255 && color.R > 190 && color.G < 80 && color.B < 90, color.ToString());

        [Fact]
        public void AnnotationToolsAreExclusiveAndCanReturnToTheCropSurface()
        {
            _settings.CropEnabled = true;
            WithEditor((window, _) =>
            {
                var surface = Assert.IsType<Canvas>(window.FindName("AnnotationCanvas"));
                var crop = (Canvas)window.FindName("CropCanvas");
                var undo = Assert.IsType<Button>(window.FindName("UndoAnnotationButton"));
                Assert.False(undo.IsEnabled);
                Assert.Equal(Visibility.Collapsed, surface.Visibility);
                Assert.Equal(Visibility.Visible, crop.Visibility);

                ToggleButton previous = null;
                foreach (var name in new[] { "RedactTool", "FrameTool", "ArrowTool", "NumberTool" })
                {
                    var tool = Assert.IsType<ToggleButton>(window.FindName(name));
                    Assert.False(tool.IsChecked);
                    tool.IsChecked = true;
                    Assert.True(tool.IsChecked);
                    if (previous != null) Assert.False(previous.IsChecked);
                    Assert.Equal(Visibility.Visible, surface.Visibility);
                    Assert.Equal(crop.Width, surface.Width);
                    Assert.Equal(crop.Height, surface.Height);
                    previous = tool;
                }

                previous.IsChecked = false;
                Assert.Equal(Visibility.Collapsed, surface.Visibility);
                Assert.Equal(Visibility.Visible, crop.Visibility);
                Assert.True(crop.IsHitTestVisible);
                Assert.False(undo.IsEnabled);
            });
        }

        [Fact]
        public void RedactionsCoverEveryTouchedPixelEvenUnderLaterTextAndShapes()
        {
            _settings.OverlayEnabled = true;
            _settings.OverlayText = "Top left";
            BitmapSource bitmap = null, png = null;
            WithEditor((window, editor) =>
            {
                SelectTool(window, "RedactTool");
                Draw(editor, 101.1, 39.9, -3, -10);
                Draw(editor, 460.8, 209.7, 500, 300);
                SelectTool(window, "FrameTool");
                Draw(editor, 25, 20, 180, 64);
                SelectTool(window, "NumberTool");
                editor.Annotations.BeginDrag(new Point(55, 20));
                Copy(window);
                Assert.NotNull(bitmap);
                var pixels = Pixels(bitmap);
                Assert.Equal(pixels, Pixels(Preview(window)));
                Assert.Equal(pixels, Pixels(png));
                for (int y = 0; y < 240; y++)
                for (int x = 0; x < 480; x++)
                {
                    if ((x < 102 && y < 40) || (x >= 460 && y >= 209))
                        Assert.Equal(Color.Black.ToArgb(), BitConverter.ToInt32(pixels, 4 * (y * 480 + x)));
                }
                Assert.Equal(Color.White.ToArgb(), At(bitmap, 102, 0).ToArgb());
                Assert.Equal(Color.White.ToArgb(), At(bitmap, 459, 239).ToArgb());
                AssertRed(At(bitmap, 125, 21));
                Save(window);
                using var file = File.OpenRead(Output("SS_20261220_101112.png"));
                Assert.Equal(pixels, Pixels(BitmapFrame.Create(file)));
            }, prepare: image => image.SetPixel(1, 1, Color.FromArgb(7, 150, 70, 30)), writeClipboard: data =>
            {
                bitmap = (BitmapSource)data.GetData(DataFormats.Bitmap);
                png = BitmapFrame.Create((Stream)data.GetData("PNG", false),
                    BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            });
        }

        [Fact]
        public void MovingCropClipsAnnotationsAtOriginalCoordinatesInPreviewCopyAndSave()
        {
            _settings.CropEnabled = true;
            BitmapSource copied = null;
            WithEditor((window, editor) =>
            {
                SelectTool(window, "RedactTool");
                Draw(editor, 20, 20, 80, 60);
                SelectTool(window, "FrameTool");
                Draw(editor, 250, 170, 110, 70);
                SelectTool(window, "ArrowTool");
                Draw(editor, 220, 110, 125, 110);
                ((TextBox)window.FindName("CropWidthTextBox")).Text = "230";
                ((TextBox)window.FindName("CropHeightTextBox")).Text = "160";
                ((TextBox)window.FindName("CropXTextBox")).Text = "50";
                ((TextBox)window.FindName("CropYTextBox")).Text = "30";
                SelectTool(window, "NumberTool");
                editor.Annotations.BeginDrag(new Point(200, 145));
                Copy(window);
                AssertCrop(window, 50, 30, 230, 160);
                Assert.Equal(Color.Black.ToArgb(), At(copied, 0, 0).ToArgb());
                Assert.Equal(Color.Black.ToArgb(), At(copied, 29, 29).ToArgb());
                Assert.Equal(Color.White.ToArgb(), At(copied, 30, 29).ToArgb());
                AssertRed(At(copied, 61, 63));
                AssertRed(At(copied, 111, 80));
                AssertRed(At(copied, 85, 84)); // head points left
                Assert.Equal(Color.White.ToArgb(), At(copied, 160, 84).ToArgb());
                AssertRed(At(copied, 142, 115));
                var crop = new CroppedBitmap(Preview(window), new Int32Rect(50, 30, 230, 160));
                Assert.Equal(Pixels(crop), Pixels(copied));
                Save(window);
                using var file = File.OpenRead(Output("SS_20261220_101112.png"));
                Assert.Equal(Pixels(copied), Pixels(BitmapFrame.Create(file)));
            }, writeClipboard: data => copied = (BitmapSource)data.GetData(DataFormats.Bitmap));
        }

        [Fact]
        public void UndoRestoresPreviousPixelsAndReusesOnlyUndoneNumbers()
        {
            WithEditor((window, editor) =>
            {
                var undo = (Button)window.FindName("UndoAnnotationButton");
                var label = (TextBlock)window.FindName("NextAnnotationNumber");
                void Undo()
                {
                    Assert.True(undo.IsEnabled);
                    undo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                byte[] original = Pixels(Preview(window));
                SelectTool(window, "NumberTool");
                editor.Annotations.BeginDrag(new Point(60, 60));
                Assert.Equal("2", label.Text);
                byte[] one = Pixels(Preview(window));
                Assert.False(one.SequenceEqual(original));
                SelectTool(window, "RedactTool");
                Draw(editor, 30, 30, 90, 90);
                byte[] hidden = Pixels(Preview(window));
                SelectTool(window, "NumberTool");
                editor.Annotations.BeginDrag(new Point(120, 120));
                byte[] two = Pixels(Preview(window));
                Assert.Equal("3", label.Text);
                Undo();
                Assert.Equal("2", label.Text);
                Assert.Equal(hidden, Pixels(Preview(window)));
                editor.Annotations.BeginDrag(new Point(120, 120));
                Assert.Equal(two, Pixels(Preview(window)));
                Undo();
                Undo();
                Assert.Equal("2", label.Text);
                Assert.Equal(one, Pixels(Preview(window)));
                Undo();
                Assert.Equal("1", label.Text);
                Assert.False(undo.IsEnabled);
                Assert.Equal(original, Pixels(Preview(window)));
            });
        }

        [Fact]
        public void IncompleteDragsCanBeCancelledAndCopyCommitsTheVisibleRedaction()
        {
            BitmapSource copied = null;
            WithEditor((window, editor) =>
            {
                var original = Preview(window);
                var canvas = (Canvas)window.FindName("AnnotationCanvas");
                var undo = (Button)window.FindName("UndoAnnotationButton");
                foreach (string tool in new[] { "FrameTool", "ArrowTool", "RedactTool" })
                {
                    SelectTool(window, tool);
                    Draw(editor, 20.5, 70.1, 20.5, 70.1);
                    editor.Annotations.BeginDrag(new Point(12, 14));
                    editor.Annotations.DragTo(new Point(75, 80));
                    Assert.Same(original, Preview(window));
                    Assert.NotEmpty(canvas.Children);
                    Assert.True(editor.Annotations.CancelDrag());
                    Assert.Empty(canvas.Children);
                    Assert.False(undo.IsEnabled);
                }
                editor.Annotations.BeginDrag(new Point(20, 30));
                editor.Annotations.DragTo(new Point(60, 70));
                Copy(window);
                Assert.Empty(canvas.Children);
                Assert.True(undo.IsEnabled);
                Assert.Equal(Color.Black.ToArgb(), At(copied, 21, 32).ToArgb());
                Assert.Equal(Pixels(copied), Pixels(Preview(window)));
            }, writeClipboard: data => copied = (BitmapSource)data.GetData(DataFormats.Bitmap));
        }
    }
}
