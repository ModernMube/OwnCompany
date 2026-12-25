// Cuts the portraits in src/Assets out of their background for the app.
// Run on a Mac from the repo root: swift tools/cut-faces.swift src/Assets src/OwnCompany.App/Assets/Faces
import AppKit
import CoreImage
import Vision

let args = CommandLine.arguments
let context = CIContext()
for name in try FileManager.default.contentsOfDirectory(atPath: args[1]) where name.hasSuffix(".png") {
    let image = CIImage(contentsOf: URL(fileURLWithPath: args[1] + "/" + name))!
    let handler = VNImageRequestHandler(ciImage: image)
    let request = VNGenerateForegroundInstanceMaskRequest()
    try handler.perform([request])
    let found = request.results!.first!
    let mask = CIImage(cvPixelBuffer: try found.generateScaledMaskForImage(forInstances: found.allInstances, from: handler))
    // the drawings end in an arc at the bottom, so we keep only the part above it
    let size = image.extent
    let keep = CGRect(x: 0, y: size.height * 0.215, width: size.width, height: size.height * 0.785)
    let cut = image.applyingFilter("CIBlendWithMask", parameters: ["inputBackgroundImage": CIImage.empty(), "inputMaskImage": mask])
        .cropped(to: keep)
    let scale = 420 / keep.height
    let small = cut.applyingFilter("CILanczosScaleTransform", parameters: ["inputScale": scale])
    let out = URL(fileURLWithPath: args[2] + "/" + name.lowercased())
    try context.writePNGRepresentation(of: small, to: out, format: .RGBA8, colorSpace: CGColorSpace(name: CGColorSpace.sRGB)!)
    print(name, small.extent.size, found.allInstances.count)
}
