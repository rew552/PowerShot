using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using PowerShot.Models;
using Xunit;
using Color = System.Drawing.Color;
using Rectangle = System.Drawing.Rectangle;

namespace PowerShot.Tests
{
    public partial class SaveWindowTests
    {
        private static Button HistoryButton(Window window, bool redo = false) =>
            Assert.IsType<Button>(window.FindName(redo ? "RedoAnnotationButton" : "UndoAnnotationButton"));

        private static void StepHistory(Window window, bool redo = false)
        {
            var button = HistoryButton(window, redo);
            Assert.True(button.IsEnabled);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        [Fact]
        public void AnnotationHistoryRestoresExactPixelsNumbersAndOrder()
        {
            WithEditor((window, editor) =>
            {
                var label = (TextBlock)window.FindName("NextAnnotationNumber");
                Assert.False(HistoryButton(window, true).IsEnabled);
                var original = Pixels(Preview(window));
                SelectTool(window, "NumberTool");
                editor.Annotations.BeginDrag(new Point(50, 50));
                var first = Pixels(Preview(window));
                SelectTool(window, "RedactTool");
                Draw(editor, 25, 30, 75, 70);
                SelectTool(window, "NumberTool");
                editor.Annotations.BeginDrag(new Point(120, 90));
                var last = Pixels(Preview(window));
                StepHistory(window);
                StepHistory(window);
                Assert.Equal(first, Pixels(Preview(window)));
                StepHistory(window);
                Assert.False(HistoryButton(window).IsEnabled);
                Assert.Equal("1", label.Text);
                Assert.Equal(original, Pixels(Preview(window)));
                StepHistory(window, true);
                Assert.Equal(first, Pixels(Preview(window)));
                Assert.Equal("2", label.Text);
                StepHistory(window, true);
                Assert.Equal(Color.Black.ToArgb(), At(Preview(window), 50, 50).ToArgb());
                StepHistory(window, true);
                Assert.False(HistoryButton(window, true).IsEnabled);
                Assert.Equal(last, Pixels(Preview(window)));
                Assert.Equal("3", label.Text);
                Assert.Equal(new[] { 1, 0, 2 }, editor.Annotations.Items.Select(a => a.Number));
            });
            WithEditor((window, _) =>
            {
                Assert.False(HistoryButton(window).IsEnabled);
                Assert.False(HistoryButton(window, true).IsEnabled);
            });
        }

        [Fact]
        public void AnnotationHistoryKeepsRedoUntilAnActualNewEdit()
        {
            WithEditor((window, editor) =>
            {
                SelectTool(window, "NumberTool");
                editor.Annotations.BeginDrag(new Point(40, 40));
                StepHistory(window);
                SelectTool(window, "ArrowTool");
                Draw(editor, 20, 20, 20, 20);
                editor.Annotations.BeginDrag(new Point(8, 9));
                editor.Annotations.DragTo(new Point(250, 100));
                Assert.True(editor.Annotations.CancelDrag());
                Assert.True(HistoryButton(window, true).IsEnabled);
                StepHistory(window, true);
                StepHistory(window);
                SelectTool(window, "NumberTool");
                editor.Annotations.BeginDrag(new Point(140, 80));
                Assert.False(HistoryButton(window, true).IsEnabled);
                Assert.Equal(1, Assert.Single(editor.Annotations.Items).Number);
                Assert.Equal(Color.White.ToArgb(), At(Preview(window), 40, 32).ToArgb());
                AssertRed(At(Preview(window), 140, 71));
            });
        }

        [Fact]
        public void AnnotationSelectionMovesAnEarlierNumberWithoutChangingItsValueOrLayer()
        {
            WithEditor((window, editor) =>
            {
                SelectTool(window, "NumberTool");
                editor.Annotations.BeginDrag(new Point(50, 50));
                editor.Annotations.BeginDrag(new Point(300, 60));
                var second = editor.Annotations.Items[1];
                var original = Pixels(Preview(window));
                SelectTool(window, "SelectTool");
                Draw(editor, 53, 55, 133, 135);
                var items = editor.Annotations.Items;
                Assert.Equal(2, items.Count);
                Assert.Same(second, items[1]);
                Assert.Equal(1, items[0].Number);
                Assert.Equal(new Rectangle(117, 117, 27, 27), items[0].Bounds);
                Assert.Equal("3", ((TextBlock)window.FindName("NextAnnotationNumber")).Text);
                AssertRed(At(Preview(window), 130, 121));
                Assert.Equal(Color.White.ToArgb(), At(Preview(window), 50, 41).ToArgb());
                var moved = Pixels(Preview(window));
                StepHistory(window);
                Assert.Equal(original, Pixels(Preview(window)));
                StepHistory(window, true);
                Assert.Equal(moved, Pixels(Preview(window)));
                Draw(editor, 130, 130, 500, -60);
                Assert.Equal(new Rectangle(453, 0, 27, 27), items[0].Bounds);
                Assert.Same(second, items[1]);
            });
        }

        [Theory]
        [InlineData("FrameTool")]
        [InlineData("RedactTool")]
        public void AnnotationSelectionMovesBoxesIntactAndAdjustsOppositeCorners(string tool)
        {
            WithEditor((window, editor) =>
            {
                SelectTool(window, tool);
                Draw(editor, 160, 110, 60, 40);
                var initial = Pixels(Preview(window));
                SelectTool(window, "SelectTool");
                Draw(editor, 61, 74, 21, 104);
                var items = editor.Annotations.Items;
                Assert.Equal(new Rectangle(20, 70, 100, 70), Assert.Single(items).Bounds);
                Draw(editor, 120, 140, 215.3, 179.9);
                Assert.Equal(new Rectangle(20, 70, 196, 110), items[0].Bounds);
                Draw(editor, 20, 70, -13, 52.8);
                Assert.Equal(new Rectangle(0, 52, 216, 128), items[0].Bounds);
                Draw(editor, 110, 53, 500, -100);
                Assert.Equal(new Rectangle(264, 0, 216, 128), items[0].Bounds);
                for (int i = 0; i < 4; i++) StepHistory(window);
                Assert.Equal(initial, Pixels(Preview(window)));
                for (int i = 0; i < 4; i++) StepHistory(window, true);
                Assert.Equal(new Rectangle(264, 0, 216, 128), items[0].Bounds);
                Assert.Equal(Color.White.ToArgb(), At(Preview(window), 61, 74).ToArgb());
                var expected = tool == "RedactTool" ? Color.Black : Color.White;
                Assert.Equal(expected.ToArgb(), At(Preview(window), 300, 60).ToArgb());
            });
        }

        [Fact]
        public void AnnotationSelectionAdjustsBothEndsAndMovesAnArrowLeavingLaterMarksInPlace()
        {
            WithEditor((window, editor) =>
            {
                SelectTool(window, "ArrowTool");
                Draw(editor, 40, 40, 220, 40);
                SelectTool(window, "NumberTool");
                editor.Annotations.BeginDrag(new Point(300, 100));
                var items = editor.Annotations.Items;
                var later = items[1];
                var initial = Pixels(Preview(window));
                SelectTool(window, "SelectTool");
                Draw(editor, 220, 40, 220, 160);
                Assert.Equal(new System.Drawing.PointF(220, 160), items[0].Arrow[3]);
                AssertRed(At(Preview(window), 130, 100));
                Draw(editor, 40, 40, 40, 160);
                AssertRed(At(Preview(window), 130, 160));
                Assert.Equal(Color.White.ToArgb(), At(Preview(window), 130, 100).ToArgb());
                Draw(editor, 130, 160, 1000, 130);
                Assert.Equal(new System.Drawing.PointF(480, 130), items[0].Arrow[3]);
                AssertRed(At(Preview(window), 303, 130));
                Assert.Same(later, items[1]);
                var moved = Pixels(Preview(window));
                for (int i = 0; i < 3; i++) StepHistory(window);
                Assert.Equal(initial, Pixels(Preview(window)));
                for (int i = 0; i < 3; i++) StepHistory(window, true);
                Assert.Equal(moved, Pixels(Preview(window)));
                Assert.Same(later, items[1]);
            });
        }

        [Fact]
        public void AnnotationHistoryShortcutsRespectTextEditingAndIgnoreKeyRepeat()
        {
            WithEditor((window, editor) =>
            {
                var marks = editor.Annotations;
                var canvas = (Canvas)window.FindName("AnnotationCanvas");
                SelectTool(window, "FrameTool");
                Draw(editor, 20, 50, 80, 190);
                foreach (string name in new[] { "PrefixTextBox", "SequenceTextBox", "OverlayTextBox", "CropXTextBox" })
                {
                    var field = Assert.IsType<TextBox>(window.FindName(name));
                    Assert.False(marks.TryHistoryShortcut(Key.Z, ModifierKeys.Control, field, false));
                    Assert.False(marks.TryHistoryShortcut(Key.Y, ModifierKeys.Control, field, false));
                    Assert.Single(marks.Items);
                }
                Assert.False(marks.TryHistoryShortcut(Key.Z, ModifierKeys.None, canvas, false));
                Assert.True(marks.TryHistoryShortcut(Key.Z, ModifierKeys.Control, canvas, true));
                Assert.Single(marks.Items);
                Assert.True(marks.TryHistoryShortcut(Key.Z, ModifierKeys.Control, canvas, false));
                Assert.Empty(marks.Items);
                Assert.False(marks.TryHistoryShortcut(Key.Y, ModifierKeys.Control | ModifierKeys.Shift, canvas, false));
                Assert.True(marks.TryHistoryShortcut(Key.Y, ModifierKeys.Control, canvas, true));
                Assert.Empty(marks.Items);
                Assert.True(marks.TryHistoryShortcut(Key.Y, ModifierKeys.Control, canvas, false));
                Assert.Single(marks.Items);
                AssertRed(At(Preview(window), 21, 70));
            });
        }

        [Fact]
        public void AnnotationSelectionClickBlankSpaceCancellationAndLostCapturePreserveRedo()
        {
            WithEditor((window, editor) =>
            {
                var surface = (Canvas)window.FindName("AnnotationCanvas");
                var marks = editor.Annotations;
                SelectTool(window, "RedactTool");
                Draw(editor, 40, 40, 120, 120);
                var original = Pixels(Preview(window));
                SelectTool(window, "NumberTool");
                marks.BeginDrag(new Point(180, 85));
                StepHistory(window);
                SelectTool(window, "SelectTool");
                Draw(editor, 72, 70, 72, 70);
                Assert.NotEmpty(surface.Children);
                Assert.Equal(original, Pixels(Preview(window)));
                Draw(editor, 220, 35, 90, 70);
                Assert.Empty(surface.Children);
                marks.BeginDrag(new Point(70, 70));
                marks.DragTo(new Point(178, 80));
                var background = Preview(window);
                Assert.Equal(Color.White.ToArgb(), At(background, 50, 50).ToArgb());
                for (int i = 0; i < 80; i++) marks.DragTo(new Point(185 + i, 90));
                Assert.Same(background, Preview(window));
                Assert.Equal(new Rectangle(40, 40, 80, 80), Assert.Single(marks.Items).Bounds);
                Assert.True(marks.CancelDrag());
                Assert.Equal(original, Pixels(Preview(window)));

                marks.BeginDrag(new Point(40, 40));
                marks.DragTo(new Point(5, 10));
                surface.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.LostMouseCaptureEvent });
                Assert.False(marks.CancelDrag());
                Assert.Equal(original, Pixels(Preview(window)));
                marks.BeginDrag(new Point(90, 80));
                marks.DragTo(new Point(250, 160));
                marks.DragTo(new Point(90, 80));
                marks.Commit();
                Assert.Equal(original, Pixels(Preview(window)));
                Assert.True(HistoryButton(window, true).IsEnabled);
                StepHistory(window, true);
                Assert.Equal(2, marks.Items.Count);
                Assert.Empty(surface.Children);
                StepHistory(window);
                Draw(editor, 90, 80, 120, 80);
                Assert.False(HistoryButton(window, true).IsEnabled);
                StepHistory(window);
                Assert.Equal(original, Pixels(Preview(window)));
                StepHistory(window);
                Assert.Empty(marks.Items);
            });
        }

        [Fact]
        public void AnnotationSelectionChoosesVisibleMarksAndKeepsBlackAboveAllOtherInk()
        {
            WithEditor((window, editor) =>
            {
                var items = editor.Annotations.Items;
                SelectTool(window, "RedactTool");
                Draw(editor, 100, 40, 200, 100);
                SelectTool(window, "NumberTool");
                editor.Annotations.BeginDrag(new Point(150, 70));
                SelectTool(window, "FrameTool");
                Draw(editor, 25, 15, 290, 185);
                var frame = items[2];
                SelectTool(window, "SelectTool");
                Draw(editor, 150, 70, 350, 70);
                Assert.Equal(new Rectangle(300, 40, 100, 60), items[0].Bounds);
                AssertRed(At(Preview(window), 150, 61));
                Draw(editor, 150, 70, 185, 130);
                Assert.Equal(new Rectangle(172, 117, 27, 27), items[1].Bounds);
                Assert.Same(frame, items[2]);
                Draw(editor, 185, 130, 350, 70);
                Assert.Equal(Color.Black.ToArgb(), At(Preview(window), 350, 61).ToArgb());
                StepHistory(window);
                StepHistory(window);
                StepHistory(window);
                Assert.Equal(Color.Black.ToArgb(), At(Preview(window), 150, 61).ToArgb());
                Assert.Same(frame, items[2]);
            });
        }

        [Fact]
        public void AnnotationSelectionCopyCommitsMovementAndSaveExcludesGuidesInsideCrop()
        {
            _settings.CropEnabled = true;
            _settings.CropX = 70;
            _settings.CropY = 30;
            _settings.CropWidth = 240;
            _settings.CropHeight = 170;
            BitmapSource copied = null;
            WithEditor((window, editor) =>
            {
                var copy = (Button)window.FindName("CopyButton");
                var label = copy.Content;
                SelectTool(window, "FrameTool");
                Draw(editor, 80, 40, 170, 110);
                SelectTool(window, "RedactTool");
                Draw(editor, 20, 30, 60, 50);
                SelectTool(window, "SelectTool");
                editor.Annotations.BeginDrag(new Point(40, 40));
                editor.Annotations.DragTo(new Point(120, 70));
                Copy(window);
                Assert.NotEqual(label, copy.Content);
                Assert.False(editor.Annotations.CancelDrag());
                Assert.NotEmpty(((Canvas)window.FindName("AnnotationCanvas")).Children);
                Assert.Equal(Color.Black.ToArgb(), At(copied, 40, 40).ToArgb());
                AssertRed(At(copied, 11, 40));
                var crop = new Int32Rect(70, 30, 240, 170);
                Assert.Equal(Pixels(new CroppedBitmap(Preview(window), crop)), Pixels(copied));
                StepHistory(window);
                Assert.Equal(label, copy.Content);
                Assert.Equal(Color.White.ToArgb(), At(Preview(window), 110, 70).ToArgb());
                StepHistory(window, true);
                Assert.Equal(Pixels(new CroppedBitmap(Preview(window), crop)), Pixels(copied));
                editor.Annotations.BeginDrag(new Point(140, 80));
                editor.Annotations.DragTo(new Point(190.1, 103.2));
                Save(window);
                Assert.True(editor.Saved);
                using var file = File.OpenRead(Output("SS_20261220_101112.png"));
                var saved = BitmapFrame.Create(file);
                Assert.Equal(Color.Black.ToArgb(), At(saved, 120, 73).ToArgb());
                Assert.Equal(Color.White.ToArgb(), At(saved, 121, 74).ToArgb());
                Assert.Equal(Pixels(new CroppedBitmap(Preview(window), crop)), Pixels(saved));
                Assert.Equal(Color.White.ToArgb(), At(copied, 120, 73).ToArgb());
            }, writeClipboard: data => copied = (BitmapSource)data.GetData(DataFormats.Bitmap));
        }

        [Fact]
        public void AnnotationSelectionPrefersTheVisibleArrowToANearbyRedaction()
        {
            WithEditor((window, editor) =>
            {
                SelectTool(window, "ArrowTool");
                Draw(editor, 144, 70, 250, 70);
                SelectTool(window, "RedactTool");
                Draw(editor, 40, 40, 140, 100);
                var mask = editor.Annotations.Items[1];
                SelectTool(window, "SelectTool");
                Draw(editor, 144, 70, 180, 145);
                Assert.Same(mask, editor.Annotations.Items[1]);
                Assert.Equal(Color.Black.ToArgb(), At(Preview(window), 45, 45).ToArgb());
                AssertRed(At(Preview(window), 215, 107));
            });
        }

        [Theory]
        [InlineData("png")]
        [InlineData("jpg")]
        public void AnnotationEditedRedactionHidesTheSamePixelsAfterUndoRedoAndSave(string format)
        {
            _session.LastFormat = format;
            byte[] SaveWithSecret(Color color, string name)
            {
                WithEditor((window, editor) =>
                {
                    ((TextBox)window.FindName("PrefixTextBox")).Text = name;
                    SelectTool(window, "RedactTool");
                    Draw(editor, 10, 40, 80, 90);
                    SelectTool(window, "SelectTool");
                    Draw(editor, 40, 65, 170, 105);
                    Draw(editor, 210, 80, 239.2, 65.7);
                    Draw(editor, 140, 130, 123.4, 144.2);
                    Assert.Equal(Rectangle.FromLTRB(123, 65, 240, 145), Assert.Single(editor.Annotations.Items).Bounds);
                    StepHistory(window);
                    StepHistory(window, true);
                    SelectTool(window, "NumberTool");
                    editor.Annotations.BeginDrag(new Point(180, 105));
                    SelectTool(window, "ArrowTool");
                    Draw(editor, 60, 105, 280, 105);
                    Save(window);
                    Assert.True(editor.Saved);
                }, 320, 180, image =>
                {
                    using var g = System.Drawing.Graphics.FromImage(image);
                    using var brush = new System.Drawing.SolidBrush(color);
                    g.FillRectangle(brush, 123, 65, 117, 80);
                });
                string path = Output(name + "_001." + format);
                using var saved = new System.Drawing.Bitmap(path);
                Assert.Equal(Color.Black.ToArgb(), saved.GetPixel(180, 105).ToArgb());
                return File.ReadAllBytes(path);
            }
            Assert.Equal(SaveWithSecret(Color.Lime, "first"), SaveWithSecret(Color.Blue, "second"));
        }

        [Fact]
        public void AnnotationSelectionClampsSmallResizesAndDoesNotCollapseAnArrow()
        {
            WithEditor((window, editor) =>
            {
                SelectTool(window, "RedactTool");
                Draw(editor, 20, 20, 150, 80);
                SelectTool(window, "ArrowTool");
                Draw(editor, 180, 150, 300, 150);
                var items = editor.Annotations.Items;
                var arrow = items[1];
                SelectTool(window, "SelectTool");
                Draw(editor, 180, 150, 300, 150);
                Assert.Same(arrow, items[1]);
                Draw(editor, 20, 20, 235, 140);
                Assert.Equal(new Rectangle(149, 79, 1, 1), items[0].Bounds);
                Assert.Equal(Color.Black.ToArgb(), At(Preview(window), 149, 79).ToArgb());
                Draw(editor, 149.5, 79.5, 330.5, 80.5);
                Assert.Equal(new Rectangle(330, 80, 1, 1), items[0].Bounds);
                StepHistory(window);
                StepHistory(window);
                Assert.Equal(new Rectangle(20, 20, 130, 60), items[0].Bounds);
                StepHistory(window);
                Assert.Single(items);
            });
        }

        [Fact]
        public void AnnotationSelectionKeepsHandlesUsableWhenA4KPreviewIsResized()
        {
            WithEditor((window, editor) =>
            {
                var content = (FrameworkElement)window.Content;
                var surface = (Canvas)window.FindName("AnnotationCanvas");
                void Layout(double width, double height)
                {
                    content.Measure(new Size(width, height));
                    content.Arrange(new Rect(0, 0, width, height));
                    content.UpdateLayout();
                }
                Layout(720, 480);
                SelectTool(window, "ArrowTool");
                Draw(editor, 500, 1000, 2500, 1000);
                SelectTool(window, "SelectTool");
                foreach (var size in new[] { new Size(720, 480), new Size(1100, 650), new Size(720, 480) })
                {
                    Layout(size.Width, size.Height);
                    var scale = surface.TransformToAncestor(content).TransformBounds(new Rect(0, 0, 1, 1)).Width;
                    double offset = 4 / scale;
                    var before = editor.Annotations.Items[0];
                    Draw(editor, before.End.X, before.End.Y + offset, before.End.X + 100, before.End.Y + offset);
                    var after = editor.Annotations.Items[0];
                    Assert.Equal(before.Start, after.Start);
                    Assert.Equal(before.End.X + 100, after.End.X);
                    Assert.Equal(before.End.Y, after.End.Y);
                }
            }, 3840, 2160);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void SelectedArrowHandleOverRedactionAdjustsOnlyTheEndpoint(bool start)
        {
            BitmapSource copy = null;
            WithEditor((window, editor) =>
            {
                SelectTool(window, "RedactTool");
                Draw(editor, 140, 60, 240, 140);
                SelectTool(window, "ArrowTool");
                Draw(editor, start ? 180 : 40, 90, start ? 40 : 180, 90);
                var items = editor.Annotations.Items;
                var mask = items[0];
                var original = Pixels(Preview(window));
                SelectTool(window, "SelectTool");
                Draw(editor, 80, 90, 80, 90);
                Draw(editor, 180, 90, 270, 180);
                Assert.Same(mask, items[0]);
                Assert.Equal(new Point(270, 180), start ? items[1].Start : items[1].End);
                Assert.Equal(new Point(40, 90), start ? items[1].End : items[1].Start);
                StepHistory(window);
                Assert.Equal(original, Pixels(Preview(window)));
                StepHistory(window, true);
                Copy(window);
                Save(window);
                Assert.True(editor.Saved);
                using var file = File.OpenRead(Output("SS_20261220_101112.png"));
                var saved = BitmapFrame.Create(file);
                Assert.Equal(Pixels(copy), Pixels(saved));
                var region = Pixels(new CroppedBitmap(saved, new Int32Rect(140, 60, 100, 80)));
                for (int i = 0; i < region.Length; i += 4)
                    Assert.Equal(Color.Black.ToArgb(), BitConverter.ToInt32(region, i));
            }, writeClipboard: data => copy = (BitmapSource)data.GetData(DataFormats.Bitmap));
        }

        [Theory]
        [InlineData(40, 20)]
        [InlineData(40, 200)]
        [InlineData(320, 20)]
        [InlineData(320, 200)]
        public void SelectedFrameHandleOverRedactionKeepsTheOppositeCornerFixed(int x, int y)
        {
            WithEditor((window, editor) =>
            {
                SelectTool(window, "FrameTool");
                Draw(editor, x, y, 180, 90);
                SelectTool(window, "RedactTool");
                Draw(editor, 140, 60, 240, 140);
                var items = editor.Annotations.Items;
                var mask = items[1];
                SelectTool(window, "SelectTool");
                int middle = (y + 90) / 2;
                Draw(editor, x, middle, x, middle);
                Draw(editor, 180, 90, 195, 104);
                Assert.Same(mask, items[1]);
                Assert.Equal(Rectangle.FromLTRB(Math.Min(x, 195), Math.Min(y, 104),
                    Math.Max(x, 195), Math.Max(y, 104)), items[0].Bounds);
                Assert.Equal(Color.Black.ToArgb(), At(Preview(window), 141, 61).ToArgb());
            });
        }

        [Theory]
        [InlineData(3.0)]
        [InlineData(4.25)]
        public void SelectedArrowHandleUsesItsVisibleSizeAndLeavesNearbyRedactionSelectable(double offset)
        {
            WithEditor((window, editor) =>
            {
                SelectTool(window, "ArrowTool");
                Draw(editor, 40, 90, 139, 90);
                SelectTool(window, "RedactTool");
                Draw(editor, 140, 60, 240, 140);
                var items = editor.Annotations.Items;
                var mask = items[1];
                SelectTool(window, "SelectTool");
                Draw(editor, 80, 90, 80, 90);
                var content = (FrameworkElement)window.Content;
                var canvas = (Canvas)window.FindName("AnnotationCanvas");
                foreach (var size in new[] { new Size(1100, 650), new Size(720, 480) })
                {
                    content.Measure(size);
                    content.Arrange(new Rect(size));
                    content.UpdateLayout();
                    double scale = canvas.TransformToAncestor(content).TransformBounds(new Rect(0, 0, 1, 1)).Width;
                    // The handle extends beyond the arrow tip and onto the black rectangle.
                    double x = 139 + offset / scale;
                    double y = items[0].End.Y;
                    Assert.True(x > 140);
                    Draw(editor, x, y, x, y + 10);
                    Assert.Same(mask, items[1]);
                    Assert.Equal(new Point(139, y + 10), items[0].End);
                }

                var arrow = items[0];
                // Just beyond the visible handle, a direct hit on black still moves the mask.
                double outside = 139 + 5.5 / canvas.TransformToAncestor(content).TransformBounds(new Rect(0, 0, 1, 1)).Width;
                Draw(editor, outside, 110, outside + 50, 110);
                Assert.Same(arrow, items[0]);
                Assert.Equal(new Rectangle(190, 60, 100, 80), items[1].Bounds);
            });
        }

        [Fact]
        public void SelectedArrowHandleLeavesTheMiddleOfAShortArrowMovable()
        {
            WithEditor((window, editor) =>
            {
                SelectTool(window, "ArrowTool");
                Draw(editor, 100, 90, 104, 90);
                SelectTool(window, "SelectTool");
                Draw(editor, 102, 90, 102, 90);
                Draw(editor, 102, 90, 122, 110);
                var arrow = Assert.Single(editor.Annotations.Items);
                Assert.Equal(new Point(120, 110), arrow.Start);
                Assert.Equal(new Point(124, 110), arrow.End);
            });
        }
    }
}
