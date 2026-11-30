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
/// Uses the IOHIDEventSystem sensor service, the same one Activity-style monitors read.
final class SensorReader {
    struct Reading {
        var chip: Double?
        var body: Double?
        var ssd: Double?
    }

    private let client: AnyObject? = {
        let client = IOHIDEventSystemClientCreate(kCFAllocatorDefault)?.takeRetainedValue()
        if let client {
            // Apple vendor page 0xff00, usage 5 = temperature sensors.
            _ = IOHIDEventSystemClientSetMatching(client, ["PrimaryUsagePage": 0xff00, "PrimaryUsage": 5] as CFDictionary)
        }
        return client
    }()

    /// name → service, looked up once (the sensor set does not change while the Mac is running).
    private lazy var sensors: [(name: String, service: AnyObject)] = {
        guard let client,
              let services = IOHIDEventSystemClientCopyServices(client)?.takeRetainedValue() as? [AnyObject]
        else { return [] }
        return services.compactMap { service in
            guard let name = IOHIDServiceClientCopyProperty(service, "Product" as CFString)?.takeRetainedValue() as? String,
                  name.hasPrefix("PMU tdie") || name.hasPrefix("gas gauge battery") || name.hasPrefix("NAND")
            else { return nil }
            return (name, service)
        }
    }()

    func read() -> Reading {
        var chip: [Double] = [], body: [Double] = [], ssd: [Double] = []
        for (name, service) in sensors {
            guard let event = IOHIDServiceClientCopyEvent(service, Self.temperatureEvent, 0, 0)?.takeRetainedValue()
            else { continue }
            let c = IOHIDEventGetFloatValue(event, Self.temperatureField)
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

// Private but long-stable IOKit symbols (used by macmon, Stats, iStatistica). Declared here because
// the SDK does not publish headers for them.
@_silgen_name("IOHIDEventSystemClientCreate")
private func IOHIDEventSystemClientCreate(_ allocator: CFAllocator?) -> Unmanaged<AnyObject>?
@_silgen_name("IOHIDEventSystemClientSetMatching")
private func IOHIDEventSystemClientSetMatching(_ client: AnyObject, _ matching: CFDictionary) -> Int32
@_silgen_name("IOHIDEventSystemClientCopyServices")
private func IOHIDEventSystemClientCopyServices(_ client: AnyObject) -> Unmanaged<CFArray>?
@_silgen_name("IOHIDServiceClientCopyProperty")
private func IOHIDServiceClientCopyProperty(_ service: AnyObject, _ key: CFString) -> Unmanaged<AnyObject>?
@_silgen_name("IOHIDServiceClientCopyEvent")
private func IOHIDServiceClientCopyEvent(_ service: AnyObject, _ type: Int64, _ options: Int32, _ timestamp: Int64) -> Unmanaged<AnyObject>?
@_silgen_name("IOHIDEventGetFloatValue")
private func IOHIDEventGetFloatValue(_ event: AnyObject, _ field: Int32) -> Double
