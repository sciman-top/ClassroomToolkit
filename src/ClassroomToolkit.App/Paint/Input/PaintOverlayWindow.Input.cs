using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Globalization;
using System.Diagnostics;
using ClassroomToolkit.App.Ink;
using ClassroomToolkit.App.Paint.Brushes;
using ClassroomToolkit.App.Photos;
using ClassroomToolkit.App.Session;
using ClassroomToolkit.App.Windowing;
using WpfPoint = System.Windows.Point;

namespace ClassroomToolkit.App.Paint;

public partial class PaintOverlayWindow
{
    private StylusSampleTimestampState _stylusSampleTimestampState = StylusSampleTimestampState.Default;

    private bool IsWithinPhotoControls(DependencyObject? source)
    {
        if (source == null)
        {
            return false;
        }
        // Any visual under the photo control layer should not trigger drawing/panning hit logic.
        return IsDescendantOf(source, PhotoControlLayer) ||
               IsDescendantOf(source, PhotoLoadingOverlay);
    }

    private static bool IsDescendantOf(DependencyObject? source, DependencyObject? ancestor)
    {
        while (source != null)
        {
            if (ReferenceEquals(source, ancestor))
            {
                return true;
            }
            source = VisualTreeHelper.GetParent(source);
        }
        return false;
    }

    private bool ShouldIgnoreInputFromPhotoControls(DependencyObject? source)
    {
        return _photoModeActive && IsWithinPhotoControls(source);
    }

    private static bool IsPhotoNavigationKey(Key key, out int direction)
    {
        direction = 0;
        if (key == Key.Right || key == Key.Down || key == Key.PageDown || key == Key.Space || key == Key.Enter)
        {
            direction = 1;
            return true;
        }
        if (key == Key.Left || key == Key.Up || key == Key.PageUp)
        {
            direction = -1;
            return true;
        }
        return false;
    }

    private BrushInputSample CreateStylusInputSample(StylusPoint stylusPoint)
    {
        return CreateStylusInputSample(stylusPoint, Stopwatch.GetTimestamp());
    }

    private BrushInputSample CreateStylusInputSample(StylusPoint stylusPoint, long timestampTicks)
    {
        if (timestampTicks <= 0)
        {
            timestampTicks = Stopwatch.GetTimestamp();
        }
        var position = new WpfPoint(stylusPoint.X, stylusPoint.Y);
        var orientation = StylusOrientationResolver.Resolve(stylusPoint);
        if (!_stylusPressureAnalyzer.TryResolve(
                stylusPoint.PressureFactor,
                _stylusPseudoPressureLowThreshold,
                _stylusPseudoPressureHighThreshold,
                ResolveStylusPressureGamma(_classroomWritingMode),
                out var pressure))
        {
            // Some classroom all-in-one touch devices report fixed 0/1 pseudo-pressure.
            // Treat as unavailable to keep velocity model stable.
            BrushInputLatencyTelemetry.CountStylusPressureSample(pressureAvailable: false);
            return BrushInputSample.CreatePointer(
                position,
                timestampTicks,
                orientation.AzimuthRadians,
                orientation.AltitudeRadians,
                orientation.TiltXRadians,
                orientation.TiltYRadians);
        }

        BrushInputLatencyTelemetry.CountStylusPressureSample(pressureAvailable: true);
        pressure = _stylusPressureCalibrator.Calibrate(pressure, _stylusPressureAnalyzer.Profile);
        if (_stylusDeviceAdaptiveProfiler.Observe(timestampTicks, _stylusPressureAnalyzer.Profile))
        {
            if (_strokeInProgress)
            {
                _pendingAdaptiveRendererRefresh = true;
            }
            else
            {
                EnsureActiveRenderer(force: true);
            }
            _brushPredictionHorizonMs = _stylusDeviceAdaptiveProfiler.CurrentProfile.PredictionHorizonMs;
        }

        return BrushInputSample.CreateStylus(
            position,
            timestampTicks,
            pressure,
            orientation.AzimuthRadians,
            orientation.AltitudeRadians,
            orientation.TiltXRadians,
            orientation.TiltYRadians);
    }

    private bool CapturePointerInput()
    {
        var mouseCaptured = SafeActionExecutionExecutor.TryExecute(
            () => OverlayRoot.CaptureMouse(),
            fallback: false,
            onFailure: ex => Debug.WriteLine(
                $"[PaintOverlay] mouse capture failed: {ex.GetType().Name} - {ex.Message}"));
        var stylusCaptured = SafeActionExecutionExecutor.TryExecute(
            () => Stylus.Capture(OverlayRoot, CaptureMode.Element),
            fallback: false,
            onFailure: ex => Debug.WriteLine(
                $"[PaintOverlay] stylus capture failed: {ex.GetType().Name} - {ex.Message}"));
        var captured = mouseCaptured || stylusCaptured;
        PaintModeManager.Instance.IsDrawing = captured;
        if (!captured)
        {
            Debug.WriteLine("[PaintOverlay] pointer capture unavailable; canceling input operation");
        }

        return captured;
    }

    private void ReleasePointerInput()
    {
        // Guard against synchronous LostMouseCapture/LostStylusCapture events
        // raised during an intentional release (e.g., after committing the first
        // edge of a multi-step Triangle draft on pointer-up).
        var previousCleanupInProgress = _pointerCleanupInProgress;
        _pointerCleanupInProgress = true;
        try
        {
            SafeActionExecutionExecutor.TryExecute(
                () =>
                {
                    if (OverlayRoot.IsMouseCaptured)
                    {
                        OverlayRoot.ReleaseMouseCapture();
                    }
                },
                ex => Debug.WriteLine($"[PaintOverlay] mouse capture release failed: {ex.GetType().Name} - {ex.Message}"));

            SafeActionExecutionExecutor.TryExecute(
                () =>
                {
                    if (OverlayRoot.IsStylusCaptured)
                    {
                        Stylus.Capture(OverlayRoot, CaptureMode.None);
                    }
                },
                ex => Debug.WriteLine($"[PaintOverlay] stylus capture release failed: {ex.GetType().Name} - {ex.Message}"));
        }
        finally
        {
            _pointerCleanupInProgress = previousCleanupInProgress;
            // The global drawing latch must be cleared even when WPF has already
            // torn down one of the captures during window close/deactivation.
            PaintModeManager.Instance.IsDrawing = false;
        }
    }

}
