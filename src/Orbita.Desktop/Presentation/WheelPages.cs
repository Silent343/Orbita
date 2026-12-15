using Orbita.Files.Application;
using Orbita.Files.Domain;

namespace Orbita.Desktop.Presentation;

internal static class WheelPages
{
    private const int Capacity = 5;

    public static FileAction[][] Create(IActionCatalog catalog, FileAsset file)
    {
        var extension = file.Extension switch
        {
            ".jpeg" => "jpg", ".tif" => "tiff", _ => file.Extension.TrimStart('.')
        };
        var pages = new List<FileAction[]>();
        foreach (var group in Enum.GetValues<ActionGroup>())
        {
            var actions = catalog.For(file, group)
                .Where(a => a.Available && a.Id != "zip.multiple"
                    && !(file.UsesWindowsBitmap && a.Id == "image.target")
                    && a.Id != "image." + extension && a.Id != "text." + extension)
                .DistinctBy(a => a.Id).ToArray();
            // Spread a short last page across its neighbours.
            var offset = 0;
            for (int left = (actions.Length + Capacity - 1) / Capacity; left > 0; left--)
            {
                var count = (actions.Length - offset + left - 1) / left;
                pages.Add(actions[offset..(offset + count)]);
                offset += count;
            }
        }
        return pages.ToArray();
    }
}
