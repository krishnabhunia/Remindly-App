package com.krishna.remindly

import com.google.gson.Gson
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/**
 * 2.44 (round 8 part 2, approved 19 Dec 2026): lists inside lists. A list may name a parent list; any number of
 * levels. A list cannot go inside itself or a list under it, and a Recursive list resets its own tasks only. The
 * same rules, with the same results, as Windows' TaskTreeTests. The phone has no Bin for lists: deleting a list
 * moves the lists inside it up one level.
 */
class TaskListTreeTest {
    private val now = 1_800_000_000_000L
    private fun l(id: Long, name: String, parent: Long? = null, updated: Long = 10) =
        TaskList(id, name, createdAt = 1, updatedAt = updated, parentId = parent)
    private val pending = TaskList(pendingTaskListId, PENDING_LIST_NAME, createdAt = 1, updatedAt = 1)
    private val home = l(1, "Home")
    private val kitchen = l(2, "Kitchen", 1)
    private val fridge = l(3, "Fridge", 2)
    private val garden = l(4, "Garden", 1)
    private val office = l(5, "Office")
    private val lists = listOf(pending, home, kitchen, fridge, garden, office)
    private fun task(id: Long, list: TaskList?) = Item(id = id, tab = Tab.TASKS, title = "Task $id", listId = list?.id,
        group = list?.name, inPending = false, createdAt = now - 1000, updatedAt = now - 1000)

    @Test fun aListKnowsItsParentItsPathAndTheListsInsideIt() {
        val tree = TaskListTree.of(lists)
        assertNull(tree.parentOf(home.id))
        assertEquals(home.id, tree.parentOf(kitchen.id)!!.id)
        assertEquals(listOf("Home", "Office", PENDING_LIST_NAME), tree.children(0).map { it.name })
        assertEquals(listOf("Garden", "Kitchen"), tree.children(home.id).map { it.name })
        assertEquals("Home › Kitchen › Fridge", tree.pathText(fridge.id))
        assertEquals("Home › Kitchen", tree.insideText(fridge.id))
        assertEquals("", tree.insideText(home.id))
        assertEquals(listOf(0, 1, 2), listOf(home, kitchen, fridge).map { tree.depth(it.id) })
        assertEquals(listOf("Garden", "Kitchen", "Fridge"), tree.descendants(home.id).map { it.name })
        assertEquals(3, tree.height(home.id))
        assertEquals(1, tree.height(office.id))
        assertTrue(tree.isUnder(fridge.id, home.id))
        assertFalse(tree.isUnder(home.id, fridge.id))
        assertTrue(tree.hasChildren(kitchen.id))
        assertFalse(tree.hasChildren(fridge.id))
    }

    @Test fun theTreeOrderIsAParentThenEverythingInsideIt() {
        val flat = TaskListTree.of(lists).flat()
        assertEquals(listOf("Home", "Garden", "Kitchen", "Fridge", "Office"), flat.map { it.first.name })
        assertEquals(listOf(0, 1, 1, 2, 0), flat.map { it.second })
    }

    @Test fun theTasksPageShowsTheTopLevelAndTheOpenBranches() {
        val tree = TaskListTree.of(lists)
        val byName: (List<TaskList>) -> List<TaskList> = { level -> level.sortedBy { it.name } }
        val closed = tree.rows(emptySet(), byName)
        assertEquals(listOf("Home", "Office"), closed.map { it.list.name })             // Today's Pending has its own card
        assertEquals(listOf(false, null), closed.map { it.open })                        // only Home has an arrow
        val open = tree.rows(setOf(home.id), byName)
        assertEquals(listOf("Home", "Garden", "Kitchen", "Office"), open.map { it.list.name })
        assertEquals(listOf(0, 1, 1, 0), open.map { it.depth })
        assertEquals(listOf(true, null, false, null), open.map { it.open })
        val reversed = tree.rows(setOf(home.id, kitchen.id)) { level -> level.sortedByDescending { it.name } }
        assertEquals(listOf("Office", "Home", "Kitchen", "Fridge", "Garden"), reversed.map { it.list.name })
    }

    @Test fun aListCannotGoInsideItselfOrAListUnderIt() {
        val tree = TaskListTree.of(lists)
        assertNotNull(tree.moveProblem(home.id, home.id))
        assertNotNull(tree.moveProblem(home.id, kitchen.id))
        assertNotNull(tree.moveProblem(home.id, fridge.id))
        assertNull(tree.moveProblem(fridge.id, office.id))
        assertNull(tree.moveProblem(kitchen.id, 0))
        assertNull(tree.moveProblem(home.id, office.id))
        assertNotNull(tree.moveProblem(999, office.id))
        assertNotNull(tree.moveProblem(office.id, 999))
    }

    @Test fun todaysPendingStaysAtTheTopLevelAndHoldsNoList() {
        val tree = TaskListTree.of(lists)
        assertNotNull(tree.moveProblem(pending.id, home.id))
        assertNotNull(tree.moveProblem(office.id, pending.id))
        assertNotNull(tree.newInsideProblem(pending.id))
        assertNull(tree.newInsideProblem(fridge.id))
        assertNull(tree.newInsideProblem(0))
        val odd = TaskListTree.of(listOf(pending.copy(parentId = home.id), home, office.copy(parentId = pending.id)))
        assertNull(odd.parentOf(pending.id))
        assertNull(odd.parentOf(office.id))
    }

    @Test fun movingAListChangesOnlyItsOwnRecordSoEverythingInsideMovesWithIt() {
        val moved = moveTaskList(kitchen, office.id, now)
        assertEquals(office.id, moved.parentId)
        assertEquals(now, moved.updatedAt)
        val tree = TaskListTree.of(mergeTaskLists(lists, listOf(moved)))
        assertEquals("Office › Kitchen › Fridge", tree.pathText(fridge.id))
        assertEquals(listOf("Garden"), tree.children(home.id).map { it.name })
        assertNull(moveTaskList(moved, 0, now).parentId)
        assertEquals(now + 1, moveTaskList(moved, 0, now).updatedAt)
        assertEquals("Moved the list Kitchen into Office. Everything inside it moved with it.", taskListMovedMessage("Kitchen", "Office", 2))
        assertEquals("Moved the list Kitchen to the top level.", taskListMovedMessage("Kitchen", null, 0))
    }

    @Test fun anyNumberOfLevelsUnlessSettingsSaysAtMostThree() {
        val tree = TaskListTree.of(lists)
        assertNull(tree.moveProblem(office.id, fridge.id))
        assertNotNull(tree.moveProblem(office.id, fridge.id, LIST_LEVELS_THREE))
        assertNull(tree.moveProblem(office.id, kitchen.id, LIST_LEVELS_THREE))
        assertNotNull(tree.moveProblem(home.id, office.id, LIST_LEVELS_THREE))
        assertNotNull(tree.newInsideProblem(fridge.id, LIST_LEVELS_THREE))
        assertNull(tree.newInsideProblem(kitchen.id, LIST_LEVELS_THREE))
        assertEquals(LIST_LEVELS_ANY, normalizeListLevels(null))
        assertEquals(LIST_LEVELS_ANY, normalizeListLevels("nonsense"))
        assertEquals(LIST_LEVELS_THREE, normalizeListLevels(" three "))
    }

    @Test fun aMissingDeletedOrLoopedParentLeavesTheListAtTheTopLevel() {
        val orphan = TaskListTree.of(listOf(l(2, "Kitchen", 1), l(3, "Fridge", 2)))
        assertNull(orphan.parentOf(2))
        assertEquals("Kitchen › Fridge", orphan.pathText(3))
        val deleted = TaskListTree.of(listOf(l(1, "Home").copy(deletedAt = 5), l(2, "Kitchen", 1)))
        assertNull(deleted.parentOf(2))
        val loop = TaskListTree.of(listOf(l(1, "A", 2), l(2, "B", 1), l(3, "C", 1)))
        assertNull(loop.parentOf(1))
        assertNull(loop.parentOf(2))
        assertEquals(1L, loop.parentOf(3)!!.id)
        assertEquals(3, loop.flat().size)
        assertNull(TaskListTree.of(listOf(l(1, "Self", 1))).parentOf(1))
        assertNull(healTaskList(l(1, "Self", 1)).parentId)
        assertNull(healTaskList(l(1, "Zero", 0)).parentId)
    }

    @Test fun aTaskLivesInItsOwnListAndARecursiveListResetsItsOwnTasksOnly() {
        val items = listOf(task(1, home).copy(done = true, doneAt = now - 10), task(2, kitchen).copy(done = true, doneAt = now - 10), task(3, fridge))
        assertEquals(listOf(1L), tasksInList(items, home.id, lists).map { it.id })
        assertEquals(listOf(2L), tasksInList(items, kitchen.id, lists).map { it.id })
        val reset = taskListResetNow(tasksInList(items, home.id, lists), now)
        assertEquals(listOf(1L), reset.map { it.id })
        assertTrue(reset.all { !it.done })
    }

    @Test fun onThePhoneDeletingAListMovesTheListsInsideItUpOneLevel() {
        val changed = deleteTaskListKeepingInside(kitchen, lists, now)
        assertEquals(listOf("Kitchen", "Fridge"), changed.map { it.name })
        assertEquals(now, changed[0].deletedAt)
        assertEquals(home.id, changed[1].parentId)                       // Fridge is now inside Home
        assertNull(changed[1].deletedAt)
        val tree = TaskListTree.of(mergeTaskLists(lists, changed))
        assertEquals("Home › Fridge", tree.pathText(fridge.id))
        val top = deleteTaskListKeepingInside(home, lists, now)
        assertEquals(listOf("Home", "Garden", "Kitchen"), top.map { it.name })
        assertTrue(top.drop(1).all { it.parentId == null && it.deletedAt == null })   // from the top level they go to the top level
        assertEquals("Kitchen › Fridge", TaskListTree.of(mergeTaskLists(lists, top)).pathText(fridge.id))
    }

    @Test fun theParentIsStoredSyncedAndSettlesAnEqualPair() {
        val gson = Gson()
        val json = gson.toJson(kitchen)
        assertTrue(json.contains("\"parentId\":1"))
        assertEquals(1L, gson.fromJson(json, TaskList::class.java).parentId)
        assertNull(gson.fromJson("{\"id\":9,\"name\":\"Old\"}", TaskList::class.java).parentId)   // a list from before 2.44
        val top = kitchen.copy(parentId = null)
        assertEquals(1L, mergeTaskLists(listOf(top), listOf(kitchen)).single().parentId)
        assertEquals(1L, mergeTaskLists(listOf(kitchen), listOf(top)).single().parentId)
        assertNull(mergeTaskLists(listOf(kitchen), listOf(top.copy(updatedAt = 11))).single().parentId)
    }

    @Test fun anUnchangedChoiceInTheMoveSheetIsNeverAMove() {
        // Kitchen's parent (9) has not arrived yet, so the sheet opens with Top level chosen.
        val waiting = l(2, "Kitchen", 9)
        assertNull(TaskListTree.of(listOf(waiting)).parentOf(2))
        assertFalse(taskListMoveChosen(openedParentId = 0L, chosenId = 0L))
        // The parent arrives while the sheet is open: the list now resolves inside it, and the unchanged choice
        // still is not a move, so the parent is kept.
        val arrived = listOf(waiting, l(9, "Home"))
        assertEquals(9L, TaskListTree.of(arrived).parentOf(2)?.id)
        assertFalse(taskListMoveChosen(openedParentId = 0L, chosenId = 0L))
        assertTrue(taskListMoveChosen(openedParentId = 0L, chosenId = 9L))
    }

    @Test fun aListInsideADuplicateThatIsRemovedMovesIntoTheListThatStays() {
        // Two devices made "Home" while offline; Kitchen was put inside the one that loses.
        val first = TaskList(1, "Home", createdAt = 1, updatedAt = 10)
        val second = TaskList(9, "Home", createdAt = 5, updatedAt = 10)
        val inside = l(2, "Kitchen", 9)
        val deeper = l(3, "Fridge", 2)
        val seed = seedTaskLists(listOf(task(1, second)), listOf(first, second, inside, deeper), emptyList(), emptyMap(), now)
        val lists = seed.lists
        assertEquals(now, lists.first { it.id == 9L }.deletedAt)                    // the later duplicate is removed
        assertEquals(1L, lists.first { it.id == 2L }.parentId)                      // Kitchen is inside the Home that stays
        assertEquals(now, lists.first { it.id == 2L }.updatedAt)                    // stamped newer, so the correction syncs
        assertEquals(2L, lists.first { it.id == 3L }.parentId)                      // deeper lists are untouched
        assertEquals("Home › Kitchen › Fridge", TaskListTree.of(lists).pathText(3))
        assertEquals(1L, seed.items.single().listId)                                // its task moved too, as before
        // Running it again changes nothing.
        val again = seedTaskLists(emptyList(), lists, emptyList(), emptyMap(), now + 50)
        assertEquals(lists, again.lists)
    }

    @Test fun theLeaveSettingsCheckSeesTheLevelsChoice() {
        val old = AppSettings()
        assertTrue(settingsDiff(old, old.copy()).isEmpty())
        assertEquals(1, settingsDiff(old, old.copy(listLevels = LIST_LEVELS_THREE)).size)
    }

    @Test fun theWordsForWhatAListHolds() {
        assertEquals("", taskListInsideSummary(0, 5))
        assertEquals("1 list inside · 1 task in all", taskListInsideSummary(1, 1))
        assertEquals("2 lists inside · 7 tasks in all", taskListInsideSummary(2, 7))
    }
}
