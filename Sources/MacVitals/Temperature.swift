import Foundation

/// Optional °C readings. Apple silicon only exposes sensor temperatures to admin tools, but the
/// open-source `macmon` (brew install macmon) reads them without a password. If it is installed,
/// Mac Vitals runs `macmon pipe` in the background and reads one JSON line per sample.
final class TemperatureReader {
    struct Reading { let cpu: Double?; let gpu: Double? }

    static let searchPaths = ["/opt/homebrew/bin/macmon", "/usr/local/bin/macmon"]
    static var executable: String? {
        let fm = FileManager.default
        if let found = searchPaths.first(where: { fm.isExecutableFile(atPath: $0) }) { return found }
        let path = ProcessInfo.processInfo.environment["PATH"] ?? ""
        return path.split(separator: ":").map { "\($0)/macmon" }.first { fm.isExecutableFile(atPath: $0) }
    }
    static var isAvailable: Bool { executable != nil }

    var onReading: ((Reading) -> Void)?
    private var process: Process?
    private var buffer = Data()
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
            let reading = Reading(cpu: Self.celsius(temp["cpu_temp_avg"]), gpu: Self.celsius(temp["gpu_temp_avg"]))
            restarts = 0
            DispatchQueue.main.async { [weak self] in self?.onReading?(reading) }
        }
        if buffer.count > 1 << 20 { buffer.removeAll() }   // never let a broken stream grow without bound
    }

    private static func celsius(_ value: Any?) -> Double? {
        guard let number = value as? NSNumber else { return nil }
        let c = number.doubleValue
        return c > 0 && c < 150 ? c : nil
    }
}
