using System.Windows;
using System.Windows.Input;
using ClassroomToolkit.App.Windowing;
using ClassroomToolkit.Services.Input;

namespace ClassroomToolkit.App.RollCall;

public partial class RemoteKeyDialog : Window
{
    private const string PresetTabLabel = "Tab（常见翻页笔）";
    private const string PresetShiftBLabel = "Shift+B（黑屏/辅助键）";
    private const string PresetCustomLabel = "自定义";

    private bool _syncingPreset;
    private bool _isCapturingKey;

    public string SelectedKey { get; private set; } = "tab";

    public RemoteKeyDialog(string current)
    {
        InitializeComponent();
        _syncingPreset = true;
        PresetCombo.ItemsSource = new[] { PresetTabLabel, PresetShiftBLabel, PresetCustomLabel };
        CustomBox.Text = current;
        if (string.Equals(current, "tab", StringComparison.OrdinalIgnoreCase))
        {
            PresetCombo.SelectedIndex = 0;
        }
        else if (string.Equals(current, "shift+b", StringComparison.OrdinalIgnoreCase))
        {
            PresetCombo.SelectedIndex = 1;
        }
        else
        {
            PresetCombo.SelectedIndex = 2;
        }
        _syncingPreset = false;
        Loaded += OnDialogLoaded;
        PreviewKeyDown += OnDialogPreviewKeyDown;
        Closed += OnDialogClosed;
    }

    private void OnDialogLoaded(object sender, RoutedEventArgs e)
    {
        WindowPlacementHelper.EnsureVisible(this);
    }

    private void OnDialogClosed(object? sender, EventArgs e)
    {
        Loaded -= OnDialogLoaded;
        PreviewKeyDown -= OnDialogPreviewKeyDown;
        Closed -= OnDialogClosed;
    }

    private void OnPresetChanged(object sender, RoutedEventArgs e)
    {
        if (_syncingPreset)
        {
            return;
        }

        _syncingPreset = true;
        try
        {
            if (PresetCombo.SelectedItem is string preset)
            {
                if (preset == PresetTabLabel)
                {
                    CustomBox.Text = "tab";
                }
                else if (preset == PresetShiftBLabel)
                {
                    CustomBox.Text = "shift+b";
                }
            }
        }
        finally
        {
            _syncingPreset = false;
        }
    }

    private void OnCustomTextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (_syncingPreset)
        {
            return;
        }

        _syncingPreset = true;
        try
        {
            var text = (CustomBox.Text ?? string.Empty).Trim();
            if (string.Equals(text, "tab", StringComparison.OrdinalIgnoreCase))
            {
                PresetCombo.SelectedIndex = 0;
            }
            else if (string.Equals(text, "shift+b", StringComparison.OrdinalIgnoreCase))
            {
                PresetCombo.SelectedIndex = 1;
            }
            else
            {
                PresetCombo.SelectedIndex = 2;
            }
        }
        finally
        {
            _syncingPreset = false;
        }
    }

    private void OnCaptureKeyChecked(object sender, RoutedEventArgs e)
    {
        _isCapturingKey = true;
        CaptureKeyButton.Content = "请按键...";
        KeyHintText.Text = "请直接按下翻页笔或键盘按键（按 Esc 取消录制）";
    }

    private void OnCaptureKeyUnchecked(object sender, RoutedEventArgs e)
    {
        _isCapturingKey = false;
        CaptureKeyButton.Content = "按下录制";
        KeyHintText.Text = "示例：tab、pagedown、f5、shift+b";
    }

    private void OnDialogPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (!_isCapturingKey)
        {
            return;
        }

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape)
        {
            CaptureKeyButton.IsChecked = false;
            e.Handled = true;
            return;
        }

        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift
            or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin)
        {
            e.Handled = true;
            return;
        }

        var parts = new List<string>(4);
        var mods = Keyboard.Modifiers;
        if ((mods & ModifierKeys.Control) != 0) parts.Add("ctrl");
        if ((mods & ModifierKeys.Shift) != 0) parts.Add("shift");
        if ((mods & ModifierKeys.Alt) != 0) parts.Add("alt");
        parts.Add(key.ToString().ToLowerInvariant());

        var candidate = string.Join("+", parts);
        if (KeyBindingTokenParser.TryNormalize(candidate, out var normalized))
        {
            CustomBox.Text = normalized;
            CaptureKeyButton.IsChecked = false;
        }
        e.Handled = true;
    }

    private void OnConfirm(object sender, RoutedEventArgs e)
    {
        if (!KeyBindingTokenParser.TryNormalize(CustomBox.Text, out var normalized))
        {
            TopmostMessageBox.Show(this, "请输入有效的按键组合（例如 tab、pagedown、f5、shift+b）。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        SelectedKey = normalized;
        DialogResult = true;
    }

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private void OnTitleBarDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            _ = this.SafeDragMove();
        }
    }
}
