using HSIApp.Models;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Input;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Threading.Tasks;
using System.Diagnostics;
using HSIApp;

namespace HSIApp.Controls
{
    public partial class CubeTile : UserControl
    {
        private readonly Dictionary<SpectrumSelection, Rectangle> spectrumMarkers = new();

        public static readonly DependencyProperty CubeProperty =
            DependencyProperty.Register(
                nameof(Cube),
                typeof(LoadedCube),
                typeof(CubeTile),
                new PropertyMetadata(null, OnCubeChanged));

        public static readonly DependencyProperty BandIndexProperty =
            DependencyProperty.Register(
                nameof(BandIndex),
                typeof(int),
                typeof(CubeTile),
                new PropertyMetadata(0, OnBandIndexChanged));

        public LoadedCube? Cube
        {
            get => (LoadedCube?)GetValue(CubeProperty);
            set => SetValue(CubeProperty, value);
        }

        private int renderVersion;
        private bool isRendering;

        public int BandIndex
        {
            get => (int)GetValue(BandIndexProperty);
            set => SetValue(BandIndexProperty, value);
        }

        public event Action<LoadedCube, int, int>? PixelHovered;
        public event Action? PixelHoverEnded;
        public event Action<LoadedCube, int, int>? PixelClicked;

        public CubeTile()
        {
            InitializeComponent();
        }

        private static void OnCubeChanged(
            DependencyObject dependencyObject,
            DependencyPropertyChangedEventArgs e)
        {
            ((CubeTile)dependencyObject).DisplayBand();
        }

        private static void OnBandIndexChanged(
            DependencyObject dependencyObject,
            DependencyPropertyChangedEventArgs e)
        {
            ((CubeTile)dependencyObject).DisplayBand();
        }

        private void DisplayBand()
        {
            renderVersion++;

            if (Cube == null || Cube.BandCount == 0)
            {
                BandImage.Source = null;
                return;
            }

            if (!isRendering)
            {
                isRendering = true;
                _ = RenderLatestBandAsync();
            }
        }

        private async Task RenderLatestBandAsync()
        {
            while (true)
            {
                LoadedCube? cube = Cube;

                if (cube == null || cube.BandCount == 0)
                {
                    BandImage.Source = null;
                    isRendering = false;
                    return;
                }

                int version = renderVersion;
                int bandIndex = Math.Clamp(BandIndex, 0, cube.BandCount - 1);

                BitmapSource bitmap;

                try
                {
                    bitmap = await Task.Run(() =>
                    {
                        float[,] band = cube.Cube.GetBand(bandIndex);
                        float[,] normalized = BandRenderer.NormalizeImage(band);
                        BitmapSource renderedBitmap = BandRenderer.ToBitmap(normalized);

                        renderedBitmap.Freeze();
                        return renderedBitmap;
                    });
                }
                catch (Exception exception)
                {
                    Debug.WriteLine($"Band rendering failed: {exception}");
                    isRendering = false;
                    return;
                }

                // If the user moved the slider while this band rendered, discard the
                // stale image and render the newest requested band.
                if (Cube == cube && version == renderVersion)
                    BandImage.Source = bitmap;

                if (version == renderVersion || Cube == null)
                {
                    isRendering = false;
                    return;
                }
            }
        }

        private void CubeTile_MouseMove(object sender, MouseEventArgs e)
        {
            if (Cube == null ||
                !TryGetImagePixel(e.GetPosition(BandImage), out int x, out int y))
            {
                PixelHoverEnded?.Invoke();
                return;
            }

            PixelHovered?.Invoke(Cube, x, y);
        }

        private void CubeTile_MouseLeave(object sender, MouseEventArgs e)
        {
            PixelHoverEnded?.Invoke();
        }

        private void CubeTile_MouseLeftButtonDown(
            object sender,
            MouseButtonEventArgs e)
        {
            if (Cube == null ||
                !TryGetImagePixel(e.GetPosition(BandImage), out int x, out int y))
            {
                return;
            }

            PixelClicked?.Invoke(Cube, x, y);
            e.Handled = true;
        }

        private bool TryGetImagePixel(Point position, out int x, out int y)
        {
            x = 0;
            y = 0;

            if (Cube == null ||
                BandImage.ActualWidth <= 0 ||
                BandImage.ActualHeight <= 0)
            {
                return false;
            }

            double scale = Math.Min(
                BandImage.ActualWidth / Cube.Width,
                BandImage.ActualHeight / Cube.Height);

            double displayedWidth = Cube.Width * scale;
            double displayedHeight = Cube.Height * scale;

            double imageLeft = (BandImage.ActualWidth - displayedWidth) / 2;
            double imageTop = (BandImage.ActualHeight - displayedHeight) / 2;

            double imageX = position.X - imageLeft;
            double imageY = position.Y - imageTop;

            if (imageX < 0 || imageY < 0 ||
                imageX >= displayedWidth || imageY >= displayedHeight)
            {
                return false;
            }

            x = (int)(imageX / scale);
            y = (int)(imageY / scale);

            return true;
        }

        public void AddSpectrumMarker(SpectrumSelection selection)
        {
            if (Cube == null || spectrumMarkers.ContainsKey(selection))
                return;

            var marker = new Rectangle
            {
                Stroke = MarkerBrush(selection.Color, 255),
                Fill = MarkerBrush(selection.Color, 48),
                StrokeThickness = 1,
                IsHitTestVisible = false
            };

            spectrumMarkers.Add(selection, marker);
            MarkerCanvas.Children.Add(marker);

            selection.PropertyChanged += SpectrumSelection_PropertyChanged;
            UpdateSpectrumMarkers();
        }

        public void RemoveSpectrumMarker(SpectrumSelection selection)
        {
            if (!spectrumMarkers.Remove(selection, out Rectangle? marker))
                return;

            selection.PropertyChanged -= SpectrumSelection_PropertyChanged;
            MarkerCanvas.Children.Remove(marker);
        }

        private void SpectrumSelection_PropertyChanged(
            object? sender,
            PropertyChangedEventArgs e)
        {
            if (sender is not SpectrumSelection selection ||
                e.PropertyName != nameof(SpectrumSelection.Color) ||
                !spectrumMarkers.TryGetValue(selection, out Rectangle? marker))
            {
                return;
            }

            marker.Stroke = MarkerBrush(selection.Color, 255);
            marker.Fill = MarkerBrush(selection.Color, 48);
        }

        private static Brush MarkerBrush(System.Drawing.Color color, byte alpha)
        {
            return new SolidColorBrush(
                Color.FromArgb(alpha, color.R, color.G, color.B));
        }

        private void MarkerCanvas_SizeChanged(
            object sender,
            SizeChangedEventArgs e)
        {
            UpdateSpectrumMarkers();
        }

        private void UpdateSpectrumMarkers()
        {
            if (Cube == null ||
                MarkerCanvas.ActualWidth <= 0 ||
                MarkerCanvas.ActualHeight <= 0)
            {
                return;
            }

            double scale = Math.Min(
                MarkerCanvas.ActualWidth / Cube.Width,
                MarkerCanvas.ActualHeight / Cube.Height);

            double imageLeft = (MarkerCanvas.ActualWidth - Cube.Width * scale) / 2;
            double imageTop = (MarkerCanvas.ActualHeight - Cube.Height * scale) / 2;

            foreach ((SpectrumSelection selection, Rectangle marker) in spectrumMarkers)
            {
                int left;
                int top;
                int width;
                int height;

                if (selection.Kind == SpectrumSelectionKind.AreaAverage)
                {
                    int radiusX = selection.Width / 2;
                    int radiusY = selection.Height / 2;

                    left = Math.Max(0, selection.X - radiusX);
                    top = Math.Max(0, selection.Y - radiusY);

                    int right = Math.Min(
                        Cube.Width - 1,
                        selection.X + radiusX);

                    int bottom = Math.Min(
                        Cube.Height - 1,
                        selection.Y + radiusY);

                    width = right - left + 1;
                    height = bottom - top + 1;
                }
                else
                {
                    left = selection.X;
                    top = selection.Y;
                    width = selection.Width;
                    height = selection.Height;
                }

                Canvas.SetLeft(marker, imageLeft + left * scale);
                Canvas.SetTop(marker, imageTop + top * scale);
                marker.Width = width * scale;
                marker.Height = height * scale;
            }
        }
    }
}
