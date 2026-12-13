using System;
using System.Collections.Generic;

namespace AscentSchools.Core.DTOs.School.WakeupCall
{
    /// <summary>School web app view of the wake-up call setting (Phase 163).</summary>
    public class WakeupCallSettingsDto
    {
        public bool IsEnabled { get; set; }
        /// <summary>IST wall-clock time, "HH:mm".</summary>
        public string WakeTime { get; set; } = "06:00";
        /// <summary>ISO weekdays: 1 = Monday ... 7 = Sunday.</summary>
        public List<int> Days { get; set; } = new List<int> { 1, 2, 3, 4, 5, 6 };
        /// <summary>Relative path under the API (e.g. /Uploads/wakeup/11/wakeup_v2.mp3); null = no sound uploaded.</summary>
        public string SoundPath { get; set; }
        public string SoundFileName { get; set; }
        public int SoundVersion { get; set; }
        public string UpdatedBy { get; set; }
        public DateTime? UpdatedAt { get; set; }
    }

    public class SaveWakeupCallRequest
    {
        public bool IsEnabled { get; set; }
        public string WakeTime { get; set; }
        public List<int> Days { get; set; }
    }

    /// <summary>What the parent app needs to schedule the alarm.</summary>
    public class MobileWakeupCallDto
    {
        public bool Enabled { get; set; }
        public string WakeTime { get; set; }
        public List<int> Days { get; set; } = new List<int>();
        /// <summary>Relative to the API base; the app resolves it like other media paths.</summary>
        public string SoundUrl { get; set; }
        public int SoundVersion { get; set; }
        /// <summary>School holidays (Calendar, category Holiday) from today (IST) for the next 90 days, "yyyy-MM-dd".</summary>
        public List<string> Holidays { get; set; } = new List<string>();
    }
}
