using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using PixelDock.Models;
using PixelDock.Services;

namespace PixelDock;

/// <summary>Xem ảnh lớn: one photo at a time with a filmstrip, like / delete marks, rotate, shooting data.</summary>
public partial class PhotoPreviewWindow : Window
{
    private const double MinZoom = 1.0;
    private const double MaxZoom = 6.0;
    private const double ZoomStep = 0.15;

    private readonly ObservableCollection<PhotoItem> _photos;
    private readonly Key _likeKey;
    private readonly Key _markDeleteKey;
    private PhotoItem? _current;

    /// <summary>The photo shown when the window closed, so the grid can select it.</summary>
    public PhotoItem? LastPhoto => _current;

    public PhotoPreviewWindow(ObservableCollection<PhotoItem> photos, int startIndex, AppSettings settings)
    {
        InitializeComponent();

        _photos = photos;
        _likeKey = Enum.TryParse<Key>(settings.LikeKeyName, out var likeKey) ? likeKey : Key.D;
        _markDeleteKey = Enum.TryParse<Key>(settings.MarkDeleteKeyName, out var markDeleteKey) ? markDeleteKey : Key.F;
        TextLikeKey.Text = settings.LikeKeyName;
        TextDeleteKey.Text = settings.MarkDeleteKeyName;

        FilmstripListBox.ItemsSource = _photos;
        if (_photos.Count > 0)
        {
            FilmstripListBox.SelectedIndex = Math.Clamp(startIndex, 0, _photos.Count - 1);
        }

        Closed += (_, _) =>
        {
            if (_current != null)
            {
                _current.PropertyChanged -= Current_PropertyChanged;
            }
        };
    }

    private void FilmstripListBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (FilmstripListBox.SelectedItem is not PhotoItem photo)
        {
            return;
        }

        if (_current != null)
        {
            _current.PropertyChanged -= Current_PropertyChanged;
        }
        _current = photo;
        _current.PropertyChanged += Current_PropertyChanged;

        FilmstripListBox.ScrollIntoView(photo);
        TextFileName.Text = photo.FileName;
        TextPosition.Text = $"{FilmstripListBox.SelectedIndex + 1} / {_photos.Count}";
        ButtonPrev.IsEnabled = FilmstripListBox.SelectedIndex > 0;
        ButtonNext.IsEnabled = FilmstripListBox.SelectedIndex < _photos.Count - 1;
        UpdateMarks();
        ResetZoom();

        _ = LoadBigImageAsync(photo);
        if (ExifPanel.Visibility == Visibility.Visible)
        {
            _ = LoadExifInfoAsync(photo);
        }
    }

    private void Current_PropertyChanged(object? sender, PropertyChangedEventArgs e) => UpdateMarks();

    private void UpdateMarks()
    {
        if (_current == null)
        {
            return;
        }

        ToggleLike.IsChecked = _current.IsLiked;
        ToggleLike.Background = _current.IsLiked ? (System.Windows.Media.Brush)FindResource("Brush.AccentSoft") : System.Windows.Media.Brushes.Transparent;
        IconLike.Fill = _current.IsLiked ? (System.Windows.Media.Brush)FindResource("Brush.Accent") : null;
        ToggleDelete.IsChecked = _current.IsMarkedForDelete;
        ToggleDelete.Background = _current.IsMarkedForDelete ? (System.Windows.Media.Brush)FindResource("Brush.DangerPressed") : System.Windows.Media.Brushes.Transparent;
        BadgeLiked.Visibility = _current.IsLiked ? Visibility.Visible : Visibility.Collapsed;
        BadgeDelete.Visibility = _current.IsMarkedForDelete ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task LoadBigImageAsync(PhotoItem photo)
    {
        BigImage.Source = photo.Thumbnail; // instant low-res placeholder while the full preview decodes
        TextNoPreview.Visibility = Visibility.Collapsed;
        BigImage.Visibility = Visibility.Visible;

        var bitmap = await Task.Run(() => PhotoViewerService.TryLoadThumbnail(photo.FullPath, decodePixelWidth: 1920));

        // The selection may have moved on to another photo while this was loading.
        if (_current != photo)
        {
            return;
        }

        if (bitmap != null)
        {
            BigImage.Source = bitmap;
        }
        else if (photo.Thumbnail == null)
        {
            BigImage.Visibility = Visibility.Collapsed;
            TextNoPreview.Visibility = Visibility.Visible;
        }
    }

    private async Task LoadExifInfoAsync(PhotoItem photo)
    {
        var info = await Task.Run(() => ExifInfoService.ReadShotInfo(photo.FullPath));
        if (_current != photo)
        {
            return;
        }

        TextShutter.Text = info.Shutter ?? "—";
        TextAperture.Text = info.Aperture ?? "—";
        TextIso.Text = info.Iso ?? "—";
        TextFocal.Text = info.FocalLength ?? "—";
        TextCamera.Text = info.Camera ?? "—";
        TextTakenAt.Text = info.TakenAt ?? "—";
        TextDimensions.Text = info.Width != null ? $"{info.Width} × {info.Height}" : "—";
    }

    private void ToggleExif_Click(object sender, RoutedEventArgs e) => FlipExif();

    private void FlipExif()
    {
        var show = ExifPanel.Visibility != Visibility.Visible;
        ExifPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        ToggleExif.IsChecked = show;
        ToggleExif.Background = show ? (System.Windows.Media.Brush)FindResource("Brush.CanvasBackground") : System.Windows.Media.Brushes.Transparent;
        if (show && _current != null)
        {
            _ = LoadExifInfoAsync(_current);
        }
    }

    private void ToggleLike_Click(object sender, RoutedEventArgs e) => FlipLike();

    private void ToggleDelete_Click(object sender, RoutedEventArgs e) => ToggleMarkForDelete();

    private void ButtonRotateCcw_Click(object sender, RoutedEventArgs e) => _ = RotateCurrentPhotoAsync(-90);

    private void ButtonRotateCw_Click(object sender, RoutedEventArgs e) => _ = RotateCurrentPhotoAsync(90);

    private async Task RotateCurrentPhotoAsync(int angleDegrees)
    {
        if (_current is not PhotoItem photo)
        {
            return;
        }

        var extension = System.IO.Path.GetExtension(photo.FullPath).ToLowerInvariant();
        if (!ImageRotationService.RotatableExtensions.Contains(extension))
        {
            System.Windows.MessageBox.Show(this,
                "Không thể xoay trực tiếp file RAW (NEF/CR2/CR3/DNG) vì sẽ làm mất dữ liệu gốc.",
                "Không hỗ trợ", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            await Task.Run(() => ImageRotationService.RotateAndSave(photo.FullPath, angleDegrees));
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(this, $"Không thể xoay ảnh: {ex.Message}", "Lỗi",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        photo.Thumbnail = await Task.Run(() => PhotoViewerService.TryLoadThumbnail(photo.FullPath, 320));
        await LoadBigImageAsync(photo);
        if (ExifPanel.Visibility == Visibility.Visible)
        {
            await LoadExifInfoAsync(photo);
        }
    }

    private void ResetZoom()
    {
        ImageScaleTransform.ScaleX = 1;
        ImageScaleTransform.ScaleY = 1;
    }

    private void ImageArea_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        var newScale = Math.Clamp(ImageScaleTransform.ScaleX + (e.Delta > 0 ? ZoomStep : -ZoomStep), MinZoom, MaxZoom);
        ImageScaleTransform.ScaleX = newScale;
        ImageScaleTransform.ScaleY = newScale;
        e.Handled = true;
    }

    private void ButtonPrev_Click(object sender, RoutedEventArgs e) => GoToPrevious();

    private void ButtonNext_Click(object sender, RoutedEventArgs e) => GoToNext();

    private void GoToPrevious()
    {
        if (FilmstripListBox.SelectedIndex > 0)
        {
            FilmstripListBox.SelectedIndex--;
        }
    }

    private void GoToNext()
    {
        if (FilmstripListBox.SelectedIndex < _photos.Count - 1)
        {
            FilmstripListBox.SelectedIndex++;
        }
    }

    private void FlipLike()
    {
        if (_current != null)
        {
            _current.IsLiked = !_current.IsLiked;
        }
    }

    private void ToggleMarkForDelete()
    {
        if (_current != null)
        {
            _current.IsMarkedForDelete = !_current.IsMarkedForDelete;
        }
    }

    private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        var modifiers = Keyboard.Modifiers;

        if (modifiers == ModifierKeys.None && e.Key == _likeKey)
        {
            FlipLike();
            e.Handled = true;
            return;
        }

        if (modifiers == ModifierKeys.None && e.Key == _markDeleteKey)
        {
            ToggleMarkForDelete();
            e.Handled = true;
            return;
        }

        if (modifiers.HasFlag(ModifierKeys.Control) && e.Key == Key.OemComma)
        {
            _ = RotateCurrentPhotoAsync(-90);
            e.Handled = true;
            return;
        }

        if (modifiers.HasFlag(ModifierKeys.Control) && e.Key == Key.OemPeriod)
        {
            _ = RotateCurrentPhotoAsync(90);
            e.Handled = true;
            return;
        }

        switch (e.Key)
        {
            case Key.Left:
                GoToPrevious();
                e.Handled = true;
                break;
            case Key.Right:
                GoToNext();
                e.Handled = true;
                break;
            case Key.I when modifiers == ModifierKeys.None:
                FlipExif();
                e.Handled = true;
                break;
            case Key.Escape:
                Close();
                e.Handled = true;
                break;
        }
    }

    private void ButtonClose_Click(object sender, RoutedEventArgs e) => Close();
}
