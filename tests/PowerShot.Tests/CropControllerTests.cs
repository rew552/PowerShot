using System.Drawing;
using Mode = PowerShot.Controllers.CropController.DragMode;
using PowerShot.Models;
using WpfPoint = System.Windows.Point;
using WpfSize = System.Windows.Size;
using System.Windows;
using System.Windows.Controls;
using Xunit;
using PowerShot.Controllers;

namespace PowerShot.Tests
{
    public class CropControllerTests
    {
        [Fact]
        public void ClampRect_WithinBounds_ReturnsSameRect()
        {
            var result = CropController.ClampRect(10, 20, 100, 50, 500, 300);
            
            Assert.Equal(10, result.X);
            Assert.Equal(20, result.Y);
            Assert.Equal(100, result.Width);
            Assert.Equal(50, result.Height);
        }

        [Fact]
        public void ClampRect_NegativeCoordinates_ClampsToZero()
        {
            var result = CropController.ClampRect(-10, -20, 100, 50, 500, 300);
            
            Assert.Equal(0, result.X);
            Assert.Equal(0, result.Y);
        }

        [Fact]
        public void ClampRect_TooLarge_ClampsToSourceSize()
        {
            var result = CropController.ClampRect(0, 0, 1000, 1000, 500, 300);
            
            Assert.Equal(500, result.Width);
            Assert.Equal(300, result.Height);
        }

        [Fact]
        public void ClampRect_TooSmall_ClampsToMinSize()
        {
            // MinSize is 10.0 in CropController
            var result = CropController.ClampRect(0, 0, 5, 5, 500, 300);
            
            Assert.Equal(10, result.Width);
            Assert.Equal(10, result.Height);
        }

        [Fact]
        public void ClampRect_PositionOutOfBounds_ClampsToSafeMax()
        {
            var result = CropController.ClampRect(500, 300, 100, 100, 500, 300);
            
            // Should be clamped to srcW - min, srcH - min
            Assert.Equal(490, result.X);
            Assert.Equal(290, result.Y);
            Assert.Equal(10, result.Width);
            Assert.Equal(10, result.Height);
        }

        [Theory]
        [InlineData(8, 80, 0, 70, 8, 10)]
        [InlineData(80, 8, 70, 0, 10, 8)]
        [InlineData(1, 1, 0, 0, 1, 1)]
        public void ClampRect_MinimumNeverExceedsSource(int width, int height, int x, int y, int w, int h)
        {
            Assert.Equal(new Rectangle(x, y, w, h),
                CropController.ClampRect(100, 100, 1, 1, width, height));
        }

        [Fact]
        public void ClampRect_LargeValuesCannotOverflowTheImage()
        {
            Assert.Equal(new Rectangle(80, 5, 20, 45),
                CropController.ClampRect(80, 5, int.MaxValue, int.MaxValue, 100, 50));
        }

        [Fact]
        public void HitTest_KeepsTheSameGrabAreaAsTheViewboxResizes()
        {
            WpfTest.Run(() =>
            {
                using var bitmap = new Bitmap(1920, 1080);
                var canvas = new Canvas();
                var rect = new System.Windows.Shapes.Rectangle();
                canvas.Children.Add(rect);
                var grid = new Grid();
                grid.Children.Add(canvas);
                var view = new Viewbox { Child = grid };
                var settings = new AppSettings
                {
                    CropEnabled = true, CropX = 400, CropY = 200, CropWidth = 800, CropHeight = 600
                };
                var crop = new CropController(canvas, rect, new TextBox(), new TextBox(),
                    new TextBox(), new TextBox(), bitmap, settings, () => { });
                crop.Initialize();
                crop.SetActive(true);
                Mode At(double x, double y) => crop.HitTest(new WpfPoint(x, y));

                foreach (double scale in new[] { 1, 0.5, 0.25, 2 })
                {
                    var size = new WpfSize(1920 * scale, 1200 * scale);
                    view.Measure(size);
                    view.Arrange(new Rect(size));
                    view.UpdateLayout();
                    Assert.Equal(1920, canvas.ActualWidth);
                    Assert.Equal(scale, canvas.TransformToAncestor(view).Transform(new WpfPoint(1, 0)).X, 5);

                    Assert.Equal(1.5, rect.StrokeThickness * scale, 5);
                    var handles = canvas.Children.OfType<System.Windows.Shapes.Rectangle>().Where(r => r != rect);
                    Assert.Equal(8, handles.Count());
                    Assert.All(handles, handle => Assert.Equal(8, handle.Width * scale, 5));
                    double margin = 8 / scale;
                    Assert.Equal(Mode.ResizeLeft, At(400 - margin, 500));
                    Assert.Equal(Mode.ResizeRight, At(1200 + margin, 500));
                    Assert.Equal(Mode.ResizeTop, At(800, 200 - margin));
                    Assert.Equal(Mode.ResizeBottom, At(800, 800 + margin));
                    Assert.Equal(Mode.ResizeTopLeft, At(400 - margin, 200 - margin));
                    Assert.Equal(Mode.ResizeBottomRight, At(1200 + margin, 800 + margin));
                    Assert.Equal(Mode.ResizeTopRight, At(1200 + margin, 200 - margin));
                    Assert.Equal(Mode.ResizeBottomLeft, At(400 - margin, 800 + margin));
                    Assert.Equal(Mode.Move, At(800, 500));
                    Assert.Equal(Mode.DrawNew, At(400 - 13 / scale, 500));
                    crop.BeginDrag(new WpfPoint(400 - margin, 500));
                    crop.DragTo(new WpfPoint(400 - margin + 20 / scale, 500));
                    Assert.Equal(400 + 20 / scale, crop.Selection.Left);
                    Assert.Equal(1200, crop.Selection.Right);
                    Assert.True(crop.CancelDrag());
                }
            });
        }

        private static void WithCrop(Action<CropController, AppSettings> test, int width = 400, int height = 300)
        {
            WpfTest.Run(() =>
            {
                using var bitmap = new Bitmap(width, height);
                var settings = new AppSettings { CropEnabled = true };
                var canvas = new Canvas();
                var rect = new System.Windows.Shapes.Rectangle();
                canvas.Children.Add(rect);
                var crop = new CropController(canvas, rect, new TextBox(), new TextBox(),
                    new TextBox(), new TextBox(), bitmap, settings, () => { });
                crop.Initialize();
                test(crop, settings);
                Assert.Equal(crop.Selection.X, Canvas.GetLeft(rect));
                Assert.Equal(crop.Selection.Y, Canvas.GetTop(rect));
                Assert.Equal(crop.Selection.Width, rect.Width);
                Assert.Equal(crop.Selection.Height, rect.Height);
            });
        }

        private static void Drag(CropController crop, double x, double y, double endX, double endY)
        {
            crop.BeginDrag(new WpfPoint(x, y));
            crop.DragTo(new WpfPoint(endX, endY));
            crop.Commit();
        }

        [Theory]
        [InlineData(100, 60, 500, 500, 290, 190, 10, 10)]
        [InlineData(300, 60, -500, 500, 100, 190, 10, 10)]
        [InlineData(100, 200, 500, -500, 290, 60, 10, 10)]
        [InlineData(300, 200, -500, -500, 100, 60, 10, 10)]
        [InlineData(100, 130, -500, 160, 0, 60, 300, 140)]
        [InlineData(300, 130, 500, 160, 100, 60, 300, 140)]
        [InlineData(200, 60, 180, -500, 100, 0, 200, 200)]
        [InlineData(200, 200, 180, 500, 100, 60, 200, 240)]
        [InlineData(200, 130, -500, 500, 0, 160, 200, 140)]
        [InlineData(200, 130, 500, -500, 200, 0, 200, 140)]
        public void DraggingPastBounds_PreservesOppositeEdgesOrMoveSize(
            int fromX, int fromY, int endX, int endY, int x, int y, int w, int h)
        {
            WithCrop((crop, settings) =>
            {
                Drag(crop, 300, 200, 100, 60);
                Assert.Equal(new Rectangle(100, 60, 200, 140), crop.Selection);
                Drag(crop, fromX, fromY, endX, endY);
                Assert.Equal(new Rectangle(x, y, w, h), crop.Selection);
                Assert.Equal(crop.Selection, new Rectangle(settings.CropX, settings.CropY,
                    settings.CropWidth, settings.CropHeight));
            });
        }

        [Fact]
        public void ClickCancelAndDisableDoNotReplaceTheCommittedSelection()
        {
            WithCrop((crop, settings) =>
            {
                Drag(crop, 60.4, 50.6, 180.3, 101.2);
                var original = new Rectangle(60, 51, 120, 50);
                Assert.Equal(original, crop.Selection);
                Drag(crop, 320, 240, 320, 240);
                Assert.Equal(original, crop.Selection);
                crop.BeginDrag(new WpfPoint(310, 240));
                crop.DragTo(new WpfPoint(500, 500));
                Assert.True(crop.IsDragging);
                Assert.Equal(new Rectangle(310, 240, 90, 60), crop.Selection);
                Assert.Equal(original.X, settings.CropX);
                Assert.True(crop.CancelDrag());
                Assert.False(crop.CancelDrag());
                Assert.False(crop.IsDragging);
                Assert.Equal(original, crop.Selection);
                crop.BeginDrag(new WpfPoint(110, 70));
                crop.DragTo(new WpfPoint(-5, -50));
                crop.SetActive(false);
                crop.SetActive(true);
                Assert.Equal(original, crop.Selection);
            });
        }

        [Theory]
        [InlineData(8, 80, 1, 20, 7, 65, 0, 20, 8, 45)]
        [InlineData(80, 8, 20, 1, 65, 7, 20, 0, 45, 8)]
        [InlineData(8, 80, 4, 30, 1, 31, 0, 30, 8, 10)]
        [InlineData(80, 8, 30, 4, 29, 1, 20, 0, 10, 8)]
        [InlineData(400, 300, 40, 30, 39, 29, 30, 20, 10, 10)]
        public void SmallDrawsRespectMinimumAndHaveAMovableCentre(int width, int height,
            int startX, int startY, int endX, int endY, int x, int y, int w, int h)
        {
            WithCrop((crop, _) =>
            {
                Drag(crop, startX, startY, endX, endY);
                Assert.Equal(new Rectangle(x, y, w, h), crop.Selection);
                Assert.Equal(Mode.Move, crop.HitTest(new WpfPoint(x + w / 2, y + h / 2)));
                Drag(crop, x + w / 2, y + h / 2, -100, -100);
                Assert.Equal(new Rectangle(0, 0, w, h), crop.Selection);
            }, width, height);
        }
    }
}
