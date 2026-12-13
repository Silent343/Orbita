using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using Orbita.Files.Domain;
using Orbita.SharedKernel;

namespace Orbita.Files.Infrastructure;

internal static class OfficeConversions
{
    public static async Task<IReadOnlyList<string>> ConvertAsync(ActionRequest request, ConversionWork work, CancellationToken token)
    {
        var word = request.File.Category == FileCategory.Word;
        var error = request.File.Category == FileCategory.Presentation ? "ErrorSlides" : word ? "ErrorWordPdf" : "ErrorSpreadsheetConversion";
        var tool = ConversionWork.FindTool("ORBITA_LIBREOFFICE", "soffice.com", "ErrorLibreOfficeMissing",
            ConversionWork.LocalTool("libreoffice", "program", "soffice.com"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "LibreOffice", "program", "soffice.com"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "LibreOffice", "program", "soffice.com"));
        var source = await work.StageAsync(request.File.Path, "result" + request.File.Extension, token);
        var inputFilter = request.File.Extension switch
        {
            ".doc" => "MS Word 97",
            ".rtf" => "Rich Text Format",
            ".odt" => "writer8",
            ".pptx" => "Impress MS PowerPoint 2007 XML",
            ".ppt" => "MS PowerPoint 97",
            ".odp" => "impress8",
            ".docx" => "Office Open XML Text",
            ".xlsx" => "Calc Office Open XML",
            ".xls" => "MS Excel 97",
            ".ods" => "calc8",
            ".csv" => $"Text - txt - csv (StarCalc):{CsvSeparator(source)},34,76,1,,0,true,false,true,false,false,0,false,false,false",
            _ => throw new DomainException(error)
        };
        if (request.File.Extension == ".pptx") CheckOpenXml(source, "ppt/presentation.xml", error, token, prepareForPdf: true);
        else if (request.File.Extension == ".docx") CheckOpenXml(source, "word/document.xml", error, token, prepareForPdf: true);
        else if (request.File.Extension == ".xlsx") CheckOpenXml(source, "xl/workbook.xml", error, token);
        var (extension, filter) = request.ActionId switch
        {
            "word.docx" => (".docx", "docx:Office Open XML Text"),
            "slides.pdf" or "slides.png" or "slides.jpg" => (".pdf", "pdf:impress_pdf_Export"),
            "word.pdf" => (".pdf", "pdf:writer_pdf_Export"),
            "sheet.pdf" => (".pdf", "pdf:calc_pdf_Export"),
            "sheet.xlsx" => (".xlsx", "xlsx:Calc Office Open XML"),
            "sheet.csv" or "sheet.json" or "sheet.parquet" => (".csv", "csv:Text - txt - csv (StarCalc):44,34,76,1,,0,false,true,true,false,false,-1,false,true"),
            _ => throw new DomainException(error)
        };
        await work.RunAsync(tool, [$"-env:UserInstallation={new Uri(PrepareProfile(work)).AbsoluteUri}",
            "--headless", "--norestore", $"--infilter={inputFilter}", "--convert-to", filter, "--outdir", work.DirectoryPath, source],
            error, token);
        if (extension != ".csv") return [work.RequireOutput(work.PathFor("result" + extension), error)];
        var sheets = Directory.EnumerateFiles(work.DirectoryPath, "result*.csv").Order(StringComparer.OrdinalIgnoreCase).ToArray();
        return sheets.Length > 0 ? sheets : throw new DomainException(error);
    }

    private static int CsvSeparator(string path)
    {
        using var reader = File.OpenText(path);
        var counts = new int[3];
        var quoted = false;
        for (var index = 0; index < 65_536 && reader.Read() is var next && next >= 0; index++)
        {
            if (next == '"') quoted = !quoted;
            if (quoted) continue;
            if (next is '\n' or '\r') break;
            if (next == ',') counts[0]++;
            if (next == ';') counts[1]++;
            if (next == '\t') counts[2]++;
        }
        return new[] { 44, 59, 9 }[Array.IndexOf(counts, counts.Max())];
    }

    internal static void CheckOpenXml(string path, string documentEntry, string error, CancellationToken token,
        bool prepareForPdf = false)
    {
        try
        {
            using var package = ZipFile.Open(path, prepareForPdf ? ZipArchiveMode.Update : ZipArchiveMode.Read);
            if (package.GetEntry(documentEntry) is null) throw new DomainException(error);
            foreach (var entry in package.Entries.Where(entry => entry.FullName.EndsWith(".rels", StringComparison.OrdinalIgnoreCase)))
            {
                token.ThrowIfCancellationRequested();
                if (entry.Length > 1_000_000) throw new DomainException(error);
                var relationships = ReadRelationships(entry);
                var changed = false;
                foreach (var relation in relationships.Root!.Elements().Where(node => node.Name.LocalName == "Relationship").ToArray())
                {
                    var type = (string?)relation.Attribute("Type") ?? "";
                    var active = type.EndsWith("/vbaProject", StringComparison.OrdinalIgnoreCase)
                        || type.EndsWith("/oleObject", StringComparison.OrdinalIgnoreCase);
                    var external = string.Equals((string?)relation.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase);
                    var hyperlink = type.EndsWith("/hyperlink", StringComparison.OrdinalIgnoreCase);
                    var safeLink = hyperlink && (!prepareForPdf || IsWebHyperlink((string?)relation.Attribute("Target")));
                    if (!active && (!external || safeLink)) continue;
                    if (!prepareForPdf) throw new DomainException("ErrorWordExternalContent");

                    // Remove the reference from the temporary copy. Embedded fallbacks stay in place.
                    relation.Remove();
                    changed = true;
                }
                if (changed)
                {
                    using var stream = entry.Open();
                    stream.SetLength(0);
                    relationships.Save(stream);
                }
            }
        }
        catch (InvalidDataException) { throw new DomainException(error); }
        catch (XmlException) { throw new DomainException(error); }
    }

    private static XDocument ReadRelationships(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 1_000_000
        });
        return XDocument.Load(reader);
    }

    private static bool IsWebHyperlink(string? target) =>
        Uri.TryCreate(target, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" or "mailto";

    private static string PrepareProfile(ConversionWork work)
    {
        var profile = work.PathFor("profile");
        var user = Directory.CreateDirectory(Path.Combine(profile, "user"));
        File.WriteAllText(Path.Combine(user.FullName, "registrymodifications.xcu"), """
            <?xml version="1.0" encoding="UTF-8"?>
            <oor:items xmlns:oor="http://openoffice.org/2001/registry">
              <item oor:path="/org.openoffice.Office.Common/Security/Scripting">
                <prop oor:name="MacroSecurityLevel" oor:op="fuse"><value>3</value></prop>
              </item>
              <item oor:path="/org.openoffice.Office.Calc/Content/Update">
                <prop oor:name="Link" oor:op="fuse"><value>1</value></prop>
              </item>
              <item oor:path="/org.openoffice.Office.Writer/Update">
                <prop oor:name="Link" oor:op="fuse"><value>0</value></prop>
                <prop oor:name="Field" oor:op="fuse"><value>false</value></prop>
                <prop oor:name="Chart" oor:op="fuse"><value>false</value></prop>
              </item>
            </oor:items>
            """);
        return profile;
    }
}
