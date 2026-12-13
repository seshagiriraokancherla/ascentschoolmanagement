using System;
using System.Collections.Generic;

namespace AscentSchools.Core.DTOs.School.Reports
{
    // ── Fee Outstanding report ─────────────────────────────────────────────
    public class FeeOutstandingReportDto
    {
        /// <summary>Term / month columns for the term-wise view, in display order.</summary>
        public List<FeeOutstandingColumnDto> Columns { get; set; } = new List<FeeOutstandingColumnDto>();
        public List<FeeOutstandingRowDto>    Rows    { get; set; } = new List<FeeOutstandingRowDto>();
    }

    public class FeeOutstandingColumnDto
    {
        public string Key   { get; set; }   // "T{termId}" | "P{periodId}" | "X" (no term)
        public string Label { get; set; }
    }

    public class FeeOutstandingRowDto
    {
        public long    StudentId    { get; set; }
        public string  AdmissionNo  { get; set; }
        public string  StudentName  { get; set; }
        public int?    ClassId      { get; set; }
        public string  ClassName    { get; set; }
        public string  SectionName  { get; set; }
        public string  FatherMobile { get; set; }
        public decimal TotalFee     { get; set; }
        public decimal Concession   { get; set; }
        public decimal Paid         { get; set; }
        public decimal Outstanding  { get; set; }
        /// <summary>Outstanding per column, aligned with Columns; null = nothing due in that term.</summary>
        public List<decimal?> TermDue { get; set; } = new List<decimal?>();
    }

    // ── Split Settlement Transfers report (Phase 157) ──────────────────────
    public class RouteTransferReportDto
    {
        /// <summary>False when this school's DB has no split-settlement tables.</summary>
        public bool Available { get; set; } = true;
        /// <summary>One row per account (linked accounts, then the main account = RouteAccountId 0).</summary>
        public List<RouteTransferAccountSummaryDto> Accounts { get; set; } = new List<RouteTransferAccountSummaryDto>();
        /// <summary>One row per payment × account.</summary>
        public List<RouteTransferReportRowDto> Rows { get; set; } = new List<RouteTransferReportRowDto>();
        public int     Payments        { get; set; }
        public decimal TotalCollected  { get; set; }
        /// <summary>Razorpay charges taken from the split when the school bears them (0 in parent-pays mode).</summary>
        public decimal RazorpayCharges { get; set; }
    }

    public class RouteTransferAccountSummaryDto
    {
        public int     RouteAccountId    { get; set; }   // 0 = main account (fees with no rule)
        public string  AccountName       { get; set; }
        public string  RazorpayAccountId { get; set; }
        public string  BankAccountNo     { get; set; }
        public int     Payments          { get; set; }
        public decimal Amount            { get; set; }
    }

    public class RouteTransferReportRowDto
    {
        public DateTime PaymentDate       { get; set; }
        public string   ReceiptNo         { get; set; }
        public string   ReceiptStatus     { get; set; }
        public string   StudentName       { get; set; }
        public string   AdmissionNo       { get; set; }
        public string   ClassName         { get; set; }
        public string   SectionName       { get; set; }
        public int      RouteAccountId    { get; set; }
        public string   AccountName       { get; set; }
        public string   BankAccountNo     { get; set; }
        public string   FeeLines          { get; set; }
        public decimal  Amount            { get; set; }
        public decimal  OrderAmount       { get; set; }
        public string   PaymentId         { get; set; }
        public string   ExternalOrderId   { get; set; }
    }

    public class MobileAppAdoptionRowDto
    {
        public long     StudentId     { get; set; }
        public string   AdmissionNo   { get; set; }
        public string   StudentName   { get; set; }
        public string   ClassName     { get; set; }
        public string   SectionName   { get; set; }
        public bool     HasApp        { get; set; }
        public DateTime? LinkedAt     { get; set; }
        public DateTime? LastActiveAt { get; set; }   // best-effort, from FCM token last-refresh; null when unavailable
    }

    public class DetainedStudentRowDto
    {
        public long   StudentId      { get; set; }
        public string AdmissionNo    { get; set; }
        public string StudentName    { get; set; }
        public string ClassName      { get; set; }
        public string SectionName    { get; set; }
        public string AcademicYear   { get; set; }
        public string FatherName     { get; set; }
        public string FatherMobile   { get; set; }
        public string DetainedReason { get; set; }
    }

    public class RegularAbsenteeRowDto
    {
        public long   StudentId      { get; set; }
        public string AdmissionNo    { get; set; }
        public string StudentName    { get; set; }
        public string ClassName      { get; set; }
        public string SectionName    { get; set; }
        public string FatherName     { get; set; }
        public string FatherMobile   { get; set; }
        public int    AbsentDays     { get; set; }
        public string LastAbsentDate { get; set; }
        public string Status         { get; set; }
    }

    public class StrengthRowDto
    {
        public string ClassName   { get; set; }
        public string SectionName { get; set; }
        public int    Boys        { get; set; }
        public int    Girls       { get; set; }
        public int    Others      { get; set; }
        public int    Total       { get; set; }
    }

    public class AbsentRowDto
    {
        public string AttendanceDate { get; set; }
        public string AdmissionNo    { get; set; }
        public string StudentName    { get; set; }
        public string ClassName      { get; set; }
        public string SectionName    { get; set; }
        public string FatherName     { get; set; }
        public string FatherMobile   { get; set; }
    }

    public class TransportStudentRowDto
    {
        public string AdmissionNo   { get; set; }
        public string StudentName   { get; set; }
        public string ClassName     { get; set; }
        public string SectionName   { get; set; }
        public string RouteName     { get; set; }
        public string BusName       { get; set; }
        public string BusTrip       { get; set; }
        public string FatherName    { get; set; }
        public string FatherMobile  { get; set; }
    }

    public class AttendanceSheetDto
    {
        public int    Month       { get; set; }
        public int    Year        { get; set; }
        public int    DaysInMonth { get; set; }
        public string ClassName   { get; set; }
        public string SectionName { get; set; }
        public IEnumerable<AttendanceSheetRowDto> Rows { get; set; }
    }

    public class AttendanceSheetRowDto
    {
        public long   StudentId   { get; set; }
        public string AdmissionNo { get; set; }
        public string StudentName { get; set; }
        public int    Present     { get; set; }
        public int    Absent      { get; set; }
        public int    Late        { get; set; }
        public int    HalfDay     { get; set; }
        // Key = day-of-month (1–31), Value = "P" | "A" | "L" | "H" | ""
        public System.Collections.Generic.Dictionary<int, string> Days { get; set; }
    }

    public class DailyAttendanceSummaryRowDto
    {
        public string AttendanceDate { get; set; }
        public string ClassName      { get; set; }
        public string SectionName    { get; set; }
        public int    TotalStudents  { get; set; }
        public int    Present        { get; set; }
        public int    Absent         { get; set; }
        public int    Late           { get; set; }
        public int    HalfDay        { get; set; }
    }

    public class MonthlyAttendanceSheetDto
    {
        public string ClassName   { get; set; }
        public string SectionName { get; set; }
        public string AcademicYear { get; set; }
        // Ordered month keys "YYYY-MM" present in the data
        public System.Collections.Generic.List<string> Months { get; set; }
        public IEnumerable<MonthlyAttendanceRowDto> Rows { get; set; }
    }

    public class MonthlyAttendanceRowDto
    {
        public string AdmissionNo  { get; set; }
        public string StudentName  { get; set; }
        public int    TotalPresent { get; set; }
        public int    TotalAbsent  { get; set; }
        public int    TotalLate    { get; set; }
        public int    TotalHalfDay { get; set; }
        // Key = "YYYY-MM"
        public System.Collections.Generic.Dictionary<string, MonthCounts> MonthData { get; set; }
    }

    public class MonthCounts
    {
        public int Present { get; set; }
        public int Absent  { get; set; }
        public int Late    { get; set; }
        public int HalfDay { get; set; }
    }

    public class FailedStudentsDto
    {
        public string ExamName     { get; set; }
        public string AcademicYear { get; set; }
        public int    PassMarkPct  { get; set; }
        public System.Collections.Generic.List<string> Subjects { get; set; }
        public IEnumerable<FailedStudentRowDto> Rows { get; set; }
    }

    public class FailedStudentRowDto
    {
        public string  AdmissionNo   { get; set; }
        public string  StudentName   { get; set; }
        public string  ClassName     { get; set; }
        public string  SectionName   { get; set; }
        public int     FailedCount   { get; set; }
        public decimal TotalObtained { get; set; }
        public decimal TotalMax      { get; set; }
        public decimal Percentage    { get; set; }
        // Key = subject name, Value = "28/100" | "AB" | "—"
        public System.Collections.Generic.Dictionary<string, string> SubjectMarks { get; set; }
        // Subject names where student failed (for PDF summary column)
        public System.Collections.Generic.List<string> FailedSubjects { get; set; }
    }

    public class ClassToppersDto
    {
        public string ClassName    { get; set; }
        public string SectionName  { get; set; }
        public string AcademicYear { get; set; }
        public System.Collections.Generic.List<string> Subjects { get; set; }
        public IEnumerable<ClassTopperExamDto> Exams { get; set; }
    }

    public class ClassTopperExamDto
    {
        public string ExamName                    { get; set; }
        public IEnumerable<ExamTopperRowDto> Rows { get; set; }
    }

    public class ExamToppersDto
    {
        public string ExamName     { get; set; }
        public string AcademicYear { get; set; }
        public System.Collections.Generic.List<string> Subjects { get; set; }
        public IEnumerable<ExamTopperClassDto> Classes { get; set; }
    }

    public class ExamTopperClassDto
    {
        public string ClassName   { get; set; }
        public string SectionName { get; set; }
        public IEnumerable<ExamTopperRowDto> Rows { get; set; }
    }

    public class ExamTopperRowDto
    {
        public int     Rank          { get; set; }
        public string  AdmissionNo   { get; set; }
        public string  StudentName   { get; set; }
        public decimal TotalObtained { get; set; }
        public decimal TotalMax      { get; set; }
        public decimal Percentage    { get; set; }
        // Key = subject name, Value = "45/100" | "AB" | "—"
        public System.Collections.Generic.Dictionary<string, string> SubjectMarks { get; set; }
    }

    public class HomeworkStatementRowDto
    {
        public string AssignedDate { get; set; }
        public string ClassName    { get; set; }
        public string SubjectName  { get; set; }
        public string Title        { get; set; }
        public string Description  { get; set; }
        public string AssignedBy   { get; set; }
    }

    public class AcademicYearToppersDto
    {
        public string AcademicYear { get; set; }
        // Ordered exam names used as column headers
        public System.Collections.Generic.List<string> ExamNames { get; set; }
        public IEnumerable<AcademicYearTopperClassDto> Classes { get; set; }
    }

    public class AcademicYearTopperClassDto
    {
        public string ClassName   { get; set; }
        public string SectionName { get; set; }
        public IEnumerable<AcademicYearTopperRowDto> Rows { get; set; }
    }

    public class AcademicYearTopperRowDto
    {
        public int     Rank          { get; set; }
        public string  AdmissionNo   { get; set; }
        public string  StudentName   { get; set; }
        public decimal TotalObtained { get; set; }
        public decimal TotalMax      { get; set; }
        public decimal Percentage    { get; set; }
        // Key = exam name, Value = "obtained/max" or "—"
        public System.Collections.Generic.Dictionary<string, string> ExamTotals { get; set; }
    }

    public class AttendanceRegisterDto
    {
        public string ClassName   { get; set; }
        public string SectionName { get; set; }
        // Ordered working-day dates that have attendance records, format "YYYY-MM-DD"
        public System.Collections.Generic.List<string> Dates { get; set; }
        public IEnumerable<AttendanceRegisterRowDto> Rows { get; set; }
    }

    public class AttendanceRegisterRowDto
    {
        public int    SerialNo    { get; set; }
        public string AdmissionNo { get; set; }
        public string StudentName { get; set; }
        public int    Present     { get; set; }
        public int    Absent      { get; set; }
        public int    Late        { get; set; }
        public int    HalfDay     { get; set; }
        // Key = "YYYY-MM-DD", Value = "P" | "A" | "L" | "H"
        public System.Collections.Generic.Dictionary<string, string> DateData { get; set; }
    }
}
