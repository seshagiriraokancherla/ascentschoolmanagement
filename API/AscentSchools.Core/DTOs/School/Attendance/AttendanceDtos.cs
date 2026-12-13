using System;
using System.Collections.Generic;

namespace AscentSchools.Core.DTOs.School.Attendance
{
    public class AttendanceStudentDto
    {
        public long   StudentId   { get; set; }
        public string StudentName { get; set; }
        public string AdmissionNo { get; set; }
        public string SectionName { get; set; }  // useful for class-level views (section not filtered)
        public string Status      { get; set; }  // Present / Absent / Late / HalfDay / Holiday — null if not yet marked
        public string Remarks     { get; set; }
    }

    public class AttendanceGridDto
    {
        public int    ClassId    { get; set; }
        public string ClassName  { get; set; }
        public string Date       { get; set; }  // yyyy-MM-dd
        public bool   IsMarked   { get; set; }  // true if at least one record exists for this date
        public IEnumerable<AttendanceStudentDto> Students { get; set; }
    }

    public class SaveAttendanceRequest
    {
        public int    ClassId { get; set; }
        public string Date    { get; set; }  // yyyy-MM-dd
        public IEnumerable<AttendanceEntryDto> Entries { get; set; }
    }

    public class AttendanceEntryDto
    {
        public long   StudentId { get; set; }
        public string Status    { get; set; }
        public string Remarks   { get; set; }
    }

    // One row per student per academic year: how many days they were present in a
    // given month. Consumed by the sync tool's Attendance Summary tab, which pushes
    // it into the legacy SAS_BulkAttendance table.
    public class AttendanceMonthlyExportDto
    {
        public string AdmissionNo      { get; set; }
        public int    NoOfDaysPresent  { get; set; }
        public string AcademicYear     { get; set; }
    }

    // Monthly summary — used by reports / dashboard
    public class AttendanceMonthlySummaryDto
    {
        public string StudentName  { get; set; }
        public string AdmissionNo  { get; set; }
        public int    PresentDays  { get; set; }
        public int    AbsentDays   { get; set; }
        public int    LateDays     { get; set; }
        public int    HalfDayDays  { get; set; }
        public int    TotalMarked  { get; set; }
    }

    // ── Monthly entry grid (Attendance → Monthly Entry) ───────────────────────
    public class MonthAttendanceDto
    {
        public int    Month       { get; set; }
        public int    Year        { get; set; }
        public int    DaysInMonth { get; set; }
        public string ClassName   { get; set; }
        public string SectionName { get; set; }
        public string Today       { get; set; }   // yyyy-MM-dd, IST — later days are not editable
        public List<int> HolidayDays { get; set; } // days covered by a Holiday calendar event
        public List<MonthAttendanceStudentDto> Students { get; set; }
    }

    public class MonthAttendanceStudentDto
    {
        public long   StudentId   { get; set; }
        public string AdmissionNo { get; set; }
        public string StudentName { get; set; }
        // Key = day of month, Value = stored status (Present/Absent/Late/HalfDay/Holiday)
        public Dictionary<int, string> Days { get; set; }
    }

    public class SaveMonthAttendanceRequest
    {
        public int ClassId   { get; set; }
        public int SectionId { get; set; }
        public int Month     { get; set; }
        public int Year      { get; set; }
        public List<MonthAttendanceEntryDto> Entries { get; set; }
    }

    public class MonthAttendanceEntryDto
    {
        public long   StudentId { get; set; }
        public int    Day       { get; set; }
        public string Status    { get; set; }
    }
}
