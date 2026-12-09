using System.Diagnostics.CodeAnalysis;

namespace ClassroomToolkit.Interop.Presentation;

public sealed partial class KeyboardHook : IKeyboardHookHandle
{
    private const int WhKeyboardLl = 13;

    // Performance monitoring
    private const int HookCallbackTimeoutMs = 50;
    private const int ExceptionLogIntervalMs = 30000;

    private readonly HookProc _hookProc;
    private readonly object _lifecycleSync = new();
    private IntPtr _hookId;

    // 实例级并发 Start 防护：无守卫时双重安装会覆盖 _hookId，并把首个钩子句柄
    // 泄漏到 finalizer（公共 API 面，调用方不受仓库内单线程约定保护）。
    private int _startInProgress;
    private bool _leftShiftDown;
    private bool _rightShiftDown;
    private bool _leftCtrlDown;
    private bool _rightCtrlDown;
    private bool _leftAltDown;
    private bool _rightAltDown;
    private VirtualKey? _pendingSuppressedKey;
    private int _callbackExceptionCount;
    private long _lastExceptionLogTick;
    private volatile bool _acceptEvents;
    private volatile bool _disposed;

    public bool IsActive => _hookId != IntPtr.Zero;

    public int LastError { get; private set; }

    public KeyboardHook()
    {
        _hookProc = HookCallback;
    }

    public KeyBinding? TargetBinding { get; set; }

    public bool SuppressWhenMatched { get; set; }

    [SuppressMessage("Design", "CA1003:Use generic event handler instances", Justification = "Action-based event is part of the existing hook adapter contract.")]
    public event Action<KeyBinding>? BindingTriggered;
}
