package com.ascentschools.mobile.wakeup

import android.app.AlarmManager
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.ContentValues
import android.content.Context
import android.content.Intent
import android.media.AudioAttributes
import android.media.AudioManager
import android.net.Uri
import android.os.Build
import android.os.Environment
import android.provider.MediaStore
import android.provider.Settings
import androidx.core.app.NotificationCompat
import androidx.core.app.NotificationManagerCompat
import androidx.core.content.FileProvider
import com.ascentschools.mobile.MainActivity
import com.ascentschools.mobile.R
import com.ascentschools.mobile.data.api.RetrofitClient
import com.ascentschools.mobile.data.api.WakeupCallDto
import com.ascentschools.mobile.data.local.TokenStore
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.io.File
import java.net.HttpURLConnection
import java.net.URL
import java.time.LocalDate
import java.time.LocalTime
import java.time.ZoneId
import java.time.ZonedDateTime

/**
 * School morning wake-up alarm for parents (Phase 163).
 *
 * The school sets ONE time (IST), weekdays and a sound in the web app. The app:
 *  - fetches the setting on every home-screen open / child switch ([sync]),
 *  - keeps a local copy ([WakeupStore]) so the alarm survives offline use and reboots,
 *  - schedules the next ring with AlarmManager in Asia/Kolkata — never the phone's own zone,
 *  - rings by posting a notification whose channel plays the school's sound ONCE on the
 *    alarm stream (so it sounds in silent mode). No foreground service, no full-screen intent.
 *
 * Rings only for a logged-in PARENT; teachers / logged-out phones never ring.
 */
object WakeupManager {

    val IST: ZoneId = ZoneId.of("Asia/Kolkata")
    private const val REQUEST_CODE   = 7301
    private const val NOTIFICATION_ID = 7301
    private const val CHANNEL_PREFIX = "wakeup_"
    const val ACTION_RING = "com.ascentschools.mobile.wakeup.RING"
    const val EXTRA_TRIGGER_AT = "trigger_at"

    // ── Sync with the server ───────────────────────────────────────────────

    /** Fetch the school's setting, install a new sound if needed, reschedule. Never throws. */
    suspend fun sync(context: Context, tokenStore: TokenStore) {
        val app = context.applicationContext
        val store = WakeupStore(app)
        if (!isParentSession(tokenStore)) { cancel(app); return }

        val dto: WakeupCallDto? = runCatching {
            val resp = RetrofitClient.apiService.getWakeupCall()
            val body = resp.body()
            if (resp.isSuccessful && body?.success == true) body.data else null
        }.getOrNull()

        if (dto != null) {
            store.saveFromServer(dto)
            if (dto.enabled && !dto.soundUrl.isNullOrBlank() &&
                (store.installedVersion != dto.soundVersion || store.soundUri == null)) {
                runCatching { installSound(app, store, dto.soundUrl, dto.soundVersion) }
            }
        }
        schedule(app)
    }

    // ── Scheduling ─────────────────────────────────────────────────────────

    /** (Re)schedule the next ring from the stored setting, or cancel when it shouldn't ring. */
    fun schedule(context: Context) {
        val app = context.applicationContext
        val store = WakeupStore(app)
        val tokenStore = (app as com.ascentschools.mobile.AscentApp).tokenStore
        if (!store.schoolEnabled || !store.parentOn || !isParentSession(tokenStore)) { cancel(app); return }

        val next = nextTrigger(store, ZonedDateTime.now(IST)) ?: run { cancel(app); return }
        val triggerAt = next.toInstant().toEpochMilli()
        val am = app.getSystemService(AlarmManager::class.java) ?: return
        val pi = ringIntent(app, triggerAt)

        ensureSoundAccess(app, store)
        if (canScheduleExact(app)) {
            val show = PendingIntent.getActivity(
                app, REQUEST_CODE, Intent(app, MainActivity::class.java),
                PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT
            )
            am.setAlarmClock(AlarmManager.AlarmClockInfo(triggerAt, show), pi)
        } else {
            // Without "Alarms & reminders" permission: may arrive a few minutes late in Doze.
            am.setAndAllowWhileIdle(AlarmManager.RTC_WAKEUP, triggerAt, pi)
        }
        store.nextTriggerAt = triggerAt
    }

    fun cancel(context: Context) {
        val app = context.applicationContext
        app.getSystemService(AlarmManager::class.java)?.cancel(ringIntent(app, 0L))
        WakeupStore(app).nextTriggerAt = 0L
    }

    /** Next ring strictly after [now], on an allowed weekday, not a school holiday — all in IST. */
    fun nextTrigger(store: WakeupStore, now: ZonedDateTime): ZonedDateTime? {
        val time = runCatching { LocalTime.parse(store.wakeTime) }.getOrNull() ?: return null
        val days = store.days
        if (days.isEmpty()) return null
        val holidays = store.holidays
        val today = now.withZoneSameInstant(IST).toLocalDate()
        for (i in 0..400) {
            val date: LocalDate = today.plusDays(i.toLong())
            if (date.dayOfWeek.value !in days) continue
            if (date.toString() in holidays) continue
            val at = ZonedDateTime.of(date, time, IST)
            if (at.isAfter(now)) return at
        }
        return null
    }

    fun canScheduleExact(context: Context): Boolean =
        Build.VERSION.SDK_INT < Build.VERSION_CODES.S ||
            (context.getSystemService(AlarmManager::class.java)?.canScheduleExactAlarms() == true)

    /** Settings screen where the user allows "Alarms & reminders" (Android 12+). */
    fun exactAlarmSettingsIntent(context: Context): Intent? =
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S)
            Intent(Settings.ACTION_REQUEST_SCHEDULE_EXACT_ALARM, Uri.parse("package:${context.packageName}"))
        else null

    private fun ringIntent(context: Context, triggerAt: Long): PendingIntent =
        PendingIntent.getBroadcast(
            context, REQUEST_CODE,
            Intent(context, WakeupAlarmReceiver::class.java)
                .setAction(ACTION_RING)
                .putExtra(EXTRA_TRIGGER_AT, triggerAt),
            PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT
        )

    fun isParentSession(tokenStore: TokenStore): Boolean =
        tokenStore.isLoggedIn && tokenStore.userType != "teacher" && tokenStore.studentId > 0

    // ── Ringing ────────────────────────────────────────────────────────────

    /** Posts the wake-up notification; its channel plays the school's sound once. */
    fun ring(context: Context, studentName: String?) {
        val app = context.applicationContext
        val store = WakeupStore(app)
        ensureSoundAccess(app, store)
        val channelId = ensureChannel(app, store)

        val open = PendingIntent.getActivity(
            app, REQUEST_CODE, Intent(app, MainActivity::class.java)
                .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_CLEAR_TOP),
            PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT
        )
        val who = studentName?.trim()?.takeIf { it.isNotEmpty() }?.split(" ")?.firstOrNull()
        val builder = NotificationCompat.Builder(app, channelId)
            .setSmallIcon(R.mipmap.ic_launcher)
            .setContentTitle("Good morning! ☀️")
            .setContentText(if (who != null) "Time for $who to wake up and get ready for school." else "Time to wake up and get ready for school.")
            .setCategory(NotificationCompat.CATEGORY_ALARM)
            .setPriority(NotificationCompat.PRIORITY_HIGH)
            .setAutoCancel(true)
            .setContentIntent(open)
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.O) {
            // No channels before Android 8: sound is set on the notification itself.
            @Suppress("DEPRECATION")
            builder.setSound(store.soundUri?.let(Uri::parse) ?: Settings.System.DEFAULT_ALARM_ALERT_URI, AudioManager.STREAM_ALARM)
        }
        runCatching { NotificationManagerCompat.from(app).notify(NOTIFICATION_ID, builder.build()) }
    }

    /**
     * Channel sound can't change after creation, so each sound version gets its own channel
     * ("wakeup_v3"); older wake-up channels are deleted. Uses the alarm stream so it rings in silent mode.
     */
    private fun ensureChannel(context: Context, store: WakeupStore): String {
        val soundUri = store.soundUri?.let(Uri::parse)
        val id = if (soundUri != null) "${CHANNEL_PREFIX}v${store.installedVersion}" else "${CHANNEL_PREFIX}default"
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.O) return id

        val nm = context.getSystemService(NotificationManager::class.java) ?: return id
        nm.notificationChannels.filter { it.id.startsWith(CHANNEL_PREFIX) && it.id != id }
            .forEach { nm.deleteNotificationChannel(it.id) }
        if (nm.getNotificationChannel(id) == null) {
            val ch = NotificationChannel(id, "Morning wake-up call", NotificationManager.IMPORTANCE_HIGH).apply {
                description = "The school's morning alarm to wake your child up"
                setSound(
                    soundUri ?: Settings.System.DEFAULT_ALARM_ALERT_URI,
                    AudioAttributes.Builder()
                        .setUsage(AudioAttributes.USAGE_ALARM)
                        .setContentType(AudioAttributes.CONTENT_TYPE_SONIFICATION)
                        .build()
                )
                enableVibration(true)
            }
            nm.createNotificationChannel(ch)
        }
        return id
    }

    // ── Sound file ─────────────────────────────────────────────────────────

    /**
     * Downloads the school's sound and puts it where the system notification player can read it:
     * Android 10+ → the shared Alarms folder via MediaStore (no permission needed);
     * older → app storage shared through a FileProvider + a read grant to the system UI.
     */
    private suspend fun installSound(context: Context, store: WakeupStore, relativeUrl: String, version: Int) =
        withContext(Dispatchers.IO) {
            val url = RetrofitClient.resolveMedia(relativeUrl)
            val ext = relativeUrl.substringAfterLast('.', "mp3").lowercase().takeIf { it == "mp3" || it == "wav" } ?: "mp3"
            val bytes = download(url)
            val mime = if (ext == "wav") "audio/wav" else "audio/mpeg"
            val name = "school_wakeup_v$version.$ext"

            val newUri: Uri = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
                store.soundUri?.let { old -> runCatching { context.contentResolver.delete(Uri.parse(old), null, null) } }
                val values = ContentValues().apply {
                    put(MediaStore.Audio.Media.DISPLAY_NAME, name)
                    put(MediaStore.Audio.Media.MIME_TYPE, mime)
                    put(MediaStore.Audio.Media.RELATIVE_PATH, Environment.DIRECTORY_ALARMS + "/School Wakeup")
                    put(MediaStore.Audio.Media.IS_ALARM, 1)
                    put(MediaStore.Audio.Media.IS_PENDING, 1)
                }
                val resolver = context.contentResolver
                val uri = resolver.insert(MediaStore.Audio.Media.getContentUri(MediaStore.VOLUME_EXTERNAL_PRIMARY), values)
                    ?: error("Could not save the wake-up sound")
                resolver.openOutputStream(uri)?.use { it.write(bytes) } ?: error("Could not write the wake-up sound")
                resolver.update(uri, ContentValues().apply { put(MediaStore.Audio.Media.IS_PENDING, 0) }, null, null)
                uri
            } else {
                val dir = File(context.filesDir, "wakeup").apply { mkdirs() }
                dir.listFiles()?.forEach { it.delete() }
                val file = File(dir, name).apply { writeBytes(bytes) }
                FileProvider.getUriForFile(context, "${context.packageName}.wakeupfiles", file)
            }
            store.soundUri = newUri.toString()
            store.installedVersion = version
            ensureSoundAccess(context, store)
        }

    /** Pre-Android-10 only: the system UI plays channel/notification sounds and needs a read grant. */
    private fun ensureSoundAccess(context: Context, store: WakeupStore) {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) return
        val uri = store.soundUri?.let(Uri::parse) ?: return
        runCatching {
            context.grantUriPermission("com.android.systemui", uri, Intent.FLAG_GRANT_READ_URI_PERMISSION)
            context.grantUriPermission("android", uri, Intent.FLAG_GRANT_READ_URI_PERMISSION)
        }
    }

    private fun download(url: String): ByteArray {
        val conn = (URL(url).openConnection() as HttpURLConnection).apply {
            connectTimeout = 15_000
            readTimeout = 30_000
        }
        try {
            if (conn.responseCode != 200) error("HTTP ${conn.responseCode}")
            val bytes = conn.inputStream.use { it.readBytes() }
            if (bytes.isEmpty() || bytes.size > 3 * 1024 * 1024) error("Unexpected sound size")
            return bytes
        } finally {
            conn.disconnect()
        }
    }
}
