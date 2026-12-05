using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using RangeKeys = System.Windows.Forms.Keys;

namespace StutterPro
{
    internal enum SvRangeTrack { Osu, Output }
    internal enum SvRangeAction { Settings, Time, Delete, Generate }

    partial class BeatmapPreview
    {
        sealed class ReverseRange
        {
            internal string Id;
            internal SvRangeTrack Track;
            internal double Start, End;
        }

        sealed class ReverseRangeState
        {
            internal readonly List<ReverseRange> Ranges = new List<ReverseRange>();
            internal string Selected = "";
        }

        enum RangeGesture { Create, Move, Start, End }

        sealed class RangeDrag
        {
            internal SvRangeTrack Track;
            internal string Id;
            internal RangeGesture Gesture;
            internal double Anchor, RawAnchor, OriginalStart, OriginalEnd, Start, End;
            internal Point Down, Pointer;
            internal bool Moved, Exact;
            internal FilterTimingMarker[] SnapMarkers;
        }

        static readonly SvFilterData[] EmptyFilterRanges = new SvFilterData[0];
        readonly ConditionalWeakTable<BeatmapDoc, ReverseRangeState> _reverseRangesByBeatmap =
            new ConditionalWeakTable<BeatmapDoc, ReverseRangeState>();
        readonly ReverseRangeState _unboundReverseRanges = new ReverseRangeState();
        ReverseRangeState _beatmapReverseRanges;
        ReverseRangeState CurrentReverseRanges { get { return _beatmapReverseRanges ?? _unboundReverseRanges; } }
        List<ReverseRange> _reverseRanges { get { return CurrentReverseRanges.Ranges; } }
        string _selectedReverseRange { get { return CurrentReverseRanges.Selected; } set { CurrentReverseRanges.Selected = value; } }
        IList<SvFilterData> _filterRanges = EmptyFilterRanges;
        string _selectedFilterRange = "", _svRangeEditorId = "";
        double _svRangeEditorStart, _svRangeEditorEnd;
        RangeDrag _svRangeDrag;
        bool _releasingSvRangeCapture;

        internal Func<string, bool> CanEditSvRange;
        internal Func<bool, double, double, bool> GenerateReverseRange;
        internal Action<string, double, double> CommitFilterRange;
        internal Action<string, double, double> UpdateSvRangeEditor;
        internal Action<string, SvRangeAction> RequestSvRangeAction;
        internal Func<bool, string, bool> HandleFilterClipboard;
        internal Action<string, bool> SvRangeStatus;

        bool FilterToolActive { get { return _noteTool == SvMappingTool.Filter; } }
        bool ReverseToolActive { get { return _noteTool == SvMappingTool.Reverse; } }

        internal void SetSvRangesForHost(BeatmapDoc target)
        {
            _beatmapReverseRanges = target == null ? null : _reverseRangesByBeatmap.GetValue(target, delegate { return new ReverseRangeState(); });
            _filterRanges = target == null ? (IList<SvFilterData>)EmptyFilterRanges : target.SvFilters;
            if (FindFilterRange(_selectedFilterRange) == null) _selectedFilterRange = "";
            InvalidateSvRanges();
        }

        internal void ForgetSvRangesForHost(BeatmapDoc target)
        {
            if (target != null) _reverseRangesByBeatmap.Remove(target);
        }

        internal void SelectFilterRange(string id)
        {
            _selectedFilterRange = id ?? "";
            InvalidateSvRanges();
        }

        internal void SetSvRangeEditorDraft(string id, double start, double end)
        {
            _svRangeEditorId = id ?? "";
            _svRangeEditorStart = start;
            _svRangeEditorEnd = end;
            InvalidateSvRanges();
        }

        void InvalidateSvRanges()
        {
            if (!_greenColumn.IsEmpty) Invalidate(_greenColumn);
            if (!_patternRect.IsEmpty && (ReverseToolActive || _reverseRanges.Count > 0)) Invalidate(_patternRect);
        }

        void ResetSvRangeContext()
        {
            CancelSvRangeDrag();
            _beatmapReverseRanges = null;
            _unboundReverseRanges.Ranges.Clear();
            _unboundReverseRanges.Selected = _selectedFilterRange = _svRangeEditorId = "";
            _filterRanges = EmptyFilterRanges;
            InvalidateFilterTimingMarkers();
        }

        SvFilterData FindFilterRange(string id)
        {
            if (!string.IsNullOrEmpty(id))
                foreach (SvFilterData range in _filterRanges)
                    if (range.Id == id) return range;
            return null;
        }

        internal bool TryGetReverseRange(string id, out double start, out double end)
        {
            ReverseRange range = _reverseRanges.Find(r => r.Id == id);
            start = range == null ? 0 : range.Start;
            end = range == null ? 0 : range.End;
            return range != null;
        }

        internal bool TrySetReverseRange(string id, double start, double end, out string error)
        {
            ReverseRange range = _reverseRanges.Find(r => r.Id == id);
            if (range == null) { error = L.T("逆向条已变化", "The reverse range has changed."); return false; }
            return SaveReverseRange(range.Track, id, start, end, out error);
        }

        bool SaveReverseRange(SvRangeTrack track, string id, double start, double end, out string error)
        {
            error = "";
            if (double.IsNaN(start) || double.IsInfinity(end) || start < 0 || !(end > start))
            { error = L.T("请输入有效的起止时间", "Enter valid start and end times."); return false; }
            foreach (ReverseRange other in _reverseRanges)
                if (other.Id != id && other.Track == track && other.Start < end && start < other.End)
                { error = L.T("同轨逆向条不能重叠", "Reverse ranges on the same track cannot overlap."); return false; }
            ReverseRange range = _reverseRanges.Find(r => r.Id == id);
            if (range == null)
            {
                range = new ReverseRange { Id = Guid.NewGuid().ToString("N"), Track = track };
                _reverseRanges.Add(range);
            }
            range.Start = start;
            range.End = end;
            _selectedReverseRange = range.Id;
            InvalidateSvRanges();
            return true;
        }

        Rectangle OutputRangeBody()
        {
            if (!LeftSvDrawing || _greenColumn.IsEmpty) return Rectangle.Empty;
            int top = LeftTrackTitle(_greenColumn).Bottom;
            Rectangle row, rail, thumb;
            EnsureLeftTrackScales();
            if (TryLeftTrackScrollbar(1, out row, out rail, out thumb)) top = Math.Max(top, row.Bottom);
            return Rectangle.FromLTRB(_greenColumn.Left, top, _greenColumn.Right, Math.Max(top, _greenColumn.Bottom));
        }

        Rectangle SvRangeBodyAt(Point point, out SvRangeTrack track)
        {
            track = SvRangeTrack.Output;
            if (!_has || (!ReverseToolActive && !FilterToolActive)) return Rectangle.Empty;
            Rectangle output = OutputRangeBody();
            if (output.Contains(point)) return output;
            if (!ReverseToolActive || !RightSvDrawing) return Rectangle.Empty;
            var painter = _patternPainter as MainFormPatternPainter;
            if (painter == null) return Rectangle.Empty;
            Rectangle osu = painter.OsuReverseBody();
            if (!osu.Contains(point)) return Rectangle.Empty;
            track = SvRangeTrack.Osu;
            return osu;
        }

        void ReadRangeDraft(string id, ref double start, ref double end)
        {
            if (_svRangeEditorId == id)
            {
                start = _svRangeEditorStart;
                end = _svRangeEditorEnd;
            }
        }

        bool HitRange(double start, double end, bool selected, Rectangle body, Point point, out RangeGesture gesture)
        {
            float head = YOf(start), tail = YOf(end);
            float headDistance = Math.Abs(point.Y - head), tailDistance = Math.Abs(point.Y - tail);
            bool nearHandle = selected && Math.Abs(point.X - (body.Left + body.Width / 2f)) <= PreviewLayoutPixel(8f);
            float band = PreviewLayoutPixel(nearHandle ? 8f : 3f);
            bool startHit = head >= body.Top && head < body.Bottom && headDistance <= band;
            bool endHit = tail >= body.Top && tail < body.Bottom && tailDistance <= band;
            if (startHit || endHit)
            {
                gesture = startHit && (!endHit || headDistance < tailDistance) ? RangeGesture.Start : RangeGesture.End;
                return true;
            }
            gesture = RangeGesture.Move;
            return point.Y >= tail && point.Y < head;
        }

        string FindSvRangeAt(SvRangeTrack track, Rectangle body, Point point, out RangeGesture gesture,
            out double start, out double end)
        {
            if (FilterToolActive)
            {
                for (int i = _filterRanges.Count - 1; i >= 0; i--)
                {
                    SvFilterData range = _filterRanges[i];
                    start = range.StartMs; end = range.EndMs;
                    ReadRangeDraft(range.Id, ref start, ref end);
                    if (HitRange(start, end, range.Id == _selectedFilterRange, body, point, out gesture)) return range.Id;
                }
            }
            else
            {
                for (int i = _reverseRanges.Count - 1; i >= 0; i--)
                {
                    ReverseRange range = _reverseRanges[i];
                    if (range.Track != track) continue;
                    start = range.Start; end = range.End;
                    ReadRangeDraft(range.Id, ref start, ref end);
                    if (HitRange(start, end, range.Id == _selectedReverseRange, body, point, out gesture)) return range.Id;
                }
            }
            start = end = 0;
            gesture = RangeGesture.Create;
            return "";
        }

        bool TrySvRangeDown(MouseEventArgs e, bool exact)
        {
            SvRangeTrack track;
            Rectangle body = SvRangeBodyAt(e.Location, out track);
            if (body.IsEmpty || (e.Button != MouseButtons.Left && e.Button != MouseButtons.Right)) return false;
            RangeGesture gesture;
            double start, end;
            string id = FindSvRangeAt(track, body, e.Location, out gesture, out start, out end);
            if (CanEditSvRange == null || !CanEditSvRange(id)) return true;
            EndNotePointer(true);
            ClearNoteSelection();
            ClearPatternTransient();
            var painter = _patternPainter as MainFormPatternPainter;
            if (painter != null) painter.ClearSelectionForNoteEdit();
            Focus();
            if (FilterToolActive) _selectedFilterRange = id;
            else _selectedReverseRange = id;
            InvalidateSvRanges();

            if (e.Button == MouseButtons.Right)
            {
                if (id.Length > 0 && _svRangeEditorId.Length == 0) ShowSvRangeMenu(id, e.Location);
                return true;
            }

            double time = TimeAtY(e.Y);
            var drag = new RangeDrag
            {
                Track = track, Id = id, Gesture = gesture, RawAnchor = time,
                OriginalStart = start, OriginalEnd = end, Start = start, End = end,
                Down = e.Location, Pointer = e.Location,
                SnapMarkers = FilterToolActive ? GetFilterTimingMarkers() : null
            };
            drag.Anchor = Math.Max(0, SnapSvRangeTime(time, exact, drag.SnapMarkers));
            if (gesture == RangeGesture.Create) drag.Start = drag.End = drag.Anchor;
            _svRangeDrag = drag;
            Capture = true;
            return true;
        }

        double SnapSvRangeTime(double time, bool exact, FilterTimingMarker[] markers)
        {
            if (exact) return time;
            if (markers != null)
            {
                if (markers.Length == 0) return time;
                int next = FilterMarkerBound(markers, time);
                if (next == 0) return markers[0].Time;
                double before = markers[next - 1].Time;
                if (next == markers.Length || time - before <= markers[next].Time - time) return before;
                return markers[next].Time;
            }
            int divisor = PaintDivisor();
            return CurrentBeatTiming().SnapBeat(time, divisor);
        }

        void UpdateSvRangeDrag(Point point, bool exact, bool timeMoved = false)
        {
            RangeDrag drag = _svRangeDrag;
            if (drag == null) return;
            drag.Pointer = point;
            drag.Exact = exact;
            drag.Moved |= timeMoved || Math.Abs(point.Y - drag.Down.Y) >= PreviewLayoutPixel(3);
            if (!drag.Moved) return;
            ProjectSvRangeDrag(drag);
            InvalidateSvRanges();
        }

        void ProjectSvRangeDrag(RangeDrag drag)
        {
            double time = TimeAtY(drag.Pointer.Y);
            double delta = time - drag.RawAnchor;
            switch (drag.Gesture)
            {
                case RangeGesture.Create:
                    double endpoint = Math.Max(0, SnapSvRangeTime(time, drag.Exact, drag.SnapMarkers));
                    drag.Start = Math.Min(drag.Anchor, endpoint);
                    drag.End = Math.Max(drag.Anchor, endpoint);
                    break;
                case RangeGesture.Move:
                    drag.Start = Math.Max(0, SnapSvRangeTime(drag.OriginalStart + delta, drag.Exact, drag.SnapMarkers));
                    drag.End = drag.Start + (drag.OriginalEnd - drag.OriginalStart);
                    break;
                case RangeGesture.Start:
                    drag.Start = Math.Max(0, SnapSvRangeTime(drag.OriginalStart + delta, drag.Exact, drag.SnapMarkers));
                    break;
                case RangeGesture.End:
                    drag.End = SnapSvRangeTime(drag.OriginalEnd + delta, drag.Exact, drag.SnapMarkers);
                    break;
            }
        }

        bool FinishSvRangeDrag(MouseEventArgs e, bool exact)
        {
            RangeDrag drag = _svRangeDrag;
            if (drag == null || e.Button != MouseButtons.Left) return false;
            UpdateSvRangeDrag(e.Location, exact);
            CancelSvRangeDrag();
            if (!drag.Moved || CanEditSvRange == null || !CanEditSvRange(drag.Id)) return true;
            if (!(drag.End > drag.Start))
            {
                if (drag.Gesture != RangeGesture.Create && SvRangeStatus != null) SvRangeStatus(L.T("开始时间必须早于结束时间", "Start time must precede end time."), true);
                return true;
            }
            if (_svRangeEditorId.Length > 0 && drag.Id == _svRangeEditorId)
            {
                if (UpdateSvRangeEditor != null) UpdateSvRangeEditor(drag.Id, drag.Start, drag.End);
            }
            else if (FilterToolActive)
            {
                if (CommitFilterRange != null) CommitFilterRange(drag.Id, drag.Start, drag.End);
            }
            else if (ReverseToolActive)
            {
                string error;
                if (!SaveReverseRange(drag.Track, drag.Id, drag.Start, drag.End, out error) && SvRangeStatus != null)
                    SvRangeStatus(error, true);
            }
            return true;
        }

        void CancelSvRangeDrag()
        {
            if (_svRangeDrag == null) return;
            _svRangeDrag = null;
            if (Capture)
            {
                _releasingSvRangeCapture = true;
                try { Capture = false; }
                finally { _releasingSvRangeCapture = false; }
            }
            InvalidateSvRanges();
        }

        void CancelHiddenSvRangeDrag()
        {
            if (_svRangeDrag != null && (_svRangeDrag.Track == SvRangeTrack.Output ? !LeftSvDrawing : !RightSvDrawing))
                CancelSvRangeDrag();
        }

        bool UpdateSvRangeHover(Point point)
        {
            SvRangeTrack track;
            Rectangle body = SvRangeBodyAt(point, out track);
            if (body.IsEmpty) return false;
            RangeGesture gesture;
            double start, end;
            FindSvRangeAt(track, body, point, out gesture, out start, out end);
            Cursor = gesture == RangeGesture.Create ? Cursors.Cross :
                gesture == RangeGesture.Move ? Cursors.SizeAll : Cursors.SizeNS;
            return true;
        }

        void ShowSvRangeMenu(string id, Point point)
        {
            bool filter = FilterToolActive;
            var menu = Ui.CreateContextMenu();
            menu.Closed += delegate
            {
                if (IsHandleCreated && !IsDisposed) BeginInvoke(new Action(menu.Dispose));
                else menu.Dispose();
            };
            if (filter) menu.Items.Add(L.T("滤镜设置…", "Filter Settings…"), null, delegate { RunSvRangeAction(id, true, SvRangeAction.Settings); });
            menu.Items.Add(L.T("精确编辑起止时间…", "Edit Start and End Times…"), null, delegate { RunSvRangeAction(id, filter, SvRangeAction.Time); });
            menu.Items.Add(L.T("删除", "Delete"), null, delegate { RunSvRangeAction(id, filter, SvRangeAction.Delete); });
            if (!filter) menu.Items.Add(L.T("生成图案", "Generate Pattern"), null, delegate { RunSvRangeAction(id, false, SvRangeAction.Generate); });
            menu.Show(this, point);
        }

        void RunSvRangeAction(string id, bool filter, SvRangeAction action)
        {
            if (CanEditSvRange == null || !CanEditSvRange(id) || filter != FilterToolActive ||
                (!filter && !ReverseToolActive)) return;
            if (!filter && action != SvRangeAction.Time)
            {
                ReverseRange range = _reverseRanges.Find(r => r.Id == id);
                if (range == null) return;
                if (action == SvRangeAction.Generate && (GenerateReverseRange == null ||
                    !GenerateReverseRange(range.Track == SvRangeTrack.Output, range.Start, range.End))) return;
                CurrentReverseRanges.Ranges.Remove(range);
                if (CurrentReverseRanges.Selected == id) CurrentReverseRanges.Selected = "";
                InvalidateSvRanges();
                return;
            }
            if (RequestSvRangeAction != null) RequestSvRangeAction(id, action);
        }

        bool HandleSvRangeKey(RangeKeys key)
        {
            if (key == RangeKeys.Escape && _svRangeDrag != null) { CancelSvRangeDrag(); return true; }
            if ((!FilterToolActive && !ReverseToolActive) || _svRangeEditorId.Length > 0) return false;
            string id = FilterToolActive ? _selectedFilterRange : _selectedReverseRange;
            if (FilterToolActive && LeftSvDrawing && _svRangeDrag == null && HandleFilterClipboard != null)
            {
                if (key == (RangeKeys.Control | RangeKeys.C) && id.Length > 0) return HandleFilterClipboard(true, id);
                if (key == (RangeKeys.Control | RangeKeys.V)) return HandleFilterClipboard(false, id);
            }
            if (_svRangeDrag != null || id.Length == 0) return false;
            if (FilterToolActive && !LeftSvDrawing) return false;
            if (ReverseToolActive)
            {
                ReverseRange range = _reverseRanges.Find(r => r.Id == id);
                if (range == null || (range.Track == SvRangeTrack.Output ? !LeftSvDrawing : !RightSvDrawing)) return false;
            }
            if (key == RangeKeys.Delete) { RunSvRangeAction(id, FilterToolActive, SvRangeAction.Delete); return true; }
            if (key == RangeKeys.Enter && ReverseToolActive) { RunSvRangeAction(id, false, SvRangeAction.Generate); return true; }
            return false;
        }
    }
}
