using System.Windows;
using System.Diagnostics;
using System.IO;
using ClassroomToolkit.App.Windowing;

namespace ClassroomToolkit.App.Diagnostics;

public partial class StartupCompatibilityWarningDialog : Window
{
    private readonly string? _reportPath;
    private readonly string _diagnosticsPayload;

    public StartupCompatibilityWarningDialog(
        string summary,
        string detail,
        string suggestion,
        string? reportPath = null,
        string? diagnosticsPayload = null)
    {
        InitializeComponent();
        SummaryText.Text = summary;
        DetailBox.Text = detail;
        SuggestionBox.Text = suggestion;
        _reportPath = reportPath;
        _diagnosticsPayload = string.IsNullOrWhiteSpace(diagnosticsPayload)
            ? (string.IsNullOrWhiteSpace(reportPath)
                ? detail
                : $"{detail}{Environment.NewLine}{Environment.NewLine}诊断报告：{reportPath}")
            : diagnosticsPayload;
        OpenReportButton.IsEnabled = !string.IsNullOrWhiteSpace(reportPath) && File.Exists(reportPath);
        CopyDiagnosticsButton.IsEnabled = !string.IsNullOrWhiteSpace(_diagnosticsPayload);
        Loaded += OnDialogLoaded;
        Closed += OnDialogClosed;
    }

    public bool SuppressCurrentIssues => SuppressCheckBox.IsChecked == true;

    private void OnDialogLoaded(object sender, RoutedEventArgs e)
    {
        WindowPlacementHelper.EnsureVisible(this);
    }

    private void OnDialogClosed(object? sender, EventArgs e)
    {
        Loaded -= OnDialogLoaded;
        Closed -= OnDialogClosed;
    }

    private void OnContinueClick(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }

    private void OnOpenReportClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_reportPath) || !File.Exists(_reportPath))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(_reportPath) { UseShellExecute = true });
        }
        catch (Exception ex) when (AppGlobalExceptionHandling.IsNonFatal(ex))
        {
            TopmostMessageBox.Show(
                this,
                $"打开诊断报告失败：{ex.Message}",
                "兼容提示",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void OnCopyDiagnosticsClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_diagnosticsPayload))
        {
            return;
        }

        try
        {
            System.Windows.Clipboard.SetText(_diagnosticsPayload);
            ShowCopySuccessFeedback();
        }
        catch (Exception ex) when (AppGlobalExceptionHandling.IsNonFatal(ex))
        {
            TopmostMessageBox.Show(
                this,
                $"复制诊断信息失败：{ex.Message}",
                "兼容提示",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void ShowCopySuccessFeedback()
    {
        CopyDiagnosticsButton.Content = "已复制";
        var timer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(1.5)
        };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            CopyDiagnosticsButton.Content = "复制诊断";
        };
        timer.Start();
    }

    private void OnTitleBarDrag(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.ChangedButton == System.Windows.Input.MouseButton.Left)
        {
            _ = this.SafeDragMove();
        }
    }
}
