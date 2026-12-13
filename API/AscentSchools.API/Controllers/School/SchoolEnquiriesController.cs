using AscentSchools.API.Filters;
using AscentSchools.Core.Constants;
using AscentSchools.Core.DTOs.School.Enquiry;
using AscentSchools.Data.ConnectionFactory;
using AscentSchools.Data.Repositories.School;
using System;
using System.Linq;
using System.Net.Http;
using System.Web.Http;

namespace AscentSchools.API.Controllers.School
{
    /// <summary>
    /// Staff side of admission enquiries (Phase 159): list, detail and the "office use only"
    /// follow-up fields. Reuses the Student Profile permissions (no new code → no forced re-login).
    /// </summary>
    [RoutePrefix("school/enquiries")]
    public class SchoolEnquiriesController : BaseSchoolController
    {
        private static readonly string[] Statuses = { "Application", "Exam Test", "Interview", "Admission", "Drop" };

        private readonly EnquiryRepository _repo;

        public SchoolEnquiriesController()
        {
            _repo = new EnquiryRepository(new TenantConnectionFactory());
        }

        // GET school/enquiries?dateFrom=&dateTo=&status=&classId=&search=
        [HttpGet, Route("")]
        [RequirePermission(PermissionCodes.StudentProfile.View)]
        public HttpResponseMessage GetList(
            [FromUri] DateTime? dateFrom = null,
            [FromUri] DateTime? dateTo   = null,
            [FromUri] string    status   = null,
            [FromUri] int?      classId  = null,
            [FromUri] string    search   = null)
        {
            if (!_repo.TablesExist(Tenant.TenantDbName))
                return BadRequest("Admission enquiries are not set up on this school's database yet.");
            return Ok(_repo.GetList(Tenant.TenantDbName, Tenant.SchoolId, dateFrom, dateTo,
                string.IsNullOrWhiteSpace(status) ? null : status.Trim(),
                classId > 0 ? classId : null,
                string.IsNullOrWhiteSpace(search) ? null : search.Trim()));
        }

        // GET school/enquiries/{id}
        [HttpGet, Route("{id:int}")]
        [RequirePermission(PermissionCodes.StudentProfile.View)]
        public HttpResponseMessage GetById(int id)
        {
            var e = _repo.GetById(Tenant.TenantDbName, Tenant.SchoolId, id);
            return e == null ? NotFound("Enquiry not found.") : Ok(e);
        }

        // PUT school/enquiries/{id}/office
        [HttpPut, Route("{id:int}/office")]
        [RequirePermission(PermissionCodes.StudentProfile.Edit)]
        public HttpResponseMessage UpdateOffice(int id, [FromBody] UpdateEnquiryOfficeRequest r)
        {
            if (r == null) return BadRequest("Nothing to save.");
            r.Status = string.IsNullOrWhiteSpace(r.Status) ? "Application" : r.Status.Trim();
            if (!Statuses.Contains(r.Status)) return BadRequest("Invalid status.");

            string Clip(string v, int max) => string.IsNullOrWhiteSpace(v) ? null : (v.Trim().Length > max ? null : v.Trim());
            if ((r.CounselorRemarks?.Trim().Length ?? 0) > 1000 || (r.PrincipalRemarks?.Trim().Length ?? 0) > 1000)
                return BadRequest("Remarks can be at most 1000 characters.");
            if ((r.AttendedBy?.Trim().Length ?? 0) > 100 || (r.AssessmentAttendedBy?.Trim().Length ?? 0) > 100
                || (r.RegistrationNo?.Trim().Length ?? 0) > 50)
                return BadRequest("One of the fields is too long.");

            r.AttendedBy           = Clip(r.AttendedBy, 100);
            r.AssessmentAttendedBy = Clip(r.AssessmentAttendedBy, 100);
            r.RegistrationNo       = r.Registered == true ? Clip(r.RegistrationNo, 50) : null;
            r.CounselorRemarks     = Clip(r.CounselorRemarks, 1000);
            r.PrincipalRemarks     = Clip(r.PrincipalRemarks, 1000);

            var ok = _repo.UpdateOffice(Tenant.TenantDbName, Tenant.SchoolId, id, r, Tenant.FullName);
            return ok ? Ok(_repo.GetById(Tenant.TenantDbName, Tenant.SchoolId, id), "Saved.") : NotFound("Enquiry not found.");
        }
    }
}
