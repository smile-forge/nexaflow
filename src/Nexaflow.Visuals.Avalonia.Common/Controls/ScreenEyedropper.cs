using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Nexaflow.Localization;
using Nexaflow.Visuals.Avalonia.Common.Theming;

namespace Nexaflow.Visuals.Avalonia.Common.Controls;

/// <summary>
/// Samples one pixel from anywhere on screen. The whole desktop is photographed first and shown back full-screen
/// on every monitor, so what the user points at cannot move under them and the colour returned is exactly the
/// pixel they chose — whatever each monitor's scale. A loupe follows the cursor with the magnified pixels and the
/// hex under it. Click to take it; Esc or a right-click cancels (null).
/// <para>
/// The screen is reached through the system's <see cref="IScreenSampling"/>, installed by the app as it starts. Where it has
/// none, <see cref="IsAvailable"/> is false and the colour picker offers no eyedropper.
/// </para>
/// </summary>
public static class ScreenEyedropper
{
    private static IScreenSampling? _sampling;

    /// <summary>Whether this system lets the screen be sampled.</summary>
    public static bool IsAvailable => _sampling is not null;

    /// <summary>Installs the system's means of sampling the screen, before the first picker is shown.</summary>
    public static void Use(IScreenSampling sampling)
    {
        ArgumentNullException.ThrowIfNull(sampling);
        _sampling = sampling;
    }

    public static Task<Color?> PickAsync()
    {
        var sampling = _sampling
            ?? throw new InvalidOperationException("This system has no means of sampling the screen, so no picker offers an eyedropper.");
        var shot    = new DesktopShot(sampling.Photograph());
        var result  = new TaskCompletionSource<Color?>();
        var windows = new List<Window>();

        void Finish(Color? color)
        {
            if (!result.TrySetResult(color)) return;
            foreach (var w in windows) w.Close();
        }

        foreach (var monitor in sampling.Monitors())
            windows.Add(new EyedropperWindow(sampling, shot, monitor, Finish));

        foreach (var w in windows) w.Show();
        windows.FirstOrDefault()?.Activate();
        return result.Task;
    }

    /// <summary>The virtual desktop as one BGRA bitmap, and where its top-left sits in screen pixels.</summary>
    private sealed class DesktopShot
    {
        private readonly byte[] _pixels;
        private readonly int _stride;

        public DesktopShot(ScreenPicture picture)
        {
            _pixels = picture.Bgra;
            Size    = picture.Size;
            _stride = Size.Width * 4;
            Left    = picture.Origin.X;
            Top     = picture.Origin.Y;

            Image = new WriteableBitmap(Size, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
            using var frame = Image.Lock();
            for (var row = 0; row < Size.Height; row++)
                Marshal.Copy(_pixels, row * _stride, frame.Address + row * frame.RowBytes, _stride);
        }

        public WriteableBitmap Image { get; }
        public PixelSize Size { get; }
        public int Left { get; }
        public int Top { get; }

        public Color? At(int screenX, int screenY)
        {
            int x = screenX - Left, y = screenY - Top;
            if (x < 0 || y < 0 || x >= Size.Width || y >= Size.Height) return null;
            var i = y * _stride + x * 4;
            return Color.FromRgb(_pixels[i + 2], _pixels[i + 1], _pixels[i]);
        }
    }

    /// <summary>One monitor's share of the frozen desktop, with the loupe.</summary>
    private sealed class EyedropperWindow : Window
    {
        private const int LoupePixels = 11;
        private const double LoupeSize = 110;

        private readonly IScreenSampling _sampling;
        private readonly DesktopShot _shot;
        private readonly Action<Color?> _finish;
        private readonly Border _loupe;
        private readonly Image _loupeImage;
        private readonly Border _loupeSwatch;
        private readonly TextBlock _loupeHex;
        private readonly Canvas _canvas;

        public EyedropperWindow(IScreenSampling sampling, DesktopShot shot, PixelRect monitor, Action<Color?> finish)
        {
            _sampling = sampling;
            _shot     = shot;
            _finish   = finish;

            WindowDecorations     = WindowDecorations.None;
            CanResize             = false;
            ShowInTaskbar         = false;
            Topmost               = true;
            ShowActivated         = true;
            Cursor                = new Cursor(StandardCursorType.Cross);
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position              = monitor.Position;
            Title                 = Str.Get("Common.ColorPicker.Eyedropper");

            var crop = new CroppedBitmap(shot.Image,
                new PixelRect(monitor.X - shot.Left, monitor.Y - shot.Top, monitor.Width, monitor.Height));

            _loupeImage = new Image { Width = LoupeSize, Height = LoupeSize, Stretch = Stretch.Fill };
            RenderOptions.SetBitmapInterpolationMode(_loupeImage, BitmapInterpolationMode.None);

            var cell = LoupeSize / LoupePixels;
            var marker = new Rectangle
            {
                Width = cell, Height = cell, StrokeThickness = 1.5,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(cell * (LoupePixels / 2), cell * (LoupePixels / 2), 0, 0),
            };
            marker.SetResourceReference(Shape.StrokeProperty, "AccentBrush");

            _loupeSwatch = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 0, 6, 0) };
            _loupeHex    = new TextBlock { FontSize = 12, FontFamily = new FontFamily("Consolas"), VerticalAlignment = VerticalAlignment.Center };
            _loupeHex.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");

            var readout = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 4, 6, 4) };
            readout.Children.Add(_loupeSwatch);
            readout.Children.Add(_loupeHex);

            var stack = new StackPanel();
            stack.Children.Add(new Grid { Children = { _loupeImage, marker } });
            stack.Children.Add(readout);

            _loupe = new Border
            {
                Child = stack, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
                Padding = new Thickness(2), IsHitTestVisible = false, IsVisible = false,
            };
            _loupe.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
            _loupe.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");

            _canvas = new Canvas { Children = { _loupe } };
            Content = new Grid { Children = { new Image { Source = crop, Stretch = Stretch.Fill }, _canvas } };

            // Over the monitor to the pixel, whatever its scale: the size a window asks for in DIPs would be the monitor's only at
            // the scale it opened on.
            Opened          += (_, _) => _sampling.PlaceOver(this, monitor);
            PointerMoved    += (_, e) => Track(e.GetPosition(_canvas));
            PointerReleased += (_, e) => _finish(e.InitialPressMouseButton == MouseButton.Left ? Sample() : null);
            KeyDown         += (_, e) => { if (e.Key == Key.Escape) _finish(null); };
            Closed          += (_, _) => _finish(null);
        }

        private Color? Sample()
        {
            var p = _sampling.Pointer();
            return _shot.At(p.X, p.Y);
        }

        private void Track(Point inWindow)
        {
            var p = _sampling.Pointer();
            var half = LoupePixels / 2;
            var x = Math.Clamp(p.X - _shot.Left - half, 0, _shot.Size.Width  - LoupePixels);
            var y = Math.Clamp(p.Y - _shot.Top  - half, 0, _shot.Size.Height - LoupePixels);
            _loupeImage.Source = new CroppedBitmap(_shot.Image, new PixelRect(x, y, LoupePixels, LoupePixels));

            if (_shot.At(p.X, p.Y) is { } color)
            {
                _loupeSwatch.Background = new SolidColorBrush(color);
                _loupeHex.Text          = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
            }

            // Sit below-right of the cursor, flipping to the other side near an edge.
            _loupe.IsVisible = true;
            _loupe.Measure(Size.Infinity);
            var size = _loupe.DesiredSize;
            var room = Bounds.Size;
            var left = inWindow.X + 20 + size.Width  > room.Width  ? inWindow.X - 20 - size.Width  : inWindow.X + 20;
            var top  = inWindow.Y + 20 + size.Height > room.Height ? inWindow.Y - 20 - size.Height : inWindow.Y + 20;
            Canvas.SetLeft(_loupe, left);
            Canvas.SetTop(_loupe, top);
        }
    }
}
