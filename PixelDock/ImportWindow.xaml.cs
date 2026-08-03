using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms;
using PhotoImporter.Models;
using PhotoImporter.Services;

namespace PhotoImporter;

public partial class ImportWindow : Window
{
    private const string TokenDragFormat = "PhotoImporterToken";

    private readonly AppSettings _settings;
    private readonly ObservableCollection<LogEntry> _logEntries = new();
    private readonly ObservableCollection<TemplateSegment> _templateSegments = new();
    private CancellationTokenSource? _cancellationTokenSource;
    private bool _isTemplateValid = true;
    private bool _isImporting;

    public ImportWindow()
    {
        InitializeComponent();

        _settings = AppSettings.Load();
        TextDestinationRoot.Text = _settings.DestinationRoot;
        TextSourceFolder.Text = _settings.LastSourceFolder;

        ListLog.ItemsSource = _logEntries;

        foreach (var segment in TemplateBuilderService.Parse(_settings.PathTemplate))
        {
            _templateSegments.Add(segment);
        }
        SegmentsItemsControl.ItemsSource = _templateSegments;
        UpdateTemplateFromSegments();

        RefreshRemovableDrives();
    }

    // ----- Path template builder -----

    private void PresetButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement element || element.Tag is not string template)
        {
            return;
        }

        var parsed = TemplateBuilderService.Parse(template);
        _templateSegments.Clear();
        foreach (var segment in parsed)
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
        System.Windows.DragDrop.DoDragDrop(element, data, System.Windows.DragDropEffects.Copy);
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

        var dropPoint = e.GetPosition(SegmentsItemsControl);
        var insertIndex = GetInsertionIndex(dropPoint);

        _templateSegments.Insert(insertIndex, TemplateSegment.CreateToken(definition.Key, definition.Label));
        TemplateBuilderService.NormalizeSegments(_templateSegments);
        UpdateTemplateFromSegments();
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

            var midX = bounds.Left + bounds.Width / 2;
            if (dropPoint.X <= midX)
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
        if (sender is not FrameworkElement element || element.DataContext is not TemplateSegment segment)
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

    private void UpdateTemplateFromSegments()
    {
        var template = TemplateBuilderService.Serialize(_templateSegments);
        _settings.PathTemplate = template;
        _settings.Save();

        _isTemplateValid = TemplateBuilderService.Validate(_templateSegments, out var message);
        TextTemplateValidation.Text = (_isTemplateValid ? "✓ " : "✗ ") + message;
        TextTemplateValidation.Foreground = _isTemplateValid
            ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x4C, 0xD9, 0x64))
            : (System.Windows.Media.Brush)FindResource("Brush.Error");
        RefreshStartButtonState();

        UpdateTemplatePreview(template);
    }

    private void UpdateTemplatePreview(string template)
    {
        var sampleContext = new TemplateContext("Nikon D810", DateTime.Now, "RAW");
        var sampleResolved = PathTemplateResolver.Resolve(template, sampleContext);
        var sampleSegments = PathTemplateResolver.SplitIntoSanitizedSegments(sampleResolved);
        var sampleDestinationRoot = string.IsNullOrWhiteSpace(TextDestinationRoot.Text) ? "D:\\Photos" : TextDestinationRoot.Text;
        var samplePath = System.IO.Path.Combine(new[] { sampleDestinationRoot }.Concat(sampleSegments).ToArray());
        TextTemplatePreview.Text = $"Ví dụ: {samplePath}\\IMG_0001.NEF";
    }

    private void RefreshStartButtonState()
    {
        ButtonStartImport.IsEnabled = _isTemplateValid && !_isImporting;
    }

    // ----- Source / destination selection -----

    private void SourceMode_Changed(object sender, RoutedEventArgs e)
    {
        if (PanelFolderSource == null || PanelCardSource == null)
        {
            return;
        }

        var useFolder = RadioSourceFolder.IsChecked == true;
        PanelFolderSource.Visibility = useFolder ? Visibility.Visible : Visibility.Collapsed;
        PanelCardSource.Visibility = useFolder ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ButtonBrowseSource_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "Chọn thư mục chứa ảnh cần import",
            UseDescriptionForTitle = true
        };

        if (!string.IsNullOrWhiteSpace(TextSourceFolder.Text) && System.IO.Directory.Exists(TextSourceFolder.Text))
        {
            dialog.SelectedPath = TextSourceFolder.Text;
        }

        if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
        {
            TextSourceFolder.Text = dialog.SelectedPath;
            _settings.LastSourceFolder = dialog.SelectedPath;
            _settings.Save();
        }
    }

    private void ButtonRefreshDrives_Click(object sender, RoutedEventArgs e)
    {
        RefreshRemovableDrives();
    }

    private void RefreshRemovableDrives()
    {
        var drives = RemovableDriveService.GetRemovableDrives();
        ComboRemovableDrives.ItemsSource = drives;
        if (drives.Count > 0)
        {
            ComboRemovableDrives.SelectedIndex = 0;
        }
    }

    private void ButtonChangeDestination_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "Chọn thư mục lưu ảnh cố định",
            UseDescriptionForTitle = true
        };

        if (System.IO.Directory.Exists(TextDestinationRoot.Text))
        {
            dialog.SelectedPath = TextDestinationRoot.Text;
        }

        if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
        {
            TextDestinationRoot.Text = dialog.SelectedPath;
            _settings.DestinationRoot = dialog.SelectedPath;
            _settings.Save();
            UpdateTemplateFromSegments();
        }
    }

    // ----- Import -----

    private async void ButtonStartImport_Click(object sender, RoutedEventArgs e)
    {
        if (!_isTemplateValid)
        {
            System.Windows.MessageBox.Show(this, "Cấu trúc thư mục lưu ảnh chưa hợp lệ. Vui lòng sửa lại trước khi import.",
                "Cấu trúc không hợp lệ", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        string? sourceFolder = RadioSourceFolder.IsChecked == true
            ? TextSourceFolder.Text
            : (ComboRemovableDrives.SelectedItem as RemovableDrive)?.RootPath;

        if (string.IsNullOrWhiteSpace(sourceFolder) || !System.IO.Directory.Exists(sourceFolder))
        {
            System.Windows.MessageBox.Show(this, "Vui lòng chọn thư mục nguồn hoặc thẻ nhớ hợp lệ.",
                "Thiếu thông tin", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var destinationRoot = TextDestinationRoot.Text;
        if (string.IsNullOrWhiteSpace(destinationRoot))
        {
            System.Windows.MessageBox.Show(this, "Vui lòng chọn thư mục lưu ảnh cố định.",
                "Thiếu thông tin", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        System.IO.Directory.CreateDirectory(destinationRoot);

        var pathTemplate = TemplateBuilderService.Serialize(_templateSegments);

        _logEntries.Clear();
        ProgressImport.Value = 0;
        TextProgressCount.Text = "0 / 0";
        _isImporting = true;
        RefreshStartButtonState();
        TextStatus.Text = "Đang import...";

        _cancellationTokenSource = new CancellationTokenSource();

        var progress = new Progress<ImportProgress>(p =>
        {
            ProgressImport.Maximum = Math.Max(p.Total, 1);
            ProgressImport.Value = p.Processed;
            TextProgressCount.Text = $"{p.Processed} / {p.Total}";
            _logEntries.Add(p.Entry);
        });

        try
        {
            var result = await PhotoImportService.RunAsync(sourceFolder, destinationRoot, pathTemplate, progress, _cancellationTokenSource.Token);

            TextStatus.Text = $"Hoàn tất. Đã copy {result.Copied}, đổi tên {result.Renamed}, bỏ qua (trùng) {result.Skipped}, lỗi {result.Errors}. " +
                               $"Nhật ký: {result.LogFilePath}";
        }
        catch (OperationCanceledException)
        {
            TextStatus.Text = "Đã hủy import.";
        }
        catch (Exception ex)
        {
            TextStatus.Text = "Import thất bại.";
            System.Windows.MessageBox.Show(this, ex.Message, "Lỗi", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _isImporting = false;
            RefreshStartButtonState();
        }
    }
}
