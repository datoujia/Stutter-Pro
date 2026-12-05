using System;
using System.Collections.Generic;

namespace StutterPro
{
    // A collapsed track is a presentation of an ordered run of real layers.
    internal sealed class SvLayerTrack
    {
        internal readonly string Id;
        internal readonly int Start, Count;
        internal readonly bool IsGroup, AnyVisible, AllVisible;

        SvLayerTrack(IList<SvLayerData> layers, int start, int count)
        {
            Start = start;
            Count = count;
            IsGroup = layers[start].TrackGroupId.Length != 0;
            Id = IsGroup ? layers[start].TrackGroupId : layers[start].Id;
            AllVisible = true;
            for (int i = start; i < start + count; i++)
            {
                AnyVisible |= layers[i].Visible;
                AllVisible &= layers[i].Visible;
            }
        }

        internal static List<SvLayerTrack> Collect(IList<SvLayerData> layers)
        {
            var tracks = new List<SvLayerTrack>();
            for (int i = 0; i < layers.Count;)
            {
                SvLayerData layer = layers[i];
                if (layer == null) { i++; continue; }
                int end = i + 1;
                if (layer.TrackGroupId.Length != 0)
                    while (end < layers.Count && layers[end] != null && layers[end].TrackGroupId == layer.TrackGroupId) end++;
                tracks.Add(new SvLayerTrack(layers, i, end - i));
                i = end;
            }
            return tracks;
        }

        internal static bool TryFindSelection(List<SvLayerTrack> tracks, ICollection<string> ids,
            bool ordinaryOnly, out int start)
        {
            start = tracks.FindIndex(track => ids.Contains(track.Id));
            if (start < 0 || ids.Count > tracks.Count - start) return false;
            for (int i = start; i < start + ids.Count; i++)
                if (!ids.Contains(tracks[i].Id) || (ordinaryOnly && tracks[i].IsGroup)) return false;
            return true;
        }
    }
}
