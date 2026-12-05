using System;
using System.Globalization;

namespace StutterPro
{
    sealed class SvFilterClipboard : IMappingClipboard
    {
        internal static readonly IMappingClipboard Instance = new SvFilterClipboard();

        public bool TryWrite(string text, string payload, out string error)
        {
            bool written = ClipFormats.Set(ClipFormats.Filter, payload, text);
            error = written ? "" : L.T("无法复制滤镜条：", "Could not copy filters: ") + ClipFormats.LastError;
            return written;
        }

        public bool TryRead(out string payload, out string error)
        {
            payload = ClipFormats.Get(ClipFormats.Filter);
            bool found = !string.IsNullOrEmpty(payload);
            error = found ? "" : L.T("剪贴板中没有滤镜条", "The clipboard contains no filters.");
            return found;
        }

        internal static string Encode(SvFilterData data)
        {
            SvFilterSettings settings = data.Settings;
            return string.Join("\t", (data.EndMs - data.StartMs).ToString("R", CultureInfo.InvariantCulture),
                settings.Multiplier.ToString("R", CultureInfo.InvariantCulture), FormatOptional(settings.SampleSet),
                FormatOptional(settings.SampleIndex), FormatOptional(settings.Volume),
                settings.Kiai.HasValue ? (settings.Kiai.Value ? "1" : "0") : "", settings.IncludeLnTail ? "1" : "0");
        }

        internal static bool TryDecode(string payload, double start, out SvFilterData data)
        {
            data = null;
            if (string.IsNullOrEmpty(payload) || payload.Length > 256 || double.IsNaN(start) || double.IsInfinity(start)) return false;
            string[] fields = payload.Split('\t');
            if (fields.Length != 7) return false;
            double duration, multiplier;
            int? set, index, volume;
            if (!double.TryParse(fields[0], NumberStyles.Float, CultureInfo.InvariantCulture, out duration) ||
                !double.TryParse(fields[1], NumberStyles.Float, CultureInfo.InvariantCulture, out multiplier) ||
                !TryReadOptional(fields[2], out set) || !TryReadOptional(fields[3], out index) || !TryReadOptional(fields[4], out volume)) return false;
            if (fields[5] != "" && fields[5] != "0" && fields[5] != "1") return false;
            if (fields[6] != "0" && fields[6] != "1") return false;
            double end = start + duration;
            var settings = new SvFilterSettings(multiplier, set, index, volume,
                fields[5] == "" ? (bool?)null : fields[5] == "1", fields[6] == "1");
            if (!(end > start) || double.IsInfinity(end) || !settings.IsValid) return false;
            data = new SvFilterData(Guid.NewGuid().ToString("N"), start, end, settings);
            return true;
        }

        static string FormatOptional(int? value) { return value.HasValue ? value.Value.ToString(CultureInfo.InvariantCulture) : ""; }

        static bool TryReadOptional(string field, out int? value)
        {
            value = null;
            if (field.Length == 0) return true;
            int parsed;
            if (!int.TryParse(field, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed)) return false;
            value = parsed;
            return true;
        }
    }
}
