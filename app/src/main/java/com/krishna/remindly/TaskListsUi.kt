package com.krishna.remindly

import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.combinedClickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.ArrowDropDown
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.CheckCircle
import androidx.compose.material.icons.filled.CreateNewFolder
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material.icons.filled.Edit
import androidx.compose.material.icons.filled.DriveFileMove
import androidx.compose.material.icons.filled.FolderOpen
import androidx.compose.material.icons.filled.KeyboardArrowDown
import androidx.compose.material.icons.filled.KeyboardArrowRight
import androidx.compose.material.icons.filled.MoreVert
import androidx.compose.material.icons.filled.PushPin
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.Search
import androidx.compose.material.icons.filled.Settings
import androidx.compose.material.icons.filled.Share
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Checkbox
import androidx.compose.material3.CheckboxDefaults
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.RadioButton
import androidx.compose.material3.RadioButtonDefaults
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TextField
import androidx.compose.material3.TextFieldDefaults
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.shadow
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.KeyboardCapitalization
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp

private val TASK_LIST_ICONS = listOf("📋", "💼", "🏡", "🎯", "🧳", "🗓️")

/** The Tasks home creates lists; its composer never adds a task outside a list. */
@OptIn(ExperimentalFoundationApi::class)
@Composable
fun TaskListsScreen(onOpenList: (Long) -> Unit, onOpenGear: () -> Unit) {
    val pal = palFor(Tab.TASKS)
    val settings by SettingsStore.s.collectAsState()
    val allItems by ItemStore.items.collectAsState()
    val shareReceived by ShareStore.received.collectAsState()
    val shareBlocked by ShareStore.blocked.collectAsState()
    val sharePayload by ShareInbox.pending.collectAsState()
    val pendingTask = sharePayload?.takeIf { it.tab == Tab.TASKS }
    val shareOk = shareEnabledFor(Tab.TASKS, settings)
    val sharePendingCount = if (shareOk) pendingReceived(shareReceived, shareBlocked).count { it.tab == "TASKS" } else 0
    var showSharedHub by remember { mutableStateOf(false) }
    val lists = settings.taskLists
    val taskItems = remember(allItems) { allItems.filter { it.tab == Tab.TASKS && it.deletedAt == null } }
    // 2.42: Today's Pending (references) and Un-grouped (no list) are always here, above the lists.
    val pendingId = remember(lists) { pendingTaskListIdIn(lists) }
    val stats = remember(taskItems, lists) {
        liveTaskLists(lists).associate { list -> list.id to taskListStats(tasksInList(taskItems, list.id, lists), list.updatedAt) }
    }
    val pendingActive = remember(taskItems, lists, settings.pendingDoneLeaves) {
        tasksInList(taskItems, pendingId, lists, System.currentTimeMillis(), settings.pendingDoneLeaves).count { !it.done }
    }
    val ordered = sortedTaskLists(lists, settings.taskListSort) { stats[it.id]?.lastActivity ?: 0L }.filter { it.id != pendingId }
    // 2.43 (round 8 part 2): the lists are a tree. The top level is shown; the arrow on a list shows the lists
    // inside it. The sort orders the lists of each level. A search shows every match with the lists it is inside.
    val tree = remember(lists) { TaskListTree.of(lists) }
    val openBranches by TaskListBranches.open
    val rank = remember(ordered) { ordered.withIndex().associate { it.value.id to it.index } }
    val treeRows = remember(tree, openBranches, rank) {
        tree.rows(openBranches) { level -> level.sortedBy { rank[it.id] ?: Int.MAX_VALUE } }
    }
    val unsorted = remember(taskItems, lists) { tasksInList(taskItems, UNSORTED_LIST_ID, lists) }
    var newName by remember { mutableStateOf("") }
    var editorOpen by remember { mutableStateOf(false) }
    var editorPrefill by remember { mutableStateOf("") }
    var menuFor by remember { mutableStateOf<TaskList?>(null) }
    var searchOpen by remember { mutableStateOf(false) }
    var query by remember { mutableStateOf("") }
    var sortOpen by remember { mutableStateOf(false) }
    val visible = if (query.isBlank()) treeRows
        else ordered.filter { it.name.contains(query.trim(), ignoreCase = true) }.map { TaskListRow(it, 0, null) }
    val showUnsorted = UNGROUPED_LIST_NAME.contains(query.trim(), ignoreCase = true)
    val showPending = PENDING_LIST_NAME.contains(query.trim(), ignoreCase = true)

    fun openEditor() {
        editorPrefill = newName.trim()
        editorOpen = true
    }
    fun tasksInAll(id: Long): Int = (listOf(id) + tree.descendants(id).map { it.id }).sumOf { stats[it]?.let { st -> st.active + st.done } ?: 0 }

    Box(Modifier.fillMaxSize()) {
        Column(Modifier.fillMaxSize()) {
            GradientHeader(
                title = "Tasks",
                subtitle = "${ordered.size} list${if (ordered.size == 1) "" else "s"} · ${taskItems.count { !it.done }} active",
                pal = pal,
                leading = { ModeDrawerButton() },
                trailing = {
                    if (shareOk) SharedHubButton(sharePendingCount, tint = Color.White) { showSharedHub = true }
                    IconButton(onClick = { searchOpen = !searchOpen; query = "" }) {
                        Icon(if (searchOpen) Icons.Filled.Close else Icons.Filled.Search,
                            if (searchOpen) "Close search" else "Search lists", tint = Color.White)
                    }
                    IconButton(onClick = onOpenGear) { Icon(Icons.Filled.Settings, "Task settings", tint = Color.White) }
                }
            )
            DegradeBanner(Tab.TASKS, onOpenGear)
            pendingTask?.let { pending ->
                Row(
                    Modifier.fillMaxWidth().padding(horizontal = 12.dp, vertical = 8.dp)
                        .clip(RoundedCornerShape(12.dp)).background(pal.chipBg).padding(start = 12.dp, end = 4.dp, top = 6.dp, bottom = 6.dp),
                    verticalAlignment = Alignment.CenterVertically
                ) {
                    Column(Modifier.weight(1f)) {
                        Text("Choose a list for the shared task", color = pal.onChip,
                            style = MaterialTheme.typography.labelLarge, fontWeight = FontWeight.Bold)
                        Text(pending.title, color = InkSubtle, style = MaterialTheme.typography.bodySmall,
                            maxLines = 1, overflow = TextOverflow.Ellipsis)
                    }
                    TextButton(onClick = {
                        if (ShareInbox.pending.value == pending) ShareInbox.pending.value = null
                    }) { Text("Dismiss", color = pal.onChip) }
                }
            }
            if (searchOpen) OutlinedTextField(
                value = query, onValueChange = { query = it }, singleLine = true,
                placeholder = { Text("Search lists…") },
                leadingIcon = { Icon(Icons.Filled.Search, null, tint = pal.accent) },
                modifier = Modifier.fillMaxWidth().padding(start = 12.dp, end = 12.dp, top = 10.dp)
            )
            Row(
                Modifier.fillMaxWidth().padding(start = 14.dp, end = 12.dp, top = 8.dp),
                verticalAlignment = Alignment.CenterVertically
            ) {
                Text("Lists sorted by", color = InkSubtle, style = MaterialTheme.typography.labelLarge, modifier = Modifier.weight(1f))
                Box {
                    TextButton(onClick = { sortOpen = true }) {
                        Text(if (settings.taskListSort == "AZ") "A–Z" else "Recent", color = pal.accent)
                        Icon(Icons.Filled.ArrowDropDown, "Sort lists", tint = pal.accent)
                    }
                    DropdownMenu(expanded = sortOpen, onDismissRequest = { sortOpen = false }) {
                        listOf("RECENT" to "Recent", "AZ" to "A–Z").forEach { (value, label) ->
                            DropdownMenuItem(text = { Text(label) }, onClick = {
                                SettingsStore.update { it.copy(taskListSort = value) }
                                sortOpen = false
                            })
                        }
                    }
                }
            }
            LazyColumn(
                modifier = Modifier.weight(1f),
                contentPadding = PaddingValues(start = 12.dp, end = 12.dp, top = 4.dp, bottom = 96.dp),
                verticalArrangement = Arrangement.spacedBy(10.dp)
            ) {
                if (showPending || showUnsorted) item(key = "standing-heading") {
                    Text("Always here", color = InkSubtle, style = MaterialTheme.typography.labelLarge, modifier = Modifier.padding(start = 2.dp))
                }
                if (showPending) item(key = "pending") {
                    // 2.45: the card says what the alarm does ("Alarm every 30 min", "Alarm is off").
                    TaskStandingCard("📌", PENDING_LIST_NAME,
                        "Default list · references to tasks in your lists\n🔔 " + pendingAlarmHead(healPendingAlarm(settings.pendingAlarm), System.currentTimeMillis()),
                        pendingActive, pal) { onOpenList(pendingId) }
                }
                if (showUnsorted) item(key = "unsorted") {
                    TaskStandingCard("🗂", UNGROUPED_LIST_NAME,
                        "${unsorted.size} task${if (unsorted.size == 1) "" else "s"} added without a list", unsorted.count { !it.done }, pal
                    ) { onOpenList(UNSORTED_LIST_ID) }
                }
                if (ordered.isEmpty() && query.isBlank()) item(key = "first-list") {
                    TaskListsEmpty(pal, ::openEditor)
                }
                if (visible.isNotEmpty()) item(key = "lists-heading") {
                    Text("Lists", color = InkSubtle, style = MaterialTheme.typography.labelLarge, modifier = Modifier.padding(start = 2.dp, top = 6.dp))
                }
                items(visible, key = { it.list.id }) { row ->
                    val list = row.list
                    val st = stats[list.id] ?: taskListStats(emptyList(), list.updatedAt)
                    val inside = tree.descendants(list.id).size
                    TaskListCard(list, st, pal, onOpen = { onOpenList(list.id) }, onMenu = { menuFor = list },
                        modifier = Modifier.animateItemPlacement(),
                        depth = row.depth, open = row.open, onToggle = { TaskListBranches.toggle(list.id) },
                        insideLine = taskListInsideSummary(inside, if (inside > 0) tasksInAll(list.id) else 0),
                        pathLine = if (query.isBlank()) "" else tree.insideText(list.id))
                }
                if (query.isNotBlank() && visible.isEmpty() && !showUnsorted && !showPending) item(key = "no-matches") {
                    Text("No matching lists", color = InkSubtle, style = MaterialTheme.typography.bodyMedium,
                        modifier = Modifier.fillMaxWidth().padding(vertical = 24.dp), textAlign = TextAlign.Center)
                }
            }
        }
        Row(
            Modifier.align(Alignment.BottomCenter).fillMaxWidth().padding(horizontal = 12.dp, vertical = 8.dp),
            verticalAlignment = Alignment.CenterVertically
        ) {
            Surface(Modifier.weight(1f), shape = RoundedCornerShape(50), color = SurfaceCard, shadowElevation = 10.dp) {
                TextField(
                    value = newName, onValueChange = { newName = it.take(60) },
                    placeholder = { Text("New list…", color = GreyIcon) }, singleLine = true,
                    colors = TextFieldDefaults.colors(
                        focusedContainerColor = Color.Transparent, unfocusedContainerColor = Color.Transparent,
                        focusedIndicatorColor = Color.Transparent, unfocusedIndicatorColor = Color.Transparent,
                        focusedTextColor = InkPrimary, unfocusedTextColor = InkPrimary, cursorColor = pal.accent
                    ),
                    keyboardOptions = KeyboardOptions(imeAction = ImeAction.Done, capitalization = KeyboardCapitalization.Words),
                    keyboardActions = KeyboardActions(onDone = { openEditor() }),
                    modifier = Modifier.fillMaxWidth().padding(start = 6.dp)
                )
            }
            Spacer(Modifier.width(8.dp))
            Box(
                Modifier.size(56.dp).shadow(8.dp, CircleShape).clip(CircleShape).background(pal.accent)
                    .clickable { openEditor() }, contentAlignment = Alignment.Center
            ) { Icon(Icons.Filled.Add, "Create list", tint = Color.White) }
        }
    }
    if (editorOpen) TaskListEditorSheet(null, editorPrefill, pal, onDismiss = { editorOpen = false }) { saved ->
        if (saved != null) {
            editorOpen = false
            newName = ""
            onOpenList(saved.id)
        }
    }
    menuFor?.let { list -> TaskListOptionsSheet(list, onDismiss = { menuFor = null }, onOpenList = onOpenList) }
    if (showSharedHub && shareOk) SharedHubSheet(Tab.TASKS, pal) { showSharedHub = false }
}

@OptIn(ExperimentalFoundationApi::class)
@Composable
private fun TaskListCard(
    list: TaskList, stats: TaskListStats, pal: TabPalette, onOpen: () -> Unit, onMenu: () -> Unit,
    modifier: Modifier = Modifier,
    // 2.43: where the list stands in the tree, and what it holds.
    depth: Int = 0, open: Boolean? = null, onToggle: () -> Unit = {}, insideLine: String = "", pathLine: String = ""
) {
    val total = stats.active + stats.done
    Row(
        modifier.fillMaxWidth().padding(start = (depth.coerceAtMost(6) * 16).dp)
            .clip(RoundedCornerShape(14.dp)).background(SurfaceCard)
            .combinedClickable(onClick = onOpen, onLongClick = onMenu).padding(12.dp),
        verticalAlignment = Alignment.Top
    ) {
        if (open != null) IconButton(onClick = onToggle, modifier = Modifier.size(42.dp)) {
            Icon(if (open) Icons.Filled.KeyboardArrowDown else Icons.Filled.KeyboardArrowRight,
                if (open) "Hide the lists inside ${list.name}" else "Show the lists inside ${list.name}", tint = pal.accent)
        }
        Box(Modifier.size(42.dp).clip(RoundedCornerShape(12.dp)).background(pal.chipBg), contentAlignment = Alignment.Center) {
            Text(list.icon ?: "📋", style = MaterialTheme.typography.titleLarge)
        }
        Spacer(Modifier.width(10.dp))
        Column(Modifier.weight(1f)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text(list.name, style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.Bold,
                    color = taskListNameColor(list) ?: InkPrimary, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f, fill = false))
                if (list.pinned) {
                    Spacer(Modifier.width(4.dp))
                    Icon(Icons.Filled.PushPin, "Pinned", tint = pal.accent, modifier = Modifier.size(14.dp))
                }
            }
            Text("${stats.active} active · ${stats.done} done", style = MaterialTheme.typography.bodySmall, color = InkSubtle)
            if (pathLine.isNotEmpty()) Text("in $pathLine", style = MaterialTheme.typography.bodySmall, color = InkSubtle,
                maxLines = 1, overflow = TextOverflow.Ellipsis)
            if (insideLine.isNotEmpty()) Text("📁 $insideLine", style = MaterialTheme.typography.bodySmall, color = pal.onChip,
                maxLines = 1, overflow = TextOverflow.Ellipsis)
            if (isRecursiveList(list)) Text("↻ Recursive · ${taskListCycleLabel(list)}",
                style = MaterialTheme.typography.bodySmall, color = pal.accent, maxLines = 1, overflow = TextOverflow.Ellipsis)
            if (total > 0) {
                Spacer(Modifier.height(8.dp))
                LinearProgressIndicator(
                    progress = { stats.done.toFloat() / total }, color = pal.accent, trackColor = pal.chipBg,
                    modifier = Modifier.fillMaxWidth().height(5.dp).clip(RoundedCornerShape(3.dp))
                )
            }
        }
        Spacer(Modifier.width(6.dp))
        Column(horizontalAlignment = Alignment.CenterHorizontally) {
            Box(
                Modifier.clip(RoundedCornerShape(50)).background(if (stats.active > 0) pal.accent else pal.chipBg)
                    .padding(horizontal = 9.dp, vertical = 3.dp)
            ) {
                Text("${stats.active}", color = if (stats.active > 0) Color.White else pal.onChip,
                    style = MaterialTheme.typography.labelMedium, fontWeight = FontWeight.Bold)
            }
            IconButton(onClick = onMenu, modifier = Modifier.size(40.dp)) {
                Icon(Icons.Filled.MoreVert, "Options for ${list.name}", tint = GreyIcon)
            }
        }
    }
}

/** 2.43: the branches that are open on the Tasks page. Kept while the app runs, so Back from a list finds them as left. */
object TaskListBranches {
    val open = mutableStateOf(setOf<Long>())
    fun toggle(id: Long) { open.value = if (id in open.value) open.value - id else open.value + id }
    fun show(id: Long) { if (id > 0L) open.value = open.value + id }
}

/** 2.42: true while the open Tasks page is Today's Pending, so a task card knows which chips to show. */
object PendingView {
    val open = mutableStateOf(false)
}

/** 2.42: the card of a standing list — Today's Pending or Un-grouped. It has no menu: neither can be renamed or deleted. */
@Composable
private fun TaskStandingCard(icon: String, name: String, caption: String, active: Int, pal: TabPalette, onOpen: () -> Unit) {
    Row(
        Modifier.fillMaxWidth().clip(RoundedCornerShape(14.dp)).border(1.dp, InkFaint, RoundedCornerShape(14.dp))
            .clickable(onClick = onOpen).padding(12.dp), verticalAlignment = Alignment.CenterVertically
    ) {
        Box(Modifier.size(42.dp).clip(RoundedCornerShape(12.dp)).background(SurfaceCard), contentAlignment = Alignment.Center) {
            Text(icon, style = MaterialTheme.typography.titleLarge)
        }
        Spacer(Modifier.width(10.dp))
        Column(Modifier.weight(1f)) {
            Text(name, style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.Bold, color = InkPrimary)
            Text(caption, style = MaterialTheme.typography.bodySmall, color = InkSubtle)
        }
        Text("$active", color = pal.onChip, fontWeight = FontWeight.Bold, style = MaterialTheme.typography.labelMedium,
            modifier = Modifier.clip(RoundedCornerShape(50)).background(pal.chipBg).padding(horizontal = 9.dp, vertical = 3.dp))
    }
}

@Composable
private fun TaskListsEmpty(pal: TabPalette, onCreate: () -> Unit) {
    Column(
        Modifier.fillMaxWidth().padding(horizontal = 24.dp, vertical = 42.dp),
        horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(12.dp)
    ) {
        Box(Modifier.size(76.dp).clip(RoundedCornerShape(22.dp)).background(pal.chipBg), contentAlignment = Alignment.Center) {
            Icon(Icons.Filled.CreateNewFolder, null, tint = pal.accent, modifier = Modifier.size(36.dp))
        }
        Text("Create your first list", style = MaterialTheme.typography.titleLarge, color = InkPrimary,
            fontWeight = FontWeight.Bold, textAlign = TextAlign.Center)
        Text("Give your tasks a home, then add tasks inside it.", style = MaterialTheme.typography.bodyMedium,
            color = InkSubtle, textAlign = TextAlign.Center)
        Button(onClick = onCreate, colors = ButtonDefaults.buttonColors(containerColor = pal.accent)) {
            Text("Create first list", color = Color.White, fontWeight = FontWeight.Bold)
        }
    }
}

/** The colour chosen for a list's name (2.32), or null for the theme's ink. */
fun taskListNameColor(list: TaskList?): Color? =
    cleanListColor(list?.color)?.let { hex -> runCatching { Color(android.graphics.Color.parseColor(hex)) }.getOrNull() }

/** Shared with the list detail page's rename action. */
@OptIn(ExperimentalMaterial3Api::class, ExperimentalLayoutApi::class)
@Composable
fun TaskListEditorSheet(
    list: TaskList?, prefillName: String, pal: TabPalette,
    createLabel: String = "Create & add tasks",
    // 2.43: the list a new list is made inside; null = the top level. An existing list is moved with Move list.
    parentId: Long? = null,
    onDismiss: () -> Unit, onSaved: (TaskList?) -> Unit
) {
    val context = LocalContext.current
    val settings by SettingsStore.s.collectAsState()
    val insidePath = remember(settings.taskLists, list?.id, parentId) {
        val tree = TaskListTree.of(settings.taskLists)
        if (list == null) parentId?.let { tree.pathText(it) }.orEmpty() else tree.insideText(list.id)
    }
    var name by remember(list?.id) { mutableStateOf(list?.name ?: prefillName) }
    var icon by remember(list?.id) { mutableStateOf(list?.icon ?: "📋") }
    var pinned by remember(list?.id) { mutableStateOf(list?.pinned ?: false) }
    // 2.32 — list type, cycle and name colour.
    val wasRecursive = isRecursiveList(list)
    var recursive by remember(list?.id) { mutableStateOf(wasRecursive) }
    var color by remember(list?.id) { mutableStateOf(cleanListColor(list?.color)) }
    var mode by remember(list?.id) { mutableStateOf(list?.let { taskListCycleMode(it) } ?: "DAILY") }
    var weekDays by remember(list?.id) {
        mutableStateOf(if (list != null && taskListCycleMode(list) == "WEEKLY") (list.cycleDays ?: emptyList()).filter { it in 1..7 }.toSet() else emptySet())
    }
    var monthDays by remember(list?.id) {
        mutableStateOf(if (list != null && taskListCycleMode(list) == "MONTHLY") (list.cycleDays ?: emptyList()).filter { it in 1..31 }.joinToString(",") else "")
    }
    var everyN by remember(list?.id) { mutableStateOf((list?.let { taskListEveryN(it) } ?: 1).toString()) }
    var unit by remember(list?.id) { mutableStateOf(list?.let { taskListCycleUnit(it) } ?: "D") }
    var resetMinute by remember(list?.id) { mutableStateOf(list?.let { taskListResetMinute(it) } ?: 0) }
    val resetChoices = remember(list?.id) { (listOf(0, 240, 300, 360) + (list?.let { taskListResetMinute(it) } ?: 0)).distinct().sorted() }
    val repeatingTasks = remember(list?.id) { list?.let { l -> TaskListStore.itemsOf(l.id).count { it.repeatMode != "OFF" } } ?: 0 }
    val monthList = monthDays.split(',', ' ').filter { it.isNotBlank() }.map { it.toIntOrNull() }
    val cycleError = when {
        !recursive -> null
        mode == "WEEKLY" && weekDays.isEmpty() -> "Choose at least one day of the week."
        mode == "MONTHLY" && (monthList.isEmpty() || monthList.any { it == null || it !in 1..31 }) ->
            "Days of the month are numbers from 1 to 31, for example 1,15."
        mode == "EVERY_N" && (everyN.toIntOrNull() ?: 0) !in 1..99 -> "Every is a number from 1 to 99."
        else -> null
    }
    var saveError by remember { mutableStateOf<String?>(null) }
    val trimmed = name.trim()
    val duplicate = taskListNamed(settings.taskLists, trimmed)?.takeIf { it.id != list?.id }
    val error = when {
        trimmed.isEmpty() -> "Give your list a name."
        reservedTaskListName(trimmed) -> "Choose another name. $UNGROUPED_LIST_NAME holds tasks without a list."
        duplicate != null -> "A list with this name already exists."
        else -> saveError
    }
    fun save() {
        if (error != null || cycleError != null) return
        val days = when (mode) { "WEEKLY" -> weekDays.toList(); "MONTHLY" -> monthList.filterNotNull(); else -> emptyList() }
        val shape: (TaskList) -> TaskList = { base ->
            withTaskListType(base, recursive, mode, days, everyN.toIntOrNull() ?: 1, unit, resetMinute, System.currentTimeMillis())
                .copy(color = color)
        }
        val saved = if (list == null) TaskListStore.create(context, trimmed, icon, pinned, shape, parentId)
        else if (TaskListStore.edit(context, list, trimmed, icon, pinned, shape)) TaskListStore.get(list.id) else null
        if (saved == null) saveError = "Couldn't save this list. Check its name and try again."
        else onSaved(saved)
    }

    EditorSheet(
        title = if (list == null) "New list" else "Edit list", accent = pal.accent, onDismiss = onDismiss,
        actions = {
            // The longer create label has extra room, including on smaller phones.
            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                OutlinedButton(onClick = onDismiss, modifier = Modifier.weight(0.7f).height(50.dp),
                    contentPadding = PaddingValues(horizontal = 6.dp)) { Text("Cancel", color = InkSubtle, fontWeight = FontWeight.Bold) }
                Button(onClick = { save() }, enabled = error == null && cycleError == null,
                    colors = ButtonDefaults.buttonColors(containerColor = pal.accent),
                    contentPadding = PaddingValues(horizontal = 8.dp), modifier = Modifier.weight(1.3f).height(50.dp)) {
                    Text(if (list == null) createLabel else "Save list", color = Color.White,
                        fontWeight = FontWeight.Bold, maxLines = 1)
                }
            }
        }
    ) {
        if (insidePath.isNotEmpty()) Text(
            if (list == null) "New list inside $insidePath" else "Inside $insidePath · use Move list to change this",
            style = MaterialTheme.typography.bodySmall, color = InkSubtle, modifier = Modifier.padding(bottom = 6.dp))
        OutlinedTextField(
            value = name, onValueChange = { name = it.take(60); saveError = null }, label = { Text("List name") },
            placeholder = { Text("e.g. Weekend plans") }, singleLine = true,
            isError = error != null && name.isNotBlank(),
            supportingText = { if (error != null && name.isNotBlank()) Text(error) },
            keyboardOptions = KeyboardOptions(capitalization = KeyboardCapitalization.Words, imeAction = ImeAction.Done),
            keyboardActions = KeyboardActions(onDone = { save() }), modifier = Modifier.fillMaxWidth()
        )
        Spacer(Modifier.height(10.dp))
        Text("List icon", style = MaterialTheme.typography.labelLarge, fontWeight = FontWeight.SemiBold, color = InkSubtle)
        FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
            TASK_LIST_ICONS.forEach { choice ->
                FilterChip(selected = icon == choice, onClick = { icon = choice },
                    label = { Text(choice, style = MaterialTheme.typography.titleLarge) })
            }
        }
        Spacer(Modifier.height(6.dp))
        Text("Name colour", style = MaterialTheme.typography.labelLarge, fontWeight = FontWeight.SemiBold, color = InkSubtle)
        FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
            FilterChip(selected = color == null, onClick = { color = null }, label = { Text("Default") })
            TASK_LIST_COLORS.forEach { hex ->
                FilterChip(selected = color == hex, onClick = { color = hex },
                    label = { Text("● Aa", color = Color(android.graphics.Color.parseColor(hex)), fontWeight = FontWeight.Bold) })
            }
        }
        Spacer(Modifier.height(6.dp))
        Text("List type", style = MaterialTheme.typography.labelLarge, fontWeight = FontWeight.SemiBold, color = InkSubtle)
        FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
            FilterChip(selected = !recursive, onClick = { recursive = false }, label = { Text("Normal") })
            FilterChip(selected = recursive, onClick = { recursive = true }, label = { Text("↻ Recursive") })
        }
        Text(if (recursive) "Every task returns to Active at each reset." else "A ticked task stays in Done.",
            style = MaterialTheme.typography.bodySmall, color = InkSubtle)
        if (recursive) {
            Spacer(Modifier.height(6.dp))
            Text("Repeats", style = MaterialTheme.typography.labelLarge, fontWeight = FontWeight.SemiBold, color = InkSubtle)
            FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                listOf("DAILY" to "Every day", "WEEKLY" to "Weekly", "MONTHLY" to "Monthly", "EVERY_N" to "Every N").forEach { (code, label) ->
                    FilterChip(selected = mode == code, onClick = { mode = code }, label = { Text(label) })
                }
            }
            when (mode) {
                "WEEKLY" -> FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                    TASK_LIST_DAY_NAMES.forEachIndexed { index, name ->
                        val day = index + 1
                        FilterChip(selected = day in weekDays, onClick = { weekDays = if (day in weekDays) weekDays - day else weekDays + day },
                            label = { Text(name) })
                    }
                }
                "MONTHLY" -> OutlinedTextField(
                    value = monthDays, onValueChange = { text -> monthDays = text.filter { it.isDigit() || it == ',' || it == ' ' }.take(40) },
                    label = { Text("Day(s) of the month, e.g. 1,15") }, singleLine = true,
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number), modifier = Modifier.fillMaxWidth()
                )
                "EVERY_N" -> {
                    OutlinedTextField(
                        value = everyN, onValueChange = { text -> everyN = text.filter { it.isDigit() }.take(2) },
                        label = { Text("Every") }, singleLine = true,
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number), modifier = Modifier.width(120.dp)
                    )
                    FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                        listOf("D" to "day(s)", "W" to "week(s)", "M" to "month(s)").forEach { (code, label) ->
                            FilterChip(selected = unit == code, onClick = { unit = code }, label = { Text(label) })
                        }
                    }
                }
            }
            Spacer(Modifier.height(6.dp))
            Text("Reset time", style = MaterialTheme.typography.labelLarge, fontWeight = FontWeight.SemiBold, color = InkSubtle)
            FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                resetChoices.forEach { minute ->
                    FilterChip(selected = resetMinute == minute, onClick = { resetMinute = minute }, label = { Text(taskListTimeLabel(minute)) })
                }
            }
            if (cycleError != null) Text(cycleError, style = MaterialTheme.typography.bodySmall, color = OverdueRed)
            if (repeatingTasks > 0 && !wasRecursive) Text(
                "$repeatingTasks task${if (repeatingTasks == 1) "" else "s"} in this list repeat on their own. " +
                    "In a Recursive list the list is the repeat, so their own Repeat is switched off when you save.",
                style = MaterialTheme.typography.bodySmall, color = OverdueRed)
        }
        Row(Modifier.fillMaxWidth().clickable { pinned = !pinned }, verticalAlignment = Alignment.CenterVertically) {
            Checkbox(checked = pinned, onCheckedChange = { pinned = it }, colors = CheckboxDefaults.colors(checkedColor = pal.accent))
            Text("Pin list to top", style = MaterialTheme.typography.bodyMedium, color = InkPrimary)
        }
    }
}

/** Reusable options for home cards and the list detail header. */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun TaskListOptionsSheet(
    list: TaskList, onDismiss: () -> Unit, onOpenList: ((Long) -> Unit)? = null, onDeleted: () -> Unit = {},
    onShare: (() -> Unit)? = null, onCompleteAll: (() -> Unit)? = null
) {
    val context = LocalContext.current
    val pal = palFor(Tab.TASKS)
    val allItems by ItemStore.items.collectAsState()
    var editOpen by remember(list.id) { mutableStateOf(false) }
    var deleteOpen by remember(list.id) { mutableStateOf(false) }
    var insideOpen by remember(list.id) { mutableStateOf(false) }
    var moveOpen by remember(list.id) { mutableStateOf(false) }
    val settings by SettingsStore.s.collectAsState()
    val items = remember(allItems, list.id) { TaskListStore.itemsOf(list.id) }
    val listsInside = remember(settings.taskLists, list.id) { TaskListTree.of(settings.taskLists).children(list.id).size }
    when {
        editOpen -> TaskListEditorSheet(list, "", pal, onDismiss = onDismiss) { onDismiss() }
        deleteOpen -> TaskDeleteListSheet(list, items.size, onDismiss = onDismiss, listsInside = listsInside) {
            onDismiss()
            onDeleted()
        }
        // 2.43 (round 8 part 2): a list can hold lists.
        insideOpen -> TaskListEditorSheet(null, "", pal, createLabel = "Create list", parentId = list.id, onDismiss = onDismiss) { saved ->
            if (saved != null) {
                TaskListBranches.show(list.id)
                Feedback.toast(context, "New list made inside ${list.name}")
                onDismiss()
            }
        }
        moveOpen -> TaskMoveListSheet(list, onDismiss = onDismiss)
        else -> EditorSheet(
            title = "${list.icon ?: "📋"} ${list.name}", accent = pal.accent, onDismiss = onDismiss,
            actions = { TextButton(onClick = onDismiss, modifier = Modifier.fillMaxWidth()) { Text("Close", color = pal.accent) } }
        ) {
            Text("${items.count { !it.done }} active · ${items.count { it.done }} done",
                style = MaterialTheme.typography.bodySmall, color = InkSubtle)
            TaskListMenuAction(Icons.Filled.PushPin, if (list.pinned) "Unpin list" else "Pin to top", pal.accent) {
                TaskListStore.togglePin(context, list)
                onDismiss()
            }
            TaskListMenuAction(Icons.Filled.Edit, "Edit list — name, icon, colour, type", pal.accent) { editOpen = true }
            TaskListMenuAction(Icons.Filled.CreateNewFolder, "New list inside this list", pal.accent) {
                val problem = TaskListTree.of(TaskListStore.all()).newInsideProblem(list.id, settings.listLevels)
                if (problem == null) insideOpen = true else Feedback.toast(context, problem)
            }
            TaskListMenuAction(Icons.Filled.DriveFileMove, "Move this list into another list…", pal.accent) { moveOpen = true }
            if (isRecursiveList(list)) TaskListMenuAction(Icons.Filled.Refresh, "Reset now — all back to Active", pal.accent) {
                if (TaskListStore.resetNow(context, list) == 0) Feedback.toast(context, "Nothing to reset — every task is already Active")
                onDismiss()
            }
            if (onOpenList != null) TaskListMenuAction(Icons.Filled.FolderOpen, "Open list", pal.accent) { onDismiss(); onOpenList(list.id) }
            if (onShare != null) TaskListMenuAction(Icons.Filled.Share, "Share list", pal.accent) { onDismiss(); onShare() }
            if (onCompleteAll != null) TaskListMenuAction(Icons.Filled.CheckCircle, "Complete all", pal.accent) { onDismiss(); onCompleteAll() }
            TaskListMenuAction(Icons.Filled.Delete, "Delete list…", OverdueRed) { deleteOpen = true }
        }
    }
}

@Composable
private fun TaskListMenuAction(icon: androidx.compose.ui.graphics.vector.ImageVector, label: String, tint: Color, onClick: () -> Unit) {
    TextButton(onClick = onClick, modifier = Modifier.fillMaxWidth(), contentPadding = PaddingValues(vertical = 12.dp)) {
        Icon(icon, null, tint = tint, modifier = Modifier.size(20.dp))
        Spacer(Modifier.width(12.dp))
        Text(label, color = tint, modifier = Modifier.weight(1f), textAlign = TextAlign.Start)
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun TaskDeleteListSheet(list: TaskList, taskCount: Int, onDismiss: () -> Unit, listsInside: Int = 0, onDeleted: () -> Unit) {
    val context = LocalContext.current
    EditorSheet(
        title = "Delete list?", accent = OverdueRed, onDismiss = onDismiss,
        actions = {
            EditorActionRow(accent = OverdueRed, onCancel = onDismiss, saveLabel = "Delete list", onSave = {
                if (TaskListStore.delete(context, list)) {
                    Feedback.toast(context, if (listsInside > 0) "List deleted · Tasks kept in $UNGROUPED_LIST_NAME · the lists inside moved up one level"
                        else "List deleted · Tasks kept in $UNGROUPED_LIST_NAME")
                    onDeleted()
                }
            })
        }
    ) {
        Text("Delete “${list.name}”? Its $taskCount task${if (taskCount == 1) "" else "s"} will stay in $UNGROUPED_LIST_NAME, with their reminders and completion status.",
            style = MaterialTheme.typography.bodyMedium, color = InkSubtle)
        // 2.43: the phone has no Bin for lists, so nothing inside is deleted with it.
        if (listsInside > 0) Text(
            "The ${if (listsInside == 1) "list" else "$listsInside lists"} inside it move${if (listsInside == 1) "s" else ""} up one level and keep${if (listsInside == 1) "s" else ""} every list and task in ${if (listsInside == 1) "it" else "them"}.",
            style = MaterialTheme.typography.bodyMedium, color = InkSubtle, modifier = Modifier.padding(top = 8.dp))
    }
}

/**
 * 2.43 (round 8, screen 6): Move a list into another list, or to the top level. The lists are shown as a tree; a
 * place the list cannot go (itself, a list under it) is shown but cannot be picked, with the reason.
 */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun TaskMoveListSheet(list: TaskList, onDismiss: () -> Unit) {
    val context = LocalContext.current
    val pal = palFor(Tab.TASKS)
    val settings by SettingsStore.s.collectAsState()
    val tree = remember(settings.taskLists) { TaskListTree.of(settings.taskLists) }
    val here = tree.parentOf(list.id)?.id ?: 0L
    // The place the sheet opened with. A parent list that arrives while the sheet is open must not turn an
    // unchanged choice into a move to the top level.
    val opened = remember(list.id) { here }
    var pick by remember(list.id) { mutableStateOf(here) }
    var error by remember { mutableStateOf<String?>(null) }
    val choices = remember(tree) { listOf(Triple(0L, LIST_TOP_LEVEL_NAME, 0)) + tree.flat().map { (l, depth) -> Triple(l.id, "${l.icon ?: "📋"} ${l.name}", depth + 1) } }
    EditorSheet(
        title = "Move the list “${list.name}”", accent = pal.accent, onDismiss = onDismiss,
        actions = {
            EditorActionRow(accent = pal.accent, onCancel = onDismiss, saveLabel = "Move", onSave = {
                if (!taskListMoveChosen(opened, pick)) onDismiss()      // nothing chosen: nothing to move
                else {
                    val inside = tree.descendants(list.id).size + TaskListStore.itemsOf(list.id).size
                    val into = if (pick > 0L) tree.pathText(pick) else null
                    val problem = TaskListStore.moveList(context, list, pick)
                    if (problem != null) error = problem
                    else {
                        if (pick != here) {
                            TaskListBranches.show(pick)
                            Feedback.toast(context, taskListMovedMessage(list.name, into, inside))
                        }
                        onDismiss()
                    }
                }
            })
        }
    ) {
        Text("Choose where the list goes. The lists and tasks inside it move with it.",
            style = MaterialTheme.typography.bodySmall, color = InkSubtle)
        choices.forEach { (id, label, depth) ->
            val problem = if (id == here) null else tree.moveProblem(list.id, id, settings.listLevels)
            val enabled = problem == null
            Row(
                Modifier.fillMaxWidth().padding(start = (depth.coerceAtMost(6) * 16).dp)
                    .clickable(enabled = enabled) { pick = id; error = null },
                verticalAlignment = Alignment.CenterVertically
            ) {
                RadioButton(selected = pick == id, onClick = { pick = id; error = null }, enabled = enabled,
                    colors = RadioButtonDefaults.colors(selectedColor = pal.accent))
                Column(Modifier.weight(1f)) {
                    Text(label, style = MaterialTheme.typography.bodyMedium, color = if (enabled) InkPrimary else InkSubtle,
                        maxLines = 1, overflow = TextOverflow.Ellipsis)
                    val note = when {
                        id == here -> "It is here now"
                        problem != null && id != list.id && !tree.isUnder(id, list.id) -> "Too many levels"
                        problem != null -> "A list cannot go inside itself or a list under it"
                        else -> null
                    }
                    if (note != null) Text(note, style = MaterialTheme.typography.bodySmall, color = InkSubtle)
                }
            }
        }
        error?.let { Text(it, style = MaterialTheme.typography.bodySmall, color = OverdueRed) }
    }
}
