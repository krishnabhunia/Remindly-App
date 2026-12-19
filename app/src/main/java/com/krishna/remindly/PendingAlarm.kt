package com.krishna.remindly

import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import android.media.AudioAttributes
import android.media.RingtoneManager
import androidx.core.app.NotificationCompat
import androidx.core.app.NotificationManagerCompat
import java.util.Calendar
import java.util.TimeZone

/**
 * The Today's Pending alarm as it is stored and synced (2.45, round 8 part 3). One record for the phone and the PC:
 * it rides the settings document under "pendingAlarm" and the newer copy wins, so a change on one device reaches the
 * other. Field names are the same in Windows' PendingAlarmSettings. Every field has a default, so a copy that misses
 * a field reads the default.
 */
data class PendingAlarm(
    val on: Boolean = true,                 // ring while Today's Pending has pending tasks
    val gapMin: Int = 30,                   // minutes between rings: one of PENDING_ALARM_GAPS
    val fromMin: Int = 480,                 // ring between these two times of the day (minutes after midnight)
    val toMin: Int = 1320,
    val nextDay: String = PENDING_ALARM_CARRY,   // CARRY: carried-over tasks ring again the next day · QUIET: they do not
    val ringFor: String = PENDING_ALARM_ALL,     // ALL: every pending task · DUE: only tasks due today or earlier
    val popup: Boolean = true,
    val sound: Boolean = true,
    val stoppedDay: String? = null,         // "Stop for today": the day ("2026-12-19") the alarm was stopped for
    val updatedAt: Long = 0L
)

const val PENDING_ALARM_CARRY = "CARRY"
const val PENDING_ALARM_QUIET = "QUIET"
const val PENDING_ALARM_ALL = "ALL"
const val PENDING_ALARM_DUE = "DUE"

/** The fourteen gaps Krishna asked for: 15, 30, 45 minutes and 1, 2, 3, 4, 5, 6, 8, 10, 12, 16, 20 hours. */
val PENDING_ALARM_GAPS = listOf(15, 30, 45, 60, 120, 180, 240, 300, 360, 480, 600, 720, 960, 1200)

fun pendingAlarmGapLabel(minutes: Int): String = if (minutes < 60) "$minutes min" else "${minutes / 60} h"

fun normalizePendingAlarmNextDay(code: String?): String =
    if (code?.trim().equals(PENDING_ALARM_QUIET, ignoreCase = true)) PENDING_ALARM_QUIET else PENDING_ALARM_CARRY

fun normalizePendingAlarmRingFor(code: String?): String =
    if (code?.trim().equals(PENDING_ALARM_DUE, ignoreCase = true)) PENDING_ALARM_DUE else PENDING_ALARM_ALL

private val DAY_KEY = Regex("""\d{4}-\d{2}-\d{2}""")

/** A record every rule can trust: a known gap, hours that make a day, known codes. */
@Suppress("USELESS_CAST")
fun healPendingAlarm(a: PendingAlarm?): PendingAlarm {
    val s = a ?: PendingAlarm()
    val gap = when {
        s.gapMin <= 0 -> 30
        s.gapMin in PENDING_ALARM_GAPS -> s.gapMin
        else -> PENDING_ALARM_GAPS.minByOrNull { kotlin.math.abs(it - s.gapMin) } ?: 30
    }
    var from = s.fromMin.coerceIn(0, 1439)
    var to = s.toMin.coerceIn(0, 1439)
    if (to <= from) { from = 480; to = 1320 }
    return s.copy(
        gapMin = gap, fromMin = from, toMin = to,
        nextDay = normalizePendingAlarmNextDay(s.nextDay as String?), ringFor = normalizePendingAlarmRingFor(s.ringFor as String?),
        stoppedDay = (s.stoppedDay as String?)?.takeIf { DAY_KEY.matches(it) }, updatedAt = s.updatedAt.coerceAtLeast(0L)
    )
}

/** The newer of two copies (this phone's and the account's). An equal pair keeps [mine]. */
fun newerPendingAlarm(mine: PendingAlarm?, theirs: PendingAlarm?): PendingAlarm = when {
    theirs == null -> healPendingAlarm(mine)
    mine == null -> healPendingAlarm(theirs)
    else -> healPendingAlarm(if (theirs.updatedAt > mine.updatedAt) theirs else mine)
}

/** A change made now: stamped newer than the copy it replaces, so it wins on the other device. */
fun changedPendingAlarm(changed: PendingAlarm, before: PendingAlarm?, now: Long): PendingAlarm {
    val was = before?.updatedAt ?: 0L
    return healPendingAlarm(changed).copy(updatedAt = maxOf(now, if (was == Long.MAX_VALUE) was else was + 1L))
}

private fun calendarAt(now: Long, zone: TimeZone): Calendar = Calendar.getInstance(zone).apply { timeInMillis = now }

fun pendingAlarmDayKey(now: Long, zone: TimeZone = TimeZone.getDefault()): String {
    val c = calendarAt(now, zone)
    return "%04d-%02d-%02d".format(java.util.Locale.ROOT, c.get(Calendar.YEAR), c.get(Calendar.MONTH) + 1, c.get(Calendar.DAY_OF_MONTH))
}

/** True on the day "Stop for today" (or "Pause for today") was chosen. */
fun pendingAlarmStopped(a: PendingAlarm, now: Long, zone: TimeZone = TimeZone.getDefault()): Boolean =
    a.stoppedDay == pendingAlarmDayKey(now, zone)

fun stopPendingAlarm(a: PendingAlarm, now: Long, zone: TimeZone = TimeZone.getDefault()): PendingAlarm =
    changedPendingAlarm(a.copy(stoppedDay = pendingAlarmDayKey(now, zone)), a, now)

fun resumePendingAlarm(a: PendingAlarm, now: Long): PendingAlarm = changedPendingAlarm(a.copy(stoppedDay = null), a, now)

private fun minuteOfDay(ms: Long, zone: TimeZone): Int = calendarAt(ms, zone).let { it.get(Calendar.HOUR_OF_DAY) * 60 + it.get(Calendar.MINUTE) }

/**
 * The clock time [minute] (minutes after midnight) on the day of [now]. The hour and minute are set as clock time,
 * never added to midnight: on a day the clocks change, midnight plus 480 minutes is not 08:00.
 */
private fun timeOnDay(now: Long, minute: Int, zone: TimeZone, addDays: Int = 0): Long = calendarAt(now, zone).apply {
    add(Calendar.DAY_OF_MONTH, addDays)
    set(Calendar.HOUR_OF_DAY, minute / 60); set(Calendar.MINUTE, minute % 60); set(Calendar.SECOND, 0); set(Calendar.MILLISECOND, 0)
}.timeInMillis

/** Today's ring times: the start of the ring hours, then every gap, up to the end of the hours. */
fun pendingAlarmSlots(alarm: PendingAlarm, now: Long, zone: TimeZone = TimeZone.getDefault()): List<Long> {
    val a = healPendingAlarm(alarm)
    val out = ArrayList<Long>()
    var minute = a.fromMin
    while (minute <= a.toMin) { out.add(timeOnDay(now, minute, zone)); minute += a.gapMin }
    return out
}

/**
 * The ring time that is due now and has not rung on this device, or null. Outside the ring hours, with the alarm off
 * or stopped for today, nothing is due. After a pause (phone off) only the latest time rings, once.
 */
fun pendingAlarmDueSlot(alarm: PendingAlarm, now: Long, lastRung: Long, zone: TimeZone = TimeZone.getDefault()): Long? {
    val a = healPendingAlarm(alarm)
    if (!a.on || pendingAlarmStopped(a, now, zone)) return null
    val minute = minuteOfDay(now, zone)
    if (minute < a.fromMin || minute > a.toMin) return null
    val latest = pendingAlarmSlots(a, now, zone).lastOrNull { it <= now } ?: return null
    return latest.takeIf { it > lastRung }
}

/** The next ring time after now, or null when the alarm is off. Stopped for today: tomorrow's first. */
fun pendingAlarmNextSlot(alarm: PendingAlarm, now: Long, zone: TimeZone = TimeZone.getDefault()): Long? {
    val a = healPendingAlarm(alarm)
    if (!a.on) return null
    if (!pendingAlarmStopped(a, now, zone)) pendingAlarmSlots(a, now, zone).firstOrNull { it > now }?.let { return it }
    return timeOnDay(now, a.fromMin, zone, 1)
}

/**
 * The tasks the alarm rings for: the Active tasks Today's Pending shows now. "DUE" keeps those due today or earlier;
 * "QUIET" leaves out tasks carried over from an earlier day.
 */
fun pendingAlarmRinging(
    items: List<Item>, lists: List<TaskList>, alarm: PendingAlarm, now: Long, leave: String? = null, zone: TimeZone = TimeZone.getDefault()
): List<Item> {
    val a = healPendingAlarm(alarm)
    val tomorrow = timeOnDay(now, 0, zone, 1)
    return items.filter { !it.done && taskShownInPending(it, lists, now, leave, zone) }
        .filter { a.ringFor != PENDING_ALARM_DUE || (it.dueAt?.let { due -> due < tomorrow } == true) }
        .filter { a.nextDay != PENDING_ALARM_QUIET || !taskCarriedOver(it, lists, now, zone) }
}

fun pendingAlarmTimeText(minuteOfDay: Int): String = minuteOfDay.coerceIn(0, 1439).let { "%02d:%02d".format(java.util.Locale.ROOT, it / 60, it % 60) }

/** "08:00" ⇄ 480. Null for text that is not a time of day. */
fun parsePendingAlarmTime(text: String?): Int? {
    val parts = text.orEmpty().trim().split(':', '.')
    if (parts.size != 2) return null
    val h = parts[0].toIntOrNull() ?: return null
    val m = parts[1].toIntOrNull() ?: return null
    return if (h in 0..23 && m in 0..59) h * 60 + m else null
}

/**
 * How long a page that shows "Next ring" may wait before reading the clock again: until just after that ring time,
 * at least a second and at most an hour (the hour covers an alarm that is off, and the turn of the day).
 */
fun pendingAlarmClockWait(alarm: PendingAlarm, now: Long, zone: TimeZone = TimeZone.getDefault()): Long {
    val next = pendingAlarmNextSlot(alarm, now, zone) ?: return 3_600_000L
    return (next - now + 1_000L).coerceIn(1_000L, 3_600_000L)
}

/** The system broadcasts after which the alarm is armed again: a new time zone, or the clock set by hand. */
fun clockChangeRearms(action: String?): Boolean =
    action == "android.intent.action.TIMEZONE_CHANGED" || action == "android.intent.action.TIME_SET"

/**
 * The ring hours to save from the two fields, or null when there is nothing to save: a time that cannot be read, the
 * first not before the second, or no change. The fields are read when the person leaves them or presses Done, never
 * while typing ("09:3" on the way to "09:30" must not be saved as 09:03).
 */
fun pendingAlarmHoursToSave(fromText: String, toText: String, alarm: PendingAlarm): Pair<Int, Int>? {
    val from = parsePendingAlarmTime(fromText) ?: return null
    val to = parsePendingAlarmTime(toText) ?: return null
    if (to <= from) return null
    val a = healPendingAlarm(alarm)
    return if (from == a.fromMin && to == a.toMin) null else from to to
}

fun pendingAlarmHoursText(alarm: PendingAlarm): String = healPendingAlarm(alarm).let { "${pendingAlarmTimeText(it.fromMin)} and ${pendingAlarmTimeText(it.toMin)}" }

/** "Alarm every 30 min", "Alarm paused for today" or "Alarm is off". */
fun pendingAlarmHead(alarm: PendingAlarm, now: Long, zone: TimeZone = TimeZone.getDefault()): String {
    val a = healPendingAlarm(alarm)
    return if (!a.on) "Alarm is off" else if (pendingAlarmStopped(a, now, zone)) "Alarm paused for today" else "Alarm every " + pendingAlarmGapLabel(a.gapMin)
}

/** "11:30 today", "08:00 tomorrow", "08:00 tomorrow, because the next ring would fall after 22:00" or "never, the alarm is off". */
fun pendingAlarmNextText(alarm: PendingAlarm, now: Long, zone: TimeZone = TimeZone.getDefault()): String {
    val a = healPendingAlarm(alarm)
    val next = pendingAlarmNextSlot(a, now, zone) ?: return "never, the alarm is off"
    val at = pendingAlarmTimeText(minuteOfDay(next, zone))
    if (pendingAlarmDayKey(next, zone) == pendingAlarmDayKey(now, zone)) return "$at today"
    val afterHours = !pendingAlarmStopped(a, now, zone) && minuteOfDay(now, zone) >= a.fromMin
    return "$at tomorrow" + if (afterHours) ", because the next ring would fall after ${pendingAlarmTimeText(a.toMin)}" else ""
}

/** The second line of the strip on Today's Pending. */
fun pendingAlarmSub(alarm: PendingAlarm, now: Long, zone: TimeZone = TimeZone.getDefault()): String {
    val a = healPendingAlarm(alarm)
    return if (a.on) "Next ring: ${pendingAlarmNextText(a, now, zone)} · rings between ${pendingAlarmHoursText(a)} while tasks are pending"
    else "Turn it on in Settings."
}

fun pendingAlarmTitle(pending: Int): String = "$PENDING_LIST_NAME · ${if (pending == 1) "1 task" else "$pending tasks"} still pending"

fun pendingAlarmNote(alarm: PendingAlarm, now: Long, zone: TimeZone = TimeZone.getDefault()): String {
    val a = healPendingAlarm(alarm)
    val end = pendingAlarmTimeText(a.toMin)
    return "Next ring: ${pendingAlarmNextText(a, now, zone)}. " + if (a.nextDay == PENDING_ALARM_QUIET)
        "Tasks still pending at $end stay in the list; the alarm does not ring for them tomorrow."
    else "Tasks still pending at $end stay in the list and the alarm starts again tomorrow at ${pendingAlarmTimeText(a.fromMin)}."
}

fun pendingAlarmStoppedMessage(alarm: PendingAlarm): String =
    "Alarm stopped for today. It starts again tomorrow at ${pendingAlarmTimeText(healPendingAlarm(alarm).fromMin)} if tasks are still pending."

/** A notification tap asks the Tasks page to open Today's Pending. */
object PendingOpen {
    val requested = kotlinx.coroutines.flow.MutableStateFlow(false)
}

/** Where a tap on the alarm's notification has to go before Today's Pending can open. */
enum class PendingOpenRoute { NOWHERE, FLIP_TO_TASKS, TASKS_TAB }

/**
 * The Tasks page opens Today's Pending, so the tap first lands there: from Shop mode or an open settings page the
 * mode flip (with its leave check) takes over, otherwise the Tasks tab is chosen. With the Tasks tab hidden there
 * is nowhere to go.
 */
fun pendingOpenRoute(tasksTabVisible: Boolean, shopMode: Boolean, settingsPageOpen: Boolean): PendingOpenRoute = when {
    !tasksTabVisible -> PendingOpenRoute.NOWHERE
    shopMode || settingsPageOpen -> PendingOpenRoute.FLIP_TO_TASKS
    else -> PendingOpenRoute.TASKS_TAB
}

/**
 * Rings the alarm on the phone: one exact alarm for the next ring time, a notification listing the pending tasks with
 * Open and Stop for today, then the next alarm. The last ring time is kept on this phone only (never synced), so each
 * device rings for itself.
 */
object PendingAlarmEngine {
    const val ACTION_STOP = "com.krishna.remindly.PENDING_ALARM_STOP"
    const val EXTRA_OPEN = "openPending"
    private const val ALARM_ID = 782L
    private const val NOTIFICATION_ID = 7_820
    private const val PREFS = "pending_alarm"
    private const val KEY_LAST = "lastRung"

    fun current(): PendingAlarm = healPendingAlarm(SettingsStore.s.value.pendingAlarm)

    private fun lastRung(context: Context): Long = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).getLong(KEY_LAST, 0L)

    /** A change from this phone: stamped newer, stored, and the next ring armed. It syncs with the settings. */
    fun change(context: Context, change: (PendingAlarm) -> PendingAlarm) {
        runCatching {
            val now = System.currentTimeMillis()
            SettingsStore.update { s ->
                val before = healPendingAlarm(s.pendingAlarm)
                s.copy(pendingAlarm = changedPendingAlarm(change(before), before, now))
            }
            schedule(context)
            if (!current().on || pendingAlarmStopped(current(), now)) cancelNotification(context)
        }.onFailure { Logger.e(context, "PENDING_ALARM", it, "changing the Today's Pending alarm failed") }
    }

    /** Arms the one alarm for the next ring time. Runs on app open, after each sync, after a ring and after a change. */
    fun schedule(context: Context) {
        runCatching {
            val now = System.currentTimeMillis()
            val alarm = current()
            // A ring time that passed while the phone was off or the app was closed rings now (the latest one, once).
            if (pendingAlarmDueSlot(alarm, now, lastRung(context)) != null) fire(context, reschedule = false)
            pendingAlarmNextSlot(alarm, now)?.let { AlarmScheduler.scheduleAt(context, it + 500L, AlarmScheduler.TYPE_PENDING_ALARM, ALARM_ID) }
        }.onFailure { Logger.e(context, "PENDING_ALARM", it, "arming the Today's Pending alarm failed") }
    }

    /** The alarm went off: rings when a ring time is due and tasks are pending, then arms the next one. */
    fun fire(context: Context, reschedule: Boolean = true) {
        runCatching {
            val now = System.currentTimeMillis()
            val settings = SettingsStore.s.value
            val alarm = current()
            val slot = pendingAlarmDueSlot(alarm, now, lastRung(context))
            if (slot != null) {
                // Marked first, so a failure below can never make it ring in a loop.
                context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit().putLong(KEY_LAST, slot).apply()
                val tasks = pendingAlarmRinging(ItemStore.items.value, settings.taskLists, alarm, now, settings.pendingDoneLeaves)
                when {
                    tasks.isEmpty() -> cancelNotification(context)
                    !alertsEnabledFor(Tab.TASKS, settings) -> Logger.e(context, "PENDING_ALARM", null, "suppressed: alerts for Tasks are off")
                    else -> notify(context, alarm, tasks, now)
                }
            }
            if (reschedule) pendingAlarmNextSlot(alarm, now)?.let {
                AlarmScheduler.scheduleAt(context, it + 500L, AlarmScheduler.TYPE_PENDING_ALARM, ALARM_ID)
            }
        }.onFailure { Logger.e(context, "PENDING_ALARM", it, "the Today's Pending alarm failed") }
    }

    /** "Stop for today" on the notification. */
    fun stopForToday(context: Context) {
        change(context) { stopPendingAlarm(it, System.currentTimeMillis()) }
        cancelNotification(context)
        Feedback.toast(context, pendingAlarmStoppedMessage(current()))
    }

    fun cancelNotification(context: Context) {
        runCatching { NotificationManagerCompat.from(context).cancel(NOTIFICATION_ID) }
    }

    /** One channel for each way the alarm can show: heads-up or quiet, with or without sound. */
    private fun channel(context: Context, alarm: PendingAlarm): String {
        val id = "pending_alarm_" + (if (alarm.popup) "pop" else "list") + (if (alarm.sound) "_sound" else "_silent")
        val nm = context.getSystemService(NotificationManager::class.java) ?: return Alerts.CH_INFO
        if (nm.getNotificationChannel(id) == null) {
            val name = "Today's Pending alarm" + (if (alarm.popup) "" else " (no popup)") + (if (alarm.sound) "" else " (silent)")
            val importance = when {
                alarm.popup -> NotificationManager.IMPORTANCE_HIGH        // heads-up
                alarm.sound -> NotificationManager.IMPORTANCE_DEFAULT     // in the shade, with its sound
                else -> NotificationManager.IMPORTANCE_LOW                // in the shade, quiet
            }
            val made = NotificationChannel(id, name, importance).apply {
                description = "Rings at a regular gap while Today's Pending has pending tasks"
                if (alarm.sound) setSound(RingtoneManager.getDefaultUri(RingtoneManager.TYPE_NOTIFICATION),
                    AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_NOTIFICATION_EVENT).setContentType(AudioAttributes.CONTENT_TYPE_SONIFICATION).build())
                else setSound(null, null)
                enableVibration(alarm.sound)
            }
            nm.createNotificationChannel(made)
        }
        return id
    }

    private fun notify(context: Context, alarm: PendingAlarm, tasks: List<Item>, now: Long) {
        if (!Alerts.canNotify(context)) return
        val open = PendingIntent.getActivity(
            context, 7_821,
            Intent(context, MainActivity::class.java).putExtra("openTab", Tab.TASKS.ordinal).putExtra(EXTRA_OPEN, true)
                .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_CLEAR_TOP),
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE
        )
        val stop = PendingIntent.getBroadcast(
            context, 7_822, Intent(context, AlarmReceiver::class.java).setAction(ACTION_STOP),
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE
        )
        val lines = tasks.take(6).map { if (it.personal) "Personal item" else it.title }
        val style = NotificationCompat.InboxStyle().setSummaryText(pendingAlarmHead(alarm, now))
        lines.forEach { style.addLine(it) }
        if (tasks.size > lines.size) style.addLine("+${tasks.size - lines.size} more")
        val notif = NotificationCompat.Builder(context, channel(context, alarm))
            .setSmallIcon(android.R.drawable.ic_popup_reminder)
            .setContentTitle(pendingAlarmTitle(tasks.size))
            .setContentText(lines.joinToString(" · "))
            .setStyle(style)
            .setSubText("Next ring: " + pendingAlarmNextText(alarm, now))
            .setOnlyAlertOnce(false)
            .setAutoCancel(true)
            .setContentIntent(open)
            .addAction(0, "Open", open)
            .addAction(0, "Stop for today", stop)
            .build()
        runCatching { NotificationManagerCompat.from(context).notify(NOTIFICATION_ID, notif) }
            .onFailure { Logger.e(context, "PENDING_ALARM", it, "the Today's Pending notification could not be shown") }
    }
}
