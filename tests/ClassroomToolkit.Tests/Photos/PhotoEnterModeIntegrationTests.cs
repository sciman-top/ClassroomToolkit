using System;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using AwesomeAssertions;
using ClassroomToolkit.App.Paint;

namespace ClassroomToolkit.Tests.Photos;

[Collection("WPF UI")]
public sealed class PhotoEnterModeIntegrationTests
{
    private const string OnePixelPngBase64 =
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8DwHwAFAAH/q842iQAAAABJRU5ErkJggg==";

    [Fact]
    public void EnterPhotoMode_WithValidImage_ShouldLoadAndDisplayPhotoBackground()
    {
        var tempDir = TestPathHelper.CreateDirectory("ctk_photo_enter");
        var imagePath = Path.Combine(tempDir, "sample.png");
        File.WriteAllBytes(imagePath, Convert.FromBase64String(OnePixelPngBase64));

        try
        {
            WpfStaTestRunner.Run(() =>
            {
                WpfStaTestRunner.EnsureApplication();
                var window = new PaintOverlayWindow();
                try
                {
                    window.Show();
                    window.SetPhotoSequence([imagePath], 0);
                    window.EnterPhotoMode(imagePath);
                    window.IsPhotoModeActive.Should().BeTrue();

                    var deadline = DateTime.UtcNow.AddSeconds(3);
                    while (DateTime.UtcNow < deadline && window.PhotoBackground.Source == null && window.IsPhotoModeActive)
                    {
                        var frame = new DispatcherFrame();
                        var timer = new DispatcherTimer(
                            TimeSpan.FromMilliseconds(20),
                            DispatcherPriority.Background,
                            (_, _) => frame.Continue = false,
                            window.Dispatcher);
                        timer.Start();
                        Dispatcher.PushFrame(frame);
                        timer.Stop();
                    }

                    window.IsPhotoModeActive.Should().BeTrue();
                    window.PhotoBackground.Source.Should().NotBeNull();
                    window.PhotoBackground.Visibility.Should().Be(Visibility.Visible);
                    window.PhotoControlLayer.Visibility.Should().Be(Visibility.Visible);
                }
                finally
                {
                    window.Close();
                }
            });
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }
}
