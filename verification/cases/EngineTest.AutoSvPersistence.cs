using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        static void RunSection_102()
        {
            string projectPath = Path.Combine(Path.GetTempPath(), "automatic-sv.svproj");
            string sourceId, duplicateId;
            using (var form = new MainForm())
            {
                var grid = (PatternGrid)Field(form, "_grid", OaPrivate);
                grid.Rows.Add("", "0.5", "0.8");
                OaCall(form, "Recompute");
                int second = grid.Rows.Cast<DataGridViewRow>().First(row =>
                    !PatternGrid.IsAuto(row) && AutoSvCellEquals(row.Cells[2], 0.8)).Index;
                grid.CurrentCell = grid.Rows[second].Cells[1];
                OaCall(form, "SetSecondAuto", second);
                EditAutomaticSv(form, "10");
                CheckDoubleFillOnScreen(form, "before save", 10, 0.021739, 0.978261);

                // Emergency recovery of an unnamed table uses the session draft instead of a project file.
                OaCall(form, "SaveState", true);
                using (var recovered = new MainForm())
                {
                    CheckDoubleFillOnScreen(recovered, "recovered from an unnamed emergency draft", 10, 0.021739, 0.978261);
                }
                OaCall(form, "SaveState", false);

                OaCall(form, "NewTable");
                ((CheckBox)Field(form, "_keepAvg", OaPrivate)).Checked = false;
                grid.Rows.Clear();
                grid.Rows.Add("", "0.5", "0.5");
                OaCall(form, "Recompute");
                EditAutomaticSv(form, "3");
                CheckSingleFillOnScreen(form, "different table before save", 3);

                OaCall(form, "SwitchTable", 0);
                CheckDoubleFillOnScreen(form, "after switching back", 10, 0.021739, 0.978261);
                form.SvTrackProject.Path = projectPath;
                Check("automatic SV: save via the normal project command",
                    (bool)OaCall(form, "SaveDoc", false), projectPath);
            }

            string[] storedSv = File.ReadAllLines(projectPath)
                .Where(line => line.StartsWith("tautosv=", StringComparison.Ordinal)).ToArray();
            Check("automatic SV: each table writes its own given speed",
                storedSv.SequenceEqual(new[] { "tautosv=10", "tautosv=3" }), string.Join(", ", storedSv));

            using (var reopened = new MainForm())
            {
                ReopenAutomaticSvProject(reopened, projectPath);
                CheckDoubleFillOnScreen(reopened, "first calculation on reopen", 10, 0.021739, 0.978261);
                OaCall(reopened, "Recompute");
                CheckDoubleFillOnScreen(reopened, "second calculation on reopen", 10, 0.021739, 0.978261);

                OaCall(reopened, "SwitchTable", 1);
                CheckSingleFillOnScreen(reopened, "first calculation on the reopened free-SV table", 3);
                OaCall(reopened, "Recompute");
                CheckSingleFillOnScreen(reopened, "second calculation on the reopened free-SV table", 3);
                var background = (Result)Field(reopened, "_result", OaPrivate);
                Check("automatic SV: the background primary table keeps its separate double-fill result",
                    background.HasSecond && AutoSvNear(background.AutoSv, 10) &&
                    AutoSvNear(background.SecondLength, 0.978261), DescribeAutomaticSv(background));

                OaCall(reopened, "SwitchTable", 0);
                EditAutomaticSv(reopened, "5");
                CheckDoubleFillOnScreen(reopened, "edited after reopen", 5, 0.047619, 0.952381);
                OaCall(reopened, "DoUndo");
                CheckDoubleFillOnScreen(reopened, "undo restores the saved value", 10, 0.021739, 0.978261);

                Doc project = reopened.SvTrackProject;
                sourceId = project.Current.Id;
                OaCall(reopened, "HandlePatternManagerAction", "pattern:" + sourceId, MappingRowAction.DuplicatePattern);
                duplicateId = project.Current.Id;
                Check("automatic SV: duplicate opens a separate pattern",
                    project.Sheets.Count == 2 && duplicateId != sourceId, duplicateId);
                CheckDoubleFillOnScreen(reopened, "duplicate pattern", 10, 0.021739, 0.978261);
                EditAutomaticSv(reopened, "5");
                OaCall(reopened, "CaptureUi");
                Check("automatic SV: the source keeps its value after editing the duplicate",
                    AutoSvNear(project.Sheets[0].Tables[0].LastAutoSv, 10), "");

                Check("automatic SV: save project with the edited duplicate",
                    (bool)OaCall(reopened, "SaveDoc", false), projectPath);
            }

            using (var reopenedDuplicate = new MainForm())
            {
                ReopenAutomaticSvProject(reopenedDuplicate, projectPath);
                Doc project = reopenedDuplicate.SvTrackProject;
                Check("automatic SV: reopened project preserves both patterns and both tables in each",
                    project.Sheets.Count == 2 && project.Sheets.All(sheet => sheet.Tables.Count == 2), projectPath);
                Check("automatic SV: reopening preserves both pattern IDs and the active duplicate",
                    project.Sheets[0].Id == sourceId && project.Current.Id == duplicateId && duplicateId != sourceId,
                    project.Current.Id);
                CheckDoubleFillOnScreen(reopenedDuplicate, "reopened duplicate primary table", 5, 0.047619, 0.952381);
                OaCall(reopenedDuplicate, "SwitchTable", 1);
                CheckSingleFillOnScreen(reopenedDuplicate, "reopened duplicate secondary table", 3);

                // An explicit mode change starts from the value that is on screen.
                var keepAverage = (CheckBox)Field(reopenedDuplicate, "_keepAvg", OaPrivate);
                keepAverage.Checked = true;
                keepAverage.Checked = false;
                CheckSingleFillOnScreen(reopenedDuplicate, "turning averaging off keeps the newly calculated speed", 1.5);

                // When a different row becomes automatic, the old given speed stays on its old row.
                EditAutomaticSv(reopenedDuplicate, "3");
                var grid = (PatternGrid)Field(reopenedDuplicate, "_grid", OaPrivate);
                var next = grid.Rows.Cast<DataGridViewRow>().First(row =>
                    !PatternGrid.IsAuto(row) && AutoSvCellEquals(row.Cells[2], 0.5));
                grid.CurrentCell = next.Cells[1];
                OaCall(reopenedDuplicate, "SetAutoRowTo", next.Index);
                CheckSingleFillOnScreen(reopenedDuplicate, "new automatic row solves from the remaining manual data", 1);
                Check("automatic SV: the former automatic row keeps its given speed as a manual value",
                    grid.Rows.Cast<DataGridViewRow>().Any(row =>
                        !PatternGrid.IsAuto(row) && AutoSvCellEquals(row.Cells[2], 3)), "");
            }

            CheckAutomaticSvWithoutStoredValue();
        }

        static void CheckAutomaticSvWithoutStoredValue()
        {
            // A project with no given SV in its primary table must calculate that speed from the rows,
            // even if the initially selected table supplies a fixed SV for its own automatic row.
            string path = Path.Combine(Path.GetTempPath(), "automatic-sv-optional.svproj");
            var primary = new PatternTable("Primary") { KeepAvg = false };
            primary.Rows.Add(new NormalRow("0.5", "0.5"));
            var secondary = primary.Clone("Secondary");
            secondary.LastAutoSv = 3;
            var sheet = new Sheet("Automatic SV") { ActiveTable = 1 };
            sheet.Tables.Add(primary);
            sheet.Tables.Add(secondary);
            var project = new Doc();
            project.Sheets.Add(sheet);
            ProjectFile.Save(project, path);
            Check("automatic SV: a table without a given value leaves its optional field absent",
                File.ReadLines(path).Count(line => line.StartsWith("tautosv=", StringComparison.Ordinal)) == 1, path);

            using (var form = new MainForm())
            {
                ReopenAutomaticSvProject(form, path);
                CheckSingleFillOnScreen(form, "selected table with a given value", 3);
                var background = (Result)Field(form, "_result", OaPrivate);
                Check("automatic SV: background table without a given value calculates its own SV",
                    background.HasAuto && AutoSvNear(background.AutoSv, 1.5), DescribeAutomaticSv(background));
                OaCall(form, "SwitchTable", 0);
                CheckSingleFillOnScreen(form, "first selection of a table without a given value", 1.5);
                OaCall(form, "Recompute");
                CheckSingleFillOnScreen(form, "recalculation without a given value", 1.5);
            }
        }

        static void ReopenAutomaticSvProject(MainForm form, string path)
        {
            OaCall(form, "OpenPath", path);
            OaCall(form, "ApplyUi");
        }

        static void EditAutomaticSv(MainForm form, string value)
        {
            var grid = (PatternGrid)Field(form, "_grid", OaPrivate);
            grid.OpenInline(grid.AutoIndex(), 2);
            ((TextBox)Field(grid, "_inline", OaPrivate)).Text = value;
            grid.CommitInline();
            OaCall(form, "Recompute");
        }

        static void CheckDoubleFillOnScreen(MainForm form, string step, double sv, double autoLength, double secondLength)
        {
            var grid = (PatternGrid)Field(form, "_grid", OaPrivate);
            var result = (Result)Field(form, "_cycleRes", OaPrivate);
            int auto = grid.AutoIndex();
            int second = grid.SecondIndex();
            Check("automatic SV: double fill " + step,
                ((CheckBox)Field(form, "_keepAvg", OaPrivate)).Checked && result.HasAuto && result.HasSecond &&
                AutoSvNear(result.AutoSv, sv) && AutoSvNear(result.AutoLength, autoLength) &&
                AutoSvNear(result.SecondLength, secondLength) && auto >= 0 && second >= 0 &&
                AutoSvCellEquals(grid.Rows[auto].Cells[1], autoLength) && AutoSvCellEquals(grid.Rows[auto].Cells[2], sv) &&
                AutoSvCellEquals(grid.Rows[second].Cells[1], secondLength) && AutoSvCellEquals(grid.Rows[second].Cells[2], 0.8),
                DescribeAutomaticSv(result));
        }

        static void CheckSingleFillOnScreen(MainForm form, string step, double sv)
        {
            var grid = (PatternGrid)Field(form, "_grid", OaPrivate);
            var result = (Result)Field(form, "_cycleRes", OaPrivate);
            int auto = grid.AutoIndex();
            Check("automatic SV: free SV " + step,
                !((CheckBox)Field(form, "_keepAvg", OaPrivate)).Checked && result.HasAuto && !result.HasSecond &&
                AutoSvNear(result.AutoSv, sv) && AutoSvNear(result.AutoLength, 0.5) &&
                auto >= 0 && grid.SecondIndex() == -1 && AutoSvCellEquals(grid.Rows[auto].Cells[2], sv),
                DescribeAutomaticSv(result));
        }

        static bool AutoSvCellEquals(DataGridViewCell cell, double expected)
        {
            double actual;
            return NumUtil.TryParse(Convert.ToString(cell.Value, CultureInfo.InvariantCulture), out actual) &&
                AutoSvNear(actual, expected);
        }

        static bool AutoSvNear(double actual, double expected)
        {
            return Math.Abs(actual - expected) < 1e-8;
        }

        static string DescribeAutomaticSv(Result result)
        {
            return string.Format(CultureInfo.InvariantCulture, "SV={0:R}, auto length={1:R}, second length={2:R}, double fill={3}",
                result.AutoSv, result.AutoLength, result.SecondLength, result.HasSecond);
        }
    }
}
