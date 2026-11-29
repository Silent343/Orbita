using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;

namespace Orbita.Files.Infrastructure;

internal sealed record PdfTableGrid(double[] X, double[] Y)
{
    private const double Tolerance = 1.2;

    public bool Contains(Word word)
    {
        var (x, y) = Midpoint(word);
        return x >= X[0] && x < X[^1] && y < Y[0] && y >= Y[^1];
    }

    public (int Row, int Column) Cell(Word word)
    {
        var (x, y) = Midpoint(word);
        return (Array.FindIndex(Y, edge => edge <= y) - 1, Array.FindIndex(X, edge => edge > x) - 1);
    }

    private static (double X, double Y) Midpoint(Word word) => (
        (word.BoundingBox.Left + word.BoundingBox.Right) / 2,
        (word.BoundingBox.Top + word.BoundingBox.Bottom) / 2);

    public static IEnumerable<PdfTableGrid> Find(Page page, CancellationToken token)
    {
        var lines = Segments(page).Take(1201).ToArray();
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
            if (x.Length is < 3 or > 40 || y.Length is < 3 or > 150) continue;
            if (x.All(edge => Covers(vertical, edge, y[0], y[^1]))
                && y.All(edge => Covers(horizontal, edge, x[0], x[^1])))
                yield return new PdfTableGrid(x, y.Reverse().ToArray());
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
