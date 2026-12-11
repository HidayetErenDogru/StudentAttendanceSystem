using System.Windows.Forms;
using Microsoft.Data.Sqlite;
using StudentAttendanceSystem.Data;
using StudentAttendanceSystem.Forms;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;
using StudentAttendanceSystem.Services;
using Xunit;

namespace StudentAttendanceSystem.Tests;

/// <summary>A sender whose behaviour each test decides: succeed, fail for a while, or fail for good.</summary>
public sealed class ScriptedSender : INotificationSender
{
    public Func<string, Exception?> Outcome { get; set; } = _ => null;
    public List<string> Delivered { get; } = new();
    public int Calls { get; private set; }

    public void SendInstructorAlert(InstructorAlert alert) => Deliver("alert:" + alert.CourseName);

    public void SendStudentNotice(StudentAbsenceNotice notice) => Deliver($"sms:{notice.StudentNumber}:{notice.PhoneNumber}:{notice.Message}");

    private void Deliver(string what)
    {
        Calls++;
        if (Outcome(what) is Exception error) throw error;
        Delivered.Add(what);
    }

    public static Exception Temporary() => new TimeoutException("Gateway timeout");
    public static Exception Permanent() => new NotificationDeliveryException("Invalid phone number", permanent: true);
}

/// <summary>The notification outbox: queued with the lesson, sent, retried, given up, managed.</summary>
public class OutboxTests : IDisposable
{
    private readonly TestDatabase _db = new();
    private readonly ScriptedSender _sender = new();
    private readonly ManualClock _clock = new();
    private readonly NotificationOutboxRepository _outbox = new();
    private readonly FakeDialogs _dialogs = new();

    public OutboxTests() => TestAccess.DatabaseAdmin();

    private readonly List<string> _prefs = new();

    public void Dispose()
    {
        foreach (var file in _prefs) File.Delete(file);
        _db.Dispose();
    }

    private DateTime Now => _clock.Now.UtcDateTime;

    private AttendanceService Attendance(Authorizer? access = null) =>
        new(new EnrollmentRepository(), new AttendanceRepository(), _outbox, _sender, access ?? TestAccess.DatabaseAdmin(), _clock);

    private NotificationService Notifications(Authorizer? access = null) =>
        new(_outbox, _sender, access ?? TestAccess.DatabaseAdmin(), _clock);

    private int _lessons;

    /// <summary>A course with the students, the first <paramref name="absent"/> of them recorded absent.</summary>
    private (int CourseId, int[] Students, AttendanceSaveResult Result) Lesson(int students, int absent, string? phone = "000-TEST-0100")
    {
        int n = ++_lessons;
        int courseId = TestData.AddCourse($"OB{n}", $"Outbox Course {n}");
        var ids = Enumerable.Range(1, students).Select(i => TestData.AddStudent($"OB{n}-{i}", $"Learner {n}-{i}", phone)).ToArray();
        TestData.Enroll(courseId, ids);
        var course = new CourseRepository().GetAll().Single(c => c.CourseID == courseId);
        var sheet = Attendance().LoadSheet(course, new DateTime(2026, 3, 2).AddDays(n));
        foreach (var entry in sheet.Entries.Where(e => ids.Take(absent).Contains(e.StudentID)))
            entry.Status = AttendanceStatus.Absent;
        return (courseId, ids, Attendance().Save(sheet));
    }

    private IReadOnlyList<OutboxMessage> All() => _outbox.Query(null, 1000);

    private OutboxMessage Single() => Assert.Single(All());

    private DispatchReport Dispatch() => NotificationDispatcher.Dispatch(_outbox, _sender, Now);

    private static List<AuditEntry> Entries(AuditAction action) =>
        new AuditLogRepository().ReadAll().Where(e => e.Action == action).ToList();

    // ---- queued with the lesson and sent ------------------------------------------------------

    [Fact]
    public void Saving_attendance_puts_each_notification_in_the_outbox_and_sends_it_at_once()
    {
        var (courseId, students, result) = Lesson(students: 4, absent: 3);

        Assert.Equal(3, result.StudentsNotified);
        Assert.True(result.InstructorAlerted);
        Assert.Equal(0, result.Undelivered);
        Assert.Equal(4, _sender.Delivered.Count);

        var all = All();
        Assert.Equal(4, all.Count);
        Assert.All(all, m => Assert.Equal(OutboxStatus.Sent, m.Status));
        Assert.All(all, m => Assert.Equal(1, m.Attempts));
        Assert.All(all, m => Assert.Equal(Now, m.SentUtc));
        var sms = all.First(m => m.Kind == NotificationKind.StudentAbsence);
        Assert.Equal("000-TEST-0100", sms.Address);
        Assert.Equal(AbsencePolicy.BuildStudentMessage(1), sms.Body);
        Assert.Contains($"sms:{sms.Recipient}:000-TEST-0100:{sms.Body}", _sender.Delivered);
        var alert = all.Single(m => m.Kind == NotificationKind.InstructorAlert);
        Assert.Equal(courseId, alert.CourseID);
        Assert.Equal(3, alert.Count);
        Assert.Null(alert.StudentID);
        Assert.Equal(4, _db.Scalar($"SELECT COUNT(*) FROM Notifications WHERE CourseID = {courseId};"));
    }

    [Fact]
    public void Saving_again_creates_nothing_new()
    {
        var (courseId, _, _) = Lesson(students: 3, absent: 3);
        var course = new CourseRepository().GetAll().Single(c => c.CourseID == courseId);
        var sheet = Attendance().LoadSheet(course, new DateTime(2026, 3, 3));

        var again = Attendance().Save(sheet);

        Assert.False(again.HasNotifications);
        Assert.Equal(4, All().Count);
        Assert.Equal(4, _sender.Calls);
    }

    [Fact]
    public void A_notification_and_its_once_per_lesson_record_are_written_together()
    {
        int courseId = TestData.AddCourse("OBX", "Atomic Course");
        int student = TestData.AddStudent("OBX-1", "Atomic Learner");
        var tooLong = new NewOutboxMessage(NotificationKind.StudentAbsence, courseId, "Atomic Course", new DateTime(2026, 5, 4),
            student, "OBX-1", "Atomic Learner", null, new string('x', 2000), 1);

        Assert.Throws<SqliteException>(() => _outbox.EnqueueOnce(tooLong, Now));       // CHECK on the body
        Assert.Equal(0, _db.Scalar("SELECT COUNT(*) FROM Notifications;"));              // rolled back with it

        var ok = tooLong with { Body = "Short message" };
        Assert.NotNull(_outbox.EnqueueOnce(ok, Now));
        Assert.Null(_outbox.EnqueueOnce(ok, Now));                                       // once per lesson
        Assert.Single(All());
    }

    // ---- failures and retries -------------------------------------------------------------------

    [Fact]
    public void A_temporary_failure_keeps_the_message_and_it_is_sent_on_a_later_round()
    {
        _sender.Outcome = _ => ScriptedSender.Temporary();
        var (_, _, result) = Lesson(students: 1, absent: 1);

        Assert.Equal(1, result.Undelivered);
        Assert.Contains("could not be sent yet", NotificationText.Headline(result));
        var waiting = Single();
        Assert.Equal(OutboxStatus.Pending, waiting.Status);
        Assert.Equal(1, waiting.Attempts);
        Assert.Equal(Now + TimeSpan.FromMinutes(1), waiting.NextAttemptUtc);
        Assert.Equal("Gateway timeout", waiting.LastError);

        _sender.Outcome = _ => null;
        _clock.Advance(TimeSpan.FromSeconds(59));
        Assert.Equal(0, Dispatch().Attempted);                       // not due yet

        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(1, Dispatch().Sent);
        var sent = Single();
        Assert.Equal(OutboxStatus.Sent, sent.Status);
        Assert.Equal(2, sent.Attempts);
        Assert.Null(sent.LastError);
    }

    [Fact]
    public void Retries_wait_longer_each_time_and_stop_after_five_attempts()
    {
        _sender.Outcome = _ => ScriptedSender.Temporary();
        Lesson(students: 1, absent: 1);                              // attempt 1

        foreach (var wait in new[] { 1, 5, 15 }.Select(m => TimeSpan.FromMinutes(m)))
        {
            var before = Single();
            Assert.Equal(Now + wait, before.NextAttemptUtc);
            _clock.Advance(wait);
            Assert.Equal(1, Dispatch().WillRetry);
        }
        Assert.Equal(Now + TimeSpan.FromHours(1), Single().NextAttemptUtc);
        _clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(1, Dispatch().Failed);                           // attempt 5

        var failed = Single();
        Assert.Equal(OutboxStatus.Failed, failed.Status);
        Assert.Equal(NotificationDispatcher.MaxAttempts, failed.Attempts);
        Assert.Null(failed.NextAttemptUtc);
        _clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(0, Dispatch().Attempted);
        Assert.Equal(5, _sender.Calls);
    }

    [Fact]
    public void A_permanent_failure_is_not_retried()
    {
        _sender.Outcome = _ => ScriptedSender.Permanent();
        Lesson(students: 1, absent: 1);

        var failed = Single();
        Assert.Equal(OutboxStatus.Failed, failed.Status);
        Assert.Equal(1, failed.Attempts);
        Assert.Equal("Invalid phone number", failed.LastError);
        _clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(0, Dispatch().Attempted);
    }

    [Fact]
    public void A_message_left_sending_by_a_crash_is_sent_again_after_its_lease()
    {
        int courseId = TestData.AddCourse("OBC", "Crash Course");
        int student = TestData.AddStudent("OBC-1", "Crash Learner");
        _outbox.EnqueueOnce(new NewOutboxMessage(NotificationKind.StudentAbsence, courseId, "Crash Course", new DateTime(2026, 5, 5),
            student, "OBC-1", "Crash Learner", null, "Text", 1), Now);

        var claimed = _outbox.ClaimDue(Now, NotificationDispatcher.Lease, 10);      // the program stops right after this
        Assert.Single(claimed);
        Assert.Equal(OutboxStatus.Sending, Single().Status);
        Assert.Empty(_outbox.ClaimDue(Now, NotificationDispatcher.Lease, 10));      // nobody else takes it meanwhile

        _clock.Advance(NotificationDispatcher.Lease - TimeSpan.FromSeconds(1));
        Assert.Equal(0, Dispatch().Attempted);
        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(1, Dispatch().Sent);
        Assert.Equal(OutboxStatus.Sent, Single().Status);
    }

    [Fact]
    public void One_failing_message_does_not_stop_the_others()
    {
        _sender.Outcome = what => what.StartsWith("alert:") ? ScriptedSender.Temporary() : null;
        var (_, _, result) = Lesson(students: 3, absent: 3);

        Assert.Equal(1, result.Undelivered);
        Assert.Equal(3, All().Count(m => m.Status == OutboxStatus.Sent));
        Assert.Equal(OutboxStatus.Pending, All().Single(m => m.Kind == NotificationKind.InstructorAlert).Status);
    }

    // ---- managing the outbox --------------------------------------------------------------------

    [Fact]
    public void Administrator_retries_a_failed_message_and_cancels_a_waiting_one()
    {
        _sender.Outcome = _ => ScriptedSender.Permanent();
        Lesson(students: 1, absent: 1);
        _sender.Outcome = _ => ScriptedSender.Temporary();
        Lesson(students: 1, absent: 1);
        var failed = All().Single(m => m.Status == OutboxStatus.Failed);
        var waiting = All().Single(m => m.Status == OutboxStatus.Pending);
        var service = Notifications();

        Assert.False(service.Retry(waiting.OutboxID).Succeeded);         // only failed or cancelled
        Assert.False(service.Cancel(failed.OutboxID + 1000).Succeeded);

        _sender.Outcome = _ => null;
        Assert.True(service.Retry(failed.OutboxID).Succeeded);
        Assert.Equal(1, service.SendDueNow().Sent);
        Assert.Equal(OutboxStatus.Sent, All().Single(m => m.OutboxID == failed.OutboxID).Status);

        Assert.True(service.Cancel(waiting.OutboxID).Succeeded);
        _clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(0, service.SendDueNow().Attempted);
        Assert.Equal(OutboxStatus.Cancelled, All().Single(m => m.OutboxID == waiting.OutboxID).Status);

        Assert.Equal(new[] { AuditOutcome.Failure, AuditOutcome.Success }, Entries(AuditAction.NotificationRetried).Select(e => e.Outcome));
        Assert.Equal(new[] { AuditOutcome.Failure, AuditOutcome.Success }, Entries(AuditAction.NotificationCancelled).Select(e => e.Outcome));
        var summary = service.Summary();
        Assert.Equal((0, 1, 0, 1), (summary.Waiting, summary.Sent, summary.Failed, summary.Cancelled));
    }

    [Fact]
    public void Instructors_can_not_manage_the_outbox_but_their_window_still_sends()
    {
        var teacher = TestAuth.AddUser("outbox.teacher", TestAuth.NewPassword());
        var access = TestAccess.For(TestAccess.Session(teacher));
        var service = Notifications(access);

        Assert.Throws<AccessDeniedException>(() => service.Summary());
        Assert.Throws<AccessDeniedException>(() => service.List());
        Assert.Throws<AccessDeniedException>(() => service.SendDueNow());
        Assert.Throws<AccessDeniedException>(() => service.Retry(1));
        Assert.Throws<AccessDeniedException>(() => service.Cancel(1));
        Assert.False(RolePermissions.Has(UserRole.Instructor, Permission.ManageNotifications));

        _sender.Outcome = _ => ScriptedSender.Temporary();
        Lesson(students: 1, absent: 1);
        _sender.Outcome = _ => null;
        _clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(1, service.DispatchInBackground().Sent);
    }

    [Fact]
    public void Background_round_reports_errors_instead_of_throwing()
    {
        var broken = new NotificationService(new BrokenOutbox(), _sender, TestAccess.DatabaseAdmin(), _clock);

        var report = broken.DispatchInBackground();

        Assert.Equal("database is locked", report.Error);
        Assert.Equal(0, report.Attempted);
    }

    [Fact]
    public void Old_sent_and_cancelled_messages_are_deleted_but_waiting_ones_are_kept()
    {
        Lesson(students: 1, absent: 1);                                  // sent
        _sender.Outcome = _ => ScriptedSender.Temporary();
        Lesson(students: 1, absent: 1);                                  // waiting
        _sender.Outcome = _ => null;

        _clock.Advance(NotificationService.Retention - TimeSpan.FromDays(1));
        _sender.Outcome = _ => ScriptedSender.Temporary();               // keep the waiting one waiting
        Notifications().DispatchInBackground();
        Assert.Equal(2, All().Count);

        _clock.Advance(TimeSpan.FromDays(2));
        Notifications().DispatchInBackground();
        var left = Single();
        Assert.Equal(OutboxStatus.Pending, left.Status);
    }

    [Fact]
    public void Deleting_a_student_or_course_deletes_their_messages()
    {
        var (courseId, students, _) = Lesson(students: 3, absent: 3);
        new StudentRepository().Delete(students[0]);
        Assert.Equal(3, All().Count);
        Assert.DoesNotContain(All(), m => m.StudentID == students[0]);

        new CourseRepository().Delete(courseId);
        Assert.Empty(All());
    }

    [Fact]
    public void Upgrading_a_version_6_database_adds_the_outbox_and_keeps_the_notification_log()
    {
        _db.Execute(TestSql.BackToVersion6);
        _db.Execute("INSERT INTO Courses (CourseCode, CourseName) VALUES ('OLD', 'Old Course');");
        _db.Execute("INSERT INTO Notifications (Kind, CourseID, AttendanceDate, StudentID, SentAt) VALUES ('InstructorAlert', (SELECT CourseID FROM Courses WHERE CourseCode = 'OLD'), '2025-01-06', NULL, '2025-01-06 10:00:00');");

        Database.UseDatabasePath(_db.Path);
        var report = Database.InitializeDatabase(seedDemoData: false);

        Assert.Equal(6, report.FromVersion);
        Assert.Equal(Migrations.All.Count, report.ToVersion);
        Assert.Equal(1, _db.Scalar("SELECT COUNT(*) FROM Notifications;"));
        Assert.Empty(All());
    }

    // Regression (audit O5): the attendance and its notifications were two transactions. If the
    // second one failed (or the program stopped in between), the absences were saved but their
    // SMS and alert were never created, and saving again did not create them either.
    [Fact]
    public void If_the_notifications_can_not_be_queued_the_attendance_is_not_saved_either()
    {
        int courseId = TestData.AddCourse("OBX", "Atomic Course");
        var students = Enumerable.Range(1, 3).Select(i => TestData.AddStudent($"OBX-{i}", $"Atomic Learner {i}", "000-TEST-0100")).ToArray();
        TestData.Enroll(courseId, students);
        var course = new CourseRepository().GetAll().Single(c => c.CourseID == courseId);
        var sheet = Attendance().LoadSheet(course, new DateTime(2026, 4, 6));
        foreach (var entry in sheet.Entries) entry.Status = AttendanceStatus.Absent;
        _db.Execute("CREATE TRIGGER TR_Test_OutboxUnavailable BEFORE INSERT ON Outbox BEGIN SELECT RAISE(ABORT, 'OUTBOX_UNAVAILABLE'); END;");

        Assert.Throws<SqliteException>(() => Attendance().Save(sheet));

        Assert.Equal(0, _db.Scalar("SELECT COUNT(*) FROM Attendance;"));
        Assert.Equal(0, _db.Scalar("SELECT COUNT(*) FROM Notifications;"));
        Assert.Empty(All());
        Assert.Empty(_sender.Delivered);

        // Once the outbox works again, saving the same sheet creates everything.
        _db.Execute("DROP TRIGGER TR_Test_OutboxUnavailable;");
        var result = Attendance().Save(sheet);
        Assert.Equal(3, result.SavedRecords);
        Assert.NotNull(result.InstructorAlert);
        Assert.Equal(3, result.Notices.Count);
        Assert.Equal(4, All().Count);
    }

    [Fact]
    public void A_failure_while_sending_after_the_save_keeps_the_save_and_the_messages()
    {
        var outbox = new FailingClaimOutbox(_outbox);
        var service = new AttendanceService(new EnrollmentRepository(), new AttendanceRepository(), outbox, _sender, TestAccess.DatabaseAdmin(), _clock);
        int courseId = TestData.AddCourse("OBF", "Flaky Course");
        int student = TestData.AddStudent("OBF-1", "Flaky Learner");
        TestData.Enroll(courseId, student);
        var sheet = service.LoadSheet(new CourseRepository().GetAll().Single(c => c.CourseID == courseId), new DateTime(2026, 4, 6));
        sheet.Entries.Single().Status = AttendanceStatus.Absent;

        var result = service.Save(sheet);

        Assert.Equal(1, result.SavedRecords);
        Assert.Equal(1, result.Undelivered);
        Assert.Equal(OutboxStatus.Pending, Single().Status);
        Assert.Equal(1, Dispatch().Sent);                               // the next round sends it
    }

    private sealed class FailingClaimOutbox(INotificationOutboxRepository inner) : INotificationOutboxRepository
    {
        public long? EnqueueOnce(NewOutboxMessage message, DateTime nowUtc) => inner.EnqueueOnce(message, nowUtc);
        public IReadOnlyList<OutboxMessage> ClaimDue(DateTime nowUtc, TimeSpan lease, int max, IReadOnlyCollection<long>? onlyIds = null) =>
            throw new InvalidOperationException("database is locked");
        public void MarkSent(long outboxId, DateTime nowUtc) => inner.MarkSent(outboxId, nowUtc);
        public void MarkAttemptFailed(long outboxId, int attempts, string error, DateTime? nextAttemptUtc) => inner.MarkAttemptFailed(outboxId, attempts, error, nextAttemptUtc);
        public IReadOnlyList<OutboxMessage> Query(OutboxStatus? status, int max) => inner.Query(status, max);
        public OutboxSummary Summary() => inner.Summary();
        public bool Retry(long outboxId, DateTime nowUtc) => inner.Retry(outboxId, nowUtc);
        public bool Cancel(long outboxId) => inner.Cancel(outboxId);
        public int PurgeFinishedBefore(DateTime cutoffUtc) => inner.PurgeFinishedBefore(cutoffUtc);
    }

    private sealed class BrokenOutbox : INotificationOutboxRepository
    {
        private static Exception Locked() => new InvalidOperationException("database is locked");
        public long? EnqueueOnce(NewOutboxMessage message, DateTime nowUtc) => throw Locked();
        public IReadOnlyList<OutboxMessage> ClaimDue(DateTime nowUtc, TimeSpan lease, int max, IReadOnlyCollection<long>? onlyIds = null) => throw Locked();
        public void MarkSent(long outboxId, DateTime nowUtc) => throw Locked();
        public void MarkAttemptFailed(long outboxId, int attempts, string error, DateTime? nextAttemptUtc) => throw Locked();
        public IReadOnlyList<OutboxMessage> Query(OutboxStatus? status, int max) => throw Locked();
        public OutboxSummary Summary() => throw Locked();
        public bool Retry(long outboxId, DateTime nowUtc) => throw Locked();
        public bool Cancel(long outboxId) => throw Locked();
        public int PurgeFinishedBefore(DateTime cutoffUtc) => throw Locked();
    }

    // ---- page and main window -------------------------------------------------------------------

    private int _admins;

    /// <summary>The real main window of a signed-in administrator, shown off screen.</summary>
    private MainForm OpenAdminWindow(INotificationSender? sender = null)
    {
        string name = $"outbox.admin{++_admins}", password = TestAuth.NewPassword();
        TestAuth.AddUser(name, password, UserRole.Admin);
        var auth = TestAuth.CreateService();
        Assert.True(auth.SignIn(name, password).Succeeded);
        string prefs = Path.Combine(TestDatabase.TempFolder, $"prefs-{Guid.NewGuid():N}.json");
        _prefs.Add(prefs);
        var form = Program.CreateMainForm(_dialogs, new JsonPreferencesRepository(prefs), auth, sender);
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new System.Drawing.Point(-30000, -30000);
        form.ShowInTaskbar = false;
        form.Show();
        return form;
    }

    [Fact]
    public void Page_lists_filters_retries_and_cancels()
    {
        Sta.Run(() =>
        {
            _sender.Outcome = _ => ScriptedSender.Permanent();
            Lesson(students: 1, absent: 1);
            _sender.Outcome = _ => ScriptedSender.Temporary();
            Lesson(students: 1, absent: 1);
            _sender.Outcome = _ => null;
            Lesson(students: 1, absent: 1);

            using var page = new NotificationsPage(Notifications(), _dialogs);
            page.OnNavigatedTo(null);
            Assert.Equal(3, page.Shown.Count);
            Assert.Equal("1 waiting · 1 sent · 1 failed · 0 cancelled", page.SummaryLabel.Text);

            Assert.True(page.StatusFilter.SelectValue(OutboxStatus.Failed));
            var failed = Assert.Single(page.Shown);
            Assert.Equal("Invalid phone number", failed.Error);

            page.Grid.CurrentCell = page.Grid.Rows[0].Cells[0];
            Assert.True(page.RetrySelected.Enabled);
            Assert.True(page.CancelSelected.Enabled);               // a failed message can also be cancelled
            page.RetrySelected.PerformClick();
            Assert.Empty(page.Shown);                                   // retried and sent: no longer failed

            Assert.True(page.StatusFilter.SelectValue(OutboxStatus.Pending));
            page.Grid.CurrentCell = page.Grid.Rows[0].Cells[0];
            _dialogs.Answer = true;
            page.CancelSelected.PerformClick();
            Assert.Empty(page.Shown);
            Assert.Equal("Cancel this message?", _dialogs.Questions.Last().Title);

            page.StatusFilter.SelectedIndex = 0;
            Assert.Equal("0 waiting · 2 sent · 0 failed · 1 cancelled", page.SummaryLabel.Text);
        });
    }

    [Fact]
    public void Every_menu_shortcut_opens_the_page_it_shows()
    {
        Sta.Run(() =>
        {
            using var form = OpenAdminWindow();
            foreach (var (key, button) in form.NavButtons.Where(b => b.Value.Shortcut != ""))
            {
                var shortcut = Assert.IsType<string>(button.Shortcut);
                var digit = shortcut[^1];
                Assert.True(form.HandleShortcut(Keys.Control | (Keys.D0 + (digit - '0'))), shortcut);
                Assert.Equal(key, form.CurrentPage!.Key);
            }
            Assert.Equal(10, form.NavButtons.Values.Select(b => b.Shortcut).Where(s => s != "").Distinct().Count());
        });
    }

    [Fact]
    public void Main_window_background_round_sends_due_messages()
    {
        Sta.Run(() =>
        {
            using var form = OpenAdminWindow();
            _sender.Outcome = _ => ScriptedSender.Temporary();
            Lesson(students: 1, absent: 1);
            _db.Execute("UPDATE Outbox SET NextAttemptAt = '2000-01-01 00:00:00';");

            form.RunBackgroundDispatch();

            Assert.Equal(1, form.LastBackgroundDispatch!.Sent);         // the window's own (simulated) sender
            Assert.Equal(OutboxStatus.Sent, Single().Status);
        });
    }

    /// <summary>
    /// Regression (audit D9): the timer's round sent on the window's thread, so a slow SMS service
    /// froze the window, and a round that took longer than the timer's interval could start again.
    /// </summary>
    [Fact]
    public void Main_window_sends_on_a_worker_thread_and_never_runs_two_rounds_at_once()
    {
        Sta.Run(() =>
        {
            _sender.Outcome = _ => ScriptedSender.Temporary();
            Lesson(students: 1, absent: 1);
            _db.Execute("UPDATE Outbox SET NextAttemptAt = '2000-01-01 00:00:00';");

            using var release = new ManualResetEventSlim();
            int windowThread = Environment.CurrentManagedThreadId, senderThread = 0, calls = 0;
            var slow = new ScriptedSender
            {
                Outcome = _ =>
                {
                    senderThread = Environment.CurrentManagedThreadId;
                    Interlocked.Increment(ref calls);
                    release.Wait(TimeSpan.FromSeconds(10));       // a slow SMS service
                    return null;
                }
            };
            using var form = OpenAdminWindow(slow);

            var round = form.DispatchInBackgroundAsync();
            Assert.Same(round, form.DispatchInBackgroundAsync());    // the running round is not started again
            Application.DoEvents();                                    // the window keeps working meanwhile
            Assert.False(round.IsCompleted);

            release.Set();
            var deadline = DateTime.UtcNow.AddSeconds(30);
            while (!round.IsCompleted && DateTime.UtcNow < deadline) { Application.DoEvents(); Thread.Sleep(5); }
            Assert.True(round.IsCompleted);
            Application.DoEvents();

            Assert.NotEqual(windowThread, senderThread);
            Assert.Equal(1, calls);
            Assert.Equal(1, form.LastBackgroundDispatch!.Sent);
            Assert.Equal(OutboxStatus.Sent, Single().Status);
        });
    }

    [Fact]
    public void The_simulated_sender_keeps_every_message_sent_from_several_threads_at_once()
    {
        var sender = new SimulatedNotificationSender();
        Parallel.For(0, 5_000, i => sender.SendInstructorAlert(new InstructorAlert($"Course {i}", new DateTime(2026, 3, 2), 3)));
        Assert.Equal(5_000, sender.Outbox.Count);
    }
}
