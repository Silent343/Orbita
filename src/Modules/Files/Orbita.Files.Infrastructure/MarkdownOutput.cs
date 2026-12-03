using ImageMagick;
using Orbita.Files.Domain;
using Orbita.SharedKernel;

namespace Orbita.Files.Infrastructure;

internal sealed class MarkdownOutput : IDisposable
{
    public const int MaxImageBytes = 64 * 1024 * 1024;
    private const long MaxTotalImageBytes = 512L * 1024 * 1024;
    private const string ImagesFolder = "imagenes";
    private readonly string _outputDirectory;
    private readonly string _workingDirectory;
    private readonly string _imagesDirectory;
    private readonly string _stem;
    private readonly string _documentName;
    private readonly FileStream _document;
    private readonly List<string> _images = [];
    private long _imageBytes;
    private bool _published;

    public MarkdownOutput(ActionRequest request)
    {
        _outputDirectory = Path.GetFullPath(request.OutputDirectory);
        var stem = Path.GetFileNameWithoutExtension(request.File.Name).TrimEnd(' ', '.');
        _stem = stem.Length > 0 ? stem : "Markdown";
        _documentName = _stem + ".md";
        _workingDirectory = Path.Combine(_outputDirectory, $".orbita-markdown-{Guid.NewGuid():N}");
        _imagesDirectory = Path.Combine(_workingDirectory, ImagesFolder);
        try
        {
            Directory.CreateDirectory(_imagesDirectory);
            _document = new FileStream(Path.Combine(_workingDirectory, _documentName),
                FileMode.CreateNew, FileAccess.Write, FileShare.None);
        }
        catch
        {
            RemoveUnpublishedFiles();
            throw;
        }
    }

    public Stream Text => _document;

    public async Task<string?> AddImageAsync(Stream input, long length, string extensionHint, CancellationToken token)
    {
        if (length <= 0 || length > MaxImageBytes || _imageBytes + length > MaxTotalImageBytes || _images.Count >= 1000)
            return null;

        if (extensionHint.Equals(".svg", StringComparison.OrdinalIgnoreCase))
        {
            if (length > 2_000_000) return null;
            using var raster = new MemoryStream();
            try { SvgImageCodec.Write(input, raster, MagickFormat.Png); }
            catch (DomainException) { return null; }
            raster.Position = 0;
            return await AddImageAsync(raster, raster.Length, ".png", token);
        }

        var header = new byte[32];
        var read = await input.ReadAtLeastAsync(header, header.Length, false, token);
        var extension = ImageExtension(header.AsSpan(0, read));
        if (extension is null) return null;

        var name = $"imagen-{_images.Count + 1:000}{extension}";
        _images.Add(name);
        await using var output = new FileStream(Path.Combine(_imagesDirectory, name), FileMode.CreateNew,
            FileAccess.Write, FileShare.None);
        await output.WriteAsync(header.AsMemory(0, read), token);
        await input.CopyToAsync(output, token);
        _imageBytes += output.Length;
        return $"{ImagesFolder}/{name}";
    }

    public ActionResult Complete(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var size = _document.Length + _imageBytes;
        _document.Dispose();
        for (var suffix = 0; suffix < 10_000; suffix++)
        {
            token.ThrowIfCancellationRequested();
            var name = suffix == 0 ? _stem : $"{_stem} ({suffix})";
            var destination = Path.Combine(_outputDirectory, name);
            // Move within the output directory to publish the whole export without replacing an existing folder.
            try { Directory.Move(_workingDirectory, destination); }
            catch (IOException) when (Directory.Exists(destination) || File.Exists(destination)) { continue; }

            _published = true;
            return new ActionResult([Path.Combine(destination, _documentName),
                .. _images.Select(image => Path.Combine(destination, ImagesFolder, image))], size);
        }
        throw new IOException("Markdown output folder names exhausted.");
    }

    public void Dispose()
    {
        _document.Dispose();
        if (!_published) RemoveUnpublishedFiles();
    }

    private void RemoveUnpublishedFiles()
    {
        try
        {
            if (!Directory.Exists(_workingDirectory)) return;
            File.Delete(Path.Combine(_workingDirectory, _documentName));
            if (Directory.Exists(_imagesDirectory))
            {
                foreach (var image in _images) File.Delete(Path.Combine(_imagesDirectory, image));
                Directory.Delete(_imagesDirectory);
            }
            Directory.Delete(_workingDirectory);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static string? ImageExtension(ReadOnlySpan<byte> header)
    {
        if (header.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) return ".png";
        if (header.StartsWith(new byte[] { 255, 216, 255 })) return ".jpg";
        if (header.StartsWith("GIF87a"u8) || header.StartsWith("GIF89a"u8)) return ".gif";
        if (header.Length >= 12 && header.StartsWith("RIFF"u8) && header[8..].StartsWith("WEBP"u8)) return ".webp";
        if (header.StartsWith("BM"u8)) return ".bmp";
        if (header.StartsWith("II*\0"u8) || header.StartsWith("MM\0*"u8)) return ".tiff";
        if (header.StartsWith(new byte[] { 0, 0, 1, 0 })) return ".ico";
        if (header.Length >= 12 && (header[4..].StartsWith("ftypavif"u8) || header[4..].StartsWith("ftypavis"u8))) return ".avif";
        return null;
    }
}
