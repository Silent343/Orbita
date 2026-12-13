using Orbita.Files.Domain;

namespace Orbita.Files.Application;

public sealed class ActionCatalog : IActionCatalog
{
    public IReadOnlyList<FileAction> For(FileAsset file, ActionGroup group)
    {
        if (group == ActionGroup.Tools)
        {
            var tools = new List<FileAction> { new("zip", "ActionZip", "\uE8B7", group) };
            if (file.UsesWindowsBitmap)
                tools.AddRange([
                    new("image.crop", "ActionCrop", "\uE7A8", group),
                    new("image.resize", "ActionResize", "\uE740", group),
                    new("image.rotate", "ActionRotate", "\uE7AD", group),
                    new("image.compress", "ActionCompress", "\uE8B8", group)]);
            FileAction Tool(string id, string key) => new(id, key, "\uE90F", group);
            if (file.Category == FileCategory.Pdf)
                tools.AddRange([Tool("pdf.merge", "ActionMerge"), Tool("pdf.split", "ActionSplit"),
                    Tool("pdf.extract", "ActionPages"), Tool("pdf.compress", "ActionPdfCompress")]);
            if (file.Category == FileCategory.Video)
                tools.AddRange([Tool("video.trim", "ActionTrim"), Tool("video.mute", "ActionMute"),
                    Tool("video.compress", "ActionVideoCompress")]);
            if (file.IsPhoto) tools.Add(Tool("image.target", "ActionTarget"));
            tools.Add(Tool("zip.multiple", "ActionZipMany"));
            return tools;
        }

        return file.Category switch
        {
            FileCategory.Pdf => [
                new("pdf.word", "ActionWord", "\uE8A5", group),
                new("pdf.pptx", "ActionPowerPoint", "\uE9F9", group),
                new("pdf.txt", "ActionTxt", "\uE8E9", group),
                new("pdf.md", "ActionMarkdown", "\uE943", group),
                new("pdf.jpg", "ActionJpg", "\uE91B", group),
                new("pdf.png", "ActionPng", "\uEB9F", group)],
            FileCategory.Image => ImageConversions(file, group),
            FileCategory.Audio => new[] { "mp3", "wav", "flac", "ogg", "m4a" }
                .Where(ext => "." + ext != file.Extension)
                .Select(ext => Convert("audio." + ext, "Action" + char.ToUpperInvariant(ext[0]) + ext[1..])).ToArray(),
            FileCategory.Presentation => [Convert("slides.pdf", "ActionPdf"), Convert("slides.png", "ActionPng"),
                Convert("slides.jpg", "ActionJpg")],
            FileCategory.Archive => [Convert("archive.extract", "ActionUnpack")],
            FileCategory.Word when file.Extension != ".docx" => [Convert("word.pdf", "ActionPdf"), Convert("word.docx", "ActionDocx")],
            FileCategory.Word => [new("word.pdf", "ActionPdf", "\uEA90", group),
                Convert("markup.md", "ActionMarkdown"), Convert("markup.html", "ActionHtml"),
                Convert("markup.epub", "ActionEpub"), Convert("markup.txt", "ActionTxt")],
            FileCategory.Video => VideoConversions(file),
            FileCategory.Text => TextConversions(file),
            FileCategory.Ebook when file.Extension != ".epub" => [Convert("book.epub", "ActionEpub"), Convert("book.pdf", "ActionPdf")],
            FileCategory.Ebook => [Convert("book.azw3", "ActionAzw3"), Convert("book.pdf", "ActionPdf"),
                Convert("markup.docx", "ActionDocx"), Convert("markup.txt", "ActionTxt"), Convert("markup.html", "ActionHtml")],
            FileCategory.Spreadsheet => file.Extension == ".xlsx"
                ? [Convert("sheet.pdf", "ActionPdf"), Convert("sheet.csv", "ActionCsvSheets"),
                    Convert("sheet.json", "ActionJson"), Convert("sheet.parquet", "ActionParquet")]
                : [Convert("sheet.xlsx", "ActionXlsx"), Convert("sheet.pdf", "ActionPdf"), Convert("sheet.csv", "ActionCsvSheets"),
                    Convert("sheet.json", "ActionJson"), Convert("sheet.parquet", "ActionParquet")],
            FileCategory.Table => file.Extension switch
            {
                ".csv" => [Convert("sheet.xlsx", "ActionXlsx"), Convert("table.json", "ActionJson"), Convert("table.parquet", "ActionParquet")],
                ".json" => [Convert("table.csv", "ActionCsv"), Convert("table.parquet", "ActionParquet")],
                _ => [Convert("table.csv", "ActionCsv"), Convert("table.json", "ActionJson")]
            },
            _ => []
        };
    }

    private static IReadOnlyList<FileAction> ImageConversions(FileAsset file, ActionGroup group)
    {
        FileAction png = new("image.png", "ActionPng", "\uEB9F", group);
        FileAction jpg = new("image.jpg", "ActionJpg", "\uE91B", group);
        FileAction webp = new("image.webp", "ActionWebp", "\uEB9F", group);
        FileAction tiff = new("image.tiff", "ActionTiff", "\uE8A7", group);
        FileAction photosPdf = new("image.pdf", "ActionPhotosPdf", "\uEA90", group);
        var video = new FileAction("video.photos", "ActionPhotosVideo", "\uE714", group);
        List<FileAction> actions = file.Extension switch
        {
            ".svg" => [png, webp, new("image.svg.pdf", "ActionSvgPdf", "\uEA90", group), jpg],
            ".gif" => [new("image.gif.frames", "ActionGifFrames", "\uE8B9", group)],
            ".ico" => [png],
            ".png" => [jpg, webp, new("image.ico", "ActionIco", "\uE7C5", group), photosPdf, video, png, tiff,
                new("image.bmp", "ActionBmp", "\uE8B9", group)],
            _ when file.UsesWindowsBitmap => [png, jpg, webp, photosPdf, video, tiff, new("image.bmp", "ActionBmp", "\uE8B9", group)],
            ".webp" => [png, jpg, tiff, photosPdf, video],
            _ => [jpg, png, webp, tiff, photosPdf, video]
        };
        if (file.IsPhoto && file.Extension != ".avif") actions.Add(Convert("image.avif", "ActionAvif"));
        if (file.IsPhoto && file.Extension is not (".heic" or ".heif")) actions.Add(Convert("image.heic", "ActionHeic"));
        return actions;
    }

    private static IReadOnlyList<FileAction> VideoConversions(FileAsset file)
    {
        var actions = new List<FileAction>();
        if (file.Extension != ".mp4") actions.Add(Convert("video.mp4", "ActionMp4"));
        if (file.Extension != ".webm") actions.Add(Convert("video.webm", "ActionWebm"));
        actions.AddRange([Convert("video.mp3", "ActionMp3"), Convert("video.gif", "ActionVideoGif"),
            Convert("video.frames", "ActionVideoFrames")]);
        if (file.Extension != ".mkv") actions.Add(Convert("video.mkv", "ActionMkv"));
        if (file.Extension != ".mov") actions.Add(Convert("video.mov", "ActionMov"));
        return actions;
    }

    private static IReadOnlyList<FileAction> TextConversions(FileAsset file) => file.Extension switch
    {
        ".txt" => [Convert("text.txt", "ActionTxt"), Convert("text.md", "ActionMarkdown"),
            Convert("markup.docx", "ActionDocx"), Convert("markup.html", "ActionHtml"), Convert("markup.epub", "ActionEpub")],
        ".md" or ".markdown" => [Convert("markup.html", "ActionHtml"), Convert("markup.docx", "ActionDocx"),
            Convert("markup.epub", "ActionEpub"), Convert("markup.txt", "ActionTxt"), Convert("markup.pdf", "ActionPdf")],
        _ => [Convert("markup.md", "ActionMarkdown"), Convert("markup.docx", "ActionDocx"),
            Convert("markup.epub", "ActionEpub"), Convert("markup.txt", "ActionTxt"), Convert("markup.pdf", "ActionPdf")]
    };

    private static FileAction Convert(string id, string label) => new(id, label, "\uE8A5", ActionGroup.Convert);
}
