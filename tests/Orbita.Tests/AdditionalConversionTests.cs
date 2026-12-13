using System.IO.Compression;
using ImageMagick;
using Orbita.Files.Application;
using Orbita.Files.Domain;
using Orbita.Files.Infrastructure;
using Orbita.SharedKernel;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using Xunit;

namespace Orbita.Tests;

public sealed partial class VideoBooksAndExcelTests
{
    private static async Task<ActionResult> RunAction(string input, string id, TemporaryWorkspace work, ConversionOptions? options = null)
    {
        var file = await new LocalFileInspector().InspectAsync(input);
        var service = new FileActions(new ActionCatalog(), [new ExternalConversionHandler(), new ImageActionHandler(),
            new PdfActionHandler(), new ArchiveActionHandler()]);
        return await service.ExecuteAsync(new ActionRequest(file, id, work.Root, Options: options));
    }

    [Theory]
    [InlineData("image.avif")]
    [InlineData("image.target")]
    public async Task Exported_photos_can_be_decoded(string action)
    {
        using var work = new TemporaryWorkspace();
        var input = Path.Combine(AppContext.BaseDirectory, "Fixtures", "ocr-page.png");
        var result = await RunAction(input, action, work, new(TargetKiB: 8));
        using var decoded = new MagickImage(Assert.Single(result.OutputPaths));
        Assert.True(decoded.Width > 1 && decoded.Height > 1);
        if (action == "image.target") Assert.InRange(result.OutputBytes, 1, 8192);
    }

    [ConversionEngineFact("ORBITA_FFMPEG")]
    public async Task Heic_supports_odd_dimensions()
    {
        using var work = new TemporaryWorkspace();
        var input = work.FilePath("small.png");
        using (var photo = new MagickImage(MagickColors.Blue, 49, 31)) photo.Write(input);
        var output = await RunAction(input, "image.heic", work);
        using var decoded = new MagickImage(output.OutputPaths.Single());
        Assert.Equal(49u, decoded.Width);
        Assert.Equal(31u, decoded.Height);
    }

    [Fact]
    public async Task Pdf_compression_retains_graphics_and_pages()
    {
        using var work = new TemporaryWorkspace();
        var input = work.FilePath("large.pdf");
        using (var pdf = new PdfSharp.Pdf.PdfDocument())
        {
            pdf.Options.NoCompression = true;
            pdf.Options.CompressContentStreams = false;
            var page = pdf.AddPage();
            using (var graphics = PdfSharp.Drawing.XGraphics.FromPdfPage(page))
                for (var i = 0; i < 500; i++) graphics.DrawLine(PdfSharp.Drawing.XPens.Black, 30, i, 60, i);
            pdf.Save(input);
        }
        var compressed = await RunAction(input, "pdf.compress", work);
        Assert.True(compressed.OutputBytes < new FileInfo(input).Length);
        using var result = PdfDocument.Open(compressed.OutputPaths.Single());
        Assert.Single(result.GetPages());
        Assert.NotEmpty(result.GetPage(1).Paths);
    }

    [ConversionEngineFact("ORBITA_FFMPEG")]
    public async Task Media_round_trip_and_edit()
    {
        using var work = new TemporaryWorkspace();
        var ffmpeg = Environment.GetEnvironmentVariable("ORBITA_FFMPEG")!;
        var clip = work.FilePath("Inicio.mov");
        await RunAsync(ffmpeg, "-v", "error", "-f", "lavfi", "-i", "testsrc2=s=320x240:r=15",
            "-f", "lavfi", "-i", "sine=frequency=500", "-t", "2", "-c:v", "mpeg4", "-q:v", "2", "-c:a", "aac", clip);
        var audio = (await RunAction(clip, "video.mp3", work)).OutputPaths.Single();
        foreach (var extension in new[] { "wav", "flac", "m4a", "ogg", "mp3" })
        {
            audio = (await RunAction(audio, "audio." + extension, work)).OutputPaths.Single();
            await RunAsync(ffmpeg, "-v", "error", "-xerror", "-i", audio, "-map", "0:a:0", "-f", "null", "-");
        }
        await Assert.ThrowsAsync<DomainException>(() => RunAction(clip, "video.trim", work, new(StartSeconds: 5, EndSeconds: 6)));
        var mkv = (await RunAction(clip, "video.mkv", work)).OutputPaths.Single();
        foreach (var op in new[] { "video.mov", "video.mute", "video.trim", "video.compress" })
        {
            var video = (await RunAction(op == "video.mov" ? mkv : clip, op, work, new(StartSeconds: .4, EndSeconds: 1.5))).OutputPaths.Single();
            await RunAsync(ffmpeg, "-v", "error", "-xerror", "-i", video, "-map", "0:v:0", "-f", "null", "-");
            if (op == "video.mute") await Assert.ThrowsAsync<DomainException>(() => RunAction(video, "video.mp3", work));
            if (op == "video.compress") Assert.True(new FileInfo(video).Length < new FileInfo(clip).Length);
        }
    }

    private static string Pages(TemporaryWorkspace work)
    {
        using var pdf = new PdfDocumentBuilder();
        var font = pdf.AddStandard14Font(Standard14Font.Helvetica);
        foreach (var name in new[] { "Primera", "Segunda", "Tercera" })
            pdf.AddPage(240, 200).AddText(name, 14, new PdfPoint(14, 90), font);
        var file = work.FilePath("Texto.pdf");
        File.WriteAllBytes(file, pdf.Build());
        return file;
    }

    [Fact]
    public async Task Page_ranges_preserve_order_and_reject_invalid_requests()
    {
        using var work = new TemporaryWorkspace();
        var path = Pages(work);
        var extract = (await RunAction(path, "pdf.extract", work, new(Pages: "3,1-2"))).OutputPaths.Single();
        using (var pages = PdfDocument.Open(extract))
            Assert.Equal(new[] { "Tercera", "Primera", "Segunda" }, pages.GetPages().Select(p => p.Text));
        var split = await RunAction(path, "pdf.split", work);
        Assert.Equal(3, split.OutputPaths.Count);
        var merged = await RunAction(split.OutputPaths[0], "pdf.merge", work, new(AdditionalFiles: split.OutputPaths.Skip(1).ToArray()));
        using (var pages = PdfDocument.Open(merged.OutputPaths.Single())) Assert.Equal(3, pages.NumberOfPages);
        foreach (var ranges in new[] { "0", "1-5", "2-1", "3,1,3", "1-999999999" })
            await Assert.ThrowsAsync<DomainException>(() => RunAction(path, "pdf.extract", work, new(Pages: ranges)));
    }

    // Tiny stored RAR4 and LZMA 7z fixtures, each with a single prueba.txt.
    [Theory]
    [InlineData("rar", "UmFyIRoHAM+QcwAADQAAAAAAAACO1XQAgCoABgAAAAYAAAACrogRawAAIVgUMAoAIAAAAHBydWViYS50eHRPcmJpdGEEsHsAAAcA")]
    [InlineData("7z", "N3q8ryccAANRdArKEAAAAAAAAABsAAAAAAAAAI9l7dcAJ5yIRrmegvhLH//+T2AAAQQGAAEJEAAHCwEAASMDAQEFXQAAgAAMBgAICgGuiBFrAAAFAREXAHAAcgB1AGUAYgBhAC4AdAB4AHQAAAAUCgEAa0Ag5r6K3QESCgEAa0Ag5r6K3QETCgEAa0Ag5r6K3QEVBgEAIIC2gQAA")]
    public async Task Extract_other_archives(string extension, string contents)
    {
        using var work = new TemporaryWorkspace();
        var file = work.FilePath("test." + extension);
        await File.WriteAllBytesAsync(file, Convert.FromBase64String(contents));
        var result = await RunAction(file, "archive.extract", work);
        Assert.Equal("Orbita", await File.ReadAllTextAsync(Assert.Single(result.OutputPaths)));
    }

    [Fact]
    public async Task Zip_preserves_files_and_rejects_path_traversal()
    {
        using var work = new TemporaryWorkspace();
        var first = work.FilePath("Uno.txt");
        var second = work.FilePath("Dos.txt");
        await File.WriteAllTextAsync(first, "one");
        await File.WriteAllTextAsync(second, "two");
        var zip = (await RunAction(first, "zip.multiple", work, new([second]))).OutputPaths.Single();
        var extracted = await RunAction(zip, "archive.extract", work);
        Assert.Equal(new[] { "one", "two" }, extracted.OutputPaths.Select(File.ReadAllText));
        var bad = work.FilePath("bad.zip");
        using (var archive = ZipFile.Open(bad, ZipArchiveMode.Create)) Add(archive, "../outside.txt", "unsafe");
        await Assert.ThrowsAsync<DomainException>(() => RunAction(bad, "archive.extract", work));
        Assert.False(File.Exists(work.FilePath("outside.txt")));
    }

    [ConversionEngineFact("ORBITA_LIBREOFFICE")]
    public async Task Office_slides_and_legacy_formats_export_readable_documents()
    {
        using var work = new TemporaryWorkspace();
        var pdf = Pages(work);
        var slides = (await RunAction(pdf, "pdf.pptx", work)).OutputPaths.Single();
        var exported = (await RunAction(slides, "slides.pdf", work)).OutputPaths.Single();
        using (var result = PdfDocument.Open(exported)) Assert.Equal(3, result.NumberOfPages);
        var images = await RunAction(slides, "slides.png", work);
        Assert.Equal(3, images.OutputPaths.Count);
        using (var image = new MagickImage(images.OutputPaths.First())) Assert.True(image.Width > 1);
        var rtf = work.FilePath("texto.rtf");
        await File.WriteAllTextAsync(rtf, @"{\rtf1\ansi Hola mundo\par}");
        var docx = (await RunAction(rtf, "word.docx", work)).OutputPaths.Single();
        using var doc = DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(docx, false);
        Assert.Contains("Hola", doc.MainDocumentPart!.Document!.InnerText);
    }
}

public sealed class MoreOfficeTests
{
    [ConversionEngineFact("ORBITA_LIBREOFFICE")]
    public async Task Spreadsheets_preserve_values_in_json_and_parquet()
    {
        using var work = new TemporaryWorkspace();
        var csv = work.FilePath("customers.csv");
        await File.WriteAllTextAsync(csv, "id,city\n51,Lima\n");
        var actions = new FileActions(new ActionCatalog(), [new ExternalConversionHandler(), new TableConversionHandler()]);
        async Task<string> Convert(string input, string id)
        {
            var asset = await new LocalFileInspector().InspectAsync(input);
            return (await actions.ExecuteAsync(new ActionRequest(asset, id, work.Root))).OutputPaths.Single();
        }
        var book = await Convert(csv, "sheet.xlsx");
        var json = await Convert(book, "sheet.json");
        Assert.Contains("Lima", await File.ReadAllTextAsync(json));
        var parquet = await Convert(book, "sheet.parquet");
        Assert.Contains("Lima", await File.ReadAllTextAsync(await Convert(parquet, "table.csv")));
    }

    [ConversionEngineFact("ORBITA_LIBREOFFICE")]
    public async Task Markup_creates_searchable_pdf()
    {
        if (!File.Exists(Environment.GetEnvironmentVariable("ORBITA_PANDOC"))) return;
        using var work = new TemporaryWorkspace();
        var actions = new FileActions(new ActionCatalog(), [new ExternalConversionHandler()]);
        foreach (var (name, text) in new[] { ("text.md", "# Prueba"), ("text.html", "<h1>Prueba</h1>") })
        {
            var input = work.FilePath(name);
            await File.WriteAllTextAsync(input, text);
            var asset = await new LocalFileInspector().InspectAsync(input);
            var result = await actions.ExecuteAsync(new ActionRequest(asset, "markup.pdf", work.Root));
            using var pdf = PdfDocument.Open(result.OutputPaths.Single());
            Assert.Contains("Prueba", pdf.GetPage(1).Text);
        }
    }
}
