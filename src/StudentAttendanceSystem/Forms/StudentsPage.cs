using System;
using System.Collections.Generic;
using StudentAttendanceSystem.Localization;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Services;

namespace StudentAttendanceSystem.Forms
{
    /// <summary>Add, edit, search and delete students.</summary>
    public sealed class StudentsPage : ManagementPage<Student>
    {
        private readonly StudentService _service;

        public StudentsPage(StudentService service, IUserDialogs dialogs, bool readOnly = false)
            : base(PageKey.Students, L.T("Students"), L.T("Add, edit and remove students. Search by number, name, department or phone."), dialogs,
                ManagementTexts.Students(),
                new[]
                {
                    new EditorField<Student>(L.T("Student number"), true, s => s.StudentNumber, L.F("e.g. {0}", "20250101")),
                    new EditorField<Student>(L.T("Full name"), true, s => s.FullName),
                    new EditorField<Student>(L.T("Department"), false, s => s.Department),
                    new EditorField<Student>(L.T("Class level"), false, s => s.ClassLevel, L.F("e.g. {0}", "4")),
                    new EditorField<Student>(L.T("Phone number"), false, s => s.PhoneNumber, L.T("Used for SMS (simulated)"))
                },
                L.T("Search students"), L.T("All departments"))
        {
            _service = service ?? throw new ArgumentNullException(nameof(service));
            if (readOnly) MakeReadOnly(L.T("Students of your courses. Only an administrator can add, change or remove students."));
        }

        protected override List<Student> LoadAll() => _service.GetAll();
        protected override int IdOf(Student item) => item.StudentID;
        protected override string DisplayName(Student item) => $"{item.FullName} ({item.StudentNumber})";
        protected override string?[] SearchFields(Student s) => new[] { s.StudentNumber, s.FullName, s.Department, s.ClassLevel, s.PhoneNumber };
        protected override string? FilterValue(Student item) => item.Department;

        protected override void AddColumns(AppGrid grid)
        {
            grid.AddText("Number", L.T("Number"), nameof(Student.StudentNumber), fit: true);
            grid.AddText("FullName", L.T("Full name"), nameof(Student.FullName), 55, 120);
            grid.AddText("Department", L.T("Department"), nameof(Student.Department), 45, 100);
            grid.AddText("ClassLevel", L.T("Class"), nameof(Student.ClassLevel), fit: true, align: System.Windows.Forms.DataGridViewContentAlignment.MiddleCenter);
            grid.AddText("Phone", L.T("Phone"), nameof(Student.PhoneNumber), fit: true);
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
