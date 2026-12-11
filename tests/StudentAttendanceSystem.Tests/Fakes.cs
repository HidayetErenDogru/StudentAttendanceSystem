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

    /// <summary>Students the fake instructor may see (set by the test).</summary>
    public HashSet<int> InstructorStudentIds { get; } = new();

    public Student? GetById(int studentId) { Calls++; return Stored.FirstOrDefault(s => s.StudentID == studentId); }

    public List<Student> GetByInstructor(int userId) { Calls++; return Stored.Where(s => InstructorStudentIds.Contains(s.StudentID)).ToList(); }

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

    public Course? GetById(int courseId) { Calls++; return Stored.FirstOrDefault(c => c.CourseID == courseId); }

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

    public void AssignToInstructor(int userId, IReadOnlyCollection<int> courseIds, string instructorName)
    {
        Calls++;
        foreach (var c in Stored)
        {
            if (c.InstructorUserID == userId) c.InstructorUserID = null;
            if (courseIds.Contains(c.CourseID)) { c.InstructorUserID = userId; c.InstructorName = instructorName; }
        }
    }
}

/// <summary>In-memory accounts, for services tested without a database.</summary>
public sealed class FakeUserRepository : IUserRepository
{
    public List<UserAccount> Stored { get; } = new();

    public int Count() => Stored.Count;
    public UserAccount? FindByUserName(string userName) =>
        Stored.FirstOrDefault(u => string.Equals(u.UserName, userName, StringComparison.OrdinalIgnoreCase));
    public UserAccount? GetById(int userId) => Stored.FirstOrDefault(u => u.UserID == userId);

    public bool TryAddFirstUser(UserAccount user)
    {
        if (Stored.Count > 0) return false;
        Add(user);
        return true;
    }

    public void Add(UserAccount user)
    {
        if (FindByUserName(user.UserName) != null) throw new DuplicateUserNameException(user.UserName, new InvalidOperationException());
        user.UserID = Stored.Count == 0 ? 1 : Stored.Max(u => u.UserID) + 1;
        Stored.Add(user);
    }

    public void RecordFailedLogin(int userId, int failedLoginCount, DateTime? lockoutUntil) { }
    public void RecordSuccessfulLogin(int userId, DateTime at) { }
    public void SetPassword(int userId, string passwordHash, bool mustChangePassword) =>
        GetById(userId)!.PasswordHash = passwordHash;
    public void SetRecoveryCodeHash(int userId, string? recoveryCodeHash) { }
    public List<UserAccount> GetAll() => Stored.ToList();
    public int CountActiveAdministrators() => Stored.Count(u => u.Role == UserRole.Admin && u.IsActive);

    public int Update(int userId, string displayName, UserRole role, bool isActive)
    {
        var user = GetById(userId);
        if (user == null) return 0;
        (user.DisplayName, user.Role, user.IsActive) = (displayName, role, isActive);
        return 1;
    }

    public int Delete(int userId) => Stored.RemoveAll(u => u.UserID == userId);
}

/// <summary>Signed-in users for the service tests.</summary>
public static class TestAccess
{
    /// <summary>An in-memory administrator (for services tested with fake repositories).</summary>
    public static Authorizer FakeAdmin(ICourseRepository? courses = null) =>
        FakeUser(UserRole.Admin, courses);

    /// <summary>An in-memory account of the role, signed in.</summary>
    public static Authorizer FakeUser(UserRole role, ICourseRepository? courses = null)
    {
        var users = new FakeUserRepository();
        var account = new UserAccount { UserName = "signed.in", DisplayName = "Signed In", Role = role, PasswordHash = "PBKDF2-test", IsActive = true };
        users.Add(account);
        var session = new SessionContext();
        session.Start(new UserSession(account.UserID, account.UserName, account.DisplayName, role));
        return new Authorizer(users, courses ?? new FakeCourseRepository(), session, new AuditTrail(new FakeAuditLogRepository(), session));
    }

    /// <summary>The administrator of the test database, signed in (creates them if needed).</summary>
    public static Authorizer DatabaseAdmin()
    {
        var admin = new UserRepository().FindByUserName("db.admin")
                    ?? TestAuth.AddUser("db.admin", TestAuth.NewPassword(), UserRole.Admin);
        return For(Session(admin));
    }

    /// <summary>A session for the account, as if it had signed in.</summary>
    public static SessionContext Session(UserAccount account)
    {
        var session = new SessionContext();
        session.Start(new UserSession(account.UserID, account.UserName, account.DisplayName, account.Role));
        return session;
    }

    /// <summary>The checks of the given session against the test database.</summary>
    public static Authorizer For(SessionContext session) =>
        new(new UserRepository(), new CourseRepository(), session, new AuditTrail(new AuditLogRepository(), session));
}

/// <summary>An in-memory audit log with the same chaining as the real one.</summary>
public sealed class FakeAuditLogRepository : IAuditLogRepository
{
    public List<AuditEntry> Stored { get; } = new();

    /// <summary>Number of reads (Query, Count, ReadAll, GetUserNames).</summary>
    public int Reads { get; private set; }

    public AuditEntry Append(AuditRecord record)
    {
        long id = Stored.Count + 1;
        string previous = Stored.Count == 0 ? AuditChain.Genesis : Stored[^1].Hash;
        var entry = new AuditEntry(id, record.OccurredAtUtc, record.UserID, record.UserName, record.Action, record.Outcome,
            record.EntityType, record.EntityID, record.Details, previous, AuditChain.Hash(id, previous, record));
        Stored.Add(entry);
        return entry;
    }

    public List<AuditEntry> Query(AuditFilter filter, int limit) { Reads++; return QueryCore(limit); }
    private List<AuditEntry> QueryCore(int limit) => Stored.AsEnumerable().Reverse().Take(limit).ToList();
    public int Count(AuditFilter filter) { Reads++; return Stored.Count; }
    public IEnumerable<AuditEntry> ReadAll() { Reads++; return Stored; }
    public List<string> GetUserNames() { Reads++; return GetUserNamesCore(); }
    private List<string> GetUserNamesCore() => Stored.Where(e => e.UserName != null).Select(e => e.UserName!).Distinct().ToList();
}
