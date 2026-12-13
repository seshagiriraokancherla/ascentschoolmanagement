using AscentSchools.API.Helpers;
using AscentSchools.Core.DTOs.School.Attendance;
using AscentSchools.Data.ConnectionFactory;
using AscentSchools.Data.Repositories.School;
using System;
using System.Linq;
using System.Net.Http;
using System.Web.Http;

namespace AscentSchools.API.Controllers.School
{
    [RoutePrefix("school/attendance")]
    public class AttendanceController : BaseSchoolController
    {
        private readonly AttendanceRepository _repo;

        public AttendanceController()
        {
            _repo = new AttendanceRepository(new TenantConnectionFactory());
        }

        // GET /school/attendance?classId=5&sectionId=2&date=2025-01-15
        // sectionId is optional — omit it to load the whole class (all sections).
        [HttpGet, Route("")]
        public HttpResponseMessage GetAttendance([FromUri] int classId, [FromUri] string date, [FromUri] int? sectionId = null)
        {
            if (classId <= 0)
                return BadRequest("classId is required.");
            if (string.IsNullOrWhiteSpace(date) || !DateTime.TryParse(date, out _))
                return BadRequest("A valid date (yyyy-MM-dd) is required.");

            var grid = _repo.GetAttendanceGrid(Tenant.TenantDbName, Tenant.SchoolId, classId,
                                               sectionId > 0 ? sectionId : null, date);
            return Ok(grid);
        }

        // POST /school/attendance
        [HttpPost, Route("")]
        public HttpResponseMessage SaveAttendance([FromBody] SaveAttendanceRequest request)
        {
            if (request == null)
                return BadRequest("Request body is required.");
            if (request.ClassId <= 0)
                return BadRequest("classId is required.");
            if (string.IsNullOrWhiteSpace(request.Date) || !DateTime.TryParse(request.Date, out _))
                return BadRequest("A valid date (yyyy-MM-dd) is required.");
            if (request.Entries == null || !request.Entries.Any())
                return BadRequest("No entries provided.");

            var validStatuses = new[] { "Present", "Absent", "Late", "HalfDay", "Holiday" };
            if (request.Entries.Any(e => !validStatuses.Contains(e.Status)))
                return BadRequest("Status must be Present, Absent, Late, HalfDay or Holiday.");

            _repo.SaveAttendance(Tenant.TenantDbName, Tenant.SchoolId, Tenant.FullName, request);
            return Ok(true, "Attendance saved.");
        }

        // DELETE /school/attendance?classId=5&sectionId=2&date=2025-01-15
        // Hard-deletes attendance for a class on a date (so it can be re-marked).
        // sectionId is optional — omit it to delete the whole class (all sections).
        [HttpDelete, Route("")]
        public HttpResponseMessage DeleteAttendance([FromUri] int classId, [FromUri] string date, [FromUri] int? sectionId = null)
        {
            if (classId <= 0)
                return BadRequest("classId is required.");
            if (string.IsNullOrWhiteSpace(date) || !DateTime.TryParse(date, out _))
                return BadRequest("A valid date (yyyy-MM-dd) is required.");

            var count = _repo.DeleteAttendance(Tenant.TenantDbName, Tenant.SchoolId, classId,
                                               sectionId > 0 ? sectionId : null, date);
            return Ok(count, $"Deleted attendance for {count} student(s).");
        }

        // GET /school/attendance/summary?classId=5&sectionId=2&month=3&year=2025
        [HttpGet, Route("summary")]
        public HttpResponseMessage GetMonthlySummary(
            [FromUri] int classId, [FromUri] int sectionId, [FromUri] int month, [FromUri] int year)
        {
            if (classId <= 0 || sectionId <= 0 || month < 1 || month > 12 || year < 2000)
                return BadRequest("Valid classId, sectionId, month (1-12) and year are required.");

            var summary = _repo.GetMonthlySummary(Tenant.TenantDbName, Tenant.SchoolId, classId, sectionId, month, year);
            return Ok(summary);
        }

        // GET /school/attendance/month?classId=5&sectionId=2&month=6&year=2026
        // Monthly entry grid: students × days with stored statuses + holiday days.
        [HttpGet, Route("month")]
        public HttpResponseMessage GetMonthAttendance(
            [FromUri] int classId, [FromUri] int sectionId, [FromUri] int month, [FromUri] int year)
        {
            if (classId <= 0 || sectionId <= 0)
                return BadRequest("classId and sectionId are required.");
            if (month < 1 || month > 12 || year < 2000 || year > 2100)
                return BadRequest("Valid month (1-12) and year are required.");

            var today = TimeHelper.IstToday().ToString("yyyy-MM-dd");
            return Ok(_repo.GetMonthAttendance(Tenant.TenantDbName, Tenant.SchoolId,
                                               classId, sectionId, month, year, today));
        }

        // POST /school/attendance/month — save a month of P/A for one section in one go.
        [HttpPost, Route("month")]
        public HttpResponseMessage SaveMonthAttendance([FromBody] SaveMonthAttendanceRequest request)
        {
            if (request == null)
                return BadRequest("Request body is required.");
            if (request.ClassId <= 0 || request.SectionId <= 0)
                return BadRequest("classId and sectionId are required.");
            if (request.Month < 1 || request.Month > 12 || request.Year < 2000 || request.Year > 2100)
                return BadRequest("Valid month (1-12) and year are required.");
            if (request.Entries == null || request.Entries.Count == 0)
                return BadRequest("Nothing to save.");
            if (request.Entries.Count > 10000)
                return BadRequest("Too many entries in one save.");

            var validStatuses = new[] { "Present", "Absent", "Late", "HalfDay", "Holiday" };
            if (request.Entries.Any(e => !validStatuses.Contains(e.Status)))
                return BadRequest("Status must be Present, Absent, Late, HalfDay or Holiday.");

            int daysInMonth = DateTime.DaysInMonth(request.Year, request.Month);
            if (request.Entries.Any(e => e.Day < 1 || e.Day > daysInMonth))
                return BadRequest("A day is outside the selected month.");

            var today = TimeHelper.IstToday();
            if (request.Entries.Any(e => new DateTime(request.Year, request.Month, e.Day) > today))
                return BadRequest("Attendance cannot be saved for a future date.");

            if (request.Entries.GroupBy(e => new { e.StudentId, e.Day }).Any(g => g.Count() > 1))
                return BadRequest("The same student and day appears more than once.");

            var allowed = _repo.GetSectionStudentIds(Tenant.TenantDbName, Tenant.SchoolId,
                                                     request.ClassId, request.SectionId);
            if (request.Entries.Any(e => !allowed.Contains(e.StudentId)))
                return BadRequest("Some students do not belong to this class and section. Reload and try again.");

            var count = _repo.SaveMonthAttendance(Tenant.TenantDbName, Tenant.SchoolId, Tenant.FullName,
                                                  request.Month, request.Year, request.Entries);
            return Ok(count, $"Attendance saved ({count} entries).");
        }

        // GET /school/attendance/monthly-export?month=7&year=2026
        // Present-day counts for every student in the month — read by the sync tool
        // (X-Api-Key) and pushed into the legacy SAS_BulkAttendance table.
        [HttpGet, Route("monthly-export")]
        public HttpResponseMessage GetMonthlyExport([FromUri] int month, [FromUri] int year)
        {
            if (month < 1 || month > 12 || year < 2000)
                return BadRequest("Valid month (1-12) and year are required.");

            var rows = _repo.GetMonthlyPresentExport(Tenant.TenantDbName, Tenant.SchoolId, month, year);
            return Ok(rows);
        }
    }
}
