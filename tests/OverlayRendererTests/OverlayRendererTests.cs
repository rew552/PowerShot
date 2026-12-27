using System;
using System.Drawing;
using System.Reflection;
using PowerShot.Models;
using PowerShot.Utils;
using Xunit;

namespace PowerShot.Tests
{
    public class OverlayRendererTests
    {
        private const float Padding = 12f;

        [Fact]
        public void SystemInfoIsRequestedOnlyWhenEnabledAndStaysWithItsImage()
        {
            var settings = AppSettings.Default();
            int reads = 0;
            string GetInfo() => ++reads == 1 ? "IP: 192.0.2.1" : "IP: 192.0.2.2";
            var first = new OverlayRenderer(GetInfo);
            var second = new OverlayRenderer(GetInfo);
            using var image = new Bitmap(320, 120);
            var bounds = new Rectangle(0, 0, image.Width, image.Height);
            settings.OverlayEnabled = true;
            first.Apply(image, settings, bounds);
            Assert.Equal(0, reads);
            settings.EmbedSysInfo = true;
            first.Apply(image, settings, bounds);
            first.Apply(image, settings, bounds);
            Assert.Equal(1, reads);
            second.Apply(image, settings, bounds);
            first.Apply(image, settings, bounds);
            Assert.Equal(2, reads);
        }

        private static PointF InvokeGetPosition(SizeF textSize, Rectangle bounds, string position, float padding)
        {
            var type = typeof(PowerShot.Utils.OverlayRenderer);
            var methodInfo = type.GetMethod("GetPosition", BindingFlags.Static | BindingFlags.NonPublic);
            if (methodInfo == null)
                throw new InvalidOperationException("GetPosition method not found.");
            return (PointF)methodInfo.Invoke(null, new object[] { textSize, bounds, position, padding });
        }

        [Fact]
        public void GetPosition_TopLeft_ReturnsCorrectPosition()
        {
            var textSize = new SizeF(100, 50);
            var bounds = new Rectangle(10, 20, 500, 300);

            var result = InvokeGetPosition(textSize, bounds, "TopLeft", Padding);

            Assert.Equal(bounds.X + Padding, result.X);
            Assert.Equal(bounds.Y + Padding, result.Y);
        }

        [Fact]
        public void GetPosition_TopRight_ReturnsCorrectPosition()
        {
            var textSize = new SizeF(100, 50);
            var bounds = new Rectangle(10, 20, 500, 300);

            var result = InvokeGetPosition(textSize, bounds, "TopRight", Padding);

            float rectW = textSize.Width + Padding * 2;
            Assert.Equal(bounds.Right - rectW - Padding, result.X);
            Assert.Equal(bounds.Y + Padding, result.Y);
        }

        [Fact]
        public void GetPosition_BottomLeft_ReturnsCorrectPosition()
        {
            var textSize = new SizeF(100, 50);
            var bounds = new Rectangle(10, 20, 500, 300);

            var result = InvokeGetPosition(textSize, bounds, "BottomLeft", Padding);

            float rectH = textSize.Height + Padding * 2;
            Assert.Equal(bounds.X + Padding, result.X);
            Assert.Equal(bounds.Bottom - rectH - Padding, result.Y);
        }

        [Fact]
        public void GetPosition_BottomRight_ReturnsCorrectPosition()
        {
            var textSize = new SizeF(100, 50);
            var bounds = new Rectangle(10, 20, 500, 300);

            var result = InvokeGetPosition(textSize, bounds, "BottomRight", Padding);

            float rectW = textSize.Width + Padding * 2;
            float rectH = textSize.Height + Padding * 2;
            Assert.Equal(bounds.Right - rectW - Padding, result.X);
            Assert.Equal(bounds.Bottom - rectH - Padding, result.Y);
        }

        [Fact]
        public void GetPosition_InvalidPosition_DefaultsToTopLeft()
        {
            var textSize = new SizeF(100, 50);
            var bounds = new Rectangle(10, 20, 500, 300);

            var result = InvokeGetPosition(textSize, bounds, "Center", Padding);

            Assert.Equal(bounds.X + Padding, result.X);
            Assert.Equal(bounds.Y + Padding, result.Y);
        }

        [Fact]
        public void GetPosition_OutOfBounds_ClampsToTopLeftOfBounds()
        {
            var textSize = new SizeF(100, 50);
            var bounds = new Rectangle(10, 20, 50, 50);

            var result = InvokeGetPosition(textSize, bounds, "BottomRight", Padding);

            Assert.Equal(bounds.X, result.X);
            Assert.Equal(bounds.Y, result.Y);
        }

        [Fact]
        public void GetPosition_WithScaledPadding_UsesPaddingCorrectly()
        {
            float scaledPadding = 32f;
            var textSize = new SizeF(100, 50);
            var bounds = new Rectangle(0, 0, 4000, 3000);

            var result = InvokeGetPosition(textSize, bounds, "TopLeft", scaledPadding);

            Assert.Equal(scaledPadding, result.X);
            Assert.Equal(scaledPadding, result.Y);
        }
    }
}
