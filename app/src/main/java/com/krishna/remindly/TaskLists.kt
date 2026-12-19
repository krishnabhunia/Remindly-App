package com.krishna.remindly

import java.util.Locale

/** Task lists are data, separate from Buy lists even when both use the same name. */
data class TaskList(
    val id: Long,
    val name: String = "",
    val icon: String? = null,
    val pinned: Boolean = false,
    val createdAt: Long = 0L,
    val updatedAt: Long = 0L,
    val deletedAt: Long? = null,
    // 2.32 — list type, cycle and name colour. Gson leaves a missing field null/0, so every one is read through
    // the helpers in TaskListCycle.kt. "RECURSIVE": every task returns to Active at each reset.
    val type: String? = null,
    val cycleMode: String? = null,      // DAILY · WEEKLY (cycleDays 1=Mon..7=Sun) · MONTHLY (1..31) · EVERY_N
    val cycleDays: List<Int>? = null,
    val cycleN: Int = 0,
    val cycleUnit: String? = null,      // D · W · M
    val resetMinute: Int = 0,           // minutes after midnight
    val cycleFrom: Long? = null,        // when the list became Recursive or its cycle last changed
    val lastResetAt: Long? = null,      // the cycle boundary whose reset was last applied
    val color: String? = null,          // "#RRGGBB" for the list name
    // 2.44 — lists inside lists: the list this one is inside; null = the top level. Read through TaskListTree.
    val parentId: Long? = null
)

private fun taskListKey(name: String) = name.trim().lowercase(Locale.ROOT)

/** Un-grouped (2.43) is the standing place of every task without a list; it has no record, so its name is reserved. */
const val UNGROUPED_LIST_NAME = "Un-grouped"
const val PENDING_LIST_NAME = "Today's Pending"
const val PENDING_LEAVE_NEXT_DAY = "NEXT_DAY"
const val PENDING_LEAVE_NOW = "NOW"

fun reservedTaskListName(name: String): Boolean = name.trim().let { n ->
    listOf("Unsorted", UNGROUPED_LIST_NAME, "Ungrouped").any { it.equals(n, ignoreCase = true) }
}
/** A name a new list (or a rename) may take. */
fun validTaskListName(name: String): Boolean = name.isNotBlank() && !reservedTaskListName(name)

/**
 * A name a stored list may have. Only "Unsorted" was refused before 2.43, so a list that was named "Un-grouped" or
 * "Ungrouped" then is still a list, with its tasks; it is simply renamed when it is next edited.
 */
fun storedTaskListName(name: String): Boolean = name.isNotBlank() && !name.trim().equals("Unsorted", ignoreCase = true)

/**
 * 2.43: a task may be saved without a list — it then lives in Un-grouped. Only a list that is chosen must still
 * exist. (Before 2.43 a new task needed a list when Tasks opened on the lists.)
 */
@Suppress("UNUSED_PARAMETER")
fun taskEditorListAllowed(
    settings: AppSettings, tab: Tab, selectedListId: Long?, existing: Item?, duplicate: Boolean = false
): Boolean = tab != Tab.TASKS || selectedListId == null || selectedListId == UNSORTED_LIST_ID ||
    liveTaskLists(settings.taskLists).any { it.id == selectedListId && !isPendingTaskList(it, settings.taskLists) }

@Suppress("USELESS_ELVIS")
fun healTaskList(list: TaskList): TaskList = list.copy(
    name = (list.name ?: "").trim(),
    icon = list.icon?.trim()?.takeIf { it.isNotBlank() },
    // Today's Pending shows references (2.43): it is never Recursive, or its reset would reach tasks of other lists.
    type = if (isRecursiveList(list) && !isPendingRecord(list)) TASK_LIST_RECURSIVE else null,
    color = cleanListColor(list.color),
    parentId = list.parentId?.takeIf { it > 0L && it != list.id },
    createdAt = list.createdAt.coerceAtLeast(0L),
    updatedAt = maxOf(list.updatedAt, list.deletedAt ?: 0L, 0L)
)

/** True for the Today's Pending record itself, by its seeded id or its name. */
@Suppress("USELESS_ELVIS")
fun isPendingRecord(list: TaskList?): Boolean = list != null &&
    (list.id == pendingTaskListId || (list.name ?: "").trim().equals(PENDING_LIST_NAME, ignoreCase = true))

fun liveTaskLists(lists: List<TaskList>): List<TaskList> = lists.filter {
    it.id > 0L && it.deletedAt == null && storedTaskListName(it.name)
}

fun taskListNamed(lists: List<TaskList>, name: String?): TaskList? {
    val key = name?.let(::taskListKey)?.takeIf { it.isNotEmpty() } ?: return null
    return liveTaskLists(lists).firstOrNull { taskListKey(it.name) == key }
}

// ───────────── Today's Pending: the default list, holding references (2.43, same rules as Windows' TaskLists) ─────────────

/** The id comes from the name, like every seeded list, so the phone and the PC arrive at one list. */
val pendingTaskListId: Long get() = seedTaskListId(PENDING_LIST_NAME)

fun pendingTaskList(lists: List<TaskList>): TaskList? {
    val live = liveTaskLists(lists)
    return live.firstOrNull { it.id == pendingTaskListId } ?: taskListNamed(live, PENDING_LIST_NAME)
}

fun isPendingTaskList(list: TaskList?, lists: List<TaskList>): Boolean = list != null && pendingTaskList(lists)?.id == list.id

/** The id Today's Pending is opened by. Its record is created the first time a task is put there; until then this id stands for it. */
fun pendingTaskListIdIn(lists: List<TaskList>): Long = pendingTaskList(lists)?.id ?: pendingTaskListId

/** Settings with a live Today's Pending. A deleted one is revived, never duplicated under a new id. */
fun ensurePendingTaskList(settings: AppSettings, now: Long): AppSettings {
    if (pendingTaskList(settings.taskLists) != null) return settings
    val old = settings.taskLists.firstOrNull { it.id == pendingTaskListId }
    val stamp = maxOf(now, if (old == null) 0L else old.updatedAt + 1L)
    val list = (old ?: TaskList(pendingTaskListId, createdAt = now))
        .copy(name = PENDING_LIST_NAME, pinned = true, deletedAt = null, updatedAt = stamp)
    return mirrorTaskListsIntoSettings(settings.copy(taskLists = mergeTaskLists(settings.taskLists, listOf(list))))
}

/**
 * The list a task lives in, or null for Un-grouped. A stamped task never falls back to an old name when its list
 * was removed. Today's Pending is never that list (2.43): it holds references, so a task that Windows 2.30 to 2.41
 * stored in it lives in Un-grouped and is referenced from there.
 */
fun taskListIdOf(item: Item, lists: List<TaskList>): Long? {
    if (item.tab != Tab.TASKS) return null
    val live = liveTaskLists(lists)
    val stamped = item.listId
    val id = if (stamped != null) live.firstOrNull { it.id == stamped }?.id else taskListNamed(live, item.group)?.id
    return id?.takeIf { it != pendingTaskList(live)?.id }
}

/** What a card in Today's Pending says about where the task lives: its own list's name, or Un-grouped without one. */
fun pendingHomeChip(item: Item, lists: List<TaskList>): String = taskListNameOf(taskListIdOf(item, lists), lists)

/** The start of the day after [now], in [zone]: when Today's Pending next changes by itself. */
fun nextLocalDayStart(now: Long, zone: java.util.TimeZone = java.util.TimeZone.getDefault()): Long {
    val cal = java.util.Calendar.getInstance(zone)
    cal.timeInMillis = now
    cal.set(java.util.Calendar.HOUR_OF_DAY, 0); cal.set(java.util.Calendar.MINUTE, 0)
    cal.set(java.util.Calendar.SECOND, 0); cal.set(java.util.Calendar.MILLISECOND, 0)
    cal.add(java.util.Calendar.DAY_OF_MONTH, 1)
    return cal.timeInMillis
}

fun taskListNameOf(listId: Long?, lists: List<TaskList>): String =
    listId?.let { id -> liveTaskLists(lists).firstOrNull { it.id == id }?.name } ?: UNGROUPED_LIST_NAME

fun normalizePendingLeave(code: String?): String =
    if (code?.trim().equals(PENDING_LEAVE_NOW, ignoreCase = true)) PENDING_LEAVE_NOW else PENDING_LEAVE_NEXT_DAY

private fun startOfLocalDay(now: Long, zone: java.util.TimeZone): Long {
    val cal = java.util.Calendar.getInstance(zone)
    cal.timeInMillis = now
    cal.set(java.util.Calendar.HOUR_OF_DAY, 0); cal.set(java.util.Calendar.MINUTE, 0)
    cal.set(java.util.Calendar.SECOND, 0); cal.set(java.util.Calendar.MILLISECOND, 0)
    return cal.timeInMillis
}

/**
 * True when the task is referenced from Today's Pending. The stored flag decides; a task from before 2.43 has none,
 * and then a task without a list of its own is referenced. One task, two places: nothing is copied, so Done, an
 * edit or a delete in either place is the same change.
 */
fun taskInPending(item: Item, lists: List<TaskList>): Boolean =
    item.tab == Tab.TASKS && item.deletedAt == null && (item.inPending ?: (taskListIdOf(item, lists) == null))

/** A Done task stays under Done for the day it was done and leaves the next morning (or at once, by the setting). */
fun taskShownInPending(
    item: Item, lists: List<TaskList>, now: Long, leave: String? = null, zone: java.util.TimeZone = java.util.TimeZone.getDefault()
): Boolean {
    if (!taskInPending(item, lists)) return false
    if (!item.done) return true
    return normalizePendingLeave(leave) == PENDING_LEAVE_NEXT_DAY && (item.doneAt ?: now) >= startOfLocalDay(now, zone)
}

/** A pending task that was put there before today: it shows the "Carried over" tag. */
fun taskCarriedOver(item: Item, lists: List<TaskList>, now: Long, zone: java.util.TimeZone = java.util.TimeZone.getDefault()): Boolean {
    val since = item.pendingAt ?: item.createdAt
    return !item.done && taskInPending(item, lists) && since > 0L && since < startOfLocalDay(now, zone)
}

/** Referenced from Today's Pending, whether or not the task is in the Bin (taskInPending adds "and not deleted"). */
private fun taskReferenced(item: Item, lists: List<TaskList>): Boolean =
    item.tab == Tab.TASKS && (item.inPending ?: (taskListIdOf(item, lists) == null))

/**
 * A task that Windows 2.30 to 2.41 stored in Today's Pending gets its real place written: no list (Un-grouped).
 * It stays referenced, by the same rule as before, so nothing else is written.
 */
fun settleTask(item: Item, lists: List<TaskList>): Item =
    if (item.tab == Tab.TASKS && item.listId != null && pendingTaskList(lists)?.id == item.listId) item.copy(listId = null, group = null)
    else item

/** The task with a reference in Today's Pending. Its own list is not changed. */
fun addTaskToPending(item: Item, lists: List<TaskList>, now: Long): Item = settleTask(item, lists).copy(inPending = true, pendingAt = now)

/** The task without its reference; it stays in its own list. */
fun removeTaskFromPending(item: Item, lists: List<TaskList>): Item = settleTask(item, lists).copy(inPending = false, pendingAt = null)

/**
 * The task in another list (null = Un-grouped). Its reference in Today's Pending moves with it: the flag is written
 * only when the move alone would change whether the task is referenced (a task from before 2.43 has no flag).
 */
fun moveTaskTo(item: Item, target: TaskList?, lists: List<TaskList>): Item {
    val was = taskReferenced(item, lists)
    val own = target?.takeIf { !isPendingTaskList(it, lists) }
    val moved = settleTask(item, lists).copy(listId = own?.id, group = own?.name)
    return if (taskReferenced(moved, lists) == was) moved else moved.copy(inPending = was)
}

/**
 * An edited task with the list and the tick chosen in its editor. The task is moved only when the person chose
 * another list than the one the editor opened with ([openedListId], null = Un-grouped): a change of the tick alone
 * leaves its place as it is. So a task whose list has not arrived on this phone yet (it shows under Un-grouped
 * until then) keeps that list, also when the list arrives while the editor is open.
 */
fun editedTaskPlace(item: Item, openedListId: Long?, chosen: TaskList?, alsoPending: Boolean, wasInPending: Boolean,
                    lists: List<TaskList>, now: Long): Item {
    val sameHome = openedListId == chosen?.id
    val placed = if (sameHome) item else moveTaskTo(item, chosen, lists)
    return when {
        alsoPending == wasInPending -> placed
        alsoPending -> addTaskToPending(placed, lists, now)
        else -> removeTaskFromPending(placed, lists)
    }
}

/** A new task for a list (null = Un-grouped), with or without a reference in Today's Pending. */
fun placeTask(item: Item, list: TaskList?, inPending: Boolean, lists: List<TaskList>, now: Long): Item {
    val own = list?.takeIf { !isPendingTaskList(it, lists) }
    return item.copy(listId = own?.id, group = own?.name, inPending = inPending, pendingAt = if (inPending) now else null)
}

/**
 * The tasks of a list. Today's Pending: the tasks referenced from it (with [now], as it shows them today).
 * Un-grouped (UNSORTED_LIST_ID): the tasks without a list. Any other list: the tasks that live in it.
 */
fun tasksInList(items: List<Item>, listId: Long, lists: List<TaskList>, now: Long? = null, leave: String? = null): List<Item> {
    val live = liveTaskLists(lists)
    val tasks = items.filter { it.tab == Tab.TASKS && it.deletedAt == null }
    if (listId > 0L && pendingTaskListIdIn(live) == listId)
        return tasks.filter { if (now != null) taskShownInPending(it, live, now, leave) else taskInPending(it, live) }
    return tasks.filter {
        if (listId == UNSORTED_LIST_ID) taskListIdOf(it, live) == null else taskListIdOf(it, live) == listId
    }
}

/** The Task prefix differs from Buy's 0x7E and lies outside device-generated IDs. */
fun seedTaskListId(name: String): Long {
    var hash = -0x340d631b7bdddcdbL
    for (byte in taskListKey(name).toByteArray(Charsets.UTF_8)) {
        hash = (hash xor (byte.toLong() and 0xFF)) * 0x100000001b3L
    }
    return (0x7DL shl 56) or (hash and ((1L shl 56) - 1))
}

data class TaskListSeed(val lists: List<TaskList>, val items: List<Item>)

/**
 * Idempotent legacy migration. Configured groups (including empty ones) become lists. A
 * tombstone blocks stale groups from recreating a deleted list. Only changed tasks return,
 * with reminder and completion fields preserved and no synthetic item update timestamp.
 */
fun seedTaskLists(
    items: List<Item>, lists: List<TaskList>, groupNames: List<String>, icons: Map<String, String>, now: Long
): TaskListSeed {
    val out = mergeTaskLists(emptyList(), lists).toMutableList()
    val names = LinkedHashMap<String, String>()
    (groupNames + items.filter { it.tab == Tab.TASKS && it.deletedAt == null && it.listId == null }.mapNotNull { it.group })
        .forEach { raw -> if (storedTaskListName(raw)) names.putIfAbsent(taskListKey(raw), raw.trim()) }
    names.forEach { (key, name) ->
        if (taskListNamed(out, name) != null || out.any { it.deletedAt != null && taskListKey(it.name) == key }) return@forEach
        val id = seedTaskListId(name)
        if (out.any { it.id == id }) return@forEach
        out += TaskList(id, name, icons.entries.firstOrNull { taskListKey(it.key) == key }?.value?.trim()?.takeIf { it.isNotBlank() },
            createdAt = now, updatedAt = now)
    }
    // Two devices may independently create the same live name. Keep a stable winner, and
    // remap the duplicate's tasks before tombstoning the duplicate record.
    val remap = mutableMapOf<Long, TaskList>()
    liveTaskLists(out).groupBy { taskListKey(it.name) }.values.filter { it.size > 1 }.forEach { same ->
        val winner = same.sortedWith(compareBy<TaskList>({ it.createdAt }, { it.id })).first()
        same.filter { it.id != winner.id }.forEach { remap[it.id] = winner }
    }
    val healed = out.map { list ->
        val parent = list.parentId
        when {
            list.id in remap -> list.copy(deletedAt = now, updatedAt = maxOf(now, list.updatedAt))
            // 2.44: a list inside the duplicate that is removed moves into the list that stays, with a newer
            // stamp so the correction syncs. Without this it would show at the top level.
            list.deletedAt == null && parent != null && parent in remap -> list.copy(
                parentId = remap.getValue(parent).id.takeIf { it != list.id },
                updatedAt = maxOf(now, if (list.updatedAt == Long.MAX_VALUE) list.updatedAt else list.updatedAt + 1L))
            else -> list
        }
    }
    val changed = items.mapNotNull { item ->
        if (item.tab != Tab.TASKS || item.deletedAt != null) return@mapNotNull null
        val list = item.listId?.let { remap[it] }
            ?: taskListIdOf(item, healed)?.let { id -> liveTaskLists(healed).first { it.id == id } }
        val result = if (list != null) item.copy(listId = list.id, group = list.name)
            else item.copy(listId = null, group = null)
        result.takeIf { it != item }
    }
    return TaskListSeed(healed, changed)
}

/** Per-ID merge; deletion wins an equal timestamp to avoid resurrecting a removed list. */
fun mergeTaskLists(local: List<TaskList>, incoming: List<TaskList>): List<TaskList> {
    val byId = LinkedHashMap<Long, TaskList>()
    (local + incoming).forEach { raw ->
        val list = healTaskList(raw)
        if (list.id <= 0L) return@forEach
        val previous = byId[list.id]
        if (previous == null || compareTaskListVersions(list, previous) > 0) byId[list.id] = list
    }
    return byId.values.toList()
}

private fun compareTaskListVersions(a: TaskList, b: TaskList): Int = compareValuesBy(a, b,
    { it.updatedAt }, { it.deletedAt != null }, { it.deletedAt ?: 0L },
    { it.name }, { it.icon ?: "" }, { it.pinned }, { it.createdAt },
    // 2.32: same extra tie-breakers, in the same order, as Windows' TaskLists.Compare.
    { it.lastResetAt ?: 0L }, { it.type ?: "" }, { it.cycleFrom ?: 0L }, { it.color ?: "" },
    // 2.44: the list it is inside, last, as on Windows.
    { it.parentId ?: 0L })

/** Legacy group screens read task names; list records remain the source of truth. */
fun mirrorTaskListsIntoSettings(settings: AppSettings): AppSettings {
    val live = liveTaskLists(settings.taskLists).sortedBy { taskListKey(it.name) }
    return settings.copy(tasksGroups = live.map { it.name })
}

data class TaskListStats(val active: Int, val done: Int, val lastActivity: Long)

fun taskListStats(listItems: List<Item>, listUpdatedAt: Long = 0L): TaskListStats {
    val live = listItems.filter { it.tab == Tab.TASKS && it.deletedAt == null }
    val lastActivity = maxOf(listUpdatedAt, live.maxOfOrNull { maxOf(it.updatedAt, it.createdAt, it.doneAt ?: 0L) } ?: 0L)
    return TaskListStats(live.count { !it.done }, live.count { it.done }, lastActivity)
}

fun sortedTaskLists(
    lists: List<TaskList>, mode: String, lastActivity: (TaskList) -> Long = { it.updatedAt }
): List<TaskList> {
    val order = if (mode == "AZ") compareBy<TaskList> { taskListKey(it.name) }
        else compareByDescending<TaskList> { lastActivity(it) }.thenBy { taskListKey(it.name) }
    return liveTaskLists(lists).sortedWith(compareBy<TaskList> { !it.pinned }.then(order).thenBy { it.id })
}
