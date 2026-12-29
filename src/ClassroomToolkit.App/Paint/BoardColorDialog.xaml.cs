using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

using MediaColor = System.Windows.Media.Color;
using WpfButton = System.Windows.Controls.Button;
using ClassroomToolkit.App.Windowing;

namespace ClassroomToolkit.App.Paint;

public partial class BoardColorDialog : Window
{
    private sealed record BoardColorOption(string Name, MediaColor Color);

    private static readonly BoardColorOption[] Options =
    {
        new("白板", Colors.White),
        new("黑板", Colors.Black),
        new("绿板", MediaColor.FromRgb(0x0E, 0x40, 0x20))
    };

    public MediaColor? SelectedColor { get; private set; }

    public BoardColorDialog()
        : this(null)
    {
    }

    public BoardColorDialog(MediaColor? currentColor)
    {
        InitializeComponent();
        BuildButtons(currentColor);
        Loaded += OnDialogLoaded;
        PreviewKeyDown += OnPreviewKeyDown;
        Closed += OnDialogClosed;
    }

    private void OnDialogLoaded(object sender, RoutedEventArgs e)
    {
        WindowPlacementHelper.EnsureVisible(this);
    }

    private void OnPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Escape)
        {
            e.Handled = true;
            DialogResult = false;
        }
    }

    private void OnDialogClosed(object? sender, EventArgs e)
    {
        Loaded -= OnDialogLoaded;
        PreviewKeyDown -= OnPreviewKeyDown;
        Closed -= OnDialogClosed;
        foreach (var child in OptionsPanel.Children)
        {
            if (child is WpfButton button)
            {
                button.Click -= OnColorOptionClick;
            }
        }
    }

    private void BuildButtons(MediaColor? currentColor)
    {
        foreach (var option in Options)
        {
            var isCurrent = currentColor.HasValue
                && currentColor.Value.R == option.Color.R
                && currentColor.Value.G == option.Color.G
                && currentColor.Value.B == option.Color.B;
            var textBrush = new SolidColorBrush(GetContrastingColor(option.Color));
            var button = new WpfButton
            {
                Content = new TextBlock
                {
                    Text = isCurrent ? $"✓ {option.Name}" : option.Name,
                    FontSize = 15,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = textBrush
                },
                Width = 92,
                Height = 48,
                Margin = new Thickness(0, 0, 8, 0),
                Background = new SolidColorBrush(option.Color),
                Foreground = textBrush,
                BorderBrush = isCurrent
                    ? (System.Windows.Media.Brush)FindResource("CTK.Brush.Border.Focus")
                    : new SolidColorBrush(GetContrastBorderColor(option.Color)),
                BorderThickness = new Thickness(isCurrent ? 2.5 : (IsDarkColor(option.Color) ? 2 : 1)),
                FontWeight = FontWeights.SemiBold,
                Cursor = System.Windows.Input.Cursors.Hand,
                Tag = option.Color,
                Template = CreateButtonTemplate()
            };
            button.Click += OnColorOptionClick;
            OptionsPanel.Children.Add(button);
        }
        if (OptionsPanel.Children.Count > 0
            && OptionsPanel.Children[^1] is FrameworkElement last)
        {
            last.Margin = new Thickness(0);
        }
    }

    private static ControlTemplate CreateButtonTemplate()
    {
        var template = new ControlTemplate(typeof(WpfButton));
        var border = new FrameworkElementFactory(typeof(Border), "Chrome");
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(WpfButton.BackgroundProperty));
        border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(WpfButton.BorderBrushProperty));
        border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(WpfButton.BorderThicknessProperty));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));

        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(ContentPresenter.HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Center);
        presenter.SetValue(ContentPresenter.VerticalAlignmentProperty, System.Windows.VerticalAlignment.Center);

        border.AppendChild(presenter);
        template.VisualTree = border;

        var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hoverTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.9, "Chrome"));
        template.Triggers.Add(hoverTrigger);

        var pressTrigger = new Trigger { Property = System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty, Value = true };
        pressTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.78, "Chrome"));
        template.Triggers.Add(pressTrigger);

        return template;
    }

    private void SelectColor(MediaColor color)
    {
        SelectedColor = color;
        DialogResult = true;
    }

    private void OnColorOptionClick(object sender, RoutedEventArgs e)
    {
        if (sender is not WpfButton { Tag: MediaColor color })
        {
            return;
        }

        SelectColor(color);
    }

    private void OnTitleBarDrag(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.ChangedButton == System.Windows.Input.MouseButton.Left)
        {
            _ = this.SafeDragMove();
        }
    }

    private void OnCancelFromButton(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private static MediaColor GetContrastingColor(MediaColor color)
    {
        var luminance = 0.299 * color.R + 0.587 * color.G + 0.114 * color.B;
        return luminance >= 160 ? Colors.Black : Colors.White;
    }

    private static MediaColor GetContrastBorderColor(MediaColor color)
    {
        return IsDarkColor(color)
            ? MediaColor.FromArgb(220, 255, 255, 255)
            : MediaColor.FromArgb(100, 0, 0, 0);
    }

    private static bool IsDarkColor(MediaColor color)
    {
        var luminance = 0.299 * color.R + 0.587 * color.G + 0.114 * color.B;
        return luminance < 70;
    }
}
