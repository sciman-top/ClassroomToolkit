using System.Windows;

namespace ClassroomToolkit.App.Windowing;

internal static class WindowPlacementHelper
{
    /// <summary>
    /// 窗口矩形是否仍与虚拟屏（全部显示器的并集，DIP 空间）相交。
    /// 用于多显示器下保护保存的副屏坐标不被主屏工作区钳制覆盖。
    /// </summary>
    public static bool IntersectsWithVirtualScreen(double left, double top, double width, double height)
    {
        var virtualLeft = SystemParameters.VirtualScreenLeft;
        var virtualTop = SystemParameters.VirtualScreenTop;
        var virtualRight = virtualLeft + SystemParameters.VirtualScreenWidth;
        var virtualBottom = virtualTop + SystemParameters.VirtualScreenHeight;

        return left + width > virtualLeft
            && top + height > virtualTop
            && left < virtualRight
            && top < virtualBottom;
    }

    public static double ResolveDimension(double actualDimension, double explicitDimension)
    {
        if (double.IsFinite(actualDimension) && actualDimension > 0)
        {
            return actualDimension;
        }

        return double.IsFinite(explicitDimension) && explicitDimension > 0
            ? explicitDimension
            : 0;
    }

    public static void EnsureVisible(Window window)
    {
        if (window == null)
        {
            return;
        }
        var left = SystemParameters.VirtualScreenLeft;
        var top = SystemParameters.VirtualScreenTop;
        var right = left + SystemParameters.VirtualScreenWidth;
        var bottom = top + SystemParameters.VirtualScreenHeight;
        var windowWidth = ResolveDimension(window.ActualWidth, window.Width);
        var windowHeight = ResolveDimension(window.ActualHeight, window.Height);

        if (window.Left < left)
        {
            window.Left = left;
        }
        if (window.Top < top)
        {
            window.Top = top;
        }
        if (window.Left + windowWidth > right)
        {
            window.Left = Math.Max(left, right - windowWidth);
        }
        if (window.Top + windowHeight > bottom)
        {
            window.Top = Math.Max(top, bottom - windowHeight);
        }
    }

    public static void CenterOnVirtualScreen(Window window)
    {
        if (window == null)
        {
            return;
        }
        var left = SystemParameters.VirtualScreenLeft;
        var top = SystemParameters.VirtualScreenTop;
        var width = SystemParameters.VirtualScreenWidth;
        var height = SystemParameters.VirtualScreenHeight;
        var windowWidth = ResolveDimension(window.ActualWidth, window.Width);
        var windowHeight = ResolveDimension(window.ActualHeight, window.Height);

        window.Left = left + Math.Max(0, (width - windowWidth) / 2);
        window.Top = top + Math.Max(0, (height - windowHeight) / 2);
        EnsureVisible(window);
    }
}
