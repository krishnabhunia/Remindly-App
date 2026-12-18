package com.krishna.remindly

import android.content.Context
import com.google.android.gms.tasks.Tasks
import java.util.concurrent.TimeUnit
import org.json.JSONObject
import java.net.HttpURLConnection
import java.net.URL
import java.net.URLEncoder
import java.text.SimpleDateFormat
import java.util.Locale
import java.util.TimeZone

/**
 * v1.56 PLAN B (Krishna approved): read Google Calendar DIRECTLY from the cloud, bypassing device
 * sync entirely — the root of the "new events never arrive" saga was that no app can force
 * another app's sync adapter to run. Read-only scope; the provider read remains the fallback for
 * offline / not-signed-in / console-not-configured, so the view is degraded, never blank.
 *
 * PREREQUISITE ON KRISHNA'S SIDE: Google Cloud console (remindly-5c1e6) must have the Calendar API
 * enabled and the calendar.readonly scope on the consent screen — until then requests 403 with
 * "accessNotConfigured", which is logged with that exact hint.
 *
 * Phase-1 limit, stated honestly: the cloud path reads ALL calendars of the signed-in account.
 * The picker's narrowing uses device-provider row IDs, which do not map to cloud calendar IDs —
 * cloud-side narrowing is phase-2 work.
 */
object CalCloud {

    internal data class Owner(val uid: String, val email: String, val epoch: Int)

    internal fun ownerFor(uid: String?, email: String?, selected: String?, epoch: Int): Owner? =
        if (uid.isNullOrBlank() || email.isNullOrBlank() || !email.equals(selected, true)) null
        else Owner(uid, email, epoch)

    internal fun owner(context: Context): Owner? = ownerFor(
        SyncAuth.current(), GoogleSync.email(context), SettingsStore.s.value.calendarAccount, Accounts.epoch
    )

    private fun accessToken(context: Context, expected: Owner): String? {
        if (owner(context) != expected) return null
        val access = Tasks.await(GoogleSync.calendarAccess(context, expected.email), 20, TimeUnit.SECONDS)
        if (access.hasResolution() || owner(context) != expected) return null
        return access.accessToken
    }

    /** Events for the window, or null when the cloud path is unavailable (caller falls back). */
    fun fetch(context: Context, days: Int, past: Boolean): List<CalEvent>? {
        val account = owner(context) ?: run {
            Logger.e(context, "CALREAD", null, "cloud: no matching signed-in account — provider fallback")
            return null
        }
        return try {
            val token = accessToken(context, account) ?: return null
            val (from, to) = calendarWindowBounds(System.currentTimeMillis(), days, past)
            val ids = calendarIds(token) ?: return null
            // v1.57: honour the picker's cloud narrowing (empty = all; Select None = nothing).
            if (owner(context) != account) return null
            val st = SettingsStore.s.value
            if (st.calendarNone) {
                Logger.e(context, "CALREAD", null, "cloud: Select None — 0 events")
                return emptyList()
            }
            val use = filterCloudCalendars(ids, st.calendarCloudIds, st.calendarNone)
            if (use.isEmpty() && ids.isNotEmpty())
                Logger.e(context, "CALREAD", null, "cloud: selection matches 0 of ${ids.size} calendars — re-pick in settings")
            val out = mutableListOf<CalEvent>()
            use.forEach { id ->
                if (owner(context) != account) return null
                events(token, id, from, to)?.let(out::addAll) ?: return null
            }
            if (owner(context) != account) return null
            Logger.e(context, "CALREAD", null, "cloud: ${out.size} events from ${use.size} calendar(s) [${if (past) "PAST" else "ACTIVE"}]")
            out.sortedBy { it.start }
        } catch (e: Exception) {
            Logger.e(context, "CALREAD", e, "cloud fetch failed — provider fallback")
            null
        }
    }

    /** v1.57: cloud calendar list (id → name) for the picker; null when unavailable. */
    internal fun listCalendars(context: Context, account: Owner): List<Pair<String, String>>? {
        return try {
            val token = accessToken(context, account) ?: return null
            val body = get(token, "https://www.googleapis.com/calendar/v3/users/me/calendarList?maxResults=50&fields=items(id,summary)") ?: return null
            if (owner(context) != account) return null
            val items = JSONObject(body).optJSONArray("items") ?: return emptyList()
            (0 until items.length()).mapNotNull { i ->
                items.optJSONObject(i)?.let { o ->
                    val id = o.optString("id"); val nm = o.optString("summary")
                    if (id.isNotBlank()) id to nm.ifBlank { id } else null
                }
            }
        } catch (e: Exception) {
            Logger.e(context, "CALREAD", e, "cloud calendar list failed"); null
        }
    }

    private fun calendarIds(token: String): List<String>? {
        val body = get(token, "https://www.googleapis.com/calendar/v3/users/me/calendarList?maxResults=50&fields=items(id)") ?: return null
        val items = JSONObject(body).optJSONArray("items") ?: return emptyList()
        return (0 until items.length()).mapNotNull { items.optJSONObject(it)?.optString("id")?.takeIf { s -> s.isNotBlank() } }
    }

    private fun events(token: String, calId: String, from: Long, to: Long): List<CalEvent>? {
        val url = "https://www.googleapis.com/calendar/v3/calendars/${URLEncoder.encode(calId, "UTF-8")}/events" +
            "?singleEvents=true&orderBy=startTime&maxResults=250" +
            "&timeMin=${rfc3339(from)}&timeMax=${rfc3339(to)}" +
            "&fields=items(summary,status,start,end)"
        val body = get(token, url) ?: return null
        val items = JSONObject(body).optJSONArray("items") ?: return emptyList()
        val out = mutableListOf<CalEvent>()
        for (i in 0 until items.length()) {
            val o = items.optJSONObject(i) ?: continue
            if (o.optString("status") == "cancelled") continue
            val st = o.optJSONObject("start") ?: continue
            val en = o.optJSONObject("end")
            val allDay = st.has("date") && !st.has("dateTime")
            val start = parseWhen(st) ?: continue
            val end = en?.let { parseWhen(it) } ?: start
            val title = o.optString("summary").takeIf { it.isNotBlank() } ?: "(no title)"
            out.add(CalEvent(id = (calId + start + title).hashCode().toLong(), title = title, start = start, end = end, allDay = allDay))
        }
        return out
    }

    private fun get(token: String, url: String): String? {
        val c = URL(url).openConnection() as HttpURLConnection
        return try {
            c.connectTimeout = 8000; c.readTimeout = 8000
            c.setRequestProperty("Authorization", "Bearer $token")
            if (c.responseCode == 200) c.inputStream.bufferedReader().readText()
            else {
                val err = runCatching { c.errorStream?.bufferedReader()?.readText() }.getOrNull() ?: ""
                val hint = if ("accessNotConfigured" in err || c.responseCode == 403)
                    " — enable the Google Calendar API + calendar.readonly scope in the Cloud console (remindly-5c1e6)" else ""
                Logger.e(Stores.appContext, "CALREAD", null, "cloud HTTP ${c.responseCode}$hint")
                null
            }
        } finally { c.disconnect() }
    }

    private fun parseWhen(o: JSONObject): Long? {
        o.optString("dateTime").takeIf { it.isNotBlank() }?.let { dt ->
            for (p in arrayOf("yyyy-MM-dd'T'HH:mm:ssXXX", "yyyy-MM-dd'T'HH:mm:ss.SSSXXX", "yyyy-MM-dd'T'HH:mm:ss'Z'")) {
                runCatching {
                    val f = SimpleDateFormat(p, Locale.US)
                    if (p.endsWith("'Z'")) f.timeZone = TimeZone.getTimeZone("UTC")
                    return f.parse(dt)!!.time
                }
            }
            return null
        }
        o.optString("date").takeIf { it.isNotBlank() }?.let { d ->
            runCatching { return SimpleDateFormat("yyyy-MM-dd", Locale.US).parse(d)!!.time }
            return null
        }
        return null
    }

    private fun rfc3339(ms: Long): String {
        val f = SimpleDateFormat("yyyy-MM-dd'T'HH:mm:ss'Z'", Locale.US)
        f.timeZone = TimeZone.getTimeZone("UTC")
        return URLEncoder.encode(f.format(java.util.Date(ms)), "UTF-8")
    }
}
