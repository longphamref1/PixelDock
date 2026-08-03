using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace PhotoImporter.Models;

public class PhotoLibrary : INotifyPropertyChanged
{
    public required string RelativePath { get; init; }
    public required string FullPath { get; init; }
    public required string AutoName { get; init; }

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
