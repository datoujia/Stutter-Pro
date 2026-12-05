using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using StutterPro.GpuPreview;

namespace StutterPro
{
    internal enum SvMappingTool { SelectEdit, Ordinary, Batch, Composite, Note, Reverse, Filter, LayoutAdjustment }

    partial class MainForm
    {
        static readonly IList<string> NoMappingSelection = Array.AsReadOnly(new string[0]);
        internal event EventHandler MappingSelectionChanged;
        internal event EventHandler MappingSourceChanged;
        internal event EventHandler MappingToolChanged;
        internal event EventHandler MappingDocumentChanged;

        internal SvMappingTool MappingTool { get; private set; }
        internal string MappingSourceGroupId { get { return _svTrackHost == null ? "" : _svTrackHost.SelectedGroupId; } }
        internal IList<string> SelectedMappingIds
        {
            get { return _patternPainter == null ? NoMappingSelection : _patternPainter.SelectedMappingIds; }
        }
        internal string SelectedBatchMappingId { get { return _patternPainter == null ? "" : _patternPainter.SelectedBatchMappingId; } }

        internal void SetMappingTool(SvMappingTool tool, bool markDirty = true)
        {
            if (MappingTool == tool || HasMappingEditor) return;
            ApplyMappingTool(tool, true);
            BeatmapDoc page = ToolPage();
            if (page != null && page.EditorTool != tool)
            {
                page.EditorTool = tool;
                if (markDirty) MarkDirty();
            }
        }

        // Blank tabs also own a BeatmapDoc. During project transitions the UI
        // can still contain IDs belonging to the previous project.
        BeatmapDoc ToolPage()
        {
            if (_docs.Count == 0 || !ReferenceEquals(_beatmapTabsOwner, Current) ||
                _beatmapTabActive < 0 || _beatmapTabActive >= _beatmapTabIds.Count) return null;
            return Current.FindBeatmapById(_beatmapTabIds[_beatmapTabActive]);
        }

        void ApplyMappingTool(SvMappingTool tool, bool focusLayout)
        {
            MappingTool = tool;
            if (_beatmapPreview != null) _beatmapPreview.LayoutAdjustmentActive = tool == SvMappingTool.LayoutAdjustment;
            if (_beatmapPreview != null) _beatmapPreview.SetNoteTool(tool);
            if (focusLayout && tool == SvMappingTool.LayoutAdjustment && _beatmapPreview != null && _beatmapPreview.CanFocus) _beatmapPreview.Focus();
            if (_patternPainter != null) _patternPainter.ReleaseDraftAndCapture();
            if (MappingToolChanged != null) MappingToolChanged(this, EventArgs.Empty);
        }

        internal void SetMappingSource(string sheetId, string groupId)
        {
            if (_svTrackHost != null) _svTrackHost.SetMappingSource(sheetId, groupId);
        }

        internal void SetSelectedMappings(IEnumerable<string> ids)
        {
            if (_patternPainter == null) return;
            _patternPainter.ReleaseDraftAndCapture();
            _patternPainter.SetSelectedMappings(ids);
        }

        internal bool LocateMapping(string barId)
        {
            if (_patternPainter == null) return false;
            _patternPainter.ReleaseDraftAndCapture();
            return _patternPainter.LocateMapping(barId);
        }

        internal void NotifyMappingSelectionChanged(bool reveal)
        {
            SyncMappingSelection(reveal);
            if (MappingSelectionChanged != null) MappingSelectionChanged(this, EventArgs.Empty);
        }

        internal void NotifyMappingSourceChanged()
        {
            if (MappingSourceChanged != null) MappingSourceChanged(this, EventArgs.Empty);
        }

        void NotifyMappingDocumentChanged()
        {
            if (MappingDocumentChanged != null) MappingDocumentChanged(this, EventArgs.Empty);
        }
    }

    internal sealed partial class MainFormPatternPainter
    {
        static readonly Color BrushColor = Color.FromArgb(103, 184, 255);
        static readonly Color MappingBarFillColor = BeatmapPreview.WithLayerOpacity(BeatmapPreview.TempoGreenColor, 0.20);
        static readonly Color BatchOutlineColor = Color.Orange;
        static readonly Color BatchFillColor = BeatmapPreview.WithLayerOpacity(BatchOutlineColor, 0.20);
        readonly Dictionary<string, PreviewBarSnapshot> _mappingsById =
            new Dictionary<string, PreviewBarSnapshot>(StringComparer.Ordinal);
        HashSet<string> _selectedMappingSet = new HashSet<string>(StringComparer.Ordinal);
        IList<string> _selectedMappingIds = Array.AsReadOnly(new string[0]);
        string _brushTrackId = "";
        long _brushChartGeneration;
        double _brushStartTime;
        double _brushTrackFraction;
        Point _brushStartPointer;
        Point _brushPointer;
        bool _brushMoved;
        MappingBrushBounds _paintBrush;

        struct MappingBrushBounds
        {
            internal Rectangle Rect;
            internal int Left, Right;
            internal double Start, End;

            internal bool Intersects(PreviewBarSnapshot bar, Rectangle track)
            {
                return track.Left < Right && track.Right > Left && bar.StartMs < End && bar.EndMs > Start;
            }
        }

        internal IList<string> SelectedMappingIds { get { return _selectedMappingIds; } }
        internal string SelectedBatchMappingId
        {
            get
            {
                if (_selectedMappingIds.Count != 1) return "";
                string id = _selectedMappingIds[0];
                PreviewBarSnapshot snapshot;
                return _mappingsById.TryGetValue(id, out snapshot) && snapshot.Kind == PreviewMappingBarKind.BatchOuter ? id : "";
            }
        }
        bool BrushActive { get { return _brushTrackId.Length > 0; } }
        string MappingHandleId
        {
            get
            {
                if (_owner.HasMappingEditor) return _owner.MappingEditorBarId;
                return _owner.MappingTool == SvMappingTool.SelectEdit && _selectedMappingIds.Count == 1 ? _selectedMappingIds[0] : "";
            }
        }

        bool ShowMappingHandles(PreviewBarSnapshot bar)
        {
            return _paintBrush.Rect.IsEmpty && bar.Id == MappingHandleId && _lastGeometry.Tracks[bar.TrackIndex].Visible;
        }

        void ShowMappingTip(PreviewBarSnapshot bar)
        {
            SetHoverTip(MappingStatus(bar, bar.SourceName));
        }

        static string MappingStatus(PreviewBarSnapshot bar, string prefix)
        {
            string text = prefix;
            if (!string.IsNullOrEmpty(bar.StatusText)) text += (text.Length == 0 ? "" : " · ") + bar.StatusText;
            if (!string.IsNullOrEmpty(bar.ParticipationStatus)) text += (text.Length == 0 ? "" : " · ") + bar.ParticipationStatus;
            return text;
        }

        internal void ClearMappingContext()
        {
            _mappingsById.Clear();
            _trackPositiveScales.Clear();
            _lastGeometry = null;
            ClearAll();
        }

        internal void RefreshMappingSelection(List<PreviewBarSnapshot> bars)
        {
            _mappingsById.Clear();
            foreach (PreviewBarSnapshot bar in bars)
                if (bar.Id.Length > 0 && bar.Kind != PreviewMappingBarKind.BatchMember) _mappingsById[bar.Id] = bar;
            SetSelectedMappings(_selectedMappingIds);
        }

        internal void SetSelectedMappings(IEnumerable<string> ids, bool reveal = true)
        {
            var selected = new HashSet<string>(StringComparer.Ordinal);
            var ordered = new List<string>();
            if (ids != null)
                foreach (string id in ids)
                    if (!string.IsNullOrEmpty(id) && _mappingsById.ContainsKey(id) && selected.Add(id)) ordered.Add(id);
            if (ordered.Count != 0) SelectTrack(null);
            _selectedBarId = ordered.Count == 1 && _mappingsById[ordered[0]].Kind == PreviewMappingBarKind.Ordinary
                ? ordered[0] : "";
            if (_selectedMappingSet.SetEquals(selected)) return;
            _selectedMappingSet = selected;
            _selectedMappingIds = ordered.AsReadOnly();
            InvalidatePattern();
            _owner.NotifyMappingSelectionChanged(reveal);
        }

        void SelectMapping(string id)
        {
            SetSelectedMappings(string.IsNullOrEmpty(id) ? null : new[] { id });
        }

        void SelectTrack(string id, bool toggle = false)
        {
            id = id ?? "";
            if (id.Length > 0) SelectMapping(null);
            if (toggle && id.Length > 0 && id != "base")
            {
                _selectedTrackIds.Remove("base");
                if (_selectedTrackIds.Add(id)) _selectedId = id;
                else
                {
                    _selectedTrackIds.Remove(id);
                    _selectedId = "";
                    foreach (string remaining in _selectedTrackIds) { _selectedId = remaining; break; }
                }
            }
            else
            {
                if (_selectedId == id && _selectedTrackIds.Count <= 1) return;
                _selectedTrackIds.Clear();
                if (id.Length > 0) _selectedTrackIds.Add(id);
                _selectedId = id;
            }
            InvalidatePattern();
        }

        internal void ClearSelectionForNoteEdit()
        {
            SelectTrack(null);
            SelectMapping(null);
            InvalidatePattern();
        }

        internal ICollection<string> TrackSelectionFor(string contextId)
        {
            if (_selectedTrackIds.Contains(contextId)) return new List<string>(_selectedTrackIds);
            return new[] { contextId };
        }

        bool IsMappingMarked(PreviewBarSnapshot bar)
        {
            if (bar.Kind == PreviewMappingBarKind.BatchMember)
                return _owner.HasGeneratedSettings && bar.BatchOwnerId == _owner.GeneratedSettingsId
                    && bar.MemberIndex == _owner.PickedGeneratedMember;
            if (_owner.HasMappingEditor) return bar.Id == _owner.MappingEditorBarId;
            if (_paintBrush.Rect.IsEmpty) return _selectedMappingSet.Contains(bar.Id);
            return _paintBrush.Intersects(bar, bar.Rect);
        }

        static Color BatchOutlineInk(PreviewBarSnapshot outer, bool selected)
        {
            Color color = outer.IsCompound && outer.State == PreviewBarSourceState.Invalid
                ? BeatmapPreview.PatternBarMissingColor : BatchOutlineColor;
            return BeatmapPreview.WithLayerOpacity(color, selected ? 1.0 : outer.DrawOpacity);
        }

        static Color GradientCenter(Color a, Color b)
        {
            return Color.FromArgb((a.A + b.A) / 2, (a.R + b.R) / 2, (a.G + b.G) / 2, (a.B + b.B) / 2);
        }

        internal bool LocateMapping(string barId)
        {
            PreviewBarSnapshot bar;
            if (string.IsNullOrEmpty(barId) || !_mappingsById.TryGetValue(barId, out bar) || _preview == null) return false;
            SelectMapping(barId);
            int offset;
            if (_preview.TryGetMappingTrackOffset(bar.TrackId, _offset, out offset)) _offset = offset;
            _preview.SeekMappingTime(bar.StartMs + (bar.EndMs - bar.StartMs) * 0.5);
            string status = MappingStatus(bar, "");
            if (status.Length > 0) _owner.SetPatternEditStatus(status, false);
            InvalidatePattern();
            return true;
        }

        void BeginBrush(PatternTrack track, Point point)
        {
            CancelBarDraft();
            _brushTrackId = track.TrackId;
            _brushChartGeneration = _preview.PatternChartGeneration;
            _brushStartTime = _preview.TimeAtY(point.Y);
            _brushTrackFraction = (double)(point.X + _offset - track.Rect.Left) / track.Rect.Width;
            _brushStartPointer = _brushPointer = point;
        }

        void UpdateBrush(Point point)
        {
            _brushPointer = point;
            _brushMoved |= point != _brushStartPointer;
            InvalidatePattern();
        }

        void CancelBrush()
        {
            _brushTrackId = "";
            _brushMoved = false;
            _paintBrush = default(MappingBrushBounds);
        }

        MappingBrushBounds ComputeBrush(PreviewGeometrySnapshot geometry)
        {
            var bounds = new MappingBrushBounds();
            if (!BrushActive || !_brushMoved || geometry == null || geometry.ChartGeneration != _brushChartGeneration) return bounds;
            Rectangle body = VisibleBodyContent(geometry);
            if (body.IsEmpty) return bounds;
            PatternTrack anchor = null;
            foreach (PatternTrack track in geometry.Tracks)
                if (track.TrackId == _brushTrackId) { anchor = track; break; }
            if (anchor == null) return bounds;
            int startX = anchor.Rect.Left + (int)Math.Round(anchor.Rect.Width * _brushTrackFraction);
            int endX = Math.Max(body.Left, Math.Min(body.Right - 1, _brushPointer.X + _offset));
            int endY = Math.Max(body.Top, Math.Min(body.Bottom - 1, _brushPointer.Y));
            double endTime = _preview.TimeAtY(endY);
            int startY = (int)Math.Round(_preview.YOf(_brushStartTime));
            bounds.Left = Math.Min(startX, endX);
            bounds.Right = Math.Max(startX, endX) + 1;
            bounds.Start = Math.Min(_brushStartTime, endTime);
            bounds.End = Math.Max(_brushStartTime, endTime);
            bounds.Rect = Rectangle.FromLTRB(bounds.Left - _offset, Math.Min(startY, endY),
                bounds.Right - _offset, Math.Max(startY, endY) + 1);
            return bounds;
        }

        void CompleteBrush(Point point)
        {
            UpdateBrush(point);
            PreviewGeometrySnapshot geometry = _preview.BuildPatternGeometrySnapshot();
            _lastGeometry = geometry;
            ClampOffset(geometry);
            MappingBrushBounds brush = ComputeBrush(geometry);
            bool invalidated = _brushMoved && brush.Rect.IsEmpty;
            CancelBrush();
            if (invalidated) return;
            var selected = new List<string>();
            if (!brush.Rect.IsEmpty)
                foreach (PreviewBarSnapshot bar in _mappingsById.Values)
                {
                    int track = _preview.PatternBarTrackIndex(geometry, bar.TrackId);
                    if (bar.Visible && track > 0 && track < geometry.Tracks.Length
                        && brush.Intersects(bar, geometry.Tracks[track].Rect)) selected.Add(bar.Id);
                }
            SetSelectedMappings(selected);
        }

        void DrawBrush(Graphics graphics)
        {
            if (_paintBrush.Rect.IsEmpty) return;
            using (var pen = new Pen(BrushColor, Math.Max(1f, _preview.PreviewLayoutPixel(1f))))
            {
                pen.DashStyle = DashStyle.Dash;
                Rectangle rect = _paintBrush.Rect;
                graphics.DrawRectangle(pen, rect.Left, rect.Top, rect.Width - 1, rect.Height - 1);
            }
        }

        void DrawGpuBrush(GpuPreviewViewport viewport, GpuMeshFrame mesh, Rectangle body)
        {
            if (_paintBrush.Rect.IsEmpty) return;
            Rectangle rect = _paintBrush.Rect;
            var map = new GpuCurveMap(viewport);
            float width = map.Width(1);
            uint ink = GpuCurveRgba(BrushColor);
            GpuCurveDash(mesh, map, false, rect.Top, rect.Left, rect.Right, body, width, ink);
            GpuCurveDash(mesh, map, false, rect.Bottom - 1, rect.Left, rect.Right, body, width, ink);
            GpuCurveDash(mesh, map, true, rect.Left, rect.Top, rect.Bottom, body, width, ink);
            GpuCurveDash(mesh, map, true, rect.Right - 1, rect.Top, rect.Bottom, body, width, ink);
        }
    }
}
