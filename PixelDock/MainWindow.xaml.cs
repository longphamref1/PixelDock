using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using PixelDock.Models;
using PixelDock.Services;

namespace PixelDock;

/// <summary>App shell: navigation rail (Nạp ảnh · Thư viện + library tree · Chờ xóa · Cài đặt) and the
/// four sections. All sections share ONE AppSettings instance, so nothing saved by one section can be
/// overwritten by a stale copy held by another.</summary>
public partial class MainWindow : Window
{
    private readonly AppSettings _settings;
    private List<PhotoLibrary> _libraries = new();
    private bool _closeWhenImportStops;
    private bool _suppressLibrarySelection;

    public MainWindow()
    {
        InitializeComponent();

        _settings = AppSettings.Load();
        PhotoStateService.PruneMissingFiles(_settings, _settings.DestinationRoot);

        IngestPage.Initialize(_settings);
        LibraryPage.Initialize(_settings);
        ReviewPage.Initialize(_settings);
        SettingsPage.Initialize(_settings);

        IngestPage.ImportProgressChanged += IngestPage_ImportProgressChanged;
        IngestPage.ImportFinished += IngestPage_ImportFinished;
        IngestPage.OpenLibraryRequested += (_, _) => _ = OpenNewestLibraryAsync();
        IngestPage.NewCardCountChanged += (_, count) =>
        {
            BadgeCards.Visibility = count > 0 && !IngestPage.IsImporting ? Visibility.Visible : Visibility.Collapsed;
            TextBadgeCards.Text = $"{count} thẻ";
            TextShortcutIngest.Visibility = BadgeCards.Visibility == Visibility.Visible || IngestPage.IsImporting
                ? Visibility.Collapsed : Visibility.Visible;
        };

        LibraryPage.MarksChanged += (_, _) => UpdateReviewBadge();
        LibraryPage.ReviewRequested += (_, _) => NavReview.IsChecked = true;

        ReviewPage.MarksChanged += (_, _) =>
        {
            UpdateReviewBadge();
            LibraryPage.ReloadMarks();
        };
        ReviewPage.FilesDeleted += async (_, _) =>
        {
            UpdateReviewBadge();
            await RefreshLibrariesAsync();
        };
        ReviewPage.BackToLibraryRequested += (_, _) => NavLibrary.IsChecked = true;

        SettingsPage.DestinationChanged += async (_, _) =>
        {
            UpdateDestinationInfo();
            IngestPage.OnSettingsChanged();
            await RefreshLibrariesAsync();
        };
        SettingsPage.ImportDefaultsChanged += (_, _) => IngestPage.OnSettingsChanged();
        SettingsPage.ShortcutsChanged += (_, _) => LibraryPage.ReloadShortcuts();

        UpdateDestinationInfo();
        UpdateReviewBadge();

        Loaded += async (_, _) =>
        {
            await RefreshLibrariesAsync();
            // Open on the import screen when a card is in the reader, otherwise on the library.
            if (IngestPage.HasRemovableSource || _libraries.Count == 0)
            {
                NavIngest.IsChecked = true;
            }
            else
            {
                NavLibrary.IsChecked = true;
            }
        };
    }

    // ----- Navigation -----

    private void ShowPage(System.Windows.Controls.UserControl page)
    {
        foreach (var child in new System.Windows.Controls.UserControl[] { IngestPage, LibraryPage, ReviewPage, SettingsPage })
        {
            child.Visibility = child == page ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void NavIngest_Checked(object sender, RoutedEventArgs e)
    {
        ShowPage(IngestPage);
        IngestPage.OnShown();
    }

    private void NavLibrary_Checked(object sender, RoutedEventArgs e)
    {
        ShowPage(LibraryPage);
        if (LibraryListBox.SelectedItem == null && _libraries.Count > 0)
        {
            LibraryListBox.SelectedItem = _libraries[0];
        }
        LibraryPage.FocusGrid();
    }

    private void NavReview_Checked(object sender, RoutedEventArgs e)
    {
        ShowPage(ReviewPage);
        ReviewPage.Load(_libraries);
    }

    private void NavSettings_Checked(object sender, RoutedEventArgs e)
    {
        ShowPage(SettingsPage);
        SettingsPage.Refresh();
    }

    private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.I &&
            System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control)
        {
            NavIngest.IsChecked = true;
            e.Handled = true;
        }
    }

    // ----- Library tree -----

    private async Task RefreshLibrariesAsync(bool selectNewest = false)
    {
        var previousSelectedPath = (LibraryListBox.SelectedItem as PhotoLibrary)?.RelativePath;

        var destinationRoot = _settings.DestinationRoot;
        var displayNames = new Dictionary<string, string>(_settings.LibraryDisplayNames);
        var importedAt = new Dictionary<string, DateTime>(_settings.LibraryImportedAt);
        var pathTemplate = _settings.PathTemplate;

        // Walks the whole library folder tree - keep it off the UI thread.
        _libraries = await Task.Run(() =>
            LibraryDiscoveryService.DiscoverLibraries(destinationRoot, displayNames, importedAt, pathTemplate));

        _suppressLibrarySelection = true;
        var source = (CollectionViewSource)FindResource("LibrariesView");
        source.Source = _libraries;

        TextLibraryTotal.Text = Format.Number(_libraries.Sum(l => l.MediaCount));
        TextNoLibraries.Visibility = _libraries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateDestinationInfo();

        PhotoLibrary? toSelect = null;
        if (selectNewest && _libraries.Count > 0)
        {
            toSelect = _libraries[0];
        }
        else if (previousSelectedPath != null)
        {
            toSelect = _libraries.FirstOrDefault(l => l.RelativePath == previousSelectedPath);
        }
        toSelect ??= _libraries.FirstOrDefault();

        // Selection is set with events suppressed and the page loaded explicitly: the list may already
        // have auto-selected this item when its source was swapped, so SelectionChanged can't be relied on.
        LibraryListBox.SelectedItem = toSelect;
        _suppressLibrarySelection = false;
        if (toSelect != null)
        {
            LibraryListBox.ScrollIntoView(toSelect);
        }
        LibraryPage.ShowLibrary(toSelect);
    }

    private void LibraryListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressLibrarySelection)
        {
            return;
        }

        if (LibraryListBox.SelectedItem is PhotoLibrary library)
        {
            LibraryPage.ShowLibrary(library);

            // Picking an album from the tree is a request to look at it.
            if (e.AddedItems.Count > 0 && (LibraryListBox.IsKeyboardFocusWithin || LibraryListBox.IsMouseOver))
            {
                NavLibrary.IsChecked = true;
            }
        }
    }

    private async Task OpenNewestLibraryAsync()
    {
        await RefreshLibrariesAsync(selectNewest: true);
        NavLibrary.IsChecked = true;
    }

    // ----- Badges -----

    private void UpdateReviewBadge()
    {
        var count = _settings.PhotoStates.Values.Count(s => s.IsMarkedForDelete);
        TextReviewCount.Text = count > 0 ? count.ToString() : "";
    }

    private void UpdateDestinationInfo()
    {
        TextDestinationInfo.Text = Format.DestinationWithFreeSpace(_settings.DestinationRoot);
        TextDestinationInfo.ToolTip = TextDestinationInfo.Text;
    }

    // ----- Import (runs inside IngestPage; the shell only mirrors its progress) -----

    private void IngestPage_ImportProgressChanged(object? sender, double? fraction)
    {
        var importing = fraction != null;
        NavImportProgress.Visibility = importing ? Visibility.Visible : Visibility.Collapsed;
        TextImportPercent.Visibility = importing ? Visibility.Visible : Visibility.Collapsed;
        TextShortcutIngest.Visibility = importing || BadgeCards.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        if (importing)
        {
            BadgeCards.Visibility = Visibility.Collapsed;
            NavImportProgress.Value = fraction!.Value;
            TextImportPercent.Text = $"{(int)Math.Floor(fraction.Value * 100)}%";
        }
    }

    private async void IngestPage_ImportFinished(object? sender, IReadOnlyCollection<string> updatedLibraries)
    {
        if (_closeWhenImportStops)
        {
            Close();
            return;
        }

        UpdateDestinationInfo();
        await RefreshLibrariesAsync(selectNewest: updatedLibraries.Count > 0 && !LibraryPage.IsVisible);
    }

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!IngestPage.IsImporting)
        {
            return;
        }

        // Stop the import first (removing the half-copied file), then close once it has wound down.
        e.Cancel = true;
        if (_closeWhenImportStops)
        {
            return;
        }

        var answer = System.Windows.MessageBox.Show(this,
            "Đang import. Dừng import và thoát PixelDock?\n\nCác tệp đã chép xong vẫn được giữ lại; tệp đang chép dở sẽ được xóa.",
            "Đang import", MessageBoxButton.YesNo, MessageBoxImage.Question);

        if (answer == MessageBoxResult.Yes)
        {
            _closeWhenImportStops = true;
            IngestPage.RequestStop();
        }
    }
}
