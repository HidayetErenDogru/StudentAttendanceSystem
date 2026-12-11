using System;
using System.Collections.Generic;
using StudentAttendanceSystem.Models;

namespace StudentAttendanceSystem.Services
{
    /// <summary>
    /// The attendance of one lesson (course + day) as shown in the attendance screen.
    /// Saving always uses <see cref="Course"/> and <see cref="Date"/> from the sheet,
    /// never the screen's current selection.
    /// </summary>
    public sealed class AttendanceSheet
    {
        public AttendanceSheet(Course course, DateTime date, List<AttendanceEntry> entries, int savedRecordCount)
        {
            Course = course;
            Date = date.Date;
            Entries = entries;
            SavedRecordCount = savedRecordCount;
        }

        public Course Course { get; }
        public DateTime Date { get; }

        /// <summary>One row per student; the grid binds to and edits these objects.</summary>
        public List<AttendanceEntry> Entries { get; }

        /// <summary>How many records already existed in the database for this lesson when it was loaded.</summary>
        public int SavedRecordCount { get; }
    }

    /// <summary>One student's row on an attendance sheet.</summary>
    public sealed class AttendanceEntry
    {
        public int StudentID { get; set; }
        public string StudentNumber { get; set; } = "";
        public string FullName { get; set; } = "";

        // The grid's combo box column writes into this; it can be null if the cell is cleared,
        // which saving treats as "Present".
        public string? Status { get; set; } = AttendanceStatus.Present;
    }

    /// <summary>
    /// What happened when a sheet was saved, including every notification that was sent,
    /// so the screen can show them together in one summary.
    /// </summary>
    public sealed class AttendanceSaveResult
    {
        public AttendanceSaveResult(int savedRecords, InstructorAlert? instructorAlert, IReadOnlyList<StudentAbsenceNotice> notices)
        {
            SavedRecords = savedRecords;
            InstructorAlert = instructorAlert;
            Notices = notices ?? throw new ArgumentNullException(nameof(notices));
        }

        public int SavedRecords { get; }
        public InstructorAlert? InstructorAlert { get; }
        public IReadOnlyList<StudentAbsenceNotice> Notices { get; }

        public bool InstructorAlerted => InstructorAlert != null;
        public int StudentsNotified => Notices.Count;
        public bool HasNotifications => InstructorAlerted || Notices.Count > 0;

        /// <summary>
        /// Notifications of this save that could not be delivered yet. They stay in the outbox and are
        /// retried automatically (or shown as failed on the Notifications page).
        /// </summary>
        public int Undelivered { get; init; }
    }
}
