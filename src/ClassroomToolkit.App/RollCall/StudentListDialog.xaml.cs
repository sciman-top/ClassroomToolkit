using System.Globalization;
using System.Windows;
using System.Windows.Media;
using WpfSize = System.Windows.Size;
using ClassroomToolkit.App.Windowing;

namespace ClassroomToolkit.App.RollCall;

public partial class StudentListDialog : Window
{
    private readonly IReadOnlyList<StudentListItem> _students;

    public StudentListDialog(IReadOnlyList<StudentListItem> students)
    {
        InitializeComponent();
        _students = students ?? Array.Empty<StudentListItem>();
        StudentItems.ItemsSource = _students;
        var calledCount = _students.Count(s => s.Called);
        CalledSummaryText.Text = _students.Count == 0
            ? "当前班级暂无学生"
            : $"已点 {calledCount} / 共 {_students.Count} 人";
        Loaded += OnWindowLoaded;
        Closed += OnWindowClosed;
    }

    private void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        // 根据人数自动调整窗口高度
        AdjustWindowSize();

        WindowPlacementHelper.EnsureVisible(this);
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        Loaded -= OnWindowLoaded;
        Closed -= OnWindowClosed;
    }

    /// <summary>
    /// 根据学生人数自动调整窗口大小并居中
    /// </summary>
    private void AdjustWindowSize()
    {
        var workArea = SystemParameters.WorkArea;
        MaxHeight = workArea.Height * 0.92;
        Width = 1120;
        MinWidth = 980;
        UpdateLayout();

        var targetHeight = ActualHeight > 0 ? ActualHeight : Height;
        Left = workArea.Left + (workArea.Width - Width) / 2;
        Top = workArea.Top + Math.Max(0, (workArea.Height - targetHeight) / 2);
    }

    public int? SelectedIndex { get; private set; }

    private void OnStudentClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element && element.DataContext is StudentListItem item)
        {
            SelectedIndex = item.Index;
            DialogResult = true;
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private void OnTitleBarDrag(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.ChangedButton == System.Windows.Input.MouseButton.Left)
        {
            _ = this.SafeDragMove();
        }
    }
}
