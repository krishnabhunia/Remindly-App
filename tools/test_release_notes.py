import json
import os
import subprocess
import unittest
from unittest import mock

import release_notes
from release_notes import implementations, load_release_pulls, release_text


class NotesTests(unittest.TestCase):
    def test_actual_features_are_kept_but_ci_chatter_is_not(self):
        body = """### Windows UI
- **Google sign-in:** Opens the browser and explains account setup.
- **Cloud status:** Displays last synchronization and error details.
### Validation
- ✅ Test suite passed with 500 checks and a long run identifier.
"""
        changes = implementations(body)
        self.assertEqual(2, len(changes))
        self.assertIn("Google sign-in", release_text("2.17.0-beta001", [{"number": 21, "body": body}]))
        self.assertNotIn("Test suite passed", str(changes))

    def test_empty_generic_release_notes_block_publication(self):
        with self.assertRaisesRegex(ValueError, "no feature-level"):
            release_text("2.17.0", [{"number": 21, "body": "Build artifact uploaded."}])

    def test_a_merged_pr_description_with_a_curly_quote_is_read_as_utf8(self):
        # On the Windows runner the default is cp1252, where the closing curly quote's last byte (0x9d) has no
        # character: the answer could not be decoded and the 2.34.0 release stopped.
        body = "- **Search:** finds \u201clists and tasks\u201d together."
        answer = json.dumps([{"number": 63, "body": body, "merged_at": "2026-12-13T09:38:00Z"}], ensure_ascii=False)
        seen = {}

        def run(args, **kwargs):
            seen.update(kwargs)
            decoded = answer.encode("utf-8").decode(kwargs.get("encoding") or "cp1252")
            return subprocess.CompletedProcess(args, 0, stdout=decoded, stderr="")

        with mock.patch.dict(os.environ, {"GITHUB_REPOSITORY": "o/r"}, clear=False), \
                mock.patch.object(release_notes.subprocess, "check_output", return_value=""), \
                mock.patch.object(release_notes.subprocess, "run", side_effect=run):
            os.environ.pop("GITHUB_EVENT_PATH", None)
            pulls = load_release_pulls("abc123")
        self.assertEqual("utf-8", seen.get("encoding"))
        self.assertEqual([{"number": 63, "body": body}], pulls)


if __name__ == "__main__":
    unittest.main()
