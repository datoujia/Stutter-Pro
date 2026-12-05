using System;
using System.Collections.Generic;
using System.Drawing;

namespace StutterPro
{
    internal sealed partial class MainFormPatternPainter
    {
        readonly Dictionary<string, OsuSvProjection.ViewCache> _groupCurves =
            new Dictionary<string, OsuSvProjection.ViewCache>(StringComparer.Ordinal);

        internal void RefreshLayerGroupCurves(Doc project, BeatmapDoc target)
        {
            _groupCurves.Clear();
            if (project == null || target == null || target.SvUnsupported || _preview.Chart == null) return;
            foreach (SvLayerTrack track in SvLayerTrack.Collect(target.SvLayers))
            {
                if (!track.IsGroup || !track.AnyVisible) continue;
                CompositeResult result;
                string error;
                if (!SvCompositeAdapter.TryComposeLayerGroup(project, target, _preview.Chart, track, out result, out error)) continue;
                var curve = new OsuSvProjection.ViewCache();
                curve.SetEffectiveEvents(result.EffectiveEvents);
                _groupCurves.Add(track.Id, curve);
            }
        }

        bool TryBuildGroupCurve(PatternTrack track, Rectangle body, out OsuSvProjection projection, out SvTrackScale scale)
        {
            projection = null;
            scale = null;
            OsuSvProjection.ViewCache curve;
            if (track == null || !track.IsGroup || !track.Visible || !_groupCurves.TryGetValue(track.TrackId, out curve))
                return false;
            TrackScaleUiState state = GetTrackScaleState(_owner.SvTrackCurrentBeatmap, track.TrackId);
            return TryBuildTrackScale(track.TrackId, state.Auto, state.Log, state.Factor, out scale, state.Pan)
                && curve.TryBuildWindow(_preview.TimeAtY(body.Bottom), _preview.TimeAtY(body.Top), out projection);
        }

        void DrawGroupCurves(Graphics g, PreviewGeometrySnapshot geometry, Rectangle body)
        {
            foreach (PatternTrack track in geometry.Tracks)
            {
                if (track == null || !track.IsGroup) continue;
                OsuSvProjection projection;
                SvTrackScale scale;
                if (TryBuildGroupCurve(track, body, out projection, out scale))
                    DrawReadOnlyCurve(g, geometry, body, track, projection, scale);
            }
        }
    }
}
