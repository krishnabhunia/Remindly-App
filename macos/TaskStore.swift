import Foundation

/// A single isolated, versioned document. Synchronous acknowledgement lets the UI
/// recover failed edits, even if the window is closed immediately after a change.
final class TaskStore {
    private let file: URL
    private var snapshot: Data?
    private let directory: URL
    private let smoke: Bool

    init(smoke: Bool) throws {
        let manager = FileManager.default
        self.smoke = smoke
        if smoke {
            directory = manager.temporaryDirectory.appendingPathComponent("RemindlyTests-\(UUID().uuidString)")
        } else {
            let support = try manager.url(for: .applicationSupportDirectory, in: .userDomainMask,
                                          appropriateFor: nil, create: true)
            directory = support.appendingPathComponent("Remindly", isDirectory: true)
        }
        try manager.createDirectory(at: directory, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
        file = directory.appendingPathComponent("Tasks.json")
        snapshot = try read()
        if let data = snapshot { _ = try validate(data) }
    }

    func cleanUpTestDirectory() {
        if smoke { try? FileManager.default.removeItem(at: directory) }
    }

    private func read() throws -> Data? {
        do { return try Data(contentsOf: file) }
        catch let error as NSError where error.domain == NSCocoaErrorDomain && error.code == NSFileReadNoSuchFileError {
            return nil
        }
    }

    private func validate(_ data: Data) throws -> [String: Any] {
        guard data.count <= 32 * 1024 * 1024,
              let state = try JSONSerialization.jsonObject(with: data) as? [String: Any],
              state["schema"] as? Int == 1, state["lists"] is [[String: Any]], state["items"] is [[String: Any]],
              state["serial"] is Int, state["layout"] is String, state["appearance"] is String
        else { throw CocoaError(.fileReadCorruptFile) }
        return state
    }

    func state() throws -> [String: Any]? {
        try snapshot.map { try validate($0) }
    }

    func save(_ json: String) throws {
        let data = Data(json.utf8)
        _ = try validate(data)
        // Refuse to overwrite an external edit or deletion during this session.
        guard try read() == snapshot else { throw CocoaError(.fileWriteFileExists) }
        try data.write(to: file, options: .atomic)
        snapshot = data
    }

    func verifySmokeWrite() throws {
        guard smoke, let disk = try read(), disk == snapshot,
              let tasks = try validate(disk)["items"] as? [[String: Any]],
              tasks.contains(where: { $0["title"] as? String == "Mac smoke task" })
        else { throw CocoaError(.fileReadCorruptFile) }
        do {
            try save("{}")
            throw CocoaError(.fileWriteUnknown)
        } catch let e as CocoaError where e.code == .fileReadCorruptFile {}
        guard try read() == disk else { throw CocoaError(.fileReadCorruptFile) }
    }
}
