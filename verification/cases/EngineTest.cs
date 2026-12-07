using System;
using System.Collections.Generic;
using System.Linq;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Forms;

namespace StutterPro
{
    // ======================================================================
    // 引擎 + UI 的回归测试（无第三方框架，Check 自实现）。
    // 编译：csc /main:StutterPro.EngineTest（见 build.ps1 的 test 部分）
    // 覆盖：Excel 41 行对照 / 平均速度反推 / 自动段位置 / 溢出丢弃 / 双补齐 / 铺满(0 长度) /
    //       两级平滑（含箱约束与 4 位小数）/ 拆分（两行、多级、按长度） / 范围条 /
    //       多数据表与标签 / 撤销 / 项目文件往返 / 图案作用域 / 公式 / kiai / 表格拖动与缩放。
    // 运行使用有界 runner 隔离 TEMP、TMP、SP_DATA。分档与复跑规则见 docs/测试分档与回归执行.md。
    // 测试编号按加入时间递增（---- N. 段落 ----），新用例追加到对应段落或末尾。
    // ======================================================================
    static partial class EngineTest
    {
        [STAThread]
        static void Main(string[] args)
        {
            if (Environment.GetEnvironmentVariable("SP_VERIFY_NATIVE_DPI") == "1") Program.InitializeDisplay();
            try { Console.OutputEncoding = Encoding.UTF8; } catch { }
            T295WriteEnvMarker();
            if (Environment.GetEnvironmentVariable("SP_VERIFY_STATION") == "private") T311ClipboardSnapshot.Capture();

            var sections = new SortedDictionary<int, Action>
            {
                { 1, RunSection_01 },
                { 2, RunSection_02 },
                { 3, RunSection_03 },
                { 4, RunSection_04 },
                { 5, RunSection_05 },
                { 6, RunSection_06 },
                { 7, RunSection_07 },
                { 8, RunSection_08 },
                { 9, RunSection_09 },
                { 10, RunSection_10 },
                { 11, RunSection_11 },
                { 12, RunSection_12 },
                { 13, RunSection_13 },
                { 14, RunSection_14 },
                { 15, RunSection_15 },
                { 16, RunSection_16 },
                { 17, RunSection_17 },
                { 18, RunSection_18 },
                { 19, RunSection_19 },
                { 20, RunSection_20 },
                { 21, RunSection_21 },
                { 22, RunSection_22 },
                { 23, RunSection_23 },
                { 24, RunSection_24 },
                { 25, RunSection_25 },
                { 26, RunSection_26 },
                { 27, RunSection_27 },
                { 28, RunSection_28 },
                { 29, RunSection_29 },
                { 30, RunSection_30 },
                { 31, RunSection_31 },
                { 32, RunSection_32 },
                { 33, RunSection_33 },
                { 34, RunSection_34 },
                { 35, RunSection_35 },
                { 36, RunSection_36 },
                { 37, RunSection_37 },
                { 38, RunSection_38 },
                { 39, RunSection_39 },
                { 40, RunSection_40 },
                { 41, RunSection_41 },
                { 42, RunSection_42 },
                { 43, RunSection_43 },
                { 44, RunSection_44 },
                { 45, RunSection_45 },
                { 46, RunSection_46 },
                { 47, RunSection_47 },
                { 48, RunSection_48 },
                { 49, RunSection_49 },
                { 50, RunSection_50 },
                { 51, RunSection_51 },
                { 52, RunSection_52 },
                { 53, RunSection_53 },
                { 54, RunSection_54 },
                { 55, RunSection_55 },
                { 56, RunSection_56 },
                { 57, RunSection_57 },
                { 58, RunSection_58 },
                { 59, RunSection_59 },
                { 60, RunSection_60 },
                { 61, RunSection_61 },
                { 62, RunSection_62 },
                { 64, RunSection_64 },
                { 65, RunSection_65 },
                { 66, RunSection_66 },
                { 67, RunSection_67 },
                { 68, RunSection_68 },
                { 70, RunSection_70 },
                { 71, RunSection_71 },
                { 72, RunSection_72 },
                { 73, RunSection_73 },
                { 74, RunSection_74 },
                { 75, RunSection_75 },
                { 76, RunSection_76 },
                { 77, RunSection_77 },
                { 78, RunSection_78 },
                { 79, RunSection_79 },
                { 80, RunSection_80 },
                { 81, RunSection_81 },
                { 82, RunSection_82 },
                { 83, RunSection_83 },
                { 84, RunSection_84 },
                { 85, RunSection_85 },
                { 86, RunSection_86 },
                { 87, RunSection_87 },
                { 88, RunSection_88 },
                { 89, RunSection_89 },
                { 90, TestOverviewAlignment },
                { 91, TestBackgroundShape },
                { 92, RunSection_92 },
                { 93, RunSection_93 },
                { 94, RunSection_94 },
                { 95, TestSvRangeTools },
                { 96, RunSection_96 },
                { 98, RunSection_98 },
                { 99, RunSection_99 },
                { 100, RunModelAudit },
                { 101, RunSection_101 },
                { 102, RunSection_102 },
                { 103, RunSection_103 },
                { 104, RunSection_104 },
                { 105, RunSection_105 },
                { 106, RunSection_106 },
                { 107, RunSection_107 },
                { 108, RunSection_108 },
                { 109, RunSection_109 },
            };
            int[] selected;
            if (!TrySelectSections(args, sections, out selected))
            {
                Console.Error.WriteLine("Invalid test selection. Use --sections=01,02,... with registered section numbers.");
                T311ClipboardSnapshot.Restore();
                Environment.Exit(2);
                return;
            }

            Console.WriteLine("TEST_SELECTION=" + (args.Length == 0 ? "full" : "selected"));
            Console.WriteLine("TEST_SECTIONS=" + string.Join(",", selected.Select(FormatSection)));
            try
            {
                foreach (int section in selected)
                {
                    string id = FormatSection(section);
                    Console.WriteLine("TEST_SECTION_BEGIN=" + id);
                    var timer = System.Diagnostics.Stopwatch.StartNew();
                    sections[section]();
                    Console.WriteLine("TEST_SECTION_END=" + id + " ELAPSED_MS="
                        + timer.ElapsedMilliseconds.ToString(CultureInfo.InvariantCulture));
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("FATAL TEST EXCEPTION: " + ex.ToString());
                T311ClipboardSnapshot.Restore();
                Environment.Exit(1);
                return;
            }

            Console.WriteLine();
            Console.WriteLine(_fail == 0 ? "ALL TESTS PASSED" : (_fail + " TEST(S) FAILED"));
            T311ClipboardSnapshot.Restore();
            Environment.Exit(_fail == 0 ? 0 : 1);
        }

        static void LoadPatternSample(MainForm form)
        {
            typeof(MainForm).GetMethod("LoadSample", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(form, null);
        }

        static bool TrySelectSections(string[] args, SortedDictionary<int, Action> sections, out int[] selected)
        {
            selected = null;
            if (args.Length == 0)
            {
                selected = sections.Keys.ToArray();
                return true;
            }

            const string prefix = "--sections=";
            if (args.Length != 1 || !args[0].StartsWith(prefix, StringComparison.Ordinal)) return false;

            var requested = new HashSet<int>();
            foreach (string value in args[0].Substring(prefix.Length).Split(','))
            {
                int id;
                if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out id)
                    || !sections.ContainsKey(id)) return false;
                requested.Add(id);
            }
            selected = sections.Keys.Where(requested.Contains).ToArray();
            return selected.Length != 0;
        }

        static string FormatSection(int id)
        {
            return id.ToString("00", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// T295: child-side evidence of actual isolated environment. The runner reads
        /// this marker before cleanup and compares it with the requested runTemp.
        /// Failures never abort tests; unreadable values are written as unknown.
        /// </summary>
        static void T295WriteEnvMarker()
        {
            string sp = Environment.GetEnvironmentVariable("SP_DATA");
            string temp = Environment.GetEnvironmentVariable("TEMP");
            string tmp = Environment.GetEnvironmentVariable("TMP");
            string dir = string.IsNullOrEmpty(sp) ? Path.GetTempPath() : sp;
            try
            {
                if (string.IsNullOrEmpty(dir)) return;
                Directory.CreateDirectory(dir);
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("PID=" + System.Diagnostics.Process.GetCurrentProcess().Id);
                sb.AppendLine("SP_DATA=" + (string.IsNullOrEmpty(sp) ? "unknown" : sp));
                sb.AppendLine("TEMP=" + (string.IsNullOrEmpty(temp) ? "unknown" : temp));
                sb.AppendLine("TMP=" + (string.IsNullOrEmpty(tmp) ? "unknown" : tmp));
                File.WriteAllText(Path.Combine(dir, "t295_env_marker.txt"), sb.ToString(), new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                Console.WriteLine("T295 env marker error: " + ex.ToString());
            }
        }
    }
}

