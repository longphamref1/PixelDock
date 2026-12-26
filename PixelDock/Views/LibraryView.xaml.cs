using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using PixelDock.Models;
using PixelDock.Services;

namespace PixelDock.Views;

/// <summary>Thư viện: photo grid of one library folder, filters, tile size, and the info panel
/// (like / delete / rotate / shooting data) for the selected photo.</summary>
public partial class LibraryView : System.Windows.Controls.UserControl
{
    private enum PhotoFilter { All, Liked, Delete, Video }

    private AppSettings _settings = null!;
    private readonly ObservableCollection<PhotoItem> _photos = new();
    private ICollectionView _photosView = null!;
    private PhotoLibrary? _library;
    private PhotoFilter _filter = PhotoFilter.All;
    private Key _likeKey = Key.D;
    private Key _deleteKey = Key.F;

    // Bumped whenever the grid is reloaded, so a thumbnail loop for a library the user already
    // left stops instead of decoding photos nobody is looking at.
    private int _thumbnailGeneration;
    private int _infoGeneration;

    public event EventHandler? MarksChanged;
    public event EventHandler? ReviewRequested;

    public LibraryView()
    {
        InitializeComponent();
    }

    public void Initialize(AppSettings settings)
    {
        _settings = settings;
        _photosView = CollectionViewSource.GetDefaultView(_photos);
        _photosView.Filter = item => item is PhotoItem p && MatchesFilter(p);
        PhotosListBox.ItemsSource = _photosView;
        ReloadShortcuts();
        UpdateCounts();
    }

    public void ReloadShortcuts()
    {
        _likeKey = Enum.TryParse<Key>(_settings.LikeKeyName, out var like) ? like : Key.D;
        _deleteKey = Enum.TryParse<Key>(_settings.MarkDeleteKeyName, out var del) ? del : Key.F;
        TextLikeKey.Text = _settings.LikeKeyName;
        TextDeleteKey.Text = _settings.MarkDeleteKeyName;
        UpdateCounts();
    }

    public void FocusGrid()
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (PhotosListBox.SelectedItem != null &&
                PhotosListBox.ItemContainerGenerator.ContainerFromItem(PhotosListBox.SelectedItem) is ListBoxItem item)
            {
                item.Focus();
            }
            else
            {
                PhotosListBox.Focus();
            }
        }, System.Windows.Threading.DispatcherPriority.Input);
    }

    // ----- Loading -----

    /// <summary>Shows a library (or nothing, with null). Calling it again for the same library reloads its files.</summary>
    public void ShowLibrary(PhotoLibrary? library)
    {
        var selectedPath = (PhotosListBox.SelectedItem as PhotoItem)?.FullPath;
        var sameLibrary = library != null && _library?.RelativePath == library.RelativePath;
        _library = library;
        _thumbnailGeneration++;

        foreach (var existing in _photos)
        {
            existing.PropertyChanged -= Photo_PropertyChanged;
        }
        _photos.Clear();

        if (library == null)
        {
            TextLibraryName.Text = "";
            TextLibraryName.IsEnabled = false;
            TextLibraryPath.Text = "";
            UpdateCounts();
            ShowInfo(null);
            return;
        }

        TextLibraryName.Text = library.DisplayName;
        TextLibraryName.IsEnabled = true;
        TextLibraryPath.Text = (string.IsNullOrEmpty(library.RelativePath) ? library.FullPath : library.RelativePath) + " · nhấp đúp tên để đổi";

        if (Directory.Exists(library.FullPath))
        {
            foreach (var filePath in Directory.EnumerateFiles(library.FullPath).Where(MediaExtensions.IsMedia)
                         .OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                var photo = new PhotoItem
                {
                    FullPath = filePath,
                    FileName = Path.GetFileName(filePath),
                    RelativeFolder = library.RelativePath
                };
                PhotoStateService.ApplyPersistedState(_settings, _settings.DestinationRoot, photo);
                photo.PropertyChanged += Photo_PropertyChanged;
                _photos.Add(photo);
            }
        }

        if (!sameLibrary)
        {
            FilterAll.IsChecked = true;
        }

        UpdateCounts();

        var toSelect = (sameLibrary ? _photos.FirstOrDefault(p => p.FullPath == selectedPath) : null)
                       ?? _photosView.Cast<PhotoItem>().FirstOrDefault();
        PhotosListBox.SelectedItem = toSelect;
        if (toSelect != null)
        {
            PhotosListBox.ScrollIntoView(toSelect);
        }
        else
        {
            ShowInfo(null);
        }

        _ = LoadThumbnailsAsync(_thumbnailGeneration);
    }

    private async Task LoadThumbnailsAsync(int generation)
    {
        foreach (var photo in _photos.ToList())
        {
            if (generation != _thumbnailGeneration)
            {
                return; // another library was opened meanwhile
            }

            photo.Thumbnail = await Task.Run(() => PhotoViewerService.TryLoadThumbnail(photo.FullPath, 320));
        }
    }

    // ----- Library name -----

    private bool IsEditingName => TextLibraryName.Visibility == Visibility.Visible;

    private void TitleDisplay_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_library == null || e.ClickCount != 2)
        {
            return;
        }

        TitleDisplay.Visibility = Visibility.Hidden;
        TextLibraryName.Visibility = Visibility.Visible;
        TextLibraryName.Focus();
        TextLibraryName.SelectAll();
        e.Handled = true;
    }

    private void TextLibraryName_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (!IsEditingName)
        {
            return;
        }

        if (e.Key == Key.Enter)
        {
            CommitName();
            FocusGrid();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            TextLibraryName.Text = _library?.DisplayName ?? "";
            EndNameEdit();
            FocusGrid();
            e.Handled = true;
        }
    }

    private void TextLibraryName_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (IsEditingName)
        {
            CommitName();
        }
    }

    private void CommitName()
    {
        if (_library != null)
        {
            var newName = TextLibraryName.Text.Trim();
            if (string.IsNullOrWhiteSpace(newName) || newName == _library.AutoName)
            {
                _settings.LibraryDisplayNames.Remove(_library.RelativePath);
                _library.DisplayName = _library.AutoName;
            }
            else
            {
                _settings.LibraryDisplayNames[_library.RelativePath] = newName;
                _library.DisplayName = newName;
            }

            _settings.Save();
            TextLibraryName.Text = _library.DisplayName;
        }

        EndNameEdit();
    }

    private void EndNameEdit()
    {
        TextLibraryName.Visibility = Visibility.Collapsed;
        TitleDisplay.Visibility = Visibility.Visible;
    }

    // ----- Filter / size -----

    private bool MatchesFilter(PhotoItem photo) => _filter switch
    {
        PhotoFilter.Liked => photo.IsLiked,
        PhotoFilter.Delete => photo.IsMarkedForDelete,
        PhotoFilter.Video => photo.IsVideo,
        _ => true
    };

    private void Filter_Checked(object sender, RoutedEventArgs e)
    {
        if (_photosView == null)
        {
            return;
        }

        _filter = sender == FilterLiked ? PhotoFilter.Liked
            : sender == FilterDelete ? PhotoFilter.Delete
            : sender == FilterVideo ? PhotoFilter.Video
            : PhotoFilter.All;
        _photosView.Refresh();

        if (PhotosListBox.SelectedItem == null)
        {
            PhotosListBox.SelectedItem = _photosView.Cast<PhotoItem>().FirstOrDefault();
        }
        UpdateCounts();
    }

    private void SliderTileSize_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e) => UpdateTileSize();

    private void PhotosListBox_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged)
        {
            UpdateTileSize();
        }
    }

    /// <summary>The slider picks the target tile width; tiles then stretch so the row fills the
    /// grid exactly instead of leaving a ragged gap on the right.</summary>
    private void UpdateTileSize()
    {
        if (PhotosListBox == null || SliderTileSize == null)
        {
            return;
        }

        const double tileMargin = 14;              // 7 on each side (TileItem template)
        const double chrome = 26 + 12 + 2;         // ListBox padding + scrollbar reserve + border
        var target = SliderTileSize.Value;
        var available = PhotosListBox.ActualWidth - chrome;

        var width = target;
        if (available > target + tileMargin)
        {
            var columns = Math.Max(1, Math.Floor(available / (target + tileMargin)));
            width = Math.Floor(available / columns) - tileMargin;
        }

        Resources["TileWidth"] = width;
        Resources["TileHeight"] = Math.Round(width * 2 / 3);
    }

    private void UpdateCounts()
    {
        if (_settings == null)
        {
            return;
        }

        var total = _photos.Count;
        var liked = _photos.Count(p => p.IsLiked);
        var marked = _photos.Count(p => p.IsMarkedForDelete);
        var videos = _photos.Count(p => p.IsVideo);

        FilterAll.Content = SegmentLabel("Tất cả", total);
        FilterLiked.Content = SegmentLabel("Thích", liked);
        FilterDelete.Content = SegmentLabel("Sẽ xóa", marked);
        FilterVideo.Content = SegmentLabel("Video", videos);
        FilterVideo.Visibility = videos > 0 || _filter == PhotoFilter.Video ? Visibility.Visible : Visibility.Collapsed;

        TextFooter.Inlines.Clear();
        if (_library != null)
        {
            TextFooter.Inlines.Add(new System.Windows.Documents.Run($"{Format.Number(total - videos)} ảnh"));
            if (videos > 0)
            {
                TextFooter.Inlines.Add(new System.Windows.Documents.Run($" · {videos} video"));
            }
            TextFooter.Inlines.Add(new System.Windows.Documents.Run(" · "));
            TextFooter.Inlines.Add(new System.Windows.Documents.Run($"{liked} thích") { Foreground = (System.Windows.Media.Brush)FindResource("Brush.Accent") });
            TextFooter.Inlines.Add(new System.Windows.Documents.Run(" · "));
            TextFooter.Inlines.Add(new System.Windows.Documents.Run($"{marked} sẽ xóa") { Foreground = (System.Windows.Media.Brush)FindResource("Brush.Error") });
            TextFooter.Inlines.Add(new System.Windows.Documents.Run(
                $" · ← → di chuyển, {_settings.LikeKeyName} thích, {_settings.MarkDeleteKeyName} sẽ xóa, Enter xem lớn"));
        }

        var markedEverywhere = _settings.PhotoStates.Values.Count(s => s.IsMarkedForDelete);
        ButtonReviewDeletes.Content = $"Xem lại {markedEverywhere} ảnh sẽ xóa";
        ButtonReviewDeletes.Visibility = markedEverywhere > 0 ? Visibility.Visible : Visibility.Collapsed;

        var visible = _photosView?.Cast<object>().Any() == true;
        TextEmpty.Visibility = visible ? Visibility.Collapsed : Visibility.Visible;
        TextEmpty.Text = _library == null ? "Chưa có thư viện nào.\nVào Nạp ảnh để chép ảnh từ thẻ nhớ."
            : total == 0 ? "Thư mục này không còn ảnh."
            : _filter switch
            {
                PhotoFilter.Liked => $"Chưa thích ảnh nào. Chọn ảnh rồi nhấn {_settings.LikeKeyName}.",
                PhotoFilter.Delete => $"Chưa đánh dấu ảnh nào. Chọn ảnh rồi nhấn {_settings.MarkDeleteKeyName}.",
                _ => "Không có video trong thư mục này."
            };
    }

    private static object SegmentLabel(string label, int count)
    {
        var text = new TextBlock();
        text.Inlines.Add(new System.Windows.Documents.Run(label + " "));
        text.Inlines.Add(new System.Windows.Documents.Run(count.ToString())
        {
            FontFamily = (System.Windows.Media.FontFamily)System.Windows.Application.Current.FindResource("Font.Mono"),
            FontSize = 12
        });
        return text;
    }

    private bool _reloadingMarks;

    /// <summary>Re-reads Thích / Sẽ xóa from settings after another page (Chờ xóa) changed them.</summary>
    public void ReloadMarks()
    {
        _reloadingMarks = true;
        try
        {
            foreach (var photo in _photos)
            {
                photo.IsLiked = false;
                photo.IsMarkedForDelete = false;
                PhotoStateService.ApplyPersistedState(_settings, _settings.DestinationRoot, photo);
            }
        }
        finally
        {
            _reloadingMarks = false;
        }

        _photosView?.Refresh();
        UpdateCounts();
        if (PhotosListBox.SelectedItem is PhotoItem selected)
        {
            UpdateInfoToggles(selected);
        }
    }

    private void Photo_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_reloadingMarks)
        {
            return;
        }

        if (sender is not PhotoItem photo ||
            e.PropertyName is not (nameof(PhotoItem.IsLiked) or nameof(PhotoItem.IsMarkedForDelete)))
        {
            return;
        }

        PhotoStateService.PersistState(_settings, _settings.DestinationRoot, photo);
        UpdateCounts();
        if (photo == PhotosListBox.SelectedItem)
        {
            UpdateInfoToggles(photo);
        }
        MarksChanged?.Invoke(this, EventArgs.Empty);
    }

    // ----- Selection / info panel -----

    private void PhotosListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        ShowInfo(PhotosListBox.SelectedItem as PhotoItem);
    }

    private void ShowInfo(PhotoItem? photo)
    {
        var generation = ++_infoGeneration;

        if (photo == null)
        {
            InfoPanel.Visibility = Visibility.Hidden;
            return;
        }

        InfoPanel.Visibility = Visibility.Visible;
        TextInfoName.Text = photo.FileName;
        TextInfoSize.Text = "";
        InfoImage.Source = photo.Thumbnail;
        UpdateInfoToggles(photo);

        var isVideo = photo.IsVideo;
        PanelShotInfo.Visibility = isVideo ? Visibility.Collapsed : Visibility.Visible;
        ButtonInfoRotateCcw.IsEnabled = ButtonInfoRotateCw.IsEnabled = !isVideo;
        ButtonOpenPreview.ToolTip = isVideo ? "Mở video bằng trình phát mặc định (Enter)" : "Mở ảnh lớn (Enter)";
        foreach (var t in new[] { TextShutter, TextAperture, TextIso, TextFocal, TextCamera, TextTakenAt })
        {
            t.Text = "";
        }

        _ = LoadInfoAsync(photo, generation);
    }

    private async Task LoadInfoAsync(PhotoItem photo, int generation)
    {
        var path = photo.FullPath;
        var info = await Task.Run(() => ExifInfoService.ReadShotInfo(path));
        if (generation != _infoGeneration)
        {
            return;
        }

        var size = info.FileSize != null ? Format.Size(info.FileSize.Value) : "";
        TextInfoSize.Text = info.Width != null ? $"{info.Width} × {info.Height} · {size}" : size;
        TextShutter.Text = info.Shutter ?? "—";
        TextAperture.Text = info.Aperture ?? "—";
        TextIso.Text = info.Iso ?? "—";
        TextFocal.Text = info.FocalLength ?? "—";
        TextCamera.Text = info.Camera ?? "—";
        TextTakenAt.Text = info.TakenAt ?? "—";

        var preview = await Task.Run(() => PhotoViewerService.TryLoadThumbnail(path, 600));
        if (generation == _infoGeneration && preview != null)
        {
            InfoImage.Source = preview;
        }
    }

    private void UpdateInfoToggles(PhotoItem photo)
    {
        ToggleLike.IsChecked = photo.IsLiked;
        ToggleLike.Background = (System.Windows.Media.Brush)FindResource(photo.IsLiked ? "Brush.AccentSoft" : "Brush.ActionButton");
        ToggleLike.BorderBrush = (System.Windows.Media.Brush)FindResource(photo.IsLiked ? "Brush.Accent" : "Brush.Border");
        IconLike.Fill = photo.IsLiked ? (System.Windows.Media.Brush)FindResource("Brush.Accent") : null;

        ToggleDelete.IsChecked = photo.IsMarkedForDelete;
        ToggleDelete.Background = (System.Windows.Media.Brush)FindResource(photo.IsMarkedForDelete ? "Brush.DangerPressed" : "Brush.ActionButton");
        ToggleDelete.BorderBrush = (System.Windows.Media.Brush)FindResource(photo.IsMarkedForDelete ? "Brush.Danger" : "Brush.Border");
    }

    private void ToggleLike_Click(object sender, RoutedEventArgs e)
    {
        if (PhotosListBox.SelectedItem is PhotoItem photo)
        {
            photo.IsLiked = !photo.IsLiked;
        }
    }

    private void ToggleDelete_Click(object sender, RoutedEventArgs e)
    {
        if (PhotosListBox.SelectedItem is PhotoItem photo)
        {
            photo.IsMarkedForDelete = !photo.IsMarkedForDelete;
        }
    }

    private void ButtonOpenPreview_Click(object sender, RoutedEventArgs e)
    {
        if (PhotosListBox.SelectedItem is PhotoItem photo)
        {
            OpenPreview(photo);
        }
    }

    private void ButtonInfoRotateCcw_Click(object sender, RoutedEventArgs e)
    {
        if (PhotosListBox.SelectedItem is PhotoItem photo)
        {
            _ = RotatePhotoAsync(photo, -90);
        }
    }

    private void ButtonInfoRotateCw_Click(object sender, RoutedEventArgs e)
    {
        if (PhotosListBox.SelectedItem is PhotoItem photo)
        {
            _ = RotatePhotoAsync(photo, 90);
        }
    }

    private void ButtonReviewDeletes_Click(object sender, RoutedEventArgs e) => ReviewRequested?.Invoke(this, EventArgs.Empty);

    // ----- Keyboard / mouse on the grid -----

    private void Tile_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBoxItem { DataContext: PhotoItem photo })
        {
            OpenPreview(photo);
            e.Handled = true;
        }
    }

    private void PhotosListBox_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (PhotosListBox.SelectedItem is not PhotoItem photo)
        {
            return;
        }

        var modifiers = Keyboard.Modifiers;
        var isCtrlDown = modifiers.HasFlag(ModifierKeys.Control);

        if (modifiers == ModifierKeys.None && e.Key == _likeKey)
        {
            photo.IsLiked = !photo.IsLiked;
            e.Handled = true;
        }
        else if (modifiers == ModifierKeys.None && e.Key == _deleteKey)
        {
            photo.IsMarkedForDelete = !photo.IsMarkedForDelete;
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            OpenPreview(photo);
            e.Handled = true;
        }
        else if (isCtrlDown && e.Key == Key.OemComma)
        {
            _ = RotatePhotoAsync(photo, -90);
            e.Handled = true;
        }
        else if (isCtrlDown && e.Key == Key.OemPeriod)
        {
            _ = RotatePhotoAsync(photo, 90);
            e.Handled = true;
        }
    }

    private void RotateCcw_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: PhotoItem photo })
        {
            _ = RotatePhotoAsync(photo, -90);
        }
    }

    private void RotateCw_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: PhotoItem photo })
        {
            _ = RotatePhotoAsync(photo, 90);
        }
    }

    private async Task RotatePhotoAsync(PhotoItem photo, int angleDegrees)
    {
        var owner = Window.GetWindow(this);
        if (photo.IsVideo)
        {
            System.Windows.MessageBox.Show(owner, "Không hỗ trợ xoay video.", "Không hỗ trợ", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var extension = Path.GetExtension(photo.FullPath).ToLowerInvariant();
        if (!ImageRotationService.RotatableExtensions.Contains(extension))
        {
            System.Windows.MessageBox.Show(owner,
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
            System.Windows.MessageBox.Show(owner, $"Không thể xoay ảnh: {ex.Message}", "Lỗi", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        photo.Thumbnail = await Task.Run(() => PhotoViewerService.TryLoadThumbnail(photo.FullPath, 320));
        if (photo == PhotosListBox.SelectedItem)
        {
            ShowInfo(photo);
        }
    }

    private void OpenPreview(PhotoItem photo)
    {
        var owner = Window.GetWindow(this);
        if (photo.IsVideo)
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(photo.FullPath) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show(owner, $"Không mở được video: {ex.Message}", "Lỗi", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            return;
        }

        // The big viewer only shows still images (of the current filter); the items are the same
        // PhotoItem objects as the grid, so like/delete marks made there show up here at once.
        var stills = new ObservableCollection<PhotoItem>(_photosView.Cast<PhotoItem>().Where(p => !p.IsVideo));
        var index = stills.IndexOf(photo);
        if (index < 0)
        {
            return;
        }

        var preview = new PhotoPreviewWindow(stills, index, _settings) { Owner = owner };
        preview.ShowDialog();

        if (preview.LastPhoto != null && _photos.Contains(preview.LastPhoto))
        {
            PhotosListBox.SelectedItem = preview.LastPhoto;
            PhotosListBox.ScrollIntoView(preview.LastPhoto);
        }
        FocusGrid();
    }
}
