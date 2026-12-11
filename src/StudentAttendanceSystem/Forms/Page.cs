using System;
using System.Drawing;
using System.Windows.Forms;

using StudentAttendanceSystem.Localization;

namespace StudentAttendanceSystem.Forms
{
    public enum PageKey
    {
        Dashboard,
        Students,
        Courses,
        Enrollments,
        Attendance,
        History,
        Users,
        AuditLog,
        Backup,
        Notifications,
        Reports
    }

    /// <summary>A page asks the main window to show another page (optionally with an argument, e.g. a course ID).</summary>
    public sealed record NavigationRequest(PageKey Page, object? Argument = null);

    /// <summary>
    /// One screen of the application, shown in the content area of the main window:
    /// title, subtitle, action buttons, a message strip and the page body.
    /// </summary>
    public abstract class Page : UserControl
    {
        protected Page(PageKey key, string title, string subtitle, IUserDialogs dialogs)
        {
            Key = key;
            Title = title;
            Dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
            Dock = DockStyle.Fill;
            Padding = new Padding(28, 22, 28, 24);
            Font = Theme.Body;

            Body = new Panel { Dock = DockStyle.Fill };
            Toast = new Toast { Margin = new Padding(0) };

            var header = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, RowCount = 2, Padding = new Padding(0, 0, 0, 14) };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            header.Controls.Add(new TextLabel(title, TextStyle.Title) { Margin = new Padding(0, 0, 0, 2) }, 0, 0);
            Subtitle = new TextLabel(subtitle, TextStyle.Muted) { Margin = new Padding(0) };
            header.Controls.Add(Subtitle, 0, 1);
            Actions = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Anchor = AnchorStyles.Right | AnchorStyles.Top, Margin = new Padding(16, 4, 0, 0) };
            header.Controls.Add(Actions, 1, 0);
            header.SetRowSpan(Actions, 2);

            _header = header;

            // Docking runs from the last control added: header on top, then the message strip, then the body.
            Controls.Add(Body);
            Controls.Add(Toast);
            Controls.Add(header);
        }

        private readonly TableLayoutPanel _header;

        /// <summary>
        /// The subtitle wraps next to the action buttons instead of running under them. Its width
        /// is set from the page width before the page lays out its children, so the header is
        /// measured with the final subtitle height (also for a page that was hidden while the
        /// window changed size).
        /// </summary>
        private void FitSubtitle()
        {
            int width = ClientSize.Width - Padding.Horizontal - _header.Padding.Horizontal
                        - Actions.GetPreferredSize(Size.Empty).Width - Actions.Margin.Horizontal - LogicalToDeviceUnits(8);
            var size = new Size(Math.Max(LogicalToDeviceUnits(120), width), 0);
            if (Subtitle.MaximumSize != size)
            {
                Subtitle.MaximumSize = size;
                _header.PerformLayout();
            }
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            if (_header != null && Width > 0) FitSubtitle();
            base.OnLayout(e);
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (Visible) PerformLayout();
        }

        public PageKey Key { get; }
        public string Title { get; }
        public TextLabel Subtitle { get; }
        public Toast Toast { get; }
        protected IUserDialogs Dialogs { get; }
        protected FlowLayoutPanel Actions { get; }
        protected Panel Body { get; }

        public event EventHandler<NavigationRequest>? NavigationRequested;

        protected void RequestNavigation(PageKey page, object? argument = null) =>
            NavigationRequested?.Invoke(this, new NavigationRequest(page, argument));

        /// <summary>Called every time the page is shown, so it always shows the current data.</summary>
        public virtual void OnNavigatedTo(object? argument) { }

        /// <summary>Asked before another page is shown or the window closes; false keeps the user here.</summary>
        public virtual bool CanLeave() => true;

        protected void Notify(MessageKind kind, string message) => Toast.Show(kind, message);

        /// <summary>Runs an action and turns an unexpected error into a readable message.</summary>
        protected bool TryRun(string failureTitle, string consequence, Action action)
        {
            try
            {
                using (Busy()) action();
                return true;
            }
            catch (Exception ex)
            {
                Dialogs.Show(MessageKind.Error, failureTitle, consequence + "\n\n" + L.F("Details: {0}", ex.Message));
                return false;
            }
        }

        /// <summary>
        /// Shows the wait cursor until disposed. Saving, exporting and backing up run on the window's
        /// thread, so nothing else can change the data meanwhile; they take a few seconds at most even
        /// for a large school (see VolumeTests), and the cursor shows that the program is working.
        /// </summary>
        protected static IDisposable Busy()
        {
            var previous = Cursor.Current ?? Cursors.Default;
            Cursor.Current = Cursors.WaitCursor;
            return new RestoreCursor(previous);
        }

        private sealed class RestoreCursor(Cursor previous) : IDisposable
        {
            public void Dispose() => Cursor.Current = previous;
        }

        protected bool ConfirmDiscard(string what) =>
            Dialogs.Confirm(L.T("Discard unsaved changes?"),
                L.F("You have unsaved changes to {0}. If you continue, they will be lost.", what),
                L.T("Discard changes"), destructive: true);

        // ---- layout helpers shared by the pages ------------------------------------------------

        /// <summary>A card with an optional heading and a content control that fills it.</summary>
        protected static Card CardWith(string? heading, Control content, Control? headerExtra = null)
        {
            var card = new Card { Dock = DockStyle.Fill };
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, Margin = new Padding(0) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            if (heading != null)
                layout.Controls.Add(new TextLabel(heading, TextStyle.Heading) { Margin = new Padding(0, 0, 0, 10), Anchor = AnchorStyles.Left }, 0, 0);
            if (headerExtra != null)
            {
                headerExtra.Anchor = AnchorStyles.Right;
                layout.Controls.Add(headerExtra, 1, 0);
            }
            content.Dock = DockStyle.Fill;
            content.Margin = new Padding(0);
            layout.Controls.Add(content, 0, 1);
            layout.SetColumnSpan(content, 2);
            card.Controls.Add(layout);
            return card;
        }

        /// <summary>Row of controls that wraps to a new line instead of cutting anything off.</summary>
        protected static FlowLayoutPanel Toolbar(params Control[] controls)
        {
            var bar = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, Margin = new Padding(0, 0, 0, 8) };
            bar.Controls.AddRange(controls);
            return bar;
        }

        /// <summary>Caption above an input.</summary>
        protected static TextLabel FieldLabel(string text, bool required = false) =>
            new(required ? text + " *" : text, TextStyle.Strong) { Margin = new Padding(0, 0, 0, 4) };

        /// <summary>Caption on the left of an input in a toolbar.</summary>
        protected static TextLabel InlineLabel(string text) =>
            new(text, TextStyle.Muted) { Anchor = AnchorStyles.Left, Margin = new Padding(0, 9, 6, 8) };

        protected int Scale(int logical) => LogicalToDeviceUnits(logical);

        protected static Size Logical(int width, int height) => new(width, height);
    }
}
