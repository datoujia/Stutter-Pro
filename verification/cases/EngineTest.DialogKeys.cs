using System;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        const BindingFlags DialogKeyPrivate = BindingFlags.Instance | BindingFlags.NonPublic;

        static T DialogKeyField<T>(object target, string name)
        { return (T)target.GetType().GetField(name, DialogKeyPrivate).GetValue(target); }

        static bool DispatchSettingsKey(BatchMappingSettingsForm form, Keys key)
        { return (bool)typeof(BatchMappingSettingsForm).GetMethod("ProcessDialogKey", DialogKeyPrivate).Invoke(form, new object[] { key }); }

        static bool DispatchSettingsCommand(BatchMappingSettingsForm form, ComboBox picker, Keys key, bool repeat)
        {
            Message message = Message.Create(picker.Handle, 0x0100, new IntPtr((int)key), new IntPtr(repeat ? 0x40000001 : 1));
            return (bool)typeof(BatchMappingSettingsForm).GetMethod("ProcessCmdKey", DialogKeyPrivate).Invoke(form, new object[] { message, key });
        }

        static BatchMappingSettingsForm CreateDialogKeyFixture(bool compound)
        {
            var chart = new OsuChart();
            var project = new Doc(); var source = new Sheet("键盘测试图案"); project.Sheets.Add(source);
            var options = new SvBatchSettings { UseNotes = false, UseBookmarks = true };
            var form = new BatchMappingSettingsForm(chart, project, compound, source.Id, "键盘测试", 0, 200,
                options, true, null, new[] { 0.0, 100.0, 200.0 });
            form.StartPosition = FormStartPosition.Manual;
            form.Location = new Point(-20000, -20000);
            form.Show(); form.RefreshPreviewNow(); Application.DoEvents();
            return form;
        }

        static void CheckSettingsDropDownKeys()
        {
            foreach (string name in new[] { "_source", "_keyPattern", "_leftEdge", "_rightEdge" })
            {
                using (var form = CreateDialogKeyFixture(name != "_source"))
                {
                    int commits = 0;
                    form.CommitRequested = delegate { commits++; return null; };
                    if (name == "_keyPattern")
                    {
                        var table = DialogKeyField<DataGridView>(form, "_keyTable");
                        typeof(BatchMappingSettingsForm).GetMethod("BeginGradientCellEdit", DialogKeyPrivate)
                            .Invoke(form, new object[] { table.Rows[0].Cells[0] });
                    }
                    ComboBox picker = DialogKeyField<ComboBox>(form, name);
                    string initial = picker.Text;
                    picker.DroppedDown = true;
                    Check("settings list opens " + name, picker.DroppedDown, "");
                    bool handled = DispatchSettingsCommand(form, picker, Keys.Escape, false);
                    Check("settings first Escape closes only list " + name,
                        handled && !picker.DroppedDown && !form.IsDisposed && form.Visible && form.Result == null && commits == 0, "");
                    Check("settings list Escape preserves edit text " + name, picker.Text == initial, picker.Text);
                    Check("settings held Escape repeat keeps form open " + name,
                        DispatchSettingsCommand(form, picker, Keys.Escape, true) && !form.IsDisposed && commits == 0, "");
                    picker.DroppedDown = true;
                    Check("settings dialog-key fallback closes only list " + name,
                        DispatchSettingsKey(form, Keys.Escape) && !picker.DroppedDown && !form.IsDisposed && commits == 0, "");
                    picker.DroppedDown = true;
                    handled = DispatchSettingsCommand(form, picker, Keys.Enter, false);
                    Check("settings Enter accepts list without submitting form " + name,
                        handled && !picker.DroppedDown && !form.IsDisposed && form.Visible && form.Result == null && commits == 0, "");
                    Check("settings held Enter repeat never submits form " + name,
                        DispatchSettingsCommand(form, picker, Keys.Enter, true) && !form.IsDisposed && commits == 0, "");
                    handled = DispatchSettingsKey(form, Keys.Escape);
                    Check("settings later Escape cancels form without commit " + name,
                        handled && form.IsDisposed && form.Result == null && commits == 0, "");
                }
            }
            using (var form = CreateDialogKeyFixture(true))
            {
                DialogKeyField<Button>(form, "_pickKey").PerformClick();
                Check("settings gradient picking starts through production button", form.PickingGradientMember, "");
                bool handled = DispatchSettingsKey(form, Keys.Escape);
                Check("settings Escape retains gradient-pick cancel precedence",
                    handled && !form.PickingGradientMember && !form.IsDisposed && form.Visible && form.Result == null, "");
                DispatchSettingsKey(form, Keys.Escape);
                Check("settings subsequent Escape closes after gradient pick cancel", form.IsDisposed && form.Result == null, "");
            }
        }
    }
}
