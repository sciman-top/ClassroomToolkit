using System.Windows;
using System.Windows.Threading;
using ClassroomToolkit.App.Windowing;

namespace ClassroomToolkit.App.RollCall;

public partial class RollCallGroupOverlayWindow : Window
{
    private readonly DispatcherTimer _autoCloseTimer;
    private bool _isPersistent;

    public RollCallGroupOverlayWindow()
    {
        InitializeComponent();
        _autoCloseTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(2.5)
        };
        _autoCloseTimer.Tick += OnAutoCloseTimerTick;
        Closed += OnOverlayClosed;

        Left = 0;
        Top = 0;
    }

    private void OnAutoCloseTimerTick(object? sender, EventArgs e)
    {
        _autoCloseTimer.Stop();
        if (!_isPersistent)
        {
            Hide();
        }
    }

    private void OnOverlayClosed(object? sender, EventArgs e)
    {
        _autoCloseTimer.Stop();
        _autoCloseTimer.Tick -= OnAutoCloseTimerTick;
        Closed -= OnOverlayClosed;
    }

    public void ShowGroup(string groupName, bool persistent = false)
    {
        _isPersistent = persistent;
        GroupNameText.Text = groupName ?? "全部";

        Left = SystemParameters.WorkArea.Left + 16;
        Top = SystemParameters.WorkArea.Top + 16;

        if (persistent)
        {
            // 持久显示模式：先停止可能仍在运行的淡出动画，再设为完全不透明
            _autoCloseTimer.Stop();
            if (Resources["FadeStoryboard"] is System.Windows.Media.Animation.Storyboard activeStoryboard)
            {
                activeStoryboard.Stop(this);
            }
            OverlayBorder.BeginAnimation(OpacityProperty, null);
            OverlayBorder.Opacity = 1;
            Show();
            WindowTopmostExecutor.ApplyNoActivate(this, enabled: true, enforceZOrder: true);
        }
        else
        {
            // 短暂弹窗模式：播放淡入淡出动画后自动关闭
            _autoCloseTimer.Stop();
            _autoCloseTimer.Start();

            if (Resources["FadeStoryboard"] is System.Windows.Media.Animation.Storyboard storyboard)
            {
                storyboard.Stop(this);
                storyboard.Begin(this, isControllable: true);
            }

            Show();
            WindowTopmostExecutor.ApplyNoActivate(this, enabled: true, enforceZOrder: true);
        }
    }

    public void UpdateGroup(string groupName)
    {
        GroupNameText.Text = groupName ?? "全部";
    }

    public void HideGroup()
    {
        _isPersistent = false;
        _autoCloseTimer.Stop();
        Hide();
    }
}
