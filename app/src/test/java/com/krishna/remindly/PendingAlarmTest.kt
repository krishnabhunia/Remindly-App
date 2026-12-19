package com.krishna.remindly

import com.google.gson.Gson
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertSame
import org.junit.Assert.assertTrue
import org.junit.Test
import java.util.Calendar
import java.util.TimeZone

/**
 * 2.45 (round 8 part 3, approved 19 December 2026): the Today's Pending alarm. It rings at a regular gap while tasks
 * are pending, between 08:00 and 22:00, for every pending task; tasks still pending carry over and the alarm starts
 * again the next day; one setting for the phone and the PC. The same rules, with the same results, as Windows'
 * PendingAlarmTests.
 */
class PendingAlarmTest {
    private val utc = TimeZone.getTimeZone("UTC")
    private fun at(day: Int, hour: Int, minute: Int = 0): Long = Calendar.getInstance(utc).apply {
        clear(); set(2026, Calendar.DECEMBER, day, hour, minute, 0)
    }.timeInMillis
    private val now = at(19, 11, 7)
    private val dayMs = 86_400_000L
    private val default = PendingAlarm()
    private val pending = TaskList(pendingTaskListId, PENDING_LIST_NAME, createdAt = 1, updatedAt = 1)
    private val home = TaskList(77, "Home", createdAt = 1, updatedAt = 1)
    private val lists = listOf(pending, home)
    private fun task(id: Long, due: Long? = null, pendingAt: Long? = null, done: Boolean = false, inPending: Boolean = true) =
        Item(id = id, tab = Tab.TASKS, title = "Task $id", listId = home.id, group = "Home", inPending = inPending,
            pendingAt = pendingAt ?: (now - 3_600_000), createdAt = now - 5 * dayMs, updatedAt = now - 5 * dayMs,
            dueAt = due, done = done, doneAt = if (done) now - 1000 else null)

    @Test fun ringTimesAreClockTimesAlsoOnADayTheClocksChange() {
        val newYork = TimeZone.getTimeZone("America/New_York")
        fun local(month: Int, day: Int, hour: Int, minute: Int = 0) = Calendar.getInstance(newYork).apply {
            clear(); set(2027, month, day, hour, minute, 0)
        }.timeInMillis
        fun clock(ms: Long) = Calendar.getInstance(newYork).apply { timeInMillis = ms }.let { it.get(Calendar.HOUR_OF_DAY) * 60 + it.get(Calendar.MINUTE) }
        val twentyHours = default.copy(gapMin = 1200)                     // one ring a day, at 08:00
        // 14 March 2027: the clocks go forward (a 23-hour day). 7 November 2027: back (a 25-hour day).
        for ((month, day) in listOf(Calendar.MARCH to 14, Calendar.NOVEMBER to 7)) {
            val noon = local(month, day, 12)
            assertEquals(listOf(480), pendingAlarmSlots(twentyHours, noon, newYork).map(::clock))
            assertEquals(local(month, day, 8), pendingAlarmDueSlot(twentyHours, noon, 0L, newYork))
            val slots = pendingAlarmSlots(default, noon, newYork).map(::clock)
            assertEquals(480, slots.first())
            assertEquals(1320, slots.last())
            assertEquals(29, slots.size)                                  // 08:00 to 22:00 every 30 minutes
            // The evening before: the next ring is 08:00 on the changed day.
            assertEquals(local(month, day, 8), pendingAlarmNextSlot(default, local(month, day - 1, 23), newYork))
        }
    }

    @Test fun ringHoursAreSavedWhenTheFieldIsLeftNotWhileTyping() {
        // Nothing to save: no change, a time that cannot be read, or the first not before the second.
        assertNull(pendingAlarmHoursToSave("08:00", "22:00", default))
        assertNull(pendingAlarmHoursToSave("09:", "22:00", default))
        assertNull(pendingAlarmHoursToSave("", "22:00", default))
        assertNull(pendingAlarmHoursToSave("23:00", "22:00", default))
        // The finished entry is saved as typed.
        assertEquals(570 to 1320, pendingAlarmHoursToSave("09:30", "22:00", default))
        assertEquals(480 to 1260, pendingAlarmHoursToSave("08:00", "21:00", default))
        assertEquals(570 to 1260, pendingAlarmHoursToSave("09.30", "21:00", default))
    }

    @Test fun aNewTimeZoneOrClockArmsTheAlarmAgain() {
        assertTrue(clockChangeRearms("android.intent.action.TIMEZONE_CHANGED"))
        assertTrue(clockChangeRearms("android.intent.action.TIME_SET"))
        assertFalse(clockChangeRearms("android.intent.action.BOOT_COMPLETED"))
        assertFalse(clockChangeRearms(null))
        // The same clock time is another moment in another zone: 08:00 in Kolkata is 02:30 UTC.
        val kolkata = TimeZone.getTimeZone("Asia/Kolkata")
        val eveningUtc = at(19, 23)
        assertEquals(at(20, 8), pendingAlarmNextSlot(default, eveningUtc, utc))
        assertEquals(at(20, 2, 30), pendingAlarmNextSlot(default, eveningUtc, kolkata))
    }

    @Test fun aPageReadsTheClockAgainJustAfterItsNextRing() {
        // 11:07: the next ring is 11:30, so the page waits 23 minutes and one second.
        assertEquals(23 * 60_000L + 1_000L, pendingAlarmClockWait(default, now, utc))
        // At 11:30:00.500 the ring has not passed for the page yet; it waits for 12:00.
        assertEquals(at(19, 12) - at(19, 11, 30) + 1_000L, pendingAlarmClockWait(default, at(19, 11, 30), utc))
        // Never longer than an hour (the alarm off, or the next ring tomorrow); always past the ring by a second.
        assertEquals(3_600_000L, pendingAlarmClockWait(default.copy(on = false), now, utc))
        assertEquals(3_600_000L, pendingAlarmClockWait(default, at(19, 22, 30), utc))
        assertEquals(1_001L, pendingAlarmClockWait(default, at(19, 11, 30) - 1, utc))     // one millisecond before the ring
        // After the wait the text names the ring after.
        assertEquals("12:00 today", pendingAlarmNextText(default, at(19, 11, 30) + 1_000L, utc))
    }

    @Test fun aTapOnTheAlarmLandsOnTasksFirst() {
        assertEquals(PendingOpenRoute.TASKS_TAB, pendingOpenRoute(tasksTabVisible = true, shopMode = false, settingsPageOpen = false))
        assertEquals(PendingOpenRoute.FLIP_TO_TASKS, pendingOpenRoute(tasksTabVisible = true, shopMode = true, settingsPageOpen = false))
        assertEquals(PendingOpenRoute.FLIP_TO_TASKS, pendingOpenRoute(tasksTabVisible = true, shopMode = false, settingsPageOpen = true))
        assertEquals(PendingOpenRoute.NOWHERE, pendingOpenRoute(tasksTabVisible = false, shopMode = true, settingsPageOpen = true))
    }

    @Test fun theDefaultsAreTheApprovedOnes() {
        assertTrue(default.on)
        assertEquals(30, default.gapMin)
        assertEquals(480 to 1320, default.fromMin to default.toMin)
        assertEquals(PENDING_ALARM_CARRY, default.nextDay)
        assertEquals(PENDING_ALARM_ALL, default.ringFor)
        assertTrue(default.popup && default.sound)
        assertEquals(listOf(15, 30, 45, 60, 120, 180, 240, 300, 360, 480, 600, 720, 960, 1200), PENDING_ALARM_GAPS)
        assertEquals(listOf("15 min", "45 min", "1 h", "20 h"), listOf(15, 45, 60, 1200).map { pendingAlarmGapLabel(it) })
    }

    @Test fun theRingsSitOnFixedTimesFromTheStartOfTheHours() {
        val slots = pendingAlarmSlots(default, now, utc)
        assertEquals(at(19, 8), slots.first())
        assertEquals(at(19, 22), slots.last())
        assertEquals(29, slots.size)
        assertEquals(listOf(at(19, 8), at(19, 20)), pendingAlarmSlots(default.copy(gapMin = 720), now, utc))
        assertEquals(listOf(at(19, 8)), pendingAlarmSlots(default.copy(gapMin = 1200), now, utc))
    }

    @Test fun aRingIsDueOnceForTheLatestTimeInsideTheHours() {
        assertEquals(at(19, 11), pendingAlarmDueSlot(default, now, 0, utc))
        assertNull(pendingAlarmDueSlot(default, now, at(19, 11), utc))
        assertEquals(at(19, 11, 30), pendingAlarmDueSlot(default, at(19, 11, 30), at(19, 11), utc))
        assertEquals(at(19, 15), pendingAlarmDueSlot(default, at(19, 15, 20), at(19, 9), utc))      // after a long pause: the latest, once
        assertNull(pendingAlarmDueSlot(default, at(19, 7, 59), 0, utc))
        assertNull(pendingAlarmDueSlot(default, at(19, 22, 1), 0, utc))
        assertEquals(at(19, 22), pendingAlarmDueSlot(default, at(19, 22), 0, utc))
        assertNull(pendingAlarmDueSlot(default.copy(on = false), now, 0, utc))
    }

    @Test fun stopForTodayIsQuietTodayAndStartsAgainTomorrow() {
        val stopped = stopPendingAlarm(default, now, utc)
        assertEquals("2026-12-19", stopped.stoppedDay)
        assertTrue(stopped.updatedAt >= now)
        assertTrue(pendingAlarmStopped(stopped, now, utc))
        assertNull(pendingAlarmDueSlot(stopped, at(19, 15), 0, utc))
        assertEquals(at(20, 8), pendingAlarmNextSlot(stopped, now, utc))
        assertEquals(at(20, 8), pendingAlarmDueSlot(stopped, at(20, 8, 1), at(19, 11), utc))
        assertFalse(pendingAlarmStopped(stopped, at(20, 9), utc))
        val resumed = resumePendingAlarm(stopped, now + 5)
        assertNull(resumed.stoppedDay)
        assertTrue(resumed.updatedAt > stopped.updatedAt)
        assertEquals("Alarm stopped for today. It starts again tomorrow at 08:00 if tasks are still pending.", pendingAlarmStoppedMessage(default))
    }

    @Test fun theNextRingAndTheWordsOnTheStrip() {
        assertEquals(at(19, 11, 30), pendingAlarmNextSlot(default, now, utc))
        assertEquals("11:30 today", pendingAlarmNextText(default, now, utc))
        assertEquals("08:00 tomorrow, because the next ring would fall after 22:00", pendingAlarmNextText(default, at(19, 22, 5), utc))
        assertEquals("08:00 today", pendingAlarmNextText(default, at(19, 6), utc))
        assertEquals("never, the alarm is off", pendingAlarmNextText(default.copy(on = false), now, utc))
        assertEquals("08:00 tomorrow", pendingAlarmNextText(stopPendingAlarm(default, now, utc), now, utc))
        assertEquals("08:00 tomorrow, because the next ring would fall after 22:00", pendingAlarmNextText(default.copy(gapMin = 1200), now, utc))
        assertEquals("Alarm every 30 min", pendingAlarmHead(default, now, utc))
        assertEquals("Alarm every 2 h", pendingAlarmHead(default.copy(gapMin = 120), now, utc))
        assertEquals("Alarm is off", pendingAlarmHead(default.copy(on = false), now, utc))
        assertEquals("Alarm paused for today", pendingAlarmHead(stopPendingAlarm(default, now, utc), now, utc))
        assertEquals("Next ring: 11:30 today · rings between 08:00 and 22:00 while tasks are pending", pendingAlarmSub(default, now, utc))
        assertEquals("Today's Pending · 3 tasks still pending", pendingAlarmTitle(3))
        assertEquals("Today's Pending · 1 task still pending", pendingAlarmTitle(1))
        assertEquals("Next ring: 11:30 today. Tasks still pending at 22:00 stay in the list and the alarm starts again tomorrow at 08:00.",
            pendingAlarmNote(default, now, utc))
    }

    @Test fun itRingsForEveryPendingTaskAndCarriedOverTasksRingAgain() {
        val items = listOf(
            task(1), task(2, pendingAt = now - 2 * dayMs),
            task(3, done = true), task(4, inPending = false),
            task(5, due = now + 3 * dayMs),
            task(6).copy(deletedAt = now)
        )
        assertEquals(listOf(1L, 2L, 5L), pendingAlarmRinging(items, lists, default, now, zone = utc).map { it.id })
        assertEquals(listOf(1L, 5L), pendingAlarmRinging(items, lists, default.copy(nextDay = PENDING_ALARM_QUIET), now, zone = utc).map { it.id })
        val dated = listOf(task(1), task(7, due = now - dayMs), task(8, due = at(19, 23)), task(5, due = now + 3 * dayMs))
        assertEquals(listOf(7L, 8L), pendingAlarmRinging(dated, lists, default.copy(ringFor = PENDING_ALARM_DUE), now, zone = utc).map { it.id })
        assertTrue(pendingAlarmRinging(listOf(task(3, done = true)), lists, default, now, zone = utc).isEmpty())
    }

    @Test fun aBrokenCopyIsHealedToSomethingEveryRuleCanUse() {
        val healed = healPendingAlarm(PendingAlarm(gapMin = 0, fromMin = 900, toMin = 300, nextDay = "x", stoppedDay = "yesterday", updatedAt = -5))
        assertEquals(30, healed.gapMin)
        assertEquals(480 to 1320, healed.fromMin to healed.toMin)
        assertEquals(PENDING_ALARM_CARRY to PENDING_ALARM_ALL, healed.nextDay to healed.ringFor)
        assertNull(healed.stoppedDay)
        assertEquals(0L, healed.updatedAt)
        assertEquals(120, healPendingAlarm(PendingAlarm(gapMin = 100)).gapMin)
        assertEquals(1200, healPendingAlarm(PendingAlarm(gapMin = 5000)).gapMin)
        assertTrue(healPendingAlarm(null).on)
        assertEquals(480, parsePendingAlarmTime("08:00"))
        assertEquals(1320, parsePendingAlarmTime(" 22.00 "))
        assertNull(parsePendingAlarmTime("25:00"))
        assertNull(parsePendingAlarmTime("eight"))
        assertEquals("07:05", pendingAlarmTimeText(425))
    }

    @Test fun oneSettingForThePhoneAndThePcTheNewerCopyWins() {
        val mine = default.copy(gapMin = 60, updatedAt = 100)
        val theirs = default.copy(gapMin = 15, updatedAt = 200)
        assertEquals(15, newerPendingAlarm(mine, theirs).gapMin)
        assertEquals(60, newerPendingAlarm(mine, theirs.copy(updatedAt = 50)).gapMin)
        assertEquals(60, newerPendingAlarm(mine, theirs.copy(updatedAt = 100)).gapMin)
        assertEquals(60, newerPendingAlarm(mine, null).gapMin)
        assertEquals(15, newerPendingAlarm(null, theirs).gapMin)
        assertEquals(101L, changedPendingAlarm(mine.copy(gapMin = 120), mine, 90).updatedAt)
        assertEquals(500L, changedPendingAlarm(mine, mine, 500).updatedAt)
    }

    @Test fun theRecordReadsAndWritesTheSameFieldNamesAsWindows() {
        val gson = Gson()
        val json = gson.toJson(default.copy(stoppedDay = "2026-12-19", updatedAt = 5))
        listOf("\"on\":true", "\"gapMin\":30", "\"fromMin\":480", "\"toMin\":1320", "\"nextDay\":\"CARRY\"", "\"ringFor\":\"ALL\"",
            "\"popup\":true", "\"sound\":true", "\"stoppedDay\":\"2026-12-19\"", "\"updatedAt\":5").forEach { assertTrue(it, json.contains(it)) }
        // A copy that misses fields reads the defaults (on, popup and sound stay true); what Windows writes is read whole.
        val partial = gson.fromJson("{\"gapMin\":120,\"updatedAt\":9}", PendingAlarm::class.java)
        assertTrue(partial.on && partial.popup && partial.sound)
        assertEquals(120, partial.gapMin)
        assertEquals(480 to 1320, partial.fromMin to partial.toMin)
        val fromPc = gson.fromJson("{\"on\":false,\"gapMin\":45,\"fromMin\":540,\"toMin\":1260,\"nextDay\":\"QUIET\",\"ringFor\":\"DUE\",\"popup\":false,\"sound\":false,\"stoppedDay\":null,\"updatedAt\":77}", PendingAlarm::class.java)
        assertEquals(PendingAlarm(false, 45, 540, 1260, PENDING_ALARM_QUIET, PENDING_ALARM_DUE, false, false, null, 77), healPendingAlarm(fromPc))
        // The settings document carries it under "pendingAlarm"; a document from before 2.45 has none.
        assertTrue(gson.toJson(AppSettings(pendingAlarm = default)).contains("\"pendingAlarm\""))
        assertNull(gson.fromJson("{}", AppSettings::class.java).pendingAlarm)
    }

    @Test fun discardingASettingsPagePutsTheAlarmBackAsANewerChange() {
        val before = default.copy(gapMin = 30, updatedAt = 100)
        val edited = default.copy(gapMin = 120, updatedAt = 200)
        val back = discardedPendingAlarm(before, edited, 300)!!
        assertEquals(30, back.gapMin)
        assertEquals(300L, back.updatedAt)                           // newer than the copy the PC may already have
        assertSame(edited, discardedPendingAlarm(edited.copy(updatedAt = 1), edited, 300))   // unchanged by the page: left as it is
        assertNull(discardedPendingAlarm(null, null, 300))           // never changed: still no record
        val kept = keepListData(AppSettings(pendingAlarm = before), AppSettings(pendingAlarm = edited), 300)
        assertEquals(30, kept.pendingAlarm!!.gapMin)
    }

    @Test fun theLeaveSettingsCheckSeesAnAlarmChange() {
        val old = AppSettings()
        assertTrue(settingsDiff(old, old.copy(pendingAlarm = PendingAlarm())).isEmpty())     // the defaults, written down
        assertEquals(1, settingsDiff(old, old.copy(pendingAlarm = PendingAlarm(gapMin = 60))).size)
        assertEquals(1, settingsDiff(old, old.copy(pendingAlarm = PendingAlarm(on = false))).size)
        assertEquals(1, settingsDiff(old, old.copy(pendingAlarm = PendingAlarm(fromMin = 540))).size)
    }
}
