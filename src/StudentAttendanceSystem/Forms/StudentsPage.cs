using System;
using System.Collections.Generic;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Services;

namespace StudentAttendanceSystem.Forms
{
    /// <summary>Add, edit, search and delete students.</summary>
    public sealed class StudentsPage : ManagementPage<Student>
    {
        private readonly StudentService _service;

        public StudentsPage(StudentService service, IUserDialogs dialogs, bool readOnly = false)
            : base(PageKey.Students, "Students", "Add, edit and remove students. Search by number, name, department or phone.", dialogs,
                "student",
                new[]
                {
                    new EditorField<Student>("Student number", true, s => s.StudentNumber, "e.g. 20250101"),
                    new EditorField<Student>("Full name", true, s => s.FullName),
                    new EditorField<Student>("Department", false, s => s.Department),
                    new EditorField<Student>("Class level", false, s => s.ClassLevel, "e.g. 4"),
                    new EditorField<Student>("Phone number", false, s => s.PhoneNumber, "Used for SMS (simulated)")
                },
                "Search students", "All departments")
        {
            _service = service ?? throw new ArgumentNullException(nameof(service));
            if (readOnly) MakeReadOnly("Students of your courses. Only an administrator can add, change or remove students.");
        }

        protected override List<Student> LoadAll() => _service.GetAll();
        protected override int IdOf(Student item) => item.StudentID;
        protected override string DisplayName(Student item) => $"{item.FullName} ({item.StudentNumber})";
        protected override string?[] SearchFields(Student s) => new[] { s.StudentNumber, s.FullName, s.Department, s.ClassLevel, s.PhoneNumber };
        protected override string? FilterValue(Student item) => item.Department;

        protected override void AddColumns(AppGrid grid)
        {
            grid.AddText("Number", "Number", nameof(Student.StudentNumber), fit: true);
            grid.AddText("FullName", "Full name", nameof(Student.FullName), 55, 120);
            grid.AddText("Department", "Department", nameof(Student.Department), 45, 100);
            grid.AddText("ClassLevel", "Class", nameof(Student.ClassLevel), fit: true, align: System.Windows.Forms.DataGridViewContentAlignment.MiddleCenter);
            grid.AddText("Phone", "Phone", nameof(Student.PhoneNumber), fit: true);
        }

        protected override Student Build(int id, IReadOnlyList<string> v) => new()
        {
            StudentID = id,
            StudentNumber = v[0],
            FullName = v[1],
            Department = v[2],
            ClassLevel = v[3],
            PhoneNumber = v[4]
        };

        protected override ServiceResult AddItem(Student item) => _service.Add(item);
        protected override ServiceResult UpdateItem(Student item) => _service.Update(item);
        protected override ServiceResult DeleteItem(int id) => _service.Delete(id);
        protected override int CountAttendance(int id) => _service.CountAttendanceRecords(id);
    }
}
