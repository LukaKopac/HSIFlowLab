using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;

namespace HSIApp.Models
{
    public enum ImageRegionShape
    {
        Rectangle,
        Polygon
    }

    /// <summary>
    /// A reusable image region stored in the pixel coordinates of one cube.
    /// Vertices use pixel-edge coordinates: X ranges from 0 to image width,
    /// and Y ranges from 0 to image height.
    /// </summary>
    public sealed class ImageRegionSelection : INotifyPropertyChanged
    {
        private Point[] vertices = Array.Empty<Point>();
        private bool isSelected;
        private bool isLocked;

        public Guid Id { get; } = Guid.NewGuid();

        public Guid CubeId { get; init; }

        public ImageRegionShape Shape { get; init; }
        public bool IsSelected
        {
            get => isSelected;
            set
            {
                if (isSelected == value)
                    return;

                isSelected = value;
                OnPropertyChanged();
            }
        }

        public bool IsLocked
        {
            get => isLocked;
            set
            {
                if (isLocked == value)
                    return;

                isLocked = value;
                OnPropertyChanged();
            }
        }

        public IReadOnlyList<Point> Vertices => vertices;

        public Rect Bounds
        {
            get
            {
                if (vertices.Length == 0)
                    return Rect.Empty;

                double left = vertices.Min(point => point.X);
                double top = vertices.Min(point => point.Y);
                double right = vertices.Max(point => point.X);
                double bottom = vertices.Max(point => point.Y);

                return new Rect(
                    left,
                    top,
                    right - left,
                    bottom - top);
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public void SetVertices(IEnumerable<Point> newVertices)
        {
            ArgumentNullException.ThrowIfNull(newVertices);

            vertices = newVertices.ToArray();

            OnPropertyChanged(nameof(Vertices));
            OnPropertyChanged(nameof(Bounds));
        }

        private void OnPropertyChanged(
            [CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(
                this,
                new PropertyChangedEventArgs(propertyName));
        }
    }
}
