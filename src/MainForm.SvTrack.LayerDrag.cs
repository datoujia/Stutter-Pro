using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace StutterPro
{
    internal sealed partial class MainFormPatternPainter
    {
        const double HeaderDragAnimationSeconds = 0.12;
        Point _headerDragPointer;
        double _headerDragGrabPixels;
        long _headerDragAnimationStarted;
        long _headerDragChartGeneration;
        int _layerDragContextVersion;
        int _headerDragContextVersion;
        double[] _headerDragFrom = new double[0];
        double[] _headerDragFinalOffsets = new double[0];
        Timer _headerDragAnimationTimer;

        internal Func<string, int, bool> ConfirmHeaderLayerDeleteForTest { get; set; }

        void StartHeaderDragPreview(PatternTrack track, Point location, int trackCount)
        {
            _headerDragPointer = location;
            int first = _headerDragSourceIndex + 1;
            _headerDragGrabPixels = location.X + _offset - (_lastGeometry != null && first < _lastGeometry.Tracks.Length
                ? _lastGeometry.Tracks[first].Rect.Left : track.Rect.Left);
            _headerDragChartGeneration = _preview.PatternChartGeneration;
            _headerDragContextVersion = _layerDragContextVersion;
            if (_headerDragFrom.Length < trackCount) _headerDragFrom = new double[trackCount];
            else Array.Clear(_headerDragFrom, 0, trackCount);
            _headerDragFinalOffsets = new double[trackCount];
            _headerDragAnimationStarted = 0;
            InvalidateLayerDragFeedback();
        }

        void RetargetHeaderDragPreview(int target, int trackCount)
        {
            if (target == _headerDragTargetIndex) return;
            long now = Stopwatch.GetTimestamp();
            double progress = HeaderDragAnimationProgress(now);
            for (int i = 1; i < trackCount; i++)
                _headerDragFrom[i] = HeaderDragTrackOffset(i - 1, progress);
            _headerDragAnimationStarted = now;
            _headerDragTargetIndex = target;
            BuildHeaderDragFinalOffsets();
            if (_headerDragAnimationTimer == null)
            {
                _headerDragAnimationTimer = new Timer { Interval = 16 };
                _headerDragAnimationTimer.Tick += delegate
                {
                    if (HeaderDragAnimationProgress(Stopwatch.GetTimestamp()) >= 1)
                        _headerDragAnimationTimer.Stop();
                    InvalidatePattern();
                };
            }
            _headerDragAnimationTimer.Start();
        }

        double HeaderDragAnimationProgress(long now)
        {
            if (_headerDragAnimationStarted == 0) return 1;
            double remaining = Math.Max(0, 1 - (now - _headerDragAnimationStarted)
                / (Stopwatch.Frequency * HeaderDragAnimationSeconds));
            return 1 - remaining * remaining * remaining;
        }

        double HeaderDragTrackOffset(int layerIndex, double progress)
        {
            double final = layerIndex + 1 < _headerDragFinalOffsets.Length ? _headerDragFinalOffsets[layerIndex + 1] : 0;
            return final + (_headerDragFrom[layerIndex + 1] - final) * (1 - progress);
        }

        void BuildHeaderDragFinalOffsets()
        {
            PreviewGeometrySnapshot geometry = _lastGeometry;
            if (geometry == null || geometry.Tracks.Length == 0) return;
            int first = _headerDragSourceIndex + 1, count = _headerDragIds.Count;
            var order = new System.Collections.Generic.List<int>();
            var moved = new System.Collections.Generic.List<int>();
            for (int i = 1; i < geometry.Tracks.Length; i++)
                if (i >= first && i < first + count) moved.Add(i); else order.Add(i);
            order.InsertRange(Math.Max(0, Math.Min(_headerDragTargetIndex, order.Count)), moved);
            int x = geometry.Tracks[0].Rect.Right;
            foreach (int index in order)
            {
                _headerDragFinalOffsets[index] = x - geometry.Tracks[index].Rect.Left;
                x += geometry.Tracks[index].Rect.Width;
            }
        }

        PreviewGeometrySnapshot BuildHeaderDragPaintGeometry(PreviewGeometrySnapshot geometry, long now)
        {
            if (!_headerDragActive) return geometry;
            PatternTrack[] tracks = geometry.Tracks;
            int source = _headerDragSourceIndex + 1;
            if (geometry.PatternBoundaryReason != PatternBoundaryReason.None || source <= 0
                || source + _headerDragIds.Count > tracks.Length || tracks.Length > _headerDragFrom.Length
                || !string.Equals(tracks[source].TrackId, _headerDragLayerId, StringComparison.Ordinal)
                || _headerDragChartGeneration != geometry.ChartGeneration)
            {
                _preview.ReleasePatternCapture();
                CancelHeaderDrag();
                return geometry;
            }
            var shifted = (PatternTrack[])tracks.Clone();
            double progress = HeaderDragAnimationProgress(now);
            int left = _headerDragPointer.X + _offset - (int)Math.Round(_headerDragGrabPixels);
            left = Math.Max(tracks[0].Rect.Right, left);
            for (int i = 1; i < tracks.Length; i++)
            {
                int dx = i >= source && i < source + _headerDragIds.Count ? left - tracks[source].Rect.Left
                    : (int)Math.Round(HeaderDragTrackOffset(i - 1, progress));
                if (dx != 0) shifted[i] = tracks[i].ShiftedForLayerDrag(dx);
            }
            return geometry.WithLayerDragTracks(shifted);
        }

        Rectangle LayerDragTrackClip(PreviewGeometrySnapshot geometry, PatternTrack track, Rectangle view)
        {
            Rectangle r = track.Rect;
            r.Offset(-_offset, 0);
            int start = _headerDragSourceIndex + 1;
            if (!_headerDragActive || track.Kind != PatternTrackKind.Layer ||
                (track.Index >= start && track.Index < start + _headerDragIds.Count))
                return Rectangle.Intersect(view, r);
            // The dragged contiguous group may have nonuniform widths.
            Rectangle dragged = Rectangle.Union(geometry.Tracks[start].Rect,
                geometry.Tracks[start + _headerDragIds.Count - 1].Rect);
            dragged.Offset(-_offset, 0);
            if (dragged.IntersectsWith(r))
                r = dragged.Left <= r.Left
                    ? Rectangle.FromLTRB(dragged.Right, r.Top, r.Right, r.Bottom)
                    : Rectangle.FromLTRB(r.Left, r.Top, dragged.Left, r.Bottom);
            return r.Width <= 0 ? Rectangle.Empty : Rectangle.Intersect(view, r);
        }

        static bool IsHeaderLayerDeletePoint(Point location, Rectangle view)
        {
            return view.Width > 0 && view.Height > 0 && location.X >= view.Left
                && location.X < view.Right && location.Y <= view.Top;
        }

        bool PatternGestureContextCurrent(Doc project, BeatmapDoc target, long chartGeneration, int contextVersion)
        {
            return _owner != null && !_owner.IsDisposed && !_owner.Disposing && _preview != null
                && !_preview.IsDisposed && !_preview.Disposing && _preview.RightSvDrawing
                && _layerDragContextVersion == contextVersion && _preview.PatternChartGeneration == chartGeneration
                && project != null && target != null && ReferenceEquals(project, _owner.SvTrackProject)
                && ReferenceEquals(target, _owner.SvTrackCurrentBeatmap);
        }

        void DeleteReleasedHeaderLayer(SvBarEditSession session, Doc project, BeatmapDoc target,
            string layerId, long chartGeneration, int contextVersion)
        {
            if (!PatternGestureContextCurrent(project, target, chartGeneration, contextVersion)) return;
            SvLayerData layer = FindLayerForHeader(target, layerId);
            if (layer == null) return;
            string name = string.IsNullOrEmpty(layer.Name) ? L.T("图层", "Layer") : layer.Name;
            int ordinary = layer.Bars.Count;
            int generated = layer.Batches.Count;
            string contents = generated == 0
                ? string.Format(L.T("{0} 个长条", ordinary == 1 ? "{0} mapping" : "{0} mappings"), ordinary)
                : string.Format(L.T("{0} 个普通映射和 {1} 个批量映射及其成员",
                    "all mappings (standard: {0}, generated: {1}) and any members"), ordinary, generated);
            string message = string.Format(L.T("删除图层「{0}」及其中的 {1}？\n可以撤销此操作。",
                "Delete layer “{0}” and its contents ({1})?\nThis action can be undone."), name, contents);
            Func<string, int, bool> confirm = ConfirmHeaderLayerDeleteForTest;
            bool confirmed = confirm != null ? confirm(name, layer.MappingItemCount)
                : MessageBox.Show(_owner, message,
                    L.T("删除 SV 图层", "Delete SV Layer"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
            if (!confirmed || !PatternGestureContextCurrent(project, target, chartGeneration, contextVersion)) return;
            string error;
            if (!session.DeleteLayer(layerId, out error) || !session.TryCommit(out error))
            {
                if (!string.IsNullOrEmpty(error)) _owner.SetPatternEditStatus(L.T("删除图层失败：", "Could not delete the layer: ") + error, true);
                return;
            }
            _owner.RefreshSvTrackHost();
            _owner.SetPatternEditStatus(L.T("已删除图层", "Layer deleted"), false);
            InvalidatePattern();
        }

        void InvalidateLayerDragFeedback()
        {
            InvalidatePattern();
            if (!_preview.ToolbarRect.IsEmpty) _preview.Invalidate(_preview.ToolbarRect);
        }

        void DrawLayerDeleteGradient(Rectangle view, Action<Rectangle, Color> fill)
        {
            if (!_headerDragCanDelete || !IsHeaderLayerDeletePoint(_headerDragPointer, view)) return;
            int depth = Math.Min(view.Height, _preview.PreviewLayoutPixel(54));
            int bands = Math.Min(depth, 32);
            for (int i = 0; i < bands; i++)
            {
                int top = view.Top + depth * i / bands;
                int bottom = view.Top + depth * (i + 1) / bands;
                int alpha = 136 * (bands - i) / bands;
                fill(Rectangle.FromLTRB(view.Left, top, view.Right, bottom), Color.FromArgb(alpha, 221, 45, 63));
            }
        }

        internal void PaintLayerDeleteBadge(Graphics g)
        {
            if (!_headerDragActive) return;
            DrawLayerDeleteBadge(delegate(Rectangle bounds, Color color)
            {
                using (var brush = new SolidBrush(color)) g.FillRectangle(brush, bounds);
            });
        }

        void DrawLayerDeleteBadge(Action<Rectangle, Color> fill)
        {
            if (!_headerDragCanDelete) return;
            Rectangle view = _preview.PatternDropBounds;
            Rectangle toolbar = _preview.ToolbarRect;
            if (view.IsEmpty || toolbar.IsEmpty) return;
            int unit = Math.Max(1, Math.Min(_preview.PreviewLayoutPixel(2), toolbar.Height / 11));
            int left = Math.Max(view.Left, toolbar.Left), right = Math.Min(view.Right, toolbar.Right);
            int x = left < right ? left + (right - left) / 2 : toolbar.Right - 6 * unit;
            x = Math.Max(toolbar.Left + 6 * unit, Math.Min(toolbar.Right - 6 * unit, x));
            int y = toolbar.Top + (toolbar.Height - 11 * unit) / 2 + 5 * unit;
            bool hot = IsHeaderLayerDeletePoint(_headerDragPointer, view);
            Color ink = hot ? Color.FromArgb(255, 228, 230) : BeatmapPreview.PatternMutedTextColor;
            fill(new Rectangle(x - 6 * unit, y - 5 * unit, 12 * unit, 11 * unit),
                hot ? Color.FromArgb(220, 140, 28, 44) : Color.FromArgb(220, 37, 43, 54));
            fill(new Rectangle(x - unit, y - 3 * unit, 2 * unit, unit), ink);
            fill(new Rectangle(x - 4 * unit, y - 2 * unit, 8 * unit, unit), ink);
            fill(new Rectangle(x - 3 * unit, y, unit, 4 * unit), ink);
            fill(new Rectangle(x + 2 * unit, y, unit, 4 * unit), ink);
            fill(new Rectangle(x - 3 * unit, y + 3 * unit, 6 * unit, unit), ink);
        }
    }
}
