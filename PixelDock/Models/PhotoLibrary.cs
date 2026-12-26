using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace PixelDock.Models;

public class PhotoLibrary : INotifyPropertyChanged
{
    public required string RelativePath { get; init; }
    public required string FullPath { get; init; }
    public required string AutoName { get; init; }

    /// <summary>When new files were last imported into this library (sidebar sort key, newest first).</summary>
    public DateTime LastImportedAt { get; init; }

    /// <summary>Number of photos/videos directly in the folder.</summary>
    public int MediaCount { get; init; }

    /// <summary>Sidebar tree: group header (usually the camera) and the short label under it ("24/12/2026 · RAW").</summary>
    public string GroupName { get; init; } = "";
    public string ShortName { get; init; } = "";

    private string _displayName = "";
    public string DisplayName
    {
        get => _displayName;
        set
        {
            if (_displayName != value)
            {
                _displayName = value;
                OnPropertyChanged();
            }
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
