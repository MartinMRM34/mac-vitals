import Darwin
import Foundation

/// One row in the top-processes list. Processes with the same name (Chrome helpers, node workers) are merged.
struct ProcessRow: Identifiable, Hashable {
    var id: String { name }
    let name: String
    let cpu: Double        // percent of one core, summed across merged processes
    let memory: UInt64     // physical footprint in bytes
    let count: Int
}

/// Everything the app shows, read in one pass.
struct Snapshot {
    var cpuUser = 0.0
    var cpuSystem = 0.0
    var memTotal = ProcessInfo.processInfo.physicalMemory
    var memApp: UInt64 = 0
    var memWired: UInt64 = 0
    var memCompressed: UInt64 = 0
    var memCached: UInt64 = 0
    var swapUsed: UInt64 = 0
    var pressure: Int32 = 1            // 1 normal, 2 warning, 4 critical
    var thermal: ProcessInfo.ThermalState = .nominal
    var load: [Double] = [0, 0, 0]
    var processes: [ProcessRow] = []
    var sensors = SensorReader.Reading()

    var cpuTotal: Double { min(100, cpuUser + cpuSystem) }
    var memUsed: UInt64 { memApp + memWired + memCompressed }
    var memUsedFraction: Double { memTotal == 0 ? 0 : min(1, Double(memUsed) / Double(memTotal)) }
    var memFree: UInt64 {
        let taken = memUsed + memCached
        return memTotal > taken ? memTotal - taken : 0
    }

    /// The overlay's centre dot: the worse of thermal state and memory pressure.
    var level: Level {
        let thermalLevel: Level
        switch thermal {
        case .nominal: thermalLevel = .ok
        case .fair: thermalLevel = .warm
        default: thermalLevel = .hot
        }
        let pressureLevel: Level = pressure >= 4 ? .hot : pressure >= 2 ? .warm : .ok
        return max(thermalLevel, pressureLevel)
    }

    var thermalLabel: String {
        switch thermal {
        case .nominal: return "Normal"
        case .fair: return "Fair"
        case .serious: return "Serious"
        case .critical: return "Critical"
        @unknown default: return "Unknown"
        }
    }

    var pressureLabel: String { pressure >= 4 ? "Critical" : pressure >= 2 ? "Warning" : "Normal" }
}

enum Level: Int, Comparable {
    case ok = 0, warm = 1, hot = 2
    static func < (a: Level, b: Level) -> Bool { a.rawValue < b.rawValue }
}

/// Reads CPU, memory, swap, pressure, thermal state and processes straight from the kernel. No shell commands, no admin rights.
/// Only ever used on VitalsStore's serial sampling queue, hence @unchecked Sendable.
final class Sampler: @unchecked Sendable {
    /// Per-core (user, system, idle, nice) tick counters from the previous sample.
    private var lastTicks: [(user: UInt32, system: UInt32, idle: UInt32, nice: UInt32)] = []
    private var lastCPUSample: UInt64 = 0
    private var lastCPU = (user: 0.0, system: 0.0)
    private var lastProcTimes: [pid_t: Double] = [:]
    private var lastProcSample: UInt64 = 0
    private var lastProcRows: [ProcessRow] = []
    /// Deltas over less than this are too noisy to show (an extra refresh right after a timed one).
    private static let minimumInterval = 1.0e9      // ns
    /// Deltas over more than this are stale (the details window was closed for a while).
    private static let maximumProcessInterval = 5.0e9
    private let ticksToNanos: Double
    private let pageSize = UInt64(vm_kernel_page_size)
    private let sensorReader = SensorReader()

    /// macOS cuts process names at 32 characters, so match on prefixes.
    private static let friendlyNames: [(prefix: String, name: String)] = [
        ("com.apple.Virtualization.Virtua", "Virtual machine (Docker, VMs)"),
        ("com.apple.WebKit.WebContent", "Web page (WebKit)"),
        ("com.apple.WebKit.GPU", "WebKit GPU"),
        ("com.apple.WebKit.Networking", "WebKit networking"),
    ]

    private static func friendlyName(_ raw: String) -> String {
        friendlyNames.first { raw.hasPrefix($0.prefix) }?.name ?? raw
    }

    init() {
        var tb = mach_timebase_info()
        mach_timebase_info(&tb)
        ticksToNanos = Double(tb.numer) / Double(tb.denom)
    }

    func sample(includeProcesses: Bool) -> Snapshot {
        var s = Snapshot()
        readCPU(into: &s)
        readMemory(into: &s)
        s.swapUsed = readSwap()
        s.pressure = readPressure()
        s.thermal = ProcessInfo.processInfo.thermalState
        s.sensors = sensorReader.read()
        var load = [Double](repeating: 0, count: 3)
        getloadavg(&load, 3)
        s.load = load
        if includeProcesses { s.processes = readProcesses() }
        return s
    }

    // MARK: CPU — per-core tick counters, diffed between samples

    private func readCPU(into s: inout Snapshot) {
        var cpuCount: natural_t = 0
        var info: processor_info_array_t?
        var infoCount: mach_msg_type_number_t = 0
        guard host_processor_info(mach_host_self(), PROCESSOR_CPU_LOAD_INFO, &cpuCount, &info, &infoCount) == KERN_SUCCESS,
              let info else { return }
        defer {
            vm_deallocate(mach_task_self_, vm_address_t(UInt(bitPattern: info)),
                          vm_size_t(Int(infoCount) * MemoryLayout<integer_t>.stride))
        }
        let now = mach_absolute_time()
        if lastCPUSample != 0, Double(now - lastCPUSample) * ticksToNanos < Self.minimumInterval {
            s.cpuUser = lastCPU.user           // too soon after the last sample: keep its reading
            s.cpuSystem = lastCPU.system
            return
        }
        let stride = Int(CPU_STATE_MAX)
        var current: [(user: UInt32, system: UInt32, idle: UInt32, nice: UInt32)] = []
        current.reserveCapacity(Int(cpuCount))
        for cpu in 0..<Int(cpuCount) {
            let base = cpu * stride
            current.append((UInt32(bitPattern: info[base + Int(CPU_STATE_USER)]),
                            UInt32(bitPattern: info[base + Int(CPU_STATE_SYSTEM)]),
                            UInt32(bitPattern: info[base + Int(CPU_STATE_IDLE)]),
                            UInt32(bitPattern: info[base + Int(CPU_STATE_NICE)])))
        }
        if lastTicks.count == current.count {
            // Diff each core on its own; &- handles a 32-bit counter wrapping between samples.
            var du = 0.0, ds = 0.0, di = 0.0
            for (old, new) in zip(lastTicks, current) {
                du += Double(new.user &- old.user) + Double(new.nice &- old.nice)
                ds += Double(new.system &- old.system)
                di += Double(new.idle &- old.idle)
            }
            let total = du + ds + di
            if total > 0 {
                s.cpuUser = du / total * 100
                s.cpuSystem = ds / total * 100
            }
        }
        lastTicks = current
        lastCPUSample = now
        lastCPU = (s.cpuUser, s.cpuSystem)
    }

    // MARK: Memory — the same categories Activity Monitor uses

    private func readMemory(into s: inout Snapshot) {
        var stats = vm_statistics64()
        var count = mach_msg_type_number_t(MemoryLayout<vm_statistics64>.size / MemoryLayout<integer_t>.size)
        let result = withUnsafeMutablePointer(to: &stats) {
            $0.withMemoryRebound(to: integer_t.self, capacity: Int(count)) {
                host_statistics64(mach_host_self(), HOST_VM_INFO64, $0, &count)
            }
        }
        guard result == KERN_SUCCESS else { return }
        let anonymous = UInt64(stats.internal_page_count)
        let purgeable = UInt64(stats.purgeable_count)
        s.memApp = (anonymous > purgeable ? anonymous - purgeable : 0) * pageSize
        s.memWired = UInt64(stats.wire_count) * pageSize
        s.memCompressed = UInt64(stats.compressor_page_count) * pageSize
        s.memCached = (UInt64(stats.external_page_count) + purgeable) * pageSize
    }

    private func readSwap() -> UInt64 {
        var usage = xsw_usage()
        var size = MemoryLayout<xsw_usage>.size
        guard sysctlbyname("vm.swapusage", &usage, &size, nil, 0) == 0 else { return 0 }
        return usage.xsu_used
    }

    private func readPressure() -> Int32 {
        var level: Int32 = 1
        var size = MemoryLayout<Int32>.size
        guard sysctlbyname("kern.memorystatus_vm_pressure_level", &level, &size, nil, 0) == 0 else { return 1 }
        return level
    }

    // MARK: Processes — the user's own processes (system ones need admin rights)

    private func readProcesses() -> [ProcessRow] {
        let now = mach_absolute_time()
        let estimate = proc_listallpids(nil, 0)
        guard estimate > 0 else { return [] }
        var pids = [pid_t](repeating: 0, count: Int(estimate) + 64)
        let found = Int(proc_listallpids(&pids, Int32(pids.count * MemoryLayout<pid_t>.size)))
        var elapsed = lastProcSample == 0 ? 0 : Double(now - lastProcSample) * ticksToNanos
        if elapsed > 0 && elapsed < Self.minimumInterval { return lastProcRows }   // too soon: keep the last list
        if elapsed > Self.maximumProcessInterval { elapsed = 0 }                     // stale: start a fresh delta

        var times: [pid_t: Double] = [:]
        var merged: [String: (cpu: Double, memory: UInt64, count: Int)] = [:]
        var nameBuffer = [CChar](repeating: 0, count: 256)
        let infoSize = Int32(MemoryLayout<proc_taskinfo>.size)

        for pid in pids.prefix(max(0, found)) where pid > 0 {
            var task = proc_taskinfo()
            guard proc_pidinfo(pid, PROC_PIDTASKINFO, 0, &task, infoSize) == infoSize else { continue }
            let cpuTime = Double(task.pti_total_user + task.pti_total_system) * ticksToNanos
            times[pid] = cpuTime
            var percent = 0.0
            if elapsed > 0, let previous = lastProcTimes[pid], cpuTime >= previous {
                percent = (cpuTime - previous) / elapsed * 100
            }

            var usage = rusage_info_v4()
            let ok = withUnsafeMutablePointer(to: &usage) { pointer in
                pointer.withMemoryRebound(to: rusage_info_t?.self, capacity: 1) {
                    proc_pid_rusage(pid, RUSAGE_INFO_V4, $0)
                }
            }
            let memory = ok == 0 ? usage.ri_phys_footprint : task.pti_resident_size

            let length = proc_name(pid, &nameBuffer, UInt32(nameBuffer.count))
            let raw = length > 0 ? String(cString: nameBuffer) : "pid \(pid)"
            let name = Sampler.friendlyName(raw)

            let current = merged[name] ?? (0, 0, 0)
            merged[name] = (current.cpu + percent, current.memory + memory, current.count + 1)
        }
        lastProcTimes = times
        lastProcSample = now
        lastProcRows = merged.map { ProcessRow(name: $0.key, cpu: $0.value.cpu, memory: $0.value.memory, count: $0.value.count) }
        return lastProcRows
    }

    // MARK: Machine description for the details header

    static func machineDescription() -> String {
        func string(_ key: String) -> String? {
            var size = 0
            guard sysctlbyname(key, nil, &size, nil, 0) == 0, size > 0 else { return nil }
            var buffer = [CChar](repeating: 0, count: size)
            guard sysctlbyname(key, &buffer, &size, nil, 0) == 0 else { return nil }
            return String(cString: buffer)
        }
        let chip = string("machdep.cpu.brand_string") ?? "Mac"
        let cores = ProcessInfo.processInfo.processorCount
        let gb = Int((Double(ProcessInfo.processInfo.physicalMemory) / 1_073_741_824).rounded())
        return "\(chip) · \(cores) cores · \(gb) GB"
    }
}
