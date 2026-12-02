import Foundation
import IOKit

/// Which temperature drives the menu bar number and the centre dot. The person picks it.
enum TempSource: String, CaseIterable {
    case chip, gpu, body, ssd

    var title: String {
        switch self {
        case .chip: return "Chip (CPU)"
        case .gpu: return "Graphics (GPU)"
        case .body: return "Body (under the palm rest)"
        case .ssd: return "SSD"
        }
    }
    var short: String {
        switch self {
        case .chip: return "CPU"
        case .gpu: return "GPU"
        case .body: return "Body"
        case .ssd: return "SSD"
        }
    }
    /// °C at which the reading turns blue (warm) and red (hot).
    var thresholds: (warm: Double, hot: Double) {
        switch self {
        case .chip, .gpu: return (80, 95)
        case .body: return (40, 45)
        case .ssd: return (60, 70)
        }
    }
    func level(_ celsius: Double) -> Level {
        celsius >= thresholds.hot ? .hot : celsius >= thresholds.warm ? .warm : .ok
    }
    /// Only the GPU reading needs macmon; the others come from macOS's own sensor service.
    var needsMacmon: Bool { self == .gpu }
}

/// Temperatures macOS shares with any app, no admin rights and no helper: chip dies, the battery
/// (which sits under the palm rest, so it tracks how warm the case feels) and the SSD.
/// Uses the IOHIDEventSystem sensor service. Its functions are private, so they are looked up at
/// run time: if a future macOS removes one, temperatures disappear instead of the app failing to launch.
final class SensorReader {
    struct Reading {
        var chip: Double?
        var body: Double?
        var ssd: Double?
    }

    private let api = HIDSensorAPI.load()
    private lazy var client: CFTypeRef? = {
        guard let api, let client = api.clientCreate(kCFAllocatorDefault)?.takeRetainedValue() else { return nil }
        // Apple vendor page 0xff00, usage 5 = temperature sensors.
        api.setMatching(client, ["PrimaryUsagePage": 0xff00, "PrimaryUsage": 5] as CFDictionary)
        return client
    }()
    /// Sensors we use, looked up once and again whenever they stop answering (after sleep, for example).
    private var sensors: [(name: String, service: CFTypeRef)] = []

    private func lookUpSensors() -> [(name: String, service: CFTypeRef)] {
        guard let api, let client,
              let services = api.copyServices(client)?.takeRetainedValue() as? [CFTypeRef]
        else { return [] }
        return services.compactMap { service in
            guard let name = api.copyProperty(service, "Product" as CFString)?.takeRetainedValue() as? String,
                  name.hasPrefix("PMU tdie") || name.hasPrefix("gas gauge battery") || name.hasPrefix("NAND")
            else { return nil }
            return (name, service)
        }
    }

    func read() -> Reading {
        guard let api else { return Reading() }
        if sensors.isEmpty { sensors = lookUpSensors() }
        var reading = readOnce(api)
        if reading.chip == nil && reading.body == nil && reading.ssd == nil && !sensors.isEmpty {
            sensors = lookUpSensors()           // the services were re-created; refresh our handles
            reading = readOnce(api)
        }
        return reading
    }

    private func readOnce(_ api: HIDSensorAPI) -> Reading {
        var chip: [Double] = [], body: [Double] = [], ssd: [Double] = []
        for (name, service) in sensors {
            guard let event = api.copyEvent(service, Self.temperatureEvent, 0, 0)?.takeRetainedValue() else { continue }
            let c = api.floatValue(event, Self.temperatureField)
            guard c > 0, c < 150 else { continue }     // unused channels report large negative numbers
            if name.hasPrefix("PMU tdie") { chip.append(c) }
            else if name.hasPrefix("gas gauge battery") { body.append(c) }
            else if name.hasPrefix("NAND") { ssd.append(c) }
        }
        return Reading(chip: chip.max(), body: Self.average(body), ssd: ssd.max())
    }

    private static func average(_ values: [Double]) -> Double? {
        values.isEmpty ? nil : values.reduce(0, +) / Double(values.count)
    }

    private static let temperatureEvent: Int64 = 15            // kIOHIDEventTypeTemperature
    private static let temperatureField: Int32 = 15 << 16      // IOHIDEventFieldBase(kIOHIDEventTypeTemperature)
}

/// The private IOKit functions (also used by macmon, Stats and iStatistica), resolved with dlsym as C
/// functions. nil when any of them is missing.
private struct HIDSensorAPI {
    typealias ClientCreate = @convention(c) (CFAllocator?) -> Unmanaged<CFTypeRef>?
    typealias SetMatching = @convention(c) (CFTypeRef, CFDictionary) -> Void
    typealias CopyServices = @convention(c) (CFTypeRef) -> Unmanaged<CFArray>?
    typealias CopyProperty = @convention(c) (CFTypeRef, CFString) -> Unmanaged<CFTypeRef>?
    typealias CopyEvent = @convention(c) (CFTypeRef, Int64, Int32, Int64) -> Unmanaged<CFTypeRef>?
    typealias FloatValue = @convention(c) (CFTypeRef, Int32) -> Double

    let clientCreate: ClientCreate
    let setMatching: SetMatching
    let copyServices: CopyServices
    let copyProperty: CopyProperty
    let copyEvent: CopyEvent
    let floatValue: FloatValue

    static func load() -> HIDSensorAPI? {
        guard let iokit = dlopen("/System/Library/Frameworks/IOKit.framework/IOKit", RTLD_LAZY) else { return nil }
        func symbol<T>(_ name: String, _: T.Type) -> T? {
            guard let pointer = dlsym(iokit, name) else { return nil }
            return unsafeBitCast(pointer, to: T.self)
        }
        guard let a = symbol("IOHIDEventSystemClientCreate", ClientCreate.self),
              let b = symbol("IOHIDEventSystemClientSetMatching", SetMatching.self),
              let c = symbol("IOHIDEventSystemClientCopyServices", CopyServices.self),
              let d = symbol("IOHIDServiceClientCopyProperty", CopyProperty.self),
              let e = symbol("IOHIDServiceClientCopyEvent", CopyEvent.self),
              let f = symbol("IOHIDEventGetFloatValue", FloatValue.self)
        else { return nil }
        return HIDSensorAPI(clientCreate: a, setMatching: b, copyServices: c, copyProperty: d, copyEvent: e, floatValue: f)
    }
}
