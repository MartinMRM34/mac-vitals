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
    /// °C from macmon, when it is installed. nil when unavailable.
    @Published private(set) var cpuTemp: Double?
    @Published private(set) var gpuTemp: Double?
    @Published private(set) var temperatureAvailable = TemperatureReader.isAvailable
    private let temperature = TemperatureReader()
    /// Processes are only read while the details window is open.
    var wantsProcesses = false { didSet { if wantsProcesses && !oldValue { refresh() } } }

    var onUpdate: ((Snapshot) -> Void)?

    private let sampler = Sampler()
    private let queue = DispatchQueue(label: "macvitals.sampler", qos: .utility)
    private var timer: Timer?
    private var counter = 0
    private let historyLength = 90   // 3 minutes at 2 s

    func start() {
        temperature.onReading = { [weak self] reading in
            Task { @MainActor in
                self?.cpuTemp = reading.cpu
                self?.gpuTemp = reading.gpu
            }
        }
        startTemperature()
        // Prime the CPU counters so the first visible reading is a real delta.
        queue.async { [sampler] in _ = sampler.sample(includeProcesses: false) }
        queue.asyncAfter(deadline: .now() + 0.5) { [weak self] in
            Task { @MainActor in self?.refresh() }
        }
        timer = Timer.scheduledTimer(withTimeInterval: 2, repeats: true) { [weak self] _ in
            Task { @MainActor in self?.refresh() }
        }
        timer?.tolerance = 0.3
    }

    /// Starts the macmon reader if it is (now) installed. Safe to call again, e.g. each time the menu opens.
    func startTemperature() {
        temperatureAvailable = TemperatureReader.isAvailable
        if temperatureAvailable { temperature.start() }
    }

    func stopTemperature() { temperature.stop() }

    var temperatureLabel: String? {
        guard let cpu = cpuTemp else { return nil }
        return String(format: "%.0f °C", cpu)
    }

    func refresh() {
        let includeProcesses = wantsProcesses
        queue.async { [sampler] in
            let snapshot = sampler.sample(includeProcesses: includeProcesses)
            Task { @MainActor [weak self] in self?.apply(snapshot) }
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
