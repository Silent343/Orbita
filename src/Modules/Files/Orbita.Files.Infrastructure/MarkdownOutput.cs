using ImageMagick;
using Orbita.Files.Domain;
using Orbita.SharedKernel;

namespace Orbita.Files.Infrastructure;

internal sealed class MarkdownOutput : IDisposable
{
    public const int MaxImageBytes = 64 * 1024 * 1024;
    private const long MaxTotalImageBytes = 512L * 1024 * 1024;
    private readonly ActionRequest _request;
    private readonly OutputFile _document;
    private readonly string _stem;
    private readonly List<OutputFile> _images = [];
    private long _imageBytes;

    public MarkdownOutput(ActionRequest request)
    {
        _request = request;
        _document = OutputFile.Create(request.OutputDirectory, Path.GetFileNameWithoutExtension(request.File.Name), ".md");
        _stem = Path.GetFileNameWithoutExtension(_document.Path);
    }

    public Stream Text => _document.Stream;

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

        var output = OutputFile.Create(_request.OutputDirectory, $"{_stem}-imagen-{_images.Count + 1:000}", extension);
        _images.Add(output);
        await output.Stream.WriteAsync(header.AsMemory(0, read), token);
        await input.CopyToAsync(output.Stream, token);
        _imageBytes += output.Stream.Length;
        return Uri.EscapeDataString(Path.GetFileName(output.Path));
    }

    public ActionResult Complete(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var result = new ActionResult([_document.Path, .. _images.Select(image => image.Path)],
            _document.Stream.Length + _imageBytes);
        foreach (var image in _images) image.Commit();
        _document.Commit();
        return result;
    }

    public void Dispose()
    {
        _document.Dispose();
        foreach (var image in _images) image.Dispose();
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
