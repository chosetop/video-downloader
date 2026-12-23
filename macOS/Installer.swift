// Render Finder's background at 1x and 2x. Finder draws the icons and filenames.
import AppKit

let output = URL(fileURLWithPath: CommandLine.arguments[1])
let width = 660, height = 480
let bounds = NSRect(x: 0, y: 0, width: width, height: height)
let ink = NSColor(srgbRed: 0.18, green: 0.14, blue: 0.12, alpha: 1)
let drawing = """
<svg xmlns="http://www.w3.org/2000/svg" width="660" height="480" viewBox="0 0 660 480">
  <path fill="#fffaee" d="M0 0H660V480H0Z"/>
  <path fill="#ade2fa" d="M0 0H660V133H0Z"/>
  <g stroke="#59483a" stroke-width="1.6" stroke-linejoin="round">
    <path fill="#fffceb" d="M337 38q4-10 13-8c2-20 31-23 38-4q10-4 15 7q9-3 13 5ZM618 49q3-11 13-8c3-19 29-18 34-3v11Z"/>
    <path fill="#a2d7a4" d="M-3 120Q65 103 167 125T387 111Q449 85 534 106T664 92V136H-3Z"/>
    <path fill="#c9df78" d="M-3 123Q54 109 156 126Q250 142 394 115T665 110V136H-3Z"/>
    <path fill="#ffdb93" d="M302 134C363 111 488 104 666 115V134Z"/>
  </g>
  <path fill="#fffaf4" stroke="#39281e" stroke-width="2" d="M-1 132H661V144H-1Z"/>
  <g transform="translate(5 138) skewX(-30)" stroke-width="10" stroke-dasharray="14 42">
    <path d="M0 0H666" stroke="#f46139"/>
    <path d="M28 0H666" stroke="#3163c2"/>
  </g>
  <path fill="#fff0cc" d="M0 298H660V480H0Z"/>
  <path stroke="#b19065" stroke-width="1.5" stroke-dasharray="6 5" d="M0 298H660"/>
  <g stroke="#34251c" stroke-width="3" stroke-linejoin="round" stroke-linecap="round">
    <path fill="#39281e" d="M293 202H346V188L378 213L346 238V224H293Z"/>
    <path fill="#ffca39" d="M293 199H346V185L378 210L346 235V221H293Z"/>
    <path fill="none" d="M268 201H281M253 210H275M270 219H281"/>
    <path fill="none" stroke="#fff0ae" d="M300 205H349"/>
  </g>
</svg>
"""
let artwork = NSImage(data: Data(drawing.utf8))!
let logo = NSImage(contentsOfFile: "Resources/PiCode-dark.png")!
let cat = NSImage(contentsOfFile: "Interface/cat.webp")!

func label(_ text: String, _ x: CGFloat, _ y: CGFloat, _ size: CGFloat, _ weight: NSFont.Weight) {
    let font = NSFont.systemFont(ofSize: size, weight: weight)
    let rounded = font.fontDescriptor.withDesign(.rounded).flatMap { NSFont(descriptor: $0, size: size) }
    (text as NSString).draw(at: NSPoint(x: x, y: y), withAttributes: [.font: rounded ?? font, .foregroundColor: ink])
}

for scale in [1, 2] {
    let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: width * scale, pixelsHigh: height * scale,
        bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB,
        bytesPerRow: 0, bitsPerPixel: 0)!
    rep.size = bounds.size
    NSGraphicsContext.saveGraphicsState()
    let context = NSGraphicsContext(bitmapImageRep: rep)!.cgContext
    context.translateBy(x: 0, y: bounds.height)
    context.scaleBy(x: 1, y: -1)
    NSGraphicsContext.current = NSGraphicsContext(cgContext: context, flipped: true)
    NSGraphicsContext.current?.imageInterpolation = .high
    artwork.draw(in: bounds, from: .zero, operation: .copy, fraction: 1, respectFlipped: true, hints: nil)
    logo.draw(in: NSRect(x: 30, y: 12, width: 119, height: 36), from: .zero, operation: .sourceOver,
              fraction: 1, respectFlipped: true, hints: nil)
    cat.draw(in: NSRect(x: 450, y: 4, width: 168, height: 126), from: .zero, operation: .sourceOver,
             fraction: 1, respectFlipped: true, hints: nil)
    label("将视频下载器拖入「应用程序」", 34, 51, 23, .bold)
    label("Drag Video Downloader to Applications.", 35, 83, 15, .semibold)
    label("首次安装或缺少下载工具？", 232, 319, 18, .bold)
    label("双击左侧的「Install 安装」，自动安装应用和下载工具。", 232, 349, 14, .medium)
    label("First time? Double-click Install to set up the app", 232, 380, 14, .medium)
    label("and its download tools.", 232, 399, 14, .medium)
    NSGraphicsContext.restoreGraphicsState()
    let name = scale == 1 ? "Installer.png" : "Installer@2x.png"
    try rep.representation(using: .png, properties: [:])!.write(to: output.appendingPathComponent(name))
}

// Give the setup script the same parcel stamp as the Cat Express interface.
let icons = try JSONDecoder().decode([String: String].self, from: Data(contentsOf: URL(fileURLWithPath: "Interface/icons.json")))
let stamp = """
<svg xmlns="http://www.w3.org/2000/svg" width="256" height="256" viewBox="0 0 96 96">
  <g transform="rotate(-6 48 48)" stroke="#33251d" stroke-width="2">
    <rect x="8" y="17" width="83" height="68" rx="6" fill="#33251d"/>
    <rect x="6" y="14" width="83" height="68" rx="6" fill="white"/>
    <rect x="12" y="20" width="71" height="56" rx="2" stroke="none" fill="#ffda78"/>
    <rect x="16" y="24" width="63" height="48" rx="2" stroke="#ae721f" stroke-width="1" stroke-dasharray="4 4" fill="none"/>
    <g transform="translate(30 30) scale(1.5)" fill="none" stroke="#563410" stroke-linecap="round" stroke-linejoin="round">
      \(icons["package"]!)
    </g>
  </g>
</svg>
"""
if let icon = NSImage(data: Data(stamp.utf8)) {
    NSWorkspace.shared.setIcon(icon, forFile: CommandLine.arguments[2], options: .exclude10_4ElementsIconCreationOption)
}
