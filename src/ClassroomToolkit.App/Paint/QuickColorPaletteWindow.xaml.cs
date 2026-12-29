using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ClassroomToolkit.App.Windowing;
using MediaColor = System.Windows.Media.Color;
using WpfHorizontalAlignment = System.Windows.HorizontalAlignment;
using WpfOrientation = System.Windows.Controls.Orientation;

namespace ClassroomToolkit.App.Paint;

public partial class QuickColorPaletteWindow : Window
{
    private sealed record ColorOption(string Name, MediaColor Color);
    private sealed record BrushSizeOption(int Index, double Size);

    private static readonly ColorOption[] Options =
    {
        new("黑色", Colors.Black),
        new("红色", Colors.Red),
        new("蓝色", MediaColor.FromRgb(0x1E, 0x90, 0xFF)),
        new("绿色", MediaColor.FromRgb(0x24, 0xB4, 0x7E)),
        new("黄色", Colors.Yellow),
        new("橙色", Colors.Orange),
        new("紫色", MediaColor.FromRgb(0x80, 0x00, 0x80)),
        new("白色", Colors.White)
    };

    public MediaColor? SelectedColor { get; private set; }
    public int? SelectedBrushSizeIndex { get; private set; }

    public QuickColorPaletteWindow()
        : this(Array.Empty<double>(), selectedBrushSizeIndex: -1, currentColor: null)
    {
    }

    public QuickColorPaletteWindow(IReadOnlyList<double>? brushSizes, int selectedBrushSizeIndex, MediaColor? currentColor = null)
    {
        InitializeComponent();
        BuildButtons(currentColor);
        BuildBrushSizeButtons(brushSizes, selectedBrushSizeIndex);
        Loaded += OnWindowLoaded;
        PreviewKeyDown += OnPreviewKeyDown;
        Deactivated += OnWindowDeactivated;
        Closed += OnWindowClosed;
    }

    private void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        WindowPlacementHelper.EnsureVisible(this);
    }

    private void OnPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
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
            var button = new System.Windows.Controls.Button
            {
                Width = 38,
                Height = 38,
                Margin = new Thickness(3, 0, 3, 0),
                Background = new SolidColorBrush(option.Color),
                BorderBrush = isCurrent
                    ? (System.Windows.Media.Brush)FindResource("CTK.Brush.Border.Focus")
                    : new SolidColorBrush(GetContrastBorderColor(option.Color)),
                BorderThickness = new Thickness(isCurrent ? 2.5 : (IsDarkColor(option.Color) ? 2 : 1)),
                ToolTip = $"选择{option.Name}",
                Tag = option.Color,
                Style = (Style)FindResource("Style_ColorPaletteButton")
            };
            if (isCurrent)
            {
                button.Content = new TextBlock
                {
                    Text = "✓",
                    FontSize = 16,
                    FontWeight = FontWeights.Bold,
                    Foreground = new SolidColorBrush(IsDarkColor(option.Color) ? Colors.White : Colors.Black),
                    HorizontalAlignment = WpfHorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
            }
            button.Click += OnColorButtonClick;
            OptionsPanel.Children.Add(button);
        }
    }

    private void BuildBrushSizeButtons(IReadOnlyList<double>? brushSizes, int selectedBrushSizeIndex)
    {
        var options = NormalizeBrushSizeOptions(brushSizes);
        var buttonStyle = (Style)FindResource("CTK.Button.Secondary");
        foreach (var option in options)
        {
            var isSelected = option.Index == selectedBrushSizeIndex;
            var button = new System.Windows.Controls.Button
            {
                Style = buttonStyle,
                MinWidth = 72,
                Height = 46,
                Margin = new Thickness(4, 0, 4, 0),
                Padding = new Thickness(10, 4, 10, 4),
                BorderThickness = new Thickness(isSelected ? 2 : 1),
                FontWeight = isSelected ? FontWeights.SemiBold : FontWeights.Normal,
                ToolTip = $"选择{Math.Round(option.Size)}px笔画",
                Tag = option.Index,
                Content = BuildBrushSizePreview(option.Size, isSelected)
            };
            if (isSelected)
            {
                button.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, "CTK.Brush.Primary.Soft");
                button.SetResourceReference(System.Windows.Controls.Control.BorderBrushProperty, "CTK.Brush.Primary");
                button.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty, "CTK.Brush.Primary");
            }
            button.Click += OnBrushSizeButtonClick;
            BrushSizeOptionsPanel.Children.Add(button);
        }
    }

    private static BrushSizeOption[] NormalizeBrushSizeOptions(IReadOnlyList<double>? brushSizes)
    {
        if (brushSizes is { Count: >= 3 })
        {
            return new[]
            {
                new BrushSizeOption(0, NormalizeBrushSize(brushSizes[0], fallback: 6)),
                new BrushSizeOption(1, NormalizeBrushSize(brushSizes[1], fallback: 12)),
                new BrushSizeOption(2, NormalizeBrushSize(brushSizes[2], fallback: 24))
            };
        }

        return new[]
        {
            new BrushSizeOption(0, 6),
            new BrushSizeOption(1, 12),
            new BrushSizeOption(2, 24)
        };
    }

    private static double NormalizeBrushSize(double size, double fallback)
    {
        if (double.IsNaN(size) || double.IsInfinity(size))
        {
            var safeFallback = double.IsNaN(fallback) || double.IsInfinity(fallback) ? 12.0 : fallback;
            return Math.Clamp(safeFallback, 1.0, 50.0);
        }

        return Math.Clamp(size, 1.0, 50.0);
    }

    private static StackPanel BuildBrushSizePreview(double size, bool isSelected)
    {
        var diameter = Math.Clamp(size, 5.0, 26.0);
        var dot = new System.Windows.Shapes.Ellipse
        {
            Width = diameter,
            Height = diameter,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0)
        };
        dot.SetResourceReference(
            System.Windows.Shapes.Shape.FillProperty,
            isSelected ? "CTK.Brush.Primary" : "CTK.Brush.Text.Primary");

        var label = new TextBlock
        {
            Text = $"{Math.Round(size)}",
            VerticalAlignment = VerticalAlignment.Center,
            FontWeight = isSelected ? FontWeights.SemiBold : FontWeights.Normal
        };
        label.SetResourceReference(
            TextBlock.ForegroundProperty,
            isSelected ? "CTK.Brush.Primary" : "CTK.Brush.Text.Primary");

        return new StackPanel
        {
            Orientation = WpfOrientation.Horizontal,
            HorizontalAlignment = WpfHorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { dot, label }
        };
    }

    private void OnColorButtonClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: MediaColor color })
        {
            return;
        }

        SelectColor(color);
    }

    private void OnBrushSizeButtonClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: int index })
        {
            return;
        }

        SelectBrushSize(index);
    }

    private void OnWindowDeactivated(object? sender, EventArgs e)
    {
        if (IsVisible && SelectedColor == null && SelectedBrushSizeIndex == null)
        {
            Close();
        }
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        Loaded -= OnWindowLoaded;
        PreviewKeyDown -= OnPreviewKeyDown;
        Deactivated -= OnWindowDeactivated;
        Closed -= OnWindowClosed;

        foreach (var child in OptionsPanel.Children)
        {
            if (child is System.Windows.Controls.Button button)
            {
                button.Click -= OnColorButtonClick;
            }
        }

        foreach (var child in BrushSizeOptionsPanel.Children)
        {
            if (child is System.Windows.Controls.Button button)
            {
                button.Click -= OnBrushSizeButtonClick;
            }
        }
    }

    private void SelectColor(MediaColor color)
    {
        SelectedColor = color;
        DialogResult = true;
    }

    private void SelectBrushSize(int index)
    {
        SelectedBrushSizeIndex = index;
        DialogResult = true;
    }

    private static MediaColor GetContrastBorderColor(MediaColor color)
    {
        return IsDarkColor(color)
            ? MediaColor.FromArgb(220, 255, 255, 255)
            : MediaColor.FromArgb(140, 0, 0, 0);
    }

    private static bool IsDarkColor(MediaColor color)
    {
        var luminance = 0.299 * color.R + 0.587 * color.G + 0.114 * color.B;
        return luminance < 70;
    }
}
