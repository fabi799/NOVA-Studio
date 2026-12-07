using System;

namespace Nova;

/// <summary>
/// Monotonic frame and UI tick cadence scheduler separating UI preview, animation/smoothing,
/// gaming throttling, and USB transmission limits without artificial 4 FPS caps.
/// </summary>
public static class FrameScheduler
{
    public const int MinFrameIntervalMs = 16;
    public const int IdleHiddenTickMs = 2000;

    public static int ComputeMinFrameIntervalMs(
        PerformanceOptions options,
        bool visible,
        bool usbActive,
        bool animated,
        bool smoothing,
        bool gaming)
    {
        int renderHz = Math.Clamp(options.RenderHz, 1, 60);
        int sendHz = Math.Clamp(options.SendHz, 1, 30);

        if (!visible && usbActive)
        {
            if (animated || smoothing)
            {
                int effectiveFps = Math.Clamp(Math.Min(sendHz, Math.Min(renderHz, options.Fps(gaming))), 1, 30);
                return Math.Max(MinFrameIntervalMs, 1000 / effectiveFps);
            }
            return Math.Max(MinFrameIntervalMs, 1000 / sendHz);
        }

        if (animated || smoothing)
        {
            int effectiveFps = Math.Clamp(Math.Min(renderHz, options.Fps(gaming)), 1, 60);
            return Math.Max(MinFrameIntervalMs, 1000 / effectiveFps);
        }

        return Math.Max(MinFrameIntervalMs, 1000 / renderHz);
    }

    public static int ComputeTickIntervalMs(
        PerformanceOptions options,
        bool visible,
        bool usbActive,
        bool simSensors,
        bool animated,
        bool smoothing,
        bool gaming,
        bool isEditor)
    {
        if (!visible)
        {
            if (!usbActive && !simSensors)
            {
                return IdleHiddenTickMs;
            }
            if (animated || smoothing)
            {
                int minFrame = ComputeMinFrameIntervalMs(options, visible: false, usbActive: usbActive, animated: animated, smoothing: smoothing, gaming: gaming);
                return Math.Clamp(minFrame, MinFrameIntervalMs, 250);
            }
            return (PerformanceOptions.IsEfficiencyProfile(options.Profile) || gaming) ? 1000 : 500;
        }

        if (animated || smoothing)
        {
            int minFrame = ComputeMinFrameIntervalMs(options, visible: true, usbActive: usbActive, animated: animated, smoothing: smoothing, gaming: gaming);
            return Math.Clamp(minFrame, MinFrameIntervalMs, 250);
        }

        return isEditor ? 125 : 500;
    }
}
