using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace StutterPro
{
    static class CrashLog
    {
        internal static void Install()
        {
            AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
            {
                Write("UnhandledException", e.ExceptionObject, e.IsTerminating);
            };
            // 界面线程的未处理异常与后台线程共用日志入口。
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        }

        internal static void Write(string source, object exception, bool terminating)
        {
            try
            {
                DateTime now = DateTime.UtcNow;
                int pid;
                using (Process current = Process.GetCurrentProcess()) pid = current.Id;
                string fileName = now.ToString("yyyyMMdd-HHmmss-fffffff", CultureInfo.InvariantCulture) +
                    "-" + pid.ToString(CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N") + ".log";
                string text = "Stutter Pro 2.0" + Environment.NewLine +
                    "UTC: " + now.ToString("o", CultureInfo.InvariantCulture) + Environment.NewLine +
                    "PID: " + pid.ToString(CultureInfo.InvariantCulture) + Environment.NewLine +
                    "Source: " + source + Environment.NewLine + "Terminating: " + terminating +
                    Environment.NewLine + Environment.NewLine + exception;

                if (!TryWrite(Store.Dir(), "crashes", fileName, text))
                    TryWrite(Path.GetTempPath(), "StutterPro/crashes", fileName, text);
            }
            catch { }
        }

        static bool TryWrite(string root, string subdirectory, string fileName, string text)
        {
            try
            {
                string directory = Path.Combine(root, subdirectory);
                Directory.CreateDirectory(directory);
                File.WriteAllText(Path.Combine(directory, fileName), text, new UTF8Encoding(false));
                return true;
            }
            catch { return false; }
        }
    }
}
