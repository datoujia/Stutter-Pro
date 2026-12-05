using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using StutterPro.GpuPreview;

namespace StutterPro
{
    // The present scales the target to the client. Layout and hit testing can round-trip
    // through this same pixel-edge transform, including the last pixel at odd aspect ratios.
    internal struct GpuPreviewViewport
    {
        internal const int MinimumWidth = 960, MinimumHeight = 720;
        const int MaxTextureDimension = 16384; // D3D11 feature level 11_0
        internal readonly Size ClientSize;
        internal readonly int TargetWidth, TargetHeight;
        internal double LayoutScale { get { return TargetHeight / (double)MinimumHeight; } }

        GpuPreviewViewport(Size client, int width, int height)
        {
            ClientSize = client;
            TargetWidth = width;
            TargetHeight = height;
        }

        internal static bool TryCreate(Size client, out GpuPreviewViewport viewport)
        {
            viewport = default(GpuPreviewViewport);
            if (client.Width <= 0 || client.Height <= 0) return false;
            double scale = Math.Max(1.0, Math.Max(MinimumWidth / (double)client.Width, MinimumHeight / (double)client.Height));
            double width = Math.Ceiling(client.Width * scale - 1e-9);
            double height = Math.Ceiling(client.Height * scale - 1e-9);
            if (width > MaxTextureDimension || height > MaxTextureDimension) return false;
            viewport = new GpuPreviewViewport(client, (int)width, (int)height);
            return true;
        }

        internal PointF ClientToRender(PointF point)
        {
            return new PointF((float)(point.X * (double)TargetWidth / ClientSize.Width),
                (float)(point.Y * (double)TargetHeight / ClientSize.Height));
        }

        internal GpuPreviewViewport WithTarget(int width, int height)
        {
            return new GpuPreviewViewport(ClientSize, width, height);
        }

        internal PointF RenderToClient(PointF point)
        {
            return new PointF((float)(point.X * (double)ClientSize.Width / TargetWidth),
                (float)(point.Y * (double)ClientSize.Height / TargetHeight));
        }
    }

    partial class BeatmapPreview
    {
        const int WmPaint = 0x000F;
        const int GpuPausedRetryLimit = 4;
        readonly bool _gpuRequested = ReadGpuEnvironment("SP_GPU_PREVIEW_PROBE") != "0";
        readonly bool _gpuProbeFailAfterPresent = ReadGpuEnvironment("SP_GPU_PREVIEW_PROBE_FAIL") == "1";
        GpuPreviewWindow _gpuWindow;
        GpuRenderer _gpuRenderer;
        GpuMeshFrame _gpuMesh;
        GpuTextAtlas _gpuText;
        Timer _gpuRetry;
        Timer _gpuResize;
        Size _gpuResizeTarget;
        bool _gpuResizeReady;
        int _gpuRetryLeft;
        bool _gpuPainting, _gpuLayoutActive;
        long _gpuLastQueueProgress;
        int _gpuCreated, _gpuPresented, _gpuBusyDrops, _gpuPresentSkips, _gpuLastPresentResult;
        GpuPreviewViewport _gpuViewport;
        string _gpuAdapter, _gpuFeatureLevel, _gpuDriver, _gpuAdapterId, _gpuFallback;
        PatternTrack[] _gpuPatternTracks;
        long _gpuPatternTracksRevision = -1;
        int _gpuPatternTracksGeneration = -1;
        List<GridLine> _gpuPatternVisibleGrid;

        static string ReadGpuEnvironment(string name)
        {
            try { return Environment.GetEnvironmentVariable(name); }
            catch (System.Security.SecurityException) { return null; }
        }

        // WinForms continues to own input and stores layout in client pixels. The GPU
        // viewport maps these same rectangles to its actual (possibly larger) target.
        float PreviewLayoutScale { get { return Math.Max(1, ClientSize.Height) / 720f; } }
        internal int PreviewLayoutPixel(int designPixels)
        {
            return (int)Math.Round(designPixels * PreviewLayoutScale);
        }
        internal float PreviewLayoutPixel(float designPixels)
        {
            return designPixels * PreviewLayoutScale;
        }

        void RestoreGdiPreviewLayout()
        {
            _gpuQpcScheduleActive = false;
            if (!_gpuLayoutActive) return;
            _gpuLayoutActive = false;
            if (!Disposing && !IsDisposed) RecalcLayout();
        }

        // Separate child HWND so the original WinForms HWND can immediately paint GDI
        // after a flip-model present. A disabled child never owns mouse/keyboard input.
        sealed class GpuPreviewWindow : NativeWindow
        {
            const int WmEraseBackground = 0x0014, WmNcHitTest = 0x0084;
            const int WsChild = 0x40000000, WsVisible = 0x10000000, WsDisabled = 0x08000000;
            const int WsClipSiblings = 0x04000000, WsExNoParentNotify = 0x00000004;
            const uint SwpNoActivate = 0x0010, SwpNoZOrder = 0x0004, SwpShowWindow = 0x0040;
            readonly BeatmapPreview _owner;
            Size _size;

            internal GpuPreviewWindow(BeatmapPreview owner, Size size, IntPtr behind)
            {
                _owner = owner;
                _size = size;
                CreateHandle(new CreateParams { Parent = owner.Handle, Width = size.Width, Height = size.Height,
                    Style = WsChild | WsDisabled | WsClipSiblings | (behind == IntPtr.Zero ? WsVisible : 0),
                    ExStyle = WsExNoParentNotify });
                if (behind != IntPtr.Zero && !SetWindowPos(Handle, behind, 0, 0, size.Width, size.Height, SwpNoActivate | SwpShowWindow))
                {
                    int error = Marshal.GetLastWin32Error();
                    DestroyHandle();
                    throw new Win32Exception(error);
                }
            }

            internal void Resize(Size size)
            {
                if (size == _size) return;
                if (!SetWindowPos(Handle, IntPtr.Zero, 0, 0, size.Width, size.Height, SwpNoActivate | SwpNoZOrder))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                _size = size;
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == WmPaint)
                {
                    ValidateRect(m.HWnd, IntPtr.Zero);
                    // Exposure of the child can happen without a parent update region.
                    if (!_owner._gpuPainting && !_owner.Disposing) _owner.Invalidate();
                    m.Result = IntPtr.Zero;
                }
                else if (m.Msg == WmEraseBackground) m.Result = new IntPtr(1);
                else if (m.Msg == WmNcHitTest) m.Result = new IntPtr(-1); // HTTRANSPARENT
                else base.WndProc(ref m);
            }
        }

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool ValidateRect(IntPtr window, IntPtr rectangle);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

        bool CanPaintGpuPreview()
        {
            if (Disposing || IsDisposed || !Visible || !IsHandleCreated || !_has) return false;
            Form form = FindForm();
            return form == null || form.WindowState != FormWindowState.Minimized;
        }

        bool TryPaintGpuPreview(ref Message m)
        {
            if (!_gpuRequested || _gpuFallback != null || _gpuPainting || m.WParam != IntPtr.Zero) return false;
            GpuPreviewViewport viewport;
            if (!CanPaintGpuPreview() || !GpuPreviewViewport.TryCreate(ClientSize, out viewport))
            {
                ReleaseGpuPreview();
                RestoreGdiPreviewLayout();
                return false;
            }

            _gpuPainting = true;
            try
            {
                if (EnsureGpuPreview(ref viewport))
                {
                    if (!ValidateRect(m.HWnd, IntPtr.Zero)) throw new Win32Exception(Marshal.GetLastWin32Error());
                    m.Result = IntPtr.Zero;
                    return true;
                }
                long completed;
                while (_gpuRenderer.TryCompleteFrame(out completed)) _gpuLastQueueProgress = completed;
                if (_gpuRenderer.OutstandingFrames == _gpuRenderer.MaxOutstanding)
                {
                    if (Stopwatch.GetTimestamp() - _gpuLastQueueProgress >= Stopwatch.Frequency * 2)
                        throw new TimeoutException("D3D11 preview queue did not complete within two seconds.");
                    _gpuBusyDrops++;
                    ScheduleGpuPreviewRetry();
                }
                else
                {
                    if (_gpuRenderer.OutstandingFrames == 0) _gpuLastQueueProgress = Stopwatch.GetTimestamp();
                    if (!SubmitGpuPreview(viewport, _gpuRenderer))
                    {
                        ReleaseGpuPreview();
                        RestoreGdiPreviewLayout();
                        return false;
                    }
                    _gpuLastPresentResult = _gpuRenderer.LastPresentResult;
                    if (_gpuRenderer.LastPresentSkipped)
                    {
                        _gpuPresentSkips++;
                        ScheduleGpuPreviewRetry();
                    }
                    else
                    {
                        _gpuPresented++;
                        _gpuRetryLeft = GpuPausedRetryLimit;
                        if (_gpuProbeFailAfterPresent)
                            throw new InvalidOperationException("Injected GPU probe failure after successful Present.");
                    }
                }
                // GPU presented the full child or deliberately retained its last frame.
                // Validate only now, so a failed path can still use normal WinForms paint.
                if (!ValidateRect(m.HWnd, IntPtr.Zero)) throw new Win32Exception(Marshal.GetLastWin32Error());
                m.Result = IntPtr.Zero;
                return true;
            }
            catch (Exception error)
            {
                if (!(error is ExternalException) && !(error is DllNotFoundException) && !(error is EntryPointNotFoundException) &&
                    !(error is TypeInitializationException) && !(error is NotSupportedException) && !(error is InvalidOperationException) &&
                    !(error is ArgumentException) && !(error is TimeoutException) && !(error is OutOfMemoryException)) throw;
                if (_gpuRenderer != null) _gpuLastPresentResult = _gpuRenderer.LastPresentResult;
                _gpuFallback = error.GetType().Name + ": " + error.Message;
                ReleaseGpuPreview();
                RestoreGdiPreviewLayout();
                Invalidate();
                return false;
            }
            finally { _gpuPainting = false; }
        }

        bool SubmitGpuPreview(GpuPreviewViewport viewport, GpuRenderer renderer)
        {
            if (_gpuMesh == null) _gpuMesh = new GpuMeshFrame();
            if (_gpuText == null) _gpuText = new GpuTextAtlas();
            uint clear;
            if (!TryBuildGpuFrame(viewport, _gpuMesh, _gpuText, out clear)) return false;
            renderer.DrawMesh(_gpuMesh, _gpuText.Synchronize(renderer), clear);
            return true;
        }

        bool EnsureGpuPreview(ref GpuPreviewViewport viewport)
        {
            if (_gpuRenderer == null)
            {
                _gpuWindow = new GpuPreviewWindow(this, viewport.ClientSize, IntPtr.Zero);
                _gpuRenderer = new GpuRenderer(_gpuWindow.Handle, viewport.TargetWidth, viewport.TargetHeight, 3);
                RegisterGpuRenderer(viewport);
                return false;
            }

            _gpuWindow.Resize(viewport.ClientSize);
            Size requested = new Size(viewport.TargetWidth, viewport.TargetHeight);
            if (requested.Width == _gpuRenderer.Width && requested.Height == _gpuRenderer.Height)
            {
                ResetGpuResize();
                _gpuViewport = viewport;
                return false;
            }
            if (_gpuResizeTarget != requested)
            {
                _gpuResizeTarget = requested;
                _gpuResizeReady = false;
                if (_gpuResize == null)
                {
                    _gpuResize = new Timer { Interval = 140 };
                    _gpuResize.Tick += GpuResizeSettled;
                }
                _gpuResize.Stop();
                _gpuResize.Start();
            }
            if (_gpuResizeReady) return ReplaceGpuPreview(viewport);

            // Keep presenting the same flip chain as the child stretches to the live size.
            viewport = viewport.WithTarget(_gpuRenderer.Width, _gpuRenderer.Height);
            _gpuViewport = viewport;
            return false;
        }

        void RegisterGpuRenderer(GpuPreviewViewport viewport)
        {
            _gpuViewport = viewport;
            _gpuRenderer.UseNonBlockingPresent = true;
            _gpuAdapter = _gpuRenderer.AdapterDescription;
            _gpuFeatureLevel = _gpuRenderer.FeatureLevel;
            _gpuDriver = _gpuRenderer.DriverVersion;
            _gpuAdapterId = _gpuRenderer.VendorId.ToString("X4") + ":" + _gpuRenderer.DeviceId.ToString("X4");
            _gpuCreated++;
            _gpuRetryLeft = GpuPausedRetryLimit;
            _gpuLastQueueProgress = Stopwatch.GetTimestamp();
        }

        bool ReplaceGpuPreview(GpuPreviewViewport viewport)
        {
            var window = new GpuPreviewWindow(this, viewport.ClientSize, _gpuWindow.Handle);
            GpuRenderer renderer = null;
            try
            {
                renderer = new GpuRenderer(window.Handle, viewport.TargetWidth, viewport.TargetHeight, 3);
                if (!SubmitGpuPreview(viewport, renderer)) throw new InvalidOperationException("No frame for resized GPU preview.");
                renderer.Drain();
                _gpuRenderer.Dispose();
                _gpuWindow.DestroyHandle();
                _gpuWindow = window;
                _gpuRenderer = renderer;
                window = null;
                renderer = null;
                RegisterGpuRenderer(viewport);
                _gpuLastPresentResult = _gpuRenderer.LastPresentResult;
                _gpuPresented++;
                ResetGpuResize();
                return true;
            }
            finally
            {
                if (renderer != null) renderer.Dispose();
                if (window != null) window.DestroyHandle();
            }
        }

        void GpuResizeSettled(object sender, EventArgs e)
        {
            _gpuResize.Stop();
            _gpuResizeReady = true;
            if (CanPaintGpuPreview()) Invalidate();
        }

        void ResetGpuResize()
        {
            if (_gpuResize != null) _gpuResize.Stop();
            _gpuResizeTarget = Size.Empty;
            _gpuResizeReady = false;
        }

        void ScheduleGpuPreviewRetry()
        {
            if (_playing || _gpuRetryLeft <= 0) return; // playback already requests the next paint
            if (_gpuRetry == null)
            {
                _gpuRetry = new Timer { Interval = 16 };
                _gpuRetry.Tick += RetryGpuPreviewPaint;
            }
            _gpuRetry.Start();
        }

        void RetryGpuPreviewPaint(object sender, EventArgs e)
        {
            _gpuRetry.Stop();
            if (CanPaintGpuPreview() && _gpuFallback == null && _gpuRetryLeft > 0)
            {
                _gpuRetryLeft--;
                Invalidate();
            }
        }

        void ReleaseGpuPreview()
        {
            if (_gpuRetry != null) _gpuRetry.Stop();
            ResetGpuResize();
            if (_gpuText != null) _gpuText.ReleaseTexture();
            if (_gpuRenderer != null)
            {
                _gpuRenderer.Dispose();
                _gpuRenderer = null;
            }
            if (_gpuWindow != null)
            {
                if (_gpuWindow.Handle != IntPtr.Zero) _gpuWindow.DestroyHandle();
                _gpuWindow = null;
            }
        }

        void DisposeGpuPreview()
        {
            ReleaseGpuPreview();
            if (_gpuRetry != null) { _gpuRetry.Dispose(); _gpuRetry = null; }
            if (_gpuResize != null) { _gpuResize.Dispose(); _gpuResize = null; }
            if (_gpuText != null) { _gpuText.Dispose(); _gpuText = null; }
            _gpuMesh = null;
            _gpuLayoutActive = false;
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            _gpuQpcScheduleActive = false;
            ReleaseGpuPreview();
            _gpuLayoutActive = false;
            base.OnHandleDestroyed(e);
        }

        string GpuPreviewTrace()
        {
            if (!_gpuRequested) return "renderer=WinForms GDI+ OptimizedDoubleBuffer\r\ngpuRequested=False\r\n";
            return string.Format(CultureInfo.InvariantCulture,
                "renderer={0}\r\ngpuRequested=True\r\ngpuActive={1}\r\ngpuClient={2}x{3}\r\ngpuTarget={4}x{5}\r\n" +
                "gpuAdapter={6}\r\ngpuFeatureLevel={7}\r\ngpuDriver={8}\r\ngpuAdapterId={9}\r\ngpuCreated={10}\r\ngpuPresented={11}\r\n" +
                "gpuBusyDrops={12}\r\ngpuPresentSkips={13}\r\ngpuPresentHresult=0x{14:X8}\r\ngpuFallback={15}\r\n",
                _gpuRenderer == null ? "WinForms GDI+ OptimizedDoubleBuffer" : "D3D11 hardware preview",
                _gpuRenderer != null, _gpuViewport.ClientSize.Width, _gpuViewport.ClientSize.Height,
                _gpuViewport.TargetWidth, _gpuViewport.TargetHeight, _gpuAdapter, _gpuFeatureLevel, _gpuDriver, _gpuAdapterId,
                _gpuCreated, _gpuPresented, _gpuBusyDrops, _gpuPresentSkips, _gpuLastPresentResult, _gpuFallback) + GpuQpcTrace();
        }

        // Both geometry and hit tests use the same client-space layout. GPU helpers
        // map that geometry to target pixels and keep the exact production judge time.
        internal bool TryBuildGpuFrame(GpuPreviewViewport viewport, GpuMeshFrame mesh, GpuTextAtlas text, out uint clear)
        {
            clear = PackGpuColor(CBg);
            if (!_has) return false;
            _gpuLayoutActive = true;
            RecalcLayout();
            ClampJudgeTime();
            mesh.Begin(viewport.TargetWidth, viewport.TargetHeight);
            AddGpuBackground(mesh);
            text.BeginFrame(viewport.TargetHeight);
            _actualPaintId++;
            int gridBuilds = GpuGridCacheBuildCount;
            DrawGpuNoteStage(viewport, mesh, text);
            DrawGpuSvLeft(viewport, mesh, text);
            DrawGpuSvRight(viewport, mesh, text, GpuGridCacheBuildCount - gridBuilds);
            DrawGpuChrome(viewport, mesh, text);
            DrawGpuLayoutAdjustment(viewport, mesh, text);
            var patternPainter = _patternPainter as MainFormPatternPainter;
            if (RightSvDrawing && patternPainter != null) patternPainter.PaintGpuLayerDeleteBadge(viewport, mesh);
            return mesh.VertexCount > 0;
        }

        void DrawGpuSvRight(GpuPreviewViewport viewport, GpuMeshFrame mesh, GpuTextAtlas text, int gridBuilds)
        {
            var painter = _patternPainter as MainFormPatternPainter;
            if (!RightSvDrawing || painter == null)
            {
                _lastGridSnapshot = null;
                _lastLineSnapshot = null;
                _lastPaintFrame = null;
                return;
            }

            PreviewGeometrySnapshot geometry = BuildPatternGeometrySnapshot();
            bool changed = !_patternChartSeen || _patternChartGeneration != _chartGeneration;
            _patternChartSeen = true;
            _patternChartGeneration = _chartGeneration;
            bool force = _patternForceDynamic || changed;
            _patternForceDynamic = false;
            Rectangle clip = Rectangle.Intersect(mesh.Clip, GpuRegionRenderClip(viewport, geometry.PatternRect));
            if (clip.Width > 0 && clip.Height > 0)
                PublishGpuPatternSnapData();
            else
            {
                _lastGridSnapshot = null;
                _lastLineSnapshot = null;
            }
            _lastPaintFrame = new PreviewPaintFrame
            {
                ActualPaintId = _actualPaintId, GeometryRevision = _patternGeometryRevision, ChartGeneration = _chartGeneration,
                JudgeTimeExact = _judgeTime, PreviewSpanMs = PreviewSpanMs, DynamicBranch = true, Busy = IsUiActivityBusy(),
                ChartChanged = changed, ForceDynamic = force, BuildGridLinesCalls = gridBuilds,
                GridSnapshotId = _lastGridSnapshot == null ? 0 : _lastGridSnapshot.GridSnapshotId,
                LineSnapshotId = _lastLineSnapshot == null ? 0 : _lastLineSnapshot.LineSnapshotId,
                EmptyReason = _lastGridSnapshot == null ? PreviewEmptyReason.StageTooSmall : _lastGridSnapshot.EmptyReason
            };
            if (clip.Width <= 0 || clip.Height <= 0)
            {
                // Publish the boundary geometry so stale hits from a wider viewport
                // cannot survive a resize. Empty bounds have no GPU group or data work.
                painter.PaintGpu(viewport, mesh, text, _lastPaintFrame, geometry, null, null);
                return;
            }
            Rectangle previous = mesh.Clip;
            bool grouped = _rightSvOpacity < 1;
            if (grouped) mesh.BeginLayer(clip, (float)_rightSvOpacity);
            mesh.SetClip(clip);
            try { painter.PaintGpu(viewport, mesh, text, _lastPaintFrame, geometry, _lastGridSnapshot, _lastLineSnapshot); }
            finally
            {
                if (grouped) mesh.EndLayer();
                else mesh.SetClip(previous);
            }
        }

        void PublishGpuPatternSnapData()
        {
            if (StageGeometryTooSmall)
            {
                _currentPaintFromMs = _currentPaintToMs = _judgeTime;
                _currentPaintDivisor = 0; _currentPaintLines = null;
                _currentPaintGridReason = PreviewEmptyReason.StageTooSmall;
                PublishGridForPaint(); _lastLineSnapshot = BuildLineSnapshot(); return;
            }
            // Read the same cached timing window the Note region just used. Never
            // expose lookahead outside the visible stage to the snapping logic.
            double from = TimeAtY(_stage.Bottom) - 1, to = TimeAtY(_stage.Top) + 1;
            _currentPaintFromMs = from;
            _currentPaintToMs = to;
            _currentPaintDivisor = 0;
            _currentPaintLines = null;
            _currentPaintGridReason = !_beatGridVisible ? PreviewEmptyReason.GridDisabled :
                _beatGridOpacity <= 0 ? PreviewEmptyReason.GridOpacityZero : PreviewEmptyReason.None;
            if (_currentPaintGridReason == PreviewEmptyReason.None && _gpuGrid != null &&
                _gpuGridGeneration == _chartGeneration && from >= _gpuGridFrom && to <= _gpuGridTo)
            {
                int lo = 0, hi = _gpuGrid.Count;
                while (lo < hi)
                {
                    int mid = lo + (hi - lo) / 2;
                    if (_gpuGrid[mid].Time < from - 2) lo = mid + 1; else hi = mid;
                }
                if (_gpuPatternVisibleGrid == null) _gpuPatternVisibleGrid = new List<GridLine>();
                _gpuPatternVisibleGrid.Clear();
                for (int i = lo; i < _gpuGrid.Count && _gpuGrid[i].Time <= to + 2 && i - lo < MaximumGpuGridLines; i++)
                {
                    float y = YOf(_gpuGrid[i].Time);
                    if (y >= _stage.Top - 1 && y <= _stage.Bottom + 1) _gpuPatternVisibleGrid.Add(_gpuGrid[i]);
                }
                _currentPaintDivisor = _gpuGridDivisor;
                _currentPaintLines = _gpuPatternVisibleGrid;
            }
            PublishGridForPaint();
            _lastLineSnapshot = BuildLineSnapshot();
        }

        internal void DrawGpuPatternBodyUnderlay(GpuPreviewViewport viewport, GpuMeshFrame mesh, Rectangle body)
        {
            float edge = PreviewLayoutPixel(1f);
            GpuNoteBox(viewport, mesh, body.Left + edge, JudgeLineTop, body.Right - edge,
                JudgeLineTop + JudgeLineThickness, PackGpuColor(CJudge));
            DrawGpuRegionGrid(viewport, mesh, body, TimeAtY(body.Bottom), TimeAtY(body.Top));
        }

        static uint PackGpuColor(Color color)
        {
            return (uint)(color.R | color.G << 8 | color.B << 16 | color.A << 24);
        }
    }
}
