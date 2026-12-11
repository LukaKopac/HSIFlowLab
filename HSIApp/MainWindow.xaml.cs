using HSIApp.Models;
using HSIApp.Controls;
using HSIApp.ViewModels;
using HSIApp.Windows;
using Microsoft.Win32;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Windows.Media.Media3D;
using System.ComponentModel;
using System.Linq;
using HSIDataKit.Models;
using System.Windows.Controls.Primitives;

namespace HSIApp
{
    public partial class MainWindow : Window
    {

        private readonly ProjectViewModel project = new();

        private HsiCube? currentCube => project.ActiveCube?.Cube;
        private List<SpectrumSelection> selectedSpectra = new();
        private int spectrumAveragingSize = 5;
        private int nextSpectrumId = 1;

        private readonly Color[] spectrumColors =
        {
            Color.Red,
            Color.Blue,
            Color.Green,
            Color.Orange,
            Color.Purple,
            Color.Brown,
            Color.Cyan,
            Color.Magenta
        };

        public MainWindow()
        {
            InitializeComponent();

            CubeCanvasView.DataContext = project;

            DataContext = project;

            project.CanvasCubes.CollectionChanged +=
                (_, _) => RefreshBandControls();

            project.PropertyChanged += Project_PropertyChanged;

            CubeCanvasView.PixelHovered += CubeCanvas_PixelHovered;
            CubeCanvasView.PixelHoverEnded += CubeCanvas_PixelHoverEnded;
            CubeCanvasView.PointSpectrumRequested +=
                CubeCanvas_PointSpectrumRequested;
            CubeCanvasView.IsInteractive = Spectrum.IsInteractive;

            CubeCanvasView.RegionSpectrumRequested +=
                CubeCanvas_RegionSpectrumRequested;

            CubeCanvasView.RegionMaskRequested +=
                CubeCanvas_RegionMaskRequested;

            Spectrum.InteractiveChanged +=
                Spectrum_InteractiveChanged;

            SpectrumManager.SpectrumSelectionChanged +=
                SpectrumManager_SpectrumSelectionChanged;

            SpectrumManager.SaveSpectraRequested +=
                SpectrumManager_SaveSpectraRequested;
            
            SpectrumManager.SpectrumRemoved +=
                SpectrumManager_SpectrumRemoved;

            RefreshBandControls();
        }

        private void Project_PropertyChanged(
            object? sender,
            PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(ProjectViewModel.ActiveCube))
                return;

            Spectrum.ClearCursorSpectrum();
        }
        
        private void OpenCube_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "Select hyperspectra cube",
                Filter = "RAW files (*.raw)|*.raw|All files (*.*)|*.*"
            };

            if (dialog.ShowDialog() != true)
                return;

            try
            {
                string sourcePath = Path.GetFullPath(dialog.FileName);

                LoadedCube? existingCube = project.FindByPath(sourcePath);

                if (existingCube != null)
                {
                    project.ActiveCube = existingCube;
                    return;
                }

                HsiCube cube = HsiLoader.Load(sourcePath);

                project.AddCube(new LoadedCube
                {
                    SourcePath = sourcePath,
                    Cube = cube
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"Failed to load cube:\n{ex.Message}",
                    "Load Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void CubeCanvas_PixelHovered(LoadedCube cube, int x, int y)
        {
            float[] spectrum = cube.Cube.GetAverageSpectrum(
                y,
                x,
                spectrumAveragingSize);

            Spectrum.DisplaySpectrum(
                cube.Cube.Metadata.Wavelengths,
                spectrum,
                x,
                y);
        }

        private void CubeCanvas_PixelHoverEnded()
        {
            Spectrum.ClearCursorSpectrum();
        }

        private void CubeCanvas_PointSpectrumRequested(LoadedCube cube, int x, int y)
        {
            float[] spectrum = cube.Cube.GetAverageSpectrum(
                y,
                x,
                spectrumAveragingSize);

            SpectrumSelection selection = new SpectrumSelection
            {
                Id = nextSpectrumId,
                CubeId = cube.Id,
                Name = $"Spectrum {nextSpectrumId}",
                X = x,
                Y = y,
                Kind = SpectrumSelectionKind.AreaAverage,
                Width = spectrumAveragingSize,
                Height = spectrumAveragingSize,
                Wavelengths = cube.Cube.Metadata.Wavelengths,
                Spectrum = spectrum,
                Color = spectrumColors[(nextSpectrumId - 1) % spectrumColors.Length]
            };

            nextSpectrumId++;

            selectedSpectra.Add(selection);
            SpectrumManager.AddSpectrum(selection);
            Spectrum.AddSelectedSpectrum(selection);

            CubeCanvasView.AddSpectrumMarker(selection);
        }

        private void SpectrumManager_SpectrumSelectionChanged(
            SpectrumSelection selection,
            bool selected)
        {
            Spectrum.SetSpectrumSelected(
                selection,
                selected);
        }

        private void SpectrumManager_SpectrumRemoved(
            SpectrumSelection selection)
        {
            Spectrum.RemoveSelectedSpectrum(selection);

            selectedSpectra.Remove(selection);

            CubeCanvasView.RemoveSpectrumMarker(selection);
        }

        private void SpectrumManager_SaveSpectraRequested(
            IList<SpectrumSelection> selections)
        {
            if (selections == null || selections.Count == 0)
                return;

            // Validate that all spectra use the same wavelength axis
            var referenceWavelengths = selections[0].Wavelengths;

            for (int s = 0; s < selections.Count; s++)
            {
                var selection = selections[s];

                if (selection.Wavelengths.Length != selection.Spectrum.Length)
                {
                    MessageBox.Show(
                        $"Spectrum \"{selection.Name}\" has a different number " +
                        "of wavelengths and reflectance values.",
                        "Cannot Save Spectra",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);

                    return;
                }

                if (selection.Wavelengths.Length != referenceWavelengths.Length)
                {
                    MessageBox.Show(
                        $"Spectrum \"{selection.Name}\" has a different number " +
                        "of wavelengths than the other spectra.",
                        "Cannot Save Spectra",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);

                    return;
                }

                for (int i = 0;  i < referenceWavelengths.Length; i++)
                {
                    if (Math.Abs(
                        selection.Wavelengths[i] - referenceWavelengths[i])
                        > 1e-6)
                    {
                        MessageBox.Show(
                            $"Spectrum \"{selection.Name}\" does not use the " +
                            "same wavelength axis as the other spectra.",
                            "Cannot Save Spectra",
                            MessageBoxButton.OK,
                            MessageBoxImage.Warning);

                        return;
                    }
                }
            }

            var dialog = new SaveFileDialog
            {
                Title = "Save spectra",
                Filter = "CSV files (*.csv)|*.csv",
                DefaultExt = ".csv",
                FileName = "spectra.csv"
            };

            if (dialog.ShowDialog() != true)
                return;

            try
            {
                using var writer = new StreamWriter(dialog.FileName);

                // Header
                writer.Write("Wavelength");

                foreach (var selection in selections)
                {
                    writer.Write(",");
                    writer.Write(CsvEscape(selection.Name));
                }

                writer.WriteLine();

                // Data
                for (int i = 0; i < referenceWavelengths.Length; i++)
                {
                    writer.Write(
                        referenceWavelengths[i]
                            .ToString(CultureInfo.InvariantCulture));

                    foreach (var selection in selections)
                    {
                        writer.Write(",");
                        writer.Write(
                            selection.Spectrum[i]
                                .ToString(CultureInfo.InvariantCulture));
                    }

                    writer.WriteLine();
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"Failed to save spectra:\n{ex.Message}",
                    "Save Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private static string CsvEscape(string value)
        {
            return $"\"{value.Replace("\"", "\"\"")}\"";
        }

        private void Spectrum_InteractiveChanged(bool interactive)
        {
            CubeCanvasView.IsInteractive = interactive;
        }

        private void ToggleCanvasCube_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not MenuItem { DataContext: LoadedCube cube })
                return;

            bool wasOnCanvas = project.CanvasCubes.Contains(cube);
            bool isOnCanvas = project.ToggleCanvasCube(cube);

            // false can mean the cube was removed or that an add was rejected.
            // Only the rejected-add case needs the incompatibility message.
            if (!wasOnCanvas && !isOnCanvas)
            {
                MessageBox.Show(
                    "This cube cannot be added because its wavelength array " +
                    "does not exactly match the cubes already on the canvas.",
                    "Incompatible wavelengths",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
        }

        private void CubeInfo_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not MenuItem { DataContext: LoadedCube cube })
                return;

            var window = new CubeInfoWindow(cube)
            {
                Owner = this
            };

            window.ShowDialog();
        }

        private void RemoveCube_Click(Object sender, RoutedEventArgs e)
        {
            if (sender is not MenuItem { DataContext: LoadedCube cube })
                return;

            List<SpectrumSelection> spectraToRemove = selectedSpectra
                .Where(selection => selection.CubeId == cube.Id)
                .ToList();

            string message =
                spectraToRemove.Count == 0
                ? $"Remove '{cube.DisplayName}' from this project?"
                : $"Remove '{cube.DisplayName}' and its " +
                  $"{spectraToRemove.Count} associated spectra?";

            if (MessageBox.Show(
                    message,
                    "Remove cube",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning) != MessageBoxResult.Yes)
            {
                return;
            }

            foreach (SpectrumSelection selection in spectraToRemove)
            {
                SpectrumManager.RemoveSpectrum(selection);
                Spectrum.RemoveSelectedSpectrum(selection);

                selectedSpectra.Remove(selection);
            }

            project.RemoveCube(cube);
        }

        private void SharedBandSlider_ValueChanged(
            object sender,
            RoutedPropertyChangedEventArgs<double> e)
        {
            if (!IsInitialized)
                return;

            project.CanvasBandIndex = (int)SharedBandSlider.Value;
            UpdateCurrentWavelengthLabel();
        }

        private void CanvasToggle_Loaded(object sender, RoutedEventArgs e)
        {
            if (sender is not ToggleButton button ||
                button.DataContext is not LoadedCube cube)
            {
                return;
            }

            UpdateCanvasToggle(button, project.CanvasCubes.Contains(cube));
        }

        private static void UpdateCanvasToggle(
            ToggleButton button,
            bool isOnCanvas)
        {
            button.IsChecked = isOnCanvas;
            button.Content = isOnCanvas ? "✓" : "+";
            button.ToolTip = isOnCanvas
                ? "On canvas — click to remove"
                : "Off canvas — click to add";
        }

        private void CubeContextMenu_Opened(
            object sender,
            RoutedEventArgs e)
        {
            if (sender is not ContextMenu menu ||
                menu.DataContext is not LoadedCube cube)
            {
                return;
            }

            MenuItem? canvasItem = menu.Items
                .OfType<MenuItem>()
                .FirstOrDefault(item =>
                    Equals(item.Tag, "CanvasMembership"));

            if (canvasItem == null)
                return;

            bool isOnCanvas = project.CanvasCubes.Contains(cube);

            canvasItem.Header = isOnCanvas
                ? "Remove from canvas"
                : "Add to canvas";

            canvasItem.Icon = new TextBlock
            {
                Text = isOnCanvas ? "✓" : "+",
                FontWeight = FontWeights.Bold,
                Width = 18,
                TextAlignment = TextAlignment.Center
            };
        }

        private void RefreshBandControls()
        {
            LoadedCube? cube = project.CanvasCubes.FirstOrDefault();

            if (cube == null)
            {
                SharedBandSlider.Minimum = 0;
                SharedBandSlider.Maximum = 0;
                SharedBandSlider.Value = 0;

                project.CanvasBandIndex = 0;

                MinimumWavelengthLabel.Text = "Min: —";
                MaximumWavelengthLabel.Text = "Max: —";
                CurrentWavelengthLabel.Text = "No canvas cubes";

                SharedBandSlider.IsEnabled = false;
                PreviousBandButton.IsEnabled = false;
                NextBandButton.IsEnabled = false;
                return;
            }

            double[] wavelengths = cube.Cube.Metadata.Wavelengths;
            int usableBandCount = Math.Min(cube.BandCount, wavelengths.Length);

            if (usableBandCount == 0)
            {
                SharedBandSlider.Minimum = 0;
                SharedBandSlider.Maximum = 0;
                SharedBandSlider.Value = 0;

                MinimumWavelengthLabel.Text = "Min: unavailable";
                MaximumWavelengthLabel.Text = "Max: unavailable";
                CurrentWavelengthLabel.Text = "Wavelength data unavailable";

                SharedBandSlider.IsEnabled = false;
                PreviousBandButton.IsEnabled = false;
                NextBandButton.IsEnabled = false;
                return;
            }

            int maximumBandIndex = usableBandCount - 1;

            SharedBandSlider.Minimum = 0;
            SharedBandSlider.Maximum = maximumBandIndex;
            SharedBandSlider.Value = Math.Clamp(
                project.CanvasBandIndex,
                0,
                maximumBandIndex);

            project.CanvasBandIndex = (int)SharedBandSlider.Value;

            MinimumWavelengthLabel.Text =
                $"Min: {wavelengths[0]:F1} nm";

            MaximumWavelengthLabel.Text =
                $"Max: {wavelengths[maximumBandIndex]:F1} nm";

            SharedBandSlider.IsEnabled = true;

            UpdateCurrentWavelengthLabel();
        }

        private void UpdateCurrentWavelengthLabel()
        {
            LoadedCube? cube = project.CanvasCubes.FirstOrDefault();

            if (cube == null)
            {
                CurrentWavelengthLabel.Text = "No canvas cubes";
                PreviousBandButton.IsEnabled = false;
                NextBandButton.IsEnabled = false;
                return;
            }

            double[] wavelengths = cube.Cube.Metadata.Wavelengths;
            int bandIndex = (int)SharedBandSlider.Value;

            if (bandIndex < 0 || bandIndex >= wavelengths.Length)
            {
                CurrentWavelengthLabel.Text = "Wavelength unavailable";
                PreviousBandButton.IsEnabled = false;
                NextBandButton.IsEnabled = false;
                return;
            }

            CurrentWavelengthLabel.Text =
                $"Band {bandIndex}: {wavelengths[bandIndex]:F1} nm";

            PreviousBandButton.IsEnabled = bandIndex > 0;
            NextBandButton.IsEnabled =
                bandIndex < SharedBandSlider.Maximum;
        }

        private void MoveBand(int offset)
        {
            SharedBandSlider.Value = Math.Clamp(
                SharedBandSlider.Value + offset,
                SharedBandSlider.Minimum,
                SharedBandSlider.Maximum);
        }

        private void PreviousBand_Click(object sender, RoutedEventArgs e)
        {
            MoveBand(-1);
        }

        private void NextBand_Click(object sender, RoutedEventArgs e)
        {
            MoveBand(1);
        }

        private void CubeCanvas_RegionSpectrumRequested(
            ImageRegionSelection region)
        {
            LoadedCube? cube = project.Cubes
                .FirstOrDefault(candidate => candidate.Id == region.CubeId);

            if (cube == null ||
                region.Shape != ImageRegionShape.Rectangle ||
                region.Bounds.IsEmpty)
            {
                return;
            }

            int x = Math.Clamp(
                (int)Math.Floor(region.Bounds.Left),
                0,
                cube.Width - 1);

            int y = Math.Clamp(
                (int)Math.Floor(region.Bounds.Top),
                0,
                cube.Height - 1);

            int width = Math.Clamp(
                (int)Math.Ceiling(region.Bounds.Right) - x,
                1,
                cube.Width - x);

            int height = Math.Clamp(
                (int)Math.Ceiling(region.Bounds.Bottom) - y,
                1,
                cube.Height - y);

            float[] spectrum = cube.Cube.GetAverageRectangleSpectrum(
                x,
                y,
                width,
                height);

            SpectrumSelection selection = new SpectrumSelection
            {
                Id = nextSpectrumId,
                CubeId = cube.Id,
                Name = $"Rectangle {nextSpectrumId} ({width} × {height})",
                X = x,
                Y = y,
                Kind = SpectrumSelectionKind.Rectangle,
                Width = width,
                Height = height,
                Wavelengths = cube.Cube.Metadata.Wavelengths,
                Spectrum = spectrum,
                Color = spectrumColors[(nextSpectrumId - 1) % spectrumColors.Length]
            };

            nextSpectrumId++;

            selectedSpectra.Add(selection);
            SpectrumManager.AddSpectrum(selection);
            Spectrum.AddSelectedSpectrum(selection);
            CubeCanvasView.AddSpectrumMarker(selection);
        }

        private void CubeCanvas_RegionMaskRequested(ImageRegionSelection region)
        {
            MessageBox.Show(
                "The region is ready for masking. The masking operation will be added next.",
                "Region selected",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
    }
}