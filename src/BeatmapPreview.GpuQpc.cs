using System;
using System.Diagnostics;
using System.Globalization;
using System.Threading;

namespace StutterPro
{
    partial class BeatmapPreview
    {
        const uint GpuQpcWaitTimeout = 258;
        volatile bool _gpuQpcScheduleActive;
        long _gpuQpcInitialDeadline, _gpuQpcRequestDeadline;
        int _gpuQpcStarts, _gpuQpcFailures;

        bool TryPrepareGpuQpcTimer(IntPtr timer)
        {
            if (_gpuRenderer == null || _gpuFallback != null) return false;
            long deadline = Stopwatch.GetTimestamp() + _framePeriodTicks;
            if (!ArmGpuQpcTimer(timer, deadline))
            {
                _gpuQpcFailures++;
                return false;
            }
            _gpuQpcInitialDeadline = _gpuQpcRequestDeadline = deadline;
            _gpuQpcStarts++;
            _gpuQpcScheduleActive = true;
            return true;
        }

        static bool ArmGpuQpcTimer(IntPtr timer, long deadline)
        {
            long remaining = Math.Max(1, deadline - Stopwatch.GetTimestamp());
            long due = -Math.Max(1L, (long)Math.Ceiling(remaining * (10000000.0 / Stopwatch.Frequency)));
            return SetWaitableTimer(timer, ref due, 0, IntPtr.Zero, IntPtr.Zero, false);
        }

        static long NextGpuQpcDeadline(long deadline, long now, long period)
        {
            return deadline + (Math.Max(0, now - deadline) / period + 1) * period;
        }

        void GpuQpcWaitLoop()
        {
            long deadline = _gpuQpcInitialDeadline;
            long period = _framePeriodTicks;
            IntPtr timer = _hiResTimerHandle;
            bool failed = false;
            while (!_hiResThreadStop && _gpuQpcScheduleActive)
            {
                uint result = WaitForSingleObject(timer, 50);
                if (_hiResThreadStop || !_gpuQpcScheduleActive) break;
                if (result == GpuQpcWaitTimeout) continue;
                if (result != 0)
                {
                    failed = true;
                    break;
                }

                long now = Stopwatch.GetTimestamp();
                if (now >= deadline)
                {
                    OnHiResTick(null);
                    deadline = NextGpuQpcDeadline(deadline, Stopwatch.GetTimestamp(), period);
                }
                if (!ArmGpuQpcTimer(timer, deadline))
                {
                    failed = true;
                    break;
                }
            }

            if (_hiResThreadStop) return;
            _gpuQpcScheduleActive = false;
            if (failed) Interlocked.Increment(ref _gpuQpcFailures);
            // Reuse the same owner-managed handle. If it fails again the existing
            // WinForms clock remains active and continues normal frame requests.
            long periodicDue = -((long)_hiResPeriodMs * 10000L);
            if (SetWaitableTimer(timer, ref periodicDue, _hiResPeriodMs, IntPtr.Zero, IntPtr.Zero, false))
                HiResWaitLoop();
            else
                _hiResTimerHighRes = false;
        }

        string GpuQpcTrace()
        {
            return string.Format(CultureInfo.InvariantCulture,
                "gpuClock={0}\r\ngpuQpcStarts={1}\r\ngpuQpcFailures={2}\r\n",
                _gpuQpcScheduleActive ? "QpcPhase" : "PeriodicOrWinForms", _gpuQpcStarts, _gpuQpcFailures);
        }
    }
}
