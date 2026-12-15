using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Orbita.Files.Domain;

namespace Orbita.Desktop.Presentation.Controls;

public sealed class RadialWheel : UserControl
{
    private readonly WorkspaceViewModel _viewModel;
    private readonly Canvas _canvas = new() { Width = 640, Height = 590 };
    private int _wheelDelta;
    public event EventHandler<FileAction>? ActionRequested;

    public RadialWheel(WorkspaceViewModel viewModel)
    {
        _viewModel = viewModel;
        Content = new Viewbox { Child = _canvas, Stretch = Stretch.Uniform, MaxHeight = 520 };
        Loaded += (_, _) => { _viewModel.PropertyChanged += OnChanged; Render(); };
        Unloaded += (_, _) => _viewModel.PropertyChanged -= OnChanged;
        PointerWheelChanged += OnWheelChanged;
        Render();
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs arguments) => Render();

    public void Render()
    {
        _canvas.Children.Clear();
        var accent = Ui.ResourceBrush("OrbitAccentBrush");
        var line = Ui.ResourceBrush("GlassBorderBrush");
        var ring = new Ellipse { Width = 420, Height = 420, Stroke = line, StrokeThickness = 1 };
        Place(ring, 110, 85);
        var outer = new Ellipse { Width = 448, Height = 448, Stroke = line, StrokeThickness = .5,
            StrokeDashArray = new DoubleCollection { 2, 9 }, Opacity = .6 };
        Place(outer, 96, 71);

        var centerContent = new StackPanel { Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, Width = 164 };
        centerContent.Children.Add(WheelIcons.Create(32, accent, image: _viewModel.File?.Category == FileCategory.Image));
        centerContent.Children.Add(new TextBlock { Text = _viewModel.FileName, FontSize = 12,
            TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center, Opacity = .65 });
        centerContent.Children.Add(new TextBlock { Text = _viewModel.FileSize, FontSize = 29,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextAlignment = TextAlignment.Center });
        if (_viewModel.PageCount > 1)
        {
            var pager = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6,
                HorizontalAlignment = HorizontalAlignment.Center };
            void Arrow(string glyph, int delta, string key)
            {
                var button = new Button { Content = glyph, Padding = new Thickness(0), Width = 32, Height = 32,
                    CornerRadius = new CornerRadius(16), IsEnabled = !_viewModel.IsBusy };
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, _viewModel.L[key]);
                button.Click += (_, _) => _viewModel.MovePage(delta);
                pager.Children.Add(button);
            }
            Arrow("‹", -1, "WheelPrevious");
            pager.Children.Add(new TextBlock { Text = $"{_viewModel.PageIndex + 1} / {_viewModel.PageCount}",
                VerticalAlignment = VerticalAlignment.Center, FontSize = 12 });
            Arrow("›", 1, "WheelNext");
            centerContent.Children.Add(pager);
        }
        var center = new Border { Width = 196, Height = 196, CornerRadius = new CornerRadius(98),
            Background = Ui.ResourceBrush("OrbitCenterBrush"), BorderBrush = line, BorderThickness = new Thickness(1),
            Child = centerContent };
        ToolTipService.SetToolTip(center, _viewModel.File?.Path ?? _viewModel.L["NoFile"]);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(center, $"{_viewModel.FileName}, {_viewModel.FileSize}");
        Place(center, 222, 197);

        var available = _viewModel.Actions;
        for (var index = 0; index < available.Count; index++)
        {
            var action = available[index];
            var angle = -Math.PI / 2 + index * 2 * Math.PI / Math.Max(available.Count, 1);
            var label = Ui.Text(_viewModel.L, action.LabelKey, 12);
            label.TextAlignment = TextAlignment.Center;
            label.TextWrapping = TextWrapping.Wrap;
            label.MaxWidth = 108;
            var stack = new StackPanel { Spacing = 9, HorizontalAlignment = HorizontalAlignment.Center };
            stack.Children.Add(WheelIcons.Create(23, accent, action));
            stack.Children.Add(label);
            var button = new Button { Width = 128, Height = 88, Content = stack,
                Padding = new Thickness(7), CornerRadius = new CornerRadius(20),
                Background = Ui.ResourceBrush("OrbitCenterBrush"), BorderBrush = line,
                IsEnabled = action.Available && !_viewModel.IsBusy };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, _viewModel.L[action.LabelKey]);
            ToolTipService.SetToolTip(button, _viewModel.L[action.UnavailableReasonKey ?? action.LabelKey]);
            button.Click += (_, _) => ActionRequested?.Invoke(this, action);
            Place(button, 320 + Math.Cos(angle) * 210 - 64, 295 + Math.Sin(angle) * 210 - 44);
        }
        if (_viewModel.File is null)
        {
            var text = Ui.Text(_viewModel.L, "NoFile", 14, .6);
            text.TextAlignment = TextAlignment.Center;
            text.Width = 400;
            Place(text, 120, 520);
        }
    }

    private void Place(UIElement element, double x, double y)
    {
        Canvas.SetLeft(element, x);
        Canvas.SetTop(element, y);
        _canvas.Children.Add(element);
    }

    private void OnWheelChanged(object sender, PointerRoutedEventArgs arguments)
    {
        var shift = (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Shift)
            & Windows.UI.Core.CoreVirtualKeyStates.Down) != 0;
        if (!shift) return;
        arguments.Handled = true;
        _wheelDelta += arguments.GetCurrentPoint(this).Properties.MouseWheelDelta;
        var ticks = _wheelDelta / 120;
        _wheelDelta %= 120;
        if (ticks != 0) _viewModel.MovePage(-ticks);
    }
}
