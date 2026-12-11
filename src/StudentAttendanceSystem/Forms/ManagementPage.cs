using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using StudentAttendanceSystem.Services;

namespace StudentAttendanceSystem.Forms
{
    /// <summary>One input of the editor panel of a management page.</summary>
    public sealed record EditorField<T>(string Label, bool Required, Func<T, string?> Read, string Placeholder = "");

    /// <summary>
    /// Shared layout and behaviour of the Students and Courses pages: a searchable list on the
    /// left, an editor on the right, inline validation, confirmation before deleting and before
    /// losing unsaved changes.
    /// </summary>
    public abstract class ManagementPage<T> : Page where T : class
    {
        private readonly List<EditorField<T>> _fields;
        private readonly AppComboBox? _filter;
        private List<T> _all = new();
        private string[] _loadedValues = Array.Empty<string>();
        private bool _suppressSelection;
        private readonly TextLabel _requiredNote;

        protected ManagementPage(PageKey key, string title, string subtitle, IUserDialogs dialogs,
            string noun, IEnumerable<EditorField<T>> fields, string searchPlaceholder, string? filterAllText = null)
            : base(key, title, subtitle, dialogs)
        {
            Noun = noun;
            _fields = fields.ToList();

            NewButton = new AppButton($"New {noun}", ButtonKind.Primary, Glyphs.Add);
            NewButton.Click += (s, e) => StartNew();
            Actions.Controls.Add(NewButton);

            // ---- list ------------------------------------------------------------------------
            Search = new InputBox(searchPlaceholder, Glyphs.Search) { Width = 300, Margin = new Padding(0, 0, 12, 8) };
            Search.Box.TextChanged += (s, e) => ApplyFilter();
            Count = new TextLabel("", TextStyle.Muted) { Margin = new Padding(0, 9, 0, 8) };

            var toolbarControls = new List<Control> { Search };
            if (filterAllText != null)
            {
                _filter = new AppComboBox { Width = 220, Margin = new Padding(0, 0, 12, 8) };
                _filter.SelectedIndexChanged += (s, e) => ApplyFilter();
                toolbarControls.Add(_filter);
                FilterAllText = filterAllText;
            }
            toolbarControls.Add(Count);

            Grid = new AppGrid { EmptyText = $"No {noun}s found." };
            AddColumns(Grid);
            Grid.SelectionChanged += Grid_SelectionChanged;

            var listContent = new TableLayoutPanel { ColumnCount = 1, RowCount = 2 };
            listContent.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            listContent.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            listContent.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var toolbar = Toolbar(toolbarControls.ToArray());
            // On narrow windows the search box shrinks to the card instead of sticking out of it.
            toolbar.SizeChanged += (s, e) =>
            {
                int width = Math.Min(LogicalToDeviceUnits(300), Math.Max(LogicalToDeviceUnits(120), toolbar.ClientSize.Width - Search.Margin.Horizontal));
                if (Search.Width != width) Search.Width = width;
                // The table row must be as tall as the wrapped toolbar, or the last line is hidden.
                int height = WrappedHeight(toolbar) + toolbar.Margin.Vertical;
                var row = listContent.RowStyles[0];
                if (row.SizeType == SizeType.Absolute && (int)row.Height == height) return;
                // Applied after the current layout pass; a change made during it would be ignored.
                void Apply()
                {
                    row.SizeType = SizeType.Absolute;
                    row.Height = height;
                    listContent.PerformLayout();
                }
                if (listContent.IsHandleCreated) listContent.BeginInvoke((Action)Apply); else Apply();
            };
            listContent.Controls.Add(toolbar, 0, 0);
            listContent.Controls.Add(Grid, 0, 1);
            var listCard = CardWith(null, listContent);
            listCard.Margin = new Padding(0, 0, 16, 0);

            // ---- editor ----------------------------------------------------------------------
            EditorTitle = new TextLabel("", TextStyle.Heading) { Margin = new Padding(0, 0, 0, 2) };
            EditorHint = new TextLabel("", TextStyle.Muted, wrap: true) { Margin = new Padding(0, 0, 0, 14) };
            Errors = new TextLabel("", TextStyle.Body, wrap: true) { Colour = p => p.Danger, Visible = false, Margin = new Padding(0, 0, 0, 12) };

            // Only vertical scrolling; room is kept for the scroll bar so the inputs are never cut off.
            var editor = new TableLayoutPanel { ColumnCount = 1, Padding = new Padding(0, 0, SystemInformation.VerticalScrollBarWidth + 2, 0) };
            editor.HorizontalScroll.Maximum = 0;
            editor.HorizontalScroll.Enabled = false;
            editor.HorizontalScroll.Visible = false;
            editor.AutoScroll = true;
            editor.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            DeleteButton = new AppButton("Delete", ButtonKind.DangerGhost, Glyphs.Delete) { Anchor = AnchorStyles.Right | AnchorStyles.Top, Margin = new Padding(8, 0, 0, 0) };
            DeleteButton.Click += (s, e) => DeleteSelected();
            var titleRow = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0) };
            titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            EditorTitle.Anchor = AnchorStyles.Left;
            titleRow.Controls.Add(EditorTitle, 0, 0);
            titleRow.Controls.Add(DeleteButton, 1, 0);
            editor.Controls.Add(titleRow);
            editor.Controls.Add(EditorHint);

            Inputs = new List<InputBox>();
            foreach (var field in _fields)
            {
                editor.Controls.Add(FieldLabel(field.Label, field.Required));
                var input = new InputBox(field.Placeholder) { Anchor = AnchorStyles.Left | AnchorStyles.Right, AccessibleName = field.Label };
                input.Box.AccessibleName = field.Label;
                input.Box.KeyDown += Input_KeyDown;
                Inputs.Add(input);
                editor.Controls.Add(input);
            }
            editor.Controls.Add(Errors);

            SaveButton = new AppButton("Save", ButtonKind.Primary, Glyphs.Save);
            SaveButton.Click += (s, e) => SaveEditor();
            CancelButton = new AppButton("Clear", ButtonKind.Secondary);
            CancelButton.Click += (s, e) => CancelEditing();
            EditorButtons = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Dock = DockStyle.Fill, Margin = new Padding(0, 4, 0, 0) };
            EditorButtons.Controls.AddRange(new Control[] { SaveButton, CancelButton });
            _requiredNote = new TextLabel("* Required", TextStyle.Small) { Margin = new Padding(0, 0, 0, 4) };
            editor.Controls.Add(_requiredNote);

            // The fields scroll on small windows; the buttons stay visible below them.
            var editorLayout = new TableLayoutPanel { ColumnCount = 1, RowCount = 2 };
            editorLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            editorLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            editorLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            editor.Dock = DockStyle.Fill;
            editor.Margin = new Padding(0);
            editorLayout.Controls.Add(editor, 0, 0);
            EditorButtons.Margin = new Padding(0, 12, 0, 0);
            editorLayout.Controls.Add(EditorButtons, 0, 1);

            var editorCard = CardWith(null, editorLayout);

            var columns = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
            columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            columns.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 360));
            columns.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            columns.Controls.Add(listCard, 0, 0);
            columns.Controls.Add(editorCard, 1, 0);
            Body.Controls.Add(columns);

            ShowInEditor(null);
        }

        /// <summary>Height of a wrapping row of controls at its current width (the same line breaks as the flow layout).</summary>
        internal static int WrappedHeight(FlowLayoutPanel panel)
        {
            int width = panel.ClientSize.Width - panel.Padding.Horizontal;
            int x = 0, rowHeight = 0, total = 0;
            foreach (Control c in panel.Controls)
            {
                if (!c.Visible) continue;
                var size = c.AutoSize ? c.GetPreferredSize(System.Drawing.Size.Empty) : c.Size;
                int w = size.Width + c.Margin.Horizontal, h = size.Height + c.Margin.Vertical;
                if (x > 0 && x + w > width)
                {
                    total += rowHeight;
                    x = 0;
                    rowHeight = 0;
                }
                x += w;
                rowHeight = Math.Max(rowHeight, h);
            }
            return total + rowHeight + panel.Padding.Vertical;
        }

        // ---- what a concrete page provides -----------------------------------------------------

        protected string Noun { get; }
        protected string? FilterAllText { get; }

        protected abstract List<T> LoadAll();
        protected abstract int IdOf(T item);
        protected abstract string DisplayName(T item);
        protected abstract string?[] SearchFields(T item);
        protected abstract void AddColumns(AppGrid grid);
        /// <summary>Builds the item from the editor values (in the order of the fields).</summary>
        protected abstract T Build(int id, IReadOnlyList<string> values);
        protected abstract ServiceResult AddItem(T item);
        protected abstract ServiceResult UpdateItem(T item);
        protected abstract ServiceResult DeleteItem(int id);
        protected abstract int CountAttendance(int id);
        /// <summary>Value used by the optional filter drop-down.</summary>
        protected virtual string? FilterValue(T item) => null;
        /// <summary>Called after the editor switched to an item (or to "new" with null).</summary>
        protected virtual void OnEditorChanged(T? item) { }

        // ---- controls (public for the UI tests) ------------------------------------------------

        public AppGrid Grid { get; }
        public InputBox Search { get; }
        public AppComboBox? Filter => _filter;
        public TextLabel Count { get; }
        public TextLabel EditorTitle { get; }
        public TextLabel EditorHint { get; }
        public TextLabel Errors { get; }
        public List<InputBox> Inputs { get; }
        public AppButton NewButton { get; }
        public AppButton SaveButton { get; }
        public AppButton CancelButton { get; }
        public AppButton DeleteButton { get; }
        protected FlowLayoutPanel EditorButtons { get; }

        /// <summary>True when the user may only look at the items (see <see cref="MakeReadOnly"/>).</summary>
        public bool IsReadOnly { get; private set; }

        /// <summary>
        /// Turns the page into a read-only view for users who may see the items but not change
        /// them. The services refuse changes anyway; this only hides what would be refused.
        /// </summary>
        protected void MakeReadOnly(string subtitle)
        {
            IsReadOnly = true;
            Subtitle.Text = subtitle;
            NewButton.Visible = false;
            SaveButton.Visible = false;
            CancelButton.Visible = false;
            // The note stays as the last row, so the free space goes below it and not between the fields.
            _requiredNote.Text = "Read only. Only an administrator can make changes.";
            foreach (var input in Inputs) input.Box.ReadOnly = true;
            ShowInEditor(Editing);
        }

        /// <summary>The item being edited, or null while adding a new one.</summary>
        public T? Editing { get; private set; }

        public IReadOnlyList<T> Shown => (Grid.DataSource as List<T>) ?? new List<T>();

        public bool IsDirty => !CurrentValues().SequenceEqual(_loadedValues);

        // ---- navigation ------------------------------------------------------------------------

        public override void OnNavigatedTo(object? argument)
        {
            Reload(Editing == null ? null : IdOf(Editing));
        }

        public override bool CanLeave()
        {
            if (!IsDirty || ConfirmDiscard($"this {Noun}"))
            {
                ShowInEditor(Editing == null ? null : _all.FirstOrDefault(i => IdOf(i) == IdOf(Editing)));
                return true;
            }
            return false;
        }

        // ---- list ------------------------------------------------------------------------------

        /// <summary>Reads the list again and keeps (or sets) the selection.</summary>
        protected void Reload(int? selectId = null)
        {
            if (!TryRun($"Could not load the {Noun}s", "The list could not be read from the database.", () => _all = LoadAll()))
                return;

            if (_filter != null)
            {
                string? selected = _filter.SelectedIndex > 0 ? _filter.SelectedItem as string : null;
                var values = _all.Select(FilterValue).Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!)
                    .Distinct(StringComparer.CurrentCultureIgnoreCase).OrderBy(v => v, StringComparer.CurrentCultureIgnoreCase).ToList();
                _suppressSelection = true;
                _filter.Items.Clear();
                _filter.Items.Add(FilterAllText!);
                foreach (var v in values) _filter.Items.Add(v);
                int index = selected == null ? 0 : _filter.Items.IndexOf(selected);
                _filter.SelectedIndex = index < 0 ? 0 : index;
                _suppressSelection = false;
            }

            ApplyFilter(selectId);
        }

        private void ApplyFilter(int? selectId = null)
        {
            string? filterValue = _filter != null && _filter.SelectedIndex > 0 ? _filter.SelectedItem as string : null;
            var shown = _all
                .Where(i => ListFilter.Matches(Search.Value, SearchFields(i)))
                .Where(i => filterValue == null || string.Equals(FilterValue(i), filterValue, StringComparison.CurrentCultureIgnoreCase))
                .ToList();

            _suppressSelection = true;
            Grid.DataSource = shown;
            Grid.ClearSelection();
            int? id = selectId ?? (Editing == null ? null : IdOf(Editing));
            if (id != null)
            {
                int index = shown.FindIndex(i => IdOf(i) == id);
                if (index >= 0)
                {
                    Grid.CurrentCell = Grid.Rows[index].Cells[Grid.Columns.GetFirstColumn(DataGridViewElementStates.Visible)!.Index];
                    Grid.Rows[index].Selected = true;
                }
            }
            _suppressSelection = false;

            bool filtered = shown.Count != _all.Count;
            Count.Text = filtered
                ? $"{shown.Count} of {_all.Count} {Noun}s"
                : $"{_all.Count} {NotificationText.Plural(_all.Count, Noun, Noun + "s")}";
            Grid.EmptyText = _all.Count == 0
                ? (IsReadOnly ? $"No {Noun}s to show yet." : $"No {Noun}s yet. Use \"New {Noun}\" to add the first one.")
                : $"No {Noun}s match the search.";
        }

        private void Grid_SelectionChanged(object? sender, EventArgs e)
        {
            if (_suppressSelection) return;
            if (Grid.CurrentRow?.DataBoundItem is not T item || !Grid.CurrentRow.Selected) return;
            if (Editing != null && IdOf(Editing) == IdOf(item)) return;
            SelectForEditing(item);
        }

        /// <summary>Opens an item in the editor (asks first if the editor has unsaved changes).</summary>
        public bool SelectForEditing(T item)
        {
            if (IsDirty && !ConfirmDiscard($"this {Noun}"))
            {
                ApplyFilter();                         // put the selection back
                return false;
            }
            ShowInEditor(item);
            if (Grid.DataSource is List<T> shown)
            {
                int index = shown.FindIndex(i => IdOf(i) == IdOf(item));
                if (index >= 0 && Grid.CurrentRow?.Index != index)
                {
                    _suppressSelection = true;
                    Grid.CurrentCell = Grid.Rows[index].Cells[Grid.Columns.GetFirstColumn(DataGridViewElementStates.Visible)!.Index];
                    _suppressSelection = false;
                }
            }
            return true;
        }

        // ---- editor ----------------------------------------------------------------------------

        private string[] CurrentValues() => Inputs.Select(i => i.Value.Trim()).ToArray();

        private void ShowInEditor(T? item)
        {
            Editing = item;
            for (int i = 0; i < _fields.Count; i++)
                Inputs[i].Value = item == null ? "" : _fields[i].Read(item) ?? "";
            _loadedValues = CurrentValues();

            if (IsReadOnly)
            {
                EditorTitle.Text = $"{Capitalized} details";
                EditorHint.Text = item == null
                    ? $"Select a {Noun} in the list to see the details."
                    : $"{DisplayName(item)}. You can view this {Noun} but not change it.";
            }
            else
            {
                EditorTitle.Text = item == null ? $"New {Noun}" : $"Edit {Noun}";
                EditorHint.Text = item == null
                    ? $"Fill in the details and select \"Add {Noun}\"."
                    : $"Editing {DisplayName(item)}. Select another row to switch, or \"New {Noun}\" to add one.";
            }
            SaveButton.Text = item == null ? $"Add {Noun}" : "Save changes";
            CancelButton.Text = item == null ? "Clear" : "Discard changes";
            DeleteButton.Visible = item != null && !IsReadOnly;
            HideErrors();
            OnEditorChanged(item);
            EditorButtons.PerformLayout();
        }

        private void HideErrors()
        {
            Errors.Text = "";
            Errors.Visible = false;
        }

        private void ShowErrors(IEnumerable<string> errors)
        {
            Errors.Text = string.Join(Environment.NewLine, errors);
            Errors.Visible = true;
        }

        public void StartNew()
        {
            if (IsReadOnly) return;
            if (Editing == null && !IsDirty) { Inputs[0].Box.Focus(); return; }
            if (IsDirty && !ConfirmDiscard($"this {Noun}")) return;
            _suppressSelection = true;
            Grid.ClearSelection();
            _suppressSelection = false;
            ShowInEditor(null);
            Inputs[0].Box.Focus();
        }

        private void CancelEditing()
        {
            if (Editing == null)
            {
                ShowInEditor(null);
            }
            else
            {
                ShowInEditor(_all.FirstOrDefault(i => IdOf(i) == IdOf(Editing)));
            }
            Inputs[0].Box.Focus();
        }

        private void Input_KeyDown(object? sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                SaveEditor();
            }
            else if (e.KeyCode == Keys.Escape && IsDirty)
            {
                e.SuppressKeyPress = true;
                CancelEditing();
            }
        }

        public void SaveEditor()
        {
            if (IsReadOnly) return;
            var item = Build(Editing == null ? 0 : IdOf(Editing), CurrentValues());
            bool adding = Editing == null;
            ServiceResult? result = null;
            if (!TryRun($"The {Noun} could not be saved", "Nothing was saved.", () => result = adding ? AddItem(item) : UpdateItem(item)))
                return;

            switch (result!.Status)
            {
                case ResultStatus.Success:
                    HideErrors();
                    if (adding)
                    {
                        string name = DisplayName(item);
                        _loadedValues = CurrentValues();
                        Reload();
                        ShowInEditor(null);
                        Notify(MessageKind.Success, $"{Capitalized} {name} was added.");
                        Inputs[0].Box.Focus();
                    }
                    else
                    {
                        int id = IdOf(item);
                        _loadedValues = CurrentValues();
                        Reload(id);
                        var saved = _all.FirstOrDefault(i => IdOf(i) == id);
                        ShowInEditor(saved);
                        Notify(MessageKind.Success, $"Changes to {DisplayName(saved ?? item)} were saved.");
                    }
                    break;

                case ResultStatus.ValidationFailed:
                case ResultStatus.Duplicate:
                    ShowErrors(result.Errors);           // keep the inputs so the user can fix them
                    FocusFirstProblem(result);
                    break;

                case ResultStatus.NotFound:
                    Dialogs.Show(MessageKind.Warning, $"{Capitalized} not found", result.Message);
                    _loadedValues = CurrentValues();
                    ShowInEditor(null);
                    Reload();
                    break;
            }
        }

        private void FocusFirstProblem(ServiceResult result)
        {
            for (int i = 0; i < _fields.Count; i++)
            {
                if (result.Status == ResultStatus.Duplicate && i == 0 || _fields[i].Required && Inputs[i].Value.Trim().Length == 0)
                {
                    Inputs[i].Box.Focus();
                    return;
                }
            }
        }

        public void DeleteSelected()
        {
            if (Editing == null || IsReadOnly) return;
            var item = Editing;
            int id = IdOf(item);
            int records = 0;
            if (!TryRun($"The {Noun} could not be deleted", "Nothing was deleted.", () => records = CountAttendance(id)))
                return;

            string details = records > 0
                ? $"{DisplayName(item)} has {records} attendance {NotificationText.Plural(records, "record", "records")}. " +
                  $"The {Noun}, these records, the enrollments and the notification history will be permanently deleted."
                : $"{DisplayName(item)} will be permanently deleted, together with any enrollments.";
            if (!Dialogs.Confirm($"Delete this {Noun}?", details + " This cannot be undone.", $"Delete {Noun}", destructive: true))
                return;

            ServiceResult? result = null;
            if (!TryRun($"The {Noun} could not be deleted", "Nothing was deleted.", () => result = DeleteItem(id)))
                return;

            _loadedValues = CurrentValues();
            if (result!.Succeeded)
                Notify(MessageKind.Success, $"{Capitalized} {DisplayName(item)} was deleted.");
            else
                Dialogs.Show(MessageKind.Warning, $"{Capitalized} not found", result.Message);
            ShowInEditor(null);
            Reload();
        }

        private string Capitalized => char.ToUpperInvariant(Noun[0]) + Noun[1..];
    }
}
