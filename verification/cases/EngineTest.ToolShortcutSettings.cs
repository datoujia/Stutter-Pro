using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        static void TestToolShortcutSettings()
        {
            string previousData = Environment.GetEnvironmentVariable("SP_DATA");
            WorkspaceLayout previousWorkspace = GlobalSettings.Workspace;
            string directory = Path.Combine(Path.GetTempPath(),"toolkeys-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            int changes = 0;
            Action changed = delegate { changes++; };
            GlobalSettings.ToolShortcutsChanged += changed;
            try
            {
                Environment.SetEnvironmentVariable("SP_DATA",directory);
                GlobalSettings.Load(); changes = 0;
                var modes = new[] { MappingToolMode.SelectEdit,MappingToolMode.Ordinary,MappingToolMode.Batch,MappingToolMode.Composite,
                    MappingToolMode.Note,MappingToolMode.Reverse,MappingToolMode.Filter,MappingToolMode.LayoutAdjustment };
                var names = new[] { "SelectEdit","Ordinary","Batch","Composite","Note","Reverse","Filter","LayoutAdjustment" };
                bool defaults = ToolShortcutKeys.AllModes.Length == 8;
                for(int i=0;i<modes.Length;i++) defaults &= GlobalSettings.ToolShortcutFor(modes[i]) == Keys.None &&
                    ToolShortcutKeys.StableName(modes[i]) == names[i] && ToolShortcutKeys.ToolName(modes[i]).Length > 0;
                Check("tool keys: eight stable modes default unassigned",defaults,"");

                bool allowed = true;
                for(int i=0;i<26;i++) allowed &= ToolShortcutKeys.IsAllowed(Keys.A+i) && !ToolShortcutKeys.IsAllowed((Keys.A+i)|Keys.Shift);
                for(int i=0;i<10;i++) allowed &= ToolShortcutKeys.IsAllowed(Keys.D0+i) && ToolShortcutKeys.IsAllowed((Keys.D0+i)|Keys.Shift)
                    && ToolShortcutKeys.IsAllowed(Keys.NumPad0+i) && !ToolShortcutKeys.IsAllowed((Keys.NumPad0+i)|Keys.Shift);
                foreach(var code in new[] { Keys.OemSemicolon,Keys.Oemplus,Keys.Oemcomma,Keys.OemMinus,Keys.OemPeriod,Keys.OemQuestion,
                    Keys.Oemtilde,Keys.OemOpenBrackets,Keys.OemPipe,Keys.OemCloseBrackets,Keys.OemQuotes,Keys.OemBackslash })
                    allowed &= ToolShortcutKeys.IsAllowed(code) && ToolShortcutKeys.IsAllowed(code|Keys.Shift);
                foreach(var code in new[] { Keys.Add,Keys.Subtract,Keys.Multiply,Keys.Divide,Keys.Decimal,Keys.Separator })
                    allowed &= ToolShortcutKeys.IsAllowed(code) && !ToolShortcutKeys.IsAllowed(code|Keys.Shift);
                Check("tool keys: printable families and shifted punctuation only",allowed,"");
                var invalid = new[] { Keys.None,Keys.Space,Keys.Enter,Keys.Escape,Keys.Back,Keys.Delete,Keys.Insert,Keys.Tab,
                    Keys.Home,Keys.End,Keys.PageUp,Keys.PageDown,Keys.Left,Keys.Right,Keys.Up,Keys.Down,Keys.F1,Keys.F12,Keys.ShiftKey,
                    Keys.ControlKey,Keys.Menu,Keys.CapsLock,Keys.NumLock,Keys.A|Keys.Control,Keys.D1|Keys.Alt,Keys.A|Keys.Shift,
                    Keys.NumPad1|Keys.Shift,Keys.Oemplus|Keys.Control|Keys.Shift,(Keys)int.MaxValue };
                bool rejected = true;
                foreach(var key in invalid) rejected &= !ToolShortcutKeys.IsAllowed(key) && ToolShortcutKeys.Display(key) == "";
                Check("tool keys: modifiers editing navigation and function keys rejected",rejected,"");
                Check("tool keys: deterministic fallback gives keycaps rather than enum names",
                    ToolShortcutKeys.DisplayForLayout(Keys.A,IntPtr.Zero) == "A" && ToolShortcutKeys.DisplayForLayout(Keys.D1,IntPtr.Zero) == "1" &&
                    ToolShortcutKeys.DisplayForLayout(Keys.Shift|Keys.D1,IntPtr.Zero) == "!" && ToolShortcutKeys.DisplayForLayout(Keys.Shift|Keys.D0,IntPtr.Zero) == ")" &&
                    ToolShortcutKeys.DisplayForLayout(Keys.Shift|Keys.Oemplus,IntPtr.Zero) == "+" && ToolShortcutKeys.DisplayForLayout(Keys.OemQuestion,IntPtr.Zero) == "/" &&
                    ToolShortcutKeys.DisplayForLayout(Keys.Shift|Keys.OemQuestion,IntPtr.Zero) == "?" &&
                    ToolShortcutKeys.DisplayForLayout(Keys.NumPad1,IntPtr.Zero) == "Num 1" && ToolShortcutKeys.DisplayForLayout(Keys.Add,IntPtr.Zero) == "Num +","");
                CheckToolKeyboardLayouts();

                GlobalSettings.VolumePercent = 37; GlobalSettings.KeepPitchOnSpeed = false; GlobalSettings.UndoLimit = 31;
                GlobalSettings.TimeFormat = TimeDisplayFormat.Milliseconds; GlobalSettings.SpecialBeatDivision = true;
                GlobalSettings.TargetFrameRate = 480; GlobalSettings.ChartSidebarLayout = "A1;order=effects,file,tempo;h=465,180,96;c=0,0,0";
                GlobalSettings.Workspace.Mode = WorkspaceDock.Hybrid;
                var keys = new[] { Keys.Q,Keys.D1,Keys.NumPad1,Keys.Shift|Keys.D1,Keys.Oemplus,Keys.Shift|Keys.Oemplus,Keys.Divide,Keys.Shift|Keys.OemQuestion };
                string error;
                bool assigned = true;
                for(int i=0;i<modes.Length;i++)
                {
                    MappingToolMode found;
                    assigned &= GlobalSettings.TrySetToolShortcut(modes[i],keys[i],out error) && error == "" &&
                        GlobalSettings.ToolShortcutFor(modes[i]) == keys[i] && GlobalSettings.TryGetToolForShortcut(keys[i],out found) && found == modes[i];
                }
                string file = GlobalSettings.SettingsPath(), text = File.ReadAllText(file);
                bool stableNames = true;
                for(int i=0;i<modes.Length;i++) stableNames &= text.Contains("toolshortcut."+names[i]+"="+(int)keys[i]);
                Check("tool keys: all eight bind save and resolve by stable names",assigned && changes == 8 && stableNames,"events="+changes);
                MappingToolMode resolved;
                Check("tool keys: modifiers are matched exactly and numpad stays distinct",
                    !GlobalSettings.TryGetToolForShortcut(Keys.Q|Keys.Shift,out resolved) &&
                    !GlobalSettings.TryGetToolForShortcut(Keys.D1|Keys.Control,out resolved) &&
                    GlobalSettings.ToolShortcutFor(MappingToolMode.Batch) == Keys.NumPad1,"");

                int before = changes;
                Check("tool keys: assigning the same key is a no-op",GlobalSettings.TrySetToolShortcut(modes[0],keys[0],out error) && changes == before && File.ReadAllText(file) == text,"");
                Check("tool keys: conflict names its owner and preserves both bindings",
                    !GlobalSettings.TrySetToolShortcut(modes[2],keys[0],out error) && error.Contains("选择与编辑") &&
                    GlobalSettings.ToolShortcutFor(modes[2]) == keys[2] && GlobalSettings.ToolShortcutFor(modes[0]) == keys[0] && changes == before && File.ReadAllText(file) == text,error);
                Check("tool keys: changing a tool releases its previous binding",GlobalSettings.TrySetToolShortcut(modes[0],Keys.Z,out error) &&
                    !GlobalSettings.TryGetToolForShortcut(Keys.Q,out resolved),error);
                keys[0] = Keys.Z;
                Check("tool keys: a released binding can be used by another tool",GlobalSettings.TrySetToolShortcut(modes[1],Keys.Q,out error),error);
                keys[1] = Keys.Q;
                before = changes; text = File.ReadAllText(file);
                rejected = true;
                foreach(var key in invalid)
                    if(key != Keys.None) rejected &= !GlobalSettings.TrySetToolShortcut(modes[0],key,out error) &&
                        GlobalSettings.ToolShortcutFor(modes[0]) == Keys.Z;
                rejected &= !GlobalSettings.TrySetToolShortcut((MappingToolMode)999,Keys.C,out error);
                Check("tool keys: invalid assignments leave memory file and events intact",rejected && changes == before && File.ReadAllText(file) == text,"");
                Check("tool keys: clearing frees the key and is saved",GlobalSettings.TrySetToolShortcut(modes[6],Keys.None,out error) &&
                    !GlobalSettings.TryGetToolForShortcut(keys[6],out resolved),error);
                keys[6] = Keys.None;
                before = changes;
                Check("tool keys: clearing an empty binding is a no-op",GlobalSettings.TrySetToolShortcut(modes[6],Keys.None,out error) && changes == before,"");

                GlobalSettings.Load();
                bool reloaded = true;
                for(int i=0;i<modes.Length;i++) reloaded &= GlobalSettings.ToolShortcutFor(modes[i]) == keys[i];
                Check("tool keys: reload keeps bindings and unrelated preferences",reloaded && GlobalSettings.VolumePercent == 37 &&
                    !GlobalSettings.KeepPitchOnSpeed && GlobalSettings.UndoLimit == 31 && GlobalSettings.TimeFormat == TimeDisplayFormat.Milliseconds &&
                    GlobalSettings.SpecialBeatDivision && GlobalSettings.TargetFrameRate == 480 && GlobalSettings.Workspace.Mode == WorkspaceDock.Hybrid &&
                    GlobalSettings.ChartSidebarLayout.Contains("order=effects,file,tempo") && changes == before,"");
                string other = Path.Combine(directory,"other-data"); Environment.SetEnvironmentVariable("SP_DATA",other); GlobalSettings.Load();
                bool empty = true; foreach(var mode in modes) empty &= GlobalSettings.ToolShortcutFor(mode) == Keys.None;
                GlobalSettings.TrySetToolShortcut(MappingToolMode.Note,Keys.K,out error);
                Environment.SetEnvironmentVariable("SP_DATA",directory); GlobalSettings.Load();
                reloaded = true; for(int i=0;i<modes.Length;i++) reloaded &= GlobalSettings.ToolShortcutFor(modes[i]) == keys[i];
                Check("tool keys: SP_DATA isolation and switching context retain application preferences",empty && reloaded &&
                    GlobalSettings.SettingsPathsForUse().Length == 1 && GlobalSettings.LastLoadPath == file,"");

                text = File.ReadAllText(file); before = changes;
                File.SetAttributes(file,File.GetAttributes(file)|FileAttributes.ReadOnly);
                try
                {
                    Check("tool keys: save failure keeps the old binding and reports the path",
                        !GlobalSettings.TrySetToolShortcut(MappingToolMode.SelectEdit,Keys.X,out error) &&
                        GlobalSettings.ToolShortcutFor(MappingToolMode.SelectEdit) == Keys.Z && changes == before &&
                        error.Contains("未能保存") && File.ReadAllText(file) == text,error);
                }
                finally { File.SetAttributes(file,File.GetAttributes(file)&~FileAttributes.ReadOnly); }
                GlobalSettings.Save();

                string history = "volume=42\r\ntoolshortcut.Ordinary=65\r\ntoolshortcut.SelectEdit=65\r\n"+
                    "toolshortcut.Batch="+(int)(Keys.Shift|Keys.A)+"\r\ntoolshortcut.Composite="+(int)(Keys.Control|Keys.C)+
                    "\r\ntoolshortcut.Note="+(int)(Keys.Shift|Keys.D2)+"\r\ntoolshortcut.Reverse=-1\r\ntoolshortcut.Filter=garbage\r\n"+
                    "toolshortcut.LayoutAdjustment="+(int)(Keys.Shift|Keys.OemQuestion)+"\r\ntoolshortcut.Unknown=66\r\n";
                File.WriteAllText(file,history,new UTF8Encoding(false)); before = changes; GlobalSettings.Load();
                Check("tool keys: damaged and duplicate history is sanitized in stable priority without rewriting",
                    GlobalSettings.ToolShortcutFor(MappingToolMode.SelectEdit) == Keys.A && GlobalSettings.ToolShortcutFor(MappingToolMode.Ordinary) == Keys.None &&
                    GlobalSettings.ToolShortcutFor(MappingToolMode.Batch) == Keys.None && GlobalSettings.ToolShortcutFor(MappingToolMode.Composite) == Keys.None &&
                    GlobalSettings.ToolShortcutFor(MappingToolMode.Note) == (Keys.Shift|Keys.D2) && GlobalSettings.ToolShortcutFor(MappingToolMode.Reverse) == Keys.None &&
                    GlobalSettings.ToolShortcutFor(MappingToolMode.Filter) == Keys.None && GlobalSettings.ToolShortcutFor(MappingToolMode.LayoutAdjustment) == (Keys.Shift|Keys.OemQuestion) &&
                    GlobalSettings.VolumePercent == 42 && File.ReadAllText(file) == history && changes == before+1,"");
                File.WriteAllText(file,"volume=42\r\n",new UTF8Encoding(false)); GlobalSettings.Load();
                empty = true; foreach(var mode in modes) empty &= GlobalSettings.ToolShortcutFor(mode) == Keys.None;
                Check("tool keys: legacy settings have no implicit bindings",empty && GlobalSettings.VolumePercent == 42,"");
                GlobalSettings.Save(); text = File.ReadAllText(file); stableNames = true;
                foreach(string name in names) stableNames &= text.Contains("toolshortcut."+name+"=0");
                Check("tool keys: normal save writes all eight empty stable slots",stableNames,"");
            }
            catch(Exception ex) { Check("tool shortcut settings",false,ex.ToString()); }
            finally
            {
                GlobalSettings.ToolShortcutsChanged -= changed;
                Environment.SetEnvironmentVariable("SP_DATA",previousData); GlobalSettings.Load();
                GlobalSettings.Workspace = previousWorkspace;
            }
        }

        static void CheckToolKeyboardLayouts()
        {
            IntPtr before = InputLanguage.CurrentInputLanguage.Handle;
            int tested = 0;
            foreach(InputLanguage language in InputLanguage.InstalledInputLanguages)
            {
                string keycap = ToolShortcutKeys.DisplayForLayout(Keys.Shift|Keys.D1,language.Handle);
                Check("tool keys: installed layout printable cap "+language.Handle.ToInt64().ToString("X"),keycap.Length > 0,keycap);
                if(language.Handle.ToInt64() == 0x04090409)
                    Check("tool keys: US shifted punctuation has its actual symbol",
                        keycap == "!" && ToolShortcutKeys.DisplayForLayout(Keys.Shift|Keys.Oemplus,language.Handle) == "+",keycap);
                if(language.Handle.ToInt64() == 0x040C040C)
                    Check("tool keys: French Shift+1 is 1 rather than US !",keycap == "1",keycap);
                tested++;
            }
            Check("tool keys: display never activates another keyboard layout",tested > 0 && InputLanguage.CurrentInputLanguage.Handle == before,"");
        }
    }
}
