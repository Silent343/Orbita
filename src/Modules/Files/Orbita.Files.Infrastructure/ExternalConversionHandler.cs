using Orbita.Files.Application;
using Orbita.Files.Domain;

namespace Orbita.Files.Infrastructure;

public sealed class ExternalConversionHandler : IFileActionHandler
{
    public bool CanHandle(string id) => id is "word.pdf" or "word.docx" || id.StartsWith("slides.", StringComparison.Ordinal)
        || id.StartsWith("audio.", StringComparison.Ordinal) || id.StartsWith("video.", StringComparison.Ordinal)
        || id.StartsWith("sheet.", StringComparison.Ordinal) || id.StartsWith("markup.", StringComparison.Ordinal)
        || id.StartsWith("book.", StringComparison.Ordinal);

    public async Task<ActionResult> ExecuteAsync(ActionRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var work = new ConversionWork();
        if (request.ActionId == "markup.md")
            return await BookConversions.ConvertMarkdownAsync(request, work, cancellationToken);
        if (request.ActionId == "markup.pdf")
        {
            using var intermediate = new ConversionWork();
            var docs = await BookConversions.ConvertAsync(request with { ActionId = "markup.docx" }, intermediate, cancellationToken);
            var docx = await new LocalFileInspector().InspectAsync(docs.Single(), cancellationToken);
            var pdf = await OfficeConversions.ConvertAsync(request with { ActionId = "word.pdf", File = docx }, work, cancellationToken);
            return await work.PublishAsync(request, pdf, cancellationToken);
        }
        var results = request.ActionId.Split('.')[0] switch
        {
            "video" or "audio" => await MediaConversions.ConvertAsync(request, work, cancellationToken),
            "sheet" or "word" or "slides" => await OfficeConversions.ConvertAsync(request, work, cancellationToken),
            _ => await BookConversions.ConvertAsync(request, work, cancellationToken)
        };
        if (request.ActionId is "slides.jpg" or "slides.png")
            return await PdfActionHandler.RenderPagesAsync(request, cancellationToken, results.Single());
        if (request.ActionId is "sheet.json" or "sheet.parquet")
            results = await TableConversionHandler.ConvertSheetsAsync(results, request.ActionId[6..], work, cancellationToken);
        return await work.PublishAsync(request, results, cancellationToken);
    }
}
