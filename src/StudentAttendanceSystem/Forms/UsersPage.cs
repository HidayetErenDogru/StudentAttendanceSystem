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
    /// <summary>One account in the user table.</summary>
    public sealed class UserRow
    {
        public UserRow(UserSummary user) => User = user;

        public UserSummary User { get; }
        public string DisplayName => User.DisplayName;
        public string UserName => User.UserName;
        public string Role => L.T(User.RoleText);
        public string Status => L.T(User.StatusText);
        public string LastSignIn => User.LastLoginAt is DateTime t
            ? t.ToLocalTime().ToString("dd MMM yyyy HH:mm", L.Culture)
            : L.T("Never");
    }

    /// <summary>One course in the assignment table of an instructor; the check box edits <see cref="Assigned"/>.</summary>
    public sealed class AssignmentRow
    {
        public AssignmentRow(CourseAssignment assignment)
        {
            Course = assignment.Course;
            Assigned = assignment.Assigned;
            OtherInstructor = assignment.OtherInstructor ?? "";
        }

        public Course Course { get; }
        public bool Assigned { get; set; }
        public string Code => Course.CourseCode ?? "";
        public string Name => Course.CourseName;
        public string OtherInstructor { get; }
    }

    /// <summary>
    /// User management for administrators: accounts and roles, temporary passwords, and the
    /// courses of each instructor. The rules (for example the last administrator) are enforced
    /// by <see cref="UserService"/>; this page shows its answers.
    /// </summary>
    public sealed class UsersPage : Page
    {
        public const string RoleInstructor = "Instructor";
        public const string RoleAdministrator = "Administrator";

        private readonly UserService _service;
        private readonly int _currentUserId;
        private List<UserSummary> _all = new();
        private List<AssignmentRow> _assignments = new();
        private HashSet<int> _loadedAssignments = new();
        private string[] _loadedValues = Array.Empty<string>();
        private bool _suppressSelection;
        private readonly TableLayoutPanel _left;

        public UsersPage(UserService service, int currentUserId, IUserDialogs dialogs)
            : base(PageKey.Users, L.T("Users"), L.T("Create accounts for administrators and instructors, reset passwords and choose the courses of each instructor."), dialogs)
        {
            _service = service ?? throw new ArgumentNullException(nameof(service));
            _currentUserId = currentUserId;

            NewButton = new AppButton(L.T("New user"), ButtonKind.Primary, Glyphs.Add);
            NewButton.Click += (s, e) => StartNew();
            Actions.Controls.Add(NewButton);

            // ---- user list -------------------------------------------------------------------
            Search = new InputBox(L.T("Search users"), Glyphs.Search) { Width = 240, Margin = new Padding(0, 0, 12, 8) };
            Search.Box.TextChanged += (s, e) => ApplyFilter();
            Count = new TextLabel("", TextStyle.Muted) { Margin = new Padding(0, 9, 0, 8) };

            Grid = new AppGrid { EmptyText = L.T("No users found.") };
            Grid.AddText("DisplayName", L.T("Full name"), nameof(UserRow.DisplayName), 50, 120);
            Grid.AddText("UserName", L.T("User name"), nameof(UserRow.UserName), 35, 100);
            Grid.AddText("Role", L.T("Role"), nameof(UserRow.Role), fit: true);
            Grid.AddText("Status", L.T("Status"), nameof(UserRow.Status), fit: true);
            Grid.AddText("LastSignIn", L.T("Last sign-in"), nameof(UserRow.LastSignIn), fit: true);
            Grid.SelectionChanged += Grid_SelectionChanged;

            var listContent = new TableLayoutPanel { ColumnCount = 1, RowCount = 2 };
            listContent.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            listContent.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            listContent.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            listContent.Controls.Add(Toolbar(Search, Count), 0, 0);
            listContent.Controls.Add(Grid, 0, 1);
            var listCard = CardWith(null, listContent);
            listCard.Margin = new Padding(0, 0, 0, 16);

            // ---- courses of the selected instructor ------------------------------------------
            CoursesHint = new TextLabel("", TextStyle.Muted, wrap: true) { Margin = new Padding(0, 0, 0, 8) };
            CoursesGrid = new AppGrid { ReadOnly = false, EmptyText = L.T("No courses yet. Add courses on the Courses page.") };
            CoursesGrid.Columns.Add(new DataGridViewCheckBoxColumn
            {
                Name = "Assigned",
                HeaderText = L.T("Assigned"),
                DataPropertyName = nameof(AssignmentRow.Assigned),
                AutoSizeMode = DataGridViewAutoSizeColumnMode.AllCells,
                SortMode = DataGridViewColumnSortMode.NotSortable
            });
            CoursesGrid.AddText("Code", L.T("Code"), nameof(AssignmentRow.Code), fit: true).ReadOnly = true;
            CoursesGrid.AddText("CourseName", L.T("Course name"), nameof(AssignmentRow.Name), 60, 140).ReadOnly = true;
            CoursesGrid.AddText("OtherInstructor", L.T("Now assigned to"), nameof(AssignmentRow.OtherInstructor), 40, 110).ReadOnly = true;
            CoursesGrid.CurrentCellDirtyStateChanged += (s, e) =>
            {
                if (CoursesGrid.IsCurrentCellDirty) CoursesGrid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            CoursesGrid.CellValueChanged += (s, e) => UpdateCourseState();

            SaveCoursesButton = new AppButton(L.T("Save courses"), ButtonKind.Secondary, Glyphs.Save) { Margin = new Padding(8, 0, 0, 8) };
            SaveCoursesButton.Click += (s, e) => SaveCourses();

            var coursesContent = new TableLayoutPanel { ColumnCount = 1, RowCount = 2 };
            coursesContent.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            coursesContent.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            coursesContent.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            coursesContent.Controls.Add(CoursesHint, 0, 0);
            coursesContent.Controls.Add(CoursesGrid, 0, 1);
            var coursesCard = CardWith(L.T("Courses of the instructor"), coursesContent, SaveCoursesButton);

            _left = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = new Padding(0, 0, 16, 0) };
            _left.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            _left.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
            _left.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
            _left.Controls.Add(listCard, 0, 0);
            _left.Controls.Add(coursesCard, 0, 1);

            // ---- account editor --------------------------------------------------------------
            EditorTitle = new TextLabel("", TextStyle.Heading) { Margin = new Padding(0, 0, 0, 2) };
            EditorHint = new TextLabel("", TextStyle.Muted, wrap: true) { Margin = new Padding(0, 0, 0, 14) };
            Errors = new TextLabel("", TextStyle.Body, wrap: true) { Colour = p => p.Danger, Visible = false, Margin = new Padding(0, 0, 0, 12) };
            DeleteButton = new AppButton(L.T("Delete"), ButtonKind.DangerGhost, Glyphs.Delete) { Anchor = AnchorStyles.Right | AnchorStyles.Top, Margin = new Padding(8, 0, 0, 0) };
            DeleteButton.Click += (s, e) => DeleteSelected();

            FullName = new InputBox(L.T("e.g. Dr. Jane Doe")) { Anchor = AnchorStyles.Left | AnchorStyles.Right, AccessibleName = L.T("Full name") };
            FullName.Box.MaxLength = 100;
            FullName.Box.AccessibleName = L.T("Full name");
            UserName = new InputBox(L.T("e.g. jane.doe")) { Anchor = AnchorStyles.Left | AnchorStyles.Right, AccessibleName = L.T("User name") };
            UserName.Box.MaxLength = 32;
            UserName.Box.AccessibleName = L.T("User name");
            Role = new AppComboBox { Anchor = AnchorStyles.Left | AnchorStyles.Right, AccessibleName = L.T("Role") };
            Role.Items.AddRange(new object[] { L.T(RoleInstructor), L.T(RoleAdministrator) });
            Role.SelectedIndex = 0;
            Active = new CheckBox { Text = L.T("Account is active (can sign in)"), AutoSize = true, Margin = new Padding(0, 0, 0, 12), Font = Theme.Body };
            foreach (var box in new[] { FullName.Box, UserName.Box }) box.KeyDown += Input_KeyDown;
            Role.SelectedIndexChanged += (s, e) => UpdateEditorState();
            Active.CheckedChanged += (s, e) => UpdateEditorState();
            FullName.Box.TextChanged += (s, e) => UpdateEditorState();
            UserName.Box.TextChanged += (s, e) => UpdateEditorState();

            var editor = new TableLayoutPanel { ColumnCount = 1, Padding = new Padding(0, 0, SystemInformation.VerticalScrollBarWidth + 2, 0) };
            editor.HorizontalScroll.Maximum = 0;
            editor.HorizontalScroll.Enabled = false;
            editor.HorizontalScroll.Visible = false;
            editor.AutoScroll = true;
            editor.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            var titleRow = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0) };
            titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            EditorTitle.Anchor = AnchorStyles.Left;
            titleRow.Controls.Add(EditorTitle, 0, 0);
            titleRow.Controls.Add(DeleteButton, 1, 0);
            editor.Controls.Add(titleRow);
            editor.Controls.Add(EditorHint);
            editor.Controls.Add(FieldLabel(L.T("Full name"), true));
            editor.Controls.Add(FullName);
            editor.Controls.Add(FieldLabel(L.T("User name"), true));
            editor.Controls.Add(UserName);
            editor.Controls.Add(new TextLabel(L.T("3 to 32 letters, digits, dots, hyphens or underscores."), TextStyle.Small, wrap: true) { Margin = new Padding(0, 0, 0, 12) });
            editor.Controls.Add(FieldLabel(L.T("Role"), true));
            editor.Controls.Add(Role);
            RoleHint = new TextLabel("", TextStyle.Small, wrap: true) { Margin = new Padding(0, 0, 0, 12) };
            editor.Controls.Add(RoleHint);
            editor.Controls.Add(Active);
            editor.Controls.Add(Errors);

            SaveButton = new AppButton(L.T("Create user"), ButtonKind.Primary, Glyphs.Save);
            SaveButton.Click += (s, e) => SaveEditor();
            ResetPasswordButton = new AppButton(L.T("Reset password"), ButtonKind.Secondary, Glyphs.Lock);
            ResetPasswordButton.Click += (s, e) => ResetPassword();
            CancelButton = new AppButton(L.T("Clear"), ButtonKind.Secondary);
            CancelButton.Click += (s, e) => ShowInEditor(Editing == null ? null : _all.FirstOrDefault(u => u.UserID == Editing.UserID));
            EditorButtons = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Dock = DockStyle.Fill, Margin = new Padding(0, 12, 0, 0) };
            EditorButtons.Controls.AddRange(new Control[] { SaveButton, CancelButton, ResetPasswordButton });

            var editorLayout = new TableLayoutPanel { ColumnCount = 1, RowCount = 2 };
            editorLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            editorLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            editorLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            editor.Dock = DockStyle.Fill;
            editor.Margin = new Padding(0);
            editorLayout.Controls.Add(editor, 0, 0);
            editorLayout.Controls.Add(EditorButtons, 0, 1);
            var editorCard = CardWith(null, editorLayout);

            var columns = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
            columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            columns.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 360));
            columns.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            columns.Controls.Add(_left, 0, 0);
            columns.Controls.Add(editorCard, 1, 0);
            Body.Controls.Add(columns);

            ShowInEditor(null);
        }

        // ---- controls (public for the UI tests) ------------------------------------------------

        public AppButton NewButton { get; }
        public InputBox Search { get; }
        public TextLabel Count { get; }
        public AppGrid Grid { get; }
        public TextLabel CoursesHint { get; }
        public AppGrid CoursesGrid { get; }
        public AppButton SaveCoursesButton { get; }
        public TextLabel EditorTitle { get; }
        public TextLabel EditorHint { get; }
        public TextLabel Errors { get; }
        public InputBox FullName { get; }
        public InputBox UserName { get; }
        public AppComboBox Role { get; }
        public TextLabel RoleHint { get; }
        public CheckBox Active { get; }
        public AppButton SaveButton { get; }
        public AppButton CancelButton { get; }
        public AppButton ResetPasswordButton { get; }
        public AppButton DeleteButton { get; }
        private FlowLayoutPanel EditorButtons { get; }

        /// <summary>The account being edited, or null while creating a new one.</summary>
        public UserSummary? Editing { get; private set; }

        public IReadOnlyList<UserRow> Shown => (Grid.DataSource as List<UserRow>) ?? new List<UserRow>();
        public IReadOnlyList<AssignmentRow> Assignments => _assignments;

        public bool IsEditorDirty => !CurrentValues().SequenceEqual(_loadedValues);
        public bool AreCoursesDirty => Editing != null && !CheckedCourses().SetEquals(_loadedAssignments);
        public bool IsDirty => IsEditorDirty || AreCoursesDirty;

        /// <summary>
        /// Shows a one-time temporary password (owner, user name, password). Replaceable in tests.
        /// The password is not kept anywhere after the window closes.
        /// </summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public Action<IWin32Window, string, string> ShowTemporaryPassword { get; set; } = (owner, userName, password) =>
        {
            using var form = new RecoveryCodeForm(password, L.T("Temporary password"),
                L.F("Give this temporary password to {0} in person or over a secure channel. It is shown only now, and it must be changed at the first sign-in.", userName),
                L.T("I have noted the temporary password"), L.T("Temporary password"));
            form.ShowDialog(owner);
        };

        // ---- navigation ------------------------------------------------------------------------

        public override void OnNavigatedTo(object? argument) => Reload(Editing?.UserID);

        public override bool CanLeave()
        {
            if (!IsDirty || ConfirmDiscard(L.T("this user")))
            {
                ShowInEditor(Editing == null ? null : _all.FirstOrDefault(u => u.UserID == Editing.UserID));
                return true;
            }
            return false;
        }

        // ---- list ------------------------------------------------------------------------------

        private void Reload(int? selectId = null)
        {
            if (!TryRun(L.T("Could not load the users"), L.T("The user list could not be read from the database."), () => _all = _service.GetAll()))
                return;
            ApplyFilter(selectId);
            if (selectId != null && Editing != null && Editing.UserID == selectId)
                Editing = _all.FirstOrDefault(u => u.UserID == selectId);
        }

        private void ApplyFilter(int? selectId = null)
        {
            var shown = _all
                .Where(u => ListFilter.Matches(Search.Value, new[] { u.DisplayName, u.UserName, L.T(u.RoleText), L.T(u.StatusText) }))
                .Select(u => new UserRow(u))
                .ToList();

            _suppressSelection = true;
            Grid.DataSource = shown;
            Grid.ClearSelection();
            int? id = selectId ?? Editing?.UserID;
            int index = id == null ? -1 : shown.FindIndex(r => r.User.UserID == id);
            if (index >= 0)
            {
                Grid.CurrentCell = Grid.Rows[index].Cells[0];
                Grid.Rows[index].Selected = true;
            }
            _suppressSelection = false;

            Count.Text = shown.Count != _all.Count
                ? L.F("{0} of {1} users", shown.Count, _all.Count)
                : L.Plural(_all.Count, "{0} user", "{0} users");
            Grid.EmptyText = L.T("No users match the search.");
        }

        private void Grid_SelectionChanged(object? sender, EventArgs e)
        {
            if (_suppressSelection) return;
            if (Grid.CurrentRow?.DataBoundItem is not UserRow row || !Grid.CurrentRow.Selected) return;
            if (Editing != null && Editing.UserID == row.User.UserID) return;
            SelectForEditing(row.User);
        }

        /// <summary>Opens an account in the editor (asks first if there are unsaved changes).</summary>
        public bool SelectForEditing(UserSummary user)
        {
            if (IsDirty && !ConfirmDiscard(L.T("this user")))
            {
                ApplyFilter();
                return false;
            }
            ShowInEditor(user);
            ApplyFilter(user.UserID);
            return true;
        }

        public void StartNew()
        {
            if (IsDirty && !ConfirmDiscard(L.T("this user"))) return;
            _suppressSelection = true;
            Grid.ClearSelection();
            _suppressSelection = false;
            ShowInEditor(null);
            FullName.Box.Focus();
        }

        // ---- editor ----------------------------------------------------------------------------

        private UserRole SelectedRole => Role.SelectedIndex == 1 ? UserRole.Admin : UserRole.Instructor;

        private string[] CurrentValues() => new[]
        {
            FullName.Value.Trim(), UserName.Value.Trim(), SelectedRole.ToString(), Active.Checked.ToString()
        };

        private bool IsOwnAccount => Editing != null && Editing.UserID == _currentUserId;

        private void ShowInEditor(UserSummary? user)
        {
            Editing = user;
            FullName.Value = user?.DisplayName ?? "";
            UserName.Value = user?.UserName ?? "";
            UserName.Box.ReadOnly = user != null;
            Role.SelectedIndex = user?.Role == UserRole.Admin ? 1 : 0;
            Active.Checked = user?.IsActive ?? true;
            _loadedValues = CurrentValues();

            EditorTitle.Text = user == null ? L.T("New user") : L.T("Edit user");
            EditorHint.Text = user == null
                ? L.T("The new user gets a temporary password, which they must change at the first sign-in.")
                : IsOwnAccount
                    ? L.T("This is your own account. Another administrator has to change its role or deactivate it.")
                    : L.F("Editing {0}. The user name can not be changed.", user.DisplayName);
            SaveButton.Text = user == null ? L.T("Create user") : L.T("Save changes");
            CancelButton.Text = user == null ? L.T("Clear") : L.T("Discard changes");
            Active.Visible = user != null;
            Role.Enabled = !IsOwnAccount;
            Active.Enabled = !IsOwnAccount;
            DeleteButton.Visible = user != null && !IsOwnAccount;
            ResetPasswordButton.Visible = user != null && !IsOwnAccount;
            HideErrors();
            LoadAssignments();
            UpdateEditorState();
            EditorButtons.PerformLayout();
        }

        private void UpdateEditorState()
        {
            RoleHint.Text = SelectedRole == UserRole.Admin
                ? L.T("Administrators manage everything: students, courses, enrollments and users.")
                : L.T("Instructors see their own courses, their students and statistics, and take attendance for them.");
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

        private void Input_KeyDown(object? sender, KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            SaveEditor();
        }

        public void SaveEditor()
        {
            if (Editing == null)
            {
                TemporaryPasswordResult? created = null;
                if (!TryRun(L.T("The user could not be created"), L.T("No account was created."),
                        () => created = _service.Create(UserName.Value, FullName.Value, SelectedRole)))
                    return;
                if (!created!.Result.Succeeded)
                {
                    ShowErrors(created.Result.Errors);
                    return;
                }
                string name = UserName.Value.Trim();
                _loadedValues = CurrentValues();
                ShowTemporaryPassword(this, name, created.TemporaryPassword!);
                Reload(created.UserID);
                ShowInEditor(_all.FirstOrDefault(u => u.UserID == created.UserID));
                Notify(MessageKind.Success, L.F("User {0} was created. They choose their own password at the first sign-in.", name));
                return;
            }

            var editing = Editing;
            ServiceResult? result = null;
            if (!TryRun(L.T("The user could not be saved"), L.T("Nothing was saved."),
                    () => result = _service.Update(editing.UserID, FullName.Value, SelectedRole, Active.Checked)))
                return;
            switch (result!.Status)
            {
                case ResultStatus.Success:
                    _loadedValues = CurrentValues();
                    Reload(editing.UserID);
                    ShowInEditor(_all.FirstOrDefault(u => u.UserID == editing.UserID));
                    Notify(MessageKind.Success, L.F("Changes to {0} were saved.", FullName.Value.Trim()));
                    break;
                case ResultStatus.NotFound:
                    Dialogs.Show(MessageKind.Warning, L.T("User not found"), result.Message);
                    _loadedValues = CurrentValues();
                    ShowInEditor(null);
                    Reload();
                    break;
                default:
                    ShowErrors(result.Errors);
                    break;
            }
        }

        public void ResetPassword()
        {
            if (Editing == null || IsOwnAccount) return;
            var user = Editing;
            if (!Dialogs.Confirm(L.T("Reset the password?"),
                    L.F("{0} gets a new temporary password and must choose a new password at the next sign-in. The current password stops working, and a lockout is lifted.", user.DisplayName), L.T("Reset password")))
                return;

            TemporaryPasswordResult? result = null;
            if (!TryRun(L.T("The password could not be reset"), L.T("The password was not changed."), () => result = _service.ResetPassword(user.UserID)))
                return;
            if (!result!.Result.Succeeded)
            {
                Dialogs.Show(MessageKind.Warning, L.T("Password not reset"), result.Result.Message);
                Reload();
                return;
            }
            ShowTemporaryPassword(this, user.UserName, result.TemporaryPassword!);
            Reload(user.UserID);
            Notify(MessageKind.Success, L.F("The password of {0} was reset.", user.DisplayName));
        }

        public void DeleteSelected()
        {
            if (Editing == null || IsOwnAccount) return;
            var user = Editing;
            string courses = user.AssignedCourses > 0
                ? " " + L.Plural(user.AssignedCourses, "Their {0} course stays, without an assigned instructor.", "Their {0} courses stay, without an assigned instructor.")
                : "";
            if (!Dialogs.Confirm(L.T("Delete this user?"),
                    L.F("The account of {0} ({1}) will be permanently deleted.", user.DisplayName, user.UserName) + courses + " " +
                    L.T("To keep the account but block sign-in, deactivate it instead. This cannot be undone."),
                    L.T("Delete user"), destructive: true))
                return;

            ServiceResult? result = null;
            if (!TryRun(L.T("The user could not be deleted"), L.T("Nothing was deleted."), () => result = _service.Delete(user.UserID)))
                return;
            if (result!.Succeeded)
            {
                _loadedValues = CurrentValues();
                ShowInEditor(null);
                Reload();
                Notify(MessageKind.Success, L.F("User {0} was deleted.", user.UserName));
            }
            else
            {
                Dialogs.Show(MessageKind.Warning, L.T("User not deleted"), result.Message);
                Reload(user.UserID);
            }
        }

        // ---- courses of an instructor ----------------------------------------------------------

        private HashSet<int> CheckedCourses() => _assignments.Where(a => a.Assigned).Select(a => a.Course.CourseID).ToHashSet();

        private void LoadAssignments()
        {
            _assignments = new List<AssignmentRow>();
            bool instructor = Editing != null && Editing.Role == UserRole.Instructor;
            if (instructor)
            {
                var editing = Editing!;
                TryRun(L.T("Could not load the courses"), L.T("The course list could not be read from the database."),
                    () => _assignments = _service.GetCourseAssignments(editing.UserID).Select(a => new AssignmentRow(a)).ToList());
            }
            _loadedAssignments = CheckedCourses();
            CoursesGrid.DataSource = _assignments;
            CoursesGrid.Visible = instructor;
            // Without a course table the user list gets most of the height.
            _left.RowStyles[0].Height = instructor ? 55 : 78;
            _left.RowStyles[1].Height = instructor ? 45 : 22;
            CoursesHint.Text = Editing == null
                ? L.T("Select an instructor to choose the courses they teach.")
                : instructor
                    ? L.F("{0} sees only the checked courses, with their students, attendance and statistics. A course has one instructor.", Editing.DisplayName)
                    : L.F("{0} is an administrator and sees every course.", Editing.DisplayName);
            UpdateCourseState();
        }

        private void UpdateCourseState()
        {
            SaveCoursesButton.Visible = Editing != null && Editing.Role == UserRole.Instructor;
            SaveCoursesButton.Enabled = AreCoursesDirty;
        }

        public void SaveCourses()
        {
            if (Editing == null || !AreCoursesDirty) return;
            var user = Editing;
            var ids = CheckedCourses();
            ServiceResult? result = null;
            if (!TryRun(L.T("The courses could not be saved"), L.T("The courses of the instructor were not changed."),
                    () => result = _service.AssignCourses(user.UserID, ids)))
                return;
            if (!result!.Succeeded)
                Dialogs.Show(MessageKind.Warning, L.T("Courses not saved"), result.Message);
            else
                Notify(MessageKind.Success, L.F("{0} now teaches {1}.", user.DisplayName, L.Plural(ids.Count, "{0} course", "{0} courses")));
            Reload(user.UserID);
            ShowInEditor(_all.FirstOrDefault(u => u.UserID == user.UserID));
        }
    }
}
