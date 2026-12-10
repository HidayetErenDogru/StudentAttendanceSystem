using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;
using StudentAttendanceSystem.Services;

namespace StudentAttendanceSystem.Tests;

/// <summary>Records notifications instead of showing message boxes.</summary>
public sealed class FakeNotificationSender : INotificationSender
{
    public List<InstructorAlert> Alerts { get; } = new();
    public List<StudentAbsenceNotice> Notices { get; } = new();

    public void SendInstructorAlert(InstructorAlert alert) => Alerts.Add(alert);
    public void SendStudentNotice(StudentAbsenceNotice notice) => Notices.Add(notice);
}

/// <summary>In-memory student repository: lets service rules be tested without a database.</summary>
public sealed class FakeStudentRepository : IStudentRepository
{
    public List<Student> Stored { get; } = new();
    public int Calls { get; private set; }
    public int AttendanceCount { get; set; }

    public List<Student> GetAll() { Calls++; return Stored.ToList(); }

    public void Add(Student student)
    {
        Calls++;
        if (Stored.Any(s => s.StudentNumber == student.StudentNumber))
            throw new DuplicateStudentNumberException(student.StudentNumber, new Exception("UNIQUE"));
        student.StudentID = Stored.Count + 1;
        Stored.Add(student);
    }

    public int Update(Student student)
    {
        Calls++;
        if (Stored.Any(s => s.StudentNumber == student.StudentNumber && s.StudentID != student.StudentID))
            throw new DuplicateStudentNumberException(student.StudentNumber, new Exception("UNIQUE"));
        int index = Stored.FindIndex(s => s.StudentID == student.StudentID);
        if (index < 0) return 0;
        Stored[index] = student;
        return 1;
    }

    public int Delete(int studentId) { Calls++; return Stored.RemoveAll(s => s.StudentID == studentId); }

    public int CountAttendanceRecords(int studentId) { Calls++; return AttendanceCount; }
}

/// <summary>In-memory course repository.</summary>
public sealed class FakeCourseRepository : ICourseRepository
{
    public List<Course> Stored { get; } = new();
    public int Calls { get; private set; }

    public List<Course> GetAll() { Calls++; return Stored.ToList(); }

    public void Add(Course course) { Calls++; course.CourseID = Stored.Count + 1; Stored.Add(course); }

    public int Update(Course course)
    {
        Calls++;
        int index = Stored.FindIndex(c => c.CourseID == course.CourseID);
        if (index < 0) return 0;
        Stored[index] = course;
        return 1;
    }

    public int Delete(int courseId) { Calls++; return Stored.RemoveAll(c => c.CourseID == courseId); }

    public int CountAttendanceRecords(int courseId) { Calls++; return 0; }
}
