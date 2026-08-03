using System.Windows;
using System.Windows.Input;
using PhotoImporter.Services;

namespace PhotoImporter;

public partial class ConfigWindow : Window
{
    private readonly AppSettings _settings;
    private bool _capturingLike;
    private bool _capturingDelete;

    public ConfigWindow()
    {
        InitializeComponent();

        _settings = AppSettings.Load();
        ButtonCaptureLikeKey.Content = _settings.LikeKeyName;
        ButtonCaptureDeleteKey.Content = _settings.MarkDeleteKeyName;
    }

    private void ButtonCaptureLikeKey_Click(object sender, RoutedEventArgs e)
    {
        _capturingLike = true;
        _capturingDelete = false;
        ButtonCaptureLikeKey.Content = "Nhấn phím...";
        TextConfigMessage.Text = "";
    }

    private void ButtonCaptureDeleteKey_Click(object sender, RoutedEventArgs e)
    {
        _capturingDelete = true;
        _capturingLike = false;
        ButtonCaptureDeleteKey.Content = "Nhấn phím...";
        TextConfigMessage.Text = "";
    }

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (!_capturingLike && !_capturingDelete)
        {
            return;
        }

        e.Handled = true;
        var pressedKey = e.Key;

        if (pressedKey is Key.Escape or Key.Left or Key.Right or Key.Enter or Key.Tab)
        {
            TextConfigMessage.Text = "Phím này không thể dùng vì đã dành cho điều hướng (mũi tên/Esc/Enter/Tab).";
            ResetCaptureButtons();
            return;
        }

        if (_capturingLike && pressedKey.ToString() == _settings.MarkDeleteKeyName)
        {
            TextConfigMessage.Text = "Phím này đang được dùng cho \"Đánh dấu xóa\". Hãy chọn phím khác.";
            ResetCaptureButtons();
            return;
        }

        if (_capturingDelete && pressedKey.ToString() == _settings.LikeKeyName)
        {
            TextConfigMessage.Text = "Phím này đang được dùng cho \"Thích ảnh\". Hãy chọn phím khác.";
            ResetCaptureButtons();
            return;
        }

        if (_capturingLike)
        {
            _settings.LikeKeyName = pressedKey.ToString();
            ButtonCaptureLikeKey.Content = _settings.LikeKeyName;
        }
        else if (_capturingDelete)
        {
            _settings.MarkDeleteKeyName = pressedKey.ToString();
            ButtonCaptureDeleteKey.Content = _settings.MarkDeleteKeyName;
        }

        _settings.Save();
        _capturingLike = false;
        _capturingDelete = false;
    }

    private void ResetCaptureButtons()
    {
        ButtonCaptureLikeKey.Content = _settings.LikeKeyName;
        ButtonCaptureDeleteKey.Content = _settings.MarkDeleteKeyName;
        _capturingLike = false;
        _capturingDelete = false;
    }

    private void ButtonCloseConfig_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
