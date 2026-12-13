package com.ascentschools.mobile.wakeup

import android.content.Context
import com.ascentschools.mobile.data.api.WakeupCallDto

/**
 * Local copy of the school's wake-up setting (Phase 163), so the alarm can be rescheduled
 * after it rings, after a reboot, or offline. Separate prefs file from the session, so
 * logout (TokenStore.clear) doesn't touch it — rings are blocked for logged-out phones anyway.
 */
class WakeupStore(context: Context) {
    private val prefs = context.applicationContext.getSharedPreferences("ascent_wakeup", Context.MODE_PRIVATE)

    var schoolEnabled: Boolean
        get() = prefs.getBoolean("school_enabled", false)
        set(v) = prefs.edit().putBoolean("school_enabled", v).apply()

    /** Parent's own switch in the app menu — on by default. */
    var parentOn: Boolean
        get() = prefs.getBoolean("parent_on", true)
        set(v) = prefs.edit().putBoolean("parent_on", v).apply()

    /** IST "HH:mm". */
    var wakeTime: String
        get() = prefs.getString("wake_time", "06:00") ?: "06:00"
        set(v) = prefs.edit().putString("wake_time", v).apply()

    /** ISO weekdays (1 = Monday ... 7 = Sunday). */
    var days: Set<Int>
        get() = (prefs.getString("days", "") ?: "").split(',').mapNotNull { it.trim().toIntOrNull() }.toSet()
        set(v) = prefs.edit().putString("days", v.sorted().joinToString(",")).apply()

    /** "yyyy-MM-dd" school holidays (from the Calendar) for the coming ~90 days. */
    var holidays: Set<String>
        get() = (prefs.getString("holidays", "") ?: "").split(',').filter { it.isNotBlank() }.toSet()
        set(v) = prefs.edit().putString("holidays", v.joinToString(",")).apply()

    var serverVersion: Int
        get() = prefs.getInt("server_version", 0)
        set(v) = prefs.edit().putInt("server_version", v).apply()

    /** Version of the sound file actually on this phone (0 = none). */
    var installedVersion: Int
        get() = prefs.getInt("installed_version", 0)
        set(v) = prefs.edit().putInt("installed_version", v).apply()

    /** content:// URI of the installed sound, readable by the system notification player. */
    var soundUri: String?
        get() = prefs.getString("sound_uri", null)
        set(v) = prefs.edit().putString("sound_uri", v).apply()

    var nextTriggerAt: Long
        get() = prefs.getLong("next_trigger_at", 0L)
        set(v) = prefs.edit().putLong("next_trigger_at", v).apply()

    /** We showed the "allow Alarms & reminders" explanation once already. */
    var askedExactAlarm: Boolean
        get() = prefs.getBoolean("asked_exact_alarm", false)
        set(v) = prefs.edit().putBoolean("asked_exact_alarm", v).apply()

    fun saveFromServer(dto: WakeupCallDto) {
        schoolEnabled = dto.enabled && !dto.soundUrl.isNullOrBlank()
        if (!schoolEnabled) return
        wakeTime = dto.wakeTime ?: "06:00"
        days = dto.days.orEmpty().filter { it in 1..7 }.toSet()
        holidays = dto.holidays.orEmpty().toSet()
        serverVersion = dto.soundVersion
    }
}
