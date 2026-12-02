import Darwin
import Foundation

/// Optional GPU temperature and fan speeds. macOS does not share these with ordinary apps, but the
/// open-source `macmon` (brew install macmon) reads them without a password. If it is installed,
/// Mac Vitals runs `macmon pipe` in the background and reads one JSON line per sample.
/// (Chip, body and SSD temperatures come from `SensorReader` and need nothing extra.)
final class TemperatureReader {
    struct Fan: Equatable { let rpm: Double; let maxRPM: Double }
    struct Reading { let cpu: Double?; let gpu: Double?; let fans: [Fan] }

    /// Only Homebrew's own install locations are trusted. PATH is deliberately not searched, so a
    /// program named `macmon` dropped into some other folder is never run.
    static let searchPaths = ["/opt/homebrew/bin/macmon", "/usr/local/bin/macmon"]
    private static let trustedRoots = ["/opt/homebrew/Cellar/macmon/", "/usr/local/Cellar/macmon/"]

    static var executable: String? { searchPaths.lazy.compactMap(verified).first }

    /// macmon reads Apple silicon sensors only, so on Intel Macs it is never offered or run.
    static var isSupported: Bool {
        #if arch(arm64)
        return true
        #else
        return false
        #endif
    }

    /// The link must resolve inside Homebrew's macmon keg, the binary must be a regular file, and the
    /// binary and every folder from the keg down to it must be owned by this user or root and not
    /// writable by anyone else, so no other account can swap it between this check and the launch.
    private static func verified(_ path: String) -> String? {
        let resolved = URL(fileURLWithPath: path).resolvingSymlinksInPath().path
        guard let root = trustedRoots.first(where: { resolved.hasPrefix($0) }) else { return nil }
        var info = stat()
        guard lstat(resolved, &info) == 0, (info.st_mode & S_IFMT) == S_IFREG,
              access(resolved, X_OK) == 0, safelyOwned(info) else { return nil }
        var folder = (resolved as NSString).deletingLastPathComponent
        let top = String(root.dropLast())               // ".../Cellar/macmon"
        while folder.count >= top.count {
            var dir = stat()
            guard lstat(folder, &dir) == 0, (dir.st_mode & S_IFMT) == S_IFDIR, safelyOwned(dir) else { return nil }
            if folder == top { break }
            folder = (folder as NSString).deletingLastPathComponent
        }
        return resolved
    }

    private static func safelyOwned(_ info: stat) -> Bool {
        (info.st_uid == getuid() || info.st_uid == 0) && (info.st_mode & (S_IWGRP | S_IWOTH)) == 0
    }

    static var isAvailable: Bool { isSupported && executable != nil }

    var onReading: ((Reading) -> Void)?
    private var process: Process?
    private var startedAt = Date.distantPast
    private var restarts = 0
    private var stopped = false
    var isRunning: Bool { process != nil }

    func start() {
        guard process == nil, Self.isSupported, let path = Self.executable else { return }
        stopped = false
        let task = Process()
        task.executableURL = URL(fileURLWithPath: path)
        task.arguments = ["pipe", "-i", "2000"]
        let pipe = Pipe()
        task.standardOutput = pipe
        task.standardError = FileHandle.nullDevice
        let reader = LineReader()            // one per process, so a dead process's partial line never leaks into the next
        pipe.fileHandleForReading.readabilityHandler = { [weak self] handle in
            let data = handle.availableData
            guard !data.isEmpty else { return }
            for reading in reader.readings(from: data) {
                DispatchQueue.main.async { self?.onReading?(reading) }
            }
        }
        task.terminationHandler = { [weak self] finished in
            pipe.fileHandleForReading.readabilityHandler = nil
            DispatchQueue.main.async { self?.handleExit(finished) }
        }
        do {
            try task.run()
            process = task
            startedAt = Date()
        } catch {
            process = nil
        }
    }

    func stop() {
        stopped = true
        process?.terminate()
        process = nil
    }

    private func handleExit(_ task: Process) {
        guard process === task else { return }    // an older process we already stopped or replaced
        process = nil
        if Date().timeIntervalSince(startedAt) > 30 { restarts = 0 }   // it ran fine for a while: a fresh failure
        guard !stopped, restarts < 5 else { return }
        restarts += 1
        DispatchQueue.main.asyncAfter(deadline: .now() + Double(restarts * 3)) { [weak self] in
            guard let self, !self.stopped else { return }     // stopped while we waited
            self.start()
        }
    }

    fileprivate static func celsius(_ value: Any?) -> Double? {
        guard let number = value as? NSNumber else { return nil }
        let c = number.doubleValue
        return c > 0 && c < 150 ? c : nil
    }
}

/// Splits macmon's output into JSON lines and parses them. Used only on its pipe's reader thread.
private final class LineReader: @unchecked Sendable {
    private var buffer = Data()

    func readings(from data: Data) -> [TemperatureReader.Reading] {
        buffer.append(data)
        var readings: [TemperatureReader.Reading] = []
        while let newline = buffer.firstIndex(of: 0x0A) {
            let line = buffer[buffer.startIndex..<newline]
            buffer.removeSubrange(buffer.startIndex...newline)
            guard let object = try? JSONSerialization.jsonObject(with: line) as? [String: Any],
                  let temp = object["temp"] as? [String: Any] else { continue }
            let fans = (object["fans"] as? [[String: Any]] ?? []).compactMap { fan -> TemperatureReader.Fan? in
                guard let rpm = (fan["rpm"] as? NSNumber)?.doubleValue, rpm >= 0, rpm < 30_000 else { return nil }
                return TemperatureReader.Fan(rpm: rpm, maxRPM: (fan["max_rpm"] as? NSNumber)?.doubleValue ?? 0)
            }
            readings.append(TemperatureReader.Reading(cpu: TemperatureReader.celsius(temp["cpu_temp_avg"]),
                                                      gpu: TemperatureReader.celsius(temp["gpu_temp_avg"]),
                                                      fans: Array(fans.prefix(8))))
        }
        if buffer.count > 1 << 20 { buffer.removeAll() }   // never let a broken stream grow without bound
        return readings
    }
}
