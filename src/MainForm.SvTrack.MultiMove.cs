using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace StutterPro
{
    internal sealed partial class MainFormPatternPainter
    {
        List<PreviewBarSnapshot> _dragMembers;
        int _dragAnchorTrack;
        readonly List<int> _dragTrackOffsets = new List<int>();
        readonly Dictionary<PreviewBarSnapshot, int> _dragMemberTracks = new Dictionary<PreviewBarSnapshot, int>();

        void PrepareMultiTrackOffsets(PreviewGeometrySnapshot geometry)
        {
            _dragTrackOffsets.Clear();
            _dragMemberTracks.Clear();
            foreach (PreviewBarSnapshot member in _dragMembers)
                _dragMemberTracks.Add(member, System.Array.FindIndex(geometry.Tracks, track => track.TrackId == member.TrackId));
            foreach (int index in _dragMemberTracks.Values) if (index < 0) return;
            for (int delta = -_dragAnchorTrack; delta < geometry.Tracks.Length - _dragAnchorTrack; delta++)
            {
                bool valid = true;
                foreach (PreviewBarSnapshot member in _dragMembers)
                {
                    int index = _dragMemberTracks[member] + delta;
                    if (index < 0 || index >= geometry.Tracks.Length || !geometry.Tracks[index].EditableBody
                        || !geometry.Tracks[index].Visible) { valid = false; break; }
                }
                if (valid) _dragTrackOffsets.Add(delta);
            }
        }

        void ClampMultiTrack(PreviewGeometrySnapshot geometry, int pointerX)
        {
            long nearest = long.MaxValue;
            foreach (int delta in _dragTrackOffsets)
            {
                int index = _dragAnchorTrack + delta;
                Rectangle rect = geometry.Tracks[index].Rect;
                long distance = pointerX < rect.Left ? (long)rect.Left - pointerX
                    : pointerX >= rect.Right ? (long)pointerX - rect.Right + 1 : 0;
                if (distance >= nearest) continue;
                nearest = distance;
                _dragTrackIndex = index;
                _draftLayerId = geometry.Tracks[index].TrackId;
            }
        }

        bool CanDragSelectedBars()
        {
            foreach (string id in _selectedMappingIds)
                if (_mappingsById[id].Kind != PreviewMappingBarKind.Ordinary) return false;
            return true;
        }

        int MultiDraftTrack(PreviewBarSnapshot member, PreviewGeometrySnapshot geometry)
        {
            int index;
            if (!_dragMemberTracks.TryGetValue(member, out index)) return -1;
            return index < 0 ? -1 : index + _dragTrackIndex - _dragAnchorTrack;
        }

        double MultiDraftTime(double original)
        {
            // Coincident endpoints must stay coincident, including at the snapped anchor.
            return original == _dragOrigStart ? _draftStart : original + (_draftStart - _dragOrigStart);
        }

        IEnumerable<Rectangle> MultiDraftRects(PreviewGeometrySnapshot geometry, Rectangle body)
        {
            if (!_dragMoved || _draftLayerId.Length == 0) yield break;
            foreach (PreviewBarSnapshot member in _dragMembers)
            {
                Rectangle rect;
                if (TryGetDraftRect(geometry, body, MultiDraftTrack(member, geometry),
                    MultiDraftTime(member.StartMs), MultiDraftTime(member.EndMs), out rect)) yield return rect;
            }
        }

        bool CommitMultiBarDraft(PreviewPatternPointerEvent pointer)
        {
            var placements = new List<SvBarEditSession.BarPlacement>(_dragMembers.Count);
            PreviewGeometrySnapshot geo = _lastGeometry;
            string error = L.T("部分映射无法移动到目标图层", "Some mappings cannot be moved to the target layer.");
            if (geo != null && _draftLayerId.Length != 0)
            {
                foreach (PreviewBarSnapshot member in _dragMembers)
                {
                    int index = MultiDraftTrack(member, geo);
                    if (index < 0 || index >= geo.Tracks.Length) break;
                    PatternTrack target = geo.Tracks[index];
                    if (!target.EditableBody || !target.Visible) break;
                    placements.Add(new SvBarEditSession.BarPlacement(member.Id, target.TrackId,
                        MultiDraftTime(member.StartMs), MultiDraftTime(member.EndMs)));
                }
                if (placements.Count == _dragMembers.Count && _dragSession != null &&
                    _dragSession.MoveBarsTogether(placements, out error) && _dragSession.TryCommit(out error))
                {
                    ClearDragSession();
                    _owner.SetPatternEditStatus(string.Format(L.T("已移动 {0} 个映射",
                        placements.Count == 1 ? "Moved {0} mapping" : "Moved {0} mappings"), placements.Count), false);
                    InvalidatePattern();
                    return true;
                }
            }
            CancelBarDraft();
            _owner.SetPatternEditStatus(error, true);
            pointer.AfterCaptureReleased = delegate
            {
                MessageBox.Show(_owner, error, L.T("无法移动映射", "Could Not Move Mapping"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            };
            return false;
        }
    }
}
