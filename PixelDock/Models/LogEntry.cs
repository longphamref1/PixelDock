namespace PixelDock.Models;

public enum ImportStatus
{
    Copied,
    Renamed,
    Skipped,
    Error
}

public class LogEntry
{
    public required string FileName { get; init; }
    public required ImportStatus Status { get; init; }
    public string? CameraFolder { get; init; }
    public string? SourcePath { get; init; }
    public string? Destination { get; init; }
    public string? Message { get; init; }

    /// <summary>Size of the source file in bytes.</summary>
    public long FileSize { get; init; }

    /// <summary>True when this import also wrote a compressed JPG copy into the "Nén" subfolder.</summary>
    public bool CompressedCopyCreated { get; init; }

    public string StatusText => Status switch
    {
        ImportStatus.Copied => "Đã copy",
        ImportStatus.Renamed => "Đã copy (đổi tên)",
        ImportStatus.Skipped => "Bỏ qua (trùng)",
        ImportStatus.Error => "Lỗi",
        _ => Status.ToString()
    };
}
