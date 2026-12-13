using System.Globalization;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.DocumentLayoutAnalysis.WordExtractor;
using W = DocumentFormat.OpenXml.Wordprocessing;
using A = DocumentFormat.OpenXml.Drawing;
using WP = DocumentFormat.OpenXml.Drawing.Wordprocessing;
using PIC = DocumentFormat.OpenXml.Drawing.Pictures;

namespace Orbita.Files.Infrastructure;

internal static class PdfWordLayout
{
    public static bool WritePage(Page page, PdfWordPage geometry, MainDocumentPart document, OpenXmlWriter writer,
        IReadOnlyList<IPdfImage> images, string? ocrText, ref uint imageId, CancellationToken token)
    {
        var words = ocrText is null ? Words(page) : [];
        var remaining = new HashSet<Word>(words);
        var blocks = new List<PdfWordPage.Block>();
        var tables = new List<PdfTableGrid>();
        if (ocrText is null)
        {
            foreach (var grid in PdfTableGrid.Find(page, token))
            {
                var inside = words.Where(word => remaining.Contains(word) && grid.Contains(word)).ToArray();
                if (inside.Length < 2) continue;
                remaining.ExceptWith(inside);
                tables.Add(grid);
                blocks.Add(new PdfWordPage.Block(grid.Y[0], grid.Y[0] - grid.Y[^1], MakeTable(grid, inside, geometry.Scale)));
            }
        }
        else
        {
            foreach (var line in ocrText.ReplaceLineEndings("\n").Split('\n').Where(line => !string.IsNullOrWhiteSpace(line)))
                writer.WriteElement(new W.Paragraph(new W.Run(Text(line))));
        }

        foreach (var line in Lines(remaining))
        {
            var size = line.SelectMany(word => word.Letters).Max(letter => StyleOf(letter).HalfPoints) * .5;
            var left = line.Min(word => word.Letters[0].StartBaseLine.X);
            var right = line.Max(word => word.BoundingBox.Right);
            var centered = Math.Abs((left + right) - page.Width) <= 6 && right - left < page.Width * .66;
            var paragraph = Paragraph(line, geometry.Scale);
            paragraph.ParagraphProperties!.Indentation = geometry.Indent(centered ? PdfWordPage.Margin : left);
            if (centered) paragraph.ParagraphProperties.Justification = new W.Justification { Val = W.JustificationValues.Center };
            var baseline = line.Max(word => word.Letters[0].StartBaseLine.Y);
            blocks.Add(new PdfWordPage.Block(baseline + .9 * size, 1.16 * size, paragraph, Exact: true));
        }
        if (ocrText is null)
            AddRules(page, geometry, tables, blocks);

        foreach (var image in images)
        {
            token.ThrowIfCancellationRequested();
            var part = AddImage(document, image);
            if (part is null) continue;
            var bounds = image.BoundingBox;
            var picture = Image(document.GetIdOfPart(part), bounds.Width * geometry.Scale,
                bounds.Height * geometry.Scale, ++imageId);
            picture.ParagraphProperties = new W.ParagraphProperties(geometry.Indent(bounds.Left));
            blocks.Add(new PdfWordPage.Block(bounds.Top, bounds.Height, picture));
        }

        if (ocrText is null) geometry.Write(writer, blocks, token);
        else
        {
            foreach (var block in blocks.OrderByDescending(block => block.Top))
            {
                token.ThrowIfCancellationRequested();
                writer.WriteElement(block.Element);
            }
        }
        return blocks.Count > 0 || !string.IsNullOrWhiteSpace(ocrText);
    }

    private static void AddRules(Page page, PdfWordPage geometry, List<PdfTableGrid> tables, List<PdfWordPage.Block> blocks)
    {
        foreach (var path in page.Paths)
        {
            if ((!path.IsFilled && !path.IsStroked) || path.GetBoundingRectangle() is not { } bounds
                || bounds.Width < page.Width * .25 || bounds.Height > 2) continue;
            var y = (bounds.Top + bounds.Bottom) / 2;
            if (tables.Any(grid => y >= grid.Y[^1] - 1 && y <= grid.Y[0] + 1
                && bounds.Left >= grid.X[0] - 1 && bounds.Right <= grid.X[^1] + 1)) continue;
            var thickness = path.IsStroked ? path.LineWidth : bounds.Height;
            var rule = new W.Paragraph(new W.ParagraphProperties(
                new W.ParagraphBorders(new W.BottomBorder
                {
                    Val = W.BorderValues.Single, Size = (uint)Math.Clamp(Math.Round(thickness * 8), 2, 16), Space = 0
                }),
                geometry.Indent(bounds.Left, bounds.Right)));
            blocks.Add(new PdfWordPage.Block(y, .35, rule, Exact: true));
        }
    }

    internal static Word[] Words(Page page) => page.GetWords(NearestNeighbourWordExtractor.Instance)
        .Where(word => !string.IsNullOrWhiteSpace(word.Text)).ToArray();

    internal static IEnumerable<Word[]> Lines(IEnumerable<Word> words)
    {
        var line = new List<Word>();
        var baseline = double.PositiveInfinity;
        foreach (var word in words.OrderByDescending(word => word.Letters[0].StartBaseLine.Y))
        {
            var bottom = word.Letters[0].StartBaseLine.Y;
            if (line.Count != 0 && baseline - bottom > Math.Max(2, word.BoundingBox.Height * .35))
            {
                yield return line.OrderBy(item => item.BoundingBox.Left).ToArray();
                line.Clear();
            }
            if (line.Count == 0) baseline = bottom;
            line.Add(word);
        }
        if (line.Count != 0) yield return line.OrderBy(item => item.BoundingBox.Left).ToArray();
    }

    private static W.Paragraph Paragraph(Word[] line, double scale)
    {
        var paragraph = new W.Paragraph(new W.ParagraphProperties(new W.SpacingBetweenLines { After = "65" }));
        if (line.Length == 0) return paragraph;
        var text = new StringBuilder();
        var style = StyleOf(line[0].Letters[0]);
        foreach (var word in line)
        {
            if (text.Length > 0) text.Append(' ');
            foreach (var letter in word.Letters)
            {
                var next = StyleOf(letter);
                if (style != next)
                {
                    if (text.Length > 0) paragraph.Append(Run(text.ToString(), style, scale));
                    text.Clear();
                    style = next;
                }
                text.Append(letter.Value);
            }
        }
        paragraph.Append(Run(text.ToString(), style, scale));
        return paragraph;
    }

    private static (int HalfPoints, string Font, bool Bold, bool Italic, string? Color) StyleOf(Letter letter)
    {
        var size = double.IsFinite(letter.PointSize) && letter.PointSize > 0 ? letter.PointSize : 11;
        var name = letter.FontName ?? "";
        var family = name[(name.IndexOf('+') + 1)..].Split('-', ',')[0];
        family = family switch
        {
            "Calibri" when name.Contains("Light", StringComparison.OrdinalIgnoreCase) => "Calibri Light",
            "ArialMT" or "Helvetica" => "Arial",
            "Times" or "TimesNewRomanPSMT" or "TimesNewRomanPS" => "Times New Roman",
            "Courier" or "CourierNewPSMT" => "Courier New",
            "CambriaMath" => "Cambria Math",
            "" => "Calibri",
            _ => family
        };
        return ((int)Math.Clamp(Math.Round(size * 2), 10, 192), family,
            letter.FontDetails.IsBold || name.Contains("Bold", StringComparison.OrdinalIgnoreCase)
                || letter.RenderingMode == TextRenderingMode.FillThenStroke,
            letter.FontDetails.IsItalic || name.Contains("Italic", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Oblique", StringComparison.OrdinalIgnoreCase), TextColor(letter));
    }

    private static string? TextColor(Letter letter)
    {
        if (letter.Color is not (UglyToad.PdfPig.Graphics.Colors.RGBColor or UglyToad.PdfPig.Graphics.Colors.CMYKColor))
            return null;
        var (red, green, blue) = letter.Color.ToRGBValues();
        static int Channel(double value) => (int)Math.Round(Math.Clamp(value, 0, 1) * 255);
        return (red, green, blue) == (0, 0, 0) ? null : $"{Channel(red):X2}{Channel(green):X2}{Channel(blue):X2}";
    }

    private static W.Run Run(string text, (int HalfPoints, string Font, bool Bold, bool Italic, string? Color) style, double scale)
    {
        var properties = new W.RunProperties(new W.RunFonts { Ascii = style.Font, HighAnsi = style.Font });
        if (style.Bold) properties.Append(new W.Bold());
        if (style.Italic) properties.Append(new W.Italic());
        if (style.Color is not null) properties.Append(new W.Color { Val = style.Color });
        properties.Append(new W.FontSize { Val = ((int)Math.Max(2, Math.Round(style.HalfPoints * scale))).ToString(CultureInfo.InvariantCulture) });
        return new W.Run(properties, Text(text));
    }

    private static W.Text Text(string value)
    {
        var text = new StringBuilder(value.Length);
        foreach (var rune in value.EnumerateRunes())
            if (rune.Value is 9 or >= 32 and <= 0xD7FF or >= 0xE000 and <= 0xFFFD or >= 0x10000)
                text.Append(rune.ToString());
        return new W.Text(text.ToString()) { Space = SpaceProcessingModeValues.Preserve };
    }

    private static W.Table MakeTable(PdfTableGrid grid, Word[] words, double scale)
    {
        var table = new W.Table(new W.TableProperties(
            new W.TableWidth { Width = PdfWordPage.Dxa((grid.X[^1] - grid.X[0]) * scale), Type = W.TableWidthUnitValues.Dxa },
            new W.TableIndentation { Width = (int)Math.Max(0, (grid.X[0] * scale - PdfWordPage.Margin) * 20), Type = W.TableWidthUnitValues.Dxa },
            new W.TableBorders(
            new W.TopBorder { Val = W.BorderValues.Single }, new W.LeftBorder { Val = W.BorderValues.Single },
            new W.BottomBorder { Val = W.BorderValues.Single }, new W.RightBorder { Val = W.BorderValues.Single },
            new W.InsideHorizontalBorder { Val = W.BorderValues.Single }, new W.InsideVerticalBorder { Val = W.BorderValues.Single }),
            new W.TableLayout { Type = W.TableLayoutValues.Fixed },
            new W.TableCellMarginDefault(
                new W.TableCellLeftMargin { Width = 65, Type = W.TableWidthValues.Dxa },
                new W.TableCellRightMargin { Width = 65, Type = W.TableWidthValues.Dxa })));
        var columns = new W.TableGrid();
        for (var col = 0; col < grid.X.Length - 1; col++)
            columns.Append(new W.GridColumn { Width = PdfWordPage.Dxa((grid.X[col + 1] - grid.X[col]) * scale) });
        table.Append(columns);

        var cells = words.ToLookup(grid.Cell);
        for (var row = 0; row < grid.Y.Length - 1; row++)
        {
            var result = new W.TableRow(new W.TableRowProperties(new W.TableRowHeight
            {
                Val = (uint)Math.Max(1, (grid.Y[row] - grid.Y[row + 1]) * scale * 20),
                HeightType = W.HeightRuleValues.AtLeast
            }));
            for (var col = 0; col < grid.X.Length - 1; col++)
            {
                var span = grid.Cells[row, col];
                if (span.Column != col) continue;
                var properties = new W.TableCellProperties(new W.TableCellWidth
                {
                    Width = PdfWordPage.Dxa((grid.X[col + span.Columns] - grid.X[col]) * scale),
                    Type = W.TableWidthUnitValues.Dxa
                });
                if (span.Columns > 1) properties.Append(new W.GridSpan { Val = span.Columns });
                if (span.Rows > 1) properties.Append(new W.VerticalMerge
                {
                    Val = row == span.Row ? W.MergedCellValues.Restart : W.MergedCellValues.Continue
                });
                var cell = new W.TableCell(properties);
                var top = grid.Y[row];
                foreach (var line in Lines(cells[(row, col)]))
                {
                    var size = line.SelectMany(w => w.Letters).Max(l => StyleOf(l).HalfPoints) * .5;
                    var baseline = line.Max(w => w.Letters[0].StartBaseLine.Y);
                    var height = size * 1.12;
                    var before = Math.Max(0, top - baseline - size * .9);
                    var paragraph = Paragraph(line, scale);
                    paragraph.ParagraphProperties!.SpacingBetweenLines = new W.SpacingBetweenLines
                    {
                        Before = PdfWordPage.Dxa(before * scale), After = "0",
                        Line = PdfWordPage.Dxa(height * scale), LineRule = W.LineSpacingRuleValues.Exact
                    };
                    cell.Append(paragraph);
                    top -= before + height;
                }
                if (!cell.Elements<W.Paragraph>().Any())
                    cell.Append(new W.Paragraph(new W.ParagraphProperties(new W.SpacingBetweenLines
                    {
                        Before = "0", After = "0", Line = "20", LineRule = W.LineSpacingRuleValues.Exact
                    })));
                result.Append(cell);
            }
            table.Append(result);
        }
        return table;
    }

    private static ImagePart? AddImage(MainDocumentPart document, IPdfImage image)
    {
        if (ReadImage(image) is not { } data) return null;
        var part = document.AddImagePart(data.Extension == ".png" ? ImagePartType.Png : ImagePartType.Jpeg);
        using var stream = new MemoryStream(data.Bytes, writable: false);
        part.FeedData(stream);
        return part;
    }

    internal static (byte[] Bytes, string Extension)? ReadImage(IPdfImage image)
    {
        if (image.BoundingBox.Width <= 1 || image.BoundingBox.Height <= 1
            || (long)image.WidthInSamples * image.HeightInSamples > 50_000_000) return null;
        if (image.TryGetPng(out var png) && png is { Length: > 0 })
            return (png, ".png");
        if (image.RawBytes.StartsWith(new byte[] { 0xff, 0xd8, 0xff }))
            return (image.RawBytes.ToArray(), ".jpg");
        return null;
    }

    private static W.Paragraph Image(string relation, double width, double height, uint id)
    {
        const long maxWidth = 6_858_000;
        const long maxHeight = 8_890_000;
        var scale = Math.Min(12_700, Math.Min(maxWidth / width, maxHeight / height));
        var cx = Math.Max(1L, (long)(width * scale));
        var cy = Math.Max(1L, (long)(height * scale));
        var name = $"Imagen {id}";
        return new W.Paragraph(new W.Run(new W.Drawing(new WP.Inline(
            new WP.Extent { Cx = cx, Cy = cy },
            new WP.DocProperties { Id = id, Name = name },
            new WP.NonVisualGraphicFrameDrawingProperties(new A.GraphicFrameLocks { NoChangeAspect = true }),
            new A.Graphic(new A.GraphicData(new PIC.Picture(
                new PIC.NonVisualPictureProperties(new PIC.NonVisualDrawingProperties { Id = id, Name = name },
                    new PIC.NonVisualPictureDrawingProperties()),
                new PIC.BlipFill(new A.Blip { Embed = relation }, new A.Stretch(new A.FillRectangle())),
                new PIC.ShapeProperties(new A.Transform2D(new A.Offset { X = 0, Y = 0 }, new A.Extents { Cx = cx, Cy = cy }),
                    new A.PresetGeometry(new A.AdjustValueList()) { Preset = A.ShapeTypeValues.Rectangle })))
            { Uri = "http://schemas.openxmlformats.org/drawingml/2006/picture" })))));
    }
}
