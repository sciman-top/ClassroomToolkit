using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Navigation;
using ClassroomToolkit.App.Windowing;

namespace ClassroomToolkit.App.Dialogs;

public partial class AboutDialog : Window
{
    private readonly Action<bool>? _updateAutoCheckChanged;

    public AboutDialog(bool updateAutoCheckEnabled = true, Action<bool>? updateAutoCheckChanged = null)
    {
        InitializeComponent();
        _updateAutoCheckChanged = updateAutoCheckChanged;
        UpdateAutoCheckCheck.IsChecked = updateAutoCheckEnabled;
        UpdateAutoCheckCheck.Checked += OnUpdateAutoCheckChanged;
        UpdateAutoCheckCheck.Unchecked += OnUpdateAutoCheckChanged;
        Loaded += OnDialogLoaded;
        Closed += OnDialogClosed;
    }

    private void OnUpdateAutoCheckChanged(object sender, RoutedEventArgs e)
    {
        _updateAutoCheckChanged?.Invoke(UpdateAutoCheckCheck.IsChecked == true);
    }

    private void OnDialogLoaded(object sender, RoutedEventArgs e)
    {
        WindowPlacementHelper.EnsureVisible(this);
        VersionText.Text = $"版本 {ResolveDisplayVersion()}";
    }

    private void OnDialogClosed(object? sender, EventArgs e)
    {
        UpdateAutoCheckCheck.Checked -= OnUpdateAutoCheckChanged;
        UpdateAutoCheckCheck.Unchecked -= OnUpdateAutoCheckChanged;
        Loaded -= OnDialogLoaded;
        Closed -= OnDialogClosed;
    }

    private void OnRequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        if (IsAllowedExternalUri(e.Uri))
        {
            try
            {
                Process.Start(new ProcessStartInfo(e.Uri!.AbsoluteUri) { UseShellExecute = true });
            }
            catch (Exception ex) when (ClassroomToolkit.App.AppGlobalExceptionHandling.IsNonFatal(ex))
            {
                // 忽略无法打开的链接。
            }
        }
        e.Handled = true;
    }

    internal static bool IsAllowedExternalUri(Uri? uri)
    {
        if (uri == null || !uri.IsAbsoluteUri)
        {
            return false;
        }

        return uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
               || uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
               || uri.Scheme.Equals(Uri.UriSchemeMailto, StringComparison.OrdinalIgnoreCase);
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void OnCopyInfoClick(object sender, RoutedEventArgs e)
    {
        var payload = string.Join(Environment.NewLine, new[]
        {
            "sciman课堂工具箱",
            VersionText.Text,
            "作者：广州番禺王耀强",
            "公众号：sciman逸居",
            "初中物理教研群（323728546）",
            "知乎：https://www.zhihu.com/people/sciman/columns",
            "GitHub：https://github.com/sciman-top/ClassroomToolkit"
        });

        try
        {
            System.Windows.Clipboard.SetText(payload);
            ShowCopySuccessFeedback();
        }
        catch (Exception ex) when (ClassroomToolkit.App.AppGlobalExceptionHandling.IsNonFatal(ex))
        {
            // Ignore clipboard failures in locked environments.
        }
    }

    private void ShowCopySuccessFeedback()
    {
        CopyInfoButton.Content = "已复制";
        var timer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(1.5)
        };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            CopyInfoButton.Content = "复制信息";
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

    private static string ResolveDisplayVersion()
    {
        var assembly = Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();
        var infoVersion = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(infoVersion))
        {
            var plusIndex = infoVersion.IndexOf('+', StringComparison.Ordinal);
            return plusIndex > 0 ? infoVersion[..plusIndex] : infoVersion;
        }

        var version = assembly.GetName().Version;
        return version == null ? "未知" : $"{version.Major}.{version.Minor}.{version.Build}";
    }
}
