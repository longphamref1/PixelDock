using System.ComponentModel;
using System.Windows;
using PhotoImporter.Models;

namespace PhotoImporter;

public partial class DeleteReviewWindow : Window
{
    private readonly List<PhotoItem> _candidates;

    public DeleteReviewWindow(List<PhotoItem> candidates)
    {
        InitializeComponent();

        _candidates = candidates;
        ReviewItemsControl.ItemsSource = _candidates;

        foreach (var photo in _candidates)
        {
            photo.PropertyChanged += Photo_PropertyChanged;
        }

        UpdateCount();
    }

    private void Photo_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PhotoItem.IsMarkedForDelete))
        {
            UpdateCount();
        }
    }

    private void UpdateCount()
    {
        var count = _candidates.Count(p => p.IsMarkedForDelete);
        TextReviewCount.Text = $"{count} ảnh sẽ bị xóa";
        ButtonConfirmDelete.IsEnabled = count > 0;
    }

    private void ButtonCancelReview_Click(object sender, RoutedEventArgs e)
    {
        Cleanup();
        DialogResult = false;
    }

    private void ButtonConfirmDelete_Click(object sender, RoutedEventArgs e)
    {
        var toDelete = _candidates.Where(p => p.IsMarkedForDelete).ToList();
        if (toDelete.Count == 0)
        {
            return;
        }

        var confirm = System.Windows.MessageBox.Show(this,
            $"Bạn có CHẮC CHẮN muốn xóa {toDelete.Count} ảnh này? Ảnh sẽ được chuyển vào Thùng rác Windows.",
            "Xác nhận xóa lần cuối", MessageBoxButton.YesNo, MessageBoxImage.Warning);

        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        var errors = 0;
        foreach (var photo in toDelete)
        {
            try
            {
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(
                    photo.FullPath,
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                    Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            }
            catch
            {
                errors++;
            }
        }

        Cleanup();

        var deletedCount = toDelete.Count - errors;
        var message = errors == 0
            ? $"Đã xóa {deletedCount} ảnh."
            : $"Đã xóa {deletedCount} ảnh, {errors} ảnh bị lỗi (có thể đang được ứng dụng khác sử dụng).";
        System.Windows.MessageBox.Show(this, message, "Kết quả", MessageBoxButton.OK, MessageBoxImage.Information);

        DialogResult = true;
    }

    private void Cleanup()
    {
        foreach (var photo in _candidates)
        {
            photo.PropertyChanged -= Photo_PropertyChanged;
        }
    }
}
