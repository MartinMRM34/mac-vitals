import Foundation
import SwiftUI

struct HistoryPoint: Identifiable {
    let id: Int
    let date: Date
    let cpu: Double
    let memory: Double
}

/// Samples every 2 seconds off the main thread and publishes the result.
@MainActor
final class VitalsStore: ObservableObject {
    @Published private(set) var snapshot = Snapshot()
    @Published private(set) var history: [HistoryPoint] = []
    /// °C and fan speeds from macmon, when it is installed. nil / empty when unavailable.
    @Published private(set) var macmonCPUTemp: Double?
    @Published private(set) var gpuTemp: Double?
    @Published private(set) var fans: [TemperatureReader.Fan] = []
    /// The temperature the person chose to watch in the menu bar and the centre dot.
    @Published var tempSource: TempSource =
        TempSource(rawValue: UserDefaults.standard.string(forKey: "tempSource") ?? "") ?? .body {
        didSet { UserDefaults.standard.set(tempSource.rawValue, forKey: "tempSource"); updateMacmon(); onUpdate?(snapshot) }
    }
    @Published private(set) var temperatureAvailable = TemperatureReader.isAvailable
    private let temperature = TemperatureReader()
    /// Processes are only read while the details window is open.
    var wantsProcesses = false {
        didSet {
            guard wantsProcesses != oldValue else { return }
            updateMacmon()
            if wantsProcesses { refresh() }
        }
    }

    var onUpdate: ((Snapshot) -> Void)?

    private let sampler = Sampler()
    private let queue = DispatchQueue(label: "macvitals.sampler", qos: .utility)
    private var timer: Timer?
    private var counter = 0
    private let historyLength = 90   // 3 minutes at 2 s

    func start() {
        temperature.onReading = { [weak self] reading in
            Task { @MainActor in
                self?.macmonCPUTemp = reading.cpu
                self?.gpuTemp = reading.gpu
                self?.fans = reading.fans
            }
        }
        updateMacmon()
        // Prime the CPU counters so the first visible reading is a real delta.
        queue.async { [sampler] in _ = sampler.sample(includeProcesses: false) }
        queue.asyncAfter(deadline: .now() + 0.5) { [weak self] in
            Task { @MainActor in self?.refresh() }
        }
        let timer = Timer(timeInterval: 2, repeats: true) { [weak self] _ in
            Task { @MainActor in self?.refresh() }
        }
        timer.tolerance = 0.3
        RunLoop.main.add(timer, forMode: .common)     // keeps updating while a menu or alert is open
        self.timer = timer
    }

    /// Runs macmon only while something shows its readings: GPU is the chosen sensor, or the details
    /// window is open. Safe to call again, e.g. each time the menu opens (picks up a new install).
    func updateMacmon() {
        temperatureAvailable = TemperatureReader.isAvailable
        let needed = temperatureAvailable && (tempSource == .gpu || wantsProcesses)
        if needed {
            temperature.start()
        } else if temperature.isRunning {
            temperature.stop()
            macmonCPUTemp = nil
            gpuTemp = nil
            fans = []
        }
    }

    func stopTemperature() { temperature.stop() }

    func temperature(_ source: TempSource) -> Double? {
        switch source {
        case .chip: return snapshot.sensors.chip ?? macmonCPUTemp
        case .gpu: return gpuTemp
        case .body: return snapshot.sensors.body
        case .ssd: return snapshot.sensors.ssd
        }
    }

    /// The sensor actually shown: the chosen one, or the chip on Macs without that sensor
    /// (a Mac mini, iMac or Studio has no battery, so no body reading).
    var activeSource: TempSource { temperature(tempSource) != nil ? tempSource : .chip }

    /// The shown reading, e.g. "Body 37 °C". nil when no sensor has anything to report.
    var temperatureLabel: String? {
        temperature(activeSource).map { String(format: "%@ %.0f °C", activeSource.short, $0) }
    }

    /// The centre dot: the worst of macOS's thermal state, memory pressure and the chosen temperature.
    var level: Level {
        let temp = temperature(activeSource).map(activeSource.level) ?? .ok
        return max(snapshot.level, temp)
    }

    func refresh() {
        let includeProcesses = wantsProcesses
        queue.async { [sampler, weak self] in
            let snapshot = sampler.sample(includeProcesses: includeProcesses)
            Task { @MainActor in self?.apply(snapshot) }
        }
    }

    private func apply(_ s: Snapshot) {
        var s = s
        if s.processes.isEmpty && wantsProcesses { s.processes = snapshot.processes }
        snapshot = s
        counter += 1
        history.append(HistoryPoint(id: counter, date: Date(), cpu: s.cpuTotal, memory: s.memUsedFraction * 100))
        if history.count > historyLength { history.removeFirst(history.count - historyLength) }
        onUpdate?(s)
    }
}

enum Format {
    static func bytes(_ value: UInt64) -> String {
        let gb = Double(value) / 1_073_741_824
        if gb >= 10 { return String(format: "%.1f GB", gb) }
        if gb >= 1 { return String(format: "%.2f GB", gb) }
        return String(format: "%.0f MB", Double(value) / 1_048_576)
    }
    static func gigabytes(_ value: UInt64) -> String { String(format: "%.1f", Double(value) / 1_073_741_824) }
}
