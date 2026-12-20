import hashlib
import json
import os
import tempfile
from pathlib import Path
import unittest
from unittest import mock
import zipfile
import publish_release
from release import android_code, change_kind, expected_entries, next_beta_serial, package, plan, release_assets, verify_package


class ReleaseTests(unittest.TestCase):
    def test_pr_build_is_beta_and_main_is_stable(self):
        pr = {"number": 7, "pull_request": {"title": "feat: unified releases", "labels": []}}
        beta = plan(pr, ["v2.11", "win-v2.11.0", "v9.0.0-beta.1.1", "v9.0.0-beta001"], "", "2.12.0", 15, beta_number=7)
        stable = plan({}, ["v2.11"], "feat: unified releases", "2.12.0", 16)
        self.assertEqual("2.12.0-beta007", beta["version"])
        self.assertEqual("v2.12.0-beta007", beta["tag"])
        self.assertEqual("Remindly_2.12.0-beta007.zip", beta["zip"])
        self.assertEqual(("beta", "007", "minor"), (beta["channel"], beta["beta"], beta["kind"]))
        # Without a reserved number (local dry run) the next free short tag is used.
        self.assertEqual("2.12.0-beta001", plan(pr, ["v2.11", "v9.0.0-beta001"], "", "2.12.0", 15)["version"])
        self.assertEqual("2.12.0", stable["version"])
        self.assertGreater(stable["code"], beta["code"])
        self.assertGreater(beta["code"], 2011000)

    def test_android_version_code_follows_the_reserved_beta_number(self):
        pr = {"number": 7, "pull_request": {"title": "feat: x", "labels": []}}
        first = plan(pr, ["v2.17.0"], "", "2.17.0", 31, beta_number=1)
        rerun = plan(pr, ["v2.17.0"], "", "2.17.0", 32, beta_number=1)   # same commit, same number
        later = plan(pr, ["v2.17.0"], "", "2.17.0", 33, beta_number=2)
        self.assertEqual(android_code((2, 18, 0), 1), first["code"])
        self.assertEqual(first["code"], rerun["code"])
        self.assertLess(first["code"], later["code"])
        self.assertLess(later["code"], plan({}, ["v2.17.0"], "feat: x", "2.17.0", 34)["code"])

    def test_feature_fix_and_breaking_versions_are_automatic(self):
        for message, expected in [("fix: update checksum", "2.12.1"), ("feat: new lists", "2.13.0"), ("feat!: schema replacement", "3.0.0")]:
            self.assertEqual(expected, plan({}, ["v2.12.0"], message, "2.12.0", 5)["version"])
        self.assertEqual("major", change_kind({"pull_request": {"labels": [{"name": "release:major"}]}}, "fix: something"))

    def test_squash_and_claude_titled_merges_still_count_as_features(self):
        squash = ("Claude : Feature: short beta names and Info window (BT1 A, IN1, #19) — 2.18.0 (#20)\n\n"
                  "* feat(ci): short three-digit beta versions and in-app Info window\n\n* Merge main into the branch\n")
        self.assertEqual("2.18.0", plan({}, ["v2.17.0", "v2.16.0"], squash, "2.17.0", 50)["version"])
        self.assertEqual("minor", change_kind({}, "Claude : Feature: Info window (#20)"))
        self.assertEqual("minor", change_kind({"pull_request": {"title": "Claude : Feature: x", "labels": []}}, ""))
        self.assertEqual("patch", change_kind({}, "Claude : Fix: wrong label (#30)\n\n* fix(ui): label"))
        self.assertEqual("major", change_kind({}, "Claude : Feature: x (#31)\n\n* feat!: new data format"))
        self.assertEqual("patch", change_kind({}, "Merge pull request #9\n\nNot a feat: line"))

    def test_versions_advance_across_channels(self):
        self.assertLess(android_code((2, 12, 0), 20), android_code((2, 12, 0), 21))
        self.assertLess(android_code((2, 12, 0)), android_code((2, 12, 1), 1))
        with self.assertRaises(ValueError):
            android_code((100, 0, 0))

    def test_beta_serial_is_monotonic_per_core_and_ignores_legacy_tags(self):
        tags = ["v2.12.0-beta.18.29", "v2.12.0-beta001", "v2.12.0-beta003", "v2.11.0-beta099"]
        self.assertEqual(4, next_beta_serial(tags, "2.12.0"))
        self.assertEqual(1, next_beta_serial(tags, "2.13.0"))
        result = plan({"number": 7, "pull_request": {"title": "fix: text", "labels": []}},
                      tags + ["v2.11.0"], "fix: text", "2.12.0", 88)
        self.assertEqual("2.12.0-beta004", result["version"])
        self.assertEqual(android_code((2, 12, 0), 4), result["code"])

    def test_beta_counter_rejects_exhaustion_and_zero(self):
        with self.assertRaisesRegex(ValueError, "exhausted"):
            next_beta_serial(["v2.12.0-beta999"], "2.12.0")
        with self.assertRaisesRegex(ValueError, "reserved"):
            next_beta_serial(["v2.12.0-beta000"], "2.12.0")

    def test_rerun_does_not_create_another_stable_version(self):
        result = plan({}, ["v2.12.0"], "feat: unified releases", "2.12.0", 20, already_released="v2.12.0")
        self.assertEqual("2.12.0", result["version"])

    def test_actions_zip_and_backwards_compatible_updater_downloads(self):
        with tempfile.TemporaryDirectory(dir=Path(__file__).resolve().parent) as tmp:
            root = Path(tmp)
            self.assertEqual(Path(__file__).resolve().parent, root.resolve().parent)
            binaries = [root / name for name in ("app.apk", "portable.exe", "setup.exe", "mac.dmg")]
            for source in binaries:
                source.write_bytes(source.name.encode())
            archive = package("2.12.0-beta001", *binaries, root / "dist")
            compat, image, digest = release_assets(archive, "2.12.0-beta001")
            with zipfile.ZipFile(archive) as z:
                self.assertEqual(expected_entries("2.12.0-beta001"), set(z.namelist()))
                self.assertEqual(b"mac.dmg", z.read("macOS/Remindly_2.12.0-beta001.dmg"))
                self.assertEqual(b"portable.exe", z.read("portable/Remindly_2.12.0-beta001.exe"))
                with zipfile.ZipFile(compat) as old:
                    self.assertTrue(old.getinfo("macOS/").is_dir())
                    for app in old.namelist():
                        if app != "macOS/":
                            self.assertEqual(z.read(app), old.read(app))
            self.assertEqual("Remindly_2.12.0-beta001.dmg", image.name)
            self.assertEqual(b"mac.dmg", image.read_bytes())
            self.assertEqual(hashlib.sha256(image.read_bytes()).hexdigest(), digest)
            for path in archive, compat, image:
                expected = hashlib.sha256(path.read_bytes()).hexdigest()
                self.assertEqual(f"{expected}  {path.name}\n", Path(str(path) + ".sha256").read_text())
            with self.assertRaises(ValueError):
                verify_package(compat, "2.12.0-beta001")
            with zipfile.ZipFile(archive, "a") as z:
                z.writestr("macOS/fake.dmg", "not a Mac app")
            with self.assertRaises(ValueError):
                release_assets(archive, "2.12.0-beta001")

    def test_stable_zip_requires_a_matching_nonempty_image(self):
        with tempfile.TemporaryDirectory() as tmp:
            archive = Path(tmp) / "Remindly_2.46.0.zip"
            for name, content in [("macOS/Remindly_2.46.0.dmg", b""), ("macOS/Remindly_2.45.0.dmg", b"wrong version")]:
                with self.subTest(name=name):
                    with zipfile.ZipFile(archive, "w") as z:
                        for entry in expected_entries("2.46.0"):
                            if entry.startswith("macOS/"):
                                z.writestr(name, content)
                            else:
                                z.writestr(entry, b"binary")
                    with self.assertRaises(ValueError):
                        verify_package(archive, "2.46.0")

    def test_beta_publisher_includes_raw_dmg_and_keeps_published_hash_on_retry(self):
        event = {"pull_request": {"title": "feat: card decks"}}
        build = plan(event, ["v2.45.0"], "", "2.45.0", 7, beta_number=9)
        with tempfile.TemporaryDirectory() as tmp:
            dist = Path(tmp)
            plan_file = dist / "plan.json"
            plan_file.write_text(json.dumps(build))
            apk = dist / "Remindly_2.46.0-beta009.apk"
            dmg = dist / "from-mac.dmg"
            apk.write_bytes(b"apk")
            dmg.write_bytes(b"exact Mac build")
            exe = dist / "app.exe"
            exe.write_bytes(b"exe")
            args = ["publish_release.py", "--plan", str(plan_file), "--dist", str(dist), "--apk", str(apk)]
            env = {"GITHUB_REPOSITORY": "sample/repo", "RELEASE_SHA": "abc"}
            pulls = [{"number": 7, "body": "- Choose and update several task cards at once."}]
            with mock.patch.dict(os.environ, env), mock.patch("sys.argv", args), \
                    mock.patch.object(publish_release, "tag_commit", return_value="abc"), \
                    mock.patch.object(publish_release, "load_release_pulls", return_value=pulls), \
                    mock.patch.object(publish_release, "gh") as gh:
                package(build["version"], apk, exe, exe, dmg, dist)
                gh.return_value.returncode = 1  # no existing release or beta pointer
                publish_release.main()
                manifest_file = dist / "version.json"
                manifest = json.loads(manifest_file.read_text())
                self.assertEqual("Remindly_2.46.0-beta009.dmg", manifest["macOS"])
                self.assertEqual(hashlib.sha256(dmg.read_bytes()).hexdigest(), manifest["macOSSha256"])
                self.assertEqual(hashlib.sha256(apk.read_bytes()).hexdigest(), manifest["sha256"])
                create = next(c.args for c in gh.call_args_list if c.args[:3] == ("release", "create", build["tag"]))
                self.assertIn(str(dist / "release" / manifest["macOS"]), create)
                self.assertIn(str(dist / "release" / manifest["macOS"]) + ".sha256", create)
                self.assertIn(str(dist / "release" / build["zip"]), create)

                def retry(*cmd, **kwargs):
                    if cmd[:3] == ("release", "view", build["tag"]):
                        return mock.Mock(returncode=0, stdout='{"isDraft":false,"targetCommitish":"abc"}')
                    if cmd[:3] == ("release", "download", build["tag"]):
                        manifest_file.write_text(json.dumps(manifest))
                    return mock.Mock(returncode=1)

                dmg.write_bytes(b"different local rebuild")
                package(build["version"], apk, exe, exe, dmg, dist)
                gh.reset_mock()
                gh.side_effect = retry
                publish_release.main()
                self.assertEqual(manifest, json.loads(manifest_file.read_text()))
                self.assertFalse(any(c.args[:3] == ("release", "upload", build["tag"]) for c in gh.call_args_list))


if __name__ == "__main__":
    unittest.main()
