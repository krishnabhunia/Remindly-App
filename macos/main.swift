import AppKit
import WebKit

@MainActor
final class Remindly: NSObject, NSApplicationDelegate, WKUIDelegate, WKNavigationDelegate, WKScriptMessageHandler {
    private let smoke = CommandLine.arguments.contains("--smoke")
    private let version = Bundle.main.object(forInfoDictionaryKey: "RemindlyVersion") as? String ?? ""
    private var store: TaskStore!
    private var window: NSWindow!
    private var page: URL!
    private var web: WKWebView!
    private var updateRequest: Task<Void, Never>?
    private var offer: MacRelease?
    private var sharing: NSSharingServicePicker?
    private var testingReload = false

    func applicationDidFinishLaunching(_ notification: Notification) {
        do {
            guard let resource = Bundle.main.url(forResource: "Tasks", withExtension: "html"),
                  !version.isEmpty else { throw CocoaError(.fileReadNoSuchFile) }
            page = resource
            store = try TaskStore(smoke: smoke)
            installMenu()
            window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 1360, height: 840),
                              styleMask: [.titled, .closable, .miniaturizable, .resizable],
                              backing: .buffered, defer: false)
            window.title = "Remindly \(version)"
            window.minSize = NSSize(width: 720, height: 490)
            window.isReleasedWhenClosed = false
            if let screen = NSScreen.main {
                window.setFrame(window.frame.intersection(screen.visibleFrame).integral, display: false)
            }
            window.center()
            if !smoke { window.setFrameAutosaveName("RemindlyTasks") }
            try openWorkspace()
            window.makeKeyAndOrderFront(nil)
            NSApp.activate(ignoringOtherApps: true)
            if smoke {
                DispatchQueue.main.asyncAfter(deadline: .now() + 60) { self.fail("Timed out starting the task workspace") }
            }
        } catch {
            fail("Could not load your workspace. Check the app and the file in ~/Library/Application Support/Remindly. \(error.localizedDescription)")
        }
    }

    private func openWorkspace() throws {
        var data: [String: Any] = ["version": version, "beta": UserDefaults.standard.bool(forKey: "includeBetas"), "initial": NSNull()]
        if smoke { data["smoke"] = true }
        if let initial = try store.state() { data["initial"] = initial }
        // Treat titles and notes as data, including quotes, newlines and HTML.
        let payload = try JSONSerialization.data(withJSONObject: data).base64EncodedString()
        let script = """
        window.remindly = Object.freeze(JSON.parse(new TextDecoder().decode(
            Uint8Array.from(atob('\(payload)'), ch => ch.charCodeAt(0)))));
        """
        let config = WKWebViewConfiguration()
        config.websiteDataStore = .nonPersistent()
        config.preferences.javaScriptCanOpenWindowsAutomatically = false
        config.userContentController.addUserScript(WKUserScript(source: script, injectionTime: .atDocumentStart, forMainFrameOnly: true))
        config.userContentController.add(self, name: "remindly")
        web?.configuration.userContentController.removeScriptMessageHandler(forName: "remindly")
        web = WKWebView(frame: window.contentView!.bounds, configuration: config)
        web.uiDelegate = self
        web.navigationDelegate = self
        window.contentView = web
        web.loadFileURL(page, allowingReadAccessTo: page.deletingLastPathComponent())
    }

    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { true }

    private func installMenu() {
        let bar = NSMenu()
        let app = NSMenu()
        let edit = NSMenu(title: "Edit")
        for menu in [app, edit] {
            let item = NSMenuItem()
            bar.addItem(item)
            item.submenu = menu
        }
        app.addItem(withTitle: "About Remindly", action: #selector(NSApplication.orderFrontStandardAboutPanel(_:)), keyEquivalent: "")
        app.addItem(withTitle: "Settings…", action: #selector(showSettings), keyEquivalent: ",").target = self
        app.addItem(.separator())
        app.addItem(withTitle: "Hide Remindly", action: #selector(NSApplication.hide(_:)), keyEquivalent: "h")
        app.addItem(withTitle: "Quit Remindly", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q")
        for (title, key, method) in [("Undo", "z", "undo:"), ("Cut", "x", "cut:"), ("Copy", "c", "copy:"),
                                     ("Paste", "v", "paste:"), ("Select All", "a", "selectAll:")] {
            edit.addItem(withTitle: title, action: NSSelectorFromString(method), keyEquivalent: key)
        }
        NSApp.mainMenu = bar
    }

    @objc private func showSettings() {
        web.evaluateJavaScript("window.dispatchEvent(new Event('remindly-settings'))", completionHandler: nil)
    }

    // This panel is exclusively a local persistence bridge. No external navigation, popups or frames.
    func webView(_ webView: WKWebView, decidePolicyFor action: WKNavigationAction,
                 decisionHandler: @escaping @MainActor (WKNavigationActionPolicy) -> Void) {
        let local = action.targetFrame?.isMainFrame == true && action.request.url?.standardizedFileURL == page.standardizedFileURL
        decisionHandler(local ? .allow : .cancel)
    }

    func webView(_ webView: WKWebView, runJavaScriptTextInputPanelWithPrompt prompt: String,
                 defaultText: String?, initiatedByFrame frame: WKFrameInfo,
                 completionHandler: @escaping @MainActor (String?) -> Void) {
        guard webView === web, frame.isMainFrame, prompt == "remindly-save", let value = defaultText
        else { completionHandler(nil); return }
        do {
            try store.save(value)
            completionHandler("ok")
        } catch {
            completionHandler("Could not save this change. \(error.localizedDescription)")
        }
    }

    func userContentController(_ controller: WKUserContentController, didReceive message: WKScriptMessage) {
        guard message.webView === web, message.frameInfo.isMainFrame, !smoke,
              let body = message.body as? [String: Any], let action = body["action"] as? String else { return }
        switch action {
        case "check":
            guard let beta = body["beta"] as? Bool else { return }
            UserDefaults.standard.set(beta, forKey: "includeBetas")
            checkUpdates()
        case "update":
            if let release = offer { download(release) }
        case "share", "copy":
            guard let text = body["text"] as? String, !text.isEmpty else { return }
            if action == "copy" {
                NSPasteboard.general.clearContents()
                NSPasteboard.general.setString(text, forType: .string)
            } else {
                sharing = NSSharingServicePicker(items: [text])
                let anchor = NSRect(x: web.bounds.midX, y: web.bounds.midY, width: 1, height: 1)
                sharing?.show(relativeTo: anchor, of: web, preferredEdge: .minY)
            }
        default: break
        }
    }

    private func status(_ message: String, available: MacRelease? = nil) {
        offer = available
        var state: [String: Any] = ["version": NSNull(), "message": message]
        if let release = available { state["version"] = release.versionName }
        guard let data = try? JSONSerialization.data(withJSONObject: state),
              let detail = String(data: data, encoding: .utf8) else { return }
        web.evaluateJavaScript("window.dispatchEvent(new CustomEvent('remindly-update',{detail:\(detail)}))", completionHandler: nil)
    }

    private func checkUpdates() {
        updateRequest?.cancel()
        status("Checking for updates…")
        let beta = UserDefaults.standard.bool(forKey: "includeBetas")
        updateRequest = Task {
            do {
                let latest = try await MacRelease.newest(after: version, includeBetas: beta)
                if Task.isCancelled { return }
                status(latest == nil ? "No newer Mac release found." : "An update is available.", available: latest)
            } catch {
                if !Task.isCancelled { status("Could not check GitHub for updates.") }
            }
        }
    }

    private func download(_ release: MacRelease) {
        updateRequest?.cancel()
        status("Downloading and verifying Remindly \(release.versionName)…")
        updateRequest = Task {
            do {
                let image = try await release.verifiedDownload()
                if Task.isCancelled { return }
                // An ad-hoc build cannot authenticate a replacement for silent installation.
                // Leave installation and any macOS security prompt under the user's control.
                guard NSWorkspace.shared.open(image) else { throw CocoaError(.fileReadUnknown) }
                status("Quit Remindly and drag the new copy into Applications.", available: release)
            } catch {
                if !Task.isCancelled { status("Could not download, verify or open the update.", available: release) }
            }
        }
    }

    func webView(_ webView: WKWebView, didFinish navigation: WKNavigation!) {
        guard webView === web else { return }
        if !smoke { checkUpdates(); return }
        let script = testingReload
            ? "window.remindly.initial.items.some(t => t.title === 'Mac smoke task')"
            : "window.remindlySmoke()"
        webView.evaluateJavaScript(script) { value, error in
            guard value as? Bool == true else { self.fail(error?.localizedDescription ?? "Task UI smoke check returned false") }
            do {
                try self.store.verifySmokeWrite()
                if !self.testingReload {
                    self.testingReload = true
                    try self.openWorkspace()
                    return
                }
                let sample = MacRelease(versionName: "2.46.0", macOS: "Remindly_2.46.0.dmg", macOSSha256: String(repeating: "b", count: 64))
                guard sample.eligible(after: "2.46.0-beta009", beta: false),
                      !sample.eligible(after: "2.46.0", beta: false),
                      !sample.eligible(after: "2.45.0", beta: true) else { self.fail("Update eligibility failed") }
                self.store.cleanUpTestDirectory()
                print("Remindly macOS task workspace, persistence and version checks passed")
                exit(0)
            } catch { self.fail(error.localizedDescription) }
        }
    }

    func webView(_ webView: WKWebView, didFail navigation: WKNavigation!, withError error: Error) {
        fail(error.localizedDescription)
    }

    func webView(_ webView: WKWebView, didFailProvisionalNavigation navigation: WKNavigation!, withError error: Error) {
        fail(error.localizedDescription)
    }

    func webViewWebContentProcessDidTerminate(_ webView: WKWebView) {
        if smoke { fail("Web content process terminated") }
        do { try openWorkspace() } catch { fail(error.localizedDescription) }
    }

    private func fail(_ reason: String) -> Never {
        if smoke {
            store?.cleanUpTestDirectory()
            FileHandle.standardError.write(Data((reason + "\n").utf8))
        } else {
            let alert = NSAlert()
            alert.messageText = "Remindly could not open Tasks"
            alert.informativeText = reason
            alert.runModal()
        }
        exit(1)
    }
}

@main
struct DesktopApplication {
    @MainActor
    static func main() {
        let application = NSApplication.shared
        let delegate = Remindly()
        application.setActivationPolicy(.regular)
        application.delegate = delegate
        withExtendedLifetime(delegate) { application.run() }
    }
}
