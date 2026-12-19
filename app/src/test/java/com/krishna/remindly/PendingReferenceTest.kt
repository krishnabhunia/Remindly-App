package com.krishna.remindly

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertSame
import org.junit.Assert.assertTrue
import org.junit.Test
import java.util.TimeZone

/**
 * 2.42 (round 8, approved 19 Dec 2026): Today's Pending holds references. A task lives in exactly one list, or in
 * Un-grouped without one; a flag on the task shows it in Today's Pending as well. The same rules, with the same
 * results, as Windows' PendingReferenceTests.
 */
class PendingReferenceTest {
    private val utc = TimeZone.getTimeZone("UTC")
    private val day = 86_400_000L
    private val now = 1_797_678_000_000L                      // 19 Dec 2026, 11:00 UTC
    private val pending = TaskList(pendingTaskListId, PENDING_LIST_NAME, createdAt = 1, updatedAt = 1)
    private val home = TaskList(77, "Home", createdAt = 1, updatedAt = 1)
    private val office = TaskList(78, "Office", createdAt = 1, updatedAt = 1)
    private val lists = listOf(pending, home, office)
    private fun task(id: Long, listId: Long? = null, group: String? = null, inPending: Boolean? = null) =
        Item(id = id, tab = Tab.TASKS, title = "Task $id", listId = listId, group = group, inPending = inPending,
            createdAt = now - 3 * day, updatedAt = now - 3 * day)

    @Test fun editingOnlyTheTickLeavesTheTasksPlaceAsItIs() {
        // The task's list (id 999) has not arrived on this phone yet, so the editor shows it under Un-grouped.
        val waiting = task(1, 999, "Garden", false)
        val ticked = editedTaskPlace(waiting, null, null, alsoPending = true, wasInPending = false, lists, now)
        assertEquals(999L, ticked.listId)
        assertEquals("Garden", ticked.group)
        assertEquals(true, ticked.inPending)
        assertEquals(now, ticked.pendingAt)
        val unticked = editedTaskPlace(ticked, null, null, alsoPending = false, wasInPending = true, lists, now)
        assertEquals(999L, unticked.listId)
        assertEquals(false, unticked.inPending)
        // Another list chosen: it moves, and the reference goes with it.
        val moved = editedTaskPlace(ticked, null, office, alsoPending = true, wasInPending = true, lists, now)
        assertEquals(office.id, moved.listId)
        assertTrue(taskInPending(moved, lists))
        // A task in a list, tick changed only: same list, reference added.
        val inHome = task(2, home.id, "Home")
        val both = editedTaskPlace(inHome, home.id, home, alsoPending = true, wasInPending = false, lists, now)
        assertEquals(home.id, both.listId)
        assertEquals(true, both.inPending)
        // A task that 2.30 to 2.41 stored in Today's Pending, unticked: its real place (no list) is written.
        val stored = task(3, pending.id, PENDING_LIST_NAME)
        val left = editedTaskPlace(stored, null, null, alsoPending = false, wasInPending = true, lists, now)
        assertNull(left.listId)
        assertFalse(taskInPending(left, lists))
        // The list arrives while the editor is open: it opened under Un-grouped and nothing else was chosen, so the
        // task still keeps its list.
        val arrived = lists + TaskList(999, "Garden", createdAt = 1, updatedAt = 1)
        assertSame(waiting, editedTaskPlace(waiting, null, null, alsoPending = false, wasInPending = false, arrived, now))
        assertEquals(999L, editedTaskPlace(waiting, null, null, alsoPending = true, wasInPending = false, arrived, now).listId)
    }

    @Test fun aListThatAlreadyHadAReservedNameStaysAListWithItsTasks() {
        // "Un-grouped" and "Ungrouped" were ordinary names before 2.42; only "Unsorted" was refused.
        val old = TaskList(90, "Ungrouped", createdAt = 1, updatedAt = 1)
        val all = listOf(pending, home, old, TaskList(92, "Unsorted", createdAt = 1, updatedAt = 1))
        assertEquals(listOf(77L, 90L), liveTaskLists(all).filter { it.id != pending.id }.map { it.id }.sorted())
        val t = task(1, old.id, "Ungrouped")
        assertEquals(old.id, taskListIdOf(t, all))
        assertEquals(listOf(1L), tasksInList(listOf(t), old.id, all).map { it.id })
        assertTrue(tasksInList(listOf(t), UNSORTED_LIST_ID, all).isEmpty())
        // Seeding keeps the list and its task where they are.
        val seed = seedTaskLists(listOf(t), all, emptyList(), emptyMap(), now)
        assertTrue(seed.items.isEmpty())
        assertTrue(liveTaskLists(seed.lists).any { it.id == old.id })
        // The names stay refused for a new list or a rename.
        assertFalse(validTaskListName("Ungrouped"))
        assertFalse(validTaskListName(" un-grouped "))
        assertTrue(storedTaskListName("Ungrouped"))
        assertFalse(storedTaskListName("unsorted"))
    }

    @Test fun todaysPendingIsNeverARecursiveList() {
        // The list could be edited on the phone before 2.42. Its tasks are references now, so a reset must not reach them.
        val cycled = pending.copy(type = TASK_LIST_RECURSIVE, cycleMode = "DAILY", cycleFrom = 1, updatedAt = 5)
        assertNull(healTaskList(cycled).type)
        assertFalse(isRecursiveList(mergeTaskLists(listOf(cycled), listOf(home)).first { it.id == cycled.id }))
        val named = TaskList(55, " today's pending ", type = TASK_LIST_RECURSIVE, createdAt = 1, updatedAt = 1)
        assertNull(healTaskList(named).type)
        assertTrue(isPendingRecord(named))
        assertEquals(TASK_LIST_RECURSIVE, healTaskList(home.copy(type = TASK_LIST_RECURSIVE)).type)
        assertFalse(isPendingRecord(home))
        // Both copies heal to the same record, so a merge in either order gives one result.
        assertEquals(mergeTaskLists(listOf(cycled), listOf(cycled.copy(type = null))), mergeTaskLists(listOf(cycled.copy(type = null)), listOf(cycled)))
    }

    @Test fun aCardInTodaysPendingNamesTheListTheTaskLivesIn() {
        assertEquals("Home", pendingHomeChip(task(1, home.id, "Home", true), lists))
        assertEquals(UNGROUPED_LIST_NAME, pendingHomeChip(task(2, inPending = true), lists))
        assertEquals(UNGROUPED_LIST_NAME, pendingHomeChip(task(3, pending.id, PENDING_LIST_NAME), lists))   // stored there by 2.30 to 2.41
        assertEquals("Office", pendingHomeChip(task(4, null, "office", true), lists))                       // a task from before lists had ids
    }

    @Test fun theNextDayStartIsTheComingMidnight() {
        val next = nextLocalDayStart(now, utc)                      // now = 19 Dec 2026, 11:00 UTC
        assertEquals(13 * 3_600_000L, next - now)
        assertEquals(next + day, nextLocalDayStart(next, utc))      // at midnight itself: the one after
        assertEquals(next, nextLocalDayStart(next - 1, utc))
    }

    @Test fun theLeaveSettingsCheckSeesTheTwoTodaysPendingChoices() {
        val old = AppSettings()
        assertTrue(settingsDiff(old, old.copy()).isEmpty())
        assertEquals(1, settingsDiff(old, old.copy(taskAddToPending = false)).size)
        assertEquals(1, settingsDiff(old, old.copy(pendingDoneLeaves = PENDING_LEAVE_NOW)).size)
    }

    @Test fun todaysPendingOpensByItsIdBeforeItsRecordExists() {
        val none = listOf(home)
        assertEquals(pendingTaskListId, pendingTaskListIdIn(none))
        assertEquals(listOf(1L), tasksInList(listOf(task(1), task(3, home.id, "Home")), pendingTaskListId, none).map { it.id })
        assertNull(pendingTaskList(none))
    }

    @Test fun theSeededIdIsTheOneWindowsUses() {
        // Windows: TaskLists.SeedId("Today's Pending") — FNV-1a over the lower-cased name, top byte 0x7D.
        assertEquals(seedTaskListId("today's pending"), pendingTaskListId)
        assertEquals(0x7DL, pendingTaskListId ushr 56)
        assertSame(pending, pendingTaskList(lists))
        assertTrue(isPendingTaskList(pending, lists))
        assertFalse(isPendingTaskList(home, lists))
    }

    @Test fun theFlagDecides_andATaskFromBeforeHasTheOldRule() {
        assertTrue(taskInPending(task(1), lists))                                   // no list, no flag
        assertTrue(taskInPending(task(2, pending.id, PENDING_LIST_NAME), lists))    // stored there by Windows 2.30 to 2.41
        assertFalse(taskInPending(task(3, home.id, "Home"), lists))
        assertTrue(taskInPending(task(4, home.id, "Home", true), lists))
        assertFalse(taskInPending(task(5, inPending = false), lists))
        assertFalse(taskInPending(task(6, inPending = true).copy(deletedAt = now), lists))
        assertFalse(taskInPending(Item(id = 7, tab = Tab.LEARN, title = "Read", inPending = true), lists))
    }

    @Test fun aReferencedTaskIsOneRecordInTwoPlaces() {
        val copied = task(4, home.id, "Home", true)
        val items = listOf(task(3, home.id, "Home"), copied, task(5, inPending = false), task(2, pending.id, PENDING_LIST_NAME))
        assertEquals(listOf(3L, 4L), tasksInList(items, home.id, lists).map { it.id })
        assertEquals(listOf(4L, 2L), tasksInList(items, pending.id, lists).map { it.id })
        assertEquals(listOf(5L, 2L), tasksInList(items, UNSORTED_LIST_ID, lists).map { it.id })
        assertSame(copied, tasksInList(items, pending.id, lists).first())
        assertEquals(home.id, taskListIdOf(copied, lists))
        assertNull(taskListIdOf(task(2, pending.id, PENDING_LIST_NAME), lists))     // Today's Pending is never a task's list
        assertEquals("Home", taskListNameOf(home.id, lists))
        assertEquals(UNGROUPED_LIST_NAME, taskListNameOf(null, lists))
    }

    @Test fun copyAndRemoveChangeOnlyTheReference() {
        val copied = addTaskToPending(task(3, home.id, "Home"), lists, now)
        assertEquals(true, copied.inPending)
        assertEquals(now, copied.pendingAt)
        assertEquals(home.id, copied.listId)
        val removed = removeTaskFromPending(copied, lists)
        assertEquals(false, removed.inPending)
        assertNull(removed.pendingAt)
        assertEquals(home.id, removed.listId)
        assertEquals("Home", removed.group)
        // Stored in Today's Pending by an older Windows: removing the reference leaves it in Un-grouped, not nowhere.
        val old = removeTaskFromPending(task(2, pending.id, PENDING_LIST_NAME), lists)
        assertNull(old.listId)
        assertNull(old.group)
        assertEquals(false, old.inPending)
        assertEquals(listOf(2L), tasksInList(listOf(old), UNSORTED_LIST_ID, lists).map { it.id })
        assertTrue(tasksInList(listOf(old), pending.id, lists).isEmpty())
    }

    @Test fun movingATaskKeepsItsReference() {
        val copied = task(4, home.id, "Home", true).copy(pendingAt = now - day)
        val moved = moveTaskTo(copied, office, lists)
        assertEquals(office.id, moved.listId)
        assertEquals("Office", moved.group)
        assertEquals(true, moved.inPending)
        assertEquals(now - day, moved.pendingAt)
        val plain = moveTaskTo(task(3, home.id, "Home"), office, lists)
        assertNull(plain.inPending)                                                 // not referenced before or after: nothing written
        assertFalse(taskInPending(plain, lists))
        // A task from before 2.42 in a list, moved to Un-grouped, must not start to show in Today's Pending.
        val out = moveTaskTo(task(3, home.id, "Home"), null, lists)
        assertEquals(false, out.inPending)
        assertFalse(taskInPending(out, lists))
        val old = moveTaskTo(task(2, pending.id, PENDING_LIST_NAME), home, lists)
        assertEquals(home.id, old.listId)
        assertEquals(true, old.inPending)
        val ungrouped = moveTaskTo(copied, null, lists)
        assertNull(ungrouped.listId)
        assertNull(ungrouped.group)
        assertEquals(true, ungrouped.inPending)
        assertNull(moveTaskTo(copied, pending, lists).listId)                       // never moved into Today's Pending
    }

    @Test fun aNewTaskIsPlacedWithOrWithoutAReference() {
        val blank = Item(id = 9, tab = Tab.TASKS, title = "Call the plumber", createdAt = now)
        val inList = placeTask(blank, home, true, lists, now)
        assertEquals(home.id, inList.listId)
        assertEquals("Home", inList.group)
        assertEquals(true, inList.inPending)
        assertEquals(now, inList.pendingAt)
        val quiet = placeTask(blank, home, false, lists, now)
        assertEquals(false, quiet.inPending)
        assertNull(quiet.pendingAt)
        val loose = placeTask(blank, null, true, lists, now)
        assertNull(loose.listId)
        assertEquals(true, loose.inPending)
        assertNull(placeTask(blank, pending, true, lists, now).listId)
    }

    @Test fun aDoneTaskLeavesTodaysPendingTheNextMorningOrAtOnce() {
        val active = task(4, home.id, "Home", true)
        val doneToday = active.copy(done = true, doneAt = now - 3_600_000)
        val doneYesterday = active.copy(done = true, doneAt = now - day)
        assertTrue(taskShownInPending(active, lists, now, PENDING_LEAVE_NEXT_DAY, utc))
        assertTrue(taskShownInPending(doneToday, lists, now, PENDING_LEAVE_NEXT_DAY, utc))
        assertFalse(taskShownInPending(doneYesterday, lists, now, PENDING_LEAVE_NEXT_DAY, utc))
        assertFalse(taskShownInPending(doneToday, lists, now, PENDING_LEAVE_NOW, utc))
        assertTrue(taskShownInPending(doneYesterday.copy(done = false, doneAt = null), lists, now, PENDING_LEAVE_NEXT_DAY, utc))
        assertEquals(1, tasksInList(listOf(doneYesterday), home.id, lists).size)   // still Done in its own list
        assertEquals(PENDING_LEAVE_NEXT_DAY, normalizePendingLeave(null))
        assertEquals(PENDING_LEAVE_NEXT_DAY, normalizePendingLeave("nonsense"))
        assertEquals(PENDING_LEAVE_NOW, normalizePendingLeave(" now "))
    }

    @Test fun carriedOverMeansPutThereBeforeTodayAndStillPending() {
        val today = task(1, inPending = true).copy(pendingAt = now - 3_600_000)
        val yesterday = task(2, inPending = true).copy(pendingAt = now - day)
        assertFalse(taskCarriedOver(today, lists, now, utc))
        assertTrue(taskCarriedOver(yesterday, lists, now, utc))
        assertTrue(taskCarriedOver(task(3), lists, now, utc))                       // from before 2.42: the day it was added
        assertFalse(taskCarriedOver(yesterday.copy(done = true, doneAt = now), lists, now, utc))
        assertFalse(taskCarriedOver(task(4, home.id, "Home"), lists, now, utc))
    }

    @Test fun todaysPendingIsCreatedOnce_revivedWhenDeleted_andItsNameIsReserved() {
        val made = ensurePendingTaskList(AppSettings(taskLists = listOf(home)), 50)
        val created = pendingTaskList(made.taskLists)!!
        assertEquals(pendingTaskListId, created.id)
        assertTrue(created.pinned)
        assertSame(made, ensurePendingTaskList(made, 99))
        val deleted = made.copy(taskLists = made.taskLists.map { if (it.id == created.id) it.copy(deletedAt = 60, updatedAt = 60) else it })
        val revived = pendingTaskList(ensurePendingTaskList(deleted, 55).taskLists)!!
        assertEquals(pendingTaskListId, revived.id)
        assertEquals(61L, revived.updatedAt)
        assertFalse(validTaskListName("Un-grouped"))
        assertFalse(validTaskListName(" ungrouped "))
        assertFalse(validTaskListName("Unsorted"))
        assertTrue(validTaskListName("Groceries"))
        assertTrue(validTaskListName(PENDING_LIST_NAME))
    }

    @Test fun theNewFieldsTravelInTheTaskJson_andOldJsonReadsAsUnset() {
        val gson = com.google.gson.Gson()
        val json = gson.toJson(task(4, home.id, "Home", true).copy(pendingAt = now))
        assertTrue(json.contains("\"inPending\":true"))
        assertTrue(json.contains("\"pendingAt\":$now"))
        val back = gson.fromJson(json, Item::class.java)
        assertEquals(true, back.inPending)
        assertEquals(now, back.pendingAt)
        val old = gson.fromJson("{\"id\":5,\"tab\":\"TASKS\",\"title\":\"Old\"}", Item::class.java)
        assertNull(old.inPending)
        assertNull(old.pendingAt)
    }
}
