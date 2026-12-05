using System;
using System.Collections.ObjectModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace StutterPro
{
    // G1sync 受限接口：只提供同画布动态绘制/输入/快照类型，不承载 bar 手势或 pattern UI。
    internal enum PreviewPatternPointerKind { Down, Move, Up, Wheel, CaptureChanged }

    internal enum PreviewEmptyReason
    {
        None,
        NoChart,
        ChartInvalid,
        StageTooSmall,
        GridDisabled,
        GridOpacityZero
    }

    internal sealed class PreviewPatternPointerEvent
    {
        public PreviewPatternPointerKind Kind;
        public Point Location;
        public MouseButtons Buttons;
        public int WheelDelta;
        public bool Shift;
        public bool Control;
        public bool PatternHit;
        public int Clicks = 1;
        public bool Handled = false;
        public bool UseTimeWheel;
        public Action AfterCaptureReleased;
    }

    internal sealed class PreviewPatternKeyEvent
    {
        public Keys Key;
        public bool Shift;
        public bool Control;
        public bool PatternFocused;
        public bool Handled = false;
    }

    internal enum PatternTrackKind { OsuBase, Layer }

    internal enum PatternBoundaryReason { None, NoPhysicalSpace, TooNarrowForOperableScroll }

    // 04B-A：只读 bar 快照/命中类型（不承载编辑、draft、模型写入）。
    internal enum PreviewBarSourceState { Linked, Detached, Empty, Missing, Invalid, MapCycle }
    internal enum PreviewBarHitKind { None, Body, Head, Tail, HeadHandle, TailHandle }
    internal enum PreviewMappingBarKind { Ordinary, BatchOuter, BatchMember }

    internal sealed class PreviewBarSnapshot
    {
        public string Id = "";
        public string LayerId = "";
        public string TrackId = "";
        public string SourceSheetId = "";
        public string SourceName = "";
        public string StatusText = "";
        public string ParticipationStatus = "";
        public double StartMs;
        public double EndMs;
        public PreviewBarSourceState State = PreviewBarSourceState.Linked;
        public PreviewMappingBarKind Kind;
        public string BatchOwnerId = "";
        public bool IsCompound;
        public bool GradientFallback;
        public int MemberIndex = -1;
        public bool Visible = true;
        public double DrawOpacity = 1.0;
        internal double StyleOpacity { get { return Kind == PreviewMappingBarKind.BatchMember ? DrawOpacity * 0.90 : DrawOpacity; } }
        public bool SharesHead;
        public bool SharesTail;
        public int TrackIndex = -1;
        public SvBarCurveProjection Curve;      // T302：只读投影；null 表示无可绘制曲线/源异常
        public double CurveScaleMax;            // T302：本轨有效曲线统一 MaxSv（兼容旧断言）
        public SvTrackScale TrackScale;         // T303：本轨 auto/manual/log 有效映射
        public double TrackMinSv;               // T303：本轨实际最小正 SV（标签用）
        public double TrackMaxSv;               // T303：本轨实际最大 SV（标签用）
        public Rectangle Rect;          // content 坐标；绘制/命中时加 offset
        public int BandHeight;
        public Rectangle HeadHandleRect;
        public Rectangle TailHandleRect;

        internal PreviewBarSnapshot ShiftedForLayerDrag(int dx)
        {
            var shifted = (PreviewBarSnapshot)MemberwiseClone();
            shifted.Rect.Offset(dx, 0);
            shifted.HeadHandleRect.Offset(dx, 0);
            shifted.TailHandleRect.Offset(dx, 0);
            return shifted;
        }
    }

    internal sealed class PreviewBarHit
    {
        public PreviewBarSnapshot Bar;
        public PreviewBarHitKind Kind = PreviewBarHitKind.None;
    }

    internal enum PatternHeaderButtonKind { Decrease, Drag, Increase, Visible, Log, NewLayer }

    internal sealed class PatternHeaderHitTargetForTest
    {
        public PatternHeaderButtonKind Kind;
        public Rectangle Rect;
        public bool Enabled = true;
        public string Tooltip = "";
    }

    internal sealed class PatternTrack
    {
        public int Index = 0;
        public PatternTrackKind Kind = PatternTrackKind.OsuBase;
        public string TrackId = "";
        public Rectangle Rect;
        public Rectangle HeaderButtonRect;   // 兼容：row2 可见按钮
        public Rectangle HeaderTitleRect;    // row3 标题
        public Rectangle HeaderRow1Rect;
        public Rectangle HeaderRow2Rect;
        public Rectangle HeaderDecreaseRect;
        public Rectangle HeaderDragHandleRect;
        public Rectangle HeaderIncreaseRect;
        public Rectangle HeaderVisibleRect;
        public Rectangle HeaderLogRect;
        public Rectangle HeaderNewLayerRect;
        public Rectangle RangeAnchorRect = Rectangle.Empty;
        public string FullTitle = "";
        public bool Visible = true;
        public bool MixedVisibility;
        internal bool IsGroup { get { return TrackId.StartsWith("layergroup:", StringComparison.Ordinal); } }
        internal bool EditableBody { get { return Kind == PatternTrackKind.Layer && !IsGroup; } }
        public string Status = "";
        public int HeaderHeight = 0;
        internal int LayerDragShift;

        internal PatternTrack ShiftedForLayerDrag(int dx)
        {
            var shifted = (PatternTrack)MemberwiseClone();
            shifted.LayerDragShift = dx;
            shifted.Rect.Offset(dx, 0);
            shifted.HeaderButtonRect = ShiftNonEmpty(HeaderButtonRect, dx);
            shifted.HeaderTitleRect = ShiftNonEmpty(HeaderTitleRect, dx);
            shifted.HeaderRow1Rect = ShiftNonEmpty(HeaderRow1Rect, dx);
            shifted.HeaderRow2Rect = ShiftNonEmpty(HeaderRow2Rect, dx);
            shifted.HeaderDecreaseRect = ShiftNonEmpty(HeaderDecreaseRect, dx);
            shifted.HeaderDragHandleRect = ShiftNonEmpty(HeaderDragHandleRect, dx);
            shifted.HeaderIncreaseRect = ShiftNonEmpty(HeaderIncreaseRect, dx);
            shifted.HeaderVisibleRect = ShiftNonEmpty(HeaderVisibleRect, dx);
            shifted.HeaderLogRect = ShiftNonEmpty(HeaderLogRect, dx);
            shifted.HeaderNewLayerRect = ShiftNonEmpty(HeaderNewLayerRect, dx);
            shifted.RangeAnchorRect = ShiftNonEmpty(RangeAnchorRect, dx);
            return shifted;
        }

        static Rectangle ShiftNonEmpty(Rectangle rect, int dx)
        {
            if (!rect.IsEmpty) rect.Offset(dx, 0);
            return rect;
        }
    }

    internal sealed class PreviewPatternViewState
    {
        public int PatternScrollOffset;
        public string SelectedTrackId = "";
        public string HoverTrackId = "";
        public string RangeAnchorTrackId = "";
        public void ClearInteractionTransient()
        {
            // LostFocus/Tab/Deactivate：保留 scrollOffset/selection/range；只清 hover/tooltip。
            HoverTrackId = "";
        }
        public void ClearAll()
        {
            PatternScrollOffset = 0;
            SelectedTrackId = "";
            HoverTrackId = "";
            RangeAnchorTrackId = "";
        }
    }

    internal sealed class PreviewGeometrySnapshot
    {        public long GeometryRevision;
        public long ChartGeneration;
        public Rectangle OverviewRect;
        public Rectangle FinalRect;
        public Rectangle NoteRect;
        public Rectangle PatternRect;
        public Rectangle PatternViewportRect;
        public Rectangle HScrollBarRect;
        public int PatternViewportWidth;
        public int PatternContentWidth;
        public bool PatternViewportOperable;
        public int PatternViewportMinOperableWidth;
        public int PatternThumbMinimumWidth = 12;
        public int BarHandleHitRadius;
        public int BarMinimumBandHeight;
        public PatternBoundaryReason PatternBoundaryReason;
        public int W;
        public int W2;
        public int JudgeY;
        public double JudgeTimeExact;
        public double PxPerMs;
        internal PreviewDistanceMap.Origin DistanceOrigin;

        internal static double DistanceY(PreviewDistanceMap.Origin origin, int judgeY, double scale, double time)
        {
            double y = judgeY - origin.DeltaAt(time) * scale;
            // Keep distant offscreen geometry within the integer range used by clipping and hit testing.
            return Math.Max(-100000000, Math.Min(100000000, y));
        }

        internal double YOf(double time)
        {
            double scale = Math.Max(1e-9, PxPerMs);
            return DistanceOrigin.Map == null ? JudgeY - (time - JudgeTimeExact) * scale
                : DistanceY(DistanceOrigin, JudgeY, scale, time);
        }

        internal double TimeAtY(double y)
        {
            double delta = (JudgeY - y) / Math.Max(1e-9, PxPerMs);
            return DistanceOrigin.Map == null ? JudgeTimeExact + delta : DistanceOrigin.TimeAtDelta(delta);
        }
        public PatternTrack[] Tracks = new PatternTrack[0];
        public PreviewBarSnapshot[] Bars = new PreviewBarSnapshot[0];
        internal int ProjectedBarCount = -1;
        internal int BarCount { get { return Bars == null ? 0 : (ProjectedBarCount < 0 ? Bars.Length : ProjectedBarCount); } }

        internal PreviewGeometrySnapshot WithLayerDragTracks(PatternTrack[] tracks)
        {
            var shifted = (PreviewGeometrySnapshot)MemberwiseClone();
            shifted.Tracks = tracks;
            return shifted;
        }

        /// <summary>04B-A 只读命中：两参便捷重载（无额外 body clip）。</summary>
        public PreviewBarHit HitBar(Point content, string selectedBarId)
        {
            return HitBar(content, selectedBarId, Rectangle.Empty);
        }

        /// <summary>04B-A 只读命中：content 已加 scroll offset；先按 body/轨实际可见 clip 过滤。</summary>
        public PreviewBarHit HitBar(Point content, string selectedBarId, Rectangle visibleContentClip)
        {
            if (Bars == null) return null;
            bool hasClip = !visibleContentClip.IsEmpty;
            if (hasClip && !visibleContentClip.Contains(content)) return null;
            int hitR = BarHandleHitRadius > 0 ? BarHandleHitRadius : Math.Max(1, Ui.S(8));
            for (int i = 0; i < BarCount; i++)
            {
                PreviewBarSnapshot b = Bars[i];
                if (b == null || !b.Visible || b.Kind == PreviewMappingBarKind.BatchMember
                    || !string.Equals(b.Id, selectedBarId, StringComparison.Ordinal)) continue;
                if (b.TrackIndex >= 0 && b.TrackIndex < Tracks.Length && !Tracks[b.TrackIndex].Visible) continue;
                Rectangle visibleBody = hasClip ? Rectangle.Intersect(b.Rect, visibleContentClip) : b.Rect;
                if (visibleBody.IsEmpty) continue;
                bool headVisible = !hasClip || visibleContentClip.Contains(HandleCenter(b.HeadHandleRect));
                bool tailVisible = !hasClip || visibleContentClip.Contains(HandleCenter(b.TailHandleRect));
                int hd = headVisible ? CircleDist2(b.HeadHandleRect, content) : int.MaxValue;
                int td = tailVisible ? CircleDist2(b.TailHandleRect, content) : int.MaxValue;
                bool hHit = hd <= hitR * hitR;
                bool tHit = td <= hitR * hitR;
                if (hHit && (!tHit || hd <= td))
                    return new PreviewBarHit { Bar = b, Kind = PreviewBarHitKind.HeadHandle };
                if (tHit)
                    return new PreviewBarHit { Bar = b, Kind = PreviewBarHitKind.TailHandle };
            }
            for (int i = BarCount - 1; i >= 0; i--)
            {
                PreviewBarSnapshot b = Bars[i];
                if (b == null || !b.Visible || b.Kind == PreviewMappingBarKind.BatchMember || b.Rect.IsEmpty) continue;
                Rectangle visibleBody = hasClip ? Rectangle.Intersect(b.Rect, visibleContentClip) : b.Rect;
                if (visibleBody.IsEmpty || !visibleBody.Contains(content)) continue;
                int band = Math.Max(BarMinimumBandHeight > 0 ? BarMinimumBandHeight : Ui.S(2), b.BandHeight);
                // 时间向上：上端 End=尾，下端 Start=头；被裁掉的端点不算可见 band。
                if (visibleBody.Top == b.Rect.Top && content.Y <= b.Rect.Top + band)
                    return new PreviewBarHit { Bar = b, Kind = PreviewBarHitKind.Tail };
                if (visibleBody.Bottom == b.Rect.Bottom && content.Y >= b.Rect.Bottom - band)
                    return new PreviewBarHit { Bar = b, Kind = PreviewBarHitKind.Head };
                return new PreviewBarHit { Bar = b, Kind = PreviewBarHitKind.Body };
            }
            return null;
        }

        static Point HandleCenter(Rectangle r)
        {
            return new Point(r.Left + r.Width / 2, r.Top + r.Height / 2);
        }

        static int CircleDist2(Rectangle center, Point p)
        {
            if (center.IsEmpty) return int.MaxValue;
            int cx = center.Left + center.Width / 2;
            int cy = center.Top + center.Height / 2;
            int dx = p.X - cx;
            int dy = p.Y - cy;
            return dx * dx + dy * dy;
        }

        static bool CircleHit(Rectangle center, Point p, int r)
        {
            if (center.IsEmpty) return false;
            int cx = center.Left + center.Width / 2;
            int cy = center.Top + center.Height / 2;
            int dx = p.X - cx;
            int dy = p.Y - cy;
            return dx * dx + dy * dy <= r * r;
        }

        public PatternTrack TrackAtContent(Point content)
        {
            if (Tracks == null) return null;
            int left = 0, right = Tracks.Length;
            while (left < right)
            {
                int mid = left + (right - left) / 2;
                PatternTrack track = Tracks[mid];
                if (track == null) return null;
                if (content.X < track.Rect.Left) right = mid;
                else if (content.X >= track.Rect.Right) left = mid + 1;
                else return track.Rect.Contains(content) ? track : null;
            }
            return null;
        }

        public PatternTrack TrackAtHeaderContent(Point content)
        {
            PatternTrack t = TrackAtContent(content);
            return t != null && (t.HeaderRow1Rect.Contains(content) || t.HeaderRow2Rect.Contains(content)
                || t.HeaderTitleRect.Contains(content)) ? t : null;
        }
    }

    internal sealed class PreviewGridSnapshot
    {
        public long GridSnapshotId;
        public long ActualPaintId;
        public long GeometryRevision;
        public long ChartGeneration;
        public double FromMs;
        public double ToMs;
        public int PaintDivisor;
        public bool HasValidLines;
        public PreviewEmptyReason EmptyReason;
        public ReadOnlyCollection<BeatmapPreview.GridLine> Lines;
        public bool GridVisible;
        public double GridOpacity;
        public Color[] GridColors;
        public float[] GridWidths;
    }

    internal struct PreviewLinePrimitive
    {
        public double TimeMs;
        public int Count;
        public int Alpha;
        public float WidthPx;
        public Color Color;
        public DashStyle DashStyle;
    }

    internal sealed class PreviewLineSnapshot
    {
        public long LineSnapshotId;
        public long ActualPaintId;
        public long GeometryRevision;
        public long ChartGeneration;
        public PreviewEmptyReason EmptyReason;
        public ReadOnlyCollection<PreviewLinePrimitive> NotePrimitives;
        public ReadOnlyCollection<PreviewLinePrimitive> TailPrimitives;
        public bool NoteLinesVisible;
        public bool TailLinesVisible;
        public bool RenderNotes;
        public bool RenderTails;
    }

    internal sealed class PreviewPaintFrame
    {
        public long ActualPaintId;
        public long GeometryRevision;
        public long ChartGeneration;
        public double JudgeTimeExact;
        public double PreviewSpanMs;
        public bool DynamicBranch;
        public bool Busy;
        public bool ChartChanged;
        public bool ForceDynamic;
        public int BuildGridLinesCalls;
        public long GridSnapshotId;
        public long LineSnapshotId;
        public PreviewEmptyReason EmptyReason;
    }

    internal interface ISvPatternPainter
    {
        // 只在 OnPaint 动态分支调用一次；同 Graphics/ActualPaintId。
        void PaintDynamic(Graphics g, PreviewPaintFrame frame,
            PreviewGeometrySnapshot geometry, PreviewGridSnapshot grid,
            PreviewLineSnapshot lines);
        bool TryHandlePointer(PreviewPatternPointerEvent e);
        bool TryHandleKey(PreviewPatternKeyEvent e);
        void SetPatternFocus(bool focused);
        void ClearPatternHover();   // transient hover/tooltip only; no detach/binding clear
        void OnPatternTransientLost();  // cancel pattern drag/capture/hover/tooltip; no detach/binding clear
        void OnPatternDetached();
    }

    internal static class PatternScrollGeometry
    {
        // 唯一 thumb 公式；由 painter 用 geometry.HScrollBarRect + viewState offset 现算。
        public static Rectangle ComputeHScrollThumb(Rectangle bar, int viewportW, int contentW, int offset, int minimumWidth = 12)
        {
            if (bar.Height <= 0 || contentW <= viewportW || bar.Width <= 0) return Rectangle.Empty;
            int max = contentW - viewportW;
            int thumbW = Math.Max(minimumWidth, (int)Math.Round(bar.Width * (double)viewportW / contentW));
            thumbW = Math.Min(thumbW, bar.Width);
            int track = bar.Width - thumbW;
            int x = bar.Left + (max <= 0 ? 0 : (int)Math.Round(track * (double)Math.Max(0, Math.Min(offset, max)) / max));
            return new Rectangle(x, bar.Top, thumbW, bar.Height);
        }
    }
}
