# Remindly tasks for macOS

The task workspace runs on Intel and Apple silicon Macs with macOS 13 or later.
Use the disk image from the macOS folder of the Actions ZIP or the standalone DMG from GitHub Releases.
The app and disk image are signed ad hoc. These builds have no Apple notarization.

Choose Split view, Gallery, Compact, Board or Hybrid under Settings.
Select a checkbox for group operations. Use Done and Reopen to change task status.
Command+A selects visible tasks, Shift+click selects a range and Escape clears selection.

Task data and preferences live in the current Mac account under
`~/Library/Application Support/Remindly/Tasks.json`. This workspace has no cloud sync.
Keep the app running for in-app reminders. The update button opens a verified disk image for installation.

## Build and test

From the repository root on macOS with Xcode command line tools installed, run
`bash macos/build.sh 2.46.0-beta001`. The build compiles both architectures, runs the native
smoke test with isolated data, signs the bundle, and creates and verifies the disk image.
