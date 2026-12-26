using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms;
using System.Windows.Input;
using PixelDock.Models;
using PixelDock.Services;

namespace PixelDock.Views;

/// <summary>Cài đặt: destination folder, import defaults (folder structure shown, JPG compression),
/// and the like / mark-for-delete shortcut keys.</summary>
public partial class SettingsView : System.Windows.Controls.UserControl
{
    private AppSettings _settings = null!;
    private bool _loading;
    private bool _capturingLike;
    private bool _capturingDelete;

    public event EventHandler? DestinationChanged;
    public event EventHandler? ImportDefaultsChanged;
    public event EventHandler? ShortcutsChanged;

    public SettingsView()
    {
        InitializeComponent();
    }

    public void Initialize(AppSettings settings)
    {
        _settings = settings;
        Refresh();
    }

    /// <summary>Re-reads the shared settings (the import screen may have changed the folder structure).</summary>
    public void Refresh()
    {
        _loading = true;
        TextDestination.Text = _settings.DestinationRoot;
        CheckCompress.IsChecked = _settings.CompressJpgEnabled;
        Quality85.IsChecked = _settings.CompressJpgQuality >= 80;
        Quality75.IsChecked = _settings.CompressJpgQuality is >= 70 and < 80;
        Quality60.IsChecked = _settings.CompressJpgQuality < 70;
        QualityGroup.IsEnabled = _settings.CompressJpgEnabled;
        TemplateChips.ItemsSource = BuildTemplateChips(_settings.PathTemplate);
        ResetCapture();
        _loading = false;
    }

    /// <summary>The folder structure as read-only chips: tokens in the accent colour, "Loại" light.</summary>
    public static List<UIElement> BuildTemplateChips(string template)
    {
        var app = System.Windows.Application.Current;
        var chips = new List<UIElement>();
        foreach (var segment in TemplateBuilderService.Parse(template))
        {
            if (segment.Kind == SegmentKind.Token)
            {
                var isType = segment.TokenKey == "loai";
                chips.Add(new Border
                {
                    Height = 28,
                    Padding = new Thickness(10, 0, 10, 0),
                    Margin = new Thickness(0, 2, 6, 2),
                    CornerRadius = new CornerRadius(6),
                    Background = (System.Windows.Media.Brush)app.FindResource(isType ? "Brush.TextPrimary" : "Brush.Accent"),
                    Child = new TextBlock
                    {
                        Text = isType ? "Loại" : segment.TokenLabel,
                        FontSize = 13,
                        FontWeight = FontWeights.Medium,
                        Foreground = (System.Windows.Media.Brush)app.FindResource("Brush.OnAccent"),
                        VerticalAlignment = VerticalAlignment.Center
                    }
                });
            }
            else if (!string.IsNullOrEmpty(segment.Text))
            {
                chips.Add(new TextBlock
                {
                    Text = segment.Text,
                    FontFamily = (System.Windows.Media.FontFamily)app.FindResource("Font.Mono"),
                    FontSize = 14,
                    FontWeight = FontWeights.Medium,
                    Foreground = (System.Windows.Media.Brush)app.FindResource("Brush.TextDisabled"),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 6, 0)
                });
            }
        }

        return chips;
    }

    // ----- Destination -----

    private void ButtonChangeDestination_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "Chọn thư mục lưu ảnh",
            UseDescriptionForTitle = true
        };

        if (System.IO.Directory.Exists(_settings.DestinationRoot))
        {
            dialog.SelectedPath = _settings.DestinationRoot;
        }

        if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK && dialog.SelectedPath != _settings.DestinationRoot)
        {
            _settings.DestinationRoot = dialog.SelectedPath;
            _settings.Save();
            TextDestination.Text = _settings.DestinationRoot;
            DestinationChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    // ----- Compression -----

    private void CheckCompress_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        _settings.CompressJpgEnabled = CheckCompress.IsChecked == true;
        QualityGroup.IsEnabled = _settings.CompressJpgEnabled;
        _settings.Save();
        ImportDefaultsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Quality_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not System.Windows.Controls.RadioButton { Tag: string tag } || !int.TryParse(tag, out var quality))
        {
            return;
        }

        _settings.CompressJpgQuality = quality;
        _settings.Save();
        ImportDefaultsChanged?.Invoke(this, EventArgs.Empty);
    }

    // ----- Shortcuts -----

    private static string KeyLabel(string keyName) =>
        keyName.Length == 2 && keyName[0] == 'D' && char.IsDigit(keyName[1]) ? keyName[1..] : keyName;

    private void ResetCapture()
    {
        _capturingLike = _capturingDelete = false;
        ButtonCaptureLike.Content = KeyLabel(_settings.LikeKeyName);
        ButtonCaptureDelete.Content = KeyLabel(_settings.MarkDeleteKeyName);
        ButtonCaptureLike.BorderBrush = ButtonCaptureDelete.BorderBrush = (System.Windows.Media.Brush)FindResource("Brush.BorderStrong");
        ButtonCaptureLike.Foreground = ButtonCaptureDelete.Foreground = (System.Windows.Media.Brush)FindResource("Brush.TextPrimary");
    }

    private void StartCapture(System.Windows.Controls.Button button)
    {
        button.Content = "Nhấn phím…";
        button.BorderBrush = (System.Windows.Media.Brush)FindResource("Brush.Accent");
        button.Foreground = (System.Windows.Media.Brush)FindResource("Brush.Accent");
        PanelKeyError.Visibility = Visibility.Collapsed;
    }

    private void ButtonCaptureLike_Click(object sender, RoutedEventArgs e)
    {
        ResetCapture();
        _capturingLike = true;
        StartCapture(ButtonCaptureLike);
    }

    private void ButtonCaptureDelete_Click(object sender, RoutedEventArgs e)
    {
        ResetCapture();
        _capturingDelete = true;
        StartCapture(ButtonCaptureDelete);
    }

    private void ShowKeyError(string message)
    {
        TextKeyError.Text = message;
        PanelKeyError.Visibility = Visibility.Visible;
    }

    private void UserControl_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (!_capturingLike && !_capturingDelete)
        {
            return;
        }

        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key is Key.Escape)
        {
            ResetCapture();
            return;
        }

        if (key is Key.Left or Key.Right or Key.Up or Key.Down or Key.Enter or Key.Space or Key.Tab)
        {
            ShowKeyError($"Phím {(key == Key.Space ? "Space" : key.ToString())} dùng để điều hướng, hãy chọn phím khác.");
            return;
        }

        var isLetter = key is >= Key.A and <= Key.Z;
        var isDigit = key is >= Key.D0 and <= Key.D9;
        if (!(isLetter || isDigit) || Keyboard.Modifiers != ModifierKeys.None)
        {
            if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift)
            {
                return; // wait for the actual key
            }
            ShowKeyError("Chỉ dùng một chữ cái hoặc chữ số, không kèm Ctrl/Alt/Shift.");
            return;
        }

        var name = key.ToString();
        var other = _capturingLike ? _settings.MarkDeleteKeyName : _settings.LikeKeyName;
        if (name == other)
        {
            ShowKeyError($"Phím {KeyLabel(name)} đang dùng cho thao tác khác.");
            return;
        }

        if (key == Key.I)
        {
            ShowKeyError("Phím I đang dùng cho Thông số chụp.");
            return;
        }

        if (_capturingLike)
        {
            _settings.LikeKeyName = name;
        }
        else
        {
            _settings.MarkDeleteKeyName = name;
        }

        _settings.Save();
        ResetCapture();
        ShortcutsChanged?.Invoke(this, EventArgs.Empty);
    }
}
