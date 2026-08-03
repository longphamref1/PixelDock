using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using PixelDock.Models;
using PixelDock.Services;

namespace PixelDock;

public partial class MainWindow : Window
{
    private readonly AppSettings _settings;
    private readonly ObservableCollection<PhotoItem> _currentPhotos = new();
    private bool _suppressNameTextChanged;

    public MainWindow()
    {
        InitializeComponent();

        _settings = AppSettings.Load();
        PhotosListBox.ItemsSource = _currentPhotos;

        SidebarColumn.Width = new GridLength(_settings.SidebarWidth);

        RefreshLibraries();
    }

    private void SidebarSplitter_DragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
    {
        _settings.SidebarWidth = SidebarColumn.ActualWidth;
        _settings.Save();
    }

    // ----- Library sidebar -----

    private void RefreshLibraries()
    {
        var previousSelectedPath = (LibraryListBox.SelectedItem as PhotoLibrary)?.RelativePath;

        var libraries = LibraryDiscoveryService.DiscoverLibraries(
            _settings.DestinationRoot, _settings.LibraryDisplayNames, _settings.PathTemplate);

        LibraryListBox.ItemsSource = libraries;

        if (previousSelectedPath != null)
        {
            var match = libraries.FirstOrDefault(l => l.RelativePath == previousSelectedPath);
            if (match != null)
            {
                LibraryListBox.SelectedItem = match;
                return;
            }
        }

        if (libraries.Count > 0)
        {
            LibraryListBox.SelectedIndex = 0;
        }
        else
        {
            ClearContent();
        }
    }

    private void LibraryListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LibraryListBox.SelectedItem is not PhotoLibrary library)
        {
            ClearContent();
            return;
        }

        _suppressNameTextChanged = true;
        TextLibraryName.Text = library.DisplayName;
        _suppressNameTextChanged = false;

        TextLibraryName.IsEnabled = true;
        TextLibraryPath.Text = string.IsNullOrEmpty(library.RelativePath) ? library.FullPath : library.RelativePath;

        LoadLibraryPhotos(library);
    }

    private void TextLibraryName_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressNameTextChanged)
        {
            return;
        }

        if (LibraryListBox.SelectedItem is not PhotoLibrary library)
        {
            return;
        }

        var newName = TextLibraryName.Text;
        library.DisplayName = newName;

        if (string.IsNullOrWhiteSpace(newName) || newName == library.AutoName)
        {
            _settings.LibraryDisplayNames.Remove(library.RelativePath);
        }
        else
        {
            _settings.LibraryDisplayNames[library.RelativePath] = newName;
        }

        _settings.Save();
    }

    private void ClearContent()
    {
        _suppressNameTextChanged = true;
        TextLibraryName.Text = "";
        _suppressNameTextChanged = false;

        TextLibraryName.IsEnabled = false;
        TextLibraryPath.Text = "";

        foreach (var photo in _currentPhotos)
        {
            photo.PropertyChanged -= Photo_PropertyChanged;
        }
        _currentPhotos.Clear();
        UpdateMarkedCount();
    }

    // ----- Photo grid for the selected library -----

    private void LoadLibraryPhotos(PhotoLibrary library)
    {
        foreach (var existing in _currentPhotos)
        {
            existing.PropertyChanged -= Photo_PropertyChanged;
        }
        _currentPhotos.Clear();
        UpdateMarkedCount();

        if (!System.IO.Directory.Exists(library.FullPath))
        {
            return;
        }

        foreach (var filePath in System.IO.Directory.EnumerateFiles(library.FullPath))
        {
            var extension = System.IO.Path.GetExtension(filePath).ToLowerInvariant();
            if (!SupportedImageExtensions.All.Contains(extension))
            {
                continue;
            }

            var photo = new PhotoItem
            {
                FullPath = filePath,
                FileName = System.IO.Path.GetFileName(filePath),
                RelativeFolder = library.RelativePath
            };
            PhotoStateService.ApplyPersistedState(_settings, _settings.DestinationRoot, photo);
            photo.PropertyChanged += Photo_PropertyChanged;
            _currentPhotos.Add(photo);
        }

        _ = LoadThumbnailsAsync();
    }

    private async Task LoadThumbnailsAsync()
    {
        foreach (var photo in _currentPhotos.ToList())
        {
            var thumbnail = await Task.Run(() => PhotoViewerService.TryLoadThumbnail(photo.FullPath));
            photo.Thumbnail = thumbnail;
        }
    }

    private void Photo_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PhotoItem.IsMarkedForDelete))
        {
            UpdateMarkedCount();
        }

        if (sender is PhotoItem photo &&
            (e.PropertyName == nameof(PhotoItem.IsLiked) || e.PropertyName == nameof(PhotoItem.IsMarkedForDelete)))
        {
            PhotoStateService.PersistState(_settings, _settings.DestinationRoot, photo);
        }
    }

    private void UpdateMarkedCount()
    {
        var count = _currentPhotos.Count(p => p.IsMarkedForDelete);

        TextMarkedCount.Inlines.Clear();
        TextMarkedCount.Inlines.Add(new System.Windows.Documents.Run(count.ToString())
        {
            FontWeight = FontWeights.Bold,
            Foreground = (System.Windows.Media.Brush)FindResource("Brush.AccentCyan")
        });
        TextMarkedCount.Inlines.Add(new System.Windows.Documents.Run(" Đã chọn"));

        ButtonDeleteMarked.IsEnabled = count > 0;
    }

    private void Thumbnail_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement element || element.DataContext is not PhotoItem photo)
        {
            return;
        }

        OpenPreview(photo);
    }

    private void PhotosListBox_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (PhotosListBox.SelectedItem is not PhotoItem photo)
        {
            return;
        }

        var isCtrlDown = System.Windows.Input.Keyboard.Modifiers.HasFlag(System.Windows.Input.ModifierKeys.Control);

        if (e.Key == System.Windows.Input.Key.Space)
        {
            photo.IsMarkedForDelete = !photo.IsMarkedForDelete;
            e.Handled = true;
        }
        else if (e.Key == System.Windows.Input.Key.Enter)
        {
            OpenPreview(photo);
            e.Handled = true;
        }
        else if (isCtrlDown && e.Key == System.Windows.Input.Key.OemComma)
        {
            _ = RotatePhotoAsync(photo, -90);
            e.Handled = true;
        }
        else if (isCtrlDown && e.Key == System.Windows.Input.Key.OemPeriod)
        {
            _ = RotatePhotoAsync(photo, 90);
            e.Handled = true;
        }
    }

    private void RotateCcw_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element && element.DataContext is PhotoItem photo)
        {
            _ = RotatePhotoAsync(photo, -90);
        }
    }

    private void RotateCw_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element && element.DataContext is PhotoItem photo)
        {
            _ = RotatePhotoAsync(photo, 90);
        }
    }

    private async Task RotatePhotoAsync(PhotoItem photo, int angleDegrees)
    {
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
    }

    private void OpenPreview(PhotoItem photo)
    {
        var index = _currentPhotos.IndexOf(photo);
        if (index < 0)
        {
            return;
        }

        var preview = new PhotoPreviewWindow(_currentPhotos, index) { Owner = this };
        preview.ShowDialog();
    }

    private void ButtonDeleteMarked_Click(object sender, RoutedEventArgs e)
    {
        var toReview = _currentPhotos.Where(p => p.IsMarkedForDelete).ToList();
        if (toReview.Count == 0)
        {
            return;
        }

        var reviewWindow = new DeleteReviewWindow(toReview) { Owner = this };
        reviewWindow.ShowDialog();

        // Drop saved Liked/marked-for-delete state for any photos that were actually deleted.
        PhotoStateService.PruneMissingFiles(_settings, _settings.DestinationRoot);

        // Reload from disk either way: this drops any files that were actually deleted, and
        // also re-hides a library from the sidebar if it just lost all of its photos.
        RefreshLibraries();
    }

    // ----- Import -----

    private void ButtonImport_Click(object sender, RoutedEventArgs e)
    {
        var importWindow = new ImportWindow { Owner = this };
        importWindow.ShowDialog();

        RefreshLibraries();
    }

    // ----- Settings -----

    private void ButtonOpenConfig_Click(object sender, RoutedEventArgs e)
    {
        var configWindow = new ConfigWindow { Owner = this };
        configWindow.ShowDialog();
    }
}
