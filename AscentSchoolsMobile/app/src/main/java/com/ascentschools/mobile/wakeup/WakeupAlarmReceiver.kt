package com.ascentschools.mobile.wakeup

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import com.ascentschools.mobile.data.local.TokenStore
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.launch
import kotlinx.coroutines.withTimeoutOrNull

/** Fires at the wake-up time: rings once, then schedules the next day (Phase 163). */
class WakeupAlarmReceiver : BroadcastReceiver() {

    override fun onReceive(context: Context, intent: Intent) {
        if (intent.action != WakeupManager.ACTION_RING) return
        val app = context.applicationContext
        val tokenStore = (app as com.ascentschools.mobile.AscentApp).tokenStore
        val store = WakeupStore(app)

        if (!WakeupManager.isParentSession(tokenStore) || !store.schoolEnabled || !store.parentOn) {
            WakeupManager.cancel(app)
            return
        }

        // Skip a ring delivered far too late (phone was off / alarm deferred for a long time).
        val due = intent.getLongExtra(WakeupManager.EXTRA_TRIGGER_AT, 0L)
        val late = due > 0 && System.currentTimeMillis() - due > 30 * 60 * 1000L
        if (!late) WakeupManager.ring(app, tokenStore.studentName)

        // Refresh the setting (picks up new holidays / time changes) then schedule the next ring.
        val pending = goAsync()
        CoroutineScope(SupervisorJob() + Dispatchers.IO).launch {
            try {
                withTimeoutOrNull(8_000) { WakeupManager.sync(app, tokenStore) }
            } catch (_: Throwable) {
            } finally {
                runCatching { WakeupManager.schedule(app) }
                pending.finish()
            }
        }
    }
}

/** Re-creates the alarm after a reboot, an app update, or the exact-alarm permission changing. */
class WakeupRescheduleReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        runCatching { WakeupManager.schedule(context.applicationContext) }
    }
}
