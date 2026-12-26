using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media.Imaging;

namespace PixelDock.Models;

public class PhotoItem : INotifyPropertyChanged
{
    public required string FullPath { get; init; }
    public required string FileName { get; init; }
    public required string RelativeFolder { get; init; }

    public bool IsVideo => Services.MediaExtensions.IsVideo(FullPath);

    private BitmapSource? _thumbnail;
    public BitmapSource? Thumbnail
    {
        get => _thumbnail;
        set
        {
            _thumbnail = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasThumbnail));
        }
    }

    public bool HasThumbnail => _thumbnail != null;

    private bool _isMarkedForDelete;
    public bool IsMarkedForDelete
    {
        get => _isMarkedForDelete;
        set
        {
            if (_isMarkedForDelete != value)
            {
                _isMarkedForDelete = value;
                OnPropertyChanged();
            }
        }
    }

    private bool _isLiked;
    public bool IsLiked
    {
        get => _isLiked;
        set
        {
            if (_isLiked != value)
            {
                _isLiked = value;
                OnPropertyChanged();
            }
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
