using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using StudentAttendanceSystem.Localization;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Services;

namespace StudentAttendanceSystem.Forms
{
    /// <summary>A row of the outbox grid. Times are UTC.</summary>
    public sealed record OutboxRow(long OutboxID, string Created, string Type, string Recipient, string Course, string Lesson,
        string Status, string Attempts, string NextAttempt, string Error, string Message);

    /// <summary>
    /// The notification outbox (administrators only): what was sent, what waits for a retry and
    /// what failed. Failed messages can be retried, pending ones cancelled.
    /// </summary>
    public sealed class NotificationsPage : Page
    {
        public const string AllStatuses = "All statuses";

        private readonly NotificationService _notifications;
        private bool _loading;

        public AppComboBox StatusFilter { get; }
        public TextLabel SummaryLabel { get; }
        public AppGrid Grid { get; }
        public AppButton SendNow { get; }
        public AppButton RetrySelected { get; }
        public AppButton CancelSelected { get; }

        public IReadOnlyList<OutboxRow> Shown => (Grid.DataSource as List<OutboxRow>) ?? new List<OutboxRow>();

        public NotificationsPage(NotificationService notifications, IUserDialogs dialogs)
            : base(PageKey.Notifications, L.T("Notifications"),
                   L.T("SMS messages and instructor alerts (simulated). Messages that cannot be sent are retried automatically; times are in UTC."), dialogs)
        {
            _notifications = notifications ?? throw new ArgumentNullException(nameof(notifications));

            SendNow = new AppButton(L.T("Send now"), ButtonKind.Primary, Glyphs.Message);
            SendNow.Click += (s, e) => SendDueNow();
            var refresh = new AppButton(L.T("Refresh"), ButtonKind.Secondary, Glyphs.Refresh);
            refresh.Click += (s, e) => OnNavigatedTo(null);
            Actions.Controls.Add(SendNow);
            Actions.Controls.Add(refresh);

            StatusFilter = new AppComboBox { Width = 180, Margin = new Padding(0, 0, 16, 8), AccessibleName = L.T("Status") };
            StatusFilter.Items.Add(L.T(AllStatuses));
            foreach (var status in Enum.GetValues<OutboxStatus>()) StatusFilter.Items.Add(new Choice(status, L.T(status.ToString())));
            StatusFilter.SelectedIndex = 0;

            RetrySelected = new AppButton(L.T("Retry selected"), ButtonKind.Secondary) { Enabled = false };
            RetrySelected.Click += (s, e) => Act(retry: true);
            CancelSelected = new AppButton(L.T("Cancel selected"), ButtonKind.Secondary) { Enabled = false };
            CancelSelected.Click += (s, e) => Act(retry: false);
            SummaryLabel = new TextLabel("", TextStyle.Strong) { Margin = new Padding(0, 0, 0, 8) };

            Grid = new AppGrid { StatusColumn = "Status", EmptyText = L.T("No messages.") };
            Grid.AddText("Created", L.T("Created (UTC)"), nameof(OutboxRow.Created), fit: true);
            Grid.AddText("Type", L.T("Type"), nameof(OutboxRow.Type), fit: true);
            Grid.AddText("Recipient", L.T("Recipient"), nameof(OutboxRow.Recipient), fit: true);
            Grid.AddText("Course", L.T("Course"), nameof(OutboxRow.Course), fit: true);
            Grid.AddText("Lesson", L.T("Lesson"), nameof(OutboxRow.Lesson), fit: true);
            Grid.AddText("Status", L.T("Status"), nameof(OutboxRow.Status), fit: true);
            Grid.AddText("Attempts", L.T("Attempts"), nameof(OutboxRow.Attempts), fit: true, align: DataGridViewContentAlignment.MiddleRight);
            Grid.AddText("NextAttempt", L.T("Next attempt"), nameof(OutboxRow.NextAttempt), fit: true);
            Grid.AddText("Error", L.T("Last error"), nameof(OutboxRow.Error), 60, 120);
            Grid.AddText("Message", L.T("Message"), nameof(OutboxRow.Message), 100, 160);
            Grid.SelectionChanged += (s, e) => UpdateButtons();

            var content = new TableLayoutPanel { ColumnCount = 1, RowCount = 3 };
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            content.Controls.Add(Toolbar(StatusFilter, RetrySelected, CancelSelected), 0, 0);
            content.Controls.Add(SummaryLabel, 0, 1);
            content.Controls.Add(Grid, 0, 2);
            Body.Controls.Add(CardWith(null, content));

            // Wired last: setting SelectedIndex above must not load anything while the page is half built.
            StatusFilter.SelectedIndexChanged += (s, e) => { if (!_loading) OnNavigatedTo(null); };
        }

        public override void OnNavigatedTo(object? argument)
        {
            OutboxSummary? summary = null;
            IReadOnlyList<OutboxMessage>? messages = null;
            var status = StatusFilter.Selected as OutboxStatus?;
            if (!TryRun(L.T("Could not read the notifications"), L.T("The outbox could not be read from the database."), () =>
                {
                    summary = _notifications.Summary();
                    messages = _notifications.List(status);
                }) || summary == null || messages == null)
                return;

            SummaryLabel.Text = L.F("{0} waiting · {1} sent · {2} failed · {3} cancelled", summary.Waiting, summary.Sent, summary.Failed, summary.Cancelled) +
                                (messages.Count >= NotificationService.MaxResults ? " " + L.F("(newest {0} shown)", NotificationService.MaxResults) : "");
            _loading = true;
            try { Grid.DataSource = messages.Select(ToRow).ToList(); }
            finally { _loading = false; }
            UpdateButtons();
        }

        private static string Utc(DateTime? utc) => utc?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "";

        private static OutboxRow ToRow(OutboxMessage m) => new(
            m.OutboxID,
            Utc(m.CreatedUtc),
            m.Kind == NotificationKind.InstructorAlert ? L.T("Instructor alert") : "SMS",
            string.IsNullOrEmpty(m.RecipientName) || m.RecipientName == m.Recipient ? m.Recipient : $"{m.Recipient} ({m.RecipientName})",
            m.CourseName,
            m.AttendanceDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            m.Status.ToString(),
            m.Attempts.ToString(CultureInfo.InvariantCulture),
            m.Status is OutboxStatus.Pending ? Utc(m.NextAttemptUtc) : "",
            m.LastError ?? "",
            m.Body);

        private OutboxRow? SelectedRow() => Grid.CurrentRow?.DataBoundItem as OutboxRow;

        private void UpdateButtons()
        {
            var row = SelectedRow();
            RetrySelected.Enabled = row?.Status is nameof(OutboxStatus.Failed) or nameof(OutboxStatus.Cancelled);
            CancelSelected.Enabled = row?.Status is nameof(OutboxStatus.Pending) or nameof(OutboxStatus.Failed);
        }

        public void SendDueNow()
        {
            DispatchReport? report = null;
            if (!TryRun(L.T("Could not send"), L.T("The outbox could not be processed. Nothing was lost; it is tried again later."),
                    () => report = _notifications.SendDueNow()) || report == null)
                return;
            OnNavigatedTo(null);
            if (report.Attempted == 0)
                Notify(MessageKind.Info, L.T("Nothing is due: waiting messages are retried at their next attempt time."));
            else
                Notify(report.WillRetry + report.Failed == 0 ? MessageKind.Success : MessageKind.Warning,
                    L.F("{0} sent · {1} will be retried · {2} failed", report.Sent, report.WillRetry, report.Failed));
        }

        private void Act(bool retry)
        {
            if (SelectedRow() is not OutboxRow row) return;
            if (!retry && !Dialogs.Confirm(L.T("Cancel this message?"), L.F("\"{0}\" to {1} will not be sent. You can retry it later.", row.Message, row.Recipient), L.T("Cancel message")))
                return;
            ServiceResult? result = null;
            if (!TryRun(retry ? L.T("Could not retry") : L.T("Could not cancel"), L.T("The message is unchanged."),
                    () => result = retry ? _notifications.Retry(row.OutboxID) : _notifications.Cancel(row.OutboxID)) || result == null)
                return;
            if (!result.Succeeded)
                Dialogs.Show(MessageKind.Warning, retry ? L.T("Not retried") : L.T("Not cancelled"), result.Message);
            else if (retry)
                SendDueNow();
            else
            {
                OnNavigatedTo(null);
                Notify(MessageKind.Success, L.T("The message was cancelled."));
            }
        }
    }
}
