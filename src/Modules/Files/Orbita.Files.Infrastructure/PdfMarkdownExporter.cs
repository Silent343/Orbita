using System.Text;
using Orbita.Files.Domain;
using Orbita.SharedKernel;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;

namespace Orbita.Files.Infrastructure;

internal static class PdfMarkdownExporter
{
    public static async Task<ActionResult> ExportAsync(ActionRequest request, CancellationToken token)
    {
        using var output = new MarkdownOutput(request);
        await WriteAsync(request, output, token);
        return output.Complete(token);
    }

    private static async Task WriteAsync(ActionRequest request, MarkdownOutput output, CancellationToken token)
    {
        using var source = PdfDocument.Open(request.File.Path);
        using var ocr = new PdfPageOcr(request.File.Path);
        await using var writer = new StreamWriter(output.Text, new UTF8Encoding(false), leaveOpen: true);
        var hasContent = false;
        foreach (var page in source.GetPages())
        {
            token.ThrowIfCancellationRequested();
            if (page.Number > 1) await writer.WriteAsync("---\n\n".AsMemory(), token);

            var words = PdfWordLayout.Words(page);
            var pending = new HashSet<Word>(words);
            var blocks = new List<Block>();
            foreach (var grid in PdfTableGrid.Find(page, token))
            {
                var inside = pending.Where(grid.Contains).ToArray();
                if (inside.Length < 2) continue;
                pending.ExceptWith(inside);
                blocks.Add(new Block(grid.Y[0], Table(grid, inside)));
            }

            var bodySize = words.SelectMany(word => word.Letters)
                .Select(letter => Math.Round(letter.PointSize * 2) / 2)
                .Where(size => double.IsFinite(size) && size >= 3)
                .GroupBy(size => size).OrderByDescending(group => group.Count()).FirstOrDefault()?.Key ?? 11;
            foreach (var line in PdfWordLayout.Lines(pending))
            {
                var top = line.Max(word => word.Letters[0].StartBaseLine.Y);
                var left = line.Min(word => word.BoundingBox.Left);
                var text = string.Join(' ', line.Select(word => word.Text));
                var size = line.Max(word => word.Letters[0].PointSize);
                if (text.Length < 150 && size >= bodySize * 1.22)
                {
                    var heading = page.Number == 1 && top >= .6 * page.Height && size >= bodySize * 1.7 ? "# " : "## ";
                    blocks.Add(new Block(top, heading + Escape(text.Trim())));
                }
                else if (text.StartsWith("• ", StringComparison.Ordinal) || text.StartsWith("○ ", StringComparison.Ordinal)
                    || text.StartsWith("o ", StringComparison.Ordinal) && line[0].Letters[0].FontName?.Contains("Courier") == true)
                    blocks.Add(new Block(top, "- " + FormatLine(line[1..]), left, true));
                else if (System.Text.RegularExpressions.Regex.IsMatch(text, @"^(?:\d{1,3}|[a-zA-Z])[.)] "))
                    blocks.Add(new Block(top, FormatLine(line), left, true));
                else blocks.Add(new Block(top, FormatLine(line), left, Separate: text.Contains(": ")
                    && Emphasis(line[0]).Length > 0 && line[0].Text.EndsWith(':')));
            }

            var images = page.GetImages().ToArray();
            if (words.Length == 0 && images.Length > 0)
            {
                try
                {
                    var recognized = await ocr.RecognizeAsync(page.Number, token);
                    if (!string.IsNullOrWhiteSpace(recognized)) blocks.Add(new Block(page.Height + 1, Escape(recognized.Trim())));
                }
                catch (DomainException exception) when (exception.ResourceKey == "ErrorOcrUnavailable")
                {
                    // Images remain useful even when the OCR language models are unavailable.
                }
            }
            var number = 0;
            foreach (var image in images.OrderByDescending(image => image.BoundingBox.Top))
            {
                token.ThrowIfCancellationRequested();
                if (PdfWordLayout.ReadImage(image) is not { } data) continue;
                using var stream = new MemoryStream(data.Bytes, writable: false);
                var link = await output.AddImageAsync(stream, stream.Length, data.Extension, token);
                if (link is not null) blocks.Add(new Block(image.BoundingBox.Top, $"![Imagen {++number}, p. {page.Number}]({link})"));
            }

            Block? previous = null;
            foreach (var block in blocks.OrderByDescending(block => block.Top))
            {
                if (previous is not null)
                {
                    var sameParagraph = previous.Left is { } x && block.Left is { } y && !block.ListItem
                        && !block.Separate && (Math.Abs(x - y) <= 5 || previous.ListItem && y - x is > 0 and <= 36)
                        && previous.Top - block.Top < 1.75 * bodySize;
                    var sameList = previous.ListItem && block.ListItem && previous.Top - block.Top < 2 * bodySize;
                    await writer.WriteAsync((sameParagraph || sameList ? "\n" : "\n\n").AsMemory(), token);
                }
                await writer.WriteAsync(block.Markdown.AsMemory(), token);
                previous = block;
            }
            if (blocks.Count > 0)
            {
                hasContent = true;
                await writer.WriteAsync("\n\n".AsMemory(), token);
            }
        }

        if (!hasContent) throw new DomainException("ErrorPdfNoEditableText");
        await writer.FlushAsync(token);
    }

    private static string Table(PdfTableGrid grid, Word[] words)
    {
        var cells = words.ToLookup(grid.Cell);
        if (grid.HasMerges) return HtmlTable(grid, cells);
        var columns = grid.X.Length - 1;
        var result = new StringBuilder();
        for (var row = 0; row < grid.Y.Length - 1; row++)
        {
            result.Append('|');
            for (var column = 0; column < columns; column++)
            {
                var lines = PdfWordLayout.Lines(cells[(row, column)]).Select(FormatLine);
                result.Append(' ').Append(string.Join(' ', lines)).Append(" |");
            }
            if (row == 0) result.Append('\n').Append('|').Append(string.Concat(Enumerable.Repeat(" --- |", columns)));
            if (row < grid.Y.Length - 2) result.Append('\n');
        }
        return result.ToString();
    }

    // Pipe tables cannot represent merged cells. Keep the content selectable
    // and escape all document text independently of the generated HTML.
    private static string HtmlTable(PdfTableGrid grid, ILookup<(int Row, int Column), Word> cells)
    {
        var result = new StringBuilder("<table>\n");
        for (var row = 0; row < grid.Y.Length - 1; row++)
        {
            result.Append("<tr>\n");
            for (var col = 0; col < grid.X.Length - 1; col++)
            {
                var span = grid.Cells[row, col];
                if (span.Row != row || span.Column != col) continue;
                result.Append("<td");
                if (span.Rows > 1) result.Append($" rowspan=\"{span.Rows}\"");
                if (span.Columns > 1) result.Append($" colspan=\"{span.Columns}\"");
                result.Append('>');
                var lines = PdfWordLayout.Lines(cells[(row, col)]).Select(line => FormatLine(line, true));
                result.Append(string.Join("<br>", lines)).Append("</td>\n");
            }
            result.Append("</tr>\n");
        }
        return result.Append("</table>").ToString();
    }

    private static string FormatLine(Word[] line) => FormatLine(line, false);

    private static string FormatLine(Word[] line, bool html)
    {
        var result = new StringBuilder();
        for (var index = 0; index < line.Length;)
        {
            var style = Emphasis(line[index]);
            var end = index + 1;
            while (end < line.Length && Emphasis(line[end]) == style) end++;
            if (index > 0) result.Append(' ');
            var bold = html && style.Length >= 2;
            var italic = html && style.Length % 2 == 1;
            if (bold) result.Append("<strong>");
            if (italic) result.Append("<em>");
            if (!html) result.Append(style);
            for (; index < end; index++)
            {
                result.Append(html ? System.Net.WebUtility.HtmlEncode(line[index].Text) : Escape(line[index].Text));
                if (index + 1 < end) result.Append(' ');
            }
            if (italic) result.Append("</em>");
            if (bold) result.Append("</strong>");
            if (!html) result.Append(style);
        }
        return result.ToString();
    }

    private static string Emphasis(Word word)
    {
        var letter = word.Letters[0];
        var name = letter.FontName ?? "";
        var bold = letter.FontDetails.IsBold || name.Contains("Bold", StringComparison.OrdinalIgnoreCase)
            || letter.RenderingMode == TextRenderingMode.FillThenStroke;
        var italic = letter.FontDetails.IsItalic || name.Contains("Italic", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Oblique", StringComparison.OrdinalIgnoreCase);
        return (bold, italic) switch { (true, true) => "***", (true, false) => "**", (false, true) => "*", _ => "" };
    }

    private static string Escape(string text)
    {
        var result = new StringBuilder(text.Length);
        foreach (var character in text)
        {
            if ("\\`*_[]{}<>#|~".Contains(character)) result.Append('\\');
            result.Append(character);
        }
        return result.ToString();
    }

    private sealed record Block(double Top, string Markdown, double? Left = null, bool ListItem = false, bool Separate = false);
}
