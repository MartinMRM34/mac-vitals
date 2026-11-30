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

    /// The link must resolve inside Homebrew's macmon keg, and the binary must be a regular file
    /// owned by this user or root that nobody else can modify.
    private static func verified(_ path: String) -> String? {
        let resolved = URL(fileURLWithPath: path).resolvingSymlinksInPath().path
        guard trustedRoots.contains(where: { resolved.hasPrefix($0) }) else { return nil }
        var info = stat()
        guard lstat(resolved, &info) == 0,
              (info.st_mode & S_IFMT) == S_IFREG,
              info.st_uid == getuid() || info.st_uid == 0,
              (info.st_mode & (S_IWGRP | S_IWOTH)) == 0,
              access(resolved, X_OK) == 0 else { return nil }
        return resolved
    }
    static var isAvailable: Bool { executable != nil }

    var onReading: ((Reading) -> Void)?
    private var process: Process?
    private var buffer = Data()      // only touched on the pipe's reader thread
    private var restarts = 0
    private var stopped = false

    func start() {
        guard process == nil, let path = Self.executable else { return }
        stopped = false
        let task = Process()
        task.executableURL = URL(fileURLWithPath: path)
        task.arguments = ["pipe", "-i", "2000"]
        let pipe = Pipe()
        task.standardOutput = pipe
        task.standardError = FileHandle.nullDevice
        pipe.fileHandleForReading.readabilityHandler = { [weak self] handle in
            let data = handle.availableData
            guard !data.isEmpty else { return }
            self?.consume(data)
        }
        task.terminationHandler = { [weak self] _ in
            pipe.fileHandleForReading.readabilityHandler = nil
            DispatchQueue.main.async { self?.handleExit() }
        }
        do {
            try task.run()
            process = task
        } catch {
            process = nil
        }
    }

    func stop() {
        stopped = true
        process?.terminate()
        process = nil
    }

    private func handleExit() {
        process = nil
        guard !stopped, restarts < 5 else { return }
        restarts += 1
        DispatchQueue.main.asyncAfter(deadline: .now() + Double(restarts * 3)) { [weak self] in self?.start() }
    }

    private func consume(_ data: Data) {
        buffer.append(data)
        while let newline = buffer.firstIndex(of: 0x0A) {
            let line = buffer[buffer.startIndex..<newline]
            buffer.removeSubrange(buffer.startIndex...newline)
            guard let object = try? JSONSerialization.jsonObject(with: line) as? [String: Any],
                  let temp = object["temp"] as? [String: Any] else { continue }
            let fans = (object["fans"] as? [[String: Any]] ?? []).compactMap { fan -> Fan? in
                guard let rpm = (fan["rpm"] as? NSNumber)?.doubleValue, rpm >= 0, rpm < 30_000 else { return nil }
                return Fan(rpm: rpm, maxRPM: (fan["max_rpm"] as? NSNumber)?.doubleValue ?? 0)
            }
            let reading = Reading(cpu: Self.celsius(temp["cpu_temp_avg"]), gpu: Self.celsius(temp["gpu_temp_avg"]),
                                  fans: Array(fans.prefix(8)))
            DispatchQueue.main.async { [weak self] in
                self?.restarts = 0          // state other than `buffer` is only touched on the main thread
                self?.onReading?(reading)
            }
        }
        if buffer.count > 1 << 20 { buffer.removeAll() }   // never let a broken stream grow without bound
    }

    private static func celsius(_ value: Any?) -> Double? {
        guard let number = value as? NSNumber else { return nil }
        let c = number.doubleValue
        return c > 0 && c < 150 ? c : nil
    }
}
