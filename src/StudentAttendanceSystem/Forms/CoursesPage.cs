using System;
using System.Collections.Generic;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Services;

namespace StudentAttendanceSystem.Forms
{
    /// <summary>Add, edit, search and delete courses; open the enrolled students of a course.</summary>
    public sealed class CoursesPage : ManagementPage<Course>
    {
        private readonly CourseService _service;
        private readonly bool _canManageEnrollments;

        public CoursesPage(CourseService service, IUserDialogs dialogs, bool readOnly = false, bool canManageEnrollments = true)
            : base(PageKey.Courses, "Courses", "Add, edit and remove courses, and choose which students take each course.", dialogs,
                "course",
                new[]
                {
                    new EditorField<Course>("Course code", false, c => c.CourseCode, "e.g. SPM401"),
                    new EditorField<Course>("Course name", true, c => c.CourseName),
                    new EditorField<Course>("Instructor", false, c => c.InstructorName)
                },
                "Search courses", "All instructors")
        {
            _service = service ?? throw new ArgumentNullException(nameof(service));

            EnrollmentButton = new AppButton("Manage students", ButtonKind.Secondary, Glyphs.Enrollments);
            EnrollmentButton.Click += (s, e) =>
            {
                if (Editing != null && CanLeave())
                    RequestNavigation(PageKey.Enrollments, Editing.CourseID);
            };
            EditorButtons.Controls.Add(EnrollmentButton);
            EnrollmentButton.Visible = false;
            _canManageEnrollments = canManageEnrollments;
            if (readOnly) MakeReadOnly("The courses assigned to you. Only an administrator can add, change or remove courses.");
        }

        public AppButton EnrollmentButton { get; }

        protected override void OnEditorChanged(Course? item)
        {
            if (EnrollmentButton != null) EnrollmentButton.Visible = item != null && _canManageEnrollments;
        }

        protected override List<Course> LoadAll() => _service.GetAll();
        protected override int IdOf(Course item) => item.CourseID;
        protected override string DisplayName(Course item) =>
            string.IsNullOrEmpty(item.CourseCode) ? item.CourseName : $"{item.CourseName} ({item.CourseCode})";
        protected override string?[] SearchFields(Course c) => new[] { c.CourseCode, c.CourseName, c.InstructorName };
        protected override string? FilterValue(Course item) => item.InstructorName;

        protected override void AddColumns(AppGrid grid)
        {
            grid.AddText("Code", "Code", nameof(Course.CourseCode), fit: true);
            grid.AddText("CourseName", "Course name", nameof(Course.CourseName), 55, 140);
            grid.AddText("Instructor", "Instructor", nameof(Course.InstructorName), 45, 110);
        }

        protected override Course Build(int id, IReadOnlyList<string> v) => new()
        {
            CourseID = id,
            CourseCode = v[0],
            CourseName = v[1],
            InstructorName = v[2]
        };

        protected override ServiceResult AddItem(Course item) => _service.Add(item);
        protected override ServiceResult UpdateItem(Course item) => _service.Update(item);
        protected override ServiceResult DeleteItem(int id) => _service.Delete(id);
        protected override int CountAttendance(int id) => _service.CountAttendanceRecords(id);
    }
}
