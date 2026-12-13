using AscentSchools.Core.DTOs.School.WakeupCall;
using AscentSchools.Data.ConnectionFactory;
using Dapper;
using System;
using System.Collections.Generic;
using System.Linq;

namespace AscentSchools.Data.Repositories.School
{
    /// <summary>
    /// Wake-up call setting per school branch (tenant table wakeup_call_settings, Phase 163).
    /// "Now" is passed in by the caller (IST) — this project can't reach TimeHelper.
    /// </summary>
    public class WakeupCallRepository
    {
        private readonly IConnectionFactory _db;
        public WakeupCallRepository(IConnectionFactory db) { _db = db; }

        private class Row
        {
            public bool IsEnabled { get; set; }
            public string WakeTime { get; set; }
            public string Days { get; set; }
            public string SoundPath { get; set; }
            public string SoundFileName { get; set; }
            public int SoundVersion { get; set; }
            public string UpdatedBy { get; set; }
            public DateTime? UpdatedAt { get; set; }
        }

        /// <summary>True once wakeup_call_migration.sql has run on this tenant DB.</summary>
        public bool TableExists(string db)
        {
            using (var conn = _db.GetTenantConnection(db))
                return conn.ExecuteScalar<int?>("SELECT OBJECT_ID('wakeup_call_settings')") != null;
        }

        /// <summary>The school's setting, or null when it has never been saved.</summary>
        public WakeupCallSettingsDto Get(string db, int schoolId)
        {
            Row r;
            using (var conn = _db.GetTenantConnection(db))
                r = conn.QueryFirstOrDefault<Row>(
                    @"SELECT is_enabled IsEnabled, wake_time WakeTime, days Days, sound_path SoundPath,
                             sound_file_name SoundFileName, sound_version SoundVersion,
                             updated_by UpdatedBy, updated_at UpdatedAt
                      FROM wakeup_call_settings WHERE school_id = @schoolId", new { schoolId });
            if (r == null) return null;
            return new WakeupCallSettingsDto
            {
                IsEnabled     = r.IsEnabled,
                WakeTime      = r.WakeTime,
                Days          = ParseDays(r.Days),
                SoundPath     = r.SoundPath,
                SoundFileName = r.SoundFileName,
                SoundVersion  = r.SoundVersion,
                UpdatedBy     = r.UpdatedBy,
                UpdatedAt     = r.UpdatedAt
            };
        }

        public void Save(string db, int schoolId, bool enabled, string wakeTime, IEnumerable<int> days,
                         string updatedBy, DateTime nowIst)
        {
            var daysCsv = string.Join(",", days.Distinct().OrderBy(d => d));
            using (var conn = _db.GetTenantConnection(db))
                conn.Execute(
                    @"IF EXISTS (SELECT 1 FROM wakeup_call_settings WITH (UPDLOCK, HOLDLOCK) WHERE school_id = @schoolId)
                          UPDATE wakeup_call_settings
                             SET is_enabled = @enabled, wake_time = @wakeTime, days = @daysCsv,
                                 updated_by = @updatedBy, updated_at = @nowIst
                           WHERE school_id = @schoolId
                      ELSE
                          INSERT INTO wakeup_call_settings (school_id, is_enabled, wake_time, days, updated_by, updated_at)
                          VALUES (@schoolId, @enabled, @wakeTime, @daysCsv, @updatedBy, @nowIst)",
                    new { schoolId, enabled, wakeTime, daysCsv, updatedBy, nowIst });
        }

        /// <summary>Records a newly uploaded sound; creates the row if needed. Version must be the next version.</summary>
        public void SetSound(string db, int schoolId, string soundPath, string fileName, int version,
                             string updatedBy, DateTime nowIst)
        {
            using (var conn = _db.GetTenantConnection(db))
                conn.Execute(
                    @"IF EXISTS (SELECT 1 FROM wakeup_call_settings WITH (UPDLOCK, HOLDLOCK) WHERE school_id = @schoolId)
                          UPDATE wakeup_call_settings
                             SET sound_path = @soundPath, sound_file_name = @fileName, sound_version = @version,
                                 updated_by = @updatedBy, updated_at = @nowIst
                           WHERE school_id = @schoolId
                      ELSE
                          INSERT INTO wakeup_call_settings (school_id, sound_path, sound_file_name, sound_version, updated_by, updated_at)
                          VALUES (@schoolId, @soundPath, @fileName, @version, @updatedBy, @nowIst)",
                    new { schoolId, soundPath, fileName, version, updatedBy, nowIst });
        }

        /// <summary>Removes the sound; the alarm is switched off too (it can't ring without one).</summary>
        public void ClearSound(string db, int schoolId, string updatedBy, DateTime nowIst)
        {
            using (var conn = _db.GetTenantConnection(db))
                conn.Execute(
                    @"UPDATE wakeup_call_settings
                         SET sound_path = NULL, sound_file_name = NULL, is_enabled = 0,
                             updated_by = @updatedBy, updated_at = @nowIst
                       WHERE school_id = @schoolId",
                    new { schoolId, updatedBy, nowIst });
        }

        /// <summary>Every date in [from, to] covered by an Active Holiday calendar entry.</summary>
        public List<DateTime> GetHolidayDates(string db, int schoolId, DateTime from, DateTime to)
        {
            IEnumerable<(DateTime Start, DateTime End)> ranges;
            using (var conn = _db.GetTenantConnection(db))
                ranges = conn.Query<(DateTime Start, DateTime End)>(
                    @"SELECT start_date, end_date FROM calendar_events
                      WHERE school_id = @schoolId AND status = 'Active' AND category = 'Holiday'
                        AND end_date >= @from AND start_date <= @to",
                    new { schoolId, from = from.Date, to = to.Date });

            var set = new SortedSet<DateTime>();
            foreach (var r in ranges)
                for (var d = (r.Start.Date < from.Date ? from.Date : r.Start.Date);
                     d <= r.End.Date && d <= to.Date; d = d.AddDays(1))
                    set.Add(d);
            return set.ToList();
        }

        private static List<int> ParseDays(string csv)
        {
            var list = new List<int>();
            if (string.IsNullOrWhiteSpace(csv)) return list;
            foreach (var p in csv.Split(','))
                if (int.TryParse(p.Trim(), out var d) && d >= 1 && d <= 7 && !list.Contains(d)) list.Add(d);
            list.Sort();
            return list;
        }
    }
}
