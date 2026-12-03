using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using Orbita.Files.Domain;
using Orbita.SharedKernel;

namespace Orbita.Files.Infrastructure;

internal static class PandocMarkdownExporter
{
    private const string Error = "ErrorTextConversion";

    public static async Task<ActionResult> ExportAsync(ActionRequest request, string pandoc, string input, string reader,
        ConversionWork work, CancellationToken token)
    {
        var ast = work.PathFor("document.json");
        var archive = work.PathFor("images.zip");
        var word = reader == "docx";
        var arguments = new List<string> { "--sandbox", "--from", reader, "--to", "json", "--output", ast };
        // In sandbox mode Pandoc extracts the DOCX media bag without resolving external resources.
        if (word) arguments.Add("--extract-media=images.zip");
        arguments.Add(input);
        await work.RunAsync(pandoc, arguments, Error, token);
        if (new FileInfo(work.RequireOutput(ast, Error)).Length > 128L * 1024 * 1024) throw new DomainException(Error);

        JsonNode structure;
        await using (var json = File.OpenRead(ast))
            structure = await JsonNode.ParseAsync(json, documentOptions: new JsonDocumentOptions { MaxDepth = 128 },
                cancellationToken: token) ?? throw new DomainException(Error);
        using var media = word && File.Exists(archive) ? ZipFile.OpenRead(archive) : null;
        using var output = new MarkdownOutput(request);
        var links = new Dictionary<string, string?>(StringComparer.Ordinal);
        var sourceDirectory = Path.GetDirectoryName(request.File.Path)!;
        foreach (var node in Nodes(structure))
        {
            token.ThrowIfCancellationRequested();
            var tag = node["t"]?.GetValue<string>();
            if (tag is "RawBlock" or "RawInline")
            {
                node["t"] = tag == "RawBlock" ? "Plain" : "Span";
                node["c"] = tag == "RawBlock" ? new JsonArray() : SpanContent(null);
            }
            if (tag != "Image" || node["c"] is not JsonArray { Count: 3 } image
                || image[2] is not JsonArray { Count: 2 } target || target[0] is not JsonValue value
                || !value.TryGetValue<string>(out var source)) continue;
            image[0] = EmptyAttributes();
            if (IsRemote(source)) continue;

            if (!links.TryGetValue(source, out var link))
            {
                link = word ? await CopyEmbeddedAsync(media, source, output, token)
                    : await CopyHtmlImageAsync(sourceDirectory, source, output, token);
                links.Add(source, link);
            }
            if (link is not null) target[0] = link;
            else
            {
                node["t"] = "Span";
                node["c"] = SpanContent(image[1]);
            }
        }

        var rewritten = work.PathFor("rewritten.json");
        await using (var json = File.Create(rewritten))
            await JsonSerializer.SerializeAsync(json, structure, cancellationToken: token);
        var markdown = work.PathFor("result.md");
        // The writer can generate HTML for complex tables. Input raw HTML was removed above.
        await work.RunAsync(pandoc,
            ["--sandbox", "--from", "json", "--to", "gfm+raw_html", "--wrap=none", "--output", markdown, rewritten], Error, token);
        await using var result = File.OpenRead(work.RequireOutput(markdown, Error));
        await result.CopyToAsync(output.Text, token);
        return output.Complete(token);
    }

    private static JsonArray SpanContent(JsonNode? children) =>
        new(EmptyAttributes(), children?.DeepClone() ?? new JsonArray());

    private static JsonArray EmptyAttributes() => new(JsonValue.Create(""), new JsonArray(), new JsonArray());

    private static IEnumerable<JsonObject> Nodes(JsonNode node)
    {
        if (node is JsonObject obj)
        {
            yield return obj;
            foreach (var child in obj.Select(pair => pair.Value).OfType<JsonNode>())
                foreach (var nested in Nodes(child)) yield return nested;
        }
        else if (node is JsonArray array)
        {
            foreach (var child in array.OfType<JsonNode>())
                foreach (var nested in Nodes(child)) yield return nested;
        }
    }

    private static bool IsRemote(string source) => Uri.TryCreate(source, UriKind.Absolute, out var uri)
        && uri.Scheme is "http" or "https";

    private static async Task<string?> CopyEmbeddedAsync(ZipArchive? archive, string source, MarkdownOutput output,
        CancellationToken token)
    {
        var path = Uri.UnescapeDataString(source);
        if (path.StartsWith("./", StringComparison.Ordinal)) path = path[2..];
        var entry = archive?.GetEntry(path);
        if (entry is null) return null;
        await using var input = entry.Open();
        return await output.AddImageAsync(input, entry.Length, Path.GetExtension(entry.Name), token);
    }

    private static async Task<string?> CopyHtmlImageAsync(string directory, string source, MarkdownOutput output,
        CancellationToken token)
    {
        if (source.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
            return await CopyDataImageAsync(source, output, token);

        var path = Uri.UnescapeDataString(source.Split('?', '#')[0]).Replace('\\', '/');
        var segments = path.Split('/').Where(part => part != ".").ToArray();
        if (segments.Length == 0 || segments.Any(part => part.Length == 0 || part == ".." || part.EndsWith('.') ||
            part.EndsWith(' ') || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)) return null;

        await using var input = OpenLocalImage(directory, segments);
        return input is null ? null : await output.AddImageAsync(input, input.Length, Path.GetExtension(segments[^1]), token);
    }

    private static FileStream? OpenLocalImage(string directory, string[] segments)
    {
        try
        {
            var current = directory;
            foreach (var segment in segments)
            {
                current = Path.Combine(current, segment);
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) return null;
            }
            if (!File.Exists(current)) return null;
            return File.OpenRead(current);
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    private static async Task<string?> CopyDataImageAsync(string source, MarkdownOutput output, CancellationToken token)
    {
        var comma = source.IndexOf(',');
        if (comma < 0 || !source.AsSpan(0, comma).EndsWith(";base64", StringComparison.OrdinalIgnoreCase)
            || source.Length - comma - 1 > MarkdownOutput.MaxImageBytes / 3 * 4) return null;
        var data = new byte[(source.Length - comma) / 4 * 3 + 3];
        if (!Convert.TryFromBase64Chars(source.AsSpan(comma + 1), data, out var count)) return null;
        var extension = source.AsSpan(0, comma).StartsWith("data:image/svg+xml;", StringComparison.OrdinalIgnoreCase) ? ".svg" : "";
        using var input = new MemoryStream(data, 0, count, writable: false);
        return await output.AddImageAsync(input, count, extension, token);
    }
}
