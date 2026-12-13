using System.Text.RegularExpressions;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using Orbita.Files.Application;
using Orbita.Files.Domain;
using Orbita.Files.Infrastructure;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Graphics.Operations.PathConstruction;
using UglyToad.PdfPig.Graphics.Operations.PathPainting;
using UglyToad.PdfPig.Writer;
using Xunit;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace Orbita.Tests;

public sealed class PdfTableRegressionTests
{
    [Fact]
    public async Task Word_preserves_single_row_and_merged_cells_without_interleaving_adjacent_lines()
    {
        using var work = new TemporaryWorkspace();
        var path = await ExportAsync(work, "pdf.word");
        using var document = WordprocessingDocument.Open(path, false);
        Assert.Empty(new OpenXmlValidator().Validate(document));
        var body = document.MainDocumentPart!.Document!.Body!;
        var tables = body.Elements<W.Table>().ToArray();
        Assert.Equal(2, tables.Length);
        Assert.Equal(new[] { "Objetivo", "Empresa", "Responsable" },
            tables[0].Descendants<W.TableCell>().Select(cell => cell.InnerText));

        var rows = tables[1].Elements<W.TableRow>().ToArray();
        Assert.Equal(3, rows.Length);
        var header = rows[0].Elements<W.TableCell>().ToArray();
        Assert.Equal(new[] { "Resultado", "Iniciativas", "Indicadores" }, header.Select(cell => cell.InnerText));
        Assert.Equal(2, header[2].TableCellProperties!.GridSpan!.Val!.Value);
        var first = rows[1].Elements<W.TableCell>().ToArray();
        var second = rows[2].Elements<W.TableCell>().ToArray();
        Assert.Equal(W.MergedCellValues.Restart, first[0].TableCellProperties!.VerticalMerge!.Val!.Value);
        Assert.NotNull(second[0].TableCellProperties!.VerticalMerge);
        Assert.NotEqual(W.MergedCellValues.Restart, second[0].TableCellProperties!.VerticalMerge!.Val?.Value);
        Assert.Equal("C06", first[0].InnerText);
        Assert.Empty(second[0].InnerText);
        Assert.Contains("Excelente", first[1].InnerText);
        Assert.Contains("Parcial", first[2].InnerText);
        Assert.Contains("Deficiente", first[3].InnerText);
        AssertReadingOrder(body.InnerText);
    }

    [Fact]
    public async Task Markdown_keeps_the_table_positions_and_html_spans_for_irregular_grids()
    {
        using var work = new TemporaryWorkspace();
        var markdown = await File.ReadAllTextAsync(await ExportAsync(work, "pdf.md"));
        Assert.Matches(@"\|\s*Objetivo\s*\|\s*Empresa\s*\|\s*Responsable\s*\||<t[hd]\b[^>]*>\s*Objetivo\s*</t[hd]>", markdown);
        Assert.Contains("colspan=\"2\"", markdown);
        Assert.Contains("rowspan=\"2\"", markdown);
        AssertReadingOrder(markdown);
    }

    private static void AssertReadingOrder(string text)
    {
        string[] expected = ["Inicio", "Objetivo", "Empresa", "Responsable", "Rubrica", "Resultado",
            "Iniciativas", "Indicadores", "C06", "Excelente", "Completo", "Parcial", "Incompleto", "Deficiente", "Ausente", "Total", "Fin"];
        var position = -1;
        foreach (var label in expected)
        {
            Assert.Single(Regex.Matches(text, label));
            var next = text.IndexOf(label, StringComparison.Ordinal);
            Assert.True(next > position, $"{label} is out of order in {text}");
            position = next;
        }
    }

    private static async Task<string> ExportAsync(TemporaryWorkspace work, string action)
    {
        using var pdf = new PdfDocumentBuilder();
        var font = pdf.AddStandard14Font(Standard14Font.Helvetica);
        var page = pdf.AddPage(600, 780);
        void Text(string value, int x, int y) => page.AddText(value, 10, new PdfPoint(x, y), font);

        // Office PDFs often paint the four sides as separate thin filled strips.
        void Strip(double x, double y, double width, double height)
        {
            page.CurrentStream.Operations.Add(new AppendRectangle(x, y, width, height));
            page.CurrentStream.Operations.Add(FillPathNonZeroWinding.Value);
        }

        void Horizontal(int y, params int[] edges)
        {
            for (int i = 1; i < edges.Length; i++)
                Strip(edges[i - 1] + .2, y, edges[i] - edges[i - 1] - .4, .5);
        }

        Text("Inicio", 50, 740);
        Horizontal(710, 50, 170, 360, 550);
        Horizontal(684, 50, 170, 360, 550);
        foreach (var x in new[] { 50, 170, 360, 550 }) Strip(x, 684, .5, 26);
        Text("Objetivo", 56, 694);
        Text("Empresa", 176, 694);
        Text("Responsable", 366, 694);

        Text("Rubrica", 50, 654);
        Horizontal(630, 50, 150, 310, 550);
        Horizontal(600, 50, 150, 310, 430, 550);
        Horizontal(555, 150, 310, 430, 550);
        Horizontal(530, 50, 150, 310, 430, 550);
        foreach (var x in new[] { 50, 150, 310, 550 })
        {
            Strip(x, 530, .5, 69.8);
            Strip(x, 600, .5, 30);
        }
        Strip(430, 530, .5, 70);
        Text("Resultado", 56, 610);
        Text("Iniciativas", 156, 610);
        Text("Indicadores", 382, 610);
        Text("C06", 56, 585);
        Text("Excelente", 156, 585);
        Text("Parcial", 316, 585);
        Text("Deficiente", 436, 585);
        Text("Completo", 156, 570);
        Text("Incompleto", 316, 570);
        Text("Ausente", 436, 570);
        Text("Total", 156, 540);
        Text("Fin", 50, 500);
        var source = work.FilePath("Rubrica.pdf");
        await File.WriteAllBytesAsync(source, pdf.Build());
        var asset = await new LocalFileInspector().InspectAsync(source);
        var actions = new FileActions(new ActionCatalog(), [new PdfActionHandler()]);
        var result = await actions.ExecuteAsync(new ActionRequest(asset, action, work.Root));
        return result.OutputPaths[0];
    }
}
