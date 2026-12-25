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
                foreach (var name in new[] { "SelectTool", "RedactTool", "FrameTool", "ArrowTool", "NumberTool" })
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
        public void AnnotationSurfaceMatchesTheImageAndLeavesTheButtonsVisibleWhenResized()
        {
            _settings.CropEnabled = true;
            WithEditor((window, _) =>
            {
                SelectTool(window, "FrameTool");
                var content = (FrameworkElement)window.Content;
                Rect Bounds(string name)
                {
                    var control = (FrameworkElement)window.FindName(name);
                    return control.TransformToAncestor(content).TransformBounds(new Rect(control.RenderSize));
                }
                foreach (var size in new[] { new Size(window.MinWidth, window.MinHeight), new Size(1100, 650) })
                {
                    content.Measure(size);
                    content.Arrange(new Rect(size));
                    content.UpdateLayout();
                    Rect image = Bounds("PreviewImage");
                    Assert.True(image.Width > 0 && image.Height > 0);
                    Assert.Equal(image, Bounds("AnnotationCanvas"));
                    Assert.Equal(image, Bounds("CropCanvas"));
                    Rect toolbar = Bounds("AnnotationToolbar");
                    Assert.True(toolbar.Bottom <= image.Top && toolbar.Right <= Bounds("EditorTabs").Left);
                    double left = toolbar.Left;
                    foreach (var name in new[] { "SelectTool", "RedactTool", "FrameTool", "ArrowTool", "NumberTool", "UndoAnnotationButton", "RedoAnnotationButton" })
                    {
                        Rect area = Bounds(name);
                        Assert.True(area.Width > 0 && area.Height > 0 && area.Left >= left && toolbar.Contains(area));
                        left = area.Right;
                    }
                }
            }, 1440, 2560);
        }

        [Theory]
        [InlineData("png")]
        [InlineData("jpg")]
        public void RedactedFilesDoNotDependOnTheHiddenPixels(string format)
        {
            _session.LastFormat = format;
            byte[] SaveOver(Color secret, string prefix)
            {
                WithEditor((window, editor) =>
                {
                    Assert.False(((Button)window.FindName("UndoAnnotationButton")).IsEnabled);
                    Assert.Equal("1", ((TextBlock)window.FindName("NextAnnotationNumber")).Text);
                    Assert.Equal(secret.ToArgb(), At(Preview(window), 51, 52).ToArgb());
                    ((TextBox)window.FindName("PrefixTextBox")).Text = prefix;
                    SelectTool(window, "NumberTool");
                    editor.Annotations.BeginDrag(new Point(160, 65));
                    SelectTool(window, "RedactTool");
                    editor.Annotations.BeginDrag(new Point(17, 19));
                    editor.Annotations.DragTo(new Point(104, 85));
                    Save(window);
                    Assert.True(editor.Saved);
                }, 200, 100, image =>
                {
                    using var graphics = System.Drawing.Graphics.FromImage(image);
                    using var brush = new System.Drawing.SolidBrush(secret);
                    graphics.FillRectangle(brush, 17, 19, 87, 66);
                });
                string name = Output(prefix + "_001." + format);
                using var saved = new System.Drawing.Bitmap(name);
                var center = saved.GetPixel(51, 52);
                Assert.True(center.A == 255 && center.R < 3 && center.G < 3 && center.B < 3);
                return File.ReadAllBytes(name);
            }

            Assert.Equal(SaveOver(Color.Red, "first"), SaveOver(Color.Lime, "second"));
        }

        [Fact]
        public void AnnotationEditsSurviveCropResetAndNeverChangeTheNextCapture()
        {
            WithEditor((window, editor) =>
            {
                SelectTool(window, "RedactTool");
                Draw(editor, 1, 8, 60, 50);
                ((CheckBox)window.FindName("CropEnableCheckBox")).IsChecked = true;
                var surface = (Canvas)window.FindName("AnnotationCanvas");
                Assert.Equal(Visibility.Collapsed, surface.Visibility);
                ((TextBox)window.FindName("CropXTextBox")).Text = "100";
                SelectTool(window, "NumberTool");
                for (int i = 0; i < 10; i++)
                    editor.Annotations.BeginDrag(new Point(120 + i * 35, 30));
                ((Button)window.FindName("ResetCropButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(Visibility.Collapsed, surface.Visibility);
                AssertCrop(window, 0, 0, 480, 240);
                Assert.Equal(Color.Black.ToArgb(), At(Preview(window), 10, 10).ToArgb());
                Assert.Equal("11", ((TextBlock)window.FindName("NextAnnotationNumber")).Text);
                var first = Pixels(new CroppedBitmap(Preview(window), new Int32Rect(107, 17, 27, 27)));
                var tenth = Pixels(new CroppedBitmap(Preview(window), new Int32Rect(422, 17, 27, 27)));
                Assert.False(first.SequenceEqual(tenth));
                AssertRed(At(Preview(window), 435, 20));
            });
            WithEditor((window, _) =>
            {
                Assert.Equal("1", ((TextBlock)window.FindName("NextAnnotationNumber")).Text);
                Assert.False(((Button)window.FindName("UndoAnnotationButton")).IsEnabled);
                Assert.True(Pixels(Preview(window)).All(value => value == 255));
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
        public void AnnotationFramesLeaveSmallTargetsVisibleOnWideCaptures()
        {
            WithEditor((window, editor) =>
            {
                SelectTool(window, "FrameTool");
                Draw(editor, 960, 40, 1200, 60);
                Draw(editor, 15, 90, 12, 10);
                AssertRed(At(Preview(window), 1050, 40));
                Assert.Equal(Color.White.ToArgb(), At(Preview(window), 1050, 50).ToArgb());
                AssertRed(At(Preview(window), 12, 50));
                Assert.Equal(Color.White.ToArgb(), At(Preview(window), 13, 50).ToArgb());
            }, 3840, 100);
        }

        [Fact]
        public void AnnotationCropThroughFrameArrowAndBadgeMatchesTheSamePreviewPixels()
        {
            _settings.CropEnabled = true;
            _settings.CropX = 83;
            _settings.CropY = 41;
            _settings.CropWidth = 241;
            _settings.CropHeight = 146;
            BitmapSource copy = null;
            WithEditor((window, editor) =>
            {
                SelectTool(window, "FrameTool");
                Draw(editor, 40, 22, 118, 104);
                SelectTool(window, "ArrowTool");
                Draw(editor, 163.3, 20.6, 163.3, 163.1);
                Draw(editor, 125.8, 224.6, 350.7, 60.5);
                SelectTool(window, "NumberTool");
                editor.Annotations.BeginDrag(new Point(321, 185));
                Copy(window);
                AssertRed(At(copy, 80, 2));
                AssertRed(At(copy, 33, 41));
                var cropped = new CroppedBitmap(Preview(window), new Int32Rect(83, 41, 241, 146));
                Assert.Equal(Pixels(cropped), Pixels(copy));
            }, writeClipboard: data => copy = (BitmapSource)data.GetData(DataFormats.Bitmap));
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
        public void RedactionAndUndoClearOldCopyFeedbackWithoutChangingTheClipboard()
        {
            int writes = 0;
            BitmapSource copied = null;
            WithEditor((window, editor) =>
            {
                var button = (Button)window.FindName("CopyButton");
                object label = button.Content;
                Copy(window);
                Assert.NotEqual(label, button.Content);
                SelectTool(window, "RedactTool");
                Draw(editor, 0, 0, 80, 40);
                Assert.Equal(label, button.Content);
                Assert.Equal(1, writes);
                Assert.Equal(Color.White.ToArgb(), At(copied, 10, 10).ToArgb());
                Copy(window);
                Assert.NotEqual(label, button.Content);
                editor.Annotations.Undo();
                Assert.Equal(label, button.Content);
                Assert.Equal(2, writes);
                Assert.Equal(Color.Black.ToArgb(), At(copied, 10, 10).ToArgb());
                Assert.Equal(Color.White.ToArgb(), At(Preview(window), 10, 10).ToArgb());
            }, writeClipboard: data =>
            {
                writes++;
                copied = (BitmapSource)data.GetData(DataFormats.Bitmap);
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
