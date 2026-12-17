using System;
using System.Diagnostics;
using System.Globalization;

namespace WeTypeImeCompat;

internal sealed class FrameTiming
{
    private static readonly double MillisecondsPerTick = 1000.0 / Stopwatch.Frequency;
    private readonly long startTime;
    private readonly long endTime;
    private readonly long[] intervals;
    private readonly long[] updateCosts;
    private long previousFrame;
    private int count, active;

    internal FrameTiming(nint window, int seconds)
    {
        Window = window;
        startTime = Stopwatch.GetTimestamp() + 5 * Stopwatch.Frequency;
        endTime = startTime + seconds * Stopwatch.Frequency;
        intervals = new long[seconds * 1000];
        updateCosts = new long[intervals.Length];
    }

    internal nint Window { get; }

    internal bool AddFrame(long frame, long updateCost, bool working)
    {
        if (frame < startTime)
            return false;
        if (previousFrame != 0)
        {
            intervals[count] = frame - previousFrame;
            updateCosts[count] = updateCost;
            if (working) active++;
            count++;
        }
        previousFrame = frame;
        return frame >= endTime || count == intervals.Length;
    }

    internal TimingResult? Summarize()
    {
        if (count == 0)
            return null;

        var spikes = 0;
        var slowFrames = 0;
        for (var index = 0; index < count; index++)
        {
            var milliseconds = intervals[index] * MillisecondsPerTick;
            if (milliseconds >= 25) spikes++;
            if (milliseconds >= 33.33) slowFrames++;
        }

        Array.Sort(intervals, 0, count);
        Array.Sort(updateCosts, 0, count);
        var duration = (previousFrame - startTime) * MillisecondsPerTick / 1000;
        return new TimingResult(duration, count, active, count == intervals.Length,
            Percentile(intervals, 0.50), Percentile(intervals, 0.95),
            Percentile(intervals, 0.99), Percentile(intervals, 1),
            spikes, slowFrames, Percentile(updateCosts, 0.99), Percentile(updateCosts, 1));
    }

    private double Percentile(long[] values, double percentile)
        => values[(int)Math.Ceiling(count * percentile) - 1] * MillisecondsPerTick;
}

internal sealed record TimingResult(double Duration, int Count, int Active, bool BufferFull, double P50, double P95,
    double P99, double Max, int Spikes, int SlowFrames, double UpdateP99, double UpdateMax)
{
    internal string Format() => string.Create(CultureInfo.InvariantCulture,
        $"{(BufferFull ? "缓冲区已满" : "完成")} · {Duration:F1} s / {Count} 帧 · 兼容工作 {Active} 帧 · 更新间隔 ms p50/p95/p99/最大 {P50:F2}/{P95:F2}/{P99:F2}/{Max:F2} · ≥25/≥33.33 ms {Spikes}/{SlowFrames} · 插件更新耗时 ms p99/最大 {UpdateP99:F3}/{UpdateMax:F3}");
}
