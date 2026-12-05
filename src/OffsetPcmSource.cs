using System;

namespace StutterPro
{
    // Exposes chart-time frames while reading the decoder ahead or behind.
    // The renderer owns this view; BeatmapAudio owns the reusable decoder.
    sealed class OffsetPcmSource : IPcmSource
    {
        readonly IPcmSource source;
        readonly long advanceFrames;
        long position;

        internal OffsetPcmSource(IPcmSource source, long advanceFrames)
        {
            this.source = source;
            this.advanceFrames = advanceFrames;
        }

        public int Channels { get { return source.Channels; } }
        public int SampleRate { get { return source.SampleRate; } }
        public long TotalFrames { get { return source.TotalFrames <= 0 ? source.TotalFrames : source.TotalFrames - Math.Min(0L, advanceFrames); } }

        public void SeekToFrame(long frame)
        {
            position = frame * Channels;
            long media = Math.Max(0L, frame + advanceFrames);
            source.SeekToFrame(source.TotalFrames > 0 ? Math.Min(media, source.TotalFrames) : media);
        }

        public int Read(float[] buffer, int offset, int count)
        {
            long media = position + advanceFrames * Channels;
            int leading = (int)Math.Min(count, Math.Max(0L, -media));
            Array.Clear(buffer, offset, leading);
            int read = leading;
            if (read < count) read += source.Read(buffer, offset + read, count - read);
            if (advanceFrames > 0 && TotalFrames > 0 && read < count && media + read >= TotalFrames * Channels)
            {
                int trailing = (int)Math.Min(count - read, Math.Max(0L, TotalFrames * Channels - position - read));
                Array.Clear(buffer, offset + read, trailing);
                read += trailing;
            }
            position += read;
            return read;
        }

        public void Dispose() { }
    }
}
