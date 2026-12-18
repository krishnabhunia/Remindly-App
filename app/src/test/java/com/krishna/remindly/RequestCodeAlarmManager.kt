package com.krishna.remindly

import android.app.AlarmManager
import android.app.PendingIntent
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Implementation
import org.robolectric.annotation.Implements
import org.robolectric.shadows.ShadowAlarmManager
import java.util.WeakHashMap

/**
 * Robolectric 4.11 has no public getter for a queued alarm's PendingIntent. Capture its
 * request code at scheduling time. Robolectric still owns scheduling, replacement and
 * cancellation, and every assertion reads the current queue, including duplicates.
 */
@Implements(AlarmManager::class)
class RequestCodeAlarmManager : ShadowAlarmManager() {
    private val codes = WeakHashMap<ScheduledAlarm, Int>()

    @Implementation(minSdk = 23)
    override fun setExactAndAllowWhileIdle(type: Int, triggerAtMillis: Long, operation: PendingIntent) {
        super.setExactAndAllowWhileIdle(type, triggerAtMillis, operation)
        record(operation)
    }

    @Implementation(minSdk = 23)
    override fun setAndAllowWhileIdle(type: Int, triggerAtMillis: Long, operation: PendingIntent) {
        super.setAndAllowWhileIdle(type, triggerAtMillis, operation)
        record(operation)
    }

    private fun record(operation: PendingIntent) {
        val added = scheduledAlarms.single { it !in codes }
        codes[added] = shadowOf(operation).requestCode
    }

    fun scheduledCodes(): List<Int> = scheduledAlarms.map { codes.getValue(it) }
}

internal fun AlarmManager.scheduledRequestCodes() = (shadowOf(this) as RequestCodeAlarmManager).scheduledCodes()
