using AscentSchools.Core.DTOs.School.StudentLookups;
using AscentSchools.Data.ConnectionFactory;
using Dapper;
using System.Collections.Generic;
using System.Linq;

namespace AscentSchools.Data.Repositories.School
{
    /// <summary>
    /// student_lookup_values — school-editable dropdown values for the student form
    /// (Nationality / Religion / Caste Code). Defaults are seeded lazily per school the
    /// first time a category is read, so new schools need no script.
    /// </summary>
    public class StudentLookupRepository
    {
        private readonly IConnectionFactory _db;
        public StudentLookupRepository(IConnectionFactory db) { _db = db; }

        // No schema prefix: hosted tenant tables live in the login's default schema.
        public bool TableExists(string db)
        {
            using (var conn = _db.GetTenantConnection(db))
                return conn.ExecuteScalar<int?>("SELECT OBJECT_ID('student_lookup_values')") != null;
        }

        /// <summary>Defaults as DTOs (not stored) — used when the table doesn't exist yet.</summary>
        public static List<StudentLookupDto> InMemoryDefaults(string category = null)
        {
            return StudentLookupCategories.Defaults
                .Where(kv => category == null || kv.Key == category)
                .SelectMany(kv => kv.Value.Select((v, i) => new StudentLookupDto
                {
                    LookupId = 0, Category = kv.Key, Value = v, DisplayOrder = (i + 1) * 10, Status = "Active",
                }))
                .ToList();
        }

        public List<StudentLookupDto> GetAll(string db, int schoolId, string category = null)
        {
            using (var conn = _db.GetTenantConnection(db))
            {
                EnsureDefaults(conn, schoolId);
                return conn.Query<StudentLookupDto>(
                    @"SELECT lookup_id LookupId, category Category, value Value,
                             display_order DisplayOrder, status Status
                      FROM student_lookup_values
                      WHERE school_id = @schoolId AND (@category IS NULL OR category = @category)
                      ORDER BY category, display_order, value",
                    new { schoolId, category }).ToList();
            }
        }

        // A category with no rows at all for this school gets the defaults. Values are only
        // ever deactivated (never deleted), so an emptied list can't be re-seeded by accident.
        private static void EnsureDefaults(System.Data.IDbConnection conn, int schoolId)
        {
            var present = new HashSet<string>(conn.Query<string>(
                "SELECT DISTINCT category FROM student_lookup_values WHERE school_id = @schoolId",
                new { schoolId }));

            foreach (var kv in StudentLookupCategories.Defaults)
            {
                if (present.Contains(kv.Key)) continue;
                for (int i = 0; i < kv.Value.Length; i++)
                {
                    conn.Execute(
                        @"IF NOT EXISTS (SELECT 1 FROM student_lookup_values
                                         WHERE school_id = @schoolId AND category = @category AND value = @value)
                          INSERT INTO student_lookup_values (school_id, category, value, display_order, status, created_by)
                          VALUES (@schoolId, @category, @value, @order, 'Active', 'system')",
                        new { schoolId, category = kv.Key, value = kv.Value[i], order = (i + 1) * 10 });
                }
            }
        }

        /// <summary>Same value already in the category (case-insensitive under the default collation)?</summary>
        public bool ValueExists(string db, int schoolId, string category, string value, int excludeId = 0)
        {
            using (var conn = _db.GetTenantConnection(db))
                return conn.ExecuteScalar<int>(
                    @"SELECT COUNT(1) FROM student_lookup_values
                      WHERE school_id = @schoolId AND category = @category AND value = @value AND lookup_id <> @excludeId",
                    new { schoolId, category, value, excludeId }) > 0;
        }

        public StudentLookupDto GetById(string db, int schoolId, int id)
        {
            using (var conn = _db.GetTenantConnection(db))
                return conn.QueryFirstOrDefault<StudentLookupDto>(
                    @"SELECT lookup_id LookupId, category Category, value Value,
                             display_order DisplayOrder, status Status
                      FROM student_lookup_values WHERE lookup_id = @id AND school_id = @schoolId",
                    new { id, schoolId });
        }

        public void Create(string db, int schoolId, string category, string value, int? displayOrder, string status, string createdBy)
        {
            using (var conn = _db.GetTenantConnection(db))
            {
                EnsureDefaults(conn, schoolId);   // first add must not suppress the defaults
                conn.Execute(
                    @"INSERT INTO student_lookup_values (school_id, category, value, display_order, status, created_by)
                      VALUES (@schoolId, @category, @value,
                              ISNULL(@displayOrder, (SELECT ISNULL(MAX(display_order), 0) + 10 FROM student_lookup_values
                                                     WHERE school_id = @schoolId AND category = @category)),
                              @status, @createdBy)",
                    new { schoolId, category, value, displayOrder, status, createdBy });
            }
        }

        public void Update(string db, int schoolId, int id, string value, int? displayOrder, string status)
        {
            using (var conn = _db.GetTenantConnection(db))
                conn.Execute(
                    @"UPDATE student_lookup_values
                      SET value = @value, display_order = ISNULL(@displayOrder, display_order), status = @status
                      WHERE lookup_id = @id AND school_id = @schoolId",
                    new { id, schoolId, value, displayOrder, status });
        }
    }
}
