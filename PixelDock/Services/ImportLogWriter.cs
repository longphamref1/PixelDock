using System.IO;
using PixelDock.Models;

namespace PixelDock.Services;

public sealed class ImportLogWriter : IDisposable
{
    public string LogFilePath { get; }

    private readonly StreamWriter _writer;

    public ImportLogWriter(string destinationRoot)
    {
        var logDirectory = Path.Combine(destinationRoot, "_ImportLogs");
        Directory.CreateDirectory(logDirectory);

        LogFilePath = Path.Combine(logDirectory, $"import_{DateTime.Now:yyyyMMdd_HHmmss}.log");
        _writer = new StreamWriter(LogFilePath, append: true) { AutoFlush = true };
    }

    public void WriteHeader(string sourceFolder, string destinationRoot)
    {
        _writer.WriteLine($"===== Import lúc {DateTime.Now:yyyy-MM-dd HH:mm:ss} =====");
        _writer.WriteLine($"Nguồn: {sourceFolder}");
        _writer.WriteLine($"Đích: {destinationRoot}");
        _writer.WriteLine();
    }

    public void WriteEntry(LogEntry entry)
    {
        var timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        var line = $"{timestamp} | {entry.StatusText,-16} | {entry.CameraFolder ?? "-",-16} | {entry.SourcePath} -> {entry.Destination ?? "-"}";
        if (!string.IsNullOrWhiteSpace(entry.Message))
        {
            line += $" | {entry.Message}";
        }

        _writer.WriteLine(line);
    }

    public void WriteCancelled(int processed, int total)
    {
        _writer.WriteLine();
        _writer.WriteLine($"===== Đã dừng import theo yêu cầu sau {processed} / {total} file (file đang copy dở đã được xóa) =====");
    }

    public void WriteSummary(int total, int copied, int renamed, int skipped, int errors)
    {
        _writer.WriteLine();
        _writer.WriteLine($"Tổng: {total} | Đã copy: {copied} | Đổi tên: {renamed} | Bỏ qua (trùng): {skipped} | Lỗi: {errors}");
    }

    public void Dispose()
    {
        _writer.Dispose();
    }
}
