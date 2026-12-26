using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms;
using System.Windows.Media;
using RadioButton = System.Windows.Controls.RadioButton;
using PixelDock.Models;
using PixelDock.Services;

namespace PixelDock.Views;

/// <summary>Nạp ảnh: pick a source (memory cards are detected automatically), choose the folder
/// structure, preview where files will land, then import - in the same screen, without a modal
/// window, so the user can browse the library while it runs.</summary>
public partial class IngestView : System.Windows.Controls.UserControl
{
    private const string TokenDragFormat = "PixelDockToken";

    /// <summary>Files at least this big get the per-file byte progress bar; smaller ones finish too
    /// fast for it to be useful and would just make it flicker.</summary>
    private const long FileProgressMinSize = 8L * 1024 * 1024;

    private static readonly (string Label, string Template)[] Presets =
    {
        ("Máy ảnh › Ngày", @"{camera}\{năm}-{tháng}-{ngày}"),
        ("Máy ảnh › Ngày › RAW/JPG", @"{camera}\{năm}-{tháng}-{ngày}\{loai}"),
        ("Máy ảnh › Năm › Tháng › Ngày", @"{camera}\{năm}\{tháng}\{ngày}"),
        ("Năm › Tháng › Ngày", @"{năm}\{tháng}\{ngày}")
    };

    public sealed class SourceOption : INotifyPropertyChanged
    {
        public required string RootPath { get; init; }
        public bool IsCard { get; init; }
        public bool IsFolder { get; init; }
        public bool IsPicker { get; init; }
        public string Title { get; set; } = "";
        public string Detail { get; set; } = "";

        private string _status = "";
        public string Status { get => _status; set { _status = value; Notify(); } }

        private System.Windows.Media.Brush _statusBrush = System.Windows.Media.Brushes.Gray;
        public System.Windows.Media.Brush StatusBrush { get => _statusBrush; set { _statusBrush = value; Notify(); } }

        private FontWeight _statusWeight = FontWeights.Normal;
        public FontWeight StatusWeight { get => _statusWeight; set { _statusWeight = value; Notify(); } }

        private bool _isSelected;
        public bool IsSelected { get => _isSelected; set { _isSelected = value; Notify(); } }

        private bool _isNew;
        public bool IsNew { get => _isNew; set { _isNew = value; Notify(); } }

        public void SetDetail(string detail)
        {
            Detail = detail;
            Notify(nameof(Detail));
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        private void Notify([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public sealed class TreeRow
    {
        public required Thickness Indent { get; init; }
        public required string Name { get; init; }
        public string Info { get; init; } = "";
        public required System.Windows.Media.Brush NameBrush { get; init; }
        public required System.Windows.Media.Brush InfoBrush { get; init; }
        public FontWeight InfoWeight { get; init; } = FontWeights.Normal;
    }

    public sealed class LogRow
    {
        public required string FileName { get; init; }
        public required string StatusText { get; init; }
        public required System.Windows.Media.Brush StatusBrush { get; init; }
        public string? CameraFolder { get; init; }
        public string? Destination { get; init; }
        public string? DestinationFolder { get; init; }
        public string? Message { get; init; }
    }

    private AppSettings _settings = null!;
    private readonly ObservableCollection<SourceOption> _sources = new();
    private readonly ObservableCollection<TemplateSegment> _templateSegments = new();
    private readonly ObservableCollection<LogRow> _logRows = new();
    private readonly System.Windows.Threading.DispatcherTimer _driveTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly HashSet<string> _knownDrives = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<RadioButton> _presetButtons = new();
    private RadioButton _customPresetButton = null!;
    private bool _startupDrivesRecorded;
    private bool _suppressPresetEvents;

    private SourceOption? _selectedSource;
    private List<SourceFileFacts>? _facts;
    private string? _factsSourcePath;
    private ImportPlan? _plan;
    private CancellationTokenSource? _readCts;
    private int _planGeneration;
    private bool _isTemplateValid = true;

    // Import run state
    private CancellationTokenSource? _importCts;
    private System.Diagnostics.Stopwatch _importClock = new();
    private long _bytesDone;
    private long _bytesTarget;
    private int _copied, _renamed, _skipped, _errors, _compressed, _videos;

    public bool IsImporting { get; private set; }
    public bool HasRemovableSource => _sources.Any(s => s.IsCard);

    /// <summary>Fraction done (0..1) while importing; null once it is not running.</summary>
    public event EventHandler<double?>? ImportProgressChanged;
    public event EventHandler<IReadOnlyCollection<string>>? ImportFinished;
    public event EventHandler? OpenLibraryRequested;
    public event EventHandler<int>? NewCardCountChanged;

    public IngestView()
    {
        InitializeComponent();
        SourcesItemsControl.ItemsSource = _sources;
        SegmentsItemsControl.ItemsSource = _templateSegments;
        ListLog.ItemsSource = _logRows;
        _driveTimer.Tick += (_, _) => RefreshSources();
    }

    public void Initialize(AppSettings settings)
    {
        _settings = settings;

        BuildPresetButtons();
        foreach (var segment in TemplateBuilderService.Parse(_settings.PathTemplate))
        {
            _templateSegments.Add(segment);
        }
        UpdateTemplateFromSegments(save: false);

        OnSettingsChanged();
        RefreshSources();
        _driveTimer.Start();
    }

    /// <summary>Called when the section is opened.</summary>
    public void OnShown() => RefreshSources();

    /// <summary>Destination or compression settings changed elsewhere (Cài đặt).</summary>
    public void OnSettingsChanged()
    {
        CheckCompressJpg.Checked -= CheckCompressJpg_Changed;
        CheckCompressJpg.Unchecked -= CheckCompressJpg_Changed;
        CheckCompressJpg.IsChecked = _settings.CompressJpgEnabled;
        CheckCompressJpg.Checked += CheckCompressJpg_Changed;
        CheckCompressJpg.Unchecked += CheckCompressJpg_Changed;
        RunCompressQuality.Text = $" · chất lượng {_settings.CompressJpgQuality}%";
        TextTreeRoot.Text = _settings.DestinationRoot;
        _ = RebuildPlanAsync();
    }

    // ===================== Sources =====================

    private void RefreshSources()
    {
        if (_settings == null)
        {
            return;
        }

        var drives = new List<DriveInfo>();
        try
        {
            drives = DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Removable && d.IsReady).ToList();
        }
        catch
        {
            // ignore - keep what we have
        }

        var driveRoots = drives.Select(d => d.RootDirectory.FullName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var newlyInserted = new List<string>();

        if (!_startupDrivesRecorded)
        {
            _knownDrives.UnionWith(driveRoots);
            _startupDrivesRecorded = true;
        }
        else
        {
            foreach (var root in driveRoots.Where(r => !_knownDrives.Contains(r)))
            {
                newlyInserted.Add(root);
                _knownDrives.Add(root);
            }
            _knownDrives.IntersectWith(driveRoots);
        }

        // Cards that were removed
        foreach (var gone in _sources.Where(s => s.IsCard && !driveRoots.Contains(s.RootPath)).ToList())
        {
            _sources.Remove(gone);
            if (gone == _selectedSource && !IsImporting)
            {
                _selectedSource = null;
                ClearPlan("Thẻ đã được rút ra. Chọn nguồn khác.");
            }
        }

        // Cards that are present
        var insertAt = 0;
        foreach (var drive in drives)
        {
            var root = drive.RootDirectory.FullName;
            var existing = _sources.FirstOrDefault(s => s.IsCard && string.Equals(s.RootPath, root, StringComparison.OrdinalIgnoreCase));
            if (existing == null)
            {
                string label;
                long used = 0;
                try
                {
                    label = string.IsNullOrWhiteSpace(drive.VolumeLabel) ? "Thẻ nhớ" : drive.VolumeLabel;
                    used = drive.TotalSize - drive.AvailableFreeSpace;
                }
                catch
                {
                    label = "Thẻ nhớ";
                }

                existing = new SourceOption
                {
                    RootPath = root,
                    IsCard = true,
                    Title = $"{label} · {root.TrimEnd('\\')}",
                    Detail = $"Thẻ nhớ · {Format.Size(used)} đã dùng",
                    Status = "Bấm để xem",
                    StatusBrush = Muted
                };
                _sources.Insert(insertAt, existing);
            }
            insertAt = _sources.IndexOf(existing) + 1;

            if (newlyInserted.Contains(root))
            {
                existing.IsNew = true;
            }
        }

        // Last used folder + "Chọn thư mục…"
        if (!string.IsNullOrWhiteSpace(_settings.LastSourceFolder) && Directory.Exists(_settings.LastSourceFolder) &&
            !_sources.Any(s => s.IsFolder && string.Equals(s.RootPath, _settings.LastSourceFolder, StringComparison.OrdinalIgnoreCase)))
        {
            foreach (var oldFolder in _sources.Where(s => s.IsFolder && s != _selectedSource).ToList())
            {
                _sources.Remove(oldFolder);
            }
            _sources.Insert(_sources.Count(s => s.IsCard), CreateFolderOption(_settings.LastSourceFolder));
        }

        if (!_sources.Any(s => s.IsPicker))
        {
            _sources.Add(new SourceOption { RootPath = "", IsPicker = true, Title = "Chọn thư mục…" });
        }

        NewCardCountChanged?.Invoke(this, _sources.Count(s => s.IsCard));

        if (IsImporting)
        {
            return;
        }

        // A freshly inserted card is almost certainly what the user wants to import.
        var inserted = _sources.FirstOrDefault(s => s.IsCard && newlyInserted.Contains(s.RootPath));
        if (inserted != null)
        {
            SelectSource(inserted);
        }
        else if (_selectedSource == null)
        {
            var first = _sources.FirstOrDefault(s => s.IsCard) ?? _sources.FirstOrDefault(s => s.IsFolder);
            if (first != null)
            {
                SelectSource(first);
            }
            else
            {
                ClearPlan("Cắm thẻ nhớ hoặc chọn một thư mục để bắt đầu.");
            }
        }
    }

    private static SourceOption CreateFolderOption(string path) => new()
    {
        RootPath = path,
        IsFolder = true,
        Title = string.IsNullOrEmpty(Path.GetFileName(path.TrimEnd('\\'))) ? path : Path.GetFileName(path.TrimEnd('\\')),
        Detail = path,
        Status = "Bấm để xem",
        StatusBrush = Muted
    };

    private void SourceCard_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: SourceOption option } || IsImporting)
        {
            return;
        }

        if (option.IsPicker)
        {
            PickFolder();
            return;
        }

        if (option == _selectedSource)
        {
            // Re-read (e.g. after copying more photos onto the card).
            _factsSourcePath = null;
        }
        SelectSource(option);
    }

    private void PickFolder()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "Chọn thư mục chứa ảnh cần import",
            UseDescriptionForTitle = true
        };

        if (!string.IsNullOrWhiteSpace(_settings.LastSourceFolder) && Directory.Exists(_settings.LastSourceFolder))
        {
            dialog.SelectedPath = _settings.LastSourceFolder;
        }

        if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK)
        {
            return;
        }

        _settings.LastSourceFolder = dialog.SelectedPath;
        _settings.Save();

        var existing = _sources.FirstOrDefault(s => (s.IsFolder || s.IsCard) &&
            string.Equals(s.RootPath, dialog.SelectedPath, StringComparison.OrdinalIgnoreCase));
        if (existing == null)
        {
            foreach (var oldFolder in _sources.Where(s => s.IsFolder).ToList())
            {
                _sources.Remove(oldFolder);
            }
            existing = CreateFolderOption(dialog.SelectedPath);
            _sources.Insert(_sources.Count(s => s.IsCard), existing);
        }

        _factsSourcePath = null;
        SelectSource(existing);
    }

    private void SelectSource(SourceOption option)
    {
        foreach (var s in _sources)
        {
            s.IsSelected = s == option;
        }

        _selectedSource = option;
        if (_factsSourcePath != null && string.Equals(_factsSourcePath, option.RootPath, StringComparison.OrdinalIgnoreCase) && _facts != null)
        {
            _ = RebuildPlanAsync();
            return;
        }

        _ = ReadSelectedSourceAsync(option);
    }

    private async Task ReadSelectedSourceAsync(SourceOption option)
    {
        _readCts?.Cancel();
        var cts = new CancellationTokenSource();
        _readCts = cts;

        _facts = null;
        _factsSourcePath = null;
        _plan = null;
        option.Status = "Đang đọc…";
        option.StatusBrush = Accent;
        option.StatusWeight = FontWeights.SemiBold;
        ShowPlanStatus($"Đang đọc {option.Title}…");
        UpdateSummary();

        var progress = new Progress<(int Done, int Total)>(p =>
        {
            if (cts.IsCancellationRequested)
            {
                return;
            }
            var text = p.Total == 0 ? "Đang tìm ảnh và video…" : $"Đang đọc thông tin ảnh {p.Done} / {p.Total}…";
            option.Status = p.Total == 0 ? "Đang đọc…" : $"Đang đọc {p.Done} / {p.Total}";
            ShowPlanStatus(text);
        });

        try
        {
            var facts = await PhotoImportService.ReadSourceAsync(option.RootPath, progress, cts.Token);
            if (cts.IsCancellationRequested || option != _selectedSource)
            {
                return;
            }

            _facts = facts;
            _factsSourcePath = option.RootPath;
            await RebuildPlanAsync();
        }
        catch (OperationCanceledException)
        {
            // another source was picked
        }
        catch (Exception ex)
        {
            if (option == _selectedSource)
            {
                option.Status = "Không đọc được";
                option.StatusBrush = ErrorBrush;
                ClearPlan($"Không đọc được nguồn: {ex.Message}");
            }
        }
    }

    // ===================== Plan / preview =====================

    private async Task RebuildPlanAsync()
    {
        if (_settings == null || _facts == null || _selectedSource == null)
        {
            UpdateSummary();
            return;
        }

        var generation = ++_planGeneration;
        var facts = _facts;
        var root = _settings.DestinationRoot;
        var template = TemplateBuilderService.Serialize(_templateSegments);

        var plan = await Task.Run(() => PhotoImportService.BuildPlan(facts, root, template));
        if (generation != _planGeneration)
        {
            return;
        }

        _plan = plan;
        RenderPlan(plan);
    }

    private void ClearPlan(string message)
    {
        _plan = null;
        _facts = null;
        _factsSourcePath = null;
        TreeItemsControl.ItemsSource = null;
        PanelRenameWarning.Visibility = Visibility.Collapsed;
        ShowPlanStatus(message);
        UpdateSummary();
    }

    private void ShowPlanStatus(string? text)
    {
        TextPlanStatus.Text = text ?? "";
        TextPlanStatus.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void RenderPlan(ImportPlan plan)
    {
        var option = _selectedSource;
        if (option != null)
        {
            var parts = new List<string> { $"{Format.Number(plan.Images)} ảnh" };
            if (plan.Videos > 0)
            {
                parts.Add($"{plan.Videos} video");
            }
            parts.Add(Format.Size(plan.TotalBytes));
            option.SetDetail(string.Join(" · ", parts));

            if (plan.TotalFiles == 0)
            {
                option.Status = "Không có ảnh hay video";
                option.StatusBrush = Muted;
                option.StatusWeight = FontWeights.Normal;
            }
            else if (plan.NewCount + plan.RenameCount > 0)
            {
                option.Status = $"{Format.Number(plan.NewCount + plan.RenameCount)} tệp mới";
                option.StatusBrush = SuccessBrush;
                option.StatusWeight = FontWeights.SemiBold;
            }
            else
            {
                option.Status = "Đã import hết";
                option.StatusBrush = Muted;
                option.StatusWeight = FontWeights.Normal;
            }
        }

        ShowPlanStatus(plan.TotalFiles == 0 ? "Nguồn này không có ảnh hay video nào." : null);
        TreeItemsControl.ItemsSource = BuildTreeRows(plan);

        PanelRenameWarning.Visibility = plan.RenameCount > 0 ? Visibility.Visible : Visibility.Collapsed;
        TextRenameWarning.Text = $"{plan.RenameCount} tệp trùng tên nhưng khác nội dung sẽ được đổi tên thành …_1 để giữ cả hai.";

        UpdateSummary();
    }

    private List<TreeRow> BuildTreeRows(ImportPlan plan)
    {
        const int maxRows = 40;
        var rows = new List<TreeRow>();
        var shown = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var compress = _settings.CompressJpgEnabled;

        // Folders that receive new files first, newest-looking path first.
        var folders = plan.Folders
            .OrderByDescending(f => f.NewCount + f.RenameCount > 0)
            .ThenByDescending(f => f.RelativePath, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var hiddenFolders = 0;
        foreach (var folder in folders)
        {
            if (rows.Count >= maxRows)
            {
                hiddenFolders++;
                continue;
            }

            var segments = folder.RelativePath.Split('\\', StringSplitOptions.RemoveEmptyEntries);
            var hasNew = folder.NewCount + folder.RenameCount > 0;

            // Parent levels not shown yet
            for (var level = 0; level < segments.Length - 1; level++)
            {
                var key = string.Join('\\', segments.Take(level + 1));
                if (shown.Add(key))
                {
                    rows.Add(new TreeRow
                    {
                        Indent = new Thickness(level * 22 + 6, 0, 0, 0),
                        Name = segments[level],
                        NameBrush = TextPrimary,
                        InfoBrush = Muted
                    });
                }
            }

            string info;
            if (hasNew && folder.ExistingCount > 0)
            {
                info = $"+{Format.Number(folder.NewCount + folder.RenameCount)} mới · {Format.Number(folder.ExistingCount)} đã có";
            }
            else if (hasNew)
            {
                info = $"+{Format.Number(folder.NewCount + folder.RenameCount)} mới · {Format.Size(folder.NewBytes)}";
            }
            else
            {
                info = $"{Format.Number(folder.ExistingCount)} đã có, bỏ qua";
            }

            var depth = Math.Max(segments.Length - 1, 0);
            if (shown.Add(folder.RelativePath))
            {
                rows.Add(new TreeRow
                {
                    Indent = new Thickness(depth * 22 + 6, 0, 0, 0),
                    Name = segments.Length > 0 ? segments[^1] : "(thư mục gốc)",
                    Info = info,
                    NameBrush = hasNew ? Accent : Muted,
                    InfoBrush = hasNew ? SuccessBrush : SecondaryBrush,
                    InfoWeight = hasNew ? FontWeights.SemiBold : FontWeights.Normal
                });
            }

            if (compress && folder.CompressibleCount > 0)
            {
                rows.Add(new TreeRow
                {
                    Indent = new Thickness((depth + 1) * 22 + 6, 0, 0, 0),
                    Name = JpgCompressionService.CompressedSubfolderName,
                    Info = $"{Format.Number(folder.CompressibleCount)} bản JPG nén",
                    NameBrush = TextPrimary,
                    InfoBrush = SecondaryBrush
                });
            }
        }

        if (hiddenFolders > 0)
        {
            rows.Add(new TreeRow
            {
                Indent = new Thickness(6, 0, 0, 0),
                Name = $"… và {hiddenFolders} thư mục nữa",
                NameBrush = Muted,
                InfoBrush = Muted
            });
        }

        return rows;
    }

    private void UpdateSummary()
    {
        TextPlanSummary.Inlines.Clear();
        var plan = _plan;
        var canImport = _isTemplateValid && plan != null && _selectedSource != null && !IsImporting;

        if (plan == null)
        {
            TextPlanSummary.Inlines.Add(new System.Windows.Documents.Run(_selectedSource == null
                ? "Chưa chọn nguồn."
                : "Đang xem trước…"));
            TextStartImport.Text = "Import";
            ButtonStartImport.IsEnabled = false;
            return;
        }

        var newFiles = plan.NewCount + plan.RenameCount;
        AddStrong(TextPlanSummary, Format.Number(newFiles));
        TextPlanSummary.Inlines.Add(new System.Windows.Documents.Run(" tệp mới sẽ được chép      "));
        AddStrong(TextPlanSummary, Format.Number(plan.ExistingCount));
        TextPlanSummary.Inlines.Add(new System.Windows.Documents.Run(" đã có, bỏ qua      "));

        var free = Format.FreeSpace(_settings.DestinationRoot);
        TextPlanSummary.Inlines.Add(new System.Windows.Documents.Run("Cần "));
        TextPlanSummary.Inlines.Add(new System.Windows.Documents.Run(Format.Size(plan.NewBytes))
        {
            FontWeight = FontWeights.SemiBold,
            Foreground = TextPrimary
        });
        if (free != null)
        {
            var drive = Path.GetPathRoot(_settings.DestinationRoot)?.TrimEnd('\\') ?? "";
            var notEnough = plan.NewBytes > free.Value;
            TextPlanSummary.Inlines.Add(new System.Windows.Documents.Run($" · ổ {drive} còn {Format.Size(free.Value)}")
            {
                Foreground = notEnough ? ErrorBrush : SecondaryBrush
            });
            if (notEnough)
            {
                canImport = false;
            }
        }

        var compressBackfill = _settings.CompressJpgEnabled && plan.CompressibleCount > 0;
        canImport &= newFiles > 0 || compressBackfill;

        TextStartImport.Text = newFiles > 0 ? $"Import {Format.Number(newFiles)} tệp"
            : compressBackfill ? "Tạo bản nén còn thiếu"
            : "Không có tệp mới";
        ButtonStartImport.IsEnabled = canImport;
    }

    private static void AddStrong(TextBlock target, string text) =>
        target.Inlines.Add(new System.Windows.Documents.Run(text)
        {
            FontSize = 18,
            FontWeight = FontWeights.Bold,
            Foreground = TextPrimary
        });

    // ===================== Folder structure =====================

    private void BuildPresetButtons()
    {
        foreach (var (label, template) in Presets)
        {
            var button = new RadioButton { Content = label, Tag = template, GroupName = "Preset", Style = (Style)FindResource("RadioRow") };
            button.Checked += Preset_Checked;
            _presetButtons.Add(button);
            PresetsPanel.Children.Add(button);
        }

        _customPresetButton = new RadioButton { Content = "Tự tạo…", GroupName = "Preset", Style = (Style)FindResource("RadioRow") };
        _customPresetButton.Checked += Preset_Checked;
        PresetsPanel.Children.Add(_customPresetButton);
    }

    private static string NormalizeTemplate(string template) => template.Replace('/', '\\').Trim().TrimEnd('\\');

    private void SyncPresetSelection(string template)
    {
        _suppressPresetEvents = true;
        var normalized = NormalizeTemplate(template);
        var match = _presetButtons.FirstOrDefault(b => NormalizeTemplate((string)b.Tag) == normalized);
        if (match != null)
        {
            match.IsChecked = true;
            PanelPalette.Visibility = Visibility.Collapsed;
        }
        else
        {
            _customPresetButton.IsChecked = true;
            PanelPalette.Visibility = Visibility.Visible;
        }
        _suppressPresetEvents = false;
    }

    private void Preset_Checked(object sender, RoutedEventArgs e)
    {
        if (_suppressPresetEvents || sender is not RadioButton button)
        {
            return;
        }

        if (button == _customPresetButton)
        {
            PanelPalette.Visibility = Visibility.Visible;
            return;
        }

        PanelPalette.Visibility = Visibility.Collapsed;
        _templateSegments.Clear();
        foreach (var segment in TemplateBuilderService.Parse((string)button.Tag))
        {
            _templateSegments.Add(segment);
        }
        UpdateTemplateFromSegments();
    }

    private void PaletteChip_PreviewMouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement element || element.Tag is not string tokenKey)
        {
            return;
        }

        var data = new System.Windows.DataObject(TokenDragFormat, tokenKey);
        var result = System.Windows.DragDrop.DoDragDrop(element, data, System.Windows.DragDropEffects.Copy);

        // A plain click (no drop anywhere, mouse still on the chip) appends the block at the end.
        if (result == System.Windows.DragDropEffects.None && element.IsMouseOver)
        {
            var definition = TemplateBuilderService.TokenDefinitions.FirstOrDefault(d => d.Key == tokenKey);
            if (definition.Key != null)
            {
                var last = _templateSegments.LastOrDefault();
                if (last is { Kind: SegmentKind.Text } && _templateSegments.Count > 1 &&
                    !last.Text.EndsWith('\\') && !last.Text.EndsWith('/'))
                {
                    last.Text += "\\";
                }
                _templateSegments.Add(TemplateSegment.CreateToken(definition.Key, definition.Label));
                TemplateBuilderService.NormalizeSegments(_templateSegments);
                UpdateTemplateFromSegments();
            }
        }
        e.Handled = true;
    }

    private void SegmentsEditor_DragOver(object sender, System.Windows.DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(TokenDragFormat) ? System.Windows.DragDropEffects.Copy : System.Windows.DragDropEffects.None;
        e.Handled = true;
    }

    private void SegmentsEditor_Drop(object sender, System.Windows.DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(TokenDragFormat))
        {
            return;
        }

        var tokenKey = (string)e.Data.GetData(TokenDragFormat)!;
        var definition = TemplateBuilderService.TokenDefinitions.FirstOrDefault(d => d.Key == tokenKey);
        if (definition.Key == null)
        {
            return;
        }

        var insertIndex = GetInsertionIndex(e.GetPosition(SegmentsItemsControl));
        _templateSegments.Insert(insertIndex, TemplateSegment.CreateToken(definition.Key, definition.Label));
        TemplateBuilderService.NormalizeSegments(_templateSegments);
        UpdateTemplateFromSegments();
        e.Handled = true;
    }

    private int GetInsertionIndex(System.Windows.Point dropPoint)
    {
        for (var i = 0; i < _templateSegments.Count; i++)
        {
            if (SegmentsItemsControl.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement container)
            {
                continue;
            }

            var topLeft = container.TranslatePoint(new System.Windows.Point(0, 0), SegmentsItemsControl);
            var bounds = new Rect(topLeft, new System.Windows.Size(container.ActualWidth, container.ActualHeight));
            if (dropPoint.Y < bounds.Top || dropPoint.Y > bounds.Bottom)
            {
                continue;
            }

            if (dropPoint.X <= bounds.Left + bounds.Width / 2)
            {
                return i;
            }

            if (dropPoint.X <= bounds.Right)
            {
                return i + 1;
            }
        }

        return _templateSegments.Count;
    }

    private void RemoveSegment_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: TemplateSegment segment })
        {
            return;
        }

        var index = _templateSegments.IndexOf(segment);
        if (index < 0)
        {
            return;
        }

        _templateSegments.Remove(segment);

        // Merge the two now-adjacent text segments left behind by the removed block.
        if (index > 0 && index < _templateSegments.Count &&
            _templateSegments[index - 1].Kind == SegmentKind.Text &&
            _templateSegments[index].Kind == SegmentKind.Text)
        {
            _templateSegments[index - 1].Text += _templateSegments[index].Text;
            _templateSegments.RemoveAt(index);
        }

        TemplateBuilderService.NormalizeSegments(_templateSegments);
        UpdateTemplateFromSegments();
    }

    private void TextSegment_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (sender is System.Windows.Controls.TextBox textBox)
        {
            var sanitized = TemplateBuilderService.SanitizeLiteralText(textBox.Text);
            if (sanitized != textBox.Text)
            {
                var caretIndex = Math.Min(textBox.CaretIndex, sanitized.Length);
                textBox.Text = sanitized;
                textBox.CaretIndex = caretIndex;
                return; // the recursive TextChanged call will finish updating state
            }
        }

        UpdateTemplateFromSegments();
    }

    private void UpdateTemplateFromSegments(bool save = true)
    {
        var template = TemplateBuilderService.Serialize(_templateSegments);
        if (save && _settings.PathTemplate != template)
        {
            _settings.PathTemplate = template;
            _settings.Save();
        }

        _isTemplateValid = TemplateBuilderService.Validate(_templateSegments, out var message);
        var isWarning = _isTemplateValid && message != "Hợp lệ";
        TextTemplateValidation.Text = message;
        TextTemplateValidation.Foreground = _isTemplateValid ? (System.Windows.Media.Brush)FindResource("Brush.Warning") : ErrorBrush;
        TextTemplateValidation.Visibility = !_isTemplateValid || isWarning ? Visibility.Visible : Visibility.Collapsed;

        SyncPresetSelection(template);
        _ = RebuildPlanAsync();
        UpdateSummary();
    }

    private void CheckCompressJpg_Changed(object sender, RoutedEventArgs e)
    {
        _settings.CompressJpgEnabled = CheckCompressJpg.IsChecked == true;
        _settings.Save();
        if (_plan != null)
        {
            RenderPlan(_plan);
        }
    }

    // ===================== Import =====================

    private async void ButtonStartImport_Click(object sender, RoutedEventArgs e)
    {
        if (!_isTemplateValid || _selectedSource == null || _plan == null || IsImporting)
        {
            return;
        }

        var source = _selectedSource;
        var destinationRoot = _settings.DestinationRoot;
        var pathTemplate = TemplateBuilderService.Serialize(_templateSegments);
        var facts = _facts;

        if (!Directory.Exists(source.RootPath))
        {
            System.Windows.MessageBox.Show(Window.GetWindow(this), "Không tìm thấy nguồn (thẻ đã bị rút ra?).", "Thiếu nguồn",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            Directory.CreateDirectory(destinationRoot);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(Window.GetWindow(this), $"Không tạo được thư mục lưu ảnh {destinationRoot}: {ex.Message}", "Lỗi",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        BeginImportUi(source);
        _bytesTarget = _plan.NewBytes;
        _importCts = new CancellationTokenSource();
        var progress = new Progress<ImportProgress>(OnImportProgress);
        var importStartedAt = DateTime.Now;
        IReadOnlyCollection<string> updated = Array.Empty<string>();

        try
        {
            var result = await PhotoImportService.RunAsync(
                source.RootPath, destinationRoot, pathTemplate,
                _settings.CompressJpgEnabled, _settings.CompressJpgQuality,
                facts, progress, _importCts.Token);

            updated = result.UpdatedLibraryPaths;

            // Also after Stop: libraries that already got files still move to the top of the list.
            foreach (var relativePath in updated)
            {
                _settings.LibraryImportedAt[relativePath] = importStartedAt;
            }
            if (updated.Count > 0)
            {
                _settings.Save();
            }

            EndImportUi(result, source, null);
        }
        catch (Exception ex)
        {
            EndImportUi(null, source, ex.Message);
        }
        finally
        {
            IsImporting = false;
            _importCts.Dispose();
            _importCts = null;
            ImportProgressChanged?.Invoke(this, null);
        }

        // Files are now in the library: the preview should say so.
        await RebuildPlanAsync();
        ImportFinished?.Invoke(this, updated);
    }

    private void BeginImportUi(SourceOption source)
    {
        IsImporting = true;
        _logRows.Clear();
        _bytesDone = 0;
        _copied = _renamed = _skipped = _errors = _compressed = _videos = 0;
        _importClock = System.Diagnostics.Stopwatch.StartNew();

        PanelSetup.Visibility = Visibility.Collapsed;
        PanelImporting.Visibility = Visibility.Visible;
        TextImportTitle.Text = $"Đang import từ {source.Title}";
        TextImportLead.Text = "Bạn có thể sang Thư viện trong lúc chờ, import vẫn chạy.";
        ButtonStopImport.Visibility = Visibility.Visible;
        ButtonStopImport.IsEnabled = true;
        TextStopImport.Text = "Dừng import";
        ButtonImportMore.Visibility = Visibility.Collapsed;
        ButtonOpenLibrary.Visibility = Visibility.Collapsed;
        PanelCurrentFile.Visibility = Visibility.Visible;
        TextCurrentFile.Text = "";
        TextCurrentFileProgress.Text = "";
        ProgressCurrentFile.Value = 0;
        ProgressImport.Value = 0;
        RunProcessed.Text = "0";
        RunTotal.Text = $" / {Format.Number(_facts?.Count ?? 0)} tệp";
        TextBytesProgress.Text = "";
        TextLogPath.Text = "";
        UpdateStats();
        ImportProgressChanged?.Invoke(this, 0);
    }

    private void OnImportProgress(ImportProgress p)
    {
        // Progress<T> posts asynchronously, so a last report can arrive after the import ended.
        if (!IsImporting)
        {
            return;
        }

        if (p.Phase == ImportPhase.Scanning)
        {
            TextCurrentFile.Text = "Đang quét nguồn…";
            return;
        }

        RunProcessed.Text = Format.Number(p.Processed);
        RunTotal.Text = $" / {Format.Number(p.Total)} tệp";

        if (p.Entry != null)
        {
            var entry = p.Entry;
            switch (entry.Status)
            {
                case ImportStatus.Copied: _copied++; _bytesDone += entry.FileSize; break;
                case ImportStatus.Renamed: _renamed++; _bytesDone += entry.FileSize; break;
                case ImportStatus.Skipped: _skipped++; break;
                case ImportStatus.Error: _errors++; break;
            }
            if (entry.CompressedCopyCreated)
            {
                _compressed++;
            }
            if (entry.Status is ImportStatus.Copied or ImportStatus.Renamed && MediaExtensions.IsVideo(entry.FileName))
            {
                _videos++;
            }

            _logRows.Insert(0, ToLogRow(entry));
            if (_logRows.Count > 3000)
            {
                _logRows.RemoveAt(_logRows.Count - 1);
            }

            UpdateStats();
            UpdateOverallProgress(p, 0);
            return;
        }

        if (p.CurrentFileName == null || _importCts?.IsCancellationRequested == true)
        {
            return; // keep showing "Đang dừng..." once Stop was pressed
        }

        TextCurrentFile.Text = p.CurrentFileName;
        var showBytes = p.CurrentFileSize >= FileProgressMinSize && p.CurrentFileBytesCopied > 0;
        ProgressCurrentFile.Value = p.CurrentFileSize > 0 ? (double)p.CurrentFileBytesCopied / p.CurrentFileSize : 0;
        TextCurrentFileProgress.Text = showBytes
            ? $"{Format.SizePair(p.CurrentFileBytesCopied, p.CurrentFileSize)}" +
              (p.CurrentFileBytesPerSecond > 0 ? $" · {Format.Size((long)p.CurrentFileBytesPerSecond)}/s" : "")
            : Format.Size(p.CurrentFileSize);

        UpdateOverallProgress(p, p.CurrentFileBytesCopied);
    }

    private void UpdateOverallProgress(ImportProgress p, long currentFileBytes)
    {
        double fraction;
        var done = _bytesDone + currentFileBytes;
        if (_bytesTarget > 0)
        {
            fraction = Math.Min(1, (double)done / _bytesTarget);
            var elapsed = _importClock.Elapsed.TotalSeconds;
            var eta = "";
            if (elapsed > 3 && done > 0 && done < _bytesTarget)
            {
                var remaining = (_bytesTarget - done) / (done / elapsed);
                eta = $" · còn khoảng {Format.Duration(remaining)}";
            }
            TextBytesProgress.Text = Format.SizePair(Math.Min(done, _bytesTarget), _bytesTarget) + eta;
        }
        else
        {
            fraction = p.Total > 0 ? (double)p.Processed / p.Total : 0;
        }

        ProgressImport.Value = fraction;
        ImportProgressChanged?.Invoke(this, fraction);
    }

    private void UpdateStats()
    {
        TextStatCopied.Text = Format.Number(_copied);
        TextStatRenamed.Text = Format.Number(_renamed);
        TextStatSkipped.Text = Format.Number(_skipped);
        TextStatCompressed.Text = Format.Number(_compressed);
        TextStatErrors.Text = Format.Number(_errors);
        TextStatErrors.Foreground = _errors > 0 ? ErrorBrush : TextPrimary;
    }

    private LogRow ToLogRow(LogEntry entry)
    {
        string? folder = null;
        if (entry.Destination != null)
        {
            var directory = Path.GetDirectoryName(entry.Destination);
            if (directory != null)
            {
                folder = Path.GetRelativePath(_settings.DestinationRoot, directory);
                if (folder == ".")
                {
                    folder = "(thư mục gốc)";
                }
            }
        }

        var (text, brush) = entry.Status switch
        {
            ImportStatus.Copied => ("Đã chép", SuccessBrush),
            ImportStatus.Renamed => ("Đổi tên", (System.Windows.Media.Brush)FindResource("Brush.Warning")),
            ImportStatus.Skipped => ("Bỏ qua", SecondaryBrush),
            _ => ("Lỗi", ErrorBrush)
        };

        return new LogRow
        {
            FileName = entry.FileName,
            StatusText = text,
            StatusBrush = brush,
            CameraFolder = entry.CameraFolder,
            Destination = entry.Destination,
            DestinationFolder = folder,
            Message = entry.Message
        };
    }

    private void EndImportUi(ImportResult? result, SourceOption source, string? error)
    {
        ButtonStopImport.Visibility = Visibility.Collapsed;
        PanelCurrentFile.Visibility = Visibility.Collapsed;
        ButtonImportMore.Visibility = Visibility.Visible;

        if (result == null)
        {
            TextImportTitle.Text = "Import thất bại";
            TextImportLead.Text = error ?? "";
            return;
        }

        var added = result.Copied + result.Renamed;
        ButtonOpenLibrary.Visibility = added > 0 ? Visibility.Visible : Visibility.Collapsed;
        TextLogPath.Text = result.LogFilePath ?? "";
        TextLogPath.ToolTip = result.LogFilePath;

        if (_bytesTarget > 0)
        {
            TextBytesProgress.Text = Format.SizePair(Math.Min(_bytesDone, _bytesTarget), _bytesTarget);
        }
        if (!result.Cancelled)
        {
            ProgressImport.Value = 1;
        }

        var videoNote = result.Videos > 0 ? $" (trong đó {result.Videos} video)" : "";
        var errorNote = result.Errors > 0 ? $" {result.Errors} tệp lỗi, xem nhật ký bên dưới." : "";
        TextImportTitle.Text = result.Cancelled ? $"Đã dừng import từ {source.Title}" : $"Đã import xong từ {source.Title}";
        TextImportLead.Text = result.Cancelled
            ? $"Đã dừng sau {Format.Number(result.Processed)} / {Format.Number(result.Total)} tệp. Đã chép {Format.Number(added)} tệp{videoNote}; tệp đang chép dở đã được xóa.{errorNote}"
            : added > 0
                ? $"Đã chép {Format.Number(added)} tệp{videoNote} vào {_settings.DestinationRoot}.{errorNote}"
                : $"Không có tệp mới để chép.{errorNote}";
    }

    private void ButtonStopImport_Click(object sender, RoutedEventArgs e) => RequestStop();

    /// <summary>Stops the running import (the half-copied file is removed). Safe to call when idle.</summary>
    public void RequestStop()
    {
        if (_importCts == null || _importCts.IsCancellationRequested)
        {
            return;
        }

        _importCts.Cancel();
        ButtonStopImport.IsEnabled = false;
        TextStopImport.Text = "Đang dừng…";
        TextCurrentFile.Text = "Đang dừng… (tệp đang chép dở sẽ được xóa)";
        TextCurrentFileProgress.Text = "";
    }

    private void ButtonImportMore_Click(object sender, RoutedEventArgs e)
    {
        PanelImporting.Visibility = Visibility.Collapsed;
        PanelSetup.Visibility = Visibility.Visible;
        UpdateSummary();
        RefreshSources();
    }

    private void ButtonOpenLibrary_Click(object sender, RoutedEventArgs e) => OpenLibraryRequested?.Invoke(this, EventArgs.Empty);

    // ===================== Brushes =====================

    private static System.Windows.Media.Brush Res(string key) => (System.Windows.Media.Brush)System.Windows.Application.Current.FindResource(key);
    private static System.Windows.Media.Brush Accent => Res("Brush.Accent");
    private static System.Windows.Media.Brush Muted => Res("Brush.TextMuted");
    private static System.Windows.Media.Brush SecondaryBrush => Res("Brush.TextSecondary");
    private static System.Windows.Media.Brush TextPrimary => Res("Brush.TextPrimary");
    private static System.Windows.Media.Brush SuccessBrush => Res("Brush.Success");
    private static System.Windows.Media.Brush ErrorBrush => Res("Brush.Error");
}
