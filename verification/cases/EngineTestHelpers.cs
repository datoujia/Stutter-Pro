using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows.Forms;

namespace StutterPro
{
    // ======================================================================
    // 测试辅助方法（EngineTest 的 partial 部分）
    // 断言、取色、剪贴板、表格/引擎结果快照、平滑结果校验等纯工具，和用例本身分开。
    // ======================================================================
    static partial class EngineTest
    {        const string SAMPLE_NOTES =
            "02:22:948 (142948|3,142948|2,142948|1,143055|0,143162|1,143269|2,143376|0,143376|1," +
            "143376|3,143483|2,143590|0,143590|3,143590|1,143698|2,143805|1,143805|0,143912|3," +
            "144019|2,144019|1,144019|0) - ";

        static readonly string[] EXPECTED =
        {
            "142948,-25,4,2,0,0,0,0",
            "142969.4,-400,4,2,0,0,0,0",
            "143055,-25,4,2,0,0,0,0",
            "143076.4,-400,4,2,0,0,0,0",
            "143162,-25,4,2,0,0,0,0",
            "143183.4,-400,4,2,0,0,0,0",
            "143269,-25,4,2,0,0,0,0",
            "143290.4,-400,4,2,0,0,0,0",
            "143376,-25,4,2,0,0,0,0",
            "143397.4,-400,4,2,0,0,0,0",
            "143483,-25,4,2,0,0,0,0",
            "143504.4,-400,4,2,0,0,0,0",
            "143590,-25,4,2,0,0,0,0",
            "143611.6,-400,4,2,0,0,0,0",
            "143698,-25,4,2,0,0,0,0",
            "143719.4,-400,4,2,0,0,0,0",
            "143805,-25,4,2,0,0,0,0",
            "143826.4,-400,4,2,0,0,0,0",
            "143912,-25,4,2,0,0,0,0",
            "143933.4,-400,4,2,0,0,0,0",
            "144019,-100,4,2,0,0,0,0",
        };

        // 副本表：F = 4,3,2，自动段补第 1 段（长度 0.2 / SV 0.8）
        static readonly string[] EXPECTED_ORDER =
        {
            "142948,-125,4,2,0,0,0,0",
            "142969.4,-333.333333333333,4,2,0,0,0,0",
            "142990.8,-111.111111111111,4,2,0,0,0,0",
            "143012.2,-66.6666666666667,4,2,0,0,0,0",
            "143055,-125,4,2,0,0,0,0",
            "143076.4,-333.333333333333,4,2,0,0,0,0",
            "143097.8,-111.111111111111,4,2,0,0,0,0",
            "143119.2,-66.6666666666667,4,2,0,0,0,0",
            "143162,-125,4,2,0,0,0,0",
            "143183.4,-333.333333333333,4,2,0,0,0,0",
            "143204.8,-111.111111111111,4,2,0,0,0,0",
            "143226.2,-66.6666666666667,4,2,0,0,0,0",
            "143269,-125,4,2,0,0,0,0",
            "143290.4,-333.333333333333,4,2,0,0,0,0",
            "143311.8,-111.111111111111,4,2,0,0,0,0",
            "143333.2,-66.6666666666667,4,2,0,0,0,0",
            "143376,-125,4,2,0,0,0,0",
            "143397.4,-333.333333333333,4,2,0,0,0,0",
            "143418.8,-111.111111111111,4,2,0,0,0,0",
            "143440.2,-66.6666666666667,4,2,0,0,0,0",
            "143483,-125,4,2,0,0,0,0",
            "143504.4,-333.333333333333,4,2,0,0,0,0",
            "143525.8,-111.111111111111,4,2,0,0,0,0",
            "143547.2,-66.6666666666667,4,2,0,0,0,0",
            "143590,-125,4,2,0,0,0,0",
            "143611.6,-333.333333333333,4,2,0,0,0,0",
            "143633.2,-111.111111111111,4,2,0,0,0,0",
            "143654.8,-66.6666666666667,4,2,0,0,0,0",
            "143698,-125,4,2,0,0,0,0",
            "143719.4,-333.333333333333,4,2,0,0,0,0",
            "143740.8,-111.111111111111,4,2,0,0,0,0",
            "143762.2,-66.6666666666667,4,2,0,0,0,0",
            "143805,-125,4,2,0,0,0,0",
            "143826.4,-333.333333333333,4,2,0,0,0,0",
            "143847.8,-111.111111111111,4,2,0,0,0,0",
            "143869.2,-66.6666666666667,4,2,0,0,0,0",
            "143912,-125,4,2,0,0,0,0",
            "143933.4,-333.333333333333,4,2,0,0,0,0",
            "143954.8,-111.111111111111,4,2,0,0,0,0",
            "143976.2,-66.6666666666667,4,2,0,0,0,0",
            "144019,-100,4,2,0,0,0,0",
        };

        static int _fail;

        static void Check(string name, bool ok, string detail)
        {
            Console.WriteLine((ok ? "PASS  " : "FAIL  ") + name);
            if (!ok)
            {
                _fail++;
                if (detail != null) Console.WriteLine("      " + detail.Replace("\n", "\n      "));
            }
        }

        static void CompareLines(string name, List<string> got, string[] want)
        {
            bool ok = got.Count == want.Length;
            string detail = null;
            if (!ok) detail = "count got=" + got.Count + " want=" + want.Length;
            else
            {
                for (int i = 0; i < want.Length; i++)
                {
                    if (got[i] != want[i])
                    {
                        ok = false;
                        detail = "line " + (i + 1) + ":\n  got  " + got[i] + "\n  want " + want[i];
                        break;
                    }
                }
            }
            Check(name, ok, detail);
        }

        /// <summary>最右边一个匹配目标颜色的像素列；没有返回 -1（用来确认曲线铺满了画布）。</summary>
        static int RightmostColor(Bitmap bmp, Color want, int tol)
        {
            for (int x = bmp.Width - 1; x >= 0; x--)
            {
                for (int y = 0; y < bmp.Height; y++)
                {
                    Color p = bmp.GetPixel(x, y);
                    if (Math.Abs(p.R - want.R) <= tol &&
                        Math.Abs(p.G - want.G) <= tol &&
                        Math.Abs(p.B - want.B) <= tol) return x;
                }
            }
            return -1;
        }

        /// <summary>所有 Card 的标题（用来核对界面改名）。</summary>
        static List<string> CardTitles(Control root)
        {
            List<string> list = new List<string>();
            foreach (Control c in root.Controls)
            {
                Card card = c as Card;
                if (card != null)
                {
                    FieldInfo f = typeof(Card).GetField("_title",
                        BindingFlags.NonPublic | BindingFlags.Instance);
                    if (f != null) list.Add((string)f.GetValue(card));
                }
                list.AddRange(CardTitles(c));
            }
            return list;
        }

        /// <summary>测试用：读剪贴板（重试）。</summary>
        static string ReadClip()
        {
            for (int i = 0; i < 4; i++)
            {
                try
                {
                    if (Clipboard.ContainsText()) return Clipboard.GetText();
                    return "";
                }
                catch (Exception) { System.Threading.Thread.Sleep(40); }
            }
            return "";
        }
        /// <summary>测试用：写剪贴板时重试（别的程序可能短暂占用）。</summary>
        static bool SetClip(string text)
        {
            for (int i = 0; i < 6; i++)
            {
                try { Clipboard.SetText(text); return true; }
                catch (Exception) { System.Threading.Thread.Sleep(40); }
            }
            return false;
        }
        /// <summary>
        /// 某一列在显示顺序里的左边界（行序列 DisplayIndex=0 显示在最左；
        /// 窗口没显示时不能依赖 GetCellDisplayRectangle，测试里用它自己算坐标）。
        /// </summary>
        static int DisplayLeft(PatternGrid g, int col)
        {
            int x = 0;
            for (int d = 0; d < g.Columns.Count; d++)
            {
                DataGridViewColumn found = null;
                foreach (DataGridViewColumn c in g.Columns)
                    if (c.DisplayIndex == d) { found = c; break; }
                if (found == null) continue;
                if (found.Index == col) return x;
                x += found.Width;
            }
            return x;
        }

        /// <summary>手动行的长度列表（按表格顺序）。</summary>
        static string ManualLens(PatternGrid g)
        {
            List<string> list = new List<string>();
            for (int i = 0; i < g.Rows.Count; i++)
            {
                if (PatternGrid.IsAuto(g.Rows[i])) continue;
                list.Add(Convert.ToString(g.Rows[i].Cells[1].Value, CultureInfo.InvariantCulture));
            }
            return string.Join(",", list.ToArray());
        }

        /// <summary>把表格重置成一行数据（方便按长度拆分的用例）。</summary>
        static void ResetOneRow(PatternGrid g, MethodInfo re, object form, string len, string sv)
        {
            g.Rows.Clear();
            g.Rows.Add("", len, sv);
            g.CurrentCell = g.Rows[0].Cells[1];
            re.Invoke(form, null);
        }

        /// <summary>第一条手动行的行号。</summary>
        static int FirstManual(PatternGrid g)
        {
            for (int i = 0; i < g.Rows.Count; i++)
                if (!PatternGrid.IsAuto(g.Rows[i])) return i;
            return -1;
        }
        /// <summary>一级平滑结果的通用校验：4 位小数、落在 [0.01,10]、加权和严格不变。</summary>
        static bool SmoothOk(double[] L, double[] x, double K, out string why)
        {
            why = "";
            if (x == null) { why = "null"; return false; }
            for (int i = 0; i < x.Length; i++)
            {
                if (x[i] < 0.01 - 1e-12 || x[i] > 10 + 1e-12)
                {
                    why = "越界 " + x[i].ToString("R");
                    return false;
                }
                double u = x[i] * 1e4;
                if (Math.Abs(u - Math.Round(u)) > 1e-6)
                {
                    why = "不是 4 位小数 " + x[i].ToString("R");
                    return false;
                }
            }
            double s = 0;
            for (int i = 0; i < L.Length; i++) s += L[i] * x[i];
            if (Math.Abs(s - K) > 1e-9)
            {
                why = "加权和 " + s.ToString("R") + " != " + K.ToString("R");
                return false;
            }
            return true;
        }

        /// <summary>把一组数打成 "a,b,c" 便于断言输出。</summary>
        static string DumpVals(double[] v)
        {
            string s = "";
            for (int i = 0; i < v.Length; i++) s += (i > 0 ? "," : "") + v[i].ToString("0.####");
            return s;
        }
        /// <summary>二级平滑结果校验：4 位小数、落在 [0.01,10]、可改行的加权和不变。</summary>
        static bool SmoothOkSub(double[] L, double[] x, bool[] free, double K, out string why)
        {
            why = "";
            if (x == null) { why = "null"; return false; }
            double s = 0;
            for (int i = 0; i < x.Length; i++)
            {
                double u = x[i] * 1e4;
                if (Math.Abs(u - Math.Round(u)) > 1e-6) { why = "not 4dp " + x[i].ToString("R"); return false; }
                if (x[i] < 0.01 - 1e-12 || x[i] > 10 + 1e-12) { why = "out of range " + x[i].ToString("R"); return false; }
                if (free[i]) s += L[i] * x[i];
            }
            if (Math.Abs(s - K) > 1e-6) { why = "sum " + s.ToString("R") + " != " + K.ToString("R"); return false; }
            return true;
        }

        /// <summary>单元格文本是不是最多 4 位小数。</summary>
        static bool IsFourDp(object value)
        {
            string s = Convert.ToString(value, CultureInfo.InvariantCulture);
            int dot = s.IndexOf('.');
            return dot < 0 || s.Length - dot - 1 <= 4;
        }
        /// <summary>右键菜单里有没有这一项。</summary>
        static bool HasMenuItem(ContextMenuStrip menu, string text)
        {
            if (menu == null) return false;
            foreach (ToolStripItem it in menu.Items) if (it.Text == text) return true;
            return false;
        }
        /// <summary>某个数据表结果行的简要文本，便于断言。</summary>
        static string DumpRowsOf(Result r)
        {
            List<string> list = new List<string>();
            foreach (PatternRow q in r.Rows) list.Add((q.Kind == RowKind.Auto ? "A" : "M") + q.Sv.ToString("0.###", CultureInfo.InvariantCulture));
            return string.Join(";", list.ToArray());
        }

        /// <summary>表格里有没有某一列等于某个值的行。</summary>
        static bool HasCell(PatternGrid g, int col, string val)
        {
            for (int i = 0; i < g.Rows.Count; i++)
                if (Convert.ToString(g.Rows[i].Cells[col].Value, CultureInfo.InvariantCulture) == val) return true;
            return false;
        }
        /// <summary>把数据表内容导成 "长度|SV;长度|SV"（按表格顺序），便于断言。</summary>
        static string DumpRows(PatternGrid g)
        {
            List<string> list = new List<string>();
            for (int i = 0; i < g.Rows.Count; i++)
            {
                if (g.Rows[i].IsNewRow) continue;
                list.Add(Convert.ToString(g.Rows[i].Cells[1].Value, CultureInfo.InvariantCulture) + "|" +
                         Convert.ToString(g.Rows[i].Cells[2].Value, CultureInfo.InvariantCulture));
            }
            return string.Join(";", list.ToArray());
        }
        /// <summary>递归收集某个容器里的所有 Button。</summary>
        static List<Button> Buttons(Control root)
        {
            List<Button> list = new List<Button>();
            foreach (Control c in root.Controls)
            {
                Button b = c as Button;
                if (b != null) list.Add(b);
                list.AddRange(Buttons(c));
            }
            return list;
        }
        /// <summary>单列里目标颜色的最大像素数（用来判断有没有“竖着的橙色线”）。</summary>
        static int MaxColumnCount(Bitmap bmp, Color want, int tol)
        {
            return MaxColumnCount(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height), want, tol);
        }

        /// <summary>只看指定区域（比如绘图区）里，单列目标颜色的最大像素数。</summary>
        static int MaxColumnCount(Bitmap bmp, Rectangle area, Color want, int tol)
        {
            int best = 0;
            int x0 = Math.Max(0, area.Left), x1 = Math.Min(bmp.Width - 1, area.Right - 1);
            int y0 = Math.Max(0, area.Top), y1 = Math.Min(bmp.Height - 1, area.Bottom - 1);
            for (int x = x0; x <= x1; x++)
            {
                int n = 0;
                for (int y = y0; y <= y1; y++)
                {
                    Color p = bmp.GetPixel(x, y);
                    if (Math.Abs(p.R - want.R) <= tol &&
                        Math.Abs(p.G - want.G) <= tol &&
                        Math.Abs(p.B - want.B) <= tol) n++;
                }
                if (n > best) best = n;
            }
            return best;
        }
        static int CountColor(Bitmap bmp, Color want, int tol)
        {
            return CountColorIn(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height), want, tol);
        }

        static int CountColorIn(Bitmap bmp, Rectangle rect, Color want, int tol)
        {
            int n = 0;
            int x0 = Math.Max(0, rect.Left), x1 = Math.Min(bmp.Width, rect.Right);
            int y0 = Math.Max(0, rect.Top), y1 = Math.Min(bmp.Height, rect.Bottom);
            for (int x = x0; x < x1; x++)
                for (int y = y0; y < y1; y++)
                {
                    Color p = bmp.GetPixel(x, y);
                    if (Math.Abs(p.R - want.R) <= tol &&
                        Math.Abs(p.G - want.G) <= tol &&
                        Math.Abs(p.B - want.B) <= tol) n++;
                }
            return n;
        }

        static Config Cfg()
        {
            Config c = new Config();
            c.BaseSpeed = 1.0;
            c.Effects = 0;
            c.Meter = 4;
            c.Offset = 0;
            c.Hide = 0;
            return c;
        }
    }

    /// <summary>测试用规则：一条源数据拆成两行（验证“一对多”的框架）。</summary>
    class TwoRowTestRule : MapRule
    {
        public TwoRowTestRule() : base("test2", "测试：拆两行") { }

        public override List<double[]> Apply(double len, double sv, string prm, out bool fallback)
        {
            fallback = false;
            List<double[]> list = new List<double[]>();
            list.Add(new double[] { len / 2, sv });
            list.Add(new double[] { len / 2, sv * 2 });
            return list;
        }
    }
}
