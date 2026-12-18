package com.krishna.remindly

import org.junit.Assert.*
import org.junit.Test

class GoogleSessionTest {
    @Test fun choosingASavedAccountOrRecoveringAPinRequiresTheSameEmailAndEpoch() {
        assertTrue(GoogleSync.matchesRequest("saved@example.org", "Saved@example.org", 3, 3))
        assertFalse(GoogleSync.matchesRequest("saved@example.org", "other@example.org", 3, 3))
        assertFalse(GoogleSync.matchesRequest("saved@example.org", "saved@example.org", 3, 4))
        assertFalse(GoogleSync.matchesRequest(null, "", 3, 3))
        assertTrue(GoogleSync.matchesRequest(null, "new@example.org", 3, 3))
        assertFalse(GoogleSync.matchesActive("uid-1", "uid-2"))
    }

    @Test fun calendarConsentRequiresTheMatchingSelectedAccountAndCurrentSession() {
        val email = "selected@example.org"
        val user = CalCloud.ownerFor("uid-1", email, email.uppercase(), 9)
        assertNotNull(user)
        assertNull(CalCloud.ownerFor(null, email, email, 9))
        assertNull(CalCloud.ownerFor("uid-1", email, null, 9))
        assertNull(CalCloud.ownerFor("uid-1", email, "other@example.org", 9))
        assertNotEquals(user, CalCloud.ownerFor("uid-2", email, email, 9))
        assertNotEquals(user, CalCloud.ownerFor("uid-1", email, email, 10))
    }
}
