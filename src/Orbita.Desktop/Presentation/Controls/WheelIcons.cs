using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Orbita.Files.Domain;

namespace Orbita.Desktop.Presentation.Controls;

internal static class WheelIcons
{
    private static readonly double[][] Document = [[5, 2, 14, 2, 19, 7, 19, 22, 5, 22, 5, 2], [14, 2, 14, 7, 19, 7]];
    private static readonly double[][] Word = [.. Document, [8, 12, 10, 18, 12, 14, 14, 18, 16, 12]];
    private static readonly double[][] Text = [.. Document, [8, 12, 16, 12], [8, 15, 16, 15], [8, 18, 13, 18]];
    private static readonly double[][] Pdf = [.. Document, [8, 18, 13, 9, 15, 16, 8, 16]];
    private static readonly double[][] Picture = [[3, 4, 21, 4, 21, 20, 3, 20, 3, 4], [3, 17, 9, 11, 13, 16, 16, 12, 21, 17], [15, 8, 16, 8]];
    private static readonly double[][] Movie = [[3, 4, 21, 4, 21, 20, 3, 20, 3, 4], [9, 8, 16, 12, 9, 16, 9, 8]];
    private static readonly double[][] Slides = [[3, 4, 21, 4, 21, 17, 3, 17, 3, 4], [12, 17, 12, 21], [7, 21, 17, 21],
        [7, 13, 10, 9, 13, 12, 17, 8]];
    private static readonly double[][] Audio = [[8, 18, 8, 5, 19, 3, 19, 15], [8, 15, 4, 16, 4, 20, 8, 20, 8, 15],
        [19, 12, 15, 13, 15, 17, 19, 17, 19, 12]];
    private static readonly double[][] Sheet = [[3, 4, 21, 4, 21, 20, 3, 20, 3, 4], [3, 9, 21, 9], [3, 14, 21, 14],
        [10, 4, 10, 20]];
    private static readonly double[][] Book = [[12, 6, 7, 3, 3, 4, 3, 19, 7, 18, 12, 21, 17, 18, 21, 19, 21, 4, 17, 3, 12, 6, 12, 21]];
    private static readonly double[][] Code = [[8, 7, 3, 12, 8, 17], [16, 7, 21, 12, 16, 17], [14, 5, 10, 19]];
    private static readonly double[][] Archive = [[4, 8, 20, 8, 20, 21, 4, 21, 4, 8, 3, 8, 3, 4, 21, 4, 21, 8, 20, 8], [10, 13, 14, 13]];
    private static readonly double[][] Crop = [[7, 2, 7, 17, 22, 17], [2, 7, 17, 7, 17, 22]];
    private static readonly double[][] Resize = [[3, 11, 3, 3, 11, 3], [13, 21, 21, 21, 21, 13], [3, 3, 11, 11], [21, 21, 13, 13]];
    private static readonly double[][] Rotate = [[19, 9, 17, 5, 12, 3, 7, 5, 4, 9, 4, 15, 8, 20, 14, 21, 19, 17],
        [20, 4, 20, 10, 14, 10]];
    private static readonly double[][] Compress = [[5, 3, 5, 9, 11, 9], [19, 3, 19, 9, 13, 9],
        [5, 21, 5, 15, 11, 15], [19, 21, 19, 15, 13, 15]];

    public static double[][] For(FileAction action) => action.LabelKey switch
    {
        "ActionWord" or "ActionDocx" => Word,
        "ActionSplit" or "ActionMerge" or "ActionPages" or "ActionPdf" or "ActionPhotosPdf" or "ActionSvgPdf" => Pdf,
        "ActionTxt" or "ActionMarkdown" => Text,
        "ActionAvif" or "ActionHeic" or "ActionPng" or "ActionJpg" or "ActionWebp" or "ActionTiff" or "ActionBmp" or "ActionIco"
            or "ActionVideoFrames" or "ActionGifFrames" => Picture,
        "ActionMov" or "ActionMkv" or "ActionMute" or "ActionMp4" or "ActionWebm" or "ActionPhotosVideo" or "ActionVideoGif" => Movie,
        "ActionMp3" or "ActionWav" or "ActionM4a" or "ActionOgg" or "ActionFlac" => Audio,
        "ActionPowerPoint" => Slides,
        "ActionCsv" or "ActionCsvSheets" or "ActionXlsx" or "ActionParquet" => Sheet,
        "ActionEpub" or "ActionAzw3" => Book,
        "ActionHtml" or "ActionJson" => Code,
        "ActionZip" or "ActionZipMany" or "ActionUnpack" => Archive,
        "ActionCrop" or "ActionTrim" => Crop,
        "ActionResize" => Resize,
        "ActionRotate" => Rotate,
        "ActionTarget" or "ActionVideoCompress" or "ActionPdfCompress" or "ActionCompress" => Compress,
        _ => Document
    };

    public static FrameworkElement Create(double size, Brush brush, FileAction? action = null, bool image = false)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };
        foreach (var line in action is null ? image ? Picture : Document : For(action))
        {
            var points = new PointCollection();
            for (var index = 0; index < line.Length; index += 2)
                points.Add(new Windows.Foundation.Point(line[index], line[index + 1]));
            canvas.Children.Add(new Polyline { Points = points, Stroke = brush, StrokeThickness = 1.7,
                StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
        }
        return new Viewbox { Width = size, Height = size, Child = canvas, HorizontalAlignment = HorizontalAlignment.Center };
    }
}
