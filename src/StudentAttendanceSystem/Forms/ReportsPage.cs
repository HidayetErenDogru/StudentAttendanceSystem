using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using StudentAttendanceSystem.Localization;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Services;

namespace StudentAttendanceSystem.Forms
{
    /// <summary>A report kind in the list.</summary>
    public sealed record ReportChoice(ReportKind Kind)
    {
        public override string ToString() => ReportService.Title(Kind);
    }

    /// <summary>A course in the list; <see cref="CourseID"/> null means every course the user may see.</summary>
    public sealed record ReportCourseChoice(int? CourseID, string Name)
    {
        public override string ToString() => Name;
    }

    /// <summary>
    /// Attendance reports: choose a report, course and period, look at it, and export it as an
    /// Excel workbook, a PDF document or a CSV file.
    /// </summary>
    public sealed class ReportsPage : Page
    {
        public const string AllCourses = "All courses";

        private readonly ReportService _reports;
        private readonly CourseService _courses;
        private bool _suppress;

        public AppComboBox Kind { get; }
        public AppComboBox Course { get; }
        public DateTimePicker From { get; }
        public DateTimePicker To { get; }
        public TextLabel Count { get; }
        public TextLabel NoteLabel { get; }
        public AppGrid Grid { get; }
        public AppButton Export { get; }

        /// <summary>The report on screen, or null when the choices are not valid.</summary>
        public ReportTable? Current { get; private set; }

        public ReportsPage(ReportService reports, CourseService courses, IUserDialogs dialogs)
            : base(PageKey.Reports, L.T("Reports"), L.T("Attendance summaries and records for a period. Export them for Excel, as PDF or as CSV."), dialogs)
        {
            _reports = reports ?? throw new ArgumentNullException(nameof(reports));
            _courses = courses ?? throw new ArgumentNullException(nameof(courses));

            Kind = new AppComboBox { Width = 260, Margin = new Padding(0, 0, 16, 8), AccessibleName = L.T("Report") };
            foreach (var kind in Enum.GetValues<ReportKind>()) Kind.Items.Add(new ReportChoice(kind));
            Kind.SelectedIndex = 0;
            Course = new AppComboBox { Width = 300, Margin = new Padding(0, 0, 16, 8), AccessibleName = L.T("Course") };
            From = DatePicker(DateTime.Today.AddMonths(-3), L.T("From"));
            To = DatePicker(DateTime.Today, L.T("To"));

            Export = new AppButton(L.T("Export"), ButtonKind.Primary, Glyphs.Save);
            Export.Click += (s, e) =>
            {
                string? path = ChooseExportPath(FindForm() ?? (IWin32Window)this, SuggestedName(ReportFormat.Excel));
                if (path != null) ExportTo(path);
            };
            var refresh = new AppButton(L.T("Refresh"), ButtonKind.Secondary, Glyphs.Refresh);
            refresh.Click += (s, e) => OnNavigatedTo(null);
            Actions.Controls.Add(Export);
            Actions.Controls.Add(refresh);

            Count = new TextLabel("", TextStyle.Strong) { Margin = new Padding(0, 0, 0, 8) };
            NoteLabel = new TextLabel("", TextStyle.Muted) { Margin = new Padding(0, 8, 0, 0), AutoSize = true };
            Grid = new AppGrid { EmptyText = L.T("No data in this period.") };

            var content = new TableLayoutPanel { ColumnCount = 1, RowCount = 5 };
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            content.Controls.Add(Toolbar(Pair(L.T("Report"), Kind), Pair(L.T("Course"), Course)), 0, 0);
            content.Controls.Add(Toolbar(Pair(L.T("From"), From), Pair(L.T("To"), To)), 0, 1);
            content.Controls.Add(Count, 0, 2);
            content.Controls.Add(Grid, 0, 3);
            content.Controls.Add(NoteLabel, 0, 4);
            content.Resize += (s, e) => NoteLabel.MaximumSize = new System.Drawing.Size(Math.Max(100, content.ClientSize.Width - 8), 0);
            Body.Controls.Add(CardWith(null, content));

            Kind.SelectedIndexChanged += (s, e) => ShowReport();
            Course.SelectedIndexChanged += (s, e) => ShowReport();
            From.ValueChanged += (s, e) => ShowReport();
            To.ValueChanged += (s, e) => ShowReport();
        }

        /// <summary>A label and its field, kept on one line when the toolbar wraps.</summary>
        private static FlowLayoutPanel Pair(string label, Control field)
        {
            var pair = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0), Padding = new Padding(0) };
            pair.Controls.Add(InlineLabel(label));
            pair.Controls.Add(field);
            return pair;
        }

        private static DateTimePicker DatePicker(DateTime value, string name) => new()
        {
            Format = DateTimePickerFormat.Custom,
            CustomFormat = "yyyy-MM-dd",
            Width = 130,
            Font = Theme.Body,
            Margin = new Padding(0, 4, 16, 8),
            Value = value,
            AccessibleName = name
        };

        public ReportRequest Request => new(((ReportChoice)Kind.SelectedItem!).Kind, From.Value.Date, To.Value.Date,
            (Course.SelectedItem as ReportCourseChoice)?.CourseID);

        public override void OnNavigatedTo(object? argument)
        {
            int? wanted = (Course.SelectedItem as ReportCourseChoice)?.CourseID;
            List<Course> courses = new();
            if (!TryRun(L.T("Could not load the courses"), L.T("The course list could not be read from the database."), () => courses = _courses.GetAll()))
                return;
            _suppress = true;
            Course.Items.Clear();
            Course.Items.Add(new ReportCourseChoice(null, L.T(AllCourses)));
            foreach (var c in courses)
                Course.Items.Add(new ReportCourseChoice(c.CourseID, string.IsNullOrEmpty(c.CourseCode) ? c.CourseName : $"{c.CourseCode} {c.CourseName}"));
            int index = Course.Items.Cast<ReportCourseChoice>().ToList().FindIndex(c => c.CourseID == wanted);
            Course.SelectedIndex = Math.Max(0, index);
            _suppress = false;
            ShowReport();
        }

        /// <summary>Builds the report for the current choices and shows it.</summary>
        public void ShowReport()
        {
            if (_suppress || Kind.SelectedItem == null || Course.SelectedItem == null) return;
            Current = null;
            var errors = ReportService.Validate(Request);
            if (errors.Count > 0)
            {
                Show(null, string.Join(" ", errors));
                return;
            }
            ReportTable? table = null;
            if (!TryRun(L.T("Could not create the report"), L.T("The report could not be read from the database."), () => table = _reports.Build(Request)) || table == null)
            {
                Show(null, L.T("The report could not be created."));
                return;
            }
            Current = table;
            Show(table, L.Plural(table.Rows.Count, "{0} row", "{0} rows") + " · " + string.Join(" · ", table.Subtitle));
        }

        private void Show(ReportTable? table, string summary)
        {
            Count.Text = summary;
            Export.Enabled = table != null;
            NoteLabel.Text = table?.Note ?? "";
            NoteLabel.Visible = !string.IsNullOrEmpty(NoteLabel.Text);

            Grid.DataSource = null;
            Grid.Columns.Clear();
            if (table == null) return;

            var data = new DataTable();
            for (int c = 0; c < table.Columns.Count; c++)
            {
                var column = table.Columns[c];
                string name = "C" + c;
                data.Columns.Add(name, typeof(string));
                bool right = column.Kind is ReportColumnKind.Number or ReportColumnKind.Percent;
                Grid.AddText(name, column.Header, name, column.Width * 60, column.Kind == ReportColumnKind.Text ? (int)(column.Width * 70) : 50,
                    right ? DataGridViewContentAlignment.MiddleRight : DataGridViewContentAlignment.MiddleLeft, fit: right || column.Kind == ReportColumnKind.Date);
            }
            foreach (var row in table.Rows)
                data.Rows.Add(table.Columns.Select((col, i) => (object)ReportFormats.Display(row[i], col.Kind)).ToArray());
            int status = table.Columns.ToList().FindIndex(c => c.IsStatus);
            Grid.StatusColumn = status >= 0 ? "C" + status : null;
            Grid.DataSource = data;
        }

        public string SuggestedName(ReportFormat format) => _reports.SuggestedFileName(Request, format);

        /// <summary>Writes the report on screen to the file; the format comes from the file extension.</summary>
        public void ExportTo(string path)
        {
            if (ReportFormats.FromPath(path) is not ReportFormat format)
            {
                Dialogs.Show(MessageKind.Warning, L.T("Not exported"), L.T("Choose a file that ends in .xlsx, .pdf or .csv."));
                return;
            }
            ServiceResult? result = null;
            if (!TryRun(L.T("Could not export the report"), L.T("No file was written."), () => result = _reports.Export(Request, format, path)) || result == null)
                return;
            if (result.Succeeded)
                Notify(MessageKind.Success, L.F("Report saved as {0}.", Path.GetFileName(path)));
            else
                Dialogs.Show(MessageKind.Warning, L.T("Not exported"), result.Message);
        }

        // ---- replaceable in tests ----------------------------------------------------------------

        /// <summary>Asks where to save the report and in which format; null when cancelled.</summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public Func<IWin32Window, string, string?> ChooseExportPath { get; set; } = (owner, name) =>
        {
            using var dialog = new SaveFileDialog
            {
                Title = L.T("Export the report"),
                FileName = Path.GetFileNameWithoutExtension(name),
                Filter = L.T("Excel workbook (*.xlsx)|*.xlsx|PDF document (*.pdf)|*.pdf|CSV file (*.csv)|*.csv"),
                FilterIndex = 1,
                AddExtension = true,
                OverwritePrompt = true
            };
            return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.FileName : null;
        };
    }
}
