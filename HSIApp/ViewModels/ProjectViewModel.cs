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
                Regions.Remove(region);
            }

            if (!wasActive)
                return;

            ActiveCube =
                Cubes.Count == 0
                    ? null
                    : Cubes[Math.Min(index, Cubes.Count - 1)];
        }
    }
}
