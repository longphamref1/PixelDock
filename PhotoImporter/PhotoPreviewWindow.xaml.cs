using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using PhotoImporter.Models;
using PhotoImporter.Services;

namespace PhotoImporter;

public partial class PhotoPreviewWindow : Window
{
    private const double MinZoom = 1.0;
    private const double MaxZoom = 6.0;
    private const double ZoomStep = 0.15;

    private readonly ObservableCollection<PhotoItem> _photos;
    private readonly AppSettings _settings;
    private readonly Key _likeKey;
    private readonly Key _markDeleteKey;

    public PhotoPreviewWindow(ObservableCollection<PhotoItem> photos, int startIndex)
    {
        InitializeComponent();

        _photos = photos;
        _settings = AppSettings.Load();
        _likeKey = Enum.TryParse<Key>(_settings.LikeKeyName, out var likeKey) ? likeKey : Key.D;
        _markDeleteKey = Enum.TryParse<Key>(_settings.MarkDeleteKeyName, out var markDeleteKey) ? markDeleteKey : Key.F;

        TextKeyHints.Text = $"❤ [{_likeKey}] Thích ảnh    🗑 [{_markDeleteKey}] Đánh dấu xóa    ‹ › Chuyển ảnh    Esc Đóng";

        FilmstripListBox.ItemsSource = _photos;

        if (_photos.Count > 0)
        {
            FilmstripListBox.SelectedIndex = Math.Clamp(startIndex, 0, _photos.Count - 1);
        }
    }

    private void FilmstripListBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (FilmstripListBox.SelectedItem is not PhotoItem photo)
        {
            return;
        }

        FilmstripListBox.ScrollIntoView(photo);
        TextFileName.Text = photo.FileName;
        TextPosition.Text = $"{FilmstripListBox.SelectedIndex + 1} / {_photos.Count} · {photo.RelativeFolder}";
        BadgePanel.DataContext = photo;
        ResetZoom();

        _ = LoadBigImageAsync(photo);

        if (ExifPanel.Visibility == Visibility.Visible)
        {
            _ = LoadExifInfoAsync(photo);
        }
    }

    private async Task LoadBigImageAsync(PhotoItem photo)
    {
        BigImage.Source = null;
        TextNoPreview.Visibility = Visibility.Collapsed;

        var bitmap = await Task.Run(() => PhotoViewerService.TryLoadThumbnail(photo.FullPath, decodePixelWidth: 1920));

        // The selection may have moved on to another photo while this was loading.
        if (FilmstripListBox.SelectedItem != photo)
        {
            return;
        }

        if (bitmap != null)
        {
            BigImage.Source = bitmap;
            BigImage.Visibility = Visibility.Visible;
            TextNoPreview.Visibility = Visibility.Collapsed;
        }
        else
        {
            BigImage.Visibility = Visibility.Collapsed;
            TextNoPreview.Visibility = Visibility.Visible;
        }
    }

    private async Task LoadExifInfoAsync(PhotoItem photo)
    {
        var fields = await Task.Run(() => ExifInfoService.BuildSummary(photo.FullPath));

        // The selection may have moved on to another photo while this was loading.
        if (FilmstripListBox.SelectedItem != photo)
        {
            return;
        }

        if (BigImage.Source is System.Windows.Media.Imaging.BitmapSource bitmapSource)
        {
            fields.Add(new ExifField
            {
                Label = "Kích thước",
                Value = $"{bitmapSource.PixelWidth} x {bitmapSource.PixelHeight} px"
            });
        }

        ExifItemsControl.ItemsSource = fields;
    }

    private void ButtonToggleExif_Click(object sender, RoutedEventArgs e)
    {
        if (ExifPanel.Visibility == Visibility.Visible)
        {
            ExifPanel.Visibility = Visibility.Collapsed;
            return;
        }

        ExifPanel.Visibility = Visibility.Visible;
        if (FilmstripListBox.SelectedItem is PhotoItem photo)
        {
            _ = LoadExifInfoAsync(photo);
        }
    }

    private void ButtonRotateCcw_Click(object sender, RoutedEventArgs e) => _ = RotateCurrentPhotoAsync(-90);

    private void ButtonRotateCw_Click(object sender, RoutedEventArgs e) => _ = RotateCurrentPhotoAsync(90);

    private async Task RotateCurrentPhotoAsync(int angleDegrees)
    {
        if (FilmstripListBox.SelectedItem is not PhotoItem photo)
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

        photo.Thumbnail = await Task.Run(() => PhotoViewerService.TryLoadThumbnail(photo.FullPath));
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

    private void ImageArea_MouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        var newScale = ImageScaleTransform.ScaleX + (e.Delta > 0 ? ZoomStep : -ZoomStep);
        newScale = Math.Clamp(newScale, MinZoom, MaxZoom);

        ImageScaleTransform.ScaleX = newScale;
        ImageScaleTransform.ScaleY = newScale;
        e.Handled = true;
    }

    private void PrevZone_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e) => GoToPrevious();

    private void NextZone_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e) => GoToNext();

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

    private void ToggleLike()
    {
        if (FilmstripListBox.SelectedItem is PhotoItem photo)
        {
            photo.IsLiked = !photo.IsLiked;
        }
    }

    private void ToggleMarkForDelete()
    {
        if (FilmstripListBox.SelectedItem is PhotoItem photo)
        {
            photo.IsMarkedForDelete = !photo.IsMarkedForDelete;
        }
    }

    private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == _likeKey)
        {
            ToggleLike();
            return;
        }

        if (e.Key == _markDeleteKey)
        {
            ToggleMarkForDelete();
            return;
        }

        var isCtrlDown = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);

        if (isCtrlDown && e.Key == Key.OemComma)
        {
            _ = RotateCurrentPhotoAsync(-90);
            return;
        }

        if (isCtrlDown && e.Key == Key.OemPeriod)
        {
            _ = RotateCurrentPhotoAsync(90);
            return;
        }

        switch (e.Key)
        {
            case Key.Left:
                GoToPrevious();
                break;
            case Key.Right:
                GoToNext();
                break;
            case Key.Escape:
                Close();
                break;
        }
    }

    private void ButtonClosePreview_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
