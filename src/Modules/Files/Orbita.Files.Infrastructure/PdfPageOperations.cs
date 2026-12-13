using Orbita.Files.Domain;
using Orbita.SharedKernel;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace Orbita.Files.Infrastructure;

internal static class PdfPageOperations
{
    public static async Task<ActionResult> ExecuteAsync(ActionRequest request, CancellationToken token)
    {
        using var work = new ConversionWork();
        try
        {
            var results = await Task.Run(() => Process(request, work, token), token);
            return await work.PublishAsync(request, results, token);
        }
        catch (PdfReaderException) { throw new DomainException("ErrorInvalidPdf"); }
    }

    private static IReadOnlyList<string> Process(ActionRequest request, ConversionWork work, CancellationToken token)
    {
        if (request.ActionId == "pdf.compress")
        {
            using var document = PdfReader.Open(request.File.Path, PdfDocumentOpenMode.Modify);
            document.Options.CompressContentStreams = true;
            document.Options.FlateEncodeMode = PdfFlateEncodeMode.BestCompression;
            foreach (var item in document.Internals.GetAllObjects())
            {
                token.ThrowIfCancellationRequested();
                if (item is PdfDictionary { Stream: { } stream } dict && !dict.Elements.ContainsKey("/Filter"))
                    stream.Zip();
            }
            var smaller = Save(document, work, "compressed", token);
            if (new FileInfo(smaller).Length >= request.File.Size) throw new DomainException("ErrorAlreadySmall");
            return [smaller];
        }

        using var source = PdfReader.Open(request.File.Path, PdfDocumentOpenMode.Import);
        if (source.PageCount == 0) throw new DomainException("ErrorInvalidPdf");
        if (request.ActionId == "pdf.split")
        {
            var outputs = new List<string>();
            for (var i = 0; i < source.PageCount; i++)
            {
                token.ThrowIfCancellationRequested();
                using var single = new PdfDocument();
                single.AddPage(source.Pages[i]);
                outputs.Add(Save(single, work, $"page-{i + 1:000}", token));
            }
            return outputs;
        }
        using var result = new PdfDocument();
        if (request.ActionId == "pdf.extract")
        {
            foreach (int page in Parse(request.Options?.Pages, source.PageCount))
            {
                token.ThrowIfCancellationRequested();
                result.AddPage(source.Pages[page - 1]);
            }
            return [Save(result, work, "pages", token)];
        }

        var files = (request.Options?.AdditionalFiles ?? []).Select(Path.GetFullPath)
            .Where(path => !path.Equals(request.File.Path, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (files.Length == 0) throw new DomainException("ErrorMoreFiles");
        Append(source, result, token);
        foreach (var path in files)
        {
            token.ThrowIfCancellationRequested();
            if (!Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
                throw new DomainException("ErrorInvalidPdf");
            using var next = PdfReader.Open(path, PdfDocumentOpenMode.Import);
            Append(next, result, token);
        }
        return [Save(result, work, "merged", token)];
    }

    private static void Append(PdfDocument source, PdfDocument target, CancellationToken token)
    {
        foreach (var page in source.Pages)
        {
            token.ThrowIfCancellationRequested();
            target.AddPage(page);
        }
    }

    private static string Save(PdfDocument document, ConversionWork work, string suffix, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var path = work.PathFor($"result-{suffix}.pdf");
        document.Save(path);
        return work.RequireOutput(path, "ErrorInvalidPdf");
    }

    private static IEnumerable<int> Parse(string? text, int count)
    {
        var seen = new HashSet<int>();
        foreach (var range in (text ?? "").Split(','))
        {
            var parts = range.Split('-', StringSplitOptions.TrimEntries);
            if (!int.TryParse(parts[0], out var start) || !int.TryParse(parts[^1], out var end)
                || parts.Length > 2 || start < 1 || start > end || end > count) throw new DomainException("ErrorPages");
            for (var n = start; n <= end; n++)
            {
                if (!seen.Add(n)) throw new DomainException("ErrorPages");
                yield return n;
            }
        }
    }
}
