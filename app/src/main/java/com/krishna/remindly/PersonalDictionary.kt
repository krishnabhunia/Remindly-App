package com.krishna.remindly

import java.text.Normalizer
import java.util.Locale

/** Same wire fields and tie-break order as PersonalDictionary.cs. The Android UI follows separately. */
data class PersonalWord(val word: String, val updatedAt: Long, val removed: Boolean = false)

private val personalWord = Regex("""\p{L}[\p{L}\p{M}]*(?:['’\-]\p{L}[\p{L}\p{M}]*)*""")

/** Keep deletion markers even when both devices currently have no live words. */
fun mergePersonalDictionary(local: List<PersonalWord?>?, incoming: List<PersonalWord?>? = null): List<PersonalWord> {
    val words = sortedMapOf<String, PersonalWord>()
    val order = compareBy<PersonalWord>({ it.updatedAt }, { it.removed }, { it.word })
    for (record in local.orEmpty() + incoming.orEmpty()) {
        // Gson can leave non-null members null when reading legacy or malformed backups.
        val word: String? = record?.word
        if (record == null || word == null || word.length !in 1..64 || !word.matches(personalWord) ||
            record.updatedAt <= 0 || record.updatedAt == Long.MAX_VALUE) continue
        val key = Normalizer.normalize(word, Normalizer.Form.NFC).lowercase(Locale.ROOT)
        val existing = words[key]
        if (existing == null || order.compare(record, existing) > 0) words[key] = record
    }
    return words.values.toList()
}
