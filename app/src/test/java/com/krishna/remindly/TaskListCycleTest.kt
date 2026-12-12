package com.krishna.remindly

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.time.LocalDateTime
import java.time.ZoneId
import java.time.ZoneOffset

/** Recursive task lists (2.32): the same cases as Windows' TaskListCycleTests, so both devices agree. */
class TaskListCycleTest {
    private val utc: ZoneId = ZoneOffset.UTC
    private fun ms(y: Int, m: Int, d: Int, h: Int = 0, min: Int = 0): Long =
        LocalDateTime.of(y, m, d, h, min).toInstant(ZoneOffset.UTC).toEpochMilli()

    // 10 Dec 2026 is a Thursday.
    private fun daily(resetMinute: Int = 0) = TaskList(
        id = 5, name = "Daily Task", createdAt = ms(2026, 12, 1), updatedAt = ms(2026, 12, 10, 10),
        type = TASK_LIST_RECURSIVE, cycleMode = "DAILY", resetMinute = resetMinute, cycleFrom = ms(2026, 12, 10, 10)
    )

    private fun task(id: Long, done: Boolean = false, doneAt: Long? = null, dueAt: Long? = null, updatedAt: Long = 0L) =
        Item(id = id, tab = Tab.TASKS, title = "T$id", listId = 5, group = "Daily Task", done = done, doneAt = doneAt,
            dueAt = dueAt, createdAt = ms(2026, 12, 1), updatedAt = updatedAt)

    @Test fun dailyBoundariesCountOnlyAfterTheListBecameRecursive() {
        val list = daily()
        assertNull(taskListLastBoundary(list, ms(2026, 12, 10, 23), utc))
        assertEquals(ms(2026, 12, 11), taskListNextBoundary(list, ms(2026, 12, 10, 23), utc))
        assertEquals(ms(2026, 12, 11), taskListLastBoundary(list, ms(2026, 12, 11, 8), utc))
        assertEquals(ms(2026, 12, 12), taskListNextBoundary(list, ms(2026, 12, 11, 8), utc))
        assertNull(taskListLastBoundary(list.copy(type = null), ms(2026, 12, 11, 8), utc))
    }

    @Test fun weeklyMonthlyAndEveryNCyclesPickTheirOwnDays() {
        val weekly = daily().copy(cycleMode = "WEEKLY", cycleDays = listOf(1, 4))
        assertNull(taskListLastBoundary(weekly, ms(2026, 12, 12, 12), utc))
        assertEquals(ms(2026, 12, 14), taskListNextBoundary(weekly, ms(2026, 12, 12, 12), utc))
        assertEquals(ms(2026, 12, 14), taskListLastBoundary(weekly, ms(2026, 12, 15), utc))
        assertEquals(ms(2026, 12, 17), taskListNextBoundary(weekly, ms(2026, 12, 15), utc))

        val monthly = daily().copy(cycleMode = "MONTHLY", cycleDays = listOf(31), cycleFrom = ms(2027, 1, 15))
        assertEquals(ms(2027, 1, 31), taskListLastBoundary(monthly, ms(2027, 2, 10), utc))
        assertEquals(ms(2027, 2, 28), taskListLastBoundary(monthly, ms(2027, 3, 1, 12), utc))

        val fortnight = daily(360).copy(cycleMode = "EVERY_N", cycleN = 2, cycleUnit = "W")
        assertNull(taskListLastBoundary(fortnight, ms(2026, 12, 20), utc))
        assertEquals(ms(2026, 12, 24, 6), taskListNextBoundary(fortnight, ms(2026, 12, 20), utc))
        assertEquals(ms(2026, 12, 24, 6), taskListLastBoundary(fortnight, ms(2026, 12, 30), utc))
    }

    @Test fun scheduledResetReturnsDoneTasksAndKeepsTicksMadeAfterTheBoundary() {
        val boundary = ms(2026, 12, 11)
        val doneBefore = task(1, true, ms(2026, 12, 10, 20), ms(2026, 12, 10, 9), ms(2026, 12, 10, 20))
        val doneAfter = task(2, true, ms(2026, 12, 11, 1), null, ms(2026, 12, 11, 1))
        val snoozed = task(3).copy(snoozedUntil = ms(2026, 12, 11, 15))
        val future = task(4, dueAt = ms(2026, 12, 12, 9))
        val editedLater = task(5, true, ms(2026, 12, 10, 21), null, boundary + 5000)

        val reset = taskListResetDue(daily(), listOf(doneBefore, doneAfter, snoozed, future, editedLater), ms(2026, 12, 11, 8), utc)

        assertNotNull(reset)
        assertEquals(boundary, reset!!.list.lastResetAt)
        assertEquals(boundary, reset.list.updatedAt)
        assertEquals(listOf(1L, 3L, 5L), reset.items.map { it.id }.sorted())
        val first = reset.items.single { it.id == 1L }
        assertFalse(first.done)
        assertNull(first.doneAt)
        assertEquals(ms(2026, 12, 11, 9), first.dueAt)
        assertEquals(boundary, first.updatedAt)
        assertNull(reset.items.single { it.id == 3L }.snoozedUntil)
        assertEquals(boundary + 5001, reset.items.single { it.id == 5L }.updatedAt)
        assertNull(taskListResetDue(reset.list, reset.items, ms(2026, 12, 11, 9), utc))
    }

    @Test fun aTaskThatArrivesAfterTheResetWasAppliedIsStillBroughtBack() {
        val boundary = ms(2026, 12, 11)
        val applied = daily().copy(lastResetAt = boundary, updatedAt = boundary)
        val late = task(1, true, ms(2026, 12, 10, 20), ms(2026, 12, 10, 9), boundary + 9000)
        val tickedAfter = task(2, true, ms(2026, 12, 11, 1), null, ms(2026, 12, 11, 1))
        val overdue = task(3, dueAt = ms(2026, 12, 9, 9))
        val reset = taskListResetDue(applied, listOf(late, tickedAfter, overdue), ms(2026, 12, 11, 8), utc)!!
        assertEquals(applied, reset.list)
        val back = reset.items.single()
        assertEquals(1L, back.id)
        assertFalse(back.done)
        assertEquals(ms(2026, 12, 11, 9), back.dueAt)
        assertEquals(boundary + 9001, back.updatedAt)
        assertNull(taskListResetDue(applied, listOf(back, tickedAfter, overdue), ms(2026, 12, 11, 8), utc))
    }

    @Test fun severalMissedCyclesAreOneResetAndAnEarlyTimeLandsAfterTheResetTime() {
        val task = task(1, true, ms(2026, 12, 10, 20), ms(2026, 12, 10, 2), ms(2026, 12, 10, 20))
        val reset = taskListResetDue(daily(360), listOf(task), ms(2026, 12, 15, 7), utc)
        assertEquals(ms(2026, 12, 15, 6), reset!!.list.lastResetAt)
        assertEquals(ms(2026, 12, 16, 2), reset.items.single().dueAt)
    }

    @Test fun resetNowBringsDoneTasksBackAndMovesAnotherDaysTimeToToday() {
        val now = ms(2026, 12, 12, 15)
        val done = task(1, true, ms(2026, 12, 11, 20), ms(2026, 12, 11, 9))
        val doneToday = task(2, true, ms(2026, 12, 12, 10), ms(2026, 12, 12, 18))
        val active = task(3, dueAt = ms(2026, 12, 11, 9))
        val changed = taskListResetNow(listOf(done, doneToday, active), now, utc)
        assertEquals(listOf(1L, 2L), changed.map { it.id })
        assertTrue(changed.none { it.done })
        assertEquals(ms(2026, 12, 12, 9), changed[0].dueAt)
        assertEquals(ms(2026, 12, 12, 18), changed[1].dueAt)
    }

    @Test fun aReminderAtTheResetTimeStillRingsAndAutoClearKeepsRecursiveTasks() {
        // The list resets at 06:00; the reset runs a second later. A task due at 06:00 must still ring.
        val list = daily(360)
        val boundary = ms(2026, 12, 11, 6)
        val now = boundary + 1_000
        val atReset = task(1, true, ms(2026, 12, 10, 20), ms(2026, 12, 10, 6), ms(2026, 12, 10, 20))
        val later = task(2, true, ms(2026, 12, 10, 20), ms(2026, 12, 10, 9), ms(2026, 12, 10, 20))
        val untouched = task(3, dueAt = boundary)
        val reset = taskListResetDue(list, listOf(atReset, later, untouched), now, utc)!!
        val moved = reset.items.single { it.id == 1L }
        assertEquals(boundary, moved.dueAt)
        assertTrue(rungByReset(atReset, moved, boundary, now))
        // 09:00 is still ahead: the normal alarm rings it.
        assertFalse(rungByReset(later, reset.items.single { it.id == 2L }, boundary, now))
        // A task that was already Active with the same time rang from its own alarm.
        assertFalse(rungByReset(untouched, untouched, boundary, now))
        // A reset applied long after its time does not ring a reminder that is long past.
        assertFalse(rungByReset(atReset, moved, boundary, boundary + RESET_RING_GRACE_MS + 1))
        assertFalse(rungByReset(atReset, moved.copy(alertType = ALERT_MUTED), boundary, now))

        assertTrue(inRecursiveList(atReset, listOf(list)))
        assertFalse(inRecursiveList(atReset, listOf(list.copy(type = null))))
        assertFalse(inRecursiveList(atReset.copy(listId = 6, group = "Home"), listOf(list)))
    }

    @Test fun changingTheTypeStartsTheCycleAndChangingOnlyTheResetTimeKeepsIt() {
        val now = ms(2026, 12, 12, 9)
        val normal = TaskList(id = 5, name = "Gym", createdAt = ms(2026, 12, 1), updatedAt = ms(2026, 12, 1))
        val recursive = withTaskListType(normal, true, "WEEKLY", listOf(4, 1, 4), 0, null, 0, now)
        assertTrue(isRecursiveList(recursive))
        assertEquals(now, recursive.cycleFrom)
        assertEquals(listOf(1, 4), recursive.cycleDays)
        assertEquals("Weekly · Mon, Thu", taskListCycleLabel(recursive))

        val applied = recursive.copy(lastResetAt = ms(2026, 12, 14))
        val laterTime = withTaskListType(applied, true, "WEEKLY", listOf(1, 4), 1, "D", 300, ms(2026, 12, 14, 9))
        assertEquals(now, laterTime.cycleFrom)
        assertEquals(ms(2026, 12, 14), laterTime.lastResetAt)
        assertEquals("05:00", taskListTimeLabel(taskListResetMinute(laterTime)))

        val otherCycle = withTaskListType(applied, true, "DAILY", null, 1, "D", 0, ms(2026, 12, 14, 9))
        assertEquals(ms(2026, 12, 14, 9), otherCycle.cycleFrom)
        assertNull(otherCycle.lastResetAt)

        val back = withTaskListType(applied, false, null, null, 0, null, 0, ms(2026, 12, 14, 9))
        assertFalse(isRecursiveList(back))
        assertNull(back.cycleFrom)
    }

    @Test fun mergeKeepsTheNewFieldsHealsTypeAndColourAndClearKeepsRecursiveTasks() {
        val a = daily().copy(color = "#0f766e", type = " recursive ")
        val merged = mergeTaskLists(listOf(a), emptyList()).single()
        assertEquals("#0F766E", merged.color)
        assertEquals(TASK_LIST_RECURSIVE, merged.type)
        assertNull(healTaskList(a.copy(color = "teal", type = "odd")).color)
        assertNull(healTaskList(a.copy(color = "teal", type = "odd")).type)
        val applied = a.copy(lastResetAt = ms(2026, 12, 11))
        assertEquals(ms(2026, 12, 11), mergeTaskLists(listOf(a), listOf(applied)).single().lastResetAt)
        assertEquals(ms(2026, 12, 11), mergeTaskLists(listOf(applied), listOf(a)).single().lastResetAt)
        // A Done task of a Recursive list is kept by a bulk clear unless repeating items are included.
        val done = task(1, true, ms(2026, 12, 10, 20))
        assertTrue(bulkClearTargets(listOf(done), false, listOf(merged)).isEmpty())
        assertEquals(listOf(done), bulkClearTargets(listOf(done), true, listOf(merged)))
        assertEquals(listOf(done), bulkClearTargets(listOf(done), false))
    }
}
