using HSIApp.Models;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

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
        private bool isPointMenuOpen;

        private readonly Dictionary<ImageRegionSelection, Polygon> regionShapes = new();

        private bool isRectangleToolActive;
        private bool isDrawingRectangle;
        private Point rectangleStart;
        private Polygon? rectanglePreview;

        private readonly Dictionary<ImageRegionSelection, List<Ellipse>>
            regionHandles = new();

        private ImageRegionSelection? selectedRegion;
        private bool isMovingRegion;
        private int activeResizeCorner = -1;
        private Point dragStartImage;
        private Point[] verticesAtDragStart = Array.Empty<Point>();

        public int BandIndex
        {
            get => (int)GetValue(BandIndexProperty);
            set => SetValue(BandIndexProperty, value);
        }

        public event Action<LoadedCube, int, int>? PixelHovered;
        public event Action? PixelHoverEnded;
        public event Action<LoadedCube, int, int>? PointSpectrumRequested;

        public event Action<ImageRegionSelection>? RegionCreated;

        public event Action<ImageRegionSelection>? RegionDeleted;
        public event Action<ImageRegionSelection>? RegionSpectrumRequested;
        public event Action<ImageRegionSelection>? RegionMaskRequested;

        public bool IsRectangleToolActive
        {
            get => isRectangleToolActive;
            set => isRectangleToolActive = value;
        }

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
            if (isDrawingRectangle)
            {
                if (TryGetImageCoordinate(
                        e.GetPosition(BandImage),
                        clampToImage: true,
                        out Point currentPoint))
                {
                    UpdateRectanglePreview(currentPoint);
                }

                e.Handled = true;
                return;
            }

            if ((isMovingRegion || activeResizeCorner >= 0) &&
                selectedRegion != null &&
                Cube != null &&
                TryGetImageCoordinate(
                    e.GetPosition(BandImage),
                    clampToImage: true,
                    out Point dragPoint))
            {
                UpdateSelectedRectangle(dragPoint);
                e.Handled = true;
                return;
            }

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
            if (!isPointMenuOpen)
                PixelHoverEnded?.Invoke();
        }

        private void CubeTile_MouseRightButtonDown(
            object sender,
            MouseButtonEventArgs e)
        {
            Point imagePosition = e.GetPosition(BandImage);

            if (Cube == null ||
                !TryGetImagePixel(imagePosition, out int x, out int y))
            {
                return;
            }

            PixelHovered?.Invoke(Cube, x, y);
            isPointMenuOpen = true;

            ImageRegionSelection? regionAtPoint = null;

            if (TryGetImageCoordinate(
                    imagePosition,
                    clampToImage: false,
                    out Point imagePoint))
            {
                regionAtPoint = FindRegionAt(imagePoint);
            }

            if (regionAtPoint != null)
                SelectRegion(regionAtPoint);

            ImageRegionSelection? targetRegion =
                regionAtPoint ?? selectedRegion;

            var menu = new ContextMenu();

            if (targetRegion != null)
            {
                ImageRegionSelection region = targetRegion;

                var extractRegionItem = new MenuItem
                {
                    Header = "Extract average spectrum"
                };

                extractRegionItem.Click += (_, _) =>
                    RegionSpectrumRequested?.Invoke(region);

                var maskItem = new MenuItem
                {
                    Header = "Create threshold mask…",
                    ToolTip = "Region masking will be connected in a later step"
                };

                maskItem.Click += (_, _) =>
                    RegionMaskRequested?.Invoke(region);

                var deleteItem = new MenuItem
                {
                    Header = "Delete rectangle"
                };

                deleteItem.Click += (_, _) =>
                    RegionDeleted?.Invoke(region);

                menu.Items.Add(extractRegionItem);
                menu.Items.Add(maskItem);
                menu.Items.Add(new Separator());
                menu.Items.Add(deleteItem);
            }
            else
            {
                var extractPointItem = new MenuItem
                {
                    Header = "Extract spectrum"
                };

                extractPointItem.Click += (_, _) =>
                    PointSpectrumRequested?.Invoke(Cube, x, y);

                menu.Items.Add(extractPointItem);
            }

            menu.Closed += (_, _) =>
            {
                isPointMenuOpen = false;
                PixelHoverEnded?.Invoke();
            };

            Point screenPoint = BandImage.PointToScreen(imagePosition);

            if (PresentationSource.FromVisual(this)?.CompositionTarget is { } target)
                screenPoint = target.TransformFromDevice.Transform(screenPoint);

            ContextMenu = menu;

            // AbsolutePoint places the popup using screen coordinates, so it avoids
            // relative alignment to the transformed image tile.
            menu.PlacementTarget = null;
            menu.Placement = PlacementMode.AbsolutePoint;
            menu.HorizontalOffset = screenPoint.X + 100;
            menu.VerticalOffset = screenPoint.Y - 15;

            menu.IsOpen = true;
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

        public void AddRegion(ImageRegionSelection region)
        {
            if (Cube == null ||
                region.CubeId != Cube.Id ||
                regionShapes.ContainsKey(region))
            {
                return;
            }

            var shape = new Polygon
            {
                Stroke = Brushes.DodgerBlue,
                StrokeThickness = 2,
                Fill = new SolidColorBrush(Color.FromArgb(48, 0, 174, 239)),
                IsHitTestVisible = false
            };

            regionShapes.Add(region, shape);
            RegionCanvas.Children.Add(shape);

            region.PropertyChanged += Region_PropertyChanged;
            UpdateRegionShape(region);
        }

        public void RemoveRegion(ImageRegionSelection region)
        {
            RemoveRegionHandles(region);

            if (ReferenceEquals(selectedRegion, region))
                selectedRegion = null;

            if (!regionShapes.Remove(region, out Polygon? shape))
                return;

            region.PropertyChanged -= Region_PropertyChanged;
            RegionCanvas.Children.Remove(shape);
        }

        public void ClearRegions()
        {
            foreach (ImageRegionSelection region in regionShapes.Keys.ToList())
                RemoveRegion(region);
        }

        private void Region_PropertyChanged(
            object? sender,
            PropertyChangedEventArgs e)
        {
            if (sender is ImageRegionSelection region)
                UpdateRegionShape(region);
        }

        private void UpdateRegionShape(ImageRegionSelection region)
        {
            if (Cube == null ||
                !regionShapes.TryGetValue(region, out Polygon? shape) ||
                RegionCanvas.ActualWidth <= 0 ||
                RegionCanvas.ActualHeight <= 0)
            {
                return;
            }

            Rect bounds = region.Bounds;

            double scale = Math.Min(
                RegionCanvas.ActualWidth / Cube.Width,
                RegionCanvas.ActualHeight / Cube.Height);

            double imageLeft =
                (RegionCanvas.ActualWidth - Cube.Width * scale) / 2;

            double imageTop =
                (RegionCanvas.ActualHeight - Cube.Height * scale) / 2;

            shape.Points = new PointCollection(
                region.Vertices.Select(point => new Point(
                    imageLeft + point.X * scale,
                    imageTop + point.Y * scale)));

            bool isSelected = ReferenceEquals(region, selectedRegion);

            shape.Stroke = isSelected
                ? Brushes.Orange
                : Brushes.DodgerBlue;

            shape.StrokeThickness = isSelected ? 2.5 : 2;

            if (!isSelected)
            {
                RemoveRegionHandles(region);
                return;
            }

            EnsureRegionHandles(region);

            Point[] corners =
            {
                new(bounds.Left, bounds.Top),
                new(bounds.Right, bounds.Top),
                new(bounds.Right, bounds.Bottom),
                new(bounds.Left, bounds.Bottom)
            };

            List<Ellipse> handles = regionHandles[region];

            for (int i = 0; i < corners.Length; i++)
            {
                double centerX = imageLeft + corners[i].X * scale;
                double centerY = imageTop + corners[i].Y * scale;

                Canvas.SetLeft(handles[i], centerX - 5);
                Canvas.SetTop(handles[i], centerY - 5);
            }
        }

        private void EnsureRegionHandles(ImageRegionSelection region)
        {
            if (regionHandles.ContainsKey(region))
                return;

            var handles = new List<Ellipse>();

            for (int i = 0; i < 4; i++)
            {
                var handle = new Ellipse
                {
                    Width = 10,
                    Height = 10,
                    Fill = Brushes.White,
                    Stroke = Brushes.Orange,
                    StrokeThickness = 2,
                    IsHitTestVisible = false
                };

                handles.Add(handle);
                RegionCanvas.Children.Add(handle);
            }

            regionHandles.Add(region, handles);
        }

        private void RemoveRegionHandles(ImageRegionSelection region)
        {
            if (!regionHandles.Remove(region, out List<Ellipse>? handles))
                return;

            foreach (Ellipse handle in handles)
                RegionCanvas.Children.Remove(handle);
        }

        private void SelectRegion(ImageRegionSelection? region)
        {
            ImageRegionSelection? previous = selectedRegion;
            selectedRegion = region;

            if (previous != null)
                UpdateRegionShape(previous);

            if (selectedRegion != null)
            {
                UpdateRegionShape(selectedRegion);
                Focus();
            }
        }

        private int FindResizeCorner(
            ImageRegionSelection region,
            Point tilePosition)
        {
            Rect bounds = region.Bounds;

            double scale = Math.Min(
                RegionCanvas.ActualWidth / Cube!.Width,
                RegionCanvas.ActualHeight / Cube.Height);

            double imageLeft =
                (RegionCanvas.ActualWidth - Cube.Width * scale) / 2;

            double imageTop =
                (RegionCanvas.ActualHeight - Cube.Height * scale) / 2;

            Point[] corners =
            {
                new(bounds.Left, bounds.Top),
                new(bounds.Right, bounds.Top),
                new(bounds.Right, bounds.Bottom),
                new(bounds.Left, bounds.Bottom)
            };

            for (int i = 0; i < corners.Length; i++)
            {
                Point handleCenter = new(
                    imageLeft + corners[i].X * scale,
                    imageTop + corners[i].Y * scale);

                if ((tilePosition - handleCenter).Length <= 10)
                    return i;
            }

            return -1;
        }

        private ImageRegionSelection? FindRegionAt(Point imagePoint)
        {
            return regionShapes.Keys
                .Reverse()
                .FirstOrDefault(region => region.Bounds.Contains(imagePoint));
        }

        private void UpdateAllRegionShapes()
        {
            foreach (ImageRegionSelection region in regionShapes.Keys.ToList())
                UpdateRegionShape(region);
        }

        private void RegionCanvas_SizeChanged(
            object sender,
            SizeChangedEventArgs e)
        {
            UpdateAllRegionShapes();
        }

        private void CubeTile_MouseLeftButtonDown(
            object sender,
            MouseButtonEventArgs e)
        {
            if (Cube == null ||
                !TryGetImageCoordinate(
                    e.GetPosition(BandImage),
                    clampToImage: false,
                    out Point imagePoint))
            {
                return;
            }

            ImageRegionSelection? hitRegion = FindRegionAt(imagePoint);

            // Existing regions remain selectable, movable, and resizable
            // whether or not the drawing tool is enabled.
            if (hitRegion != null)
            {
                SelectRegion(hitRegion);

                activeResizeCorner = FindResizeCorner(
                    hitRegion,
                    e.GetPosition(RegionCanvas));

                isMovingRegion = activeResizeCorner < 0;
                dragStartImage = imagePoint;
                verticesAtDragStart = hitRegion.Vertices.ToArray();

                CaptureMouse();
                e.Handled = true;
                return;
            }

            SelectRegion(null);

            // The toggle controls only creation of a new rectangle.
            if (!IsRectangleToolActive)
                return;

            rectangleStart = imagePoint;
            isDrawingRectangle = true;

            rectanglePreview = new Polygon
            {
                Stroke = Brushes.DodgerBlue,
                StrokeThickness = 2,
                Fill = new SolidColorBrush(Color.FromArgb(48, 0, 174, 239)),
                IsHitTestVisible = false
            };

            RegionCanvas.Children.Add(rectanglePreview);
            UpdateRectanglePreview(rectangleStart);

            CaptureMouse();
            e.Handled = true;
        }

        private void CubeTile_MouseLeftButtonUp(
            object sender,
            MouseButtonEventArgs e)
        {
            if (isDrawingRectangle)
            {
                if (Cube == null || rectanglePreview == null)
                    return;

                TryGetImageCoordinate(
                    e.GetPosition(BandImage),
                    clampToImage: true,
                    out Point end);

                Rect bounds = MakeRectangleBounds(rectangleStart, end);

                RegionCanvas.Children.Remove(rectanglePreview);
                rectanglePreview = null;
                isDrawingRectangle = false;
                ReleaseMouseCapture();

                if (bounds.Width >= 1 && bounds.Height >= 1)
                {
                    var region = new ImageRegionSelection
                    {
                        CubeId = Cube.Id,
                        Shape = ImageRegionShape.Rectangle
                    };

                    region.SetVertices(RectangleVertices(bounds));
                    RegionCreated?.Invoke(region);
                    SelectRegion(region);
                }

                e.Handled = true;
                return;
            }

            if (isMovingRegion || activeResizeCorner >= 0)
            {
                isMovingRegion = false;
                activeResizeCorner = -1;
                verticesAtDragStart = Array.Empty<Point>();
                ReleaseMouseCapture();
                e.Handled = true;
            }
        }

        private void UpdateRectanglePreview(Point currentPoint)
        {
            if (rectanglePreview == null || Cube == null)
                return;

            Rect bounds = MakeRectangleBounds(rectangleStart, currentPoint);

            double scale = Math.Min(
                RegionCanvas.ActualWidth / Cube.Width,
                RegionCanvas.ActualHeight / Cube.Height);

            double imageLeft =
                (RegionCanvas.ActualWidth - Cube.Width * scale) / 2;

            double imageTop =
                (RegionCanvas.ActualHeight - Cube.Height * scale) / 2;

            rectanglePreview.Points = new PointCollection
            {
                new(imageLeft + bounds.Left * scale,
                    imageTop + bounds.Top * scale),

                new(imageLeft + bounds.Right * scale,
                    imageTop + bounds.Top * scale),

                new(imageLeft + bounds.Right * scale,
                    imageTop + bounds.Bottom * scale),

                new(imageLeft + bounds.Left * scale,
                    imageTop + bounds.Bottom * scale)
            };
        }

        private static Rect MakeRectangleBounds(Point first, Point second)
        {
            return new Rect(
                Math.Min(first.X, second.X),
                Math.Min(first.Y, second.Y),
                Math.Abs(second.X - first.X),
                Math.Abs(second.Y - first.Y));
        }

        private bool TryGetImageCoordinate(
            Point position,
            bool clampToImage,
            out Point imagePoint)
        {
            imagePoint = new Point();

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

            double x = (position.X - imageLeft) / scale;
            double y = (position.Y - imageTop) / scale;

            if (!clampToImage &&
                (x < 0 || y < 0 || x >= Cube.Width || y >= Cube.Height))
            {
                return false;
            }

            imagePoint = new Point(
                Math.Clamp(x, 0, Cube.Width),
                Math.Clamp(y, 0, Cube.Height));

            return true;
        }

        private static Point[] RectangleVertices(Rect bounds)
        {
            return new[]
            {
                new Point(bounds.Left, bounds.Top),
                new Point(bounds.Right, bounds.Top),
                new Point(bounds.Right, bounds.Bottom),
                new Point(bounds.Left, bounds.Bottom)
            };
        }

        private void UpdateSelectedRectangle(Point currentPoint)
        {
            if (Cube == null || selectedRegion == null)
                return;

            Rect startBounds = new(
                verticesAtDragStart[0],
                verticesAtDragStart[2]);

            double dx = currentPoint.X - dragStartImage.X;
            double dy = currentPoint.Y - dragStartImage.Y;

            if (isMovingRegion)
            {
                dx = Math.Clamp(dx, -startBounds.Left, Cube.Width - startBounds.Right);
                dy = Math.Clamp(dy, -startBounds.Top, Cube.Height - startBounds.Bottom);

                selectedRegion.SetVertices(
                    verticesAtDragStart.Select(point =>
                        new Point(point.X + dx, point.Y + dy)));

                return;
            }

            double left = startBounds.Left;
            double top = startBounds.Top;
            double right = startBounds.Right;
            double bottom = startBounds.Bottom;

            switch (activeResizeCorner)
            {
                case 0: // top-left
                    left = currentPoint.X;
                    top = currentPoint.Y;
                    break;

                case 1: // top-right
                    right = currentPoint.X;
                    top = currentPoint.Y;
                    break;

                case 2: // bottom-right
                    right = currentPoint.X;
                    bottom = currentPoint.Y;
                    break;

                case 3: // bottom-left
                    left = currentPoint.X;
                    bottom = currentPoint.Y;
                    break;
            }

            left = Math.Clamp(left, 0, Cube.Width - 1);
            top = Math.Clamp(top, 0, Cube.Height - 1);
            right = Math.Clamp(right, left + 1, Cube.Width);
            bottom = Math.Clamp(bottom, top + 1, Cube.Height);

            selectedRegion.SetVertices(
                RectangleVertices(new Rect(
                    new Point(left, top),
                    new Point(right, bottom))));
        }

        private void CubeTile_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Delete || selectedRegion == null)
                return;

            RegionDeleted?.Invoke(selectedRegion);
            e.Handled = true;
        }
    }
}
