using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using PixelDock.Models;
using PixelDock.Services;

namespace PixelDock.Views;

/// <summary>Chờ xóa: every photo marked "Sẽ xóa" in any library, grouped by library. Unticked photos
/// are kept (their mark is cleared); ticked ones go to the Windows Recycle Bin after an inline confirm.</summary>
public partial class ReviewView : System.Windows.Controls.UserControl
{
    public sealed class ReviewItem : INotifyPropertyChanged
    {
        public required PhotoItem Photo { get; init; }
        public long Size { get; init; }
        public string SizeText => Format.Size(Size);

        private bool _isSelected = true;
        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected != value)
                {
                    _isSelected = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
                }
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    public sealed class ReviewGroup
    {
        public required string Title { get; init; }
        public required string RelativePath { get; init; }
        public required List<ReviewItem> Items { get; init; }
    }

    private AppSettings _settings = null!;
    private List<ReviewGroup> _groups = new();
    private int _generation;
    private bool _busy;

    public event EventHandler? FilesDeleted;
    public event EventHandler? MarksChanged;
    public event EventHandler? BackToLibraryRequested;

    public ReviewView()
    {
        InitializeComponent();
    }

    public void Initialize(AppSettings settings)
    {
        _settings = settings;
    }

    private IEnumerable<ReviewItem> AllItems => _groups.SelectMany(g => g.Items);

    /// <summary>Rebuilds the list from the saved marks. Library names come from the sidebar's list.</summary>
    public void Load(IReadOnlyList<PhotoLibrary> libraries)
    {
        if (_busy)
        {
            return;
        }

        var generation = ++_generation;
        var root = _settings.DestinationRoot;
        var namesByPath = libraries.ToDictionary(l => l.RelativePath, l => l.DisplayName, StringComparer.OrdinalIgnoreCase);
        var order = libraries.Select((l, i) => (l.RelativePath, i)).ToDictionary(x => x.RelativePath, x => x.i, StringComparer.OrdinalIgnoreCase);

        _groups = _settings.PhotoStates
            .Where(kv => kv.Value.IsMarkedForDelete)
            .Select(kv => Path.Combine(root, kv.Key))
            .Where(File.Exists)
            .GroupBy(path => Path.GetRelativePath(root, Path.GetDirectoryName(path)!), StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => order.TryGetValue(g.Key, out var i) ? i : int.MaxValue)
            .Select(g =>
            {
                var relative = g.Key == "." ? "" : g.Key;
                return new ReviewGroup
                {
                    RelativePath = relative,
                    Title = namesByPath.TryGetValue(relative, out var name) ? name : LibraryNamingService.BuildAutoName(relative, _settings.PathTemplate),
                    Items = g.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).Select(path =>
                    {
                        var photo = new PhotoItem { FullPath = path, FileName = Path.GetFileName(path), RelativeFolder = relative };
                        PhotoStateService.ApplyPersistedState(_settings, root, photo); // keeps IsLiked intact
                        return new ReviewItem { Photo = photo, Size = SafeLength(path) };
                    }).ToList()
                };
            })
            .ToList();

        foreach (var item in AllItems)
        {
            item.PropertyChanged += ReviewItem_PropertyChanged;
        }

        GroupsItemsControl.ItemsSource = _groups;
        PanelConfirm.Visibility = Visibility.Collapsed;

        if (_groups.Count > 0)
        {
            ShowList();
            _ = LoadThumbnailsAsync(generation);
        }
        else if (PanelDone.Visibility != Visibility.Visible || IconDone.Visibility != Visibility.Visible)
        {
            ShowMessage(empty: true, "Không có ảnh nào chờ xóa",
                $"Trong Thư viện, chọn ảnh rồi nhấn {_settings.MarkDeleteKeyName} để đánh dấu “Sẽ xóa”. Ảnh chỉ bị xóa khi bạn xác nhận ở đây.");
        }
    }

    private static long SafeLength(string path)
    {
        try
        {
            return new FileInfo(path).Length;
        }
        catch
        {
            return 0;
        }
    }

    private async Task LoadThumbnailsAsync(int generation)
    {
        foreach (var item in AllItems.ToList())
        {
            if (generation != _generation)
            {
                return;
            }

            item.Photo.Thumbnail = await Task.Run(() => PhotoViewerService.TryLoadThumbnail(item.Photo.FullPath, 400));
        }
    }

    private void ShowList()
    {
        GroupsItemsControl.Visibility = Visibility.Visible;
        PanelSelectButtons.Visibility = Visibility.Visible;
        BottomBar.Visibility = Visibility.Visible;
        PanelDone.Visibility = Visibility.Collapsed;
        UpdateSummary();
    }

    private void ShowMessage(bool empty, string title, string detail)
    {
        GroupsItemsControl.Visibility = Visibility.Collapsed;
        PanelSelectButtons.Visibility = Visibility.Collapsed;
        BottomBar.Visibility = Visibility.Collapsed;
        PanelDone.Visibility = Visibility.Visible;
        IconDone.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        TextDoneTitle.Text = title;
        TextDoneDetail.Text = detail;
    }

    private void UpdateSummary()
    {
        var selected = AllItems.Where(i => i.IsSelected).ToList();
        var kept = AllItems.Count() - selected.Count;
        var bytes = selected.Sum(i => i.Size);

        TextSummary.Inlines.Clear();
        TextSummary.Inlines.Add(new System.Windows.Documents.Run(selected.Count.ToString())
        {
            FontSize = 18, FontWeight = FontWeights.Bold, Foreground = (System.Windows.Media.Brush)FindResource("Brush.TextPrimary")
        });
        TextSummary.Inlines.Add(new System.Windows.Documents.Run($" ảnh sẽ chuyển vào Thùng rác · {Format.Size(bytes)} · "));
        TextSummary.Inlines.Add(new System.Windows.Documents.Run(kept.ToString()) { Foreground = (System.Windows.Media.Brush)FindResource("Brush.TextPrimary") });
        TextSummary.Inlines.Add(new System.Windows.Documents.Run(" ảnh giữ lại"));

        ButtonAsk.Content = $"Chuyển {selected.Count} ảnh vào Thùng rác";
        ButtonAsk.IsEnabled = selected.Count > 0 && !_busy;
        TextConfirmTitle.Text = $"Chuyển {selected.Count} ảnh vào Thùng rác?";
        if (selected.Count == 0)
        {
            PanelConfirm.Visibility = Visibility.Collapsed;
        }
    }

    private bool _bulkUpdate;

    /// <summary>A tick here IS the "Sẽ xóa" mark: unticking keeps the photo and clears its mark right
    /// away (saved), so leaving the page doesn't bring the photo back. It stays visible here, unticked,
    /// until the page is reloaded, so it can be ticked again.</summary>
    private void ReviewItem_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not ReviewItem item || e.PropertyName != nameof(ReviewItem.IsSelected))
        {
            return;
        }

        item.Photo.IsMarkedForDelete = item.IsSelected;
        if (_bulkUpdate)
        {
            return;
        }

        PhotoStateService.PersistState(_settings, _settings.DestinationRoot, item.Photo);
        UpdateSummary();
        MarksChanged?.Invoke(this, EventArgs.Empty);
    }

    private void SetAll(bool value)
    {
        _bulkUpdate = true;
        try
        {
            foreach (var item in AllItems)
            {
                item.IsSelected = value;
                SetStateWithoutSaving(item.Photo);
            }
        }
        finally
        {
            _bulkUpdate = false;
        }

        _settings.Save();
        PanelConfirm.Visibility = Visibility.Collapsed;
        UpdateSummary();
        MarksChanged?.Invoke(this, EventArgs.Empty);
    }

    private void SetStateWithoutSaving(PhotoItem photo)
    {
        var key = Path.GetRelativePath(_settings.DestinationRoot, photo.FullPath);
        if (!photo.IsLiked && !photo.IsMarkedForDelete)
        {
            _settings.PhotoStates.Remove(key);
        }
        else
        {
            _settings.PhotoStates[key] = new PhotoState { IsLiked = photo.IsLiked, IsMarkedForDelete = photo.IsMarkedForDelete };
        }
    }

    private void ButtonSelectAll_Click(object sender, RoutedEventArgs e) => SetAll(true);

    private void ButtonSelectNone_Click(object sender, RoutedEventArgs e) => SetAll(false);

    private void ButtonAsk_Click(object sender, RoutedEventArgs e)
    {
        PanelConfirm.Visibility = Visibility.Visible;
        ButtonConfirm.Focus();
    }

    private void ButtonCancelConfirm_Click(object sender, RoutedEventArgs e)
    {
        PanelConfirm.Visibility = Visibility.Collapsed;
        ButtonAsk.Focus();
    }

    private void ButtonBackToLibrary_Click(object sender, RoutedEventArgs e) => BackToLibraryRequested?.Invoke(this, EventArgs.Empty);

    private async void ButtonConfirm_Click(object sender, RoutedEventArgs e)
    {
        var toDelete = AllItems.Where(i => i.IsSelected).Select(i => i.Photo.FullPath).ToList();
        if (toDelete.Count == 0)
        {
            return;
        }

        _busy = true;
        ButtonConfirm.IsEnabled = false;
        ButtonAsk.IsEnabled = false;

        var errors = await Task.Run(() =>
        {
            var failed = 0;
            foreach (var path in toDelete)
            {
                try
                {
                    SendToRecycleBin(path);

                    // The compressed companion in "Nén" goes too, so it doesn't outlive its original.
                    var compressed = Path.Combine(Path.GetDirectoryName(path)!, JpgCompressionService.CompressedSubfolderName, Path.GetFileName(path));
                    if (File.Exists(compressed))
                    {
                        SendToRecycleBin(compressed);
                    }
                }
                catch
                {
                    failed++;
                }
            }
            return failed;
        });

        // Unticked photos already had their mark cleared when they were unticked; just drop the
        // saved state of the files that are gone now.
        PhotoStateService.PruneMissingFiles(_settings, _settings.DestinationRoot);

        _busy = false;
        ButtonConfirm.IsEnabled = true;

        var moved = toDelete.Count - errors;
        _groups = new List<ReviewGroup>();
        GroupsItemsControl.ItemsSource = null;
        ShowMessage(empty: false, $"Đã chuyển {moved} ảnh vào Thùng rác",
            errors == 0
                ? "Khôi phục từ Thùng rác của Windows nếu cần. Không còn ảnh nào chờ xóa."
                : $"{errors} ảnh không chuyển được (có thể đang mở trong ứng dụng khác) và vẫn được đánh dấu “Sẽ xóa”.");

        MarksChanged?.Invoke(this, EventArgs.Empty);
        FilesDeleted?.Invoke(this, EventArgs.Empty);
    }

    private static void SendToRecycleBin(string path) =>
        Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(
            path,
            Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
            Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
}
