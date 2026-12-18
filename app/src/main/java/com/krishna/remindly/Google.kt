package com.krishna.remindly

import android.accounts.Account
import android.content.Context
import android.os.SystemClock
import androidx.credentials.ClearCredentialStateRequest
import androidx.credentials.CredentialManager
import androidx.credentials.CustomCredential
import androidx.credentials.GetCredentialRequest
import androidx.credentials.exceptions.GetCredentialCancellationException
import androidx.credentials.exceptions.GetCredentialException
import androidx.credentials.exceptions.NoCredentialException
import com.google.android.gms.auth.api.identity.AuthorizationRequest
import com.google.android.gms.auth.api.identity.Identity
import com.google.android.gms.common.api.Scope
import com.google.android.libraries.identity.googleid.GetGoogleIdOption
import com.google.android.libraries.identity.googleid.GetSignInWithGoogleOption
import com.google.android.libraries.identity.googleid.GoogleIdTokenCredential
import com.google.android.libraries.identity.googleid.GoogleIdTokenParsingException
import com.google.firebase.FirebaseApp
import com.google.firebase.auth.FirebaseAuth
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch

/** Interactive authentication belongs to the initiating screen. Background work never launches a chooser. */
object GoogleSync {

    // Firebase Web client ID (oauth_client type 3 in google-services.json) — lets Google sign-in
    // yield an ID token we exchange for a Firebase Auth session, so two devices on one account
    // share the same Firestore root /users/{uid}.
    const val WEB_CLIENT_ID = "130068095997-917kasd7egn1ieqn8iu69v02rt9ojqs2.apps.googleusercontent.com"

    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)

    fun email(context: Context): String? {
        if (FirebaseApp.getApps(context).isEmpty()) return null
        val user = FirebaseAuth.getInstance().currentUser ?: return null
        return user.email?.takeIf { matchesActive(user.uid, Accounts.active()?.uid) }
    }

    internal fun matchesActive(uid: String, activeUid: String?) = activeUid == null || uid == activeUid

    internal fun matchesRequest(expected: String?, returned: String, epoch: Int, currentEpoch: Int): Boolean =
        epoch == currentEpoch && returned.isNotBlank() &&
            (expected == null || expected.equals(returned, ignoreCase = true))

    // Only a just-verified active session may be used to roll back an interrupted Firebase switch.
    // Never persist a Google token, keep a list of tokens, or open a chooser on a background callback.
    private class Recent(val uid: String, val email: String, val token: String, val until: Long)
    @Volatile private var recent: Recent? = null

    internal fun verified(uid: String, email: String?, token: String) {
        if (email.isNullOrBlank()) { recent = null; return }
        val expiry = SystemClock.elapsedRealtime() + 60_000
        recent = Recent(uid, email, token, expiry)
        // The timer captures no credential. Sign-out drops the only reference immediately.
        scope.launch {
            delay(60_000)
            if (recent?.until == expiry) recent = null
        }
    }

    internal fun recentToken(email: String? = Accounts.active()?.email): String? {
        val session = recent ?: return null
        return session.token.takeIf {
            session.uid == Accounts.active()?.uid && session.email.equals(email, true) &&
                SystemClock.elapsedRealtime() < session.until
        }
    }

    /** Use the Google button for explicit sign-in. Saved-account requests can auto-select an authorised account. */
    suspend fun choose(context: Context, expected: String? = null, returning: Boolean = false,
                       onSuccess: (String, String) -> Unit, onFailure: (String?) -> Unit) {
        val epoch = Accounts.epoch
        val requestNumber = Accounts.sessionAsks
        val manager = CredentialManager.create(context)
        suspend fun request(known: Boolean): GoogleIdTokenCredential? {
            val option = if (known) GetGoogleIdOption.Builder()
                .setServerClientId(WEB_CLIENT_ID).setFilterByAuthorizedAccounts(true).setAutoSelectEnabled(true).build()
            else GetSignInWithGoogleOption.Builder(WEB_CLIENT_ID).build()
            val request = GetCredentialRequest.Builder().addCredentialOption(option).build()
            val credential = manager.getCredential(context, request).credential as? CustomCredential ?: return null
            if (credential.type != GoogleIdTokenCredential.TYPE_GOOGLE_ID_TOKEN_CREDENTIAL) return null
            return GoogleIdTokenCredential.createFrom(credential.data)
        }
        val result = try {
            if (returning) {
                val known = try { request(true) } catch (_: NoCredentialException) { null }
                if (known != null && expected.equals(known.id, true)) known else request(false)
            } else request(false)
        } catch (_: GetCredentialCancellationException) {
            onFailure(null)
            return
        } catch (_: GetCredentialException) {
            onFailure("Google sign-in could not finish. Check the account and connection, then try again.")
            return
        } catch (_: GoogleIdTokenParsingException) {
            onFailure("Google did not return a valid sign-in.")
            return
        }
        when {
            result == null || result.idToken.isBlank() -> onFailure("Google sign-in did not finish.")
            requestNumber != Accounts.sessionAsks || !matchesRequest(expected, result.id, epoch, Accounts.epoch) ->
                onFailure("The account did not match. Nothing was changed.")
            else -> onSuccess(result.id, result.idToken)
        }
    }

    internal fun forget() { recent = null }

    fun signOut(context: Context) {
        forget()
        val manager = CredentialManager.create(context.applicationContext)
        scope.launch {
            try { manager.clearCredentialState(ClearCredentialStateRequest()) }
            catch (_: androidx.credentials.exceptions.ClearCredentialException) {
                Logger.e(context, "ACCOUNT", null, "Google credential state could not be cleared")
            }
        }
    }

    fun calendarAccess(context: Context, email: String) =
        Identity.getAuthorizationClient(context).authorize(
            AuthorizationRequest.builder()
                .setAccount(Account(email, "com.google"))
                .setRequestedScopes(listOf(Scope("https://www.googleapis.com/auth/calendar.readonly")))
                .build()
        )
}
