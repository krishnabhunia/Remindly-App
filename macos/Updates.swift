import CryptoKit
import Foundation

// Only the two repository feed URLs and version-derived release paths are trusted.
// Never execute a command or follow a download URL supplied by the task page.
struct MacRelease: Decodable {
    let versionName: String
    let macOS: String
    let macOSSha256: String

    private static let releases = "https://github.com/krishnabhunia/Remindly-App/releases/"
    private static let session: URLSession = {
        let configuration = URLSessionConfiguration.ephemeral
        configuration.timeoutIntervalForRequest = 30
        configuration.timeoutIntervalForResource = 300
        return URLSession(configuration: configuration)
    }()

    // A stable build supersedes every beta in its series.
    private static func version(_ text: String) -> [Int]? {
        let parts = text.components(separatedBy: "-beta")
        guard parts.count <= 2 else { return nil }
        let numbers = parts[0].components(separatedBy: ".")
        guard numbers.count == 3, numbers.allSatisfy({ (1...6).contains($0.count) && $0.allSatisfy { $0.isASCII && $0.isNumber } }) else { return nil }
        var rank = numbers.compactMap { Int($0) }
        if parts.count == 2 {
            guard parts[1].count == 3, parts[1].allSatisfy({ $0.isASCII && $0.isNumber }),
                  let serial = Int(parts[1]), serial > 0 else { return nil }
            rank.append(serial)
        } else {
            rank.append(1000)
        }
        return rank
    }

    func eligible(after installed: String, beta: Bool) -> Bool {
        guard let current = Self.version(installed), let candidate = Self.version(versionName),
              beta == versionName.contains("-beta"), macOS == "Remindly_\(versionName).dmg",
              macOSSha256.count == 64, macOSSha256.allSatisfy({ $0.isHexDigit && $0.isASCII }) else { return false }
        return current.lexicographicallyPrecedes(candidate)
    }

    private static func feed(beta: Bool) async throws -> MacRelease? {
        let path = beta ? "download/beta/" : "latest/download/"
        let url = URL(string: releases + path + "version.json")!
        let (data, response) = try await session.data(from: url)
        guard let response = response as? HTTPURLResponse else { throw URLError(.badServerResponse) }
        if response.statusCode == 404 { return nil }
        guard response.statusCode == 200, data.count < 1_000_000 else { throw URLError(.badServerResponse) }
        // Older releases have Android and Windows only.
        guard let json = try JSONSerialization.jsonObject(with: data) as? [String: Any],
              json["macOS"] != nil else { return nil }
        return try JSONDecoder().decode(Self.self, from: data)
    }

    static func newest(after installed: String, includeBetas: Bool) async throws -> MacRelease? {
        var result: MacRelease?
        if let stable = try await feed(beta: false), stable.eligible(after: installed, beta: false) {
            result = stable
        }
        if includeBetas {
            try Task.checkCancellation()
            do {
                if let beta = try await feed(beta: true), beta.eligible(after: result?.versionName ?? installed, beta: true) {
                    result = beta
                }
            } catch {
                if result == nil { throw error }
            }
        }
        return result
    }

    func verifiedDownload() async throws -> URL {
        let path = Self.releases + "download/v\(versionName)/\(macOS)"
        guard let url = URL(string: path), Self.version(versionName) != nil,
              macOS == "Remindly_\(versionName).dmg" else { throw URLError(.badURL) }
        let (temporary, response) = try await Self.session.download(from: url)
        defer { try? FileManager.default.removeItem(at: temporary) }
        guard (response as? HTTPURLResponse)?.statusCode == 200 else { throw URLError(.badServerResponse) }
        let handle = try FileHandle(forReadingFrom: temporary)
        defer { try? handle.close() }
        var hash = SHA256()
        while let chunk = try handle.read(upToCount: 1024 * 1024), !chunk.isEmpty {
            try Task.checkCancellation()
            hash.update(data: chunk)
        }
        guard hash.finalize().map({ String(format: "%02x", $0) }).joined() == macOSSha256.lowercased() else {
            throw URLError(.cannotDecodeContentData)
        }
        let cache = try FileManager.default.url(for: .cachesDirectory, in: .userDomainMask, appropriateFor: nil, create: true)
        let folder = cache.appendingPathComponent("Remindly/\(UUID().uuidString)", isDirectory: true)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
        let image = folder.appendingPathComponent(macOS)
        try FileManager.default.moveItem(at: temporary, to: image)
        return image
    }
}
