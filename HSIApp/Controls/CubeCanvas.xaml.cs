using HSIApp.Models;
using HSIApp.ViewModels;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Controls.Primitives;

namespace HSIApp.Controls
{
    public partial class CubeCanvas : UserControl
    {
        private const double CellGap = 24;
        private const double ZoomStep = 1.2;
        private const double MinimumZoom = 0.01;
        private const double MaximumZoom = 20.0;

        private readonly Dictionary<Guid, CubeTile> tiles = new();

        private readonly Dictionary<Guid, HashSet<SpectrumSelection>>
            markersByCube = new();

        private ProjectViewModel? project;
        private bool isPanning;
        private Point panStartMouse;
        private double panStartX;
        private double panStartY;

        public bool IsInteractive { get; set; } = true;

        private bool updatingToolButtons;

        public CanvasToolMode CurrentToolMode { get; private set; }
            = CanvasToolMode.NormalSelection;

        public event Action<LoadedCube, int, int>? PixelHovered;
        public event Action? PixelHoverEnded;
        public event Action<LoadedCube, int, int>? PointSpectrumRequested;
        public event Action<ImageRegionSelection>? RegionSpectrumRequested;
        public event Action<ImageRegionSelection>? RegionMaskRequested;

        public CubeCanvas()
        {
            InitializeComponent();
            DataContextChanged += CubeCanvas_DataContextChanged;
        }

        private void CubeCanvas_DataContextChanged(
            object sender,
            DependencyPropertyChangedEventArgs e)
        {
            if (project != null)
            {
                project.CanvasCubes.CollectionChanged -= CanvasCubes_CollectionChanged;
                project.Regions.CollectionChanged -= Regions_CollectionChanged;
            }

            project = DataContext as ProjectViewModel;

            if (project != null)
            {
                project.CanvasCubes.CollectionChanged += CanvasCubes_CollectionChanged;
                project.Regions.CollectionChanged += Regions_CollectionChanged;
            }

            RebuildTiles();
        }

        private void CanvasCubes_CollectionChanged(
            object? sender,
            NotifyCollectionChangedEventArgs e)
        {
            RebuildTiles();
        }

        private void RebuildTiles()
        {
            ClearTiles();

            if (project == null)
            {
                FitAll();
                return;
            }

            foreach (LoadedCube cube in project.CanvasCubes)
            {
                var tile = new CubeTile
                {
                    Cube = cube,
                    DataContext = cube
                };

                tile.ToolMode = CurrentToolMode;

                tile.RegionCreated += Tile_RegionCreated;

                foreach (ImageRegionSelection region in project.Regions
                    .Where(region => region.CubeId == cube.Id))
                {
                    tile.AddRegion(region);
                }

                tile.SetBinding(
                    CubeTile.BandIndexProperty,
                    new System.Windows.Data.Binding(
                        nameof(ProjectViewModel.CanvasBandIndex))
                    {
                        Source = project
                    });

                tile.PixelHovered += Tile_PixelHovered;
                tile.PixelHoverEnded += Tile_PixelHoverEnded;
                tile.PointSpectrumRequested += Tile_PointSpectrumRequested;
                tile.RegionDeleted += Tile_RegionDeleted;
                tile.RegionSpectrumRequested += Tile_RegionSpectrumRequested;
                tile.RegionMaskRequested += Tile_RegionMaskRequested;
                tile.RegionSelectionRequested += Tile_RegionSelectionRequested;
                tile.RegionMarqueeSelectionRequested +=
                    Tile_RegionMarqueeSelectionRequested;
                tile.RegionSelectionClearRequested +=
                    Tile_RegionSelectionClearRequested;

                tiles[cube.Id] = tile;
                TileCanvas.Children.Add(tile);

                if (markersByCube.TryGetValue(
                        cube.Id,
                        out HashSet<SpectrumSelection>? markers))
                {
                    foreach (SpectrumSelection selection in markers)
                        tile.AddSpectrumMarker(selection);
                }
            }

            LayoutTilesAndFit();
        }

        private void ClearTiles()
        {
            foreach ((Guid cubeId, CubeTile tile) in tiles)
            {
                tile.RegionCreated -= Tile_RegionCreated;
                tile.ClearRegions();

                tile.PixelHovered -= Tile_PixelHovered;
                tile.PixelHoverEnded -= Tile_PixelHoverEnded;
                tile.PointSpectrumRequested -= Tile_PointSpectrumRequested;
                tile.RegionDeleted -= Tile_RegionDeleted;
                tile.RegionSpectrumRequested -= Tile_RegionSpectrumRequested;
                tile.RegionMaskRequested -= Tile_RegionMaskRequested;
                tile.RegionSelectionRequested -= Tile_RegionSelectionRequested;
                tile.RegionMarqueeSelectionRequested -=
                    Tile_RegionMarqueeSelectionRequested;
                tile.RegionSelectionClearRequested -=
                    Tile_RegionSelectionClearRequested;

                if (markersByCube.TryGetValue(
                        cubeId,
                        out HashSet<SpectrumSelection>? markers))
                {
                    foreach (SpectrumSelection selection in markers)
                        tile.RemoveSpectrumMarker(selection);
                }
            }

            tiles.Clear();
            TileCanvas.Children.Clear();
        }

        private void Tile_PixelHovered(LoadedCube cube, int x, int y)
        {
            PixelHovered?.Invoke(cube, x, y);
        }

        private void Tile_PixelHoverEnded()
        {
            PixelHoverEnded?.Invoke();
        }

        private void Tile_PointSpectrumRequested(
            LoadedCube cube,
            int x,
            int y)
        {
            if (IsInteractive)
                PointSpectrumRequested?.Invoke(cube, x, y);
        }

        public void AddSpectrumMarker(SpectrumSelection selection)
        {
            if (!markersByCube.TryGetValue(
                    selection.CubeId,
                    out HashSet<SpectrumSelection>? markers))
            {
                markers = new HashSet<SpectrumSelection>();
                markersByCube.Add(selection.CubeId, markers);
            }

            markers.Add(selection);

            if (tiles.TryGetValue(selection.CubeId, out CubeTile? tile))
                tile.AddSpectrumMarker(selection);
        }

        public void RemoveSpectrumMarker(SpectrumSelection selection)
        {
            if (markersByCube.TryGetValue(
                    selection.CubeId,
                    out HashSet<SpectrumSelection>? markers))
            {
                markers.Remove(selection);

                if (markers.Count == 0)
                    markersByCube.Remove(selection.CubeId);
            }

            if (tiles.TryGetValue(selection.CubeId, out CubeTile? tile))
                tile.RemoveSpectrumMarker(selection);
        }

        private void ImageViewport_SizeChanged(
            object sender,
            SizeChangedEventArgs e)
        {
            LayoutTilesAndFit();
        }

        private void LayoutTilesAndFit()
        {
            if (project == null || project.CanvasCubes.Count == 0)
            {
                FitAll();
                return;
            }

            double cellWidth = project.CanvasCubes.Max(cube => cube.Width);
            double cellHeight = project.CanvasCubes.Max(cube => cube.Height);

            cellWidth = Math.Max(1, cellWidth);
            cellHeight = Math.Max(1, cellHeight);

            double viewportWidth = ImageViewport.ActualWidth;
            double viewportHeight = ImageViewport.ActualHeight;

            int columns = ChooseColumnCount(
                project.CanvasCubes.Count,
                cellWidth,
                cellHeight,
                viewportWidth,
                viewportHeight);

            int rows = (int)Math.Ceiling(
                project.CanvasCubes.Count / (double)columns);

            double gridWidth =
                columns * cellWidth + (columns + 1) * CellGap;

            double gridHeight =
                rows * cellHeight + (rows + 1) * CellGap;

            for (int index = 0; index < project.CanvasCubes.Count; index++)
            {
                LoadedCube cube = project.CanvasCubes[index];

                int column = index % columns;
                int row = index / columns;

                CubeTile tile = tiles[cube.Id];
                tile.Width = cellWidth;
                tile.Height = cellHeight;

                Canvas.SetLeft(
                    tile,
                    CellGap + column * (cellWidth + CellGap));

                Canvas.SetTop(
                    tile,
                    CellGap + row * (cellHeight + CellGap));
            }

            TileCanvas.Width = gridWidth;
            TileCanvas.Height = gridHeight;

            FitAll();
        }

        private static int ChooseColumnCount(
            int cubeCount,
            double cellWidth,
            double cellHeight,
            double viewportWidth,
            double viewportHeight)
        {
            if (cubeCount <= 1)
                return 1;

            if (viewportWidth <= 0 || viewportHeight <= 0)
                return (int)Math.Ceiling(Math.Sqrt(cubeCount));

            // Choose columns to make the grid's overall shape resemble
            // the available viewport while accounting for tile proportions.
            double estimate = Math.Sqrt(
                cubeCount *
                (viewportWidth / viewportHeight) *
                (cellHeight / cellWidth));

            return Math.Clamp(
                (int)Math.Round(estimate),
                1,
                cubeCount);
        }

        public void FitAll()
        {
            double viewportWidth = ImageViewport.ActualWidth;
            double viewportHeight = ImageViewport.ActualHeight;

            if (!ImageViewport.IsLoaded ||
                viewportWidth <= 0 ||
                viewportHeight <= 0 ||
                TileCanvas.Width <= 0 ||
                TileCanvas.Height <= 0)
            {
                return;
            }

            double scale = Math.Min(
                viewportWidth / TileCanvas.Width,
                viewportHeight / TileCanvas.Height);

            CanvasScale.ScaleX = scale;
            CanvasScale.ScaleY = scale;

            // Measure the scaled canvas from its actual position in the viewport.
            CanvasTranslation.X = 0;
            CanvasTranslation.Y = 0;

            Rect canvasBounds = TileCanvas
                .TransformToAncestor(ImageViewport)
                .TransformBounds(new Rect(
                    0,
                    0,
                    TileCanvas.Width,
                    TileCanvas.Height));

            CanvasTranslation.X =
                viewportWidth / 2 - (canvasBounds.Left + canvasBounds.Right) / 2;

            CanvasTranslation.Y =
                viewportHeight / 2 - (canvasBounds.Top + canvasBounds.Bottom) / 2;
        }

        private void FitAllButton_Click(object sender, RoutedEventArgs e)
        {
            FitAll();
        }

        private void ImageViewport_MouseWheel(
            object sender,
            MouseWheelEventArgs e)
        {
            if (TileCanvas.Width <= 0 || TileCanvas.Height <= 0)
                return;

            Point mousePosition = e.GetPosition(ImageViewport);
            double oldScale = CanvasScale.ScaleX;

            double factor = e.Delta > 0
                ? ZoomStep
                : 1.0 / ZoomStep;

            double newScale = Math.Clamp(
                oldScale * factor,
                MinimumZoom,
                MaximumZoom);

            double canvasX =
                (mousePosition.X - CanvasTranslation.X) / oldScale;

            double canvasY =
                (mousePosition.Y - CanvasTranslation.Y) / oldScale;

            CanvasScale.ScaleX = newScale;
            CanvasScale.ScaleY = newScale;

            CanvasTranslation.X = mousePosition.X - canvasX * newScale;
            CanvasTranslation.Y = mousePosition.Y - canvasY * newScale;

            e.Handled = true;
        }

        private void ImageViewport_MouseDown(
            object sender,
            MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Middle)
                return;

            isPanning = true;
            panStartMouse = e.GetPosition(ImageViewport);
            panStartX = CanvasTranslation.X;
            panStartY = CanvasTranslation.Y;

            ImageViewport.CaptureMouse();
            e.Handled = true;
        }

        private void ImageViewport_MouseMove(
            object sender,
            MouseEventArgs e)
        {
            if (!isPanning)
                return;

            Point currentMouse = e.GetPosition(ImageViewport);
            Vector delta = currentMouse - panStartMouse;

            CanvasTranslation.X = panStartX + delta.X;
            CanvasTranslation.Y = panStartY + delta.Y;

            e.Handled = true;
        }

        private void ImageViewport_MouseUp(
            object sender,
            MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Middle || !isPanning)
                return;

            isPanning = false;
            ImageViewport.ReleaseMouseCapture();
            e.Handled = true;
        }

        private void Tile_RegionCreated(ImageRegionSelection region)
        {
            if (project == null)
                return;

            project.Regions.Add(region);
            project.SelectRegion(region, addOrToggle: false);
        }

        private void Regions_CollectionChanged(
            object? sender,
            NotifyCollectionChangedEventArgs e)
        {
            if (project == null)
                return;

            foreach (CubeTile tile in tiles.Values)
                tile.ClearRegions();

            foreach (ImageRegionSelection region in project.Regions)
            {
                if (tiles.TryGetValue(region.CubeId, out CubeTile? tile))
                    tile.AddRegion(region);
            }
        }

        private void SelectionToolButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (updatingToolButtons)
                return;

            if (ReferenceEquals(sender, NormalSelectionButton))
            {
                SetToolMode(CanvasToolMode.NormalSelection);
            }
            else if (ReferenceEquals(sender, RectangleModeButton))
            {
                SetToolMode(
                    CurrentToolMode == CanvasToolMode.DrawRectangle
                        ? CanvasToolMode.NormalSelection
                        : CanvasToolMode.DrawRectangle);
            }
            else if (ReferenceEquals(sender, PolygonModeButton))
            {
                SetToolMode(
                    CurrentToolMode == CanvasToolMode.DrawPolygon
                        ? CanvasToolMode.NormalSelection
                        : CanvasToolMode.DrawPolygon);
            }
        }

        private void SetToolMode(CanvasToolMode mode)
        {
            updatingToolButtons = true;

            CurrentToolMode = mode;

            NormalSelectionButton.IsChecked =
                mode == CanvasToolMode.NormalSelection;

            RectangleModeButton.IsChecked =
                mode == CanvasToolMode.DrawRectangle;

            PolygonModeButton.IsChecked =
                mode == CanvasToolMode.DrawPolygon;

            foreach (CubeTile tile in tiles.Values)
                tile.ToolMode = mode;

            updatingToolButtons = false;
        }

        private void Tile_RegionDeleted(ImageRegionSelection region)
        {
            project?.RemoveRegion(region);
        }

        private void Tile_RegionSpectrumRequested(ImageRegionSelection region)
        {
            RegionSpectrumRequested?.Invoke(region);
        }

        private void Tile_RegionMaskRequested(ImageRegionSelection region)
        {
            RegionMaskRequested?.Invoke(region);
        }

        private void Tile_RegionSelectionRequested(
            ImageRegionSelection region,
            bool addOrToggle)
        {
            project?.SelectRegion(region, addOrToggle);
        }

        private void Tile_RegionMarqueeSelectionRequested(
            IReadOnlyList<ImageRegionSelection> regions,
            bool addToExisting)
        {
            project?.SelectRegions(regions, addToExisting);
        }

        private void Tile_RegionSelectionClearRequested()
        {
            project?.ClearRegionSelection();
        }
    }
}
