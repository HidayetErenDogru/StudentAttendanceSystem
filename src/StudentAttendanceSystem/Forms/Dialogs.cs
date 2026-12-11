using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using StudentAttendanceSystem.Localization;
using StudentAttendanceSystem.Services;

namespace StudentAttendanceSystem.Forms
{
    /// <summary>What the attendance screen shows after a save that sent notifications.</summary>
    public sealed record SaveSummary(string CourseName, DateTime Date, int Present, int Absent, int Excused, AttendanceSaveResult Result);

    /// <summary>
    /// Modal messages and questions. The pages use this interface, so tests can answer the
    /// questions and read the messages without windows popping up.
    /// </summary>
    public interface IUserDialogs
    {
        void Show(MessageKind kind, string title, string message);

        /// <summary>Asks a yes/no question; the safe answer ("Cancel") is the default.</summary>
        bool Confirm(string title, string message, string confirmText, bool destructive = false);

        void ShowSaveSummary(SaveSummary summary);
    }

    /// <summary>The real dialogs: themed windows owned by the active window.</summary>
    public sealed class ThemedDialogs : IUserDialogs
    {
        public void Show(MessageKind kind, string title, string message)
        {
            using var dialog = new MessageDialog(kind, title, message, L.T("OK"), null);
            dialog.ShowDialog(Form.ActiveForm);
        }

        public bool Confirm(string title, string message, string confirmText, bool destructive = false)
        {
            using var dialog = new MessageDialog(destructive ? MessageKind.Warning : MessageKind.Info, title, message,
                confirmText, L.T("Cancel"), destructive);
            return dialog.ShowDialog(Form.ActiveForm) == DialogResult.OK;
        }

        public void ShowSaveSummary(SaveSummary summary)
        {
            using var dialog = new SaveSummaryDialog(summary);
            dialog.ShowDialog(Form.ActiveForm);
        }
    }

    /// <summary>Base of the application's dialogs: DPI scaling and theme colours.</summary>
    public class DialogForm : Form
    {
        public DialogForm()
        {
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96F, 96F);
            Font = Theme.Body;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MinimizeBox = false;
            MaximizeBox = false;
            KeyPreview = true;
            Icon = Logo.LoadIcon() ?? Icon;     // the application icon, not the default WinForms one
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.Apply(this);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape && CancelButton == null)
            {
                DialogResult = DialogResult.Cancel;
                Close();
            }
            base.OnKeyDown(e);
        }
    }

    /// <summary>Information, success, warning, error or confirmation message.</summary>
    public sealed class MessageDialog : DialogForm
    {
        public MessageDialog(MessageKind kind, string title, string message, string okText, string? cancelText, bool destructive = false)
        {
            Text = title;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(24, 20, 24, 16);

            var layout = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, RowCount = 3 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var icon = new TextLabel(Glyphs.For(kind), TextStyle.Heading)
            {
                Font = Theme.IconsLarge ?? Theme.Heading,
                Colour = p => p.ColorFor(kind),
                Margin = new Padding(0, 2, 16, 0)
            };
            var heading = new TextLabel(title, TextStyle.Heading) { Margin = new Padding(0, 0, 0, 8) };
            Message = new TextLabel(message, TextStyle.Body) { MaximumSize = new Size(380, 0), Margin = new Padding(0, 0, 0, 20) };

            var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0), WrapContents = false };
            var ok = new AppButton(okText, destructive ? ButtonKind.Danger : ButtonKind.Primary) { DialogResult = DialogResult.OK, Margin = new Padding(8, 0, 0, 0) };
            buttons.Controls.Add(ok);
            if (cancelText != null)
            {
                var cancel = new AppButton(cancelText, ButtonKind.Secondary) { DialogResult = DialogResult.Cancel, Margin = new Padding(8, 0, 0, 0) };
                buttons.Controls.Add(cancel);
                CancelButton = cancel;
            }
            else
            {
                CancelButton = ok;
            }
            AcceptButton = cancelText == null ? ok : null;

            layout.Controls.Add(icon, 0, 0);
            layout.SetRowSpan(icon, 2);
            layout.Controls.Add(heading, 1, 0);
            layout.Controls.Add(Message, 1, 1);
            layout.Controls.Add(buttons, 0, 2);
            layout.SetColumnSpan(buttons, 2);
            Controls.Add(layout);

            // The safe choice ("Cancel") has the focus, so Enter never confirms a delete by accident.
            ActiveControl = (Control)CancelButton;
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            Message.MaximumSize = new Size(LogicalToDeviceUnits(380), 0);
        }

        public TextLabel Message { get; }
    }

    /// <summary>One window that lists every notification sent by a save (instead of one window per student).</summary>
    public sealed class SaveSummaryDialog : DialogForm
    {
        public SaveSummaryDialog(SaveSummary summary)
        {
            var result = summary.Result;
            Text = L.T("Attendance Saved");
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = true;
            // Sizes in 96-DPI units, scaled in OnLoad: at 150 % the texts grow, so the window must grow too.
            Size = new Size(760, 600);
            MinimumSize = new Size(560, 460);
            Padding = new Padding(20);

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6 };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));     // long texts wrap instead of widening the window
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            root.Controls.Add(new TextLabel(L.T("Attendance saved"), TextStyle.Title) { Margin = new Padding(0, 0, 0, 2) });
            root.Controls.Add(new TextLabel(
                $"{summary.CourseName} · {NotificationText.Date(summary.Date)} · {L.Plural(result.SavedRecords, "{0} record", "{0} records")} · " +
                L.F("{0} present, {1} absent, {2} excused", summary.Present, summary.Absent, summary.Excused),
                TextStyle.Muted, wrap: true) { Margin = new Padding(0, 0, 0, 12) });

            Headline = new TextLabel(NotificationText.Headline(result), TextStyle.Strong, wrap: true) { Margin = new Padding(0, 0, 0, 8) };
            root.Controls.Add(Headline);

            var alertText = result.InstructorAlert is InstructorAlert alert
                ? NotificationText.InstructorAlert(alert)
                : L.T("No instructor alert for this lesson.");
            AlertLine = new TextLabel(alertText, TextStyle.Body, wrap: true)
            {
                Margin = new Padding(0, 0, 0, 12),
                Colour = p => result.InstructorAlerted ? p.Warning : p.TextMuted
            };
            root.Controls.Add(AlertLine);

            var card = new Card { Dock = DockStyle.Fill, Padding = new Padding(12) };
            Grid = new AppGrid { EmptyText = L.T("No SMS messages were needed for this save.") };
            Grid.AddText("Number", L.T("Number"), nameof(StudentAbsenceNotice.StudentNumber), fit: true);
            Grid.AddText("Name", L.T("Full name"), nameof(StudentAbsenceNotice.FullName), fit: true);
            Grid.AddText("Absences", L.T("Absences"), nameof(StudentAbsenceNotice.Absences), align: DataGridViewContentAlignment.MiddleCenter, fit: true);
            var message = Grid.AddText("Message", L.T("Simulated SMS"), nameof(StudentAbsenceNotice.Message), 100, 180);
            message.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            Grid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCellsExceptHeaders;
            Grid.DataSource = result.Notices.ToList();
            card.Controls.Add(Grid);
            root.Controls.Add(card);

            var footer = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Margin = new Padding(0, 12, 0, 0) };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            footer.Controls.Add(new TextLabel(L.T("SMS sending is simulated: no real messages were sent."), TextStyle.Small, wrap: true)
            { Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0, 0, 12, 0) }, 0, 0);
            var close = new AppButton(L.T("Close"), ButtonKind.Primary) { DialogResult = DialogResult.OK, Margin = new Padding(0), Anchor = AnchorStyles.Right };
            footer.Controls.Add(close, 1, 0);
            root.Controls.Add(footer);

            AcceptButton = close;
            CancelButton = close;
            Controls.Add(root);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            if (DeviceDpi != 96)
            {
                MinimumSize = LogicalToDeviceUnits(new Size(560, 460));
                Size = LogicalToDeviceUnits(new Size(760, 600));
                if (Owner != null) CenterToParent();
            }
        }

        public TextLabel Headline { get; }
        public TextLabel AlertLine { get; }
        public AppGrid Grid { get; }
    }
}
