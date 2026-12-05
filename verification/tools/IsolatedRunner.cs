using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

internal static class IsolatedRunner
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int Size;
        public string Reserved, Desktop, Title;
        public int X, Y, Width, Height, Columns, Rows, Fill, Flags;
        public short Show, ReservedSize;
        public IntPtr ReservedData, Input, Output, Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInfo
    {
        public IntPtr Process, Thread;
        public uint Pid, Tid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Security
    {
        public int Size;
        public IntPtr Descriptor;
        [MarshalAs(UnmanagedType.Bool)] public bool Inherit;
    }

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowStation(string name, uint flags, uint access, IntPtr security);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetProcessWindowStation(IntPtr station);
    [DllImport("user32.dll")]
    private static extern IntPtr GetProcessWindowStation();
    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool GetUserObjectInformation(IntPtr handle, int index, StringBuilder buffer, uint size, out uint needed);
    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, uint flags, uint access, IntPtr security);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CreateProcess(string app, StringBuilder command, IntPtr processSecurity, IntPtr threadSecurity,
        bool inherit, uint flags, IntPtr environment, string directory, ref StartupInfo startup, out ProcessInfo child);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateFile(string name, uint access, uint share, ref Security security, uint creation,
        uint attributes, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(IntPtr handle, uint timeout);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool TerminateProcess(IntPtr handle, uint exit);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetExitCodeProcess(IntPtr handle, out uint code);
    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);
    [StructLayout(LayoutKind.Sequential)]
    struct JobLimits {
        public long ProcessTime, JobTime;
        public uint Flags;
        public UIntPtr MinWorking, MaxWorking;
        public uint Active;
        public UIntPtr Affinity;
        public uint Priority, Scheduling;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct ExtendedJobLimits {
        public JobLimits Limits;
        public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes;
        public UIntPtr ProcessMemory, JobMemory, PeakProcess, PeakJob;
    }
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr CreateJobObject(IntPtr security, string name);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool SetInformationJobObject(IntPtr job, int type, ref ExtendedJobLimits limits, int size);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern uint ResumeThread(IntPtr thread);

    private delegate bool EnumWindow(IntPtr window, IntPtr parameter);
    [DllImport("user32.dll")]
    private static extern bool EnumDesktopWindows(IntPtr desktop, EnumWindow callback, IntPtr parameter);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr window, StringBuilder title, int length);
    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    // Only close a visible Stutter Pro main window owned by the exact process we launched.
    // This checks the shipping entry point, DPI setup, and a normal blank-project exit.
    private static bool CloseStartedApp(IntPtr desktop, ProcessInfo child)
    {
        var elapsed = Stopwatch.StartNew();
        while (elapsed.ElapsedMilliseconds < 12000 && WaitForSingleObject(child.Process, 0) == 258)
        {
            bool sent = false;
            EnumDesktopWindows(desktop, delegate(IntPtr window, IntPtr ignored) {
                uint owner;
                GetWindowThreadProcessId(window, out owner);
                if (owner != child.Pid || !IsWindowVisible(window)) return true;
                var title = new StringBuilder(256);
                GetWindowText(window, title, title.Capacity);
                if (!title.ToString().StartsWith("Stutter Pro", StringComparison.Ordinal)) return true;
                sent = PostMessage(window, 0x10, IntPtr.Zero, IntPtr.Zero);
                return !sent;
            }, IntPtr.Zero);
            if (sent) return true;
            System.Threading.Thread.Sleep(75);
        }
        return false;
    }

    private static void Require(bool ok, string action)
    {
        if (!ok) throw new Win32Exception(Marshal.GetLastWin32Error(), action);
    }

    private static string StationName(IntPtr station)
    {
        var name = new StringBuilder(260);
        uint needed;
        Require(GetUserObjectInformation(station, 2, name, 520, out needed), "Read window station name");
        return name.ToString();
    }

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            if (args.Length == 2 && args[0] == "--probe")
            {
                string stationName = StationName(GetProcessWindowStation());
                if (stationName != args[1] || stationName.Equals("WinSta0", StringComparison.OrdinalIgnoreCase)) return 21;
                IDataObject initial = Clipboard.GetDataObject();
                if (initial != null && initial.GetFormats(false).Length != 0) return 22;
                Clipboard.SetText("isolated clipboard preflight");
                if (Clipboard.GetText() != "isolated clipboard preflight") return 23;
                Clipboard.Clear();
                if (Clipboard.ContainsText()) return 24;
                Console.WriteLine("PRIVATE_STATION=" + stationName + " OLE_CLIPBOARD=write_read_clear_ok");
                return 0;
            }
            if (args.Length != 4 || !System.Text.RegularExpressions.Regex.IsMatch(args[2], @"^\d{1,3}(,\d{1,3})*$"))
                throw new ArgumentException("Expected engine, new run directory, sections and timeout in seconds");
            using (var mutex = new System.Threading.Mutex(false, @"Local\StutterProVerifyClipboard")) {
                bool isolated = Environment.GetEnvironmentVariable("SP_VERIFY_STATION") == "private";
                if (isolated) {
                    try { if (!mutex.WaitOne(120000)) throw new TimeoutException("Private clipboard is in use"); }
                    catch (System.Threading.AbandonedMutexException) { }
                }
                try { return Run(Path.GetFullPath(args[0]), Path.GetFullPath(args[1]), args[2], checked(uint.Parse(args[3]) * 1000)); }
                finally { if (isolated) mutex.ReleaseMutex(); }
            }
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e.GetType().Name + ": " + e.Message);
            var windows = e as Win32Exception;
            if (windows != null) Console.Error.WriteLine("WIN32_ERROR=" + windows.NativeErrorCode);
            return 125;
        }
    }

    private static int Run(string exe, string output, string sections, uint timeout)
    {
        if (!File.Exists(exe) || Directory.Exists(output)) throw new IOException("Invalid run paths");
        Directory.CreateDirectory(output);
        string data = Path.Combine(output, "data");
        Directory.CreateDirectory(data);
        Environment.SetEnvironmentVariable("SP_DATA", data);
        Environment.SetEnvironmentVariable("TEMP", output);
        Environment.SetEnvironmentVariable("TMP", output);


        // The logon-session default is separate from the interactive user's window station.
        bool privateClipboard = Environment.GetEnvironmentVariable("SP_VERIFY_STATION") == "private";
        IntPtr station = privateClipboard
            ? CreateWindowStation(null, 0, 0x10000000, IntPtr.Zero)
            : GetProcessWindowStation();
        Require(station != IntPtr.Zero, "Create private window station");
        string stationName = StationName(station);
        if (privateClipboard && stationName.Equals("WinSta0", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Refusing the interactive station");
        if (privateClipboard) Require(SetProcessWindowStation(station), "Attach launcher to private window station");
        string testDesktop = "StutterTest_" + Guid.NewGuid().ToString("N");
        IntPtr desktop = CreateDesktop(testDesktop, IntPtr.Zero, IntPtr.Zero, 0, 0x01FF, IntPtr.Zero);
        Require(desktop != IntPtr.Zero, "Create private test desktop");
        if (StationName(GetProcessWindowStation()) != stationName) throw new InvalidOperationException("Unexpected station");
        string desktopName = stationName + "\\" + testDesktop;
        string launcher = typeof(IsolatedRunner).Assembly.Location;
        using (var log = new StreamWriter(Path.Combine(output, "run.log"), false, new UTF8Encoding(false)))
        {
            log.AutoFlush = true;
            log.WriteLine("START_UTC=" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
            log.WriteLine("DESKTOP=" + desktopName);
            log.WriteLine("TEMP=" + output + " TMP=" + output + " SP_DATA=" + data);
            if (privateClipboard) {
                int probe = Launch(launcher, "--probe " + stationName, output, desktopName, output, "probe", 12000, log);
                if (probe != 0) throw new InvalidOperationException("Isolated clipboard preflight failed: " + probe);
            }
            if (!privateClipboard) {
                string app = Path.Combine(Path.GetDirectoryName(exe), "Stutter Pro 2.0.exe");
                int startup = Launch(app, "", output, desktopName, output, "app", 12000, log, desktop);
                if (startup != 0) throw new InvalidOperationException("Production startup/close failed: " + startup);
            }
            int result = 0;
            foreach (string section in sections.Split(',')) {
                string dir = Path.Combine(output, section);
                string profile = Path.Combine(dir, "data");
                Directory.CreateDirectory(profile);
                Environment.SetEnvironmentVariable("SP_DATA", profile);
                Environment.SetEnvironmentVariable("TEMP", dir);
                Environment.SetEnvironmentVariable("TMP", dir);
                int code = Launch(exe, "--sections=" + section, dir, desktopName, dir, "engine", timeout, log);
                if (code != 0) result = code;
            }
            return result;
        }
    }

    private static IntPtr FileHandle(string path, uint access, uint mode)
    {
        var security = new Security { Size = Marshal.SizeOf(typeof(Security)), Inherit = true };
        IntPtr file = CreateFile(path, access, 3, ref security, mode, 0x80, IntPtr.Zero);
        Require(file != new IntPtr(-1), "Open redirected stream");
        return file;
    }

    private static int Launch(string exe, string args, string cwd, string desktop, string output, string label,
        uint timeout, StreamWriter log, IntPtr smokeDesktop = default(IntPtr))
    {
        IntPtr stdout = IntPtr.Zero, stderr = IntPtr.Zero, stdin = IntPtr.Zero;
        ProcessInfo child = new ProcessInfo();
        IntPtr job = CreateJobObject(IntPtr.Zero, null);
        Require(job != IntPtr.Zero, "Create bounded child job");
        try
        {
            stdout = FileHandle(Path.Combine(output, label + ".out.log"), 0x40000000, 1);
            stderr = FileHandle(Path.Combine(output, label + ".err.log"), 0x40000000, 1);
            stdin = FileHandle("NUL", 0x80000000, 3);
            var startup = new StartupInfo
            {
                Size = Marshal.SizeOf(typeof(StartupInfo)), Desktop = desktop, Flags = 0x100,
                Input = stdin, Output = stdout, Error = stderr
            };
            var cmd = new StringBuilder("\"" + exe + "\" " + args);
            var limits = new ExtendedJobLimits();
            limits.Limits.Flags = 0x2000; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
            Require(SetInformationJobObject(job, 9, ref limits, Marshal.SizeOf(typeof(ExtendedJobLimits))), "Set child lifetime");
            Require(CreateProcess(exe, cmd, IntPtr.Zero, IntPtr.Zero, true, 0x08000004,
                IntPtr.Zero, cwd, ref startup, out child), "Start " + label + " on private desktop");
            Require(AssignProcessToJobObject(job, child.Process), "Attach child to bounded job");
            Require(ResumeThread(child.Thread) != uint.MaxValue, "Start bounded child");
        }
        catch {
            if (child.Process != IntPtr.Zero) { TerminateProcess(child.Process, 125); CloseHandle(child.Process); }
            if (child.Thread != IntPtr.Zero) CloseHandle(child.Thread);
            CloseHandle(job);
            throw;
        }
        finally
        {
            if (stdin != IntPtr.Zero) CloseHandle(stdin);
            if (stderr != IntPtr.Zero) CloseHandle(stderr);
            if (stdout != IntPtr.Zero) CloseHandle(stdout);
        }
        try
        {
            log.WriteLine(label + " PID=" + child.Pid + " EXE=" + exe + " ARGS=" + args
                + " START_UTC=" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + " TIMEOUT_MS=" + timeout);
            bool ready = smokeDesktop == IntPtr.Zero || CloseStartedApp(smokeDesktop, child);
            uint wait = WaitForSingleObject(child.Process, ready ? timeout : 0);
            if (wait != 0)
            {
                Require(TerminateProcess(child.Process, 124), "Terminate owned " + label + " process");
                Require(WaitForSingleObject(child.Process, 5000) == 0, "Wait for owned process after timeout");
                log.WriteLine(label + " OWNED_PROCESS_TERMINATED WAIT_STATUS=" + wait);
            }
            uint code;
            Require(GetExitCodeProcess(child.Process, out code), "Read " + label + " exit code");
            log.WriteLine(label + " EXIT_CODE=" + code + " ENDED_UTC=" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
            return wait == 0 && ready ? unchecked((int)code) : 124;
        }
        finally
        {
            CloseHandle(child.Thread);
            CloseHandle(child.Process);
            CloseHandle(job);
        }
    }
}
