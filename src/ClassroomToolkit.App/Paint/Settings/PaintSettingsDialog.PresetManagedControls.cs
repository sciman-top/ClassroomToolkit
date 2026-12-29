using System;
using System.Windows;
using ClassroomToolkit.App.Settings;

namespace ClassroomToolkit.App.Paint;

public partial class PaintSettingsDialog
{
    private void OnClassroomWritingModeChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        UpdateClassroomWritingModeHint(ResolveClassroomWritingMode());
        DemotePresetToCustomWhenManuallyOverridden();
    }

    private void OnPresetManagedComboChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        DemotePresetToCustomWhenManuallyOverridden();
    }

    private void OnPresetManagedToggleChanged(object sender, RoutedEventArgs e)
    {
        DemotePresetToCustomWhenManuallyOverridden();
    }

    private void AttachPresetManagedControlHandlers()
    {
        WpsModeCombo.SelectionChanged += OnPresetManagedComboChanged;
        FallbackFailureThresholdCombo.SelectionChanged += OnPresetManagedComboChanged;
        FallbackProbeIntervalCombo.SelectionChanged += OnPresetManagedComboChanged;
        WpsDebounceCombo.SelectionChanged += OnPresetManagedComboChanged;
        PostInputRefreshDelayCombo.SelectionChanged += OnPresetManagedComboChanged;
        WheelZoomBaseCombo.SelectionChanged += OnPresetManagedComboChanged;
        GestureSensitivityCombo.SelectionChanged += OnPresetManagedComboChanged;
        PhotoInertiaProfileCombo.SelectionChanged += OnPresetManagedComboChanged;
        WpsWheelCheck.Checked += OnPresetManagedToggleChanged;
        WpsWheelCheck.Unchecked += OnPresetManagedToggleChanged;
        LockStrategyOnDegradeCheck.Checked += OnPresetManagedToggleChanged;
        LockStrategyOnDegradeCheck.Unchecked += OnPresetManagedToggleChanged;
    }

    private void DetachPresetManagedControlHandlers()
    {
        WpsModeCombo.SelectionChanged -= OnPresetManagedComboChanged;
        FallbackFailureThresholdCombo.SelectionChanged -= OnPresetManagedComboChanged;
        FallbackProbeIntervalCombo.SelectionChanged -= OnPresetManagedComboChanged;
        WpsDebounceCombo.SelectionChanged -= OnPresetManagedComboChanged;
        PostInputRefreshDelayCombo.SelectionChanged -= OnPresetManagedComboChanged;
        WheelZoomBaseCombo.SelectionChanged -= OnPresetManagedComboChanged;
        GestureSensitivityCombo.SelectionChanged -= OnPresetManagedComboChanged;
        PhotoInertiaProfileCombo.SelectionChanged -= OnPresetManagedComboChanged;
        WpsWheelCheck.Checked -= OnPresetManagedToggleChanged;
        WpsWheelCheck.Unchecked -= OnPresetManagedToggleChanged;
        LockStrategyOnDegradeCheck.Checked -= OnPresetManagedToggleChanged;
        LockStrategyOnDegradeCheck.Unchecked -= OnPresetManagedToggleChanged;
    }

    private void DemotePresetToCustomWhenManuallyOverridden()
    {
        if (_suppressPresetSelectionChanged || _suppressPresetAutoCustom)
        {
            return;
        }
        if (PresetSchemeCombo == null)
        {
            return;
        }
        var preset = GetSelectedTag(PresetSchemeCombo, PresetSchemeDefaults.Custom);
        if (string.Equals(preset, PresetSchemeDefaults.Custom, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        SaveCurrentAsCustomSnapshot();
        _suppressPresetSelectionChanged = true;
        try
        {
            SelectComboByTag(PresetSchemeCombo, PresetSchemeDefaults.Custom, PresetSchemeDefaults.Custom);
        }
        finally
        {
            _suppressPresetSelectionChanged = false;
        }
        _currentPresetScheme = PresetSchemeDefaults.Custom;
        UpdatePresetHint(PresetSchemeDefaults.Custom);
    }

    private void UpdateManagedControlVisualState(string preset)
    {
        var isCustom = IsCustomScheme(preset);
        var wpsTip = isCustom
            ? "WPS 翻页控制策略（仅影响 WPS）：自定义模式下可独立调整。"
            : "WPS 翻页控制策略（仅影响 WPS）：当前由整套预设托管，切换到“自定义”后可独立调整。";
        var photoTip = isCustom
            ? "PDF/图片浏览手感参数：自定义模式下可独立调整。"
            : "PDF/图片浏览手感参数：当前由整套预设托管，切换到“自定义”后可独立调整。";
        var writingTip = isCustom
            ? "课堂书写模式：自定义模式下可独立调整。"
            : "课堂书写模式：当前由整套预设托管，切换到“自定义”后可独立调整。";

        WpsModeCombo.ToolTip = wpsTip;
        WpsDebounceCombo.ToolTip = wpsTip;
        WpsWheelCheck.ToolTip = wpsTip;
        LockStrategyOnDegradeCheck.ToolTip = wpsTip;
        FallbackFailureThresholdCombo.ToolTip = wpsTip;
        FallbackProbeIntervalCombo.ToolTip = wpsTip;
        PostInputRefreshDelayCombo.ToolTip = photoTip;
        WheelZoomBaseCombo.ToolTip = photoTip;
        GestureSensitivityCombo.ToolTip = photoTip;
        PhotoInertiaProfileCombo.ToolTip = photoTip;
        ClassroomWritingModeCombo.ToolTip = writingTip;
        WpsModeCombo.IsEnabled = isCustom;
        WpsDebounceCombo.IsEnabled = isCustom;
        WpsWheelCheck.IsEnabled = isCustom;
        LockStrategyOnDegradeCheck.IsEnabled = isCustom;
        FallbackFailureThresholdCombo.IsEnabled = isCustom;
        FallbackProbeIntervalCombo.IsEnabled = isCustom;
        PostInputRefreshDelayCombo.IsEnabled = isCustom;
        WheelZoomBaseCombo.IsEnabled = isCustom;
        GestureSensitivityCombo.IsEnabled = isCustom;
        PhotoInertiaProfileCombo.IsEnabled = isCustom;
        ClassroomWritingModeCombo.IsEnabled = isCustom;
        if (ConvertToCustomEditingButton != null)
        {
            ConvertToCustomEditingButton.Visibility = isCustom ? Visibility.Collapsed : Visibility.Visible;
            ConvertToCustomEditingButton.IsEnabled = !isCustom;
        }
    }
}
