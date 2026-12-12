package com.krishna.remindly

import java.time.Instant
import java.time.LocalDate
import java.time.LocalDateTime
import java.time.ZoneId
import java.time.temporal.ChronoUnit
import java.util.Locale

/**
 * Recursive task lists (2.31, approved designs of 9-12 Dec 2026): every task of the list returns to Active
 * at each cycle boundary. A boundary is the reset time on a cycle day, so the phone and the PC work out the
 * same moment whichever of them runs first. The same rules are in Windows' TaskListCycle.cs.
 */
const val TASK_LIST_RECURSIVE = "RECURSIVE"
val TASK_LIST_CYCLE_MODES = listOf("DAILY", "WEEKLY", "MONTHLY", "EVERY_N")
val TASK_LIST_COLORS = listOf("#4338CA", "#0F766E", "#C2410C", "#B42318", "#7E22CE", "#0E7490", "#3F6212", "#9D174D")
val TASK_LIST_DAY_NAMES = listOf("Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun")
private const val CYCLE_SEARCH_DAYS = 3700

/** A reset worked out for one Recursive list: the list with its stamp, and only the tasks that change. */
data class TaskListReset(val list: TaskList, val items: List<Item>)

fun isRecursiveList(list: TaskList?): Boolean = list?.type?.trim().equals(TASK_LIST_RECURSIVE, ignoreCase = true)
fun taskListCycleMode(list: TaskList): String = list.cycleMode?.takeIf { it in TASK_LIST_CYCLE_MODES } ?: "DAILY"
fun taskListResetMinute(list: TaskList): Int = list.resetMinute.coerceIn(0, 1439)
fun taskListEveryN(list: TaskList): Int = list.cycleN.coerceIn(1, 99)
fun taskListCycleUnit(list: TaskList): String = list.cycleUnit?.takeIf { it == "W" || it == "M" } ?: "D"

/** "#RRGGBB" in upper case, or null when the text is not a colour. */
fun cleanListColor(color: String?): String? {
    val c = color?.trim() ?: return null
    if (c.length != 7 || c[0] != '#') return null
    if (c.drop(1).any { it !in '0'..'9' && it !in 'a'..'f' && it !in 'A'..'F' }) return null
    return c.uppercase(Locale.ROOT)
}

private fun cycleStart(list: TaskList): Long = list.cycleFrom ?: list.createdAt
private fun cycleDate(ms: Long, zone: ZoneId): LocalDate = Instant.ofEpochMilli(ms).atZone(zone).toLocalDate()
private fun cycleMs(local: LocalDateTime, zone: ZoneId): Long = local.atZone(zone).toInstant().toEpochMilli()
private fun boundaryOn(list: TaskList, day: LocalDate, zone: ZoneId): Long =
    cycleMs(day.atStartOfDay().plusMinutes(taskListResetMinute(list).toLong()), zone)

private fun isCycleDay(list: TaskList, day: LocalDate, anchor: LocalDate): Boolean = when (taskListCycleMode(list)) {
    "WEEKLY" -> {
        val days = (list.cycleDays ?: emptyList()).filter { it in 1..7 }.toSet().ifEmpty { setOf(anchor.dayOfWeek.value) }
        day.dayOfWeek.value in days
    }
    "MONTHLY" -> {
        val days = (list.cycleDays ?: emptyList()).filter { it in 1..31 }.ifEmpty { listOf(anchor.dayOfMonth) }
        days.any { minOf(it, day.lengthOfMonth()) == day.dayOfMonth }
    }
    "EVERY_N" -> {
        val n = taskListEveryN(list)
        if (taskListCycleUnit(list) == "M") {
            val months = (day.year - anchor.year) * 12 + day.monthValue - anchor.monthValue
            months % n == 0 && day.dayOfMonth == minOf(anchor.dayOfMonth, day.lengthOfMonth())
        } else {
            val span = (if (taskListCycleUnit(list) == "W") 7 else 1) * n
            ChronoUnit.DAYS.between(anchor, day) % span == 0L
        }
    }
    else -> true
}

/** The newest reset moment at or before [now], counted only after the list became Recursive. */
fun taskListLastBoundary(list: TaskList, now: Long, zone: ZoneId = ZoneId.systemDefault()): Long? {
    if (!isRecursiveList(list)) return null
    val from = cycleStart(list)
    val anchor = cycleDate(from, zone)
    var day = cycleDate(now, zone)
    repeat(CYCLE_SEARCH_DAYS) {
        val at = boundaryOn(list, day, zone)
        if (at <= from) return null
        if (at <= now && isCycleDay(list, day, anchor)) return at
        day = day.minusDays(1)
    }
    return null
}

/** The first reset moment after [now]. */
fun taskListNextBoundary(list: TaskList, now: Long, zone: ZoneId = ZoneId.systemDefault()): Long? {
    if (!isRecursiveList(list)) return null
    val from = cycleStart(list)
    val anchor = cycleDate(from, zone)
    var day = cycleDate(now, zone)
    repeat(CYCLE_SEARCH_DAYS) {
        val at = boundaryOn(list, day, zone)
        if (at > now && at > from && isCycleDay(list, day, anchor)) return at
        day = day.plusDays(1)
    }
    return null
}

private fun resetStamp(boundary: Long, old: Long): Long = maxOf(boundary, if (old == Long.MAX_VALUE) old else old + 1L)

/** The same time of day on the boundary's date; a time before the reset time lands on the next day. */
private fun movedDue(due: Long, boundary: Long, zone: ZoneId): Long {
    val moved = LocalDateTime.of(cycleDate(boundary, zone), Instant.ofEpochMilli(due).atZone(zone).toLocalTime())
    val at = cycleMs(moved, zone)
    return if (at < boundary) cycleMs(moved.plusDays(1), zone) else at
}

/**
 * The scheduled reset, or null when none is due. Several missed cycles are one reset. A task ticked after the
 * boundary stays Done for the new cycle. Changed records are stamped from the boundary, not from the clock of
 * whichever device applies the reset, so a later tick made on another device still wins.
 */
fun taskListResetDue(list: TaskList, members: List<Item>, now: Long, zone: ZoneId = ZoneId.systemDefault()): TaskListReset? {
    val boundary = taskListLastBoundary(list, now, zone) ?: return null
    // The list's stamp says the reset was applied to the tasks that were here then. A task that still shows a tick
    // from before the boundary came in later (by sync, or from a backup) and is brought in line on its own.
    val fresh = boundary > (list.lastResetAt ?: 0L)
    val changed = members.filter { it.tab == Tab.TASKS && it.deletedAt == null }.mapNotNull { item ->
        val revive = item.done && (item.doneAt ?: 0L) < boundary
        if (!fresh && !revive) return@mapNotNull null
        var next = if (revive) item.copy(done = false, doneAt = null, returnAt = null) else item
        if (!next.done) {
            val due = next.dueAt
            if (due != null && due < boundary) next = next.copy(dueAt = movedDue(due, boundary, zone))
            if (next.snoozedUntil != null) next = next.copy(snoozedUntil = null)
        }
        if (next == item) null else next.copy(updatedAt = resetStamp(boundary, item.updatedAt))
    }
    if (!fresh) return if (changed.isEmpty()) null else TaskListReset(list, changed)
    return TaskListReset(list.copy(lastResetAt = boundary, updatedAt = resetStamp(boundary, list.updatedAt)), changed)
}

/** Reset now: every Done task back to Active. A due date on another day moves to today, time kept. */
fun taskListResetNow(members: List<Item>, now: Long, zone: ZoneId = ZoneId.systemDefault()): List<Item> {
    val today = cycleDate(now, zone)
    return members.filter { it.tab == Tab.TASKS && it.deletedAt == null && it.done }.map { item ->
        val next = item.copy(done = false, doneAt = null, returnAt = null, snoozedUntil = null)
        val due = next.dueAt
        if (due != null && cycleDate(due, zone) != today)
            next.copy(dueAt = cycleMs(LocalDateTime.of(today, Instant.ofEpochMilli(due).atZone(zone).toLocalTime()), zone))
        else next
    }
}

/**
 * The list with a new type and cycle. Turning Recursive on, or changing the cycle, starts counting from [now]:
 * tasks are kept and Done ones return at the first reset after it. Normal clears the cycle.
 */
fun withTaskListType(
    list: TaskList, recursive: Boolean, mode: String?, days: List<Int>?, n: Int, unit: String?, resetMinute: Int, now: Long
): TaskList {
    if (!recursive) return list.copy(type = null, cycleMode = null, cycleDays = null, cycleN = 0, cycleUnit = null,
        resetMinute = 0, cycleFrom = null, lastResetAt = null)
    val draft = list.copy(
        type = TASK_LIST_RECURSIVE, cycleMode = mode?.takeIf { it in TASK_LIST_CYCLE_MODES } ?: "DAILY",
        cycleDays = (days ?: emptyList()).distinct().sorted(), cycleN = n.coerceIn(1, 99),
        cycleUnit = unit?.takeIf { it == "W" || it == "M" } ?: "D", resetMinute = resetMinute.coerceIn(0, 1439)
    )
    val sameCycle = isRecursiveList(list) && taskListCycleMode(list) == taskListCycleMode(draft) &&
        taskListEveryN(list) == taskListEveryN(draft) && taskListCycleUnit(list) == taskListCycleUnit(draft) &&
        (list.cycleDays ?: emptyList()).sorted() == draft.cycleDays
    return if (sameCycle) draft.copy(cycleFrom = list.cycleFrom ?: now) else draft.copy(cycleFrom = now, lastResetAt = null)
}

fun taskListTimeLabel(minute: Int): String {
    val m = minute.coerceIn(0, 1439)
    return String.format(Locale.ROOT, "%02d:%02d", m / 60, m % 60)
}

/** "Every day", "Weekly · Mon, Thu", "Monthly · 1, 15", "Every 2 weeks". */
fun taskListCycleLabel(list: TaskList): String = when (taskListCycleMode(list)) {
    "WEEKLY" -> {
        val days = (list.cycleDays ?: emptyList()).filter { it in 1..7 }.distinct().sorted()
        when (days.size) {
            0 -> "Every week"
            7 -> "Every day"
            else -> "Weekly · " + days.joinToString(", ") { TASK_LIST_DAY_NAMES[it - 1] }
        }
    }
    "MONTHLY" -> {
        val days = (list.cycleDays ?: emptyList()).filter { it in 1..31 }.distinct().sorted()
        if (days.isEmpty()) "Every month" else "Monthly · " + days.joinToString(", ")
    }
    "EVERY_N" -> {
        val n = taskListEveryN(list)
        val unit = when (taskListCycleUnit(list)) { "W" -> "week"; "M" -> "month"; else -> "day" }
        if (n == 1) "Every $unit" else "Every $n ${unit}s"
    }
    else -> "Every day"
}

fun inRecursiveList(item: Item, lists: List<TaskList>): Boolean =
    item.tab == Tab.TASKS && isRecursiveList(liveTaskLists(lists).firstOrNull { it.id == taskListIdOf(item, lists) })

/** In a Recursive list every task counts as repeating, so a bulk clear of Done keeps it unless asked. */
fun repeatsForClear(item: Item, lists: List<TaskList>): Boolean = item.repeatMode != "OFF" || inRecursiveList(item, lists)

/** How long after its time a reminder that a reset has just made due still rings. */
const val RESET_RING_GRACE_MS = 10 * 60_000L

/**
 * A reset that runs a moment after its boundary can leave a reminder at a time that has just passed (a task due
 * at the reset time itself). The normal scheduler arms nothing for the past, so that reminder is rung on purpose.
 * Only a task the reset brought back, or whose time it moved, counts.
 */
fun rungByReset(before: Item, after: Item, boundary: Long, now: Long): Boolean {
    if (!before.done && before.dueAt == after.dueAt) return false
    val at = itemFireAt(after, now) ?: return false
    return at in boundary..now && now - at <= RESET_RING_GRACE_MS
}
