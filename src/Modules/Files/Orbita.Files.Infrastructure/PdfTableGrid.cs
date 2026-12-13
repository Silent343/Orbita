using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;

namespace Orbita.Files.Infrastructure;

internal sealed record PdfTableGrid(double[] X, double[] Y)
{
    private const double Tolerance = 1.2;

    internal sealed record Span(int Row, int Column, int Rows, int Columns);
    public Span[,] Cells { get; } = new Span[Y.Length - 1, X.Length - 1];
    public bool HasMerges { get; private set; }

    public bool Contains(Word word)
    {
        var (x, y) = Midpoint(word);
        return x >= X[0] && x < X[^1] && y < Y[0] && y >= Y[^1];
    }

    public (int Row, int Column) Cell(Word word)
    {
        var (x, y) = Midpoint(word);
        var span = Cells[Array.FindIndex(Y, edge => edge <= y) - 1, Array.FindIndex(X, edge => edge > x) - 1];
        return (span.Row, span.Column);
    }

    private static (double X, double Y) Midpoint(Word word) => (
        (word.BoundingBox.Left + word.BoundingBox.Right) / 2,
        (word.BoundingBox.Top + word.BoundingBox.Bottom) / 2);

    public static IEnumerable<PdfTableGrid> Find(Page page, CancellationToken token)
    {
        var lines = Segments(page).Distinct().Take(1201).ToArray();
        if (lines.Length > 1200) yield break;
        var visited = new bool[lines.Length];
        for (var start = 0; start < lines.Length; start++)
        {
            token.ThrowIfCancellationRequested();
            if (visited[start]) continue;
            visited[start] = true;
            var connected = new List<Segment> { lines[start] };
            for (var index = 0; index < connected.Count; index++)
            {
                for (var other = start + 1; other < lines.Length; other++)
                {
                    if (visited[other] || !connected[index].Touches(lines[other])) continue;
                    visited[other] = true;
                    connected.Add(lines[other]);
                }
            }
            var horizontal = connected.Where(line => line.Horizontal).ToArray();
            var vertical = connected.Where(line => !line.Horizontal).ToArray();
            var x = Coordinates(vertical);
            var y = Coordinates(horizontal);
            if (x.Length is < 3 or > 40 || y.Length is < 2 or > 150) continue;
            if (!Covers(vertical, x[0], y[0], y[^1]) || !Covers(vertical, x[^1], y[0], y[^1])
                || !Covers(horizontal, y[0], x[0], x[^1]) || !Covers(horizontal, y[^1], x[0], x[^1])) continue;
            var grid = new PdfTableGrid(x, y.Reverse().ToArray());
            grid.MapCells(horizontal, vertical);
            yield return grid;
        }
    }

    // Determine the width of each cell in each row first. Only matching
    // intervals on opposite sides of a missing border form a vertical span.
    private void MapCells(Segment[] horizontal, Segment[] vertical)
    {
        var widths = new int[Y.Length - 1, X.Length - 1];
        for (var row = 0; row < Y.Length - 1; row++)
        {
            for (var col = 0; col < X.Length - 1;)
            {
                var end = col + 1;
                while (end < X.Length - 1 && !Covers(vertical, X[end], Y[row + 1], Y[row])) end++;
                widths[row, col] = end - col;
                col = end;
            }
        }

        for (var row = 0; row < Y.Length - 1; row++)
        for (var col = 0; col < X.Length - 1; col++)
        {
            if (Cells[row, col] is not null) continue;
            int width = widths[row, col], bottom = row + 1;
            while (bottom < Y.Length - 1 && widths[bottom, col] == width
                && !Covers(horizontal, Y[bottom], X[col], X[col + width])) bottom++;
            var span = new Span(row, col, bottom - row, width);
            HasMerges |= width > 1 || span.Rows > 1;
            for (int r = row; r < bottom; r++)
            for (int c = col; c < col + width; c++) Cells[r, c] = span;
        }
    }

    private static bool Covers(Segment[] lines, double offset, double start, double end)
    {
        var reach = start;
        foreach (var line in lines.Where(line => Math.Abs(line.Offset - offset) <= Tolerance).OrderBy(line => line.Start))
        {
            if (line.Start > reach + Tolerance) return false;
            reach = Math.Max(reach, line.End);
            if (reach >= end - Tolerance) return true;
        }
        return false;
    }

    private static double[] Coordinates(Segment[] lines)
    {
        var positions = new List<double>();
        foreach (var value in lines.Select(line => line.Offset).Order())
            if (positions.Count == 0 || value - positions[^1] > Tolerance) positions.Add(value);
        return positions.ToArray();
    }

    private static IEnumerable<Segment> Segments(Page page)
    {
        // Office often paints borders as filled strips separated by tiny gaps.
        foreach (var path in page.Paths)
        {
            if (!path.IsFilled || path.IsStroked || path.GetBoundingRectangle() is not { } b) continue;
            if (b.Width >= 6 && b.Height <= 2)
                yield return new Segment(true, (b.Top + b.Bottom) / 2, b.Left, b.Right);
            if (b.Height >= 6 && b.Width <= 2)
                yield return new Segment(false, (b.Left + b.Right) / 2, b.Bottom, b.Top);
        }
        foreach (var subpath in page.Paths.Where(path => path.IsStroked).SelectMany(path => path))
        {
            PdfPoint? first = null;
            PdfPoint? last = null;
            foreach (var command in subpath.Commands)
            {
                switch (command)
                {
                    case PdfSubpath.Move move:
                        first = last = move.Location;
                        break;
                    case PdfSubpath.Line line:
                        last = line.To;
                        if (Create(line.From, line.To) is { } straight) yield return straight;
                        break;
                    case PdfSubpath.Close when first is { } to && last is { } from:
                        if (Create(from, to) is { } closing) yield return closing;
                        break;
                    default:
                        last = null;
                        break;
                }
            }
        }
    }

    private static Segment? Create(PdfPoint a, PdfPoint b)
    {
        if (Math.Abs(a.Y - b.Y) < .5 && Math.Abs(a.X - b.X) >= 6)
            return new Segment(true, a.Y, Math.Min(a.X, b.X), Math.Max(a.X, b.X));
        if (Math.Abs(a.X - b.X) < .5 && Math.Abs(a.Y - b.Y) >= 6)
            return new Segment(false, a.X, Math.Min(a.Y, b.Y), Math.Max(a.Y, b.Y));
        return null;
    }

    private readonly record struct Segment(bool Horizontal, double Offset, double Start, double End)
    {
        private bool Reaches(double value) => value >= Start - Tolerance && value <= End + Tolerance;

        public bool Touches(Segment other) => Horizontal == other.Horizontal
            ? Math.Abs(Offset - other.Offset) <= Tolerance && Start <= other.End + Tolerance && other.Start <= End + Tolerance
            : Reaches(other.Offset) && other.Reaches(Offset);
    }
}
