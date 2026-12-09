using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

namespace ClassroomToolkit.Infra.Logging;

public class FileLoggerProvider : ILoggerProvider
{
    private readonly record struct LogQueueItem(DateTime Timestamp, string Message);
    private const int LogQueueCapacity = 8192;
    private const int QueueBatchSize = 64;
    private const int QueueDrainTimeoutMs = 3000;
    private const int QueueCancelGraceTimeoutMs = 1000;
    private const int LogAppendRetryCount = 1;
    private const int LogAppendRetryDelayMs = 100;
    private const long MaxDailyLogFileBytes = 50L * 1024 * 1024;

    private readonly string _logDirectory;
    private readonly Func<DateTime> _nowProvider;
    private readonly bool _resetExistingLogsOnStartup;
    private readonly LogRetentionOptions _retentionOptions;
    private readonly DateTime? _retentionNow;
    private readonly ConcurrentDictionary<string, FileLogger> _loggers = new();
    private readonly BlockingCollection<LogQueueItem> _messageQueue = new(LogQueueCapacity);
    private readonly HashSet<string> _dailyLimitReachedPaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly Task _processQueueTask;
    private readonly CancellationTokenSource _cancellationTokenSource = new();
    private int _disposeState;
    private int _queueResourcesDisposed;
    private long _droppedMessageCount;
    private DateTime _lastRetentionCheckedDate;

    public FileLoggerProvider(
        string logDirectory,
        Func<DateTime>? nowProvider = null,
        bool resetExistingLogsOnStartup = false,
        LogRetentionOptions? retentionOptions = null,
        DateTime? retentionNow = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logDirectory);
        _logDirectory = logDirectory;
        _nowProvider = nowProvider ?? (() => DateTime.Now);
        _resetExistingLogsOnStartup = resetExistingLogsOnStartup;
        _retentionOptions = retentionOptions ?? new LogRetentionOptions();
        _retentionNow = retentionNow;
        try
        {
            if (!Directory.Exists(_logDirectory))
            {
                Directory.CreateDirectory(_logDirectory);
            }
        }
        catch (Exception ex) when (InfraExceptionFilterPolicy.IsNonFatal(ex))
        {
            // 日志目录不可用（权限/只读盘/杀软锁定）时降级为无文件日志，不阻断依赖注入与启动。
            Debug.WriteLine($"[FileLoggerProvider] log directory unavailable: {ex.Message}");
        }
        TryResetSessionLogs();
        TryApplyRetention();
        _lastRetentionCheckedDate = ResolveRetentionReferenceTime().Date;

        _processQueueTask = Task.Factory.StartNew(
            ProcessQueue,
            _cancellationTokenSource.Token,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);
    }

    public ILogger CreateLogger(string categoryName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(categoryName);
        return _loggers.GetOrAdd(categoryName, name => new FileLogger(name, this));
    }

    internal DateTime GetCurrentTime()
    {
        try
        {
            return _nowProvider();
        }
        catch (Exception ex) when (InfraExceptionFilterPolicy.IsNonFatal(ex))
        {
            return DateTime.Now;
        }
    }

    internal void EnqueueMessage(DateTime timestamp, string message)
    {
        try
        {
            if (Volatile.Read(ref _disposeState) != 0
                || _cancellationTokenSource.IsCancellationRequested
                || _messageQueue.IsAddingCompleted)
            {
                return;
            }

            if (!_messageQueue.TryAdd(new LogQueueItem(timestamp, message)))
            {
                var dropped = Interlocked.Increment(ref _droppedMessageCount);
                if ((dropped & 0x3F) == 1)
                {
                    Debug.WriteLine($"[FileLoggerProvider] Queue full. Dropped log messages={dropped}.");
                }
            }
        }
        catch (Exception ex) when (InfraExceptionFilterPolicy.IsNonFatal(ex))
        {
            // Ignore queue-close races during shutdown.
        }
    }

    private void ProcessQueue()
    {
        try
        {
            foreach (var item in _messageQueue.GetConsumingEnumerable(_cancellationTokenSource.Token))
            {
                try
                {
                    var batch = BuildQueueBatch(item);
                    FlushBatch(batch);
                }
                catch (Exception ex) when (InfraExceptionFilterPolicy.IsNonFatal(ex))
                {
                    Debug.WriteLine($"[FileLoggerProvider] Flush batch failed: {ex.GetType().Name} - {ex.Message}");
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Expected during shutdown cancellation.
        }
        catch (ObjectDisposedException)
        {
            // Expected when queue resources are disposed during shutdown races.
        }
        catch (Exception ex) when (InfraExceptionFilterPolicy.IsNonFatal(ex))
        {
            Debug.WriteLine($"[FileLoggerProvider] Queue worker stopped unexpectedly: {ex.GetType().Name} - {ex.Message}");
        }
    }

    private List<LogQueueItem> BuildQueueBatch(LogQueueItem firstItem)
    {
        var batch = new List<LogQueueItem>(QueueBatchSize)
        {
            firstItem
        };

        while (batch.Count < QueueBatchSize && _messageQueue.TryTake(out var queued))
        {
            batch.Add(queued);
        }

        return batch;
    }

    private void FlushBatch(IReadOnlyList<LogQueueItem> batch)
    {
        ArgumentNullException.ThrowIfNull(batch);
        if (batch.Count == 0)
        {
            return;
        }

        TryApplyRetentionOnDayChange(batch[0].Timestamp);

        var groupedLines = new Dictionary<string, StringBuilder>(
            capacity: Math.Min(batch.Count, QueueBatchSize),
            comparer: StringComparer.OrdinalIgnoreCase);
        foreach (var item in batch)
        {
            var path = Path.Combine(_logDirectory, $"app_{item.Timestamp:yyyyMMdd}.log");
            if (!groupedLines.TryGetValue(path, out var builder))
            {
                var initialCapacity = Math.Max(256, item.Message.Length + Environment.NewLine.Length);
                builder = new StringBuilder(capacity: initialCapacity);
                groupedLines[path] = builder;
            }

            builder.Append(item.Message);
            builder.Append(Environment.NewLine);
        }

        foreach (var entry in groupedLines)
        {
            if (_dailyLimitReachedPaths.Contains(entry.Key))
            {
                continue;
            }

            if (IsDailyLogLimitReached(entry.Key))
            {
                _dailyLimitReachedPaths.Add(entry.Key);
                TryAppendWithSingleRetry(
                    entry.Key,
                    $"[FileLoggerProvider] daily log size limit reached ({MaxDailyLogFileBytes / (1024 * 1024)} MiB); further entries suppressed for today.{Environment.NewLine}");
                continue;
            }

            TryAppendWithSingleRetry(entry.Key, entry.Value.ToString());
        }
    }

    private static bool IsDailyLogLimitReached(string path)
    {
        try
        {
            return File.Exists(path) && new FileInfo(path).Length >= MaxDailyLogFileBytes;
        }
        catch (Exception ex) when (InfraExceptionFilterPolicy.IsNonFatal(ex))
        {
            return false;
        }
    }

    private static void TryAppendWithSingleRetry(string path, string content)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                File.AppendAllText(path, content, Encoding.UTF8);
                return;
            }
            catch (Exception ex) when (attempt < LogAppendRetryCount && InfraExceptionFilterPolicy.IsNonFatal(ex))
            {
                // 杀软扫描/备份工具/跨会话双开对日志文件的短暂持锁很常见：
                // 单次短退避重试，避免整批（≤64 条）日志一次丢弃。运行在队列专用线程，不阻塞 UI。
                Debug.WriteLine($"[FileLoggerProvider] Append failed (attempt {attempt + 1}): {ex.Message}");
                Thread.Sleep(LogAppendRetryDelayMs);
            }
            catch (Exception ex) when (InfraExceptionFilterPolicy.IsNonFatal(ex))
            {
                Debug.WriteLine($"[FileLoggerProvider] Append failed permanently: {ex.GetType().Name} - {ex.Message}");
                return;
            }
        }
    }

    private void TryResetSessionLogs()
    {
        if (!_resetExistingLogsOnStartup)
        {
            return;
        }

        try
        {
            foreach (var file in Directory.EnumerateFiles(_logDirectory, "app_*.log", SearchOption.TopDirectoryOnly))
            {
                TryDeleteLogFileBestEffort(file);
            }
        }
        catch (Exception ex) when (InfraExceptionFilterPolicy.IsNonFatal(ex))
        {
            // Best effort cleanup; continue with current session logging.
        }
    }

    private void TryApplyRetention()
    {
        LogRetentionPolicy.TryApply(
            _logDirectory,
            "app_",
            ResolveRetentionReferenceTime(),
            _retentionOptions);
    }

    private void TryApplyRetentionOnDayChange(DateTime itemTimestamp)
    {
        if (itemTimestamp.Date == _lastRetentionCheckedDate)
        {
            return;
        }

        // 保留策略原本只在启动时执行一次：整天不重启的课堂让 app_*.log 持续累积。
        // 跨日后借写盘路径补触发一次清理（每天最多一次），历史文件的过期/超限得以
        // 回收；当日文件在跨日前仍无上限（保留策略按设计跳过当天文件）。失败不阻断
        // 本次写盘。
        _lastRetentionCheckedDate = itemTimestamp.Date;
        try
        {
            TryApplyRetention();
        }
        catch (Exception ex) when (InfraExceptionFilterPolicy.IsNonFatal(ex))
        {
            Debug.WriteLine($"[FileLoggerProvider] cross-day retention failed: {ex.GetType().Name} - {ex.Message}");
        }
    }

    private DateTime ResolveRetentionReferenceTime()
    {
        if (_retentionNow.HasValue)
        {
            return _retentionNow.Value;
        }

        return GetCurrentTime();
    }

    private static void TryDeleteLogFileBestEffort(string filePath)
    {
        try
        {
            File.Delete(filePath);
        }
        catch (Exception ex) when (InfraExceptionFilterPolicy.IsNonFatal(ex))
        {
            // Best effort cleanup; continue with current session logging.
        }
    }

    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (Interlocked.Exchange(ref _disposeState, 1) != 0)
        {
            return;
        }
        if (!disposing)
        {
            return;
        }

        try
        {
            _messageQueue.CompleteAdding();
        }
        catch (Exception ex) when (InfraExceptionFilterPolicy.IsNonFatal(ex))
        {
            Debug.WriteLine($"[FileLoggerProvider] CompleteAdding failed during dispose: {ex.GetType().Name} - {ex.Message}");
        }

        try
        {
            var completed = WaitTaskSafely(_processQueueTask, QueueDrainTimeoutMs);
            if (!completed)
            {
                _cancellationTokenSource.Cancel();
                completed = WaitTaskSafely(_processQueueTask, QueueCancelGraceTimeoutMs);
            }
            if (!completed)
            {
                // Avoid disposing shared queue objects while worker thread is still unwinding.
                _loggers.Clear();
                _ = _processQueueTask.ContinueWith(
                    _ =>
                    {
                        TryWriteDroppedMessageSummary();
                        DisposeQueueResourcesOnce();
                    },
                    CancellationToken.None,
                    TaskContinuationOptions.None,
                    TaskScheduler.Default);
                return;
            }
        }
        catch (Exception ex) when (InfraExceptionFilterPolicy.IsNonFatal(ex))
        {
            Debug.WriteLine($"[FileLoggerProvider] Dispose shutdown wait failed: {ex.GetType().Name} - {ex.Message}");
        }

        TryWriteDroppedMessageSummary();
        DisposeQueueResourcesOnce();
        _loggers.Clear();
    }

    private static bool WaitTaskSafely(Task task, int timeoutMs)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentOutOfRangeException.ThrowIfLessThan(timeoutMs, Timeout.Infinite);

        if (timeoutMs == 0)
        {
            return EvaluateTaskCompletion(task);
        }

        try
        {
            var asyncResult = (IAsyncResult)task;
            // 此句柄由 Task 持有并在后续等待中复用；超时不能释放它，否则取消后的再次等待失效。
            var waitHandle = asyncResult.AsyncWaitHandle;
            if (timeoutMs == Timeout.Infinite)
            {
                waitHandle.WaitOne();
                return EvaluateTaskCompletion(task);
            }

            if (!waitHandle.WaitOne(timeoutMs))
            {
                return false;
            }
        }
        catch (Exception ex) when (InfraExceptionFilterPolicy.IsNonFatal(ex))
        {
            Debug.WriteLine($"[FileLoggerProvider] Queue wait error: {ex.GetType().Name} - {ex.Message}");
            return false;
        }

        return EvaluateTaskCompletion(task);
    }

    private static bool EvaluateTaskCompletion(Task task)
    {
        if (task.IsCompletedSuccessfully)
        {
            return true;
        }

        if (task.IsCanceled)
        {
            Debug.WriteLine("[FileLoggerProvider] Queue wait canceled.");
            return false;
        }

        var failure = task.Exception?.GetBaseException();
        if (failure != null && InfraExceptionFilterPolicy.IsNonFatal(failure))
        {
            Debug.WriteLine($"[FileLoggerProvider] Queue wait failed: {failure.GetType().Name} - {failure.Message}");
        }

        return false;
    }

    private void TryWriteDroppedMessageSummary()
    {
        var dropped = Interlocked.Read(ref _droppedMessageCount);
        if (dropped <= 0)
        {
            return;
        }

        var now = GetCurrentTime();
        var logPath = Path.Combine(_logDirectory, $"app_{now:yyyyMMdd}.log");
        var summaryLine = $"[{now:yyyy-MM-dd HH:mm:ss.fff}] [Warning] [FileLoggerProvider] dropped-log-messages={dropped}";
        try
        {
            File.AppendAllText(logPath, summaryLine + Environment.NewLine, Encoding.UTF8);
        }
        catch (Exception ex) when (InfraExceptionFilterPolicy.IsNonFatal(ex))
        {
            Debug.WriteLine($"[FileLoggerProvider] Drop summary append failed: {ex.GetType().Name} - {ex.Message}");
        }
    }

    private void DisposeQueueResourcesOnce()
    {
        if (Interlocked.Exchange(ref _queueResourcesDisposed, 1) != 0)
        {
            return;
        }

        try
        {
            _cancellationTokenSource.Dispose();
        }
        catch (Exception ex) when (InfraExceptionFilterPolicy.IsNonFatal(ex))
        {
            Debug.WriteLine($"[FileLoggerProvider] CancellationTokenSource dispose failed: {ex.GetType().Name} - {ex.Message}");
        }

        try
        {
            _messageQueue.Dispose();
        }
        catch (Exception ex) when (InfraExceptionFilterPolicy.IsNonFatal(ex))
        {
            Debug.WriteLine($"[FileLoggerProvider] Message queue dispose failed: {ex.GetType().Name} - {ex.Message}");
        }
    }
}

public class FileLogger : ILogger
{
    private static readonly char[] UnsafeLogCharacters = ['\r', '\n', '\0'];
    private readonly string _categoryName;
    private readonly FileLoggerProvider _provider;

    public FileLogger(string categoryName, FileLoggerProvider provider)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(categoryName);
        ArgumentNullException.ThrowIfNull(provider);
        _categoryName = categoryName;
        _provider = provider;
    }

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        ArgumentNullException.ThrowIfNull(formatter);

        if (!IsEnabled(logLevel))
        {
            return;
        }

        string message;
        try
        {
            message = formatter(state, exception);
        }
        catch (Exception ex) when (InfraExceptionFilterPolicy.IsNonFatal(ex))
        {
            return;
        }

        var now = _provider.GetCurrentTime();
        var safeCategory = SanitizeSingleLine(_categoryName);
        var safeMessage = SanitizeSingleLine(message);
        var logRecord = $"[{now:yyyy-MM-dd HH:mm:ss.fff}] [{logLevel}] [{safeCategory}] {safeMessage}";

        if (exception != null)
        {
            logRecord += Environment.NewLine + exception.ToString();
        }

        _provider.EnqueueMessage(now, logRecord);
    }

    private static string SanitizeSingleLine(string value)
    {
        if (string.IsNullOrEmpty(value) || value.IndexOfAny(UnsafeLogCharacters) < 0)
        {
            return value;
        }

        var builder = new StringBuilder(value.Length + 8);
        foreach (var ch in value)
        {
            _ = ch switch
            {
                '\r' => builder.Append("\\r"),
                '\n' => builder.Append("\\n"),
                '\0' => builder.Append("\\0"),
                _ => builder.Append(ch)
            };
        }

        return builder.ToString();
    }
}
