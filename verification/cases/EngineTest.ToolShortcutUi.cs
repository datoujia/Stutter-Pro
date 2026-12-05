using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        static void TestToolShortcutUi()
        {
            string previousData = Environment.GetEnvironmentVariable("SP_DATA");
            var workspace = GlobalSettings.Workspace;
            string directory = Path.Combine(Path.GetTempPath(), "shortcut-ui-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                Environment.SetEnvironmentVariable("SP_DATA", directory);
                GlobalSettings.Load();
                float previousScale = Ui.Scale;
                try
                {
                    foreach (float scale in new[] { 1f, 1.25f, 1.5f, 1.75f })
                    {
                        Ui.Scale = scale;
                        using (var sized = new ToolShortcutDialog(MappingToolMode.Note))
                            Check("tool recorder: all controls fit at " + scale, sized.Controls.Cast<Control>()
                                .All(c => sized.ClientRectangle.Contains(c.Bounds)), sized.ClientSize.ToString());
                    }
                }
                finally { Ui.Scale = previousScale; }
                using (var bar = new MappingToolBar { Size = new Size(Ui.S(50), Ui.S(200)) })
                {
                    var tips = (ToolTip)Field(bar, "_tips", OaPrivate);
                    foreach (var mode in ToolShortcutKeys.AllModes)
                    {
                        var button = bar.Controls.Cast<Control>().Single(b => b.Text == ToolShortcutKeys.ToolName(mode));
                        string help = tips.GetToolTip(button);
                        Check("tool help: compact toolbar describes " + mode,
                            tips.InitialDelay > 0 && help.Contains(button.Text) && help.Contains("未设置") &&
                            MappingToolBar.ModeDescription(mode).Length > 10 && help.Contains(MappingToolBar.ModeDescription(mode)), help);
                    }
                    using (var dialog = new ToolShortcutDialog(MappingToolMode.Note))
                    {
                        Check("tool recorder: key labels preserve literal punctuation",
                            !((Label)Field(dialog, "_current", OaPrivate)).UseMnemonic, "");
                        dialog.RecordKey(Keys.N);
                        Check("tool recorder: draft does not change the binding", GlobalSettings.ToolShortcutFor(MappingToolMode.Note) == Keys.None, "");
                        dialog.RecordKey(Keys.Enter);
                        Check("tool recorder: Enter saves and closes", dialog.DialogResult == DialogResult.OK &&
                            GlobalSettings.ToolShortcutFor(MappingToolMode.Note) == Keys.N, "");
                    }
                    var note = bar.Controls.Cast<Control>().Single(b => b.Text == "Note");
                    Check("tool help: toolbar reflects a newly saved key", tips.GetToolTip(note).Contains("快捷键：N"), tips.GetToolTip(note));
                    using (var conflict = new ToolShortcutDialog(MappingToolMode.Filter))
                    {
                        conflict.RecordKey(Keys.N);
                        Check("tool recorder: rejects occupied key and names owner", !conflict.SavePending() &&
                            ((Label)Field(conflict, "_status", OaPrivate)).Text.Contains("Note") &&
                            GlobalSettings.ToolShortcutFor(MappingToolMode.Filter) == Keys.None, "");
                    }
                }
            }
            finally
            {
                Environment.SetEnvironmentVariable("SP_DATA", previousData);
                GlobalSettings.Load();
                GlobalSettings.Workspace = workspace;
            }
        }
    }
}
