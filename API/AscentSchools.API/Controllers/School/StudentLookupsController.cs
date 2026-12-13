using AscentSchools.API.Filters;
using AscentSchools.Core.Constants;
using AscentSchools.Core.DTOs.School.StudentLookups;
using AscentSchools.Data.ConnectionFactory;
using AscentSchools.Data.Repositories.School;
using System.Net.Http;
using System.Web.Http;

namespace AscentSchools.API.Controllers.School
{
    /// <summary>
    /// School-editable dropdown values for the student form (Nationality / Religion / Caste Code).
    /// Read is open to any school user (the student form needs it); add/edit needs MASTER_DATA.MANAGE.
    /// Renaming a value does NOT rewrite students already saved with the old text.
    /// </summary>
    [RoutePrefix("school/student-lookups")]
    public class StudentLookupsController : BaseSchoolController
    {
        private readonly StudentLookupRepository _repo = new StudentLookupRepository(new TenantConnectionFactory());

        // GET school/student-lookups?category=
        [HttpGet, Route("")]
        public HttpResponseMessage Get([FromUri] string category = null)
        {
            string cat = null;
            if (!string.IsNullOrWhiteSpace(category))
            {
                cat = StudentLookupCategories.Normalize(category);
                if (cat == null) return BadRequest("Unknown category.");
            }

            // Migration not run yet — the form still gets the standard lists.
            if (!_repo.TableExists(Tenant.TenantDbName))
                return Ok(new { available = false, items = StudentLookupRepository.InMemoryDefaults(cat) });

            return Ok(new { available = true, items = _repo.GetAll(Tenant.TenantDbName, Tenant.SchoolId, cat) });
        }

        // POST school/student-lookups
        [HttpPost, Route("")]
        [RequirePermission(PermissionCodes.MasterData.Manage)]
        public HttpResponseMessage Create([FromBody] SaveStudentLookupRequest req)
        {
            var cat = StudentLookupCategories.Normalize(req?.Category);
            if (cat == null) return BadRequest("Unknown category.");
            var error = Validate(cat, req, out var value, out var status);
            if (error != null) return BadRequest(error);
            if (!_repo.TableExists(Tenant.TenantDbName))
                return BadRequest("Student lookups are not set up for this school yet (run student_lookup_values_migration.sql).");
            if (_repo.ValueExists(Tenant.TenantDbName, Tenant.SchoolId, cat, value))
                return BadRequest($"'{value}' already exists.");

            _repo.Create(Tenant.TenantDbName, Tenant.SchoolId, cat, value, req.DisplayOrder, status, Tenant.FullName);
            return Created(_repo.GetAll(Tenant.TenantDbName, Tenant.SchoolId, cat), "Value added.");
        }

        // PUT school/student-lookups/{id}
        [HttpPut, Route("{id:int}")]
        [RequirePermission(PermissionCodes.MasterData.Manage)]
        public HttpResponseMessage Update(int id, [FromBody] SaveStudentLookupRequest req)
        {
            if (!_repo.TableExists(Tenant.TenantDbName))
                return BadRequest("Student lookups are not set up for this school yet (run student_lookup_values_migration.sql).");
            var existing = _repo.GetById(Tenant.TenantDbName, Tenant.SchoolId, id);
            if (existing == null) return NotFound("Value not found.");

            var error = Validate(existing.Category, req, out var value, out var status);
            if (error != null) return BadRequest(error);
            if (_repo.ValueExists(Tenant.TenantDbName, Tenant.SchoolId, existing.Category, value, id))
                return BadRequest($"'{value}' already exists.");

            _repo.Update(Tenant.TenantDbName, Tenant.SchoolId, id, value, req.DisplayOrder, status);
            return Ok(_repo.GetAll(Tenant.TenantDbName, Tenant.SchoolId, existing.Category), "Value updated.");
        }

        private static string Validate(string cat, SaveStudentLookupRequest req, out string value, out string status)
        {
            value  = (req?.Value ?? "").Trim();
            status = string.Equals(req?.Status, "Inactive", System.StringComparison.OrdinalIgnoreCase) ? "Inactive" : "Active";
            if (value.Length == 0) return "Value is required.";
            var max = StudentLookupCategories.MaxLength[cat];
            if (value.Length > max) return $"Value must be {max} characters or fewer (the student field holds {max}).";
            if (req.DisplayOrder.HasValue && (req.DisplayOrder < 0 || req.DisplayOrder > 9999)) return "Order must be between 0 and 9999.";
            return null;
        }
    }
}
