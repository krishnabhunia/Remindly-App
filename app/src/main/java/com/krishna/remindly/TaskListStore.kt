package com.krishna.remindly

import android.content.Context

/** Writes use the existing settings/item flows, dirty flag and per-record sync timestamps. */
object TaskListStore {
    fun all(): List<TaskList> = SettingsStore.s.value.taskLists
    fun live(): List<TaskList> = liveTaskLists(all())
    fun get(id: Long?): TaskList? = id?.let { key -> live().firstOrNull { it.id == key } }
    fun itemsOf(listId: Long): List<Item> = tasksInList(ItemStore.items.value, listId, all())

    private fun writeLists(transform: (List<TaskList>) -> List<TaskList>) {
        SettingsStore.update { settings -> mirrorTaskListsIntoSettings(settings.copy(taskLists = transform(settings.taskLists))) }
    }

    private fun nextStamp(list: TaskList): Long = maxOf(System.currentTimeMillis(), list.updatedAt).let {
        if (it == Long.MAX_VALUE) it else it + 1L
    }

    /**
     * 2.43: Today's Pending gets its record the first time a task is put there (same id on the phone and the PC).
     * Until then the Tasks page shows it without a record, so opening the app writes nothing to the settings.
     */
    fun ensurePending(context: Context) {
        runCatching {
            if (pendingTaskList(all()) == null) SettingsStore.update { ensurePendingTaskList(it, System.currentTimeMillis()) }
        }.onFailure { Logger.e(context, "TASK_LISTS", it, "creating Today's Pending failed") }
    }

    /**
     * 2.43: Copy to / Remove from Today's Pending. Only the reference changes; the task stays in its own list
     * (or in Un-grouped), and it is the same task in both places.
     */
    fun setPending(context: Context, item: Item, on: Boolean): Boolean = runCatching {
        val current = ItemStore.get(item.id) ?: return@runCatching false
        if (current.tab != Tab.TASKS || current.deletedAt != null) return@runCatching false
        if (taskInPending(current, all()) == on) return@runCatching true
        if (on) ensurePending(context)
        Engine.addOrUpdate(context, if (on) addTaskToPending(current, all(), System.currentTimeMillis()) else removeTaskFromPending(current, all()))
        true
    }.onFailure { Logger.e(context, "TASK_LISTS", it, "changing the Today's Pending reference failed") }.getOrDefault(false)

    fun reconcile(context: Context) {
        runCatching {
            val settings = SettingsStore.s.value
            val seed = seedTaskLists(ItemStore.items.value, settings.taskLists, settings.tasksGroups,
                settings.groupIcons, System.currentTimeMillis())
            if (seed.items.isNotEmpty()) {
                val changed = seed.items.associateBy { it.id }
                ItemStore.replaceAll(ItemStore.items.value.map { changed[it.id] ?: it })
            }
            val mirrored = mirrorTaskListsIntoSettings(settings.copy(taskLists = seed.lists))
            if (mirrored != settings) SettingsStore.update { current ->
                mirrorTaskListsIntoSettings(current.copy(taskLists = seed.lists))
            }
        }.onFailure { Logger.e(context, "TASK_LISTS", it, "task list reconcile failed") }
        applyDueResets(context)
        PendingAlarmEngine.schedule(context)   // 2.45: on app open and after each settings sync
    }

    /**
     * 2.32 — applies every Recursive list reset that is due, then arms one alarm for the next reset. Runs on app
     * open, after each sync and at the alarm. The records keep the stamps the rule gives them (from the cycle
     * boundary), so the phone and the PC arrive at the same result.
     */
    fun applyDueResets(context: Context) {
        runCatching {
            val now = System.currentTimeMillis()
            val lists = all()
            val items = ItemStore.items.value
            val changedItems = LinkedHashMap<Long, Item>()
            val boundaryOf = HashMap<Long, Long>()
            val changedLists = mutableListOf<TaskList>()
            // Today's Pending shows references: a cycle it was given before 2.43 never resets tasks of other lists.
            liveTaskLists(lists).filter { isRecursiveList(it) && !isPendingTaskList(it, lists) }.forEach { list ->
                val reset = taskListResetDue(list, tasksInList(items, list.id, lists), now) ?: return@forEach
                reset.items.forEach { changedItems[it.id] = it; boundaryOf[it.id] = reset.list.lastResetAt ?: now }
                if (reset.list != list) changedLists += reset.list
            }
            if (changedLists.isNotEmpty() || changedItems.isNotEmpty()) {
                val before = items.associateBy { it.id }
                if (changedItems.isNotEmpty()) ItemStore.replaceAll(ItemStore.items.value.map { changedItems[it.id] ?: it })
                if (changedLists.isNotEmpty()) writeLists { mergeTaskLists(it, changedLists) }
                changedItems.values.forEach { item ->
                    AlarmScheduler.cancelForItem(context, item.id)
                    AlarmScheduler.scheduleForItem(context, item)
                    // A reminder the reset has just made due (a task due at the reset time itself) is in the past
                    // for the scheduler, which arms nothing for it; it is rung through the normal due alarm.
                    val old = before[item.id]
                    if (old != null && rungByReset(old, item, boundaryOf[item.id] ?: now, now))
                        AlarmScheduler.scheduleAt(context, now + 2_000, AlarmScheduler.TYPE_DUE, item.id)
                }
                if (changedItems.isNotEmpty()) refreshWidgets(context)
            }
            live().filter { isRecursiveList(it) && !isPendingTaskList(it, all()) }.mapNotNull { taskListNextBoundary(it, now) }.minOrNull()
                ?.let { AlarmScheduler.scheduleAt(context, it + 1_000, AlarmScheduler.TYPE_LIST_RESET, 781L) }
        }.onFailure { Logger.e(context, "TASK_LISTS", it, "recursive list reset failed") }
    }

    /** The launcher widgets cache their rows; a reset changes tasks behind their back, like the midnight roll. */
    private fun refreshWidgets(context: Context) {
        runCatching { RemindlyWidget.refresh(context); TodayWidget.refresh(context) }
    }

    /** Reset now: every Done task of a Recursive list goes back to Active, with Undo. Returns how many changed. */
    fun resetNow(context: Context, list: TaskList): Int = runCatching {
        val current = get(list.id)?.takeIf { isRecursiveList(it) } ?: return@runCatching 0
        val before = itemsOf(current.id).filter { it.done }
        val changed = taskListResetNow(before, System.currentTimeMillis())
        if (changed.isEmpty()) return@runCatching 0
        ItemStore.upsertAll(changed)
        // A time that already passed today arms nothing (scheduleAt skips the past), so it does not ring again.
        changed.forEach { AlarmScheduler.cancelForItem(context, it.id); AlarmScheduler.scheduleForItem(context, it) }
        val stamps = changed.mapNotNull { ItemStore.get(it.id) }.associate { it.id to it.updatedAt }
        Ack.show("${changed.size} task${if (changed.size == 1) "" else "s"} back to Active") {
            // Only tasks nobody touched since the reset go back to Done.
            val undo = before.filter { old ->
                ItemStore.get(old.id)?.let { it.deletedAt == null && it.updatedAt == stamps[old.id] } == true
            }
            ItemStore.upsertAll(undo)
            undo.forEach { AlarmScheduler.cancelForItem(context, it.id) }
            refreshWidgets(context)
        }
        refreshWidgets(context)
        changed.size
    }.onFailure { Logger.e(context, "TASK_LISTS", it, "reset now failed") }.getOrDefault(0)

    /** [shape] sets the 2.32 fields (type, cycle, colour) on the list before it is written. */
    fun create(
        context: Context, name: String, icon: String?, pinned: Boolean = false, shape: (TaskList) -> TaskList = { it },
        parentId: Long? = null
    ): TaskList? = runCatching {
        if (!validTaskListName(name) || taskListNamed(all(), name) != null) return@runCatching null
        // 2.44: a new list may be made inside another list.
        val inside = parentId?.takeIf { it > 0L }
        if (inside != null && TaskListTree.of(all()).newInsideProblem(inside, SettingsStore.s.value.listLevels) != null) return@runCatching null
        val now = System.currentTimeMillis()
        val list = shape(TaskList(Ids.next(), name.trim(), icon?.trim()?.takeIf { it.isNotBlank() }, pinned, now, now)).copy(parentId = inside)
        writeLists { it + list }
        applyDueResets(context)
        list
    }.onFailure { Logger.e(context, "TASK_LISTS", it, "create task list failed") }.getOrNull()

    fun edit(
        context: Context, list: TaskList, name: String, icon: String?, pinned: Boolean = list.pinned,
        shape: (TaskList) -> TaskList = { it }
    ): Boolean = runCatching {
        val current = get(list.id) ?: return@runCatching false
        // Today's Pending keeps its name and shows references: its "tasks" live in other lists and must not be re-stamped.
        if (isPendingTaskList(current, all())) return@runCatching false
        if (!validTaskListName(name) || taskListNamed(all().filter { it.id != list.id }, name) != null) return@runCatching false
        val tasks = itemsOf(list.id)
        val edited = shape(current.copy(name = name.trim(), icon = icon?.trim()?.takeIf { it.isNotBlank() },
            pinned = pinned, updatedAt = nextStamp(current)))
        writeLists { lists -> lists.map { if (it.id == edited.id) edited else it } }
        // 2.32: in a Recursive list the list is the repeat, so tasks that repeat on their own have it switched off.
        val becameRecursive = isRecursiveList(edited) && !isRecursiveList(current)
        val changed = tasks.mapNotNull { task ->
            val next = task.copy(group = edited.name, listId = edited.id,
                repeatMode = if (becameRecursive) "OFF" else task.repeatMode)
            next.takeIf { it != task }
        }
        if (changed.isNotEmpty()) ItemStore.upsertAll(changed)
        applyDueResets(context)
        true
    }.onFailure { Logger.e(context, "TASK_LISTS", it, "edit task list failed") }.getOrDefault(false)

    fun togglePin(context: Context, list: TaskList): Boolean = runCatching {
        val current = get(list.id) ?: return@runCatching false
        writeLists { lists -> lists.map {
            if (it.id == current.id) it.copy(pinned = !current.pinned, updatedAt = nextStamp(current)) else it
        } }
        true
    }.onFailure { Logger.e(context, "TASK_LISTS", it, "pin task list failed") }.getOrDefault(false)

    fun moveItem(context: Context, item: Item, list: TaskList?): Boolean = runCatching {
        if (item.tab != Tab.TASKS) return@runCatching false
        val target = list?.let { get(it.id) ?: return@runCatching false }
        if (target == null && ItemStore.get(item.id) == null) return@runCatching false
        // 2.43: the reference in Today's Pending moves with the task; Today's Pending itself is never the target.
        Engine.addOrUpdate(context, moveTaskTo(item, target, all()))
        true
    }.onFailure { Logger.e(context, "TASK_LISTS", it, "move task between lists failed") }.getOrDefault(false)

    /**
     * 2.44: the list goes into another list, or to the top level ([targetId] 0). Only its own record changes, so the
     * lists and tasks inside it move with it. Returns the reason when it cannot go there, or null when it moved.
     */
    fun moveList(context: Context, list: TaskList, targetId: Long): String? = runCatching {
        val current = get(list.id) ?: return@runCatching "This list is no longer available."
        val tree = TaskListTree.of(all())
        if ((tree.parentOf(current.id)?.id ?: 0L) == targetId) return@runCatching null
        tree.moveProblem(current.id, targetId, SettingsStore.s.value.listLevels)?.let { return@runCatching it }
        val moved = moveTaskList(current, targetId, System.currentTimeMillis())
        writeLists { lists -> lists.map { if (it.id == moved.id) moved else it } }
        null
    }.onFailure { Logger.e(context, "TASK_LISTS", it, "move task list failed") }.getOrDefault("The list could not be moved.")

    /**
     * The list is tombstoned; its tasks keep all reminder/completion fields in Un-grouped. Today's Pending cannot be
     * deleted. 2.44: the lists directly inside it move up one level and keep everything in them.
     */
    fun delete(context: Context, list: TaskList): Boolean = runCatching {
        val current = get(list.id) ?: return@runCatching false
        if (isPendingTaskList(current, all())) return@runCatching false
        val tasks = itemsOf(current.id)
        val changed = deleteTaskListKeepingInside(current, all(), System.currentTimeMillis()).associateBy { it.id }
        writeLists { lists -> lists.map { changed[it.id] ?: it } }
        ItemStore.upsertAll(tasks.map { it.copy(listId = null, group = null) })
        true
    }.onFailure { Logger.e(context, "TASK_LISTS", it, "delete task list failed") }.getOrDefault(false)
}
