using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace StutterPro
{
    /// <summary>
    /// T311：EngineTest 进程对用户剪贴板的隔离快照。运行前读取全部 formats/data，
    /// 正常退出/Invalid selection/异常路径在 Environment.Exit 前恢复；仅当当前
    /// GetClipboardOwner PID == EngineTest PID 时恢复，避免覆盖运行期间外部新写内容。
    /// 不可读/不支持格式只记录，不阻断测试；初始化失败也保持 Captured=false。
    /// </summary>
    internal static class T311ClipboardSnapshot
    {
        static DataObject _snapshot;
        static string[] _formats = new string[0];
        static bool _captured;
        static string _captureError = "";
        static readonly List<string> _dataErrors = new List<string>();
        static int _captureOwnerPid;

        [DllImport("user32.dll")]
        static extern IntPtr GetClipboardOwner();

        [DllImport("user32.dll")]
        static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

        public static bool Captured { get { return _captured; } }
        public static string CaptureSummary
        {
            get
            {
                return "formats=" + _formats.Length + " [" + string.Join("|", _formats)
                    + "] dataErrors=" + _dataErrors.Count
                    + (_captureError.Length == 0 ? "" : " captureError=" + _captureError);
            }
        }

        public static void Capture()
        {
            _snapshot = null;
            _formats = new string[0];
            _dataErrors.Clear();
            _captureError = "";
            _captured = false;
            _captureOwnerPid = CurrentOwnerPid();
            try
            {
                IDataObject source = Clipboard.GetDataObject();
                if (source == null)
                {
                    Console.WriteLine("T311 clipboard snapshot skipped: no data object");
                    return;
                }
                string[] formats = source.GetFormats();
                if (formats == null) formats = new string[0];
                DataObject snap = new DataObject();
                int copied = 0;
                for (int i = 0; i < formats.Length; i++)
                {
                    string format = formats[i];
                    if (string.IsNullOrEmpty(format)) continue;
                    try
                    {
                        object data = source.GetData(format);
                        if (data == null)
                        {
                            _dataErrors.Add(format + ":null");
                            continue;
                        }
                        snap.SetData(format, data);
                        copied++;
                    }
                    catch (Exception ex)
                    {
                        _dataErrors.Add(format + ":" + ex.GetType().Name);
                    }
                }
                _snapshot = snap;
                _formats = formats;
                _captured = true;
                Console.WriteLine("T311 clipboard snapshot ownerPid=" + _captureOwnerPid
                    + " formats=" + _formats.Length + " copied=" + copied
                    + " dataErrors=" + _dataErrors.Count);
            }
            catch (Exception ex)
            {
                _captureError = ex.GetType().Name + ": " + ex.Message;
                Console.WriteLine("T311 clipboard snapshot error: " + _captureError);
            }
        }

        /// <summary>正常退出/异常兜底调用；不抛异常、不改变测试结果。</summary>
        public static void Restore()
        {
            if (!_captured || _snapshot == null)
            {
                Console.WriteLine("T311 clipboard restore skipped: not captured");
                return;
            }
            int owner = CurrentOwnerPid();
            if (owner == 0)
            {
                Console.WriteLine("T311 clipboard restore skipped: no current owner");
                return;
            }
            int self = System.Diagnostics.Process.GetCurrentProcess().Id;
            if (owner != self)
            {
                Console.WriteLine("T311 clipboard restore skipped: external ownerPid=" + owner
                    + " selfPid=" + self);
                return;
            }
            try
            {
                Clipboard.SetDataObject(_snapshot, true);
                Console.WriteLine("T311 clipboard restored formats=" + _formats.Length
                    + " dataErrors=" + _dataErrors.Count);
            }
            catch (Exception ex)
            {
                Console.WriteLine("T311 clipboard restore error: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        static int CurrentOwnerPid()
        {
            try
            {
                IntPtr hwnd = GetClipboardOwner();
                if (hwnd == IntPtr.Zero) return 0;
                uint pid;
                GetWindowThreadProcessId(hwnd, out pid);
                return unchecked((int)pid);
            }
            catch
            {
                return 0;
            }
        }
    }
}
