using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Orbita.Files.Domain;
using Orbita.Localization;

namespace Orbita.Desktop.Presentation;

internal static class ConversionDialog
{
    public static async Task<ConversionOptions?> ShowAsync(XamlRoot root, FileAction action, ILocalizer localizer)
    {
        var panel = new StackPanel { Spacing = 12 };
        var pages = new TextBox { PlaceholderText = "1-3, 5", MaxLength = 2048 };
        var first = new NumberBox { Minimum = 0, Maximum = 86400, Value = 0 };
        var last = new NumberBox { Minimum = .001, Maximum = 86400, Value = 10 };
        var target = new NumberBox { Minimum = 1, Maximum = 102400, Value = 500 };
        if (action.Id == "pdf.extract")
        {
            pages.Header = localizer["PageRange"];
            panel.Children.Add(pages);
        }
        else if (action.Id == "video.trim")
        {
            first.Header = localizer["StartTime"];
            last.Header = localizer["EndTime"];
            panel.Children.Add(first);
            panel.Children.Add(last);
        }
        else
        {
            target.Header = localizer["TargetSize"];
            panel.Children.Add(target);
            panel.Children.Add(Ui.Text(localizer, "TargetNotice", 13, .8));
        }
        var dialog = new ContentDialog
        {
            XamlRoot = root, Title = localizer[action.LabelKey], Content = panel,
            PrimaryButtonText = localizer["Continue"], CloseButtonText = localizer["Cancel"],
            DefaultButton = ContentDialogButton.Primary
        };
        if (action.Id == "image.compress")
        {
            dialog.PrimaryButtonText = localizer["UseLimit"];
            dialog.SecondaryButtonText = localizer["AutoJpg"];
        }
        var choice = await dialog.ShowAsync();
        if (choice == ContentDialogResult.Secondary) return new ConversionOptions();
        if (choice != ContentDialogResult.Primary) return null;
        return action.Id switch
        {
            "pdf.extract" => new ConversionOptions(Pages: pages.Text),
            "video.trim" => new ConversionOptions(StartSeconds: first.Value, EndSeconds: last.Value),
            _ => new ConversionOptions(TargetKiB: (int)target.Value)
        };
    }
}
