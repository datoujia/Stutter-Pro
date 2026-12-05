using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace StutterPro
{
    static class RecentProjectPaths
    {
        const int Limit = 20;
        const string FileName = "recent-projects.txt";

        internal static bool SamePath(string first, string second)
        {
            return string.Equals(first, second, StringComparison.OrdinalIgnoreCase);
        }

        internal static void AddDistinct(List<string> paths, string path)
        {
            if (paths.Count >= Limit || string.IsNullOrWhiteSpace(path)) return;
            try { path = Path.GetFullPath(path); }
            catch (ArgumentException) { return; }
            catch (NotSupportedException) { return; }
            catch (PathTooLongException) { return; }
            catch (System.Security.SecurityException) { return; }
            if (!paths.Exists(existing => SamePath(existing, path))) paths.Add(path);
        }

        internal static List<string> Load()
        {
            var paths = new List<string>();
            try { ReadInto(Path.Combine(Store.Dir(), FileName), paths); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return paths;
        }

        static void ReadInto(string file, List<string> paths)
        {
            // A writer publishes a complete file, so readers can hold open the preceding version.
            if (!File.Exists(file)) return;
            using (var source = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(source, Encoding.UTF8))
            {
                string line;
                while (paths.Count < Limit && (line = reader.ReadLine()) != null) AddDistinct(paths, line);
            }
        }

        internal static void Remember(string mostRecent, IEnumerable<string> legacyPaths)
        {
            string file = Path.Combine(Store.Dir(), FileName);
            // Serialize the read/modify/replace across two independently launched instances.
            for (int attempt = 0; attempt < 4; attempt++)
            {
                try
                {
                    using (new FileStream(file + ".lock", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None))
                    {
                        var paths = new List<string>();
                        AddDistinct(paths, mostRecent);
                        ReadInto(file, paths);
                        foreach (string path in legacyPaths) AddDistinct(paths, path);
                        Write(file, paths);
                    }
                    return;
                }
                catch (IOException) { if (attempt < 3) Thread.Sleep(20); }
                catch (UnauthorizedAccessException) { return; }
            }
        }

        static void Write(string file, List<string> paths)
        {
            string temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                {
                    foreach (string path in paths) writer.WriteLine(path);
                    writer.Flush();
                    stream.Flush(true);
                }
                if (File.Exists(file)) File.Replace(temporary, file, null);
                else File.Move(temporary, file);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }
    }
}
