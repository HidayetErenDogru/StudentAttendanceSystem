using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Services;

namespace StudentAttendanceSystem.Forms
{
    /// <summary>One audit entry as shown in the grid.</summary>
    public sealed record AuditLogRow(long AuditID, string Time, string User, string Action, string Outcome, string Record, string Details);

    /// <summary>
    /// The audit log (administrators only): search and filter by date, user, action and outcome.
    /// Read only: the application offers no way to change or delete an entry.
    /// </summary>
    public sealed class AuditLogPage : Page
    {
        public const string AllUsers = "All users";
        public const string AllActions = "All actions";
        public const string AllOutcomes = "All outcomes";
        public const string NoUser = "(not signed in)";

        private readonly AuditLogService _audit;
        private bool _suppress;

        public InputBox Search { get; }
        public AppComboBox User { get; }
        public AppComboBox ActionFilter { get; }
        public AppComboBox Outcome { get; }
        public CheckBox UseFrom { get; }
        public DateTimePicker From { get; }
        public CheckBox UseTo { get; }
        public DateTimePicker To { get; }
        public TextLabel Count { get; }
        public AppGrid Grid { get; }
        public AppButton Verify { get; }

        public IReadOnlyList<AuditLogRow> Shown => (Grid.DataSource as List<AuditLogRow>) ?? new List<AuditLogRow>();

        public AuditLogPage(AuditLogService audit, IUserDialogs dialogs, DatabaseSecurityService? security = null)
            : base(PageKey.AuditLog, "Audit Log", "Who did what and when. Entries can not be changed or deleted; times are in UTC.", dialogs)
        {
            _audit = audit ?? throw new ArgumentNullException(nameof(audit));

            Search = new InputBox("Search the log", Glyphs.Search) { Width = 260, Margin = new Padding(0, 0, 16, 8) };

            User = Combo(200, "User");
            ActionFilter = Combo(220, "Action");
            ActionFilter.Items.Add(AllActions);
            foreach (var action in Enum.GetValues<AuditAction>()) ActionFilter.Items.Add(new ActionItem(action));
            ActionFilter.SelectedIndex = 0;
            Outcome = Combo(150, "Outcome");
            Outcome.Items.Add(AllOutcomes);
            foreach (var outcome in Enum.GetValues<AuditOutcome>()) Outcome.Items.Add(outcome);
            Outcome.SelectedIndex = 0;

            UseFrom = new CheckBox { Text = "From", AutoSize = true, Margin = new Padding(0, 8, 4, 8), Font = Theme.Body, AccessibleName = "Filter from date (UTC)" };
            From = DatePicker("From date (UTC)");
            UseTo = new CheckBox { Text = "To", AutoSize = true, Margin = new Padding(0, 8, 4, 8), Font = Theme.Body, AccessibleName = "Filter to date (UTC)" };
            To = DatePicker("To date (UTC)");

            var clear = new AppButton("Clear filters", ButtonKind.Ghost);
            clear.Click += (s, e) => ClearFilters();
            Count = new TextLabel("", TextStyle.Strong) { Margin = new Padding(0, 0, 0, 8) };

            Grid = new AppGrid { StatusColumn = "Outcome", EmptyText = "No entries match the filters." };
            Grid.AddText("Time", "Time (UTC)", nameof(AuditLogRow.Time), fit: true);
            Grid.AddText("User", "User", nameof(AuditLogRow.User), fit: true);
            Grid.AddText("Action", "Action", nameof(AuditLogRow.Action), fit: true);
            Grid.AddText("Outcome", "Result", nameof(AuditLogRow.Outcome), fit: true);
            Grid.AddText("Record", "Record", nameof(AuditLogRow.Record), fit: true);
            Grid.AddText("Details", "Details", nameof(AuditLogRow.Details), 100, 160);

            var content = new TableLayoutPanel { ColumnCount = 1, RowCount = 4 };
            content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            content.Controls.Add(Toolbar(Search, User, ActionFilter, Outcome), 0, 0);
            content.Controls.Add(Toolbar(InlineLabel("Date (UTC)"), UseFrom, From, UseTo, To, clear), 0, 1);
            content.Controls.Add(Count, 0, 2);
            content.Controls.Add(Grid, 0, 3);

            Verify = new AppButton("Verify integrity", ButtonKind.Secondary, Glyphs.Lock);
            Verify.Click += (s, e) => VerifyIntegrity();
            var refresh = new AppButton("Refresh", ButtonKind.Secondary, Glyphs.Refresh);
            refresh.Click += (s, e) => OnNavigatedTo(null);
            if (security?.CanManage == true)
            {
                RecoveryKeyButton = new AppButton("Recovery key", ButtonKind.Secondary, Glyphs.Lock);
                RecoveryKeyButton.Click += (s, e) => ShowRecoveryKey(security);
                Actions.Controls.Add(RecoveryKeyButton);
            }
            Actions.Controls.Add(Verify);
            Actions.Controls.Add(refresh);

            Body.Controls.Add(CardWith(null, content));

            // Filters react only once every control exists and has its first value: setting
            // SelectedIndex above raises SelectedIndexChanged, which must not reach LoadEntries
            // while the page is half built. The first load happens in OnNavigatedTo.
            WireFilterEvents();
        }

        public override void OnNavigatedTo(object? argument)
        {
            string? selected = User.SelectedIndex > 0 ? User.SelectedItem as string : null;
            List<string> names = new();
            TryRun("Could not load the audit log", "The list of users could not be read.", () => names = _audit.GetUserNames());

            _suppress = true;
            User.Items.Clear();
            User.Items.Add(AllUsers);
            foreach (var name in names) User.Items.Add(name);
            int index = selected == null ? 0 : User.Items.IndexOf(selected);
            User.SelectedIndex = index > 0 ? index : 0;
            _suppress = false;
            LoadEntries();
        }

        private void ClearFilters()
        {
            _suppress = true;
            Search.Value = "";
            User.SelectedIndex = 0;
            ActionFilter.SelectedIndex = 0;
            Outcome.SelectedIndex = 0;
            UseFrom.Checked = false;
            UseTo.Checked = false;
            _suppress = false;
            LoadEntries();
        }

        /// <summary>Reads the newest entries that match the filters (the database does the filtering).</summary>
        public void LoadEntries()
        {
            if (_suppress) return;
            var query = new AuditQuery(
                UseFrom.Checked ? From.Value.Date : null,
                UseTo.Checked ? To.Value.Date : null,
                User.SelectedIndex > 0 ? User.SelectedItem as string : null,
                (ActionFilter.SelectedItem as ActionItem)?.Action,
                Outcome.SelectedItem is AuditOutcome outcome ? outcome : null,
                Search.Value);

            AuditSearchResult result = new([], 0);
            if (!TryRun("Could not load the audit log", "The audit entries could not be read from the database.",
                    () => result = _audit.Search(query)))
                result = new([], 0);

            Grid.DataSource = result.Entries.Select(ToRow).ToList();
            Grid.ClearSelection();
            Count.Text = result.IsTruncated
                ? $"Showing the newest {result.Entries.Count:N0} of {result.TotalCount:N0} entries. Narrow the filters to see older ones."
                : $"{result.TotalCount:N0} {NotificationText.Plural(result.TotalCount, "entry", "entries")}";
        }

        /// <summary>Shown only to administrators; null otherwise.</summary>
        public AppButton? RecoveryKeyButton { get; }

        /// <summary>Shows the recovery key; replaceable in tests. Returns true when the administrator confirmed storing it.</summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public Func<IWin32Window, string, bool> PresentRecoveryKey { get; set; } = (owner, key) =>
        {
            using var form = new DatabaseRecoveryKeyForm(key, firstTime: false);
            return form.ShowDialog(owner) == DialogResult.OK;
        };

        private void ShowRecoveryKey(DatabaseSecurityService security)
        {
            string? key = null;
            if (!TryRun("Could not show the recovery key", "The database key could not be read.", () => key = security.RevealRecoveryKey()) || key == null)
                return;
            if (PresentRecoveryKey(FindForm() ?? (IWin32Window)this, key))
                TryRun("Could not save the confirmation", "The key file could not be updated.", security.ConfirmRecoveryKeyStored);
            OnNavigatedTo(null);    // the new audit entries
        }

        private void VerifyIntegrity()
        {
            AuditIntegrityResult? result = null;
            if (!TryRun("Could not check the audit log", "The audit entries could not be read from the database.",
                    () => result = _audit.VerifyIntegrity()) || result == null)
                return;

            if (result.IsIntact)
                Dialogs.Show(MessageKind.Success, "Audit log intact", result.Message + " No entry was changed, inserted or removed outside the application.");
            else
                Dialogs.Show(MessageKind.Error, "Audit log changed",
                    result.Message + "\n\nThe database file was edited directly. Restore it from a backup and find out who had access to it.");
            LoadEntries();
        }

        public static AuditLogRow ToRow(AuditEntry e) => new(
            e.AuditID,
            e.OccurredAtUtc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            e.UserName ?? NoUser,
            ActionText(e.Action),
            e.Outcome.ToString(),
            e.Record,
            e.Details ?? "");

        /// <summary>"StudentCreated" → "Student created".</summary>
        public static string ActionText(AuditAction action)
        {
            string name = action.ToString();
            var text = new StringBuilder(name.Length + 4);
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                if (i > 0 && char.IsUpper(c)) text.Append(' ').Append(char.ToLowerInvariant(c));
                else text.Append(c);
            }
            return text.ToString();
        }

        private static AppComboBox Combo(int width, string name) =>
            new() { Width = width, Margin = new Padding(0, 0, 16, 8), AccessibleName = name };

        private void WireFilterEvents()
        {
            Search.Box.TextChanged += (s, e) => LoadEntries();
            User.SelectedIndexChanged += (s, e) => LoadEntries();
            ActionFilter.SelectedIndexChanged += (s, e) => LoadEntries();
            Outcome.SelectedIndexChanged += (s, e) => LoadEntries();
            UseFrom.CheckedChanged += (s, e) => { From.Enabled = UseFrom.Checked; LoadEntries(); };
            UseTo.CheckedChanged += (s, e) => { To.Enabled = UseTo.Checked; LoadEntries(); };
            From.ValueChanged += (s, e) => { if (UseFrom.Checked) LoadEntries(); };
            To.ValueChanged += (s, e) => { if (UseTo.Checked) LoadEntries(); };
        }

        private static DateTimePicker DatePicker(string name) => new()
        {
            Format = DateTimePickerFormat.Custom,
            CustomFormat = "yyyy-MM-dd",
            Width = 130,
            Font = Theme.Body,
            Enabled = false,
            Margin = new Padding(0, 4, 16, 8),
            Value = DateTime.UtcNow.Date,
            AccessibleName = name
        };

        /// <summary>An action in the filter list, shown as readable text.</summary>
        private sealed record ActionItem(AuditAction Action)
        {
            public override string ToString() => ActionText(Action);
        }
    }
}
