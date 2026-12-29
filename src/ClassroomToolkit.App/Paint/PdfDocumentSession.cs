using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Windows.Media.Imaging;
using ClassroomToolkit.App.Photos;
using WpfSize = System.Windows.Size;

namespace ClassroomToolkit.App.Paint;

/// <summary>
/// Owns the current PDF document and its synchronized rendered-page cache.
/// </summary>
internal sealed class PdfDocumentSession : IDisposable
{
    private const long CacheMaxBytes = PhotoDocumentRuntimeDefaults.PdfCacheMaxBytes;

    private readonly object _renderGate = new();
    private readonly Dictionary<int, BitmapSource> _pageCache = new();
    private readonly LinkedList<int> _pageOrder = new();
    private readonly ConcurrentDictionary<int, WpfSize> _pageSizeCache = new();
    private volatile HashSet<int> _pinnedPages = [];
    private IPdfDocumentHost? _document;
    private int _pageCount;
    private long _cacheCurrentBytes;

    public int PageCount => Volatile.Read(ref _pageCount);

    public bool HasDocument => PageCount > 0;

    public void SetDocument(IPdfDocumentHost document, int pageCount)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pageCount);

        lock (_renderGate)
        {
            var previousDocument = _document;
            _document = document;
            ClearPageStateUnsafe();
            Volatile.Write(ref _pageCount, pageCount);
            if (!ReferenceEquals(previousDocument, document))
            {
                previousDocument?.Dispose();
            }
        }
    }

    public void Close()
    {
        lock (_renderGate)
        {
            var document = _document;
            _document = null;
            Volatile.Write(ref _pageCount, 0);
            ClearPageStateUnsafe();
            document?.Dispose();
        }
    }

    public bool TryGetCachedPageBitmap(
        int pageIndex,
        out BitmapSource? bitmap,
        int tryEnterTimeoutMs = PhotoDocumentRuntimeDefaults.PdfCacheTryEnterTimeoutMs)
    {
        bitmap = null;
        if (!Monitor.TryEnter(_renderGate, Math.Max(0, tryEnterTimeoutMs)))
        {
            return false;
        }

        try
        {
            if (_document == null || _pageCount <= 0)
            {
                return false;
            }

            var safeIndex = Math.Clamp(pageIndex, 1, _pageCount);
            if (!_pageCache.TryGetValue(safeIndex, out var cached))
            {
                return false;
            }

            TouchPageUnsafe(safeIndex);
            bitmap = cached;
            return true;
        }
        finally
        {
            Monitor.Exit(_renderGate);
        }
    }

    public bool TryGetPageSize(int pageIndex, out WpfSize size)
    {
        size = default;
        var pageCount = Volatile.Read(ref _pageCount);
        if (pageCount <= 0)
        {
            return false;
        }

        var safeIndex = Math.Clamp(pageIndex, 1, pageCount);
        if (_pageSizeCache.TryGetValue(safeIndex, out size))
        {
            return size.Width > 0 && size.Height > 0;
        }

        if (!Monitor.TryEnter(_renderGate, millisecondsTimeout: 0))
        {
            return false;
        }

        try
        {
            if (_document == null || _pageCount <= 0)
            {
                return false;
            }

            safeIndex = Math.Clamp(pageIndex, 1, _pageCount);
            if (_pageSizeCache.TryGetValue(safeIndex, out size))
            {
                return size.Width > 0 && size.Height > 0;
            }

            if (!_document.TryGetPageSize(safeIndex, out var sizeInPoints))
            {
                return false;
            }

            size = new WpfSize(sizeInPoints.Width * 96.0 / 72.0, sizeInPoints.Height * 96.0 / 72.0);
            if (size.Width > 0 && size.Height > 0)
            {
                _pageSizeCache[safeIndex] = size;
                return true;
            }

            return false;
        }
        finally
        {
            Monitor.Exit(_renderGate);
        }
    }

    public BitmapSource? GetPageBitmap(int pageIndex, double dpi)
    {
        lock (_renderGate)
        {
            return GetOrRenderPageUnsafe(pageIndex, dpi);
        }
    }

    /// <summary>
    /// 有界等待版：渲染门被后台预取持有时最多等 tryEnterTimeoutMs，
    /// 超时返回 null 交由既有异步通道（BeginPdfPageRender/预取回调）补图，
    /// 避免交互切换兜底在 UI 线程无界等待他人的渲染。
    /// </summary>
    public BitmapSource? TryGetPageBitmapBounded(int pageIndex, double dpi, int tryEnterTimeoutMs)
    {
        if (!Monitor.TryEnter(_renderGate, Math.Max(0, tryEnterTimeoutMs)))
        {
            return null;
        }

        try
        {
            return GetOrRenderPageUnsafe(pageIndex, dpi);
        }
        finally
        {
            Monitor.Exit(_renderGate);
        }
    }

    public bool TryPrefetchPage(
        int pageIndex,
        double dpi,
        int tryEnterTimeoutMs,
        Func<bool> isRequestCurrent)
    {
        ArgumentNullException.ThrowIfNull(isRequestCurrent);
        if (!Monitor.TryEnter(_renderGate, Math.Max(0, tryEnterTimeoutMs)))
        {
            return false;
        }

        try
        {
            if (!isRequestCurrent())
            {
                return false;
            }

            if (pageIndex < 1 || pageIndex > _pageCount)
            {
                return false;
            }

            return GetOrRenderPageUnsafe(pageIndex, dpi) != null;
        }
        finally
        {
            Monitor.Exit(_renderGate);
        }
    }

    public void SetPinnedPages(IEnumerable<int> pageIndexes)
    {
        ArgumentNullException.ThrowIfNull(pageIndexes);

        var pageCount = Volatile.Read(ref _pageCount);
        var nextPinned = new HashSet<int>();
        foreach (var pageIndex in pageIndexes)
        {
            if (pageIndex >= 1 && pageIndex <= pageCount)
            {
                nextPinned.Add(pageIndex);
            }
        }

        // 不可变集合引用原子替换：避免 UI 线程在跨页渲染热路径中争用 _renderGate。
        _pinnedPages = nextPinned;
    }

    public void Dispose() => Close();

    private BitmapSource? GetOrRenderPageUnsafe(int pageIndex, double dpi)
    {
        if (_document == null || _pageCount <= 0)
        {
            return null;
        }

        var safeIndex = Math.Clamp(pageIndex, 1, _pageCount);
        if (_pageCache.TryGetValue(safeIndex, out var cached))
        {
            TouchPageUnsafe(safeIndex);
            return cached;
        }

        var rendered = _document.RenderPage(safeIndex, dpi);
        if (rendered == null)
        {
            return null;
        }

        _pageCache[safeIndex] = rendered;
        _cacheCurrentBytes += EstimateBitmapBytes(rendered);
        TouchPageUnsafe(safeIndex);
        TrimPageCacheUnsafe();
        return rendered;
    }

    private void TouchPageUnsafe(int pageIndex)
    {
        var node = _pageOrder.Find(pageIndex);
        if (node != null)
        {
            _pageOrder.Remove(node);
        }

        _pageOrder.AddLast(pageIndex);
    }

    private void TrimPageCacheUnsafe()
    {
        var pinnedPages = _pinnedPages;
        while (_pageOrder.Count > PhotoDocumentRuntimeDefaults.PdfCacheLimit
            || _cacheCurrentBytes > CacheMaxBytes)
        {
            var node = _pageOrder.First;
            while (node != null && pinnedPages.Contains(node.Value))
            {
                node = node.Next;
            }

            if (node == null)
            {
                break;
            }

            if (_pageCache.TryGetValue(node.Value, out var bitmap))
            {
                _cacheCurrentBytes -= EstimateBitmapBytes(bitmap);
            }

            _pageOrder.Remove(node);
            _pageCache.Remove(node.Value);
        }

        Debug.WriteLine($"[PdfCache] Count: {_pageOrder.Count}, Bytes: {_cacheCurrentBytes / 1024 / 1024}MB");
    }

    private void ClearPageStateUnsafe()
    {
        _pageCache.Clear();
        _pageOrder.Clear();
        _pageSizeCache.Clear();
        _pinnedPages = [];
        _cacheCurrentBytes = 0;
    }

    private static long EstimateBitmapBytes(BitmapSource bitmap)
    {
        var bytesPerPixel = (bitmap.Format.BitsPerPixel + 7) / 8;
        return (long)bitmap.PixelWidth * bitmap.PixelHeight * bytesPerPixel;
    }
}
