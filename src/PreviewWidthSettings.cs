using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace StutterPro
{
    // Software preference only. Never serialized into BeatmapDoc/Sheet or their undo history.
    internal sealed class PreviewWidthSettings
    {
        internal readonly Dictionary<string, double> Values = new Dictionary<string, double>(StringComparer.Ordinal);
        internal string LastError = "";
        internal const int MaximumEntries = 4096;
        internal static string FilePath { get { return Path.Combine(Store.Dir(), "preview-widths.ini"); } }

        internal static string TypeKey(string type) { return "type:" + type; }
        internal static string TrackKey(string document, string track) { return "track:" + document + ":" + track; }
        internal double Get(string key)
        {
            double value;
            return key != null && Values.TryGetValue(key, out value) ? value : 1;
        }
        internal void Set(string key, double value)
        {
            if (string.IsNullOrEmpty(key) || key.Length > 512 || double.IsNaN(value) || double.IsInfinity(value)) return;
            value = Math.Max(.25, Math.Min(4, value));
            if (Math.Abs(value - 1) < .00001 && key.StartsWith("type:", StringComparison.Ordinal)) Values.Remove(key);
            else if (Values.ContainsKey(key) || Values.Count < MaximumEntries) Values[key] = value;
        }
        internal PreviewWidthSettings Copy()
        {
            var copy = new PreviewWidthSettings();
            foreach (var pair in Values) copy.Values.Add(pair.Key, pair.Value);
            return copy;
        }
        internal static PreviewWidthSettings Load()
        {
            var result = new PreviewWidthSettings();
            try
            {
                string path = FilePath;
                if (!File.Exists(path) || new FileInfo(path).Length > 2 * 1024 * 1024) return result;
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                if (lines.Length == 0 || lines[0] != "StutterProPreviewWidths=A1") return result;
                foreach (string line in lines)
                {
                    int split = line.LastIndexOf('=');
                    if (split <= 0 || split >= line.Length - 1 || line.Length > 2048) continue;
                    double value;
                    if (!double.TryParse(line.Substring(split + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                        || double.IsNaN(value) || double.IsInfinity(value) || value < .25 || value > 4) continue;
                    string key;
                    try { key = Encoding.UTF8.GetString(Convert.FromBase64String(line.Substring(0, split))); }
                    catch (FormatException) { continue; }
                    if (key.StartsWith("type:", StringComparison.Ordinal) || key.StartsWith("track:", StringComparison.Ordinal)) result.Set(key, value);
                }
            }
            catch (Exception ex) { result.LastError = ex.Message; }
            return result;
        }
        internal bool Save()
        {
            string temporary = null;
            try
            {
                string path = FilePath;
                temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                var text = new StringBuilder("StutterProPreviewWidths=A1\n");
                var keys = new List<string>(Values.Keys); keys.Sort(StringComparer.Ordinal);
                foreach (string key in keys)
                    text.Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(key))).Append('=')
                        .Append(Values[key].ToString("R", CultureInfo.InvariantCulture)).Append('\n');
                byte[] bytes = new UTF8Encoding(false).GetBytes(text.ToString());
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                { stream.Write(bytes, 0, bytes.Length); stream.Flush(true); }
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
                temporary = null; LastError = ""; return true;
            }
            catch (Exception ex) { LastError = ex.Message; return false; }
            finally { if (temporary != null) try { File.Delete(temporary); } catch { } }
        }
    }
}
