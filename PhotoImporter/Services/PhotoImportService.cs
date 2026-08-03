using System.IO;
using MetadataExtractor;
using PhotoImporter.Models;

namespace PhotoImporter.Services;

public class ImportProgress
{
    public int Total { get; init; }
    public int Processed { get; init; }
    public required LogEntry Entry { get; init; }
}

public class ImportResult
{
    public required string LogFilePath { get; init; }
    public int Copied { get; init; }
    public int Renamed { get; init; }
    public int Skipped { get; init; }
    public int Errors { get; init; }
}

public static class PhotoImportService
{
    public static async Task<ImportResult> RunAsync(
        string sourceFolder,
        string destinationRoot,
        string pathTemplate,
        IProgress<ImportProgress> progress,
        CancellationToken cancellationToken)
    {
        var files = System.IO.Directory
            .EnumerateFiles(sourceFolder, "*.*", SearchOption.AllDirectories)
            .Where(f => SupportedImageExtensions.All.Contains(Path.GetExtension(f).ToLowerInvariant()))
            .ToList();

        var total = files.Count;
        var processed = 0;
        var copied = 0;
        var renamed = 0;
        var skipped = 0;
        var errors = 0;

        using var logWriter = new ImportLogWriter(destinationRoot);
        logWriter.WriteHeader(sourceFolder, destinationRoot);

        try
        {
            foreach (var filePath in files)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var entry = await Task.Run(() => ImportOneFile(filePath, destinationRoot, pathTemplate), cancellationToken);
                logWriter.WriteEntry(entry);

                switch (entry.Status)
                {
                    case ImportStatus.Copied: copied++; break;
                    case ImportStatus.Renamed: renamed++; break;
                    case ImportStatus.Skipped: skipped++; break;
                    case ImportStatus.Error: errors++; break;
                }

                processed++;
                progress.Report(new ImportProgress { Total = total, Processed = processed, Entry = entry });
            }
        }
        finally
        {
            logWriter.WriteSummary(total, copied, renamed, skipped, errors);
        }

        return new ImportResult
        {
            LogFilePath = logWriter.LogFilePath,
            Copied = copied,
            Renamed = renamed,
            Skipped = skipped,
            Errors = errors
        };
    }

    private static LogEntry ImportOneFile(string filePath, string destinationRoot, string pathTemplate)
    {
        var fileName = Path.GetFileName(filePath);

        try
        {
            var cameraFolder = CameraNameResolver.UnknownCamera;
            DateTime? dateTaken = null;

            try
            {
                var directories = ImageMetadataReader.ReadMetadata(filePath);
                cameraFolder = CameraNameResolver.Resolve(directories);
                dateTaken = CameraNameResolver.GetDateTaken(directories);
            }
            catch (ImageProcessingException)
            {
                // File has no readable metadata (e.g. plain PNG) - fall back to unknown camera / file date.
            }

            var effectiveDate = dateTaken ?? File.GetLastWriteTime(filePath);
            var fileTypeFolder = PathTemplateResolver.ClassifyFileType(filePath);

            var context = new TemplateContext(cameraFolder, effectiveDate, fileTypeFolder);
            var resolvedRelativePath = PathTemplateResolver.Resolve(pathTemplate, context);
            var segments = PathTemplateResolver.SplitIntoSanitizedSegments(resolvedRelativePath);
            var destinationDirectory = Path.Combine(new[] { destinationRoot }.Concat(segments).ToArray());
            System.IO.Directory.CreateDirectory(destinationDirectory);

            var (decision, destinationPath) = ResolveDestination(destinationDirectory, fileName, filePath);

            if (decision == DestinationDecision.Skip)
            {
                return new LogEntry
                {
                    FileName = fileName,
                    Status = ImportStatus.Skipped,
                    CameraFolder = cameraFolder,
                    SourcePath = filePath,
                    Destination = destinationPath,
                    Message = "Ảnh đã tồn tại trong thư mục đích (cùng tên, cùng dung lượng) - bỏ qua"
                };
            }

            File.Copy(filePath, destinationPath, overwrite: false);

            return new LogEntry
            {
                FileName = fileName,
                Status = decision == DestinationDecision.Rename ? ImportStatus.Renamed : ImportStatus.Copied,
                CameraFolder = cameraFolder,
                SourcePath = filePath,
                Destination = destinationPath,
                Message = decision == DestinationDecision.Rename
                    ? "Trùng tên nhưng khác dung lượng - đã đổi tên để giữ cả hai"
                    : null
            };
        }
        catch (Exception ex)
        {
            return new LogEntry
            {
                FileName = fileName,
                Status = ImportStatus.Error,
                SourcePath = filePath,
                Message = ex.Message
            };
        }
    }

    private enum DestinationDecision
    {
        CopyDirect,
        Rename,
        Skip
    }

    private static (DestinationDecision Decision, string Path) ResolveDestination(
        string destinationDirectory, string fileName, string sourceFilePath)
    {
        var candidate = Path.Combine(destinationDirectory, fileName);
        if (!File.Exists(candidate))
        {
            return (DestinationDecision.CopyDirect, candidate);
        }

        // Same name already exists - treat it as a duplicate only if the size also matches,
        // so two different photos that happen to share a file name are never silently skipped.
        var sourceLength = new FileInfo(sourceFilePath).Length;
        var existingLength = new FileInfo(candidate).Length;
        if (sourceLength == existingLength)
        {
            return (DestinationDecision.Skip, candidate);
        }

        var nameOnly = Path.GetFileNameWithoutExtension(fileName);
        var extension = Path.GetExtension(fileName);

        var counter = 1;
        string renamed;
        do
        {
            renamed = Path.Combine(destinationDirectory, $"{nameOnly}_{counter}{extension}");
            counter++;
        } while (File.Exists(renamed));

        return (DestinationDecision.Rename, renamed);
    }
}
