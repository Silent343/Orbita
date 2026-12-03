using System.Diagnostics;
using System.Text.RegularExpressions;
using Orbita.Files.Application;
using Orbita.Files.Domain;
using Orbita.Files.Infrastructure;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using Xunit;

namespace Orbita.Tests;

public sealed class MarkdownExportTests
{
    private static string Fixture => Path.Combine(AppContext.BaseDirectory, "Fixtures", "ocr-page.png");

    [Fact]
    public async Task Pdf_exports_a_heading_a_table_and_images_into_unique_named_folders()
    {
        using var work = new TemporaryWorkspace();
        var input = work.FilePath("Informe Perú.pdf");
        using var pdf = new PdfDocumentBuilder();
        var font = pdf.AddStandard14Font(Standard14Font.Helvetica);
        var bold = pdf.AddStandard14Font(Standard14Font.HelveticaBold);
        var page = pdf.AddPage(600, 780);
        page.AddText("Informe visual", 22, new PdfPoint(72, 710), bold);
        page.AddText("Texto del documento.", 11, new PdfPoint(72, 670), font);
        page.AddPng(await File.ReadAllBytesAsync(Fixture), new PdfRectangle(72, 550, 290, 650));
        foreach (var x in new[] { 72, 175, 280 })
            page.DrawLine(new PdfPoint(x, 430), new PdfPoint(x, 520), 1);
        foreach (var y in new[] { 430, 475, 520 })
            page.DrawLine(new PdfPoint(72, y), new PdfPoint(280, y), 1);
        page.AddText("Concepto", 11, new PdfPoint(82, 494), font);
        page.AddText("Importe", 11, new PdfPoint(185, 494), font);
        page.AddText("Imagen", 11, new PdfPoint(82, 447), font);
        page.AddText("42.00", 11, new PdfPoint(185, 447), font);
        await File.WriteAllBytesAsync(input, pdf.Build());

        var results = await Task.WhenAll(ConvertAsync(input, "pdf.md", work.Root), ConvertAsync(input, "pdf.md", work.Root));
        Assert.Empty(results[0].OutputPaths.Intersect(results[1].OutputPaths));
        Assert.Equal(new[] { "Informe Perú", "Informe Perú (1)" },
            Directory.EnumerateDirectories(work.Root).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        foreach (var result in results)
        {
            var text = await VerifyAsync(result);
            Assert.Contains("# Informe visual", text);
            Assert.Contains("Texto del documento.", text);
            Assert.Equal("Informe Perú.md", Path.GetFileName(result.OutputPaths[0]));
        }
    }

    [Fact]
    public async Task Plain_text_exports_to_a_named_markdown_folder_without_loose_files()
    {
        using var work = new TemporaryWorkspace();
        var source = work.FilePath("Notas de prueba.txt");
        await File.WriteAllTextAsync(source, "Una línea");
        var result = await ConvertAsync(source, "text.md", work.Root);
        var markdown = Assert.Single(result.OutputPaths);
        var directory = work.FilePath("Notas de prueba");
        Assert.Equal(Path.Combine(directory, "Notas de prueba.md"), markdown);
        Assert.Equal("Una línea", await File.ReadAllTextAsync(markdown));
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(directory, "imagenes")));
        Assert.False(File.Exists(work.FilePath("Notas de prueba.md")));
    }

    [ConversionEngineFact("ORBITA_PANDOC")]
    public async Task Word_exports_its_embedded_image_heading_and_table()
    {
        using var work = new TemporaryWorkspace();
        File.Copy(Fixture, work.FilePath("muestra.png"));
        var html = await WriteHtmlAsync(work.Root, """<img src="muestra.png" alt="Foto">""");
        var input = work.FilePath("Imagen en Word.docx");
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("ORBITA_PANDOC")!)
        {
            WorkingDirectory = work.Root, UseShellExecute = false, CreateNoWindow = true
        };
        foreach (var arg in new[] { "--from", "html", "--to", "docx", "--output", input, html }) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        await process.WaitForExitAsync();
        Assert.Equal(0, process.ExitCode);

        var result = await ConvertAsync(input, "markup.md", work.Root);
        Assert.Equal(Path.Combine(work.Root, "Imagen en Word", "Imagen en Word.md"), result.OutputPaths[0]);
        var text = await VerifyAsync(result);
        Assert.Contains("## Informe visual", text);
        Assert.Contains("**Texto del documento**", text);
    }

    [Fact]
    public async Task Scanned_pdf_exports_ocr_text_and_the_original_image()
    {
        using var work = new TemporaryWorkspace();
        using var pdf = new PdfDocumentBuilder();
        var page = pdf.AddPage(612, 792);
        page.AddPng(await File.ReadAllBytesAsync(Fixture), new PdfRectangle(30, 400, 580, 686));
        var source = work.FilePath("Escaneo.pdf");
        await File.WriteAllBytesAsync(source, pdf.Build());

        var result = await ConvertAsync(source, "pdf.md", work.Root);
        Assert.Equal(2, result.OutputPaths.Count);
        var text = await File.ReadAllTextAsync(result.OutputPaths[0]);
        Assert.Contains("9742", text);
        Assert.Contains("imagenes/" + Path.GetFileName(result.OutputPaths[1]), text);
    }

    [ConversionEngineFact("ORBITA_PANDOC")]
    public async Task Html_exports_local_and_inline_images_and_keeps_remote_images_as_links()
    {
        using var work = new TemporaryWorkspace();
        var source = Directory.CreateDirectory(work.FilePath("source")).FullName;
        var pictures = Directory.CreateDirectory(Path.Combine(source, "fotos")).FullName;
        File.Copy(Fixture, Path.Combine(pictures, "foto con espacios.png"));
        File.Copy(Fixture, work.FilePath("externa.png"));
        var embedded = System.Convert.ToBase64String(await File.ReadAllBytesAsync(Fixture));
        var html = await WriteHtmlAsync(source, $"""
            <img src="fotos/foto%20con%20espacios.png" alt="Foto local">
            <img src="fotos/foto%20con%20espacios.png" alt="Foto repetida">
            <img src="data:image/png;base64,{embedded}" alt="Foto integrada">
            <img src="../externa.png" alt="Imagen fuera de la carpeta">
            <img src="https://example.invalid/foto.png" alt="Foto remota">
            <table><tbody><tr><td rowspan="2">Grupo</td><td>Primero</td></tr><tr><td>Segundo</td></tr></tbody></table>
            """);
        var output = work.FilePath("salida");
        var result = await ConvertAsync(html, "markup.md", output);
        Assert.Equal(Path.Combine(output, "Informe", "Informe.md"), result.OutputPaths[0]);
        var text = await VerifyAsync(result, 2);
        Assert.Contains("## Informe visual", text);
        Assert.Contains("https://example.invalid/foto.png", text);
        Assert.DoesNotContain("../externa.png", text);
        Assert.Contains("Imagen fuera de la carpeta", text);
        Assert.DoesNotContain("data:image", text);
        Assert.Contains("rowspan=\"2\"", text);
    }

    private static async Task<string> WriteHtmlAsync(string directory, string images)
    {
        var html = Path.Combine(directory, "Informe.html");
        await File.WriteAllTextAsync(html, $"""
            <!doctype html><html><head><meta charset="utf-8"></head><body>
            <h2>Informe visual</h2><p><strong>Texto del documento</strong></p>
            {images}
            <table><thead><tr><th>Concepto</th><th>Importe</th></tr></thead>
            <tbody><tr><td>Imagen</td><td>42.00</td></tr></tbody></table></body></html>
            """);
        return html;
    }

    private static async Task<ActionResult> ConvertAsync(string input, string action, string output)
    {
        var asset = await new LocalFileInspector().InspectAsync(input);
        return await new FileActions(new ActionCatalog(), [new PdfActionHandler(), new ExternalConversionHandler(), new TextActionHandler()])
            .ExecuteAsync(new ActionRequest(asset, action, output));
    }

    private static async Task<string> VerifyAsync(ActionResult result, int imageCount = 1)
    {
        Assert.Equal(imageCount + 1, result.OutputPaths.Count);
        var markdown = result.OutputPaths[0];
        Assert.Equal(".md", Path.GetExtension(markdown));
        var folder = Path.GetDirectoryName(markdown)!;
        var text = await File.ReadAllTextAsync(markdown);
        Assert.Matches(@"\|\s*Concepto\s*\|\s*Importe\s*\|", text);
        Assert.Matches(@"\|\s*-+\s*\|\s*-+\s*\|", text);
        Assert.Contains("42.00", text);
        var embedded = Regex.Matches(text, @"!\[[^\]]*\]\(([^) ]+)(?: [^)]*)?\)")
            .Select(match => Uri.UnescapeDataString(match.Groups[1].Value)).ToArray();
        Assert.All(result.OutputPaths.Skip(1), file =>
        {
            Assert.Equal(Path.Combine(folder, "imagenes"), Path.GetDirectoryName(file));
            Assert.Contains("imagenes/" + Path.GetFileName(file), embedded);
            Assert.True(new FileInfo(file).Length > 8);
        });
        return text;
    }
}
