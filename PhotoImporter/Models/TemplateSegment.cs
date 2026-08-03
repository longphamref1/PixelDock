using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace PhotoImporter.Models;

public enum SegmentKind
{
    Token,
    Text
}

public class TemplateSegment : INotifyPropertyChanged
{
    public SegmentKind Kind { get; }
    public string TokenKey { get; }
    public string TokenLabel { get; }

    private string _text;
    public string Text
    {
        get => _text;
        set
        {
            if (_text != value)
            {
                _text = value;
                OnPropertyChanged();
            }
        }
    }

    private TemplateSegment(SegmentKind kind, string tokenKey, string tokenLabel, string text)
    {
        Kind = kind;
        TokenKey = tokenKey;
        TokenLabel = tokenLabel;
        _text = text;
    }

    public static TemplateSegment CreateToken(string key, string label) =>
        new(SegmentKind.Token, key, label, "");

    public static TemplateSegment CreateText(string text = "") =>
        new(SegmentKind.Text, "", "", text);

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
