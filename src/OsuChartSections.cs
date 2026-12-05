using System;
using System.Text;

namespace StutterPro
{
    internal static class OsuChartSections
    {
        /// <summary>替换指定段的全部正文，其它段与现有段标题保留原文。</summary>
        internal static bool TryReplace(string currentText, string donorText, string sectionName,
            out string merged, out string error)
        {
            merged = null;
            error = "";
            if (currentText == null || donorText == null || string.IsNullOrWhiteSpace(sectionName))
            { error = L.T("谱面段替换输入为空", "Missing input for beatmap section replacement"); return false; }

            bool found = false, active = false;
            var body = new StringBuilder();
            ForEachLine(donorText, delegate(string content, string ending)
            {
                string section = SectionName(content);
                if (section != null)
                {
                    active = section.Equals(sectionName, StringComparison.OrdinalIgnoreCase);
                    if (active) found = true;
                }
                else if (active)
                    body.Append(content).Append(ending);
            });
            if (!found) { error = L.T("原谱缺少 [", "Missing source beatmap section [") + sectionName + L.T("] 段", "]"); return false; }

            string newline = PreferredNewline(currentText);
            string replacement = body.ToString();
            var output = new StringBuilder(currentText.Length + replacement.Length);
            active = false;
            bool inserted = false;
            ForEachLine(currentText, delegate(string content, string ending)
            {
                string section = SectionName(content);
                if (section != null)
                {
                    if (active) EndLine(output, newline);
                    active = section.Equals(sectionName, StringComparison.OrdinalIgnoreCase);
                    output.Append(content).Append(ending);
                    if (active && !inserted)
                    {
                        if (replacement.Length > 0) EndLine(output, newline);
                        output.Append(replacement);
                        inserted = true;
                    }
                }
                else if (!active)
                    output.Append(content).Append(ending);
            });
            if (!inserted)
            {
                EndLine(output, newline);
                output.Append('[').Append(sectionName).Append(']').Append(newline).Append(replacement);
            }
            merged = output.ToString();
            return true;
        }

        static string SectionName(string content)
        {
            string trimmed = content.Trim();
            return trimmed.Length >= 2 && trimmed[0] == '[' && trimmed[trimmed.Length - 1] == ']'
                ? trimmed.Substring(1, trimmed.Length - 2).Trim() : null;
        }

        static void ForEachLine(string text, Action<string, string> visit)
        {
            for (int start = 0; start < text.Length;)
            {
                int end = start;
                while (end < text.Length && text[end] != '\r' && text[end] != '\n') end++;
                int next = end;
                if (next < text.Length)
                {
                    next++;
                    if (text[end] == '\r' && next < text.Length && text[next] == '\n') next++;
                }
                visit(text.Substring(start, end - start), text.Substring(end, next - end));
                start = next;
            }
        }

        static string PreferredNewline(string text)
        {
            int cr = text.IndexOf('\r'), lf = text.IndexOf('\n');
            if (cr >= 0 && (lf < 0 || cr < lf)) return cr + 1 == lf ? "\r\n" : "\r";
            return lf >= 0 ? "\n" : "\r\n";
        }

        static void EndLine(StringBuilder text, string newline)
        {
            if (text.Length > 0 && text[text.Length - 1] != '\r' && text[text.Length - 1] != '\n')
                text.Append(newline);
        }
    }
}
