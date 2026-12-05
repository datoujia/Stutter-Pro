using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace StutterPro
{
    sealed class ProjectRecoveryEntry
    {
        internal readonly Guid Id;
        internal readonly string OriginalPath, Description;
        internal readonly DateTime SavedUtc;

        internal ProjectRecoveryEntry(Guid id, string originalPath, string description, DateTime savedUtc)
        {
            Id = id;
            OriginalPath = originalPath;
            Description = description;
            SavedUtc = savedUtc;
        }

        internal string Title
        {
            get { return OriginalPath == null ? L.T("未命名 · ", "Untitled · ") + Description : Path.GetFileName(OriginalPath); }
        }
    }

    // 持有项目的独占锁。异常退出时由系统释放锁，下一实例才能发现这个草稿。
    sealed class ProjectRecovery : IDisposable
    {
        const string Header = "stutterpro recovery 1";
        const string Extension = ".draft";
        readonly object _gate = new object();
        readonly Guid _id;
        readonly string _path;
        FileStream _lease;
        byte[] _writtenHash;
        long _writtenSequence;

        internal string OriginalPath { get; private set; }
        internal static string DirectoryPath { get { return Path.Combine(Store.Dir(), "recovery"); } }

        ProjectRecovery(string directory, Guid id, string originalPath)
        {
            _id = id;
            _path = Path.Combine(directory, id.ToString("N") + Extension);
            OriginalPath = originalPath;
            _lease = new FileStream(_path + ".lock", FileMode.OpenOrCreate, FileAccess.Write,
                FileShare.None, 4096, FileOptions.DeleteOnClose);
        }

        internal static ProjectRecovery Create(string originalPath)
        {
            string directory = DirectoryPath;
            Directory.CreateDirectory(directory);
            return new ProjectRecovery(directory, Guid.NewGuid(), originalPath);
        }

        internal static List<ProjectRecoveryEntry> FindAvailable()
        {
            var entries = new List<ProjectRecoveryEntry>();
            string directory = DirectoryPath;
            string[] paths;
            try { paths = Directory.GetFiles(directory, "*" + Extension); }
            catch (IOException) { return entries; }
            catch (UnauthorizedAccessException) { return entries; }

            foreach (string path in paths)
            {
                Guid id;
                if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "N", out id)) continue;
                try
                {
                    using (var recovery = new ProjectRecovery(directory, id, null))
                    using (var reader = recovery.OpenReader())
                        entries.Add(recovery.ReadEntry(reader));
                }
                catch (InvalidDataException) { }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (FormatException) { }
            }
            entries.Sort((a, b) => b.SavedUtc.CompareTo(a.SavedUtc));
            return entries;
        }

        internal static ProjectRecovery Claim(ProjectRecoveryEntry entry)
        {
            return new ProjectRecovery(DirectoryPath, entry.Id, entry.OriginalPath);
        }

        StreamReader OpenReader()
        {
            return new StreamReader(new FileStream(_path, FileMode.Open, FileAccess.Read,
                FileShare.Read | FileShare.Delete), Encoding.UTF8);
        }

        ProjectRecoveryEntry ReadEntry(TextReader reader)
        {
            string header = reader.ReadLine();
            string original = reader.ReadLine();
            string description = reader.ReadLine();
            if (header != Header || original == null || description == null)
                throw new InvalidDataException(L.T("无法识别项目恢复草稿。", "Unrecognized recovery file."));
            string originalPath = original.Length == 0 ? null : Decode(original);
            return new ProjectRecoveryEntry(_id, originalPath, Decode(description), File.GetLastWriteTimeUtc(_path));
        }

        internal Doc LoadCopy()
        {
            using (var reader = OpenReader())
            {
                ProjectRecoveryEntry entry = ReadEntry(reader);
                OriginalPath = entry.OriginalPath;
                Doc doc = ProjectFile.Load(reader, null);
                doc.RecoveryTitle = entry.Title + L.T(" · 恢复", " · Recovered");
                doc.Dirty = true;
                return doc;
            }
        }

        internal void Write(long sequence, string description, string projectText)
        {
            lock (_gate)
            {
                if (_lease == null || sequence <= _writtenSequence) return;
                string metadata = Header + "\n" + Encode(OriginalPath) + "\n" + Encode(description) + "\n";
                byte[] bytes = Encoding.UTF8.GetBytes(metadata + projectText);
                byte[] hash;
                using (var algorithm = SHA256.Create()) hash = algorithm.ComputeHash(bytes);
                if (_writtenHash == null || !hash.SequenceEqual(_writtenHash))
                {
                    string temporary = _path + ".tmp";
                    try
                    {
                        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
                        {
                            stream.Write(bytes, 0, bytes.Length);
                            stream.Flush(true);
                        }
                        if (File.Exists(_path)) File.Replace(temporary, _path, null);
                        else File.Move(temporary, _path);
                    }
                    finally { TryDelete(temporary); }
                    _writtenHash = hash;
                }
                _writtenSequence = sequence;
            }
        }

        internal void Discard()
        {
            lock (_gate)
            {
                if (_lease == null) return;
                TryDelete(_path);
                Dispose();
            }
        }

        public void Dispose()
        {
            lock (_gate)
            {
                if (_lease == null) return;
                _lease.Dispose();
                _lease = null;
            }
        }

        static void TryDelete(string path)
        {
            try { File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        static string Encode(string value) { return Convert.ToBase64String(Encoding.UTF8.GetBytes(value ?? "")); }
        static string Decode(string value) { return Encoding.UTF8.GetString(Convert.FromBase64String(value)); }
    }
}
