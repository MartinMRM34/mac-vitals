// Draws the app icon (two 270° rings on a dark rounded square) at every size macOS wants,
// then iconutil turns the set into Resources/AppIcon.icns.
import AppKit

func draw(_ px: Int) -> Data {
    let s = CGFloat(px)
    let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: px, pixelsHigh: px, bitsPerSample: 8,
                               samplesPerPixel: 4, hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB,
                               bytesPerRow: 0, bitsPerPixel: 0)!
    NSGraphicsContext.saveGraphicsState()
    NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
    let k = s / 1024
    // macOS icon grid: 824 pt body centred in 1024 with a continuous-corner radius of ~185
    let body = NSRect(x: 100 * k, y: 100 * k, width: 824 * k, height: 824 * k)
    let shape = NSBezierPath(roundedRect: body, xRadius: 185 * k, yRadius: 185 * k)
    NSGradient(colors: [NSColor(srgbRed: 0.13, green: 0.15, blue: 0.20, alpha: 1),
                        NSColor(srgbRed: 0.04, green: 0.05, blue: 0.08, alpha: 1)])!.draw(in: shape, angle: -90)
    NSColor(white: 1, alpha: 0.08).setStroke(); shape.lineWidth = 3 * k; shape.stroke()

    let c = NSPoint(x: 512 * k, y: 512 * k)
    func arc(_ r: CGFloat, _ fraction: CGFloat, _ color: NSColor, _ w: CGFloat) {
        let p = NSBezierPath()
        p.appendArc(withCenter: c, radius: r * k, startAngle: 225, endAngle: 225 - 270 * fraction, clockwise: true)
        p.lineWidth = w * k; p.lineCapStyle = .round; color.setStroke(); p.stroke()
    }
    arc(270, 1, NSColor(white: 1, alpha: 0.10), 74)
    arc(160, 1, NSColor(white: 1, alpha: 0.10), 74)
    arc(270, 0.62, NSColor(srgbRed: 0.66, green: 0.67, blue: 1.0, alpha: 1), 74)
    arc(160, 0.46, NSColor(srgbRed: 0.31, green: 0.88, blue: 0.79, alpha: 1), 74)
    NSColor(srgbRed: 0.30, green: 0.76, blue: 0.48, alpha: 0.28).setFill()
    NSBezierPath(ovalIn: NSRect(x: c.x - 52 * k, y: c.y - 52 * k, width: 104 * k, height: 104 * k)).fill()
    NSColor(srgbRed: 0.30, green: 0.76, blue: 0.48, alpha: 1).setFill()
    NSBezierPath(ovalIn: NSRect(x: c.x - 30 * k, y: c.y - 30 * k, width: 60 * k, height: 60 * k)).fill()
    NSGraphicsContext.restoreGraphicsState()
    return rep.representation(using: .png, properties: [:])!
}

let out = URL(fileURLWithPath: CommandLine.arguments[1], isDirectory: true)
try? FileManager.default.createDirectory(at: out, withIntermediateDirectories: true)
for (name, px) in [("16x16", 16), ("16x16@2x", 32), ("32x32", 32), ("32x32@2x", 64), ("128x128", 128),
                   ("128x128@2x", 256), ("256x256", 256), ("256x256@2x", 512), ("512x512", 512), ("512x512@2x", 1024)] {
    try! draw(px).write(to: out.appendingPathComponent("icon_\(name).png"))
}
