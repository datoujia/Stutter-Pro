using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace StutterPro
{
    internal static class OsuPackage
    {
        // Apply the same bounds when reading and writing, including bytes actually inflated.
        const int MaxEntries = 65536;
        const long MaxBytes = 2L * 1024 * 1024 * 1024;
        static readonly HashSet<string> Extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { ".osu", ".osb", ".mp3", ".ogg", ".wav", ".flac", ".m4a", ".aac", ".opus",
          ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp", ".mp4", ".avi", ".flv", ".mkv", ".mov", ".wmv", ".webm", ".mpg", ".mpeg", ".m4v", ".ogv" };
        static readonly Regex Device = new Regex(@"^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|(?:COM|LPT)[0-9¹²³])(?:\.|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        static bool IsResource(string name)
        {
            return Extensions.Contains(Path.GetExtension(name)) || string.Equals(Path.GetFileName(name), "skin.ini", StringComparison.OrdinalIgnoreCase);
        }

        static string CheckedName(string name)
        {
            string relative = name.Replace('\\','/');
            foreach (string part in relative.Split('/'))
                if (part.Length == 0 || part.EndsWith(".") || part.EndsWith(" ") ||
                    part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || Device.IsMatch(part))
                    throw new InvalidDataException(L.T("谱包含有无效的相对路径：", "Invalid relative path in the beatmap set: ") + name);
            return relative;
        }

        static void CopyBounded(Stream source, Stream target, byte[] buffer, ref long total)
        {
            int read;
            while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (read > MaxBytes-total) throw new InvalidDataException(L.T("谱包解压大小超过 2 GiB。", "Unpacked beatmap set exceeds 2 GiB."));
                target.Write(buffer, 0, read);
                total += read;
            }
        }

        // Each accepted import owns a persistent folder, so reopening a .svproj also restores its assets.
        internal static string Import(string package, Func<List<string>, string> choose, Func<string, bool> open)
        {
            string folder = Path.Combine(Store.Dir(), "BeatmapPackages", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            bool keep = false;
            try
            {
                using (var stream = File.OpenRead(package))
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
                {
                    if (zip.Entries.Count > MaxEntries) throw new InvalidDataException(L.T("谱包文件数量过多。", "Too many files in this beatmap set."));
                    byte[] buffer = new byte[81920];
                    long total = 0;
                    foreach (var entry in zip.Entries)
                    {
                        if (entry.FullName.EndsWith("/") || entry.FullName.EndsWith("\\")) continue;
                        string name = CheckedName(entry.FullName);
                        if (!IsResource(name)) continue;
                        if (entry.Length > MaxBytes-total) throw new InvalidDataException(L.T("谱包解压大小超过 2 GiB。", "Unpacked beatmap set exceeds 2 GiB."));
                        string path = Path.Combine(folder, name);
                        Directory.CreateDirectory(Path.GetDirectoryName(path));
                        using (var input = entry.Open())
                        using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                            CopyBounded(input, output, buffer, ref total);
                    }
                }
                var choices = new List<string>();
                foreach (string path in Directory.GetFiles(folder, "*.osu", SearchOption.TopDirectoryOnly))
                {
                    // Only inspect the header here. Fully parse the selected difficulty at the editor entry point.
                    if (IsMania(path)) choices.Add(path);
                }
                choices.Sort(StringComparer.OrdinalIgnoreCase);
                if (choices.Count == 0) throw new InvalidDataException(L.T("谱包根目录没有可打开的 osu!mania 难度。", "No supported osu!mania difficulty at the root of this beatmap set."));
                string selected = choices.Count == 1 ? choices[0] : choose(choices);
                if (selected == null) return null;
                if (!choices.Contains(selected) || !open(selected)) throw new InvalidDataException(L.T("所选难度未能打开。", "Could not open the selected difficulty."));
                keep = true;
                return selected;
            }
            finally { if (!keep) Directory.Delete(folder, true); }
        }

        static bool IsMania(string path) { return GeneralField(path, "Mode") == "3"; }

        static string GeneralField(string path, string key)
        {
            using (var reader = File.OpenText(path)) return GeneralField(reader, key);
        }

        static string GeneralField(TextReader reader, string key)
        {
            bool general = false;
            string raw;
            while ((raw = reader.ReadLine()) != null)
            {
                string line = raw.Trim();
                if (line.StartsWith("["))
                {
                    if (general) break;
                    general = line.Equals("[General]", StringComparison.OrdinalIgnoreCase);
                }
                else if (general)
                {
                    int split = line.IndexOf(':');
                    if (split > 0 && line.Substring(0, split).Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
                        return line.Substring(split+1).Trim();
                }
            }
            return "";
        }

        internal static List<string> Resources(string folder)
        {
            var files = new List<string>();
            var pending = new Stack<string>();
            pending.Push(folder);
            while (pending.Count > 0)
                foreach (string path in Directory.EnumerateFileSystemEntries(pending.Pop()))
                {
                    var attr = File.GetAttributes(path);
                    if ((attr & (FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System)) != 0 ||
                        Path.GetFileName(path).StartsWith(".")) continue;
                    if ((attr & FileAttributes.Directory) != 0) pending.Push(path);
                    else if (IsResource(path))
                    {
                        files.Add(path);
                        if (files.Count > MaxEntries) throw new InvalidDataException(L.T("谱包文件数量过多。", "Too many files in this beatmap set."));
                    }
                }
            files.Sort(StringComparer.OrdinalIgnoreCase);
            return files;
        }

        internal static void Export(string destination, string source, string chart, IList<string> files, bool overwrite)
        {
            string root = Path.GetDirectoryName(Path.GetFullPath(source)).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!string.Equals(Path.GetExtension(destination), ".osz", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(L.T("谱包文件名必须以 .osz 结尾。", "Beatmap set filenames must end in .osz."));
            var included = new HashSet<string>(files, StringComparer.OrdinalIgnoreCase);
            if (!included.Contains(source)) throw new InvalidDataException(L.T("谱面原文件不可用。", "Source beatmap unavailable."));
            foreach (string path in files)
            {
                if (!Path.GetExtension(path).Equals(".osu", StringComparison.OrdinalIgnoreCase)) continue;
                string audio;
                if (path.Equals(source, StringComparison.OrdinalIgnoreCase))
                {
                    using (var reader = new StringReader(chart)) audio = GeneralField(reader, "AudioFilename");
                }
                else audio = GeneralField(path, "AudioFilename");
                if (audio.Length > 0 && (Path.IsPathRooted(audio) ||
                    !included.Contains(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path), audio)))))
                    throw new InvalidDataException(Path.GetFileName(path) + L.T(" 所需的音频未包含在谱包内：", " requires an audio file missing from this set: ") + audio);
            }
            string temp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(destination)), ".stutter-" + Guid.NewGuid().ToString("N") + ".tmp");
            bool created = false;
            try
            {
                using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    created = true;
                    byte[] buffer = new byte[81920];
                    long total = 0;
                    using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
                    foreach (string path in files)
                    {
                        if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException(L.T("谱面资源路径超出目录。", "An asset path points outside the beatmap folder."));
                        var entry = zip.CreateEntry(CheckedName(path.Substring(root.Length)), CompressionLevel.Optimal);
                        using (var data = entry.Open())
                        using (Stream input = string.Equals(path, source, StringComparison.OrdinalIgnoreCase)
                            ? (Stream)new MemoryStream(Encoding.UTF8.GetBytes(chart)) : File.OpenRead(path))
                            CopyBounded(input, data, buffer, ref total);
                    }
                    output.Flush(true);
                }
                if (overwrite) File.Replace(temp, destination, null);
                else File.Move(temp, destination);
            }
            finally { if (created && File.Exists(temp)) File.Delete(temp); }
        }
    }
}
