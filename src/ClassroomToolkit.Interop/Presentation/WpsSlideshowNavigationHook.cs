using System.Diagnostics.CodeAnalysis;
using System.Threading;
using ClassroomToolkit.Interop;
using ClassroomToolkit.Interop.Utilities;

namespace ClassroomToolkit.Interop.Presentation;

public sealed partial class WpsSlideshowNavigationHook : IDisposable
{
    private const int WhKeyboardLl = 13;
    private const int WhMouseLl = 14;
    private const int HcAction = 0;

    private const int HookCallbackTimeoutMs = 50;
    private const int MaxHookRetries = 3;
    private const int ExceptionLogIntervalMs = 30000;

    private readonly HookProc _keyboardProc;
    private readonly HookProc _mouseProc;
    private readonly Action<string, Action, Action<Exception>?> _queueBackgroundWork;
    private readonly object _lifecycleSync = new();
    private IntPtr _keyboardHook;
    private IntPtr _mouseHook;
    private volatile HashSet<VirtualKey> _suppressedKeyboardKeys = [];
    private volatile HashSet<IntPtr> _authorizedInputWindows = [];
    private volatile bool _interceptEnabled;
    private volatile bool _blockOnly;
    private volatile bool _interceptKeyboard = true;
    private volatile bool _interceptWheel = true;
    private volatile bool _emitWheelOnBlock = true;
    private volatile bool _consumeAuthorizedInput;
    private int _callbackExceptionCount;
    private long _lastExceptionLogTick;
    private int _dispatchGeneration;
    private int _lifecycleGeneration;
    private volatile bool _disposed;
    private int _lastError;
    public int LastError
    {
        get => Volatile.Read(ref _lastError);
        private set => Volatile.Write(ref _lastError, value);
    }
    private readonly HashSet<VirtualKey> _allowedKeys = new()
    {
        VirtualKey.Up,
        VirtualKey.Down,
        VirtualKey.Left,
        VirtualKey.Right,
        VirtualKey.PageUp,
        VirtualKey.PageDown,
        VirtualKey.Space,
        VirtualKey.Enter
    };

    public WpsSlideshowNavigationHook()
        : this(InteropBackgroundDispatchExecutor.Queue)
    {
    }

    internal WpsSlideshowNavigationHook(Action<string, Action, Action<Exception>?> queueBackgroundWork)
    {
        _queueBackgroundWork = queueBackgroundWork ?? throw new ArgumentNullException(nameof(queueBackgroundWork));
        _keyboardProc = KeyboardProc;
        _mouseProc = MouseProc;
    }

    [SuppressMessage("Design", "CA1003:Use generic event handler instances", Justification = "Action-based event is part of the existing hook adapter contract.")]
    public event Action<int, string>? NavigationRequested;

    [SuppressMessage("Design", "CA1003:Use generic event handler instances", Justification = "Action-based event is part of the existing hook adapter contract.")]
    public event Action<WpsNavigationRequest>? NavigationRequestCaptured;

    [SuppressMessage(
        "Performance",
        "CA1822:Mark members as static",
        Justification = "Kept as instance member for compatibility with existing IWpsNavHookClient adapter contract.")]
    public bool Available => OperatingSystem.IsWindows();
    public bool IsActive
    {
        get
        {
            lock (_lifecycleSync)
            {
                return IsActiveUnsafe();
            }
        }
    }

    public void SetInterceptEnabled(bool enabled) => _interceptEnabled = enabled;

    public void SetBlockOnly(bool enabled) => _blockOnly = enabled;

    public void SetInterceptKeyboard(bool enabled) => _interceptKeyboard = enabled;

    public void SetInterceptWheel(bool enabled) => _interceptWheel = enabled;

    public void SetEmitWheelOnBlock(bool enabled) => _emitWheelOnBlock = enabled;

    public void SetConsumeAuthorizedInput(bool enabled) => _consumeAuthorizedInput = enabled;

    public void SetAuthorizedInputWindows(IEnumerable<IntPtr>? windows)
    {
        _authorizedInputWindows = windows?
            .Where(window => window != IntPtr.Zero)
            .ToHashSet()
            ?? [];
    }

    public void SetSuppressedKeyboardKeys(IEnumerable<VirtualKey>? keys)
    {
        _suppressedKeyboardKeys = keys?
            .Where(key => key != VirtualKey.None)
            .ToHashSet()
            ?? [];
    }

    private bool IsActiveUnsafe()
    {
        return _keyboardHook != IntPtr.Zero || _mouseHook != IntPtr.Zero;
    }

    private bool IsKeyboardKeySuppressed(VirtualKey key)
    {
        return _suppressedKeyboardKeys.Contains(key);
    }

    private bool IsAuthorizedInputForeground()
    {
        if (!_consumeAuthorizedInput || !OperatingSystem.IsWindows())
        {
            return false;
        }

        var foregroundWindow = NativeMethods.GetForegroundWindow();
        if (foregroundWindow == IntPtr.Zero)
        {
            return false;
        }

        return _authorizedInputWindows.Contains(foregroundWindow);
    }
}
