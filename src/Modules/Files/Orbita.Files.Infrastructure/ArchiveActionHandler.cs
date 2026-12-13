using System.IO.Compression;
using Orbita.Files.Application;
using Orbita.Files.Domain;
using Orbita.SharedKernel;
using SharpCompress.Archives;

namespace Orbita.Files.Infrastructure;

public sealed class ArchiveActionHandler : IFileActionHandler
{
    public bool CanHandle(string actionId) => actionId is "zip" or "zip.multiple" or "archive.extract";

    public async Task<ActionResult> ExecuteAsync(ActionRequest request, CancellationToken cancellationToken)
    {
        if (request.ActionId == "archive.extract")
            return await Task.Run(() => ExtractAsync(request, cancellationToken), cancellationToken);
        var inputs = new[] { request.File.Path }.Concat(request.Options?.AdditionalFiles ?? [])
            .Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (request.ActionId == "zip.multiple" && inputs.Length < 2) throw new DomainException("ErrorMoreFiles");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var output = OutputFile.Create(request.OutputDirectory,
            Path.GetFileNameWithoutExtension(request.File.Name), ".zip");
        using (var archive = new ZipArchive(output.Stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var path in inputs)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var name = Path.GetFileName(path);
                for (var i = 1; !names.Add(name); i++)
                    name = $"{Path.GetFileNameWithoutExtension(path)} ({i}){Path.GetExtension(path)}";
                var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
                await using var destination = entry.Open();
                await using var source = File.OpenRead(path);
                await source.CopyToAsync(destination, cancellationToken);
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        var length = output.Stream.Length;
        output.Commit();
        return new ActionResult([output.Path], length);
    }

    private static async Task<ActionResult> ExtractAsync(ActionRequest request, CancellationToken token)
    {
        Directory.CreateDirectory(request.OutputDirectory);
        var staging = Directory.CreateDirectory(Path.Combine(request.OutputDirectory, $".orbita-{Guid.NewGuid():N}"));
        var files = new List<string>();
        long total = 0;
        const long limit = 2L * 1024 * 1024 * 1024;
        try
        {
            using var archive = ArchiveFactory.OpenArchive(request.File.Path);
            var buffer = new byte[81920];
            var count = 0;
            foreach (var entry in archive.Entries)
            {
                token.ThrowIfCancellationRequested();
                if (++count > 10000 || entry.IsEncrypted || entry.LinkTarget is not null || entry.Size > limit - total)
                    throw new DomainException("ErrorArchive");
                var relative = RelativeName(entry.Key);
                var path = Path.Combine(staging.FullName, relative);
                if (entry.IsDirectory) { Directory.CreateDirectory(path); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                await using var source = entry.OpenEntryStream();
                while (await source.ReadAsync(buffer, token) is var read && read > 0)
                {
                    total += read;
                    if (total > limit) throw new DomainException("ErrorArchive");
                    await output.WriteAsync(buffer.AsMemory(0, read), token);
                }
                if (entry.Size != output.Length) throw new DomainException("ErrorArchive");
                files.Add(relative);
            }

            token.ThrowIfCancellationRequested();
            if (files.Count == 0) throw new DomainException("ErrorArchive");
            var stem = Path.Combine(request.OutputDirectory, Path.GetFileNameWithoutExtension(request.File.Name) + "-files");
            var folder = stem;
            for (var n = 1; Directory.Exists(folder) || File.Exists(folder); n++) folder = $"{stem} ({n})";
            var result = new ActionResult(files.Select(name => Path.Combine(folder, name)).ToArray(), total);
            Directory.Move(staging.FullName, folder);
            return result;
        }
        catch (Exception e) when (e is InvalidDataException or SharpCompress.Common.ArchiveException or InvalidOperationException)
        {
            throw new DomainException("ErrorArchive");
        }
        finally
        {
            if (Directory.Exists(staging.FullName)) Directory.Delete(staging.FullName, recursive: true);
        }
    }

    private static string RelativeName(string? name)
    {
        var parts = (name ?? "").Replace('\\', '/').TrimEnd('/').Split('/');
        if (parts.Any(part => string.IsNullOrWhiteSpace(part) || part.EndsWith('.') || part.EndsWith(' ')
            || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || System.Text.RegularExpressions.Regex.IsMatch(part, @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant)))
            throw new DomainException("ErrorArchive");
        return Path.Combine(parts);
    }
}
