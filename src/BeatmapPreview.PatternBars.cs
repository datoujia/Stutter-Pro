using System;
using System.Collections.Generic;
using System.Drawing;

namespace StutterPro
{
    partial class BeatmapPreview
    {
        struct PatternBarRun
        {
            internal PreviewBarSnapshot Head;
            internal int FirstMember;
            internal int End;
        }

        readonly Dictionary<string, int> _patternTrackIndices = new Dictionary<string, int>(StringComparer.Ordinal);
        PreviewBarSnapshot[] _hostPatternBars;
        PatternBarRun[] _patternBarRuns = new PatternBarRun[0];
        PreviewBarSnapshot[] _patternBarCache;
        bool _hasBatchMembers;

        internal void SetPatternTrackDisplayScale(string trackId, SvTrackScale scale)
        {
            if (_hostPatternBars == null) return;
            foreach (PreviewBarSnapshot bar in _hostPatternBars)
            {
                if (bar == null || bar.TrackId != trackId) continue;
                bar.TrackScale = scale;
                bar.TrackMinSv = scale.MinSv;
                bar.TrackMaxSv = bar.CurveScaleMax = scale.MaxSv;
            }
        }

        void IndexPatternTracks(string[] ids)
        {
            _patternTrackIndices.Clear();
            if (ids == null) return;
            for (int i = 0; i < ids.Length; i++)
            {
                string id = ids[i] ?? "";
                if (!_patternTrackIndices.ContainsKey(id)) _patternTrackIndices.Add(id, i);
            }
        }

        void IndexPatternBars(PreviewBarSnapshot[] bars)
        {
            if (_hasBatchMembers) _patternBarCache = null;
            _hostPatternBars = bars;
            _hasBatchMembers = false;
            var runs = new List<PatternBarRun>();
            if (bars != null)
            {
                for (int i = 0; i < bars.Length; )
                {
                    PreviewBarSnapshot head = bars[i++];
                    if (head == null || head.Kind == PreviewMappingBarKind.BatchMember) continue;
                    int firstMember = i;
                    if (head.Kind == PreviewMappingBarKind.BatchOuter)
                        while (i < bars.Length && bars[i] != null && bars[i].Kind == PreviewMappingBarKind.BatchMember
                            && bars[i].BatchOwnerId == head.Id) i++;
                    if (!head.Visible) continue;
                    runs.Add(new PatternBarRun { Head = head, FirstMember = firstMember, End = i });
                    _hasBatchMembers |= i > firstMember;
                }
            }
            _patternBarRuns = runs.ToArray();
        }

        internal int PatternBarTrackIndex(PreviewGeometrySnapshot geometry, string id)
        {
            int index;
            if (_hostPatternTrackIds != null)
                return _patternTrackIndices.TryGetValue(id ?? "", out index) ? index : -1;
            for (int i = 0; i < geometry.Tracks.Length; i++)
                if (geometry.Tracks[i].TrackId == id) return i;
            return -1;
        }

        void BuildPatternBarGeometry(PreviewGeometrySnapshot geometry)
        {
            if (geometry.Tracks.Length == 0 || _patternBarRuns.Length == 0) return;
            int minimumCapacity = _patternBarRuns.Length;
            if (_patternBarCache == null || _patternBarCache.Length < minimumCapacity
                || (!_hasBatchMembers && _patternBarCache.Length != minimumCapacity))
            {
                _patternBarCache = new PreviewBarSnapshot[minimumCapacity];
                _patternBarBuildCount++;
            }

            int margin = Math.Max(2, PreviewLayoutPixel(2));
            int bodyTop = geometry.PatternRect.Top + geometry.Tracks[0].HeaderHeight;
            // Use the larger GDI body and allow for rounding and the shared edge pixel.
            // Ordinary mappings and batch parents keep their complete hit geometry.
            double from = geometry.TimeAtY(geometry.PatternRect.Bottom + margin);
            double to = geometry.TimeAtY(bodyTop - margin);
            int count = 0;
            foreach (PatternBarRun run in _patternBarRuns)
            {
                PreviewBarSnapshot head = run.Head;
                int trackIndex = PatternBarTrackIndex(geometry, head.TrackId);
                if (trackIndex < 0 || trackIndex >= geometry.Tracks.Length
                    || geometry.Tracks[trackIndex].Kind != PatternTrackKind.Layer) continue;
                Rectangle bounds = ProjectPatternBar(geometry, head, trackIndex, Rectangle.Empty, count++);
                if (run.FirstMember == run.End || head.EndMs < from || head.StartMs > to) continue;
                int first = FirstVisibleBatchMember(run, from);
                for (int i = first; i < run.End; i++)
                {
                    PreviewBarSnapshot member = _hostPatternBars[i];
                    if (member.StartMs > to) break;
                    if (member.Visible) ProjectPatternBar(geometry, member, trackIndex, bounds, count++);
                }
            }
            geometry.Bars = _patternBarCache;
            geometry.ProjectedBarCount = count;
        }

        int FirstVisibleBatchMember(PatternBarRun run, double from)
        {
            // Members are published in time order with non-overlapping spans.
            int left = run.FirstMember, right = run.End;
            while (left < right)
            {
                int middle = left + (right - left) / 2;
                if (_hostPatternBars[middle].EndMs < from) left = middle + 1;
                else right = middle;
            }
            return left;
        }

        Rectangle ProjectPatternBar(PreviewGeometrySnapshot geometry, PreviewBarSnapshot source, int trackIndex,
            Rectangle batchBounds, int index)
        {
            int top = (int)Math.Round(geometry.YOf(source.EndMs));
            int bottom = (int)Math.Round(geometry.YOf(source.StartMs));
            if (bottom < top) { int swap = top; top = bottom; bottom = swap; }
            // The later mapping owns the shared pixel. Keep isolated subpixel bars hittable.
            if (source.SharesHead) bottom++;
            if (source.SharesTail && bottom - top > 1) top++;
            if (bottom - top < 1) bottom = top + 1;
            Rectangle track = geometry.Tracks[trackIndex].Rect;
            var bounds = new Rectangle(track.Left, top, track.Width, bottom - top);
            bool member = source.Kind == PreviewMappingBarKind.BatchMember;
            if (member)
            {
                bounds.Inflate(-(int)Math.Round(bounds.Width * 0.05), 0);
                bounds = Rectangle.Intersect(bounds, batchBounds);
            }

            if (index == _patternBarCache.Length)
            {
                Array.Resize(ref _patternBarCache, Math.Max(8, _patternBarCache.Length * 2));
                _patternBarBuildCount++;
            }
            PreviewBarSnapshot bar = _patternBarCache[index];
            if (bar == null) _patternBarCache[index] = bar = new PreviewBarSnapshot();
            bar.Id = source.Id; bar.LayerId = source.LayerId; bar.TrackId = source.TrackId;
            bar.SourceSheetId = source.SourceSheetId; bar.SourceName = source.SourceName;
            bar.StatusText = source.StatusText; bar.ParticipationStatus = source.ParticipationStatus;
            bar.StartMs = source.StartMs; bar.EndMs = source.EndMs;
            bar.State = source.State; bar.Visible = source.Visible; bar.DrawOpacity = source.DrawOpacity;
            bar.Kind = source.Kind; bar.BatchOwnerId = source.BatchOwnerId;
            bar.IsCompound = source.IsCompound; bar.GradientFallback = source.GradientFallback; bar.MemberIndex = source.MemberIndex;
            bar.TrackIndex = trackIndex; bar.Rect = bounds;
            bar.Curve = source.Curve; bar.CurveScaleMax = source.CurveScaleMax;
            bar.TrackScale = source.TrackScale; bar.TrackMinSv = source.TrackMinSv; bar.TrackMaxSv = source.TrackMaxSv;
            if (member)
            {
                bar.BandHeight = 0;
                bar.HeadHandleRect = bar.TailHandleRect = Rectangle.Empty;
            }
            else
            {
                int height = Math.Max(1, bounds.Height);
                int band = Math.Min(PreviewLayoutPixel(10), Math.Max(PreviewLayoutPixel(2), height / 4));
                if (height >= PreviewLayoutPixel(14) && band * 2 + PreviewLayoutPixel(6) > height)
                    band = Math.Max(PreviewLayoutPixel(2), (height - PreviewLayoutPixel(6)) / 2);
                bar.BandHeight = Math.Max(1, band);
                int center = bounds.Left + bounds.Width / 2;
                int gap = Math.Max(PreviewLayoutPixel(6), PreviewLayoutPixel(5) + PreviewLayoutPixel(1));
                bar.HeadHandleRect = new Rectangle(center, bounds.Bottom + gap, 1, 1);
                bar.TailHandleRect = new Rectangle(center, bounds.Top - gap, 1, 1);
            }
            return bounds;
        }
    }
}
