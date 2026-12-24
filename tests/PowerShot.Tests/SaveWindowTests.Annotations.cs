using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Xunit;

namespace PowerShot.Tests
{
    public partial class SaveWindowTests
    {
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
    }
}
