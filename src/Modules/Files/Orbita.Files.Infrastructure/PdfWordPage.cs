using System.Globalization;
using DocumentFormat.OpenXml;
using UglyToad.PdfPig.Content;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace Orbita.Files.Infrastructure;

internal sealed class PdfWordPage(Page page)
{
    internal const double Margin = 12;
    private readonly double _scale = Math.Min(1, 1_584 / Math.Max(page.Width, page.Height));
    public double Scale => _scale;

    public W.SectionProperties Section() => new(
        new W.SectionType { Val = W.SectionMarkValues.NextPage },
        new W.PageSize
        {
            Width = (uint)Math.Max(1_440, Twips(page.Width * _scale)),
            Height = (uint)Math.Max(1_440, Twips(page.Height * _scale)),
            Orient = page.Width > page.Height ? W.PageOrientationValues.Landscape : W.PageOrientationValues.Portrait
        },
        new W.PageMargin { Left = 240U, Right = 240U, Top = 240, Bottom = 240, Header = 0U, Footer = 0U, Gutter = 0U });

    public W.Indentation Indent(double left, double? right = null) => new()
    {
        Left = Dxa(Math.Max(0, left * _scale - Margin)),
        Right = right is { } edge ? Dxa(Math.Max(0, (page.Width - edge) * _scale - Margin)) : "0"
    };

    public static W.Paragraph SectionBoundary(W.SectionProperties section) =>
        new(new W.ParagraphProperties(Spacing(0, .05),
            new W.ParagraphMarkRunProperties(new W.FontSize { Val = "2" }), section));

    public void Write(OpenXmlWriter writer, List<Block> blocks, CancellationToken token)
    {
        var cursor = Margin;
        var ordered = blocks.OrderByDescending(block => block.Top).ToArray();
        for (var index = 0; index < ordered.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            var block = ordered[index];
            var top = (page.Height - block.Top) * _scale;
            var gap = Math.Max(0, top - cursor);
            var height = block.Height * _scale;
            if (block.Exact && index + 1 < ordered.Length)
            {
                // Tight leading is common in PDFs. Leave room for the next baseline.
                var distance = (block.Top - ordered[index + 1].Top) * _scale;
                if (distance > height * .72) height = Math.Min(height, distance);
            }
            if (index == 0 || block.Element is not W.Paragraph)
            {
                if (gap >= .1) writer.WriteElement(new W.Paragraph(new W.ParagraphProperties(Spacing(0, gap))));
            }
            if (block.Element is W.Paragraph paragraph)
            {
                paragraph.ParagraphProperties ??= new W.ParagraphProperties();
                paragraph.ParagraphProperties.SpacingBetweenLines = Spacing(index == 0 ? 0 : gap, block.Exact ? height : null);
                paragraph.ParagraphProperties.WidowControl = new W.WidowControl { Val = false };
            }
            writer.WriteElement(block.Element);
            cursor += gap + height;
        }
    }

    private static W.SpacingBetweenLines Spacing(double before, double? height)
    {
        var spacing = new W.SpacingBetweenLines { Before = Dxa(before), After = "0" };
        if (height is { } points)
        {
            spacing.LineRule = W.LineSpacingRuleValues.Exact;
            spacing.Line = Dxa(Math.Max(.05, points));
        }
        return spacing;
    }

    private static int Twips(double points) => (int)Math.Round(points * 20);

    public static string Dxa(double points) => Twips(points).ToString(CultureInfo.InvariantCulture);

    public sealed record Block(double Top, double Height, OpenXmlElement Element, bool Exact = false);
}
