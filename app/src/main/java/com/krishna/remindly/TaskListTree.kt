package com.krishna.remindly

/**
 * Lists inside lists (2.43, round 8 part 2). Every task list may name a parent list; a list without one is at the
 * top level. Any number of levels. Today's Pending holds references and Un-grouped has no record, so neither can be
 * put inside a list or hold one. The tree is read from the live lists each time: a parent that is deleted, missing
 * or part of a loop (two devices moved lists into each other) simply leaves its list at the top level, and nothing
 * is rewritten until the user moves a list. Same rules as Windows' TaskTree.
 */
const val LIST_LEVELS_ANY = "ANY"
const val LIST_LEVELS_THREE = "THREE"
const val LIST_PATH_SEPARATOR = " › "
const val LIST_TOP_LEVEL_NAME = "Top level"

fun normalizeListLevels(code: String?): String =
    if (code?.trim().equals(LIST_LEVELS_THREE, ignoreCase = true)) LIST_LEVELS_THREE else LIST_LEVELS_ANY

/** The most levels a branch may have, or null for any number. */
fun maxListLevels(code: String?): Int? = if (normalizeListLevels(code) == LIST_LEVELS_THREE) 3 else null

/** One row of the Tasks page's tree. [open] is null for a list with nothing inside. */
data class TaskListRow(val list: TaskList, val depth: Int, val open: Boolean?)

class TaskListTree private constructor(lists: List<TaskList>) {
    private val byId: Map<Long, TaskList> = liveTaskLists(lists).associateBy { it.id }
    private val pendingId: Long? = pendingTaskList(lists)?.id
    private val parent = HashMap<Long, Long>()
    private val children = HashMap<Long, MutableList<TaskList>>()

    init {
        byId.values.forEach { list ->
            val up = effective(list)
            if (up != 0L) {
                parent[list.id] = up
                children.getOrPut(up) { mutableListOf() }.add(list)
            }
        }
    }

    companion object {
        fun of(lists: List<TaskList>): TaskListTree = TaskListTree(lists)
    }

    private fun canNest(list: TaskList) = list.id != pendingId

    /** The parent that counts: a live list other than Today's Pending, and never one that closes a loop. */
    private fun effective(list: TaskList): Long {
        val raw = list.parentId ?: return 0L
        if (raw <= 0L || raw == list.id || !canNest(list)) return 0L
        val up = byId[raw] ?: return 0L
        if (!canNest(up)) return 0L
        // Walk up the stored parents. Coming back to this list means it is on a loop: it stays at the top level.
        var at = raw
        repeat(byId.size + 1) {
            val next = byId[at]?.parentId ?: return raw
            if (next <= 0L) return raw
            if (next == list.id) return 0L
            at = next
        }
        return raw   // a loop further up that this list is not part of: its own parent still counts
    }

    fun find(id: Long): TaskList? = byId[id]

    /** The list this one is inside, or null at the top level. */
    fun parentOf(id: Long): TaskList? = parent[id]?.let { byId[it] }

    /** The lists directly inside (0 = the top level), by name. Today's Pending is a top-level list. */
    fun children(parentId: Long): List<TaskList> {
        val found = if (parentId == 0L) byId.values.filter { it.id !in parent } else children[parentId].orEmpty()
        return found.sortedWith(compareBy<TaskList>({ it.name.lowercase() }, { it.id }))
    }

    fun hasChildren(id: Long): Boolean = children.containsKey(id)

    /** From the top level down to the list itself. */
    fun path(id: Long): List<TaskList> {
        val out = ArrayList<TaskList>()
        var at = find(id)
        while (at != null && out.size <= byId.size) {
            out.add(0, at)
            at = parentOf(at.id)
        }
        return out
    }

    /** "Home › Kitchen › Fridge". */
    fun pathText(id: Long): String = path(id).joinToString(LIST_PATH_SEPARATOR) { it.name }

    /** The lists this one is inside, as "Home › Kitchen"; empty at the top level. */
    fun insideText(id: Long): String = path(id).dropLast(1).joinToString(LIST_PATH_SEPARATOR) { it.name }

    /** 0 at the top level, 1 inside a top-level list, and so on. */
    fun depth(id: Long): Int = (path(id).size - 1).coerceAtLeast(0)

    /** Every list inside, at any level, in tree order. */
    fun descendants(id: Long): List<TaskList> {
        val all = ArrayList<TaskList>()
        fun walk(up: Long) { children(up).forEach { all.add(it); walk(it.id) } }
        if (id != 0L) walk(id)
        return all
    }

    /** Levels of the branch that starts at this list: 1 for a list with nothing inside. */
    fun height(id: Long): Int = 1 + (children(id).maxOfOrNull { height(it.id) } ?: 0)

    fun isUnder(id: Long, ancestorId: Long): Boolean {
        var at = parentOf(id)
        while (at != null) {
            if (at.id == ancestorId) return true
            at = parentOf(at.id)
        }
        return false
    }

    /** Every live list with its depth, in tree order: a parent, then everything inside it. Today's Pending is left out. */
    fun flat(): List<Pair<TaskList, Int>> {
        val rows = ArrayList<Pair<TaskList, Int>>()
        fun walk(up: Long, depth: Int) {
            children(up).forEach { kid ->
                if (kid.id == pendingId) return@forEach
                rows.add(kid to depth)
                walk(kid.id, depth + 1)
            }
        }
        walk(0L, 0)
        return rows
    }

    /**
     * The Tasks page's rows: the top level in the page's order, and under every open list the lists inside it.
     * Today's Pending has its own card above, so it is left out.
     */
    fun rows(open: Set<Long>, order: (List<TaskList>) -> List<TaskList>): List<TaskListRow> {
        val rows = ArrayList<TaskListRow>()
        fun walk(up: Long, depth: Int) {
            order(children(up).filter { it.id != pendingId }).forEach { list ->
                val isOpen = if (hasChildren(list.id)) list.id in open else null
                rows.add(TaskListRow(list, depth, isOpen))
                if (isOpen == true) walk(list.id, depth + 1)
            }
        }
        walk(0L, 0)
        return rows
    }

    /**
     * Why the list cannot go there ([targetId] 0 = the top level), or null when it can. A list cannot go inside
     * itself or a list under it; Today's Pending cannot be moved or hold a list.
     */
    fun moveProblem(listId: Long, targetId: Long, levels: String? = null): String? {
        val list = find(listId) ?: return "This list is no longer available."
        if (!canNest(list)) return "$PENDING_LIST_NAME always stays at the top level."
        if (targetId == 0L) return null
        val target = find(targetId) ?: return "That list is no longer available."
        if (!canNest(target)) return "$PENDING_LIST_NAME shows references and cannot hold a list."
        if (targetId == listId || isUnder(targetId, listId)) return "A list cannot go inside itself or a list under it."
        val max = maxListLevels(levels)
        if (max != null && depth(targetId) + 1 + height(listId) > max)
            return "That would make more than $max levels. Settings allows any number."
        return null
    }

    /** Why a new list cannot be made inside this one, or null when it can. */
    fun newInsideProblem(parentId: Long, levels: String? = null): String? {
        if (parentId == 0L) return null
        val up = find(parentId) ?: return "That list is no longer available."
        if (!canNest(up)) return "$PENDING_LIST_NAME shows references and cannot hold a list."
        val max = maxListLevels(levels)
        if (max != null && depth(parentId) + 2 > max) return "That would make more than $max levels. Settings allows any number."
        return null
    }
}

/**
 * True when the choice in a Move sheet is a move: another place than the one the sheet opened with (0 = top level).
 * The place a list resolves to can change while the sheet is open (its parent arrives by sync), so the choice is
 * compared with what the sheet showed at opening.
 */
fun taskListMoveChosen(openedParentId: Long, chosenId: Long): Boolean = chosenId != openedParentId

/** The list in its new place (0 = the top level). Everything inside it moves with it, because only this record changes. */
fun moveTaskList(list: TaskList, targetId: Long, now: Long): TaskList = list.copy(
    parentId = targetId.takeIf { it > 0L },
    updatedAt = maxOf(now, if (list.updatedAt == Long.MAX_VALUE) list.updatedAt else list.updatedAt + 1L)
)

fun taskListMovedMessage(name: String, intoPath: String?, inside: Int): String =
    (if (intoPath.isNullOrEmpty()) "Moved the list $name to the top level." else "Moved the list $name into $intoPath.") +
        (if (inside > 0) " Everything inside it moved with it." else "")

/** "2 lists inside · 7 tasks in all" for a list that holds lists; empty for one that does not. */
fun taskListInsideSummary(lists: Int, tasksInAll: Int): String = if (lists <= 0) "" else
    "${if (lists == 1) "1 list" else "$lists lists"} inside · ${if (tasksInAll == 1) "1 task" else "$tasksInAll tasks"} in all"

/**
 * The phone's rule for deleting a list that holds lists: the list is removed, and the lists directly inside it move
 * up one level with everything in them. (The phone has no Bin for lists; its tasks stay in Un-grouped, as before.)
 * Returns the changed records: the deleted list first, then the lists that moved up.
 */
fun deleteTaskListKeepingInside(list: TaskList, lists: List<TaskList>, now: Long): List<TaskList> {
    val tree = TaskListTree.of(lists)
    val up = tree.parentOf(list.id)?.id ?: 0L
    val stamp = maxOf(now, if (list.updatedAt == Long.MAX_VALUE) list.updatedAt else list.updatedAt + 1L)
    return listOf(list.copy(deletedAt = stamp, updatedAt = stamp)) + tree.children(list.id).map { moveTaskList(it, up, now) }
}
