using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

// ======================================================================
// Stutter Pro 2.0 —— MainForm 区域 partial：重算 / 映射派生 / 行数据辅助
//
// 本文件是 partial class MainForm 的“重算与映射”区域：
//   · 行数据辅助：SplitRows / SetAutoRowTo / CopyRows / PasteRows / ParseRowsText、
//     溢出标红（MarkDroppedRows / MarkSvColumn）、统计文本（LayoutStats）
//   · 参数：ReadConfig；按表换算 Config（CopyConfig / ConfigFor / GenerateTable）
//   · Recompute：读参数/表格 → SvEngine.Generate → 写回自动行/第二补齐行、刷新统计与两张折线图
//   · RecomputeMapping：映射表逐行从源表派生输出 → 组装 Result（<1 延长、>1 截断，不自动补齐）
//   · 映射解析辅助：ResolveMappingRows / MappingOutputRows / DisplayRowsOf / BuildMappingResult
//
// MainForm 是 partial class：其余区域见 MainForm.Project.cs / MainForm.Ui.cs / MainForm.Table.cs，
// 模块地图与关键约定见 Program.cs 顶部注释（本文件不再重复整张表）。
// ======================================================================

namespace StutterPro
{
    partial class MainForm
    {
        /// <summary>单行平均拆成 parts 行（内部/测试用）。</summary>
        void SplitRowInto(int row, int parts)
        {
            List<int> one = new List<int>();
            one.Add(row);
            SplitRows(one, parts);
        }

        /// <summary>
        /// 把若干行各自平均拆成 parts 行：长度各一份、SV 相同。
        /// 长度是 6 位小数，除不尽时余数给最后一份，保证拆完各段之和严格等于原来那一行。
        /// 从下往上处理，前面还没拆的行号不会被打乱。
        /// </summary>
        void SplitRows(List<int> rows, int parts)
        {
            if (parts < 2 || parts > SplitCountForm.MaxParts) return;
            if (!CanSplitRows(rows)) return;
            if (!CanAddRows(rows.Count * (parts - 1))) return;     // MaxRows 行上限

            PushUndo();

            _busy = true;
            try
            {
                for (int k = rows.Count - 1; k >= 0; k--)
                {
                    int row = rows[k];
                    DataGridViewRow r = _grid.Rows[row];
                    double len;
                    TryNum(Convert.ToString(r.Cells[1].Value, CultureInfo.InvariantCulture), out len);
                    string svText = Convert.ToString(r.Cells[2].Value, CultureInfo.InvariantCulture);

                    double part = SvEngine.QLen(len / parts);
                    if (part * (parts - 1) > len) part = Math.Floor(len / parts * 1e6) / 1e6;
                    double last = SvEngine.QLen(len - part * (parts - 1));
                    if (last < 0) last = 0;

                    r.Cells[1].Value = SvEngine.NumLen(part);
                    int at = row + 1;
                    for (int i = 1; i < parts; i++)
                    {
                        double v = (i == parts - 1) ? last : part;
                        _grid.Rows.Insert(at + i - 1, "", SvEngine.NumLen(v), svText, "", "");
                    }
                    // 自动行在插入点之后：物理行号跟着下移
                    if (_autoRowIndex >= 0 && at <= _autoRowIndex) _autoRowIndex += parts - 1;
                }
            }
            finally { _busy = false; }

            _grid.ClearSelection();
            int back = Math.Min(rows[0] + 1, _grid.Rows.Count - 1);
            _grid.CurrentCell = _grid.Rows[back].Cells[1];
            Current.Dirty = true;
            Recompute();

            _status.ForeColor = Ui.Subtle;
            if (rows.Count == 1)
                _status.Text = parts == 2
                    ? L.T("已拆分为两行", "Split into two rows.")
                    : string.Format(L.T("已平均拆分为 {0} 行", "Split evenly into {0} rows."), parts);
            else
                _status.Text = string.Format(L.T("已把 {0} 行各拆成 {1} 行", "Split each of {0} rows into {1} rows."), rows.Count, parts);
        }

        /// <summary>
        /// 交换“自动补齐”的身份：原来的自动行就地变成普通行（数值原样保留），
        /// 所选的那一行变成新的自动补齐行（它的旧数值被引擎算出来的补齐值替换）。
        /// 行数、行序都不变，变的只是哪一行是“自动”的。
        /// </summary>
        void SetAutoRowTo(int row)
        {
            if (!CanSetAutoRow(row)) return;
            int a = _grid.AutoIndex();
            if (a < 0 || a == row) return;

            PushUndo();

            _busy = true;
            try
            {
                // 1) 旧自动行 → 普通行：摘掉标记/只读/橙色，格子里的数字不动
                DataGridViewRow oldAuto = _grid.Rows[a];
                oldAuto.Tag = null;
                oldAuto.DefaultCellStyle.BackColor = Color.Empty;
                oldAuto.DefaultCellStyle.ForeColor = Color.Empty;
                oldAuto.DefaultCellStyle.SelectionBackColor = Color.Empty;
                oldAuto.DefaultCellStyle.SelectionForeColor = Color.Empty;
                for (int c = 0; c < oldAuto.Cells.Count; c++)
                    if (c != PatternGrid.OrdColumn) oldAuto.Cells[c].ReadOnly = false;

                // 2) 所选行 → 自动行：旧数值清掉，等 Recompute 填新的补齐值
                DataGridViewRow target = _grid.Rows[row];
                target.Tag = PatternGrid.AutoTag;
                PatternGrid.ApplyAutoStyle(target);
                target.Cells[1].Value = "";
                target.Cells[2].Value = "";
                for (int c = 0; c < target.Cells.Count; c++)
                {
                    // 这一行刚才还是普通行，格子上带着“白底”的单元格样式；不清掉的话
                    // 会盖住自动行的橙色底（选中/未选中都显得像普通行）
                    target.Cells[c].Style.BackColor = Color.Empty;
                    // 行序列永不参与输入（列上已经 ReadOnly，这里别再把它改回可编辑）
                    if (c != PatternGrid.OrdColumn) target.Cells[c].ReadOnly = false;
                }
            }
            finally { _busy = false; }

            _autoRowIndex = row;
            Current.Current.Current.LastAutoSv = 0;
            Current.Dirty = true;
            Recompute();
            if (!_keepAvg.Checked || _grid.SecondIndex() >= 0)
            {
                // 新自动格按新数据求出初值，旧给定值随原自动格转成了手动数据。
                RememberAutoSv(_grid.AutoIndex());
                Recompute();
            }

            _status.ForeColor = Ui.Subtle;
            _status.Text = string.Format(L.T("第 {0} 行已设为自动补齐行（原自动行转为普通行）",
                    "Row {0} is now the auto-fill row. The previous auto-fill row is a regular row."), row + 1);
        }

        /// <summary>复制选中的行（按行序）。自动行复制的是当前显示出来的数值，不是公式。</summary>
        void CopyRows()
        {
            List<int> rows = _grid.SelectedRowIndices();
            if (rows.Count == 0 && _grid.CurrentCell != null) rows.Add(_grid.CurrentCell.RowIndex);
            if (rows.Count == 0) return;

            StringBuilder sb = new StringBuilder();
            foreach (int r in rows)
            {
                if (r < 0 || r >= _grid.Rows.Count) continue;
                DataGridViewRow row = _grid.Rows[r];
                if (sb.Length > 0) sb.AppendLine();
                sb.Append(Convert.ToString(row.Cells[1].Value, CultureInfo.InvariantCulture))
                  .Append('|')
                  .Append(Convert.ToString(row.Cells[2].Value, CultureInfo.InvariantCulture));
            }

            if (ClipFormats.Set(ClipFormats.DataRow, sb.ToString(), sb.ToString()))
            {
                _status.ForeColor = Ui.Subtle;
                _status.Text = string.Format(L.T("已复制 {0} 行", "Copied {0} rows."), rows.Count);
            }
            else
            {
                _status.ForeColor = Ui.Warn;
                _status.Text = L.T("复制失败：剪贴板被别的程序占用，请重试", "The clipboard is in use by another app. Try copying again.");
            }
        }

        /// <summary>把剪贴板里的行插到当前格所在行的下面；多行按顺序插入。</summary>
        void PasteRows()
        {
            string text = GetClipboardText();
            if (text == null)
            {
                _status.ForeColor = Ui.Warn;
                _status.Text = L.T("读取剪贴板失败：被别的程序占用，请重试", "The clipboard is in use by another app. Try pasting again.");
                return;
            }

            List<string[]> rows = ParseRowsText(text);
            if (rows.Count == 0)
            {
                _status.ForeColor = Ui.Warn;
                _status.Text = L.T("剪贴板里没有可粘贴的行", "The clipboard contains no rows to paste.");
                return;
            }

            if (!CanAddRows(rows.Count)) return;      // MaxRows 行上限

            PushUndo();

            int at = _grid.CurrentCell != null ? _grid.CurrentCell.RowIndex : _grid.Rows.Count - 1;
            if (at < 0) at = _grid.Rows.Count - 1;
            int insertAt = Math.Max(0, Math.Min(_grid.Rows.Count, at + 1));

            _busy = true;
            try
            {
                for (int i = 0; i < rows.Count; i++)
                    _grid.Rows.Insert(insertAt + i, "", rows[i][0], rows[i][1]);
                // 自动行在插入位置之后 → 物理行号跟着下移
                if (_autoRowIndex >= 0 && insertAt <= _autoRowIndex) _autoRowIndex += rows.Count;
            }
            finally { _busy = false; }

            int last = Math.Min(_grid.Rows.Count - 1, insertAt + rows.Count - 1);
            if (last >= 0) _grid.CurrentCell = _grid.Rows[last].Cells[1];
            Recompute();
            _status.ForeColor = Ui.Subtle;
            _status.Text = string.Format(L.T("已粘贴 {0} 行", "Pasted {0} rows."), rows.Count);
        }

        /// <summary>每行 "长度|SV"（也接受 Excel 的制表符分隔）。</summary>
        static List<string[]> ParseRowsText(string text)
        {
            List<string[]> list = new List<string[]>();
            string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;
                int bar = line.IndexOf('|');
                int tab = line.IndexOf('\t');
                int sep = bar >= 0 ? bar : tab;
                string len, sv;
                if (sep >= 0)
                {
                    len = line.Substring(0, sep).Trim();
                    sv = line.Substring(sep + 1).Trim();
                }
                else
                {
                    len = line;
                    sv = "";
                }
                list.Add(new string[] { len, sv });
            }
            return list;
        }

        /// <summary>长度溢出被丢弃的行整行标红；返回行对象（插自动行后按对象比对）。</summary>
        List<DataGridViewRow> MarkDroppedRows(Result res, List<int> rowForOrder)
        {
            List<DataGridViewRow> list = new List<DataGridViewRow>();
            foreach (int order in res.DroppedOrders)
            {
                if (order < 1 || order > rowForOrder.Count) continue;
                int r = rowForOrder[order - 1];
                if (r < 0 || r >= _grid.Rows.Count) continue;
                DataGridViewRow row = _grid.Rows[r];
                list.Add(row);
                for (int c = 0; c < row.Cells.Count; c++) row.Cells[c].Style.BackColor = OverflowRowBack;
            }
            return list;
        }

        /// <summary>
        /// 自动补齐的 SV 解出界时 SV 整列标红（跳过被丢弃的行）。
        /// 自动行不在手动行的重置循环里，所以先把它的旧标红清掉再按需重新上色。
        /// </summary>
        void MarkSvColumn(Result res, List<DataGridViewRow> droppedRows)
        {
            for (int i = 0; i < _grid.Rows.Count; i++)
            {
                DataGridViewRow row = _grid.Rows[i];
                if (row.IsNewRow || !PatternGrid.IsAuto(row)) continue;
                row.Cells[2].Style.BackColor = Color.Empty;   // 回到自动行的橙色底
            }

            if (!res.AutoSvClamped) return;
            for (int i = 0; i < _grid.Rows.Count; i++)
            {
                DataGridViewRow row = _grid.Rows[i];
                if (row.IsNewRow) continue;
                if (droppedRows.Contains(row)) continue;
                row.Cells[2].Style.BackColor = OverflowColBack;
            }
        }

        void CopyOutput()
        {
            if (_output.Text.Length == 0) return;
            try
            {
                _output.SelectAll();          // 名副其实的“全选复制”
                Clipboard.SetText(_output.Text);
                _status.ForeColor = Ui.Good;
                _status.Text = string.Format(L.T("已复制 {0} 行到剪贴板", "Copied {0} rows to the clipboard."), _result.Points.Count);
            }
            catch (Exception ex)
            {
                _status.ForeColor = Ui.Warn;
                _status.Text = string.Format(L.T("复制失败：{0}", "Could not copy: {0}"), ex.Message);
            }
            RestoreStatusForView();   // Ctrl+Enter 在谱面视图下也能触发：别把图案复制提示盖在谱面状态栏（T5 P2-1）
        }

        void ImportFile(string path)
        {
            using (OsuImportForm f = new OsuImportForm(path))
            {
                if (f.ShowDialog(this) == DialogResult.OK && f.NotesResult != null)
                {
                    _notes.Text = f.NotesResult;
                    Recompute();
                }
            }
        }

        static bool TryNum(string s, out double d)
        {
            d = 0;
            if (s == null) return true;
            s = s.Trim();
            if (s.Length == 0) return true;
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return true;
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.CurrentCulture, out d)) return true;
            return false;
        }

        static void Mark(Control c, bool ok)
        {
            c.BackColor = ok ? Ui.FieldBg : Ui.ErrorCellBg;
        }

        static bool TryInt(string s, out int v)
        {
            v = 0;
            if (s == null) return true;
            s = s.Trim();
            if (s.Length == 0) return true;
            return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v);
        }

        bool ReadConfig(out Config cfg)
        {
            cfg = new Config();
            cfg.PreserveLengthPrecision = Current.Current.Current.PreserveLengthPrecision;
            bool ok = true;

            double v;
            if (!TryGetBase(out v)) { Mark(_base, false); ok = false; }
            else { Mark(_base, true); cfg.BaseSpeed = v; }

            if (!TryGetOffset(out v)) { Mark(_offset, false); ok = false; }
            else { Mark(_offset, true); cfg.Offset = v; }

            int iv;
            cfg.Effects = _kiai.Checked ? 1 : 0;

            if (!int.TryParse(_meter.Text.Trim(), out iv) || iv < 1) { Mark(_meter, false); ok = false; }
            else { Mark(_meter, true); cfg.Meter = iv; }

            if (!int.TryParse(_hide.Text.Trim(), out iv) || iv < 0) { Mark(_hide, false); ok = false; }
            else { Mark(_hide, true); cfg.Hide = iv; }

            return ok;
        }

        /// <summary>统计行按文字宽度重排（Σ长度 那段溢出时会变长，后面两段跟着右移）。</summary>
        void LayoutStats()
        {
            int x = Ui.S(12);
            x = PlaceStat(_statsLenPrefix, x, Ui.S(10)) + Ui.S(2);
            x = PlaceStat(_statsLenUsed, x, Ui.S(10)) + Ui.S(3);
            x = PlaceStat(_statsLenRest, x, 0);
            x += Ui.S(18);
            x = PlaceStat(_statsSv, x, Ui.S(120));
            x += Ui.S(18);
            PlaceStat(_statsAvg, x, Ui.S(80));
        }

        int PlaceStat(Label l, int x, int minW)
        {
            // NoPadding：默认 MeasureText 会多算一圈内边距，拼起来数字前会多出好大一个缝
            int w = Math.Max(minW, TextRenderer.MeasureText(l.Text, Ui.SmallFont,
                        new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding).Width + 1);
            l.Left = x;
            l.Width = w;
            return x + w;
        }

        /// <summary>复制传入的 Config，再用某张表自己的基本参数覆盖（其余字段原样保留）。</summary>
        static Config CopyConfig(Config c)
        {
            Config n = new Config();
            n.BaseSpeed = c.BaseSpeed;
            n.Effects = c.Effects;
            n.Meter = c.Meter;
            n.Offset = c.Offset;
            n.Hide = c.Hide;
            n.AutoSlot = c.AutoSlot;
            n.KeepAverage = c.KeepAverage;
            n.AutoSv = c.AutoSv;
            n.PreserveLengthPrecision = c.PreserveLengthPrecision;
            return n;
        }

        /// <summary>不依赖界面，按某张表存着的行构建图案（跳过空/非法行；第二补齐行也当普通行，长度由引擎再解）。</summary>
        static List<PatternRow> TablePattern(PatternTable t)
        {
            List<PatternRow> pattern = new List<PatternRow>();
            if (t == null) return pattern;
            foreach (TableRow tr in t.Rows)
            {
                NormalRow r = tr as NormalRow;
                if (r == null) continue;
                double len, sv;
                if (!double.TryParse(r.Length, NumberStyles.Float, CultureInfo.InvariantCulture, out len)) continue;
                if (!double.TryParse(r.Sv, NumberStyles.Float, CultureInfo.InvariantCulture, out sv)) continue;
                if (len <= 0 && sv <= 0) continue;
                pattern.Add(new PatternRow(len, sv, pattern.Count + 1));
            }
            return pattern;
        }

        /// <summary>第二补齐行在图案里的段号（按数据表存着的行算）；没有则 0。</summary>
        static int SecondOrderForTable(PatternTable t)
        {
            if (t == null || !t.KeepAvg) return 0;
            int n = 0;
            foreach (TableRow tr in t.Rows)
            {
                NormalRow r = tr as NormalRow;
                if (r == null) continue;
                double len, sv;
                if (!double.TryParse(r.Length, NumberStyles.Float, CultureInfo.InvariantCulture, out len)) continue;
                if (!double.TryParse(r.Sv, NumberStyles.Float, CultureInfo.InvariantCulture, out sv)) continue;
                if (len <= 0 && sv <= 0) continue;
                n++;
                if (r.Second) return n;
            }
            return 0;
        }

        /// <summary>自动补齐段是“第几段”（按数据表存着的行和 AutoPos 算）。</summary>
        static int SlotForTable(PatternTable t)
        {
            if (t == null) return 1;
            int phys = t.AutoPos < 0 ? t.Rows.Count : t.AutoPos;
            int seg = 0;
            for (int i = 0; i < phys && i < t.Rows.Count; i++)
            {
                NormalRow r = t.Rows[i] as NormalRow;
                if (r == null) continue;
                double len, sv;
                if (!double.TryParse(r.Length, NumberStyles.Float, CultureInfo.InvariantCulture, out len)) continue;
                if (!double.TryParse(r.Sv, NumberStyles.Float, CultureInfo.InvariantCulture, out sv)) continue;
                if (len <= 0 && sv <= 0) continue;
                seg++;
            }
            return seg + 1;
        }

        /// <summary>
        /// 主刷新入口：读参数 / 表格 → 生成当前数据表的结果（普通表走 SvEngine.Generate，
        /// 映射表走 RecomputeMapping）→ 算主数据表输出 → 写回自动行 / 第二补齐行、上色、
        /// 刷新统计和两张折线图。拖动排序进行中直接返回，避免用空槽计算。
        /// </summary>
        void Recompute()
        {
            // 窗体/控件已经释放（例如测试里 Dispose 后的定时器回声）：控件树不可再用，直接放弃
            if (IsDisposed || Disposing) return;
            // 正在拖动时表格里是空槽，别拿它去算
            if (_grid != null && _grid.IsDragging) return;

            Config cfg;
            if (!ReadConfig(out cfg))
            {
                _status.ForeColor = Ui.Warn;
                _status.Text = L.T("参数格式不对（红色输入框）", "Check the highlighted fields for invalid values.");
                RestoreStatusForView();   // 谱面视图下保持谱面预览文案（T5 P2-1）
                return;
            }
            _cfg = cfg;

            // 当前是映射表：走另一条刷新路径（结果由 BuildMappingResult 组装，不走 SvEngine 的补齐）
            Sheet sheet = Current.Current;
            PatternTable table = sheet.Current;
            if (table.Kind == TableKind.Mapping)
            {
                RecomputeMapping(cfg);
                RefreshSplitMappingSourceAfterEdit();
                RestoreStatusForView();
                return;
            }

            _grid.BaseSpeed = cfg.BaseSpeed;
            cfg.KeepAverage = _keepAvg.Checked;

            // ---- 数据表（表格从上到下就是时间顺序）--------------------------
            int secIdx = cfg.KeepAverage ? _grid.SecondIndex() : -1;
            int secOrder = 0;                          // 它在图案里的段号
            List<PatternRow> pattern = new List<PatternRow>();
            List<int> rowForOrder = new List<int>();   // 第 n 段 → 表格物理行号
            for (int i = 0; i < _grid.Rows.Count; i++)
            {
                DataGridViewRow row = _grid.Rows[i];
                if (row.IsNewRow) continue;
                if (PatternGrid.IsAuto(row)) continue;

                string sl = Convert.ToString(row.Cells[1].Value, CultureInfo.InvariantCulture);
                string ss = Convert.ToString(row.Cells[2].Value, CultureInfo.InvariantCulture);
                double len, sv;
                bool okL = TryNum(sl, out len);
                bool okS = TryNum(ss, out sv);
                bool blankL = sl == null || sl.Trim().Length == 0;
                bool blankS = ss == null || ss.Trim().Length == 0;

                // 先把上一轮的溢出标红清掉（0/3/4 列），再按“非法输入”重新上色
                row.Cells[0].Style.BackColor = Color.Empty;
                row.Cells[3].Style.BackColor = Color.Empty;
                row.Cells[4].Style.BackColor = Color.Empty;
                if (i == secIdx)
                {
                    // 只有正在求解的第二补齐格使用自动行底色和只读长度。
                    row.Cells[1].Style.BackColor = AutoBackColor;
                    row.Cells[1].ReadOnly = true;
                    row.Cells[2].Style.BackColor = (okS || blankS) ? Ui.FieldBg : Ui.ErrorCellBg;
                    row.Cells[2].ReadOnly = false;
                }
                else
                {
                    row.Cells[1].Style.BackColor = (okL || blankL) ? Ui.FieldBg : Ui.ErrorCellBg;
                    row.Cells[1].ReadOnly = false;
                    row.Cells[2].Style.BackColor = (okS || blankS) ? Ui.FieldBg : Ui.ErrorCellBg;
                    row.Cells[2].ReadOnly = false;
                }

                // 普通表统一显示 6 位小数。逆向表保留取样精度，正在编辑的格子不重写。
                if (okL && !blankL && !row.Cells[1].IsInEditMode)
                {
                    string wantLen = PatternLengthText(len, cfg.PreserveLengthPrecision);
                    if (wantLen != sl)
                    {
                        _busy = true;
                        try { row.Cells[1].Value = wantLen; }
                        finally { _busy = false; }
                    }
                }

                if (!okL || !okS) continue;            // 有空值/非法 → 整行跳过
                if (len <= 0 && sv <= 0) continue;
                pattern.Add(new PatternRow(len, sv, pattern.Count + 1));
                rowForOrder.Add(i);
                if (i == secIdx) secOrder = pattern.Count;
            }

            // _autoRowIndex 是“自动行在表格里的物理行号”；引擎要的是“第几段”，
            // 两者在有空白行时不是一回事，所以分开算。
            int physSlot = _autoRowIndex;
            if (physSlot < 0) physSlot = _grid.Rows.Count;      // 默认放最后
            if (physSlot > _grid.Rows.Count) physSlot = _grid.Rows.Count;

            // 数“插入位置前面有几段手动行”。注意此刻旧自动行可能还在 physSlot 前面，
            // 它在 SyncAutoRow 里会被摘掉，所以循环要多走一行才能对齐插入点之后的段号。
            int autoNow = _grid.AutoIndex();
            int stop = physSlot + (autoNow >= 0 && autoNow < physSlot ? 1 : 0);
            int segSlot = 0;
            for (int i = 0; i < stop && i < _grid.Rows.Count; i++)
            {
                DataGridViewRow r = _grid.Rows[i];
                if (r.IsNewRow || PatternGrid.IsAuto(r)) continue;
                if (PatternGrid.IsBlankCell(r, 1) || PatternGrid.IsBlankCell(r, 2)) continue;
                segSlot++;
            }
            cfg.AutoSlot = segSlot + 1;

            // ---- 生成：当前数据表（表格里显示的那个）-----------------------
            cfg.SecondOrder = secOrder;
            if (!cfg.KeepAverage || secIdx >= 0)
                cfg.AutoSv = table.LastAutoSv;

            Result curRes = SvEngine.Generate(pattern, _notes.Text, cfg);
            Result mainRes = curRes;
            Config mainCfg = cfg;

            if (sheet.Tables.Count > 0 && sheet.Tables[0].Kind == TableKind.Mapping)
            {
                // 主表是映射表：按它的输出行生成（截断/延长规则同映射表自身）
                Dictionary<PatternTable, List<string[]>> mcache = new Dictionary<PatternTable, List<string[]>>();
                HashSet<PatternTable> mvisit = new HashSet<PatternTable>();
                Config mapCfg = ConfigFor(sheet.Tables[0], cfg);
                mainRes = MappingResultOf(sheet.Tables[0], mapCfg, mcache, mvisit);
                mainCfg = mapCfg;
            }
            else if (sheet.ActiveTable != 0 && sheet.Tables.Count > 0)
            {
                // 输出只认主数据表：它没显示在表格里时，用存着的行单独算一遍
                mainRes = GenerateTable(sheet.Tables[0], cfg, out mainCfg);
            }
            _result = mainRes;
            _cycleRes = curRes;
            _cfg = cfg;

            // 先标“长度溢出”的行（此时行号还是旧的），再插自动行——插行不会丢样式；
            // 反过来先插自动行的话，被丢弃行的物理行号就整体错位了。
            List<DataGridViewRow> droppedRows = MarkDroppedRows(curRes, rowForOrder);
            _droppedRowsMarked = droppedRows;
            SyncAutoRow(curRes, physSlot, cfg.AutoSv);
            MarkSvColumn(curRes, droppedRows);
            ApplySecondAutoVisual(curRes);
            RefreshTimes();                     // 自动行/第二补齐行的长度都定下来之后再算时间列

            List<string> lines = SvEngine.ToTimingPoints(mainRes, mainCfg);
            string joined = mainRes == null ? "" : string.Join("\r\n", lines.ToArray());
            if (_output.Text != joined) _output.Text = joined;

            _canvas.SetData(mainRes, mainCfg);
            _cycle.SetData(curRes, cfg);

            // 单周期图：普通表才能直接选中/拖动横线改 SV。
            // _chartRows 以刚生成的 curRes.Rows 为准，每次重算都重建（插/删自动行会变）。
            SyncChartSelection(curRes, sheet.Current.Kind == TableKind.Normal);

            // ---- 统计（当前数据表）---------------------------------------
            // Σ长度(手动)：有溢出时显示“参与量 + 溢出量 = 总和”，只有参与量那个数字不标红，
            // 前缀和“+ 溢出 = 总和”都标红（用户要求）。
            double usedLen = curRes.SumLength;
            double allLen = curRes.SumLengthAll;
            bool overLen = curRes.DroppedOrders.Count > 0 && allLen - usedLen > 1e-9;

            _statsLenPrefix.Text = L.T("Σ长度(手动) =", "Σ manual lengths =");
            _statsLenPrefix.ForeColor = overLen ? Ui.Warn : Ui.Subtle;
            _statsLenUsed.Text = Fmt(usedLen);
            _statsLenUsed.ForeColor = Ui.Subtle;                  // 参与输出的部分：永远不标红
            _statsLenRest.Text = overLen ? "+ " + Fmt(allLen - usedLen) + " = " + Fmt(allLen) : "";
            _statsLenRest.ForeColor = Ui.Warn;

            _statsSv.Text = L.T("Σ(长度×SV) = ", "Σ(length × SV) = ") + Fmt(curRes.SumLengthSv);
            _statsSv.ForeColor = curRes.AutoSvClamped ? Ui.Warn : Ui.Subtle;
            _statsAvg.Text = L.T("平均 = ", "Average = ") + Fmt(curRes.Average);
            _statsAvg.ForeColor = curRes.AutoSvClamped ? Ui.Warn : Ui.Subtle;
            LayoutStats();

            // 自动补齐/漂移的提示挪到状态栏
            string note = "";
            bool noteWarn = false;
            if (curRes.HasAuto)
            {
                string where = curRes.AutoSlot <= 1 ? L.T("开头", "start")
                             : (curRes.AutoSlot >= curRes.Rows.Count ? L.T("结尾", "end") : L.T("中间", "middle"));
                note = string.Format(L.T("自动补齐：长度 {0} × SV {1}，插在第 {2} 段（{3}）",
                    "Auto-fill: length {0} × SV {1}, inserted as segment {2} ({3})."),
                    Fmt(curRes.AutoLength), Fmt(curRes.AutoSv), curRes.AutoSlot, where);
            }
            else if (curRes.SumLength > 0)
            {
                double drift = curRes.Average - cfg.BaseSpeed;
                if (Math.Abs(drift) > 1e-6)
                {
                    note = string.Format(L.T("数据表已铺满 Σ长度 = {0}，平均 {1} ≠ 基准 {2}（会漂移 {3}）",
                        "Table is full (Σ length = {0}). Average {1} differs from base speed {2} (drift: {3})."),
                        Fmt(curRes.SumLength), Fmt(curRes.Average), Fmt(cfg.BaseSpeed), Fmt(drift));
                    noteWarn = true;
                }
            }

            // ---- 状态栏 --------------------------------------------------
            if (curRes.Warnings.Count > 0)
            {
                _status.ForeColor = Ui.Warn;
                _status.Text = "⚠ " + string.Join("  |  ", curRes.Warnings.ToArray());
            }
            else if (note.Length > 0)
            {
                _status.ForeColor = noteWarn ? Ui.Warn : Ui.Subtle;
                _status.Text = note;
            }
            else if (curRes.Ok)
            {
                _status.ForeColor = Ui.Subtle;
                _status.Text = string.Format(L.T("就绪 · {0} 个 SV 点 · {1} 个区间", "Ready · {0} SV points · {1} intervals"),
                    curRes.Points.Count, curRes.IntervalCount);
            }
            else
            {
                _status.ForeColor = Ui.Subtle;
                _status.Text = L.T("就绪", "Ready");
            }

            // 兜底：读入的项目里如果有循环引用，哪怕当前显示的是普通表也提醒一下
            List<string> mcyc = FindMappingCycles(sheet);
            if (mcyc.Count > 0)
            {
                _status.ForeColor = Ui.Warn;
                _status.Text = string.Format(L.T("检测到循环引用：{0}（相关映射表的输出按空处理）",
                    "Circular reference: {0}. Affected mapping tables have no output."), string.Join(L.T("、", ", "), mcyc.ToArray()));
            }

            // 图表行映射缺失（正常应为 0）：说明表格行与引擎结果不同步，
            // 图上这些行只画不响应，宁可提示也不要静默映射到错误的手动行。
            if (_chartMapMissing > 0)
            {
                _status.ForeColor = Ui.Warn;
                _status.Text = string.Format(L.T("图表行映射不完整（{0} 行没有对应表格行），请检查空白/非法行或自动/第二补齐行",
                    "{0} plot segments have no matching table row. Check for blank or invalid rows and review the auto-fill and second fill settings."),
                    _chartMapMissing);
            }

            // T280：源图案内容/空态/删除变化后，只轻量刷新 bar 的只读 state 快照。
            if (!RefreshSplitMappingSourceAfterEdit() && _beatmapPreview != null && _view == EditorView.Beatmap)
                RefreshPatternBarsOnly();
            // 谱面视图下：上面的图案统计/自动补齐/警告都不该显示在谱面视图的状态栏上（T5 P2-1）
            RestoreStatusForView();
        }

        /// <summary>
        /// 刷新「时间」列：每行显示它上面所有行长度占比之和（第一行固定 0）。
        /// 自动行 / 第二补齐行的长度由引擎解出，所以必须在它们写回表格之后调用。
        /// </summary>
        void RefreshTimes()
        {
            if (_grid == null || _grid.Columns.Count <= PatternGrid.TimeColumn) return;
            double acc = 0;
            bool precise = Current.Current.Current.PreserveLengthPrecision;
            _busy = true;
            try
            {
                for (int i = 0; i < _grid.Rows.Count; i++)
                {
                    DataGridViewRow row = _grid.Rows[i];
                    if (row.IsNewRow) continue;
                    row.Cells[PatternGrid.TimeColumn].Value = PatternLengthText(acc, precise);
                    double len;
                    if (TryNum(Convert.ToString(row.Cells[1].Value, CultureInfo.InvariantCulture), out len) && len > 0)
                        acc = precise ? acc + len : SvEngine.QLen(acc + len);
                }
            }
            finally { _busy = false; }
        }

        /// <summary>
        /// 按存着的行 + 图案参数把某张普通表生成一遍。
        /// 主数据表输出、映射表解析源数据（自动补齐行）都走这里。
        /// </summary>
        Result GenerateTable(PatternTable t, Config cfg, out Config used)
        {
            used = CopyConfig(cfg);
            if (t == null) return null;
            // 基本参数以这张表自己的为准（主表、映射源表都可能不是当前显示的表）
            used.BaseSpeed = t.Base;
            used.Offset = t.Offset;
            used.Effects = t.Effects;
            used.Meter = t.Meter;
            used.Hide = t.Hide;
            used.KeepAverage = t.KeepAvg;
            used.PreserveLengthPrecision = t.PreserveLengthPrecision;
            used.AutoSlot = SlotForTable(t);
            int second = SecondOrderForTable(t);
            used.SecondOrder = second;
            used.AutoSv = second > 0 || !used.KeepAverage ? t.LastAutoSv : 0;
            return SvEngine.Generate(TablePattern(t), _notes.Text, used);
        }

        static Config ConfigFor(PatternTable t, Config cfg)
        {
            Config n = CopyConfig(cfg);
            if (t != null)
            {
                n.BaseSpeed = t.Base;
                n.Offset = t.Offset;
                n.Effects = t.Effects;
                n.Meter = t.Meter;
                n.Hide = t.Hide;
                n.KeepAverage = t.KeepAvg;
                n.PreserveLengthPrecision = t.PreserveLengthPrecision;
            }
            return n;
        }

        /// <summary>
        /// 当前是映射表时的重算：先把界面上的映射行收回表里，递归解析源坐标 / 规则输出并重新铺回表格；
        /// 再把输出行组装成 Result（BuildMappingResult：不自动补齐，<1 延长、>1 截断）给单周期图，
        /// 以及（主数据表就是它时的）输出绿线。主表是普通表时输出仍用 GenerateTable 另算。
        /// </summary>
        void RecomputeMapping(Config cfg)
        {
            Sheet sheet = Current.Current;
            PatternTable curTable = sheet.Current;

            // 界面上的映射行先同步回表里：后面的嵌套解析、主表生成都读它
            curTable.Rows = _mapGrid.CaptureRows();

            Dictionary<PatternTable, List<string[]>> cache = new Dictionary<PatternTable, List<string[]>>();
            HashSet<PatternTable> visiting = new HashSet<PatternTable>();

            ResolveMappingRows(cfg, cache, visiting);
            _mapGrid.Rebuild();

            // 循环引用检测（正常编辑会拒绝，这里兜底读入的项目文件）
            List<string> cycles = FindMappingCycles(sheet);

            // 当前映射表自己的生成结果：单周期图 + （主表时）输出
            List<double[]> curOuts = new List<double[]>();
            List<int> curRows = new List<int>();
            foreach (MapRow m in _mapGrid.Model)
            {
                for (int k = 0; k < m.Outs.Count; k++)
                {
                    curOuts.Add(m.Outs[k]);
                    curRows.Add(m.Start + k);
                }
            }
            bool extended, truncated;
            int truncRow, redFrom;
            Config curTableCfg = ConfigFor(curTable, cfg);
            Result curRes = BuildMappingResult(curOuts, curRows, curTableCfg,
                out extended, out truncated, out truncRow, out redFrom);
            _mapGrid.MarkTruncation(truncated ? truncRow : -1, truncated ? redFrom : -1);

            Result mainRes = null;
            Config mainCfg = cfg;
            if (sheet.Tables.Count > 0)
            {
                PatternTable mainT = sheet.Tables[0];
                if (mainT.Kind == TableKind.Normal)
                    mainRes = GenerateTable(mainT, cfg, out mainCfg);
                else if (mainT == curTable)
                {
                    mainRes = curRes;
                    mainCfg = curTableCfg;
                }
                else
                {
                    Config mainTableCfg = ConfigFor(mainT, cfg);
                    mainRes = MappingResultOf(mainT, mainTableCfg, cache, visiting);
                    mainCfg = mainTableCfg;
                }
            }

            _result = mainRes;
            _cycleRes = curRes;
            _cfg = cfg;

            string joined = mainRes == null ? "" : string.Join("\r\n", SvEngine.ToTimingPoints(mainRes, mainCfg).ToArray());
            if (_output.Text != joined) _output.Text = joined;
            _canvas.SetData(mainRes, mainCfg);
            _cycle.SetData(curRes, curTableCfg);

            // 映射表不参与单周期拖 SV：清空选择并收起批量条
            SyncChartSelection(curRes, false);

            // ---- 统计：派生出来的长度 / 加权和 ----------------------------
            double sumL = 0, sumLS = 0;
            int outRows = 0, mapped = 0, blanks = 0;
            foreach (MapRow m in _mapGrid.Model)
            {
                if (!m.HasData) continue;
                mapped++;
                if (m.Blank) blanks++;
                foreach (double[] o in m.Outs) { sumL += o[0]; sumLS += o[0] * o[1]; outRows++; }
            }
            bool special = extended || truncated;
            Color statColor = special ? Ui.Gold : Ui.Subtle;
            _statsLenPrefix.Text = L.T("Σ长度(映射) =", "Σ mapped lengths =");
            _statsLenPrefix.ForeColor = statColor;
            _statsLenUsed.Text = Fmt(sumL);
            _statsLenUsed.ForeColor = statColor;
            _statsLenRest.Text = "";
            _statsSv.Text = L.T("Σ(长度×SV) = ", "Σ(length × SV) = ") + Fmt(sumLS);
            _statsSv.ForeColor = statColor;
            _statsAvg.Text = string.Format(L.T("输出 = {0} 行", "Output = {0} rows"), outRows);
            _statsAvg.ForeColor = statColor;
            LayoutStats();

            // ---- 状态栏 --------------------------------------------------
            string msg = string.Format(L.T("映射表：{0} 行 → {1} 行输出", "Mapping table: {0} rows → {1} output rows"), mapped, outRows);
            bool warn = blanks > 0;
            if (blanks > 0) msg += string.Format(L.T("（{0} 行源数据为空或找不到，输出为空）",
                " ({0} rows with missing or empty sources produce no output)"), blanks);
            if (cycles.Count > 0)
            {
                warn = true;
                msg = string.Format(L.T("检测到循环引用：{0}（这些表的输出按空处理）",
                    "Circular reference: {0}. These tables have no output"), string.Join(L.T("、", ", "), cycles.ToArray()));
            }
            else if (truncated)
            {
                warn = true;
                msg += L.T("；Σ长度 > 1，按 1 截断（浅黄 = 被截断的行，浅红 = 不参与的行）", ". Total length > 1, capped at 1 (light yellow: truncated rows, light red: excluded rows)");
            }
            else if (extended)
            {
                msg += L.T("；Σ长度 < 1，末段 SV 延长到周期结束（图中橙色）", ". Total length < 1, last SV extends to the end of the cycle (orange)");
            }
            _status.ForeColor = warn ? Ui.Warn : Ui.Subtle;
            _status.Text = msg;
            // 不在这里恢复视图状态栏：Recompute 是唯一调用方，由 Recompute 末尾的
            // RestoreStatusForView 统一兜底（D 的 T12 复核意见②：同一次刷新只写一遍）。
        }

        /// <summary>
        /// 把一个映射表的输出行组装成 Result（用于单周期图 / 输出 / 主表）。
        /// Σ长度 &lt; 1：末尾补一段同 SV 的“延长段”（图中橙色）；&gt; 1：截断到 1，
        /// 记下被截断的视觉行号，供表格标黄/标红。
        /// </summary>
        Result BuildMappingResult(List<double[]> outs, List<int> visualRows, Config cfg,
            out bool extended, out bool truncated, out int truncRow, out int redFrom)
        {
            extended = false;
            truncated = false;
            truncRow = -1;
            redFrom = -1;

            List<double[]> rows = new List<double[]>();
            List<int> rowsVisual = new List<int>();
            for (int i = 0; i < outs.Count; i++)
            {
                double[] o = outs[i];
                if (o == null || o.Length < 2 || o[0] <= 0 || o[1] <= 0) continue;
                rows.Add(o);
                rowsVisual.Add(visualRows != null && i < visualRows.Count ? visualRows[i] : -1);
            }

            const double TOL = 1e-7;
            double sum = 0;
            foreach (double[] o in rows) sum += o[0];

            List<PatternRow> pattern = new List<PatternRow>();
            if (sum > 1 + TOL)
            {
                truncated = true;
                double acc = 0;
                for (int i = 0; i < rows.Count; i++)
                {
                    double len = rows[i][0];
                    if (acc + len > 1 + TOL)
                    {
                        double keep = 1 - acc;
                        if (keep > TOL)
                        {
                            pattern.Add(new PatternRow(SvEngine.QLen(keep), rows[i][1], pattern.Count + 1));
                            truncRow = rowsVisual[i];
                            redFrom = truncRow + 1;
                        }
                        else
                        {
                            truncRow = i > 0 ? rowsVisual[i - 1] : -1;
                            redFrom = rowsVisual[i];
                        }
                        break;
                    }
                    pattern.Add(new PatternRow(SvEngine.QLen(len), rows[i][1], pattern.Count + 1));
                    acc += len;
                }
            }
            else
            {
                for (int i = 0; i < rows.Count; i++)
                    pattern.Add(new PatternRow(SvEngine.QLen(rows[i][0]), rows[i][1], i + 1));
                if (sum < 1 - TOL && rows.Count > 0)
                {
                    // 延长最后一段 SV 到周期结束：补一行同 SV 的“自动段”
                    extended = true;
                    PatternRow tail = new PatternRow(SvEngine.QLen(1 - sum), rows[rows.Count - 1][1],
                                                     pattern.Count + 1);
                    tail.Kind = RowKind.Auto;
                    pattern.Add(tail);
                }
            }

            Config c = CopyConfig(cfg);
            c.AutoSlot = 0;
            c.SecondOrder = 0;
            c.AutoSv = 0;
            c.NoAutoFill = true;
            Result res = SvEngine.Generate(pattern, _notes.Text, c);
            res.SumLengthAll = sum;
            return res;
        }

        /// <summary>把某张映射表（不在界面上也行）解析成输出行，再组装 Result。</summary>
        Result MappingResultOf(PatternTable mapTable, Config cfg,
            Dictionary<PatternTable, List<string[]>> cache, HashSet<PatternTable> visiting)
        {
            List<string[]> disp = MappingOutputRows(mapTable, cfg, cache, visiting);
            List<double[]> outs = new List<double[]>();
            foreach (string[] r in disp)
            {
                double l, s;
                if (NumUtil.TryParse(r[0], out l) && NumUtil.TryParse(r[1], out s) && l > 0 && s > 0)
                    outs.Add(new double[] { l, s });
            }
            bool e, t;
            int tr, rf;
            return BuildMappingResult(outs, null, cfg, out e, out t, out tr, out rf);
        }

        /// <summary>
        /// 把映射表每条逻辑行的源数据解出来（空 → Blank，输出为空，优先于规则）。
        /// 注意：这里遍历的是当前显示在 MappingGrid 里的行（_mapGrid.Model），不看参数；
        /// 调用前必须先把界面上的映射行 CaptureRows 回表。
        /// </summary>
        void ResolveMappingRows(Config cfg,
            Dictionary<PatternTable, List<string[]>> cache, HashSet<PatternTable> visiting)
        {
            Sheet sh = Current.Current;
            foreach (MapRow m in _mapGrid.Model)
            {
                m.Blank = false;
                m.Fallback = false;
                m.SrcLen = "";
                m.SrcSv = "";
                m.Outs = new List<double[]>();
                m.RedOuts = new List<int>();
                if (!m.HasData) continue;

                PatternTable src = FindTable(sh, m.SourceTable);   // 普通表 / 映射表都认
                int ordinal;
                if (src == null || !int.TryParse(m.SourceRow.Trim(), out ordinal) || ordinal < 1)
                {
                    m.Blank = true;
                    continue;
                }

                List<string[]> display = SourceDisplayRows(src, cfg, cache, visiting);
                if (ordinal > display.Count)
                {
                    m.Blank = true;
                    continue;
                }

                string lt = (display[ordinal - 1][0] ?? "").Trim();
                string st = (display[ordinal - 1][1] ?? "").Trim();
                m.SrcLen = lt;
                m.SrcSv = st;

                double len, sv;
                if (!TryReadMappingSource(lt, st, out len, out sv))
                {
                    m.Blank = true;
                    continue;
                }
                bool fb;
                m.Outs = MapRules.ById(m.RuleId).Apply(len, sv, m.Params, out fb);
                m.Fallback = fb;
                // 所有规则的 SV 输出统一保留四位小数（和表格里显示的一致，下游也用它）
                foreach (double[] o in m.Outs)
                    if (o != null && o.Length > 1) o[1] = Math.Round(o[1], 4, MidpointRounding.AwayFromZero);
                // 指数拆分：小于 0.00001 的段单独标红
                if (m.RuleId == ExpRule.Rid)
                    for (int i = 0; i < m.Outs.Count; i++)
                        if (m.Outs[i] != null && m.Outs[i].Length > 0 && m.Outs[i][0] < ExpRule.MinSeg - 1e-12)
                            m.RedOuts.Add(i);
            }
        }

        /// <summary>源数据表的显示行：普通表含自动行；映射表 = 它的输出行（长度 / SV）。</summary>
        List<string[]> SourceDisplayRows(PatternTable t, Config cfg,
            Dictionary<PatternTable, List<string[]>> cache, HashSet<PatternTable> visiting)
        {
            if (t == null) return new List<string[]>();
            if (t.Kind == TableKind.Normal) return DisplayRowsOf(t, cfg);
            return MappingOutputRows(t, cfg, cache, visiting);
        }

        /// <summary>映射表的输出行（长度文本, SV 文本），递归解析且防环。</summary>
        List<string[]> MappingOutputRows(PatternTable t, Config cfg,
            Dictionary<PatternTable, List<string[]>> cache, HashSet<PatternTable> visiting)
        {
            List<string[]> cached;
            if (cache.TryGetValue(t, out cached)) return cached;
            if (visiting.Contains(t)) return new List<string[]>();   // 环：按空处理
            visiting.Add(t);

            Sheet sh = Current.Current;
            List<string[]> rows = new List<string[]>();
            foreach (TableRow tr in t.Rows)
            {
                MappingRow mr = tr as MappingRow;
                if (mr == null) continue;

                PatternTable src = FindTable(sh, mr.SourceTable);
                int ord;
                if (src == null || !int.TryParse(mr.SourceRow.Trim(), out ord) || ord < 1) continue;
                List<string[]> disp = SourceDisplayRows(src, cfg, cache, visiting);
                if (ord > disp.Count) continue;
                double len, sv;
                if (!TryReadMappingSource(disp[ord - 1][0], disp[ord - 1][1], out len, out sv)) continue;
                bool fb;
                List<double[]> outs = MapRules.ById(mr.RuleId).Apply(len, sv, mr.Params, out fb);
                foreach (double[] o in outs)
                    rows.Add(new string[] { SvEngine.NumLen(o[0]), NumText(Math.Round(o[1], 4)) });
            }

            visiting.Remove(t);
            cache[t] = rows;
            return rows;
        }

        static bool TryReadMappingSource(string lengthText, string svText, out double length, out double sv)
        {
            bool hasLength = NumUtil.TryParse(lengthText, out length);
            bool hasSv = NumUtil.TryParse(svText, out sv);
            return hasLength && hasSv && length > 0 && sv > 0 && !double.IsInfinity(length) && !double.IsInfinity(sv);
        }

        /// <summary>
        /// 某张普通表“屏幕上的行”列表（长度文本, SV 文本），含自动补齐行。
        /// 正显示在表格里的那张直接读格子；其它表用存着的行 + 引擎解出的自动行还原。
        /// </summary>
        List<string[]> DisplayRowsOf(PatternTable t, Config cfg)
        {
            List<string[]> list = new List<string[]>();
            if (t == null) return list;

            if (Current.Current.Current == t && t.Kind == TableKind.Normal && _grid.Visible)
            {
                for (int i = 0; i < _grid.Rows.Count; i++)
                {
                    DataGridViewRow r = _grid.Rows[i];
                    if (r.IsNewRow) continue;
                    list.Add(new string[] {
                        Convert.ToString(r.Cells[1].Value, CultureInfo.InvariantCulture),
                        Convert.ToString(r.Cells[2].Value, CultureInfo.InvariantCulture) });
                }
                return list;
            }

            Config used;
            Result res = GenerateTable(t, cfg, out used);
            bool hasAuto = res != null && res.HasAuto;
            int autoAt = hasAuto ? t.AutoPos : -1;
            if (autoAt < 0 && hasAuto) autoAt = t.Rows.Count;
            if (autoAt > t.Rows.Count) autoAt = t.Rows.Count;

            int j = 0;
            int total = t.Rows.Count + (hasAuto ? 1 : 0);
            for (int i = 0; i < total; i++)
            {
                if (i == autoAt && hasAuto)
                {
                    list.Add(new string[] {
                        PatternLengthText(res.AutoLength, used.PreserveLengthPrecision),
                        NumText(Math.Round(res.AutoSv, 4)) });
                    continue;
                }
                if (j < t.Rows.Count)
                {
                    NormalRow row = t.Rows[j++] as NormalRow;
                    if (row == null) continue;   // 映射表不会走到这里；防御一下
                    list.Add(new string[] { row.Length ?? "", row.Sv ?? "" });
                }
            }
            return list;
        }

        /// <summary>把自动补齐段作为一行显示在表格里（橙色）。长度永远自动；SV 由勾选框决定能否编辑。</summary>
        void SyncAutoRow(Result res, int slot, double fixedSv)
        {
            bool editing = _grid.IsCurrentCellInEditMode;
            int a = _grid.AutoIndex();

            if (!res.HasAuto)
            {
                if (a >= 0 && !editing)
                {
                    _busy = true;
                    try { _grid.Rows.RemoveAt(a); }
                    finally { _busy = false; }
                }
                return;
            }

            int want = Math.Max(0, Math.Min(slot, _grid.Rows.Count));
            string length = PatternLengthText(res.AutoLength, Current.Current.Current.PreserveLengthPrecision);
            string sv = NumText(Math.Round(fixedSv > 0 ? fixedSv : res.AutoSv, 4));

            if (a >= 0 && a == want)
            {
                DataGridViewRow keep = _grid.Rows[a];
                _busy = true;
                try
                {
                    keep.Cells[1].Value = length;
                    keep.Cells[2].Value = sv;
                    ApplyAutoReadOnly(keep);
                }
                finally { _busy = false; }
                return;
            }

            if (editing) return;   // 正在编辑单元格时先不动结构

            _busy = true;
            try
            {
                if (a >= 0)
                {
                    _grid.Rows.RemoveAt(a);
                    if (want > _grid.Rows.Count) want = _grid.Rows.Count;
                }

                _grid.Rows.Insert(want);
                DataGridViewRow row = _grid.Rows[want];
                row.Tag = PatternGrid.AutoTag;
                row.Cells[1].Value = length;
                row.Cells[2].Value = sv;
                PatternGrid.ApplyAutoStyle(row);
                ApplyAutoReadOnly(row);
            }
            finally { _busy = false; }
        }

        /// <summary>长度格永远只读；SV 格只在“维持平均速度”时只读。</summary>
        void ApplyAutoReadOnly(DataGridViewRow row)
        {
            row.ReadOnly = false;
            row.Cells[0].ReadOnly = true;
            row.Cells[1].ReadOnly = true;
            row.Cells[2].ReadOnly = _keepAvg.Checked;
        }

        static string PatternLengthText(double value, bool preservePrecision)
        {
            return preservePrecision ? value.ToString("R", CultureInfo.InvariantCulture) : SvEngine.NumLen(value);
        }

        static string Fmt(double v)
        {
            return v.ToString("0.####", CultureInfo.InvariantCulture);
        }

    }
}
