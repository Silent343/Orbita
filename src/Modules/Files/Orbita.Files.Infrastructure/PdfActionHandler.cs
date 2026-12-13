using System.Text;
using Orbita.Files.Application;
using Orbita.Files.Domain;
using Orbita.SharedKernel;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;
using NativePdf = Windows.Data.Pdf.PdfDocument;
using TextPdf = UglyToad.PdfPig.PdfDocument;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace Orbita.Files.Infrastructure;

public sealed class PdfActionHandler : IFileActionHandler
{
    public bool CanHandle(string actionId) => actionId is "pdf.merge" or "pdf.split" or "pdf.extract" or "pdf.compress"
        or "pdf.png" or "pdf.jpg" or "pdf.txt" or "pdf.md" or "pdf.word" or "pdf.pptx";

    public Task<ActionResult> ExecuteAsync(ActionRequest request, CancellationToken cancellationToken) => request.ActionId switch
    {
        "pdf.merge" or "pdf.split" or "pdf.extract" or "pdf.compress" => PdfPageOperations.ExecuteAsync(request, cancellationToken),
        "pdf.txt" => ExtractTextAsync(request, cancellationToken),
        "pdf.md" => Task.Run(() => PdfMarkdownExporter.ExportAsync(request, cancellationToken), cancellationToken),
        "pdf.word" or "pdf.pptx" => ExportOfficeAsync(request, cancellationToken),
        _ => RenderPagesAsync(request, cancellationToken)
    };

    private static async Task<ActionResult> ExportOfficeAsync(ActionRequest request, CancellationToken cancellationToken)
    {
        var word = request.ActionId == "pdf.word";
        using var output = OutputFile.Create(request.OutputDirectory, Path.GetFileNameWithoutExtension(request.File.Name),
            word ? ".docx" : ".pptx");
        if (word)
            await Task.Run(() => PdfOfficeExporter.WriteWordAsync(request.File.Path, output.Stream, cancellationToken), cancellationToken);
        else
        {
            var pdf = await LoadNativeAsync(request.File.Path, cancellationToken);
            if (pdf.PageCount == 0) throw new DomainException("ErrorInvalidPdf");
            await PdfOfficeExporter.WriteSlidesAsync(pdf, output.Stream, cancellationToken);
        }
        cancellationToken.ThrowIfCancellationRequested();
        var length = output.Stream.Length;
        output.Commit();
        return new ActionResult([output.Path], length);
    }

    private static async Task<ActionResult> ExtractTextAsync(ActionRequest request, CancellationToken cancellationToken)
    {
        using var output = OutputFile.Create(request.OutputDirectory, Path.GetFileNameWithoutExtension(request.File.Name), ".txt");
        await Task.Run(async () =>
        {
            using var document = TextPdf.Open(request.File.Path);
            await using var writer = new StreamWriter(output.Stream, new UTF8Encoding(false), leaveOpen: true);
            foreach (var page in document.GetPages())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (page.Number > 1) await writer.WriteLineAsync("\f");
                await writer.WriteLineAsync(ContentOrderTextExtractor.GetText(page).AsMemory(), cancellationToken);
            }
            await writer.FlushAsync(cancellationToken);
        }, cancellationToken);
        var length = output.Stream.Length;
        output.Commit();
        return new ActionResult([output.Path], length);
    }

    internal static async Task<ActionResult> RenderPagesAsync(ActionRequest request, CancellationToken cancellationToken, string? source = null)
    {
        var document = await LoadNativeAsync(source ?? request.File.Path, cancellationToken);
        var reservations = new List<OutputFile>();
        try
        {
            var extension = request.ActionId is "pdf.jpg" or "slides.jpg" ? ".jpg" : ".png";
            for (uint index = 0; index < document.PageCount; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var page = document.GetPage(index);
                using var rendered = new InMemoryRandomAccessStream();
                await RenderPageAsync(page, rendered, cancellationToken);
                var decoder = await BitmapDecoder.CreateAsync(rendered).AsTask(cancellationToken);
                using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8,
                    BitmapAlphaMode.Premultiplied).AsTask(cancellationToken);
                var output = OutputFile.Create(request.OutputDirectory,
                    $"{Path.GetFileNameWithoutExtension(request.File.Name)}-page-{index + 1:000}", extension);
                reservations.Add(output);
                using (var outputStream = output.Stream.AsRandomAccessStream())
                    await ImageActionHandler.EncodeAsync(bitmap, outputStream, extension, .94f, cancellationToken);
            }
            cancellationToken.ThrowIfCancellationRequested();
            var result = new ActionResult(reservations.Select(output => output.Path).ToArray(),
                reservations.Sum(output => new FileInfo(output.Path).Length));
            foreach (var output in reservations) output.Commit();
            return result;
        }
        finally { foreach (var output in reservations) output.Dispose(); }
    }

    internal static async Task<NativePdf> LoadNativeAsync(string path, CancellationToken cancellationToken)
    {
        var input = await StorageFile.GetFileFromPathAsync(path).AsTask(cancellationToken);
        return await NativePdf.LoadFromFileAsync(input).AsTask(cancellationToken);
    }

    internal static async Task RenderPageAsync(Windows.Data.Pdf.PdfPage page, IRandomAccessStream stream,
        CancellationToken cancellationToken, double requestedScale = 2)
    {
        var size = page.Size;
        if (size.Width <= 0 || size.Height <= 0) throw new DomainException("ErrorInvalidPdf");
        var scale = Math.Min(requestedScale, 4096 / Math.Max(size.Width, size.Height));
        await page.RenderToStreamAsync(stream, new Windows.Data.Pdf.PdfPageRenderOptions
        {
            DestinationWidth = (uint)Math.Max(1, size.Width * scale),
            DestinationHeight = (uint)Math.Max(1, size.Height * scale),
            BitmapEncoderId = BitmapEncoder.PngEncoderId
        }).AsTask(cancellationToken);
        stream.Seek(0);
    }
}
