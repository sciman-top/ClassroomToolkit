using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using ClassroomToolkit.Interop.Utilities;

namespace ClassroomToolkit.Interop.Presentation;

public sealed partial class Win32PresentationResolver
{
    // 演示态轮询与每次翻页注入都会在 UI 线程做全量窗口扫描，逐窗口查询进程名
    // （开进程句柄、读镜像名，已退出 pid 还抛异常）是主要热点。进程名与 pid 短期内
    // 稳定，用短 TTL 缓存消除重复查询；TTL 同时限制 pid 复用后名称短暂失真的窗口。
    private const double ProcessNameCacheTtlSeconds = 10;
    private static readonly ConcurrentDictionary<uint, (string Name, DateTime FetchedUtc)> ProcessNameCache = new();
    private static List<string> BuildClassNames(IntPtr hwnd)
    {
        var names = new List<string>();
        AddClassName(names, hwnd);
        var root = NativeMethods.GetAncestor(hwnd, NativeMethods.GaRoot);
        if (root != IntPtr.Zero && root != hwnd)
        {
            AddClassName(names, root);
        }
        return names;
    }

    private static PresentationWindowInfo BuildWindowInfo(IntPtr hwnd)
    {
        var classNames = BuildClassNames(hwnd);
        var processId = GetProcessId(hwnd);
        var processName = GetProcessName(processId);
        return new PresentationWindowInfo(processId, processName, classNames);
    }

    private static bool HasCaption(IntPtr hwnd)
    {
        var style = NativeMethods.GetWindowLong(hwnd, NativeMethods.GwlStyle);
        return (style & NativeMethods.WsCaption) != 0;
    }

    private static bool IsFullscreenWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return false;
        }
        if (!NativeMethods.GetWindowRect(hwnd, out var rect))
        {
            return false;
        }
        var monitor = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MonitorDefaultToNearest);
        if (monitor == IntPtr.Zero)
        {
            return false;
        }
        var info = new NativeMethods.MonitorInfo
        {
            Size = Marshal.SizeOf<NativeMethods.MonitorInfo>()
        };
        if (!NativeMethods.GetMonitorInfo(monitor, ref info))
        {
            return false;
        }

        // PowerPoint slideshow/annotation surfaces may keep a small non-client margin.
        // A wider tolerance avoids dropping valid fullscreen candidates in pen mode.
        const int tolerance = 16;
        return Math.Abs(rect.Left - info.Monitor.Left) <= tolerance
               && Math.Abs(rect.Top - info.Monitor.Top) <= tolerance
               && Math.Abs(rect.Right - info.Monitor.Right) <= tolerance
               && Math.Abs(rect.Bottom - info.Monitor.Bottom) <= tolerance;
    }

    private static void AddClassName(List<string> list, IntPtr hwnd)
    {
        var buffer = ArrayPool<char>.Shared.Rent(NativeMethods.MaxClassName);
        try
        {
            var length = NativeMethods.GetClassName(hwnd, buffer, NativeMethods.MaxClassName);
            if (length <= 0)
            {
                return;
            }
            var name = new string(buffer, 0, length);
            if (!string.IsNullOrWhiteSpace(name))
            {
                list.Add(name);
            }
        }
        finally
        {
            ArrayPool<char>.Shared.Return(buffer);
        }
    }

    private static uint GetProcessId(IntPtr hwnd)
    {
        var threadId = NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
        return threadId == 0 ? 0u : pid;
    }

    private static string GetProcessName(uint processId)
    {
        if (processId == 0)
        {
            return string.Empty;
        }

        var nowUtc = DateTime.UtcNow;
        if (ProcessNameCache.TryGetValue(processId, out var cached)
            && (nowUtc - cached.FetchedUtc).TotalSeconds < ProcessNameCacheTtlSeconds)
        {
            return cached.Name;
        }

        // TTL 过期与已退出进程条目不主动驱逐会随常驻运行累积（每日数十、周级 KB）；
        // 借刷新时机顺带清扫，成本摊销在已发生的枚举路径上。
        if (!ProcessNameCache.IsEmpty && (nowUtc - _processNameCacheLastSweepUtc).TotalMinutes >= 10)
        {
            _processNameCacheLastSweepUtc = nowUtc;
            foreach (var staleKey in ProcessNameCache
                .Where(pair => (nowUtc - pair.Value.FetchedUtc).TotalSeconds >= ProcessNameCacheTtlSeconds)
                .Select(pair => pair.Key)
                .ToArray())
            {
                ProcessNameCache.TryRemove(staleKey, out _);
            }
        }

        var name = QueryProcessName(processId);
        ProcessNameCache[processId] = (name, nowUtc);
        return name;
    }

    private static DateTime _processNameCacheLastSweepUtc = DateTime.MinValue;

    private static string QueryProcessName(uint processId)
    {
        try
        {
            using var process = Process.GetProcessById((int)processId);
            return process.ProcessName + ".exe";
        }
        catch (Exception ex) when (InteropExceptionFilterPolicy.IsNonFatal(ex))
        {
            return string.Empty;
        }
    }
}
