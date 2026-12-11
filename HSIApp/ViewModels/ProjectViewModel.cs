using HSIApp.Models;
using System;
using System.Collections.ObjectModel;
using System.Linq;

namespace HSIApp.ViewModels
{
    public class ProjectViewModel : ViewModelBase
    {
        private LoadedCube? activeCube;

        public ObservableCollection<LoadedCube> Cubes { get; } = new();

        public ObservableCollection<LoadedCube> CanvasCubes { get; } = new();

        public ObservableCollection<ImageRegionSelection> Regions { get; } = new();

        public ObservableCollection<ImageRegionSelection> SelectedRegions { get; } = new();

        private int canvasBandIndex;

        public int CanvasBandIndex
        {
            get => canvasBandIndex;
            set => SetProperty(ref canvasBandIndex, value);
        }

        public LoadedCube? ActiveCube
        {
            get => activeCube;
            set
            {
                if (SetProperty(ref activeCube, value))
                {
                    OnPropertyChanged(nameof(Status));
                }
            }
        }

        public string Status =>
            ActiveCube == null
                ? "No cube loaded"
                : $"Active: {ActiveCube.DisplayName}";

        public LoadedCube? FindByPath(string sourcePath)
        {
            return Cubes.FirstOrDefault(cube =>
                string.Equals(
                    cube.SourcePath,
                    sourcePath,
                    StringComparison.OrdinalIgnoreCase));
        }

        public void AddCube(LoadedCube cube)
        {
            Cubes.Add(cube);

            if (CanvasCubes.Count == 0 ||
                HaveMatchingWavelengths(CanvasCubes[0], cube))
            {
                CanvasCubes.Add(cube);
            }

            ActiveCube = cube;
        }

        public bool ToggleCanvasCube(LoadedCube cube)
        {
            if (!Cubes.Contains(cube))
                return false;

            if (CanvasCubes.Contains(cube))
            {
                CanvasCubes.Remove(cube);
                return false;
            }

            if (CanvasCubes.Count > 0 &&
                !HaveMatchingWavelengths(CanvasCubes[0], cube))
            {
                return false;
            }

            CanvasCubes.Add(cube);
            return true;
        }

        private static bool HaveMatchingWavelengths(
            LoadedCube first,
            LoadedCube second)
        {
            double[] firstWavelengths = first.Cube.Metadata.Wavelengths;
            double[] secondWavelengths = second.Cube.Metadata.Wavelengths;

            return firstWavelengths.Length == secondWavelengths.Length &&
                   firstWavelengths.SequenceEqual(secondWavelengths);
        }

        public void RemoveCube(LoadedCube cube)
        {
            int index = Cubes.IndexOf(cube);

            if (index < 0)
                return;

            bool wasActive = ActiveCube == cube;

            Cubes.Remove(cube);
            CanvasCubes.Remove(cube);

            foreach (ImageRegionSelection region in Regions
                .Where(region => region.CubeId == cube.Id)
                .ToList())
            {
                RemoveRegion(region);
            }

            if (!wasActive)
                return;

            ActiveCube =
                Cubes.Count == 0
                    ? null
                    : Cubes[Math.Min(index, Cubes.Count - 1)];
        }

        public void ClearRegionSelection()
        {
            foreach (ImageRegionSelection region in SelectedRegions.ToList())
                region.IsSelected = false;

            SelectedRegions.Clear();
        }

        public void SelectRegion(
            ImageRegionSelection region,
            bool addOrToggle)
        {
            if (!Regions.Contains(region))
                return;

            if (!addOrToggle)
            {
                bool alreadySelected = SelectedRegions.Contains(region);
                ClearRegionSelection();

                if (alreadySelected)
                {
                    region.IsSelected = true;
                    SelectedRegions.Add(region);
                }
                else
                {
                    region.IsSelected = true;
                    SelectedRegions.Add(region);
                }

                return;
            }

            if (SelectedRegions.Remove(region))
            {
                region.IsSelected = false;
            }
            else
            {
                region.IsSelected = true;
                SelectedRegions.Add(region);
            }
        }

        public void SelectRegions(
            IEnumerable<ImageRegionSelection> regions,
            bool addToExisting)
        {
            if (!addToExisting)
                ClearRegionSelection();

            foreach (ImageRegionSelection region in regions.Distinct())
            {
                if (Regions.Contains(region) &&
                    !SelectedRegions.Contains(region))
                {
                    region.IsSelected = true;
                    SelectedRegions.Add(region);
                }
            }
        }

        public void RemoveRegion(ImageRegionSelection region)
        {
            if (SelectedRegions.Remove(region))
                region.IsSelected = false;

            Regions.Remove(region);
        }
    }
}
