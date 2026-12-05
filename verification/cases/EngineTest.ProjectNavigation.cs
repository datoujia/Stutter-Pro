using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        static void RunSection_103()
        {
            string directory = Path.Combine(Path.GetTempPath(), "nav-projects");
            Directory.CreateDirectory(directory);
            string first = Path.Combine(directory, "甲.svproj");
            string second = Path.Combine(directory, "乙.SVPROJ");
            string renamed = Path.Combine(directory, "新建项目.svproj");
            ProjectFile.Save(new Doc(), first);
            ProjectFile.Save(new Doc(), second);
            File.WriteAllText(Path.Combine(directory, "说明.txt"), "not a project");

            using (var form = new MainForm(true))
            {
                form.Show();
                Application.DoEvents();
                var docs = (List<Doc>)Field(form, "_docs", OaPrivate);
                var navigator = (Control)Field(form, "_projectNavigation", OaPrivate);
                var projects = (DataGridView)Field(form, "_navigationProjects", OaPrivate);
                var empty = (Label)Field(form, "_navigationEmpty", OaPrivate);
                var open = (Button)Field(form, "_navigationOpen", OaPrivate);
                var charts = (Control)Field(form, "_charts", OaPrivate);
                var tabs = (ProjectTabs)Field(form, "_docTabs", OaPrivate);

                Check("navigation: clean production startup has no unnamed projects", docs.Count == 0
                    && navigator.Visible && !charts.Visible && empty.Visible, form.Text);
                Check("navigation: a fresh instance disables save", !(bool)OaCall(form, "SaveDoc", false), "");
                Check("navigation: Home offers new, open and choose directory",
                    NavigationButtonFor(navigator, "新建项目").Visible
                    && NavigationButtonFor(navigator, "打开项目…").Visible
                    && NavigationButtonFor(navigator, "选择文件目录…").Visible, "");

                Check("navigation: choosing a directory opens its project list",
                    (bool)OaCall(form, "ShowProjectDirectory", directory), directory);
                string[] shown = projects.Rows.Cast<DataGridViewRow>().Select(row => (string)row.Tag).ToArray();
                Check("navigation: directory shows only project files, including uppercase extension",
                    shown.Length == 2 && shown.Contains(first) && shown.Contains(second), string.Join(", ", shown));
                Check("navigation: list and open action fit the window",
                    projects.Visible && !empty.Visible && NavigationListFits(form, projects, open), projects.Bounds.ToString());
                form.Size = form.MinimumSize;
                Application.DoEvents();
                Check("navigation: project list and open action still fit in a restored narrow window",
                    NavigationListFits(form, projects, open), projects.Bounds.ToString());
                Check("navigation: both columns cover the full header with no scrollbar when all projects fit",
                    NavigationColumnsFit(projects) && !NavigationVerticalScroll(projects),
                    NavigationColumnState(projects));

                string crowded = Path.Combine(directory, "many");
                Directory.CreateDirectory(crowded);
                for (int i = 0; i < 120; i++) File.WriteAllText(Path.Combine(crowded, i + ".svproj"), "");
                OaCall(form, "ShowProjectDirectory", crowded);
                Application.DoEvents();
                Check("navigation: a long folder list scrolls vertically with its path column filling the width",
                    NavigationColumnsFit(projects) && NavigationVerticalScroll(projects),
                    NavigationColumnState(projects));
                OaCall(form, "ShowProjectDirectory", directory);

                projects.Rows.Cast<DataGridViewRow>().Single(row => (string)row.Tag == first).Selected = true;
                open.PerformClick();
                Check("navigation: opening a selected project shows only that project",
                    docs.Count == 1 && docs[0].Path == first && !navigator.Visible && charts.Visible, form.Text);
                ((TextBox)Field(form, "_notes", OaPrivate)).Text = "dirty original";
                Doc original = docs[0];
                form.OpenProjectPaths(new[] { second, Path.Combine(directory, ".", Path.GetFileName(first)) });
                Check("navigation: multiple opens preserve a dirty tab and reuse an equivalent path",
                    docs.Count == 2 && tabs.Names.Count == 2 && ReferenceEquals(original, form.SvTrackProject) && original.Dirty
                    && original.Current.Notes == "dirty original", form.Text);
                Check("navigation: a successfully reopened project moves to the front",
                    RecentProjectPaths.Load().SequenceEqual(new[] { first, second }), "");

                Check("navigation: project can save its captured edits",
                    (bool)OaCall(form, "SaveDoc", false) && ProjectFile.Load(first).Current.Notes == "dirty original", first);
                OaCall(form, "CloseDocAt", 1);
                OaCall(form, "CloseDocAt", 0);
                Check("navigation: closing the last project returns to recent projects",
                    docs.Count == 0 && navigator.Visible && !charts.Visible && projects.Rows.Count == 2, form.Text);
                NavigationButtonFor(navigator, "新建项目").PerformClick();
                Check("navigation: New enters editor with exactly one clean blank project",
                    docs.Count == 1 && docs[0].Path == null && !docs[0].Dirty
                    && docs[0].Current.Notes == "" && charts.Visible, form.Text);

                docs[0].Path = renamed;
                Check("navigation: a newly saved project appears first among recent projects",
                    (bool)OaCall(form, "SaveDoc", false) && RecentProjectPaths.Load().FirstOrDefault() == renamed, renamed);
                form.Close();
                Check("navigation: clean production window closes normally", form.IsDisposed, "");
            }

            // A legacy session can contain both prior project files and an emergency draft.
            string legacy = Path.Combine(directory, "历史.svproj");
            ProjectFile.Save(new Doc(), legacy);
            string encodedNotes = Convert.ToBase64String(Encoding.UTF8.GetBytes("recovered notes"));
            File.WriteAllText(Store.StatePath(), "docs=" + legacy + "\r\ndocactive=0\r\ndraft=1\r\nbase=1.25\r\n" +
                "pattern=0.25:3\r\nautopos=1\r\nnotes=" + encodedNotes + "\r\n");
            using (var form = new MainForm(true))
            {
                form.Show();
                Application.DoEvents();
                var docs = (List<Doc>)Field(form, "_docs", OaPrivate);
                var navigator = (Control)Field(form, "_projectNavigation", OaPrivate);
                var projects = (DataGridView)Field(form, "_navigationProjects", OaPrivate);
                Check("navigation: recent projects survive restarting, with legacy paths available",
                    docs.Count == 0 && navigator.Visible && (string)projects.Rows[0].Tag == renamed
                    && projects.Rows.Cast<DataGridViewRow>().Any(row => (string)row.Tag == legacy), form.Text);
                Check("navigation: offers draft recovery alongside recent projects",
                    NavigationButtonFor(navigator, "恢复未保存草稿").Visible, "");
                form.Close();
                Check("navigation: exiting without recovering preserves the emergency draft",
                    form.IsDisposed && File.ReadAllText(Store.StatePath()).Contains("notes=" + encodedNotes), "");
            }

            using (var form = new MainForm(true))
            {
                form.Show();
                Application.DoEvents();
                var navigator = (Control)Field(form, "_projectNavigation", OaPrivate);
                NavigationButtonFor(navigator, "恢复未保存草稿").PerformClick();
                Doc recovered = form.SvTrackProject;
                Check("navigation: recovery enters one dirty editor with the original notes and pattern",
                    !navigator.Visible && recovered.Dirty && recovered.Path == null
                    && recovered.Current.Notes == "recovered notes" && recovered.Current.Rows.Count == 1
                    && Math.Abs(recovered.Current.Base - 1.25) < 1e-9, form.Text);
                recovered.Path = Path.Combine(directory, "recovered.svproj");
                Check("navigation: recovered draft saves normally", (bool)OaCall(form, "SaveDoc", false), "");
                form.Close();
                Check("navigation: saving and closing consumes the old recovery entry",
                    form.IsDisposed && !File.ReadAllText(Store.StatePath()).Contains("draft=1"), "");
            }

            VerifyProjectRecovery(directory);
        }

        static Button NavigationButtonFor(Control parent, string text)
        {
            foreach (Control control in parent.Controls)
            {
                var button = control as Button;
                if (button != null && button.Text == text) return button;
                Button nested = NavigationButtonFor(control, text);
                if (nested != null) return nested;
            }
            return null;
        }

        static bool NavigationListFits(MainForm form, DataGridView list, Button open)
        {
            var formArea = form.RectangleToScreen(form.ClientRectangle);
            var listArea = list.RectangleToScreen(list.ClientRectangle);
            var openArea = open.RectangleToScreen(open.ClientRectangle);
            return listArea.Width > 200 && listArea.Height > 100 && listArea.Bottom <= openArea.Top &&
                formArea.Contains(listArea) && formArea.Contains(openArea) && open.Visible;
        }

        static string NavigationColumnState(DataGridView list)
        {
            return "columns=" + list.Columns[0].Width + "+" + list.Columns[1].Width + ", client=" +
                list.ClientSize + ", size=" + list.Size + ", vertical=" + NavigationVerticalScroll(list);
        }

        static bool NavigationColumnsFit(DataGridView list)
        {
            int scrollWidth = list.Controls.OfType<VScrollBar>().Where(bar => bar.Visible).Sum(bar => bar.Width);
            int unused = list.ClientSize.Width - list.Columns[0].Width - list.Columns[1].Width - scrollWidth;
            return Math.Abs(unused) <= 2 && list.ReadOnly && list.AutoSizeColumnsMode == DataGridViewAutoSizeColumnsMode.Fill
                && list.ScrollBars == ScrollBars.Vertical && list.Controls.OfType<HScrollBar>().All(bar => !bar.Visible);
        }

        static bool NavigationVerticalScroll(DataGridView list) { return list.Controls.OfType<VScrollBar>().Any(bar => bar.Visible); }
    }
}
