import Charts
import SwiftUI

struct DetailsView: View {
    @EnvironmentObject var store: VitalsStore
    @State private var sortByMemory = false
    private let machine = Sampler.machineDescription()

    var body: some View {
        let s = store.snapshot
        ScrollView {
            VStack(alignment: .leading, spacing: 14) {
                VStack(alignment: .leading, spacing: 2) {
                    Text("Mac Vitals").font(.system(size: 17, weight: .semibold))
                    Text(machine).font(.system(size: 12, design: .monospaced)).foregroundStyle(.secondary)
                }

                HStack(spacing: 12) {
                    gauge(title: "CPU", fraction: s.cpuTotal / 100, color: Palette.cpu,
                          value: String(format: "%.0f%%", s.cpuTotal),
                          detail: String(format: "%.0f%% user · %.0f%% system", s.cpuUser, s.cpuSystem))
                    gauge(title: "Memory", fraction: s.memUsedFraction, color: Palette.memory,
                          value: Format.bytes(s.memUsed), detail: "of \(Format.bytes(s.memTotal)) used")
                }

                card("Last 3 minutes") {
                    Chart(store.history) { point in
                        AreaMark(x: .value("Time", point.date), y: .value("Memory", point.memory))
                            .foregroundStyle(Palette.memory.opacity(0.12))
                            .foregroundStyle(by: .value("Series", "Memory"))
                        LineMark(x: .value("Time", point.date), y: .value("Memory", point.memory))
                            .foregroundStyle(by: .value("Series", "Memory"))
                        LineMark(x: .value("Time", point.date), y: .value("CPU", point.cpu))
                            .foregroundStyle(by: .value("Series", "CPU"))
                    }
                    .chartForegroundStyleScale(["CPU": Palette.cpu, "Memory": Palette.memory])
                    .chartYScale(domain: 0...100)
                    .chartYAxis { AxisMarks(values: [0, 50, 100]) { AxisGridLine(); AxisValueLabel() } }
                    .chartXAxis(.hidden)
                    .frame(height: 110)
                }

                card("Memory") {
                    memoryBar(s)
                    Grid(alignment: .leading, verticalSpacing: 5) {
                        ledger("App memory", s.memApp, Palette.memory)
                        ledger("Wired", s.memWired, Palette.wired)
                        ledger("Compressed", s.memCompressed, Palette.compressed)
                        ledger("Cached files", s.memCached, Palette.cached)
                        ledger("Free", s.memFree, Color.secondary.opacity(0.25))
                    }
                }

                HStack(spacing: 10) {
                    chip("Memory pressure", s.pressureLabel, level: s.pressure >= 4 ? .hot : s.pressure >= 2 ? .warm : .ok,
                         hint: "\(Int((Double(s.memFree + s.memCached) / Double(max(1, s.memTotal)) * 100).rounded()))% available")
                    chip("Thermal", store.temperatureLabel ?? s.thermalLabel,
                         level: max(s.thermal == .nominal ? .ok : s.thermal == .fair ? .warm : .hot,
                                    store.temperature(store.activeSource).map(store.activeSource.level) ?? .ok),
                         hint: "macOS: \(s.thermalLabel)")
                    chip("Swap", Format.bytes(s.swapUsed), level: s.swapUsed > 4 << 30 ? .hot : s.swapUsed > 512 << 20 ? .warm : .ok,
                         hint: String(format: "load %.1f · %.1f", s.load[0], s.load[1]))
                }

                card("Temperatures") {
                    VStack(spacing: 2) {
                        ForEach(TempSource.allCases.filter { !$0.needsMacmon || TemperatureReader.isSupported }, id: \.self) { source in
                            sensorRow(source)
                        }
                        if !store.fans.isEmpty {
                            HStack {
                                Text("Fans").foregroundStyle(.secondary)
                                Spacer()
                                Text(store.fans.map { String(format: "%.0f", $0.rpm) }.joined(separator: " · ") + " rpm")
                                    .font(.system(size: 13, design: .monospaced))
                            }
                            .font(.system(size: 13)).padding(.horizontal, 8).padding(.vertical, 5)
                        }
                    }
                    Text(store.temperatureAvailable || !TemperatureReader.isSupported
                         ? "Click a sensor to show it in the menu bar and the gauge's centre dot."
                         : "Click a sensor to show it in the menu bar and the gauge's centre dot. GPU and fans need macmon (brew install macmon).")
                        .font(.system(size: 11)).foregroundStyle(.tertiary)
                }

                card("Top apps") {
                    Picker("Sort", selection: $sortByMemory) {
                        Text("CPU").tag(false)
                        Text("Memory").tag(true)
                    }
                    .pickerStyle(.segmented).labelsHidden().frame(width: 160)
                    processList(s.processes)
                    Text("Your own apps. CPU is % of one core, so a busy app can pass 100%. System processes need admin rights to read.")
                        .font(.system(size: 11)).foregroundStyle(.tertiary)
                }
            }
            .padding(18)
        }
        .defaultScrollAnchor(.top)
        .frame(minWidth: 400, minHeight: 560)
    }

    private func gauge(title: String, fraction: Double, color: Color, value: String, detail: String) -> some View {
        VStack(spacing: 4) {
            Text(title.uppercased()).font(.system(size: 11, weight: .medium)).tracking(0.8)
                .foregroundStyle(.secondary).frame(maxWidth: .infinity, alignment: .leading)
            ZStack {
                ArcRing(fraction: fraction, color: color, lineWidth: 10, track: Color.secondary.opacity(0.15))
                    .frame(width: 112, height: 112)
                Text(value).font(.system(size: 22, weight: .medium, design: .monospaced))
            }
            .frame(height: 120)
            Text(detail).font(.system(size: 11, design: .monospaced)).foregroundStyle(.secondary)
        }
        .padding(12)
        .frame(maxWidth: .infinity)
        .background(.background.secondary, in: RoundedRectangle(cornerRadius: 12))
    }

    private func card<Content: View>(_ title: String, @ViewBuilder content: () -> Content) -> some View {
        VStack(alignment: .leading, spacing: 10) {
            Text(title.uppercased()).font(.system(size: 11, weight: .medium)).tracking(0.8).foregroundStyle(.secondary)
            content()
        }
        .padding(14)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(.background.secondary, in: RoundedRectangle(cornerRadius: 12))
    }

    private func memoryBar(_ s: Snapshot) -> some View {
        GeometryReader { geo in
            HStack(spacing: 0) {
                ForEach(Array([(s.memApp, Palette.memory), (s.memWired, Palette.wired),
                               (s.memCompressed, Palette.compressed), (s.memCached, Palette.cached)].enumerated()), id: \.offset) { _, part in
                    Rectangle().fill(part.1)
                        .frame(width: geo.size.width * CGFloat(Double(part.0) / Double(max(1, s.memTotal))))
                }
                Spacer(minLength: 0)
            }
        }
        .frame(height: 10)
        .background(Color.secondary.opacity(0.15))
        .clipShape(Capsule())
    }

    private func ledger(_ label: String, _ value: UInt64, _ color: Color) -> some View {
        GridRow {
            HStack(spacing: 8) {
                RoundedRectangle(cornerRadius: 2).fill(color).frame(width: 8, height: 8)
                Text(label).foregroundStyle(.secondary)
            }
            Text(Format.bytes(value)).font(.system(size: 13, design: .monospaced)).gridColumnAlignment(.trailing)
                .frame(maxWidth: .infinity, alignment: .trailing)
        }
        .font(.system(size: 13))
    }

    private func sensorRow(_ source: TempSource) -> some View {
        let value = store.temperature(source)
        let selected = store.tempSource == source
        return Button {
            if value != nil { store.tempSource = source }
        } label: {
            HStack(spacing: 8) {
                Circle().fill(value.map { Palette.level(source.level($0)) } ?? Color.secondary.opacity(0.3))
                    .frame(width: 8, height: 8)
                Text(source.title).foregroundStyle(selected ? .primary : .secondary)
                Spacer()
                Text(value.map { String(format: "%.0f °C", $0) } ?? "—")
                    .font(.system(size: 13, design: .monospaced))
                Image(systemName: "checkmark").font(.system(size: 11, weight: .semibold))
                    .opacity(selected ? 1 : 0)
            }
            .font(.system(size: 13))
            .padding(.horizontal, 8).padding(.vertical, 5)
            .background(selected ? Color.secondary.opacity(0.12) : .clear, in: RoundedRectangle(cornerRadius: 6))
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .focusEffectDisabled()
        .disabled(value == nil)
    }

    private func chip(_ title: String, _ value: String, level: Level, hint: String) -> some View {
        VStack(alignment: .leading, spacing: 4) {
            Text(title.uppercased()).font(.system(size: 10, weight: .medium)).tracking(0.6).foregroundStyle(.secondary)
            HStack(spacing: 6) {
                Circle().fill(Palette.level(level)).frame(width: 8, height: 8)
                Text(value).font(.system(size: 14, weight: .semibold))
            }
            Text(hint).font(.system(size: 10.5, design: .monospaced)).foregroundStyle(.secondary).lineLimit(1)
        }
        .padding(10)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(.background.secondary, in: RoundedRectangle(cornerRadius: 10))
    }

    private func processList(_ rows: [ProcessRow]) -> some View {
        let sorted = rows.sorted { sortByMemory ? $0.memory > $1.memory : $0.cpu > $1.cpu }.prefix(7)
        let top = max(sortByMemory ? Double(sorted.first?.memory ?? 1) : (sorted.first?.cpu ?? 1), 0.0001)
        return VStack(spacing: 7) {
            if sorted.isEmpty {
                Text("Reading processes…").font(.system(size: 12)).foregroundStyle(.secondary)
                    .frame(maxWidth: .infinity, alignment: .leading)
            }
            ForEach(Array(sorted)) { row in
                let value = sortByMemory ? Double(row.memory) : row.cpu
                HStack(spacing: 10) {
                    Text(row.count > 1 ? "\(row.name) (\(row.count))" : row.name)
                        .lineLimit(1).truncationMode(.middle).frame(maxWidth: .infinity, alignment: .leading)
                    Capsule().fill(Color.secondary.opacity(0.15)).frame(width: 70, height: 5)
                        .overlay(alignment: .leading) {
                            Capsule().fill(sortByMemory ? Palette.memory : Palette.cpu)
                                .frame(width: 70 * CGFloat(value / top), height: 5)
                        }
                    Text(sortByMemory ? Format.bytes(row.memory) : String(format: "%.1f%%", row.cpu))
                        .font(.system(size: 12, design: .monospaced)).foregroundStyle(.secondary)
                        .frame(width: 66, alignment: .trailing)
                }
                .font(.system(size: 13))
            }
        }
    }
}
