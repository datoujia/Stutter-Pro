using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using NoteKeys = System.Windows.Forms.Keys;

namespace StutterPro
{
    partial class BeatmapPreview
    {
        internal delegate bool NoteCommit(OsuChart expected, string text, out string error);
        internal NoteCommit CommitNotes;
        internal Func<bool> CanEditNotes;
        internal Action NoteSelectionStarted;
        internal Action<string, bool> NoteEditStatus;
        internal bool NoteClipboardActive { get { return _noteFocus; } }

        enum NoteGesture { None, Create, Box, Move, ResizeHead, ResizeTail }
        enum NotePart { None, Body, Head, Tail }

        sealed class NoteLaneIndex
        {
            internal readonly List<OsuHitObject> Notes = new List<OsuHitObject>();
            int[] _maxEnds;
            int _leaf;

            internal void Build()
            {
                _leaf = 1;
                while (_leaf < Notes.Count) _leaf *= 2;
                _maxEnds = new int[_leaf * 2];
                for (int i = 0; i < Notes.Count; i++) _maxEnds[_leaf + i] = Notes[i].EndTime;
                for (int i = _leaf - 1; i > 0; i--) _maxEnds[i] = Math.Max(_maxEnds[i * 2], _maxEnds[i * 2 + 1]);
            }

            internal int Visit(double from, double to, int remaining, Action<OsuHitObject> visit)
            {
                return Visit(1, 0, _leaf, from, to, remaining, visit);
            }

            int Visit(int node, int first, int end, double from, double to, int remaining, Action<OsuHitObject> visit)
            {
                if (remaining == 0 || first >= Notes.Count || Notes[first].Time > to || _maxEnds[node] < from) return remaining;
                if (end - first == 1)
                {
                    visit(Notes[first]);
                    return remaining - 1;
                }
                int middle = first + (end - first) / 2;
                remaining = Visit(node * 2, first, middle, from, to, remaining, visit);
                return Visit(node * 2 + 1, middle, end, from, to, remaining, visit);
            }
        }

        struct NoteShape
        {
            internal RectangleF Head, Body, Tail;

            internal NotePart Hit(Point point)
            {
                if (NoteHeadContains(Head, point)) return NotePart.Head;
                if (Tail.Contains(point))
                {
                    float half = Tail.Width / 2;
                    float halfAtY = half * (point.Y - Tail.Top) / Tail.Height;
                    if (Math.Abs(point.X - (Tail.Left + half)) <= halfAtY) return NotePart.Tail;
                }
                return Body.Contains(point) ? NotePart.Body : NotePart.None;
            }

            internal bool Intersects(RectangleF area)
            {
                if ((Head.Width > 0 && NoteHeadIntersects(Head, area)) || (Body.Width > 0 && area.IntersectsWith(Body))) return true;
                if (Tail.Width <= 0 || !area.IntersectsWith(Tail)) return false;
                float bottom = Math.Min(area.Bottom, Tail.Bottom);
                float half = Tail.Width / 2;
                float halfAtY = half * (bottom - Tail.Top) / Tail.Height;
                float center = Tail.Left + half;
                return area.Left < center + halfAtY && area.Right > center - halfAtY;
            }
        }

        readonly HashSet<OsuHitObject> _noteSelection = new HashSet<OsuHitObject>();
        NoteLaneIndex[] _noteLanes;
        readonly List<OsuTimingPoint> _noteSnapReds = new List<OsuTimingPoint>();
        OsuChart _noteIndexedChart, _noteGestureChart;
        SvMappingTool _noteTool;
        NoteGesture _noteGesture;
        bool _noteCapture, _releasingNoteCapture, _noteFocus, _noteMoved, _noteExact, _noteCtrl, _noteToggleOnClick;
        Point _noteDown, _notePointer;
        double _noteAnchorTime, _noteAnchorColumn;
        int _noteAnchorLane, _noteAnchorStart, _noteLaneDelta, _noteEndpoint;
        int _noteMinLaneDelta, _noteMaxLaneDelta;
        long _noteTimeDelta;
        int _emptyNoteEnd;
        OsuHitObject _noteAnchorObject;
        static bool NoteExactModifier { get { return (Control.ModifierKeys & NoteKeys.Shift) != 0; } }

        internal void SetNoteTool(SvMappingTool tool)
        {
            if (_noteTool == tool) return;
            CancelSvRangeDrag();
            InvalidateSvRanges();
            _noteTool = tool;
            InvalidateSvRanges();
            EndNotePointer(true);
            if (tool != SvMappingTool.Note && tool != SvMappingTool.SelectEdit) ClearNoteSelection();
        }

        void ResetNoteEditContext()
        {
            EndNotePointer(true);
            ClearNoteSelection();
            _noteIndexedChart = null;
            _noteLanes = null;
            _noteSnapReds.Clear();
            _emptyNoteEnd = 0;
        }

        internal bool ApplyEditedNoteChart(OsuChart chart, double? baseBpm = null, bool timingChanged = false)
        {
            if (chart == null || _chart == null || chart.Mode != 3 || chart.Keys != _chart.Keys
                || !string.Equals(chart.Path, _chart.Path, StringComparison.OrdinalIgnoreCase)) return false;
            int oldEnd = TimelineEndMs;
            double oldBaseBpm = EffectiveBaseBpm;
            ResetNoteEditContext();
            _chart = chart;
            if (baseBpm.HasValue) _baseBpm = SanitizeBaseBpm(baseBpm.Value);
            _has = true;
            _lastError = "";
            _first = chart.FirstTime;
            _last = chart.LastTime;
            if (chart.HitObjects.Count == 0) _emptyNoteEnd = EmptyNoteEnd(chart, oldEnd);
            long maxHold = 0;
            foreach (OsuHitObject note in chart.HitObjects) maxHold = Math.Max(maxHold, (long)note.EndTime - note.Time);
            _maxHold = (int)Math.Min(int.MaxValue, maxHold + 1000);
            _averageSpeedNotePoints = null;
            InvalidateAverageSpeedMap();
            if (timingChanged)
            {
                SetTimingReferenceBeat(chart);
                _svFinalPreview = _svFinalResult == null ? null : _svFinalResult.WithPreviewRedResets(chart);
            }
            if (timingChanged || Math.Abs(EffectiveBaseBpm - oldBaseBpm) > 1e-9) RebuildDistanceMap();
            InvalidateChartPaintCaches();
            RecalcLayout();
            Invalidate();
            FireViewChanged();
            return true;
        }

        void SetTimingReferenceBeat(OsuChart chart)
        {
            _refBeat = 500;
            foreach (OsuTimingPoint point in chart.UninheritedPoints)
            {
                if (point.BeatLength > 0.0001) { _refBeat = point.BeatLength; break; }
            }
        }

        internal bool ApplyRefreshedTimingChart(OsuChart chart, double effectiveBaseBpm)
        {
            if (chart == null || _chart == null || chart.Mode != _chart.Mode || chart.Keys != _chart.Keys
                || !string.Equals(chart.Path, _chart.Path, StringComparison.OrdinalIgnoreCase)
                || chart.HitObjects.Count != _chart.HitObjects.Count) return false;
            var selected = new List<int>();
            for (int i = 0; i < chart.HitObjects.Count; i++)
            {
                OsuHitObject before = _chart.HitObjects[i], after = chart.HitObjects[i];
                if (before.Time != after.Time || before.EndTime != after.EndTime || before.Type != after.Type
                    || before.Column != after.Column || before.HitSound != after.HitSound || before.X != after.X || before.Y != after.Y) return false;
                if (_noteSelection.Contains(before)) selected.Add(i);
            }
            bool focused = _noteFocus;
            int emptyEnd = _emptyNoteEnd;
            ResetNoteEditContext();
            _chart = chart;
            _baseBpm = SanitizeBaseBpm(effectiveBaseBpm);
            SetTimingReferenceBeat(chart);
            _emptyNoteEnd = chart.HitObjects.Count == 0 ? EmptyNoteEnd(chart, emptyEnd) : emptyEnd;
            foreach (int index in selected) _noteSelection.Add(chart.HitObjects[index]);
            _noteFocus = focused;
            _averageSpeedNotePoints = null;
            InvalidateAverageSpeedMap();
            _svFinalPreview = _svFinalResult == null ? null : _svFinalResult.WithPreviewRedResets(chart);
            RebuildDistanceMap();
            InvalidateChartPaintCaches();
            Invalidate();
            FireViewChanged();
            return true;
        }

        static int EmptyNoteEnd(OsuChart chart, int priorEnd)
        {
            int lastTiming = chart.TimingPoints.Count == 0 ? 0 : chart.TimingPoints[chart.TimingPoints.Count - 1].Time;
            return Math.Max(30000, Math.Max(lastTiming, priorEnd));
        }

        void EnsureNoteEditIndex()
        {
            if (ReferenceEquals(_noteIndexedChart, _chart)) return;
            _noteLanes = new NoteLaneIndex[_keys];
            for (int i = 0; i < _keys; i++) _noteLanes[i] = new NoteLaneIndex();
            foreach (OsuHitObject note in _chart.HitObjects)
                if (note.Column >= 0 && note.Column < _noteLanes.Length) _noteLanes[note.Column].Notes.Add(note);
            foreach (NoteLaneIndex lane in _noteLanes) lane.Build();
            _noteSnapReds.Clear();
            foreach (OsuTimingPoint red in PreviewDistanceMap.ExactRedOrder(_chart.UninheritedPoints))
                if (red.BeatLength > 0.0001 && !double.IsInfinity(red.BeatLength)) _noteSnapReds.Add(red);
            _noteIndexedChart = _chart;
        }

        Rectangle NoteEditArea()
        {
            if (!_notesHeadsVisible || _stage.Width < 2 || _stage.Height < 2) return Rectangle.Empty;
            Rectangle cover = BottomCoverBounds();
            if (cover.IsEmpty) return _stage;
            return cover.Top <= _stage.Top ? Rectangle.Empty : Rectangle.FromLTRB(_stage.Left, _stage.Top, _stage.Right, cover.Top);
        }

        float NoteLaneWidth { get { return _stage.Width / (float)Math.Max(1, _keys); } }

        int NoteLaneAt(int x)
        {
            return Math.Max(0, Math.Min(_keys - 1, (int)Math.Floor((x - _stage.Left) / NoteLaneWidth)));
        }

        NoteShape ShapeOfNote(int lane, int start, int end, bool draft)
        {
            float width = NoteLaneWidth;
            float left = _stage.Left + lane * width;
            float head = NoteBottomY(start), height = NoteDrawHeight;
            var shape = new NoteShape();
            if (draft || _notesHeadsOpacity > 0) shape.Head = new RectangleF(left, head - height, width, height);
            if (end > start)
            {
                float tail = NoteBottomY(end);
                if (draft || (_holdBodiesVisible && _holdBodiesOpacity > 0))
                    shape.Body = new RectangleF(left, tail, width, Math.Max(1f, head - tail));
                if (draft || (_holdTailsVisible && _holdTailsOpacity > 0)) shape.Tail = new RectangleF(left, tail - height, width, height);
            }
            return shape;
        }

        OsuHitObject HitEditableNote(Point point, out NotePart part)
        {
            NotePart bestPart = NotePart.None;
            EnsureNoteEditIndex();
            NoteLaneIndex lane = _noteLanes[NoteLaneAt(point.X)];
            double from = TimeAtY(point.Y + NoteDrawHeight + SubdivisionLineWidthPx + 2);
            double to = TimeAtY(point.Y - 2);
            OsuHitObject best = null;
            lane.Visit(from, to, int.MaxValue, note =>
            {
                NotePart hit = ShapeOfNote(note.Column, note.Time, note.EndTime, false).Hit(point);
                if (hit == NotePart.None || (int)hit < (int)bestPart) return;
                best = note;
                bestPart = hit;
            });
            part = bestPart;
            return best;
        }

        int SnapNoteTime(double time, bool exact)
        {
            if (exact || _noteSnapReds.Count == 0) return OsuChart.TruncateTime(time);
            if (PaintDivisor() == 0) return OsuChart.TruncateTime(SnapMeasureTime(time));
            int first = 0, last = _noteSnapReds.Count;
            int integer = OsuChart.TruncateTime(time);
            while (first < last)
            {
                int mid = first + (last - first) / 2;
                if (_noteSnapReds[mid].TimeExact <= time) first = mid + 1;
                else last = mid;
            }
            int index = Math.Max(0, first - 1);
            OsuTimingPoint red = _noteSnapReds[index];
            double step = red.BeatLength / PaintDivisor();
            if (!(step > 0.0001)) return integer;
            double beat = Math.Floor((time - red.TimeExact) / step);
            if (index != 0) beat = Math.Max(0, beat);
            double earlier = red.TimeExact + beat * step;
            double later = earlier + step;
            if (index + 1 < _noteSnapReds.Count) later = Math.Min(later, _noteSnapReds[index + 1].TimeExact);
            return OsuChart.TruncateTime(Math.Abs(time - earlier) <= Math.Abs(later - time) ? earlier : later);
        }

        bool NoteInputAvailable()
        {
            return _has && _chart != null && _chart.Mode == 3 && _chart.SourceText != null && CommitNotes != null
                && (_noteTool == SvMappingTool.Note || _noteTool == SvMappingTool.SelectEdit)
                && (CanEditNotes == null || CanEditNotes());
        }

        internal bool TryNotePointerDown(Point point, MouseButtons button, NoteKeys modifiers)
        {
            if (_noteCapture) return true;
            if (!NoteInputAvailable() || !NoteEditArea().Contains(point)
                || (button != MouseButtons.Left && (button != MouseButtons.Right || _noteTool != SvMappingTool.Note))) return false;
            NotePart part;
            OsuHitObject hit = HitEditableNote(point, out part);
            if (button == MouseButtons.Left && _noteTool == SvMappingTool.Note && _notesHeadsOpacity <= 0) return false;
            ClearPatternTransient();
            _noteFocus = true;
            if (NoteSelectionStarted != null) NoteSelectionStarted();
            if (button == MouseButtons.Right)
            {
                if (hit != null) CommitNoteChanges(_chart, new[] { new NoteEditValue { Original = hit, Remove = true } });
                return true;
            }

            _noteCapture = true;
            _noteGestureChart = _chart;
            _noteDown = _notePointer = point;
            _noteMoved = false;
            _noteExact = (modifiers & NoteKeys.Shift) != 0;
            _noteCtrl = (modifiers & NoteKeys.Control) != 0;
            _noteAnchorTime = TimeAtY(point.Y);
            _noteAnchorLane = NoteLaneAt(point.X);
            _noteAnchorColumn = (point.X - _stage.Left) / NoteLaneWidth;
            _noteAnchorObject = hit;
            _noteLaneDelta = 0;
            _noteTimeDelta = 0;
            _noteToggleOnClick = false;
            if (_noteTool == SvMappingTool.Note)
            {
                _noteAnchorStart = _noteEndpoint = Math.Max(0, SnapNoteTime(_noteAnchorTime, _noteExact));
                _noteGesture = NoteGesture.Create;
            }
            else if (hit == null) _noteGesture = NoteGesture.Box;
            else
            {
                bool alreadySelected = _noteSelection.Contains(hit);
                _noteToggleOnClick = _noteCtrl && alreadySelected;
                if (!alreadySelected)
                {
                    if (!_noteCtrl) _noteSelection.Clear();
                    _noteSelection.Add(hit);
                }
                _noteGesture = NoteGesture.Move;
                int minLane = _keys - 1, maxLane = 0;
                foreach (OsuHitObject note in _noteSelection)
                {
                    minLane = Math.Min(minLane, note.Column);
                    maxLane = Math.Max(maxLane, note.Column);
                }
                _noteMinLaneDelta = -minLane;
                _noteMaxLaneDelta = _keys - 1 - maxLane;
                if (alreadySelected && !_noteCtrl && _noteSelection.Count == 1 && hit.EndTime > hit.Time)
                {
                    if (part == NotePart.Head) _noteGesture = NoteGesture.ResizeHead;
                    else if (part == NotePart.Tail) _noteGesture = NoteGesture.ResizeTail;
                }
                _noteEndpoint = _noteGesture == NoteGesture.ResizeTail ? hit.EndTime : hit.Time;
            }
            InvalidateNoteOverlay();
            return true;
        }

        bool MoveNotePointer(Point point, bool exact)
        {
            if (!_noteCapture) return false;
            if (!ReferenceEquals(_noteGestureChart, _chart) || !NoteInputAvailable() || NoteEditArea().IsEmpty)
            { EndNotePointer(true); return true; }
            _notePointer = point;
            _noteExact = exact;
            int threshold = Math.Max(1, PreviewLayoutPixel(2));
            _noteMoved |= Math.Abs(point.X - _noteDown.X) >= threshold || Math.Abs(point.Y - _noteDown.Y) >= threshold;
            UpdateNoteDraft();
            InvalidateNoteOverlay();
            return true;
        }

        void UpdateNoteDraft()
        {
            if (!_noteMoved || _noteGesture == NoteGesture.Box) return;
            double time = TimeAtY(_notePointer.Y);
            double delta = time - _noteAnchorTime;
            switch (_noteGesture)
            {
                case NoteGesture.Create:
                    _noteEndpoint = Math.Max(0, SnapNoteTime(time, _noteExact));
                    break;
                case NoteGesture.Move:
                    _noteLaneDelta = Math.Max(_noteMinLaneDelta, Math.Min(_noteMaxLaneDelta, NoteLaneAt(_notePointer.X) - _noteAnchorLane));
                    _noteTimeDelta = _notePointer.Y == _noteDown.Y && Math.Abs(delta) < 1e-9 ? 0
                        : (long)SnapNoteTime(_noteAnchorObject.Time + delta, _noteExact) - _noteAnchorObject.Time;
                    break;
                case NoteGesture.ResizeHead:
                    _noteEndpoint = SnapNoteTime(_noteAnchorObject.Time + delta, _noteExact);
                    break;
                case NoteGesture.ResizeTail:
                    _noteEndpoint = SnapNoteTime(_noteAnchorObject.EndTime + delta, _noteExact);
                    break;
            }
        }

        internal bool FinishNotePointer(Point point, MouseButtons button, bool exact)
        {
            if (!_noteCapture) return false;
            if (button != MouseButtons.Left) { EndNotePointer(false); return true; }
            MoveNotePointer(point, exact);
            if (!_noteCapture) return true;
            if (_noteGesture == NoteGesture.Box)
            {
                if (!_noteCtrl) _noteSelection.Clear();
                if (_noteMoved) SelectNotesInBox();
                EndNotePointer(false);
                return true;
            }
            var changes = new List<NoteEditValue>();
            if (_noteGesture == NoteGesture.Create)
            {
                changes.Add(new NoteEditValue { Lane = _noteAnchorLane, Hold = _noteMoved,
                    Start = Math.Min(_noteAnchorStart, _noteEndpoint), End = Math.Max(_noteAnchorStart, _noteEndpoint) });
            }
            else if (_noteMoved)
            {
                foreach (OsuHitObject note in _noteSelection)
                {
                    NoteEditValue draft = DraftForNote(note);
                    if (draft.Lane != note.Column || draft.Start != note.Time || draft.End != note.EndTime) changes.Add(draft);
                }
            }
            else if (!_noteMoved && _noteToggleOnClick) _noteSelection.Remove(_noteAnchorObject);
            else if (!_noteCtrl && _noteAnchorObject != null && _noteSelection.Count > 1)
            {
                _noteSelection.Clear();
                _noteSelection.Add(_noteAnchorObject);
            }
            OsuChart expected = _noteGestureChart;
            EndNotePointer(false);
            if (changes.Count > 0) CommitNoteChanges(expected, changes);
            return true;
        }

        NoteEditValue DraftForNote(OsuHitObject note)
        {
            var draft = new NoteEditValue { Original = note, Lane = note.Column, Start = note.Time, End = note.EndTime, Hold = note.IsLong };
            if (_noteGesture == NoteGesture.ResizeHead) draft.Start = _noteEndpoint;
            else if (_noteGesture == NoteGesture.ResizeTail) draft.End = _noteEndpoint;
            else
            {
                draft.Lane += _noteLaneDelta;
                draft.Start = AddNoteDelta(note.Time, _noteTimeDelta);
                draft.End = AddNoteDelta(note.EndTime, _noteTimeDelta);
            }
            return draft;
        }

        static int AddNoteDelta(int time, long delta)
        {
            long total = (long)time + delta;
            return total < 0 || total > int.MaxValue ? -1 : (int)total;
        }

        RectangleF NoteBox()
        {
            Rectangle area = NoteEditArea();
            float x = _stage.Left + (float)(_noteAnchorColumn * NoteLaneWidth);
            float y = YOf(_noteAnchorTime);
            float endX = Math.Max(area.Left, Math.Min(area.Right, _notePointer.X));
            float endY = Math.Max(area.Top, Math.Min(area.Bottom, _notePointer.Y));
            return RectangleF.FromLTRB(Math.Min(x, endX), Math.Min(y, endY), Math.Max(x, endX) + 1, Math.Max(y, endY) + 1);
        }

        void SelectNotesInBox()
        {
            RectangleF box = NoteBox();
            double from = TimeAtY(box.Bottom + NoteDrawHeight + SubdivisionLineWidthPx + 2);
            double to = TimeAtY(box.Top - 2);
            Action<OsuHitObject> select = note =>
            {
                if (ShapeOfNote(note.Column, note.Time, note.EndTime, false).Intersects(box)) _noteSelection.Add(note);
            };
            for (int column = NoteLaneAt((int)box.Left); column <= NoteLaneAt((int)box.Right); column++)
                _noteLanes[column].Visit(from, to, int.MaxValue, select);
        }

        void CommitNoteChanges(OsuChart expected, IList<NoteEditValue> changes)
        {
            string error;
            if (!TryCommitNoteChanges(expected, changes, _noteSelection, out error) && NoteEditStatus != null) NoteEditStatus(error, true);
        }

        bool TryCommitNoteChanges(OsuChart expected, IList<NoteEditValue> changes, HashSet<OsuHitObject> selected, out string error)
        {
            string text;
            HashSet<int> selection;
            if (!NoteChartEdit.TryApply(expected, changes, selected, out text, out selection, out error)
                || !CommitNotes(expected, text, out error)) return false;
            _noteSelection.Clear();
            if (selection.Count > 0)
                foreach (OsuHitObject note in _chart.HitObjects)
                    if (selection.Contains(note.SourceLineIndex)) _noteSelection.Add(note);
            _noteFocus = true;
            InvalidateNoteOverlay();
            return true;
        }

        void ClearNoteSelection()
        {
            if (_noteSelection.Count == 0) return;
            _noteSelection.Clear();
            InvalidateNoteOverlay();
        }

        void EndNotePointer(bool clearFocus)
        {
            bool captured = _noteCapture;
            _noteCapture = false;
            _noteGesture = NoteGesture.None;
            _noteGestureChart = null;
            _noteAnchorObject = null;
            if (clearFocus) _noteFocus = false;
            if (captured && Capture)
            {
                _releasingNoteCapture = true;
                try { Capture = false; }
                finally { _releasingNoteCapture = false; }
            }
            if (captured) InvalidateNoteOverlay();
        }

        void InvalidateNoteOverlay()
        {
            _lastDynamicSignature = long.MinValue;
            Invalidate(_stage);
        }

        bool HandleNoteKey(KeyEventArgs key)
        {
            if (!_noteFocus) return false;
            if (key.Control && (key.KeyCode == NoteKeys.C || key.KeyCode == NoteKeys.V))
            {
                string error;
                bool ok = key.KeyCode == NoteKeys.C ? TryCopySelectedNotes(out error) : TryPasteNotes(out error);
                if (NoteEditStatus != null) NoteEditStatus(ok ? (key.KeyCode == NoteKeys.C ? L.T("已复制 Note", "Notes copied") : L.T("已粘贴 Note", "Notes pasted")) : error, !ok);
                return true;
            }
            if (key.KeyCode == NoteKeys.Escape)
            {
                if (_noteCapture) EndNotePointer(false);
                else ClearNoteSelection();
                return true;
            }
            if (key.KeyCode != NoteKeys.Delete || !NoteInputAvailable()) return false;
            if (_noteCapture) EndNotePointer(false);
            else if (_noteSelection.Count > 0)
            {
                var changes = new List<NoteEditValue>(_noteSelection.Count);
                foreach (OsuHitObject note in _noteSelection) changes.Add(new NoteEditValue { Original = note, Remove = true });
                CommitNoteChanges(_chart, changes);
            }
            return true;
        }
    }
}
