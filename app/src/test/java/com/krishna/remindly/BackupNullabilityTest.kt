package com.krishna.remindly

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/** Files written by older clients can contain explicit nulls even for non-null Kotlin properties. */
class BackupNullabilityTest {
    @Test fun splitDataRestoresNullCollectionsAsEmpty() {
        val data = Backup.parseData(
            """{"kind":"remindly-data","items":null,"places":null,"calls":null,
                "tasksGroups":null,"shopGroups":null,"learnTopics":null,"shopLists":null,"taskLists":null}"""
        )
        assertEquals(Backup.DataBlob(), data)
    }

    @Test fun legacyFilesRequireItemsAndPlacesAndDefaultOptionalFields() {
        assertNull(Backup.parse("""{"items":null,"places":[]}"""))
        assertNull(Backup.parse("""{"items":[],"places":null}"""))
        val data = requireNotNull(Backup.parse("""{"items":[],"places":[],"calls":null,"settings":null}"""))
        assertEquals(emptyList<CallReminder>(), data.calls)
        assertEquals("RECENT", data.settings.taskListSort)
    }

    @Test fun settingsRestoreSortDefaultsAndPreserveValidChoices() {
        val empty = requireNotNull(Backup.parseSettings("""{"kind":"remindly-settings","settings":null}"""))
        assertEquals("SHOP", empty.settings.buyInnerSort)
        val mixed = requireNotNull(Backup.parseSettings(
            """{"kind":"remindly-settings","settings":{"taskListSort":null,"buyListSort":"CUSTOM","buyInnerSort":null,
                "shopLists":null,"taskLists":null}}"""
        ))
        assertEquals("RECENT", mixed.settings.taskListSort)
        assertEquals("CUSTOM", mixed.settings.buyListSort)
        assertEquals("SHOP", mixed.settings.buyInnerSort)
        assertTrue(mixed.settings.shopLists.isEmpty() && mixed.settings.taskLists.isEmpty())
    }

    @Test fun invalidAmountsDoNotDiscardValidMonths() {
        val data = requireNotNull(Backup.parseData(
            """{"kind":"remindly-data","shopUntracked":{"2026-09":null,"2026-10":12.5,"":5,"2026-11":-4}}"""
        ))
        assertEquals(mapOf("2026-10" to 12.5), Backup.healSpend(data.shopUntracked))
    }

    @Test fun nullNamesAreSafeToDisplay() {
        val json = """{"id":1,"name":null}"""
        assertEquals("", healShop(gson.fromJson(json, Shop::class.java)).name)
        assertEquals("", healCity(gson.fromJson(json, City::class.java)).name)
        assertEquals("", healChain(gson.fromJson(json, Chain::class.java)).name)
        assertEquals("", healProduct(gson.fromJson(json, Product::class.java)).name)
    }
}
