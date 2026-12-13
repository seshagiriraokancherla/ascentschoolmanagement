using System.Collections.Generic;

namespace AscentSchools.Core.DTOs.School.StudentLookups
{
    /// <summary>
    /// One value of a school-editable student dropdown (Nationality / Religion / Caste Code).
    /// The student columns stay plain text — this table only supplies the dropdown choices.
    /// </summary>
    public class StudentLookupDto
    {
        public int    LookupId     { get; set; }
        public string Category     { get; set; }
        public string Value        { get; set; }
        public int    DisplayOrder { get; set; }
        public string Status       { get; set; }
    }

    public class SaveStudentLookupRequest
    {
        public string Category     { get; set; }
        public string Value        { get; set; }
        public int?   DisplayOrder { get; set; }
        public string Status       { get; set; }
    }

    /// <summary>Categories, their column widths on <c>students</c>, and the default values each school starts with.</summary>
    public static class StudentLookupCategories
    {
        public const string Nationality = "Nationality";
        public const string Religion    = "Religion";
        public const string CasteCode   = "CasteCode";

        /// <summary>Max length = the matching students column (nationality 10, religion 20, caste_code 10).</summary>
        public static readonly Dictionary<string, int> MaxLength = new Dictionary<string, int>
        {
            { Nationality, 10 },
            { Religion,    20 },
            { CasteCode,   10 },
        };

        public static readonly Dictionary<string, string[]> Defaults = new Dictionary<string, string[]>
        {
            { Nationality, new[] { "India", "Others" } },
            { Religion,    new[] { "Hindu", "Muslim", "Christian", "Jain", "Buddhist", "Sikh" } },
            { CasteCode,   new[] { "OC", "BC-A", "BC-B", "BC-C", "BC-E", "SC", "ST" } },
        };

        /// <summary>Case-insensitive lookup of a category name; returns the canonical spelling or null.</summary>
        public static string Normalize(string category)
        {
            if (string.IsNullOrWhiteSpace(category)) return null;
            foreach (var k in MaxLength.Keys)
                if (string.Equals(k, category.Trim(), System.StringComparison.OrdinalIgnoreCase)) return k;
            return null;
        }
    }
}
