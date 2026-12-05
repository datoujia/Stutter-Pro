using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace StutterPro
{
    static partial class EngineTest
    {
        static Doc AtomicDoc(string name)
        {
            Doc d = new Doc();
            Sheet s = new Sheet(name);
            PatternTable t = new PatternTable("数据表 1");
            t.Rows.Add(new NormalRow("0.5", "2"));
            t.Rows.Add(new NormalRow("0.5", "1"));
            s.Tables.Add(t);
            d.Sheets.Add(s);
            return d;
        }

        static string AtomicTempDir()
        {
            string root = Environment.GetEnvironmentVariable("SP_DATA");
            if (string.IsNullOrEmpty(root)) root = System.IO.Path.GetTempPath();
            string dir = System.IO.Path.Combine(root, "atomic_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        static void ClearAtomicHooks()
        {
            ProjectFile.SaveTestAfterTempWrite = null;
            ProjectFile.SaveTestDuringWrite = null;
            ProjectFile.SaveTestBeforeCommit = null;
            ProjectFile.SaveTestReplaceOverride = null;
        }

        static bool NoTempFiles(string dir, string namePrefix)
        {
            foreach (string p in Directory.GetFiles(dir))
            {
                string n = System.IO.Path.GetFileName(p);
                if (n.StartsWith(namePrefix, StringComparison.Ordinal) &&
                    (n.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".bak", StringComparison.OrdinalIgnoreCase)))
                    return false;
            }
            return true;
        }

        static void RunSection_64()
        {
            string dir = AtomicTempDir();
            string path = System.IO.Path.Combine(dir, "project.svproj");
            string name = "project.svproj";
            try
            {
                // 既有项目成功覆盖
                Doc d = AtomicDoc("初始");
                ProjectFile.Save(d, path);
                byte[] oldBytes = File.ReadAllBytes(path);
                d.Dirty = true;
                d.Sheets[0].Name = "覆盖后";
                ProjectFile.Save(d, path);
                Check("saveatomic: overwrite success", File.ReadAllText(path, Encoding.UTF8).Contains("覆盖后")
                    && d.Path == path && !d.Dirty, "");
                Check("saveatomic: no temp after overwrite", NoTempFiles(dir, name), "");

                // 新目标成功
                string newPath = System.IO.Path.Combine(dir, "new.svproj");
                Doc fresh = AtomicDoc("新项目");
                ProjectFile.Save(fresh, newPath);
                Check("saveatomic: new target success", File.Exists(newPath) && fresh.Path == newPath && !fresh.Dirty, "");

                // 写入失败：原文件字节/Path/Dirty 不变，本次 temp 清理
                Doc failDoc = AtomicDoc("写失败");
                ProjectFile.Save(failDoc, path);
                byte[] before = File.ReadAllBytes(path);
                failDoc.Dirty = true;
                ProjectFile.SaveTestAfterTempWrite = delegate(string t) { throw new IOException("inject write failure"); };
                bool writeFailed = false;
                try { ProjectFile.Save(failDoc, path); }
                catch (IOException) { writeFailed = true; }
                finally { ClearAtomicHooks(); }
                Check("saveatomic: write failure propagates", writeFailed, "");
                Check("saveatomic: write failure original bytes", SameBytesForTest(before, File.ReadAllBytes(path)), "");
                Check("saveatomic: write failure path/dirty", failDoc.Path == path && failDoc.Dirty, "");
                Check("saveatomic: write failure temp cleanup", NoTempFiles(dir, name), "");

                // 只读目标：安全失败，原内容不变
                File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);
                failDoc.Dirty = true;
                bool roFailed = false;
                try { ProjectFile.Save(failDoc, path); }
                catch (IOException) { roFailed = true; }
                finally { File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.ReadOnly); }
                Check("saveatomic: readonly safe failure", roFailed, "");
                Check("saveatomic: readonly original bytes", SameBytesForTest(before, File.ReadAllBytes(path)), "");
                Check("saveatomic: readonly path/dirty", failDoc.Path == path && failDoc.Dirty, "");
                Check("saveatomic: readonly temp cleanup", NoTempFiles(dir, name), "");

                // 写入/Flush 阶段失败：原文件字节/Path/Dirty 不变，本次 temp 清理
                Doc writeFailDoc = AtomicDoc("写入中失败");
                ProjectFile.Save(writeFailDoc, path);
                byte[] beforeWrite = File.ReadAllBytes(path);
                writeFailDoc.Dirty = true;
                ProjectFile.SaveTestDuringWrite = delegate(string t) { throw new IOException("inject write/flush failure"); };
                bool duringWriteFailed = false;
                try { ProjectFile.Save(writeFailDoc, path); }
                catch (IOException) { duringWriteFailed = true; }
                finally { ClearAtomicHooks(); }
                Check("saveatomic: during-write failure propagates", duringWriteFailed, "");
                Check("saveatomic: during-write original bytes", SameBytesForTest(beforeWrite, File.ReadAllBytes(path)), "");
                Check("saveatomic: during-write path/dirty", writeFailDoc.Path == path && writeFailDoc.Dirty, "");
                Check("saveatomic: during-write temp cleanup", NoTempFiles(dir, name), "");

                // 提交前 hook 失败
                Doc beforeCommitDoc = AtomicDoc("提交前失败");
                ProjectFile.Save(beforeCommitDoc, path);
                byte[] beforeCommitBytes = File.ReadAllBytes(path);
                beforeCommitDoc.Dirty = true;
                ProjectFile.SaveTestBeforeCommit = delegate(string t, string target, string backup) { throw new IOException("inject before commit"); };
                bool beforeCommitFailed = false;
                try { ProjectFile.Save(beforeCommitDoc, path); }
                catch (IOException) { beforeCommitFailed = true; }
                finally { ClearAtomicHooks(); }
                Check("saveatomic: before-commit failure propagates", beforeCommitFailed, "");
                Check("saveatomic: before-commit original bytes", SameBytesForTest(beforeCommitBytes, File.ReadAllBytes(path)), "");
                Check("saveatomic: before-commit path/dirty", beforeCommitDoc.Path == path && beforeCommitDoc.Dirty, "");
                Check("saveatomic: before-commit temp cleanup", NoTempFiles(dir, name), "");

                // 占用目标：允许读取旧字节，但阻止替换，必须走到提交失败路径
                Doc lockedDoc = AtomicDoc("占用");
                ProjectFile.Save(lockedDoc, path);
                byte[] beforeLock = File.ReadAllBytes(path);
                lockedDoc.Dirty = true;
                bool lockFailed = false;
                using (FileStream hold = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    try { ProjectFile.Save(lockedDoc, path); }
                    catch (IOException) { lockFailed = true; }
                }
                Check("saveatomic: locked safe failure", lockFailed, "");
                Check("saveatomic: locked original bytes", SameBytesForTest(beforeLock, File.ReadAllBytes(path)), "");
                Check("saveatomic: locked path/dirty", lockedDoc.Path == path && lockedDoc.Dirty, "");
                Check("saveatomic: locked temp cleanup", NoTempFiles(dir, name), "");

                // 提交中途失败且 target 被其他实例写成新内容：不得用 backup 覆盖未知更新
                Doc changedDoc = AtomicDoc("并发更新");
                ProjectFile.Save(changedDoc, path);
                changedDoc.Dirty = true;
                ProjectFile.SaveTestReplaceOverride = delegate(string temp, string target, string backup)
                {
                    File.Copy(target, backup, true);
                    File.WriteAllText(target, "external-new-content", Encoding.UTF8);
                    return new IOException("inject replace failure after external update");
                };
                bool changedFailed = false;
                try { ProjectFile.Save(changedDoc, path); }
                catch (IOException) { changedFailed = true; }
                finally { ClearAtomicHooks(); }
                Check("saveatomic: concurrent update conflict propagates", changedFailed, "");
                Check("saveatomic: concurrent update target preserved",
                    File.ReadAllText(path, Encoding.UTF8) == "external-new-content", "");
                Check("saveatomic: concurrent update backup preserved",
                    Directory.GetFiles(dir, name + ".*.bak").Length == 1, "");
                Check("saveatomic: concurrent update path/dirty", changedDoc.Path == path && changedDoc.Dirty, "");
                foreach (string b in Directory.GetFiles(dir, name + ".*.bak")) File.Delete(b);

                // 提交中途失败：使用 hook 模拟 Replace 删除目标后失败，应恢复旧内容并上抛
                Doc recDoc = AtomicDoc("提交恢复");
                ProjectFile.Save(recDoc, path);
                byte[] beforeReplace = File.ReadAllBytes(path);
                recDoc.Dirty = true;
                ProjectFile.SaveTestReplaceOverride = delegate(string temp, string target, string backup)
                {
                    File.Copy(target, backup, true);
                    File.Delete(target);
                    return new IOException("inject replace failure after target loss");
                };
                bool recFailed = false;
                try { ProjectFile.Save(recDoc, path); }
                catch (IOException) { recFailed = true; }
                finally { ClearAtomicHooks(); }
                Check("saveatomic: replace failure propagates", recFailed, "");
                Check("saveatomic: replace failure recovered bytes", File.Exists(path) && SameBytesForTest(beforeReplace, File.ReadAllBytes(path)), "");
                Check("saveatomic: replace failure path/dirty", recDoc.Path == path && recDoc.Dirty, "");
                Check("saveatomic: replace failure cleanup", NoTempFiles(dir, name), "");

                // 已存在目标的 DACL/属性：保存前后访问控制 SDDL 不改变。
                // 说明：DSH 沙箱禁止 SetSecurityInfo，无法在测试内构造自定义 DACL；
                // 这里验证默认/继承 DACL 往返，自定义受保护 DACL 由外部普通 Windows 环境复核。
                try
                {
                    Doc aclDoc = AtomicDoc("ACL");
                    ProjectFile.Save(aclDoc, path);
                    string aclBefore = System.IO.File.GetAccessControl(path,
                        System.Security.AccessControl.AccessControlSections.Access)
                        .GetSecurityDescriptorSddlForm(System.Security.AccessControl.AccessControlSections.Access);
                    aclDoc.Dirty = true;
                    ProjectFile.Save(aclDoc, path);
                    string aclAfter = System.IO.File.GetAccessControl(path,
                        System.Security.AccessControl.AccessControlSections.Access)
                        .GetSecurityDescriptorSddlForm(System.Security.AccessControl.AccessControlSections.Access);
                    Check("saveatomic: existing DACL preserved", aclBefore == aclAfter, aclBefore + " => " + aclAfter);
                }
                catch (Exception aex)
                {
                    Check("saveatomic: existing DACL fixture", false, aex.GetType().FullName + ": " + aex.Message);
                }

                string dirTarget = System.IO.Path.Combine(dir, "targetdir");
                Directory.CreateDirectory(dirTarget);
                Doc dirDoc = AtomicDoc("目录目标");
                bool dirFailed = false;
                try { ProjectFile.Save(dirDoc, dirTarget); }
                catch (IOException) { dirFailed = true; }
                catch (UnauthorizedAccessException) { dirFailed = true; }
                Check("saveatomic: directory target safe failure", dirFailed && Directory.Exists(dirTarget), "");
            }
            finally
            {
                ClearAtomicHooks();
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
                catch { }
            }
        }

        static bool SameBytesForTest(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }
    }
}
