using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace AoE4MapCLI.BridgeHost
{
    internal sealed partial class ScenarioCommands
    {
        private object ExportScenarioMinimap(string input, string output)
        {
            string outputDir = Path.GetDirectoryName(output);
            string work = Path.Combine(Path.GetDirectoryName(outputDir), ".aoe4-preview-" + Guid.NewGuid().ToString("N"));
            string copy = Path.Combine(work, "source"), results = Path.Combine(work, "images");
            string image = Path.Combine(results, Path.GetFileName(output));
            Directory.CreateDirectory(copy);
            Directory.CreateDirectory(results);
            try
            {
                enterStage("Preview.CopySource");
                CopyBundle(Path.GetDirectoryName(input), copy);
                using (var scene = Open(Path.Combine(copy, Path.GetFileName(input))))
                using ((IDisposable)proxy.GetMethod("CreateEditContext", Type.EmptyTypes).Invoke(scene, null))
                using (var camera = (IDisposable)Activator.CreateInstance(TypeOf("Essence.Editor.Bridge.Rendering.CameraOperatorProxy")))
                {
                    var start = proxy.GetMethod("EditorStartFrame");
                    var update = proxy.GetMethod("Update", new[] { typeof(float) });
                    var render = proxy.GetMethods().Single(method => method.Name == "Render" && method.GetParameters().Length == 3);
                    var end = proxy.GetMethod("EditorEndFrame");
                    Set(scene, "ViewportWidth", 512);
                    Set(scene, "ViewportHeight", 512);
                    void Frame()
                    {
                        start.Invoke(scene, null);
                        try
                        {
                            update.Invoke(scene, new object[] { 0f });
                            render.Invoke(scene, new object[] { camera, null, null });
                        }
                        finally { end.Invoke(scene, null); }
                    }
                    enterStage("Preview.RenderInitialFrame");
                    Frame();
                    var blueprint = TypeOf(Blueprints + "ScenarioBlueprint");
                    string nativeName = (string)blueprint.GetMethod("GetMinimapFileName").Invoke(null, new[] { Get(scene, "FileName") });
                    string expected = Path.Combine(copy, Path.GetFileName(nativeName));
                    // Ignore an inherited preview: only newly rendered pixels may be published.
                    if (File.Exists(expected)) File.Move(expected, Path.Combine(work, "previous-minimap.tga"));
                    enterStage("ScenarioProxy.SaveMinimap");
                    if (!(bool)proxy.GetMethod("SaveMinimap").Invoke(scene, null))
                        throw new IOException("Native SaveMinimap returned false.");
                    enterStage("Preview.RenderPendingFrames");
                    for (int i = 0; !File.Exists(expected) && i < 60; i++) Frame();
                    if (!File.Exists(expected)) throw new TimeoutException("Native minimap was accepted, but no image was generated in 60 render frames.");
                    File.Copy(expected, image);
                }
                enterStage("Preview.VerifyImage");
                int width, height;
                string sha256;
                using (var stream = File.OpenRead(image))
                using (var reader = new BinaryReader(stream))
                {
                    var header = reader.ReadBytes(18);
                    if (header.Length != 18 || header[1] != 0 || header[2] != 2 || (header[16] != 24 && header[16] != 32))
                        throw new IOException("Expected a native uncompressed true-color TGA.");
                    width = header[12] | (header[13] << 8);
                    height = header[14] | (header[15] << 8);
                    int offset = 18 + header[0], stride = header[16] / 8;
                    long pixelCount = (long)width * height;
                    if (width == 0 || height == 0 || pixelCount > 16777216 || stream.Length < offset + pixelCount * stride)
                        throw new IOException("Native minimap TGA has invalid dimensions or incomplete pixels.");
                    stream.Position = offset;
                    var pixels = reader.ReadBytes(checked((int)pixelCount * stride));
                    bool varied = false;
                    for (int i = stride; i < pixels.Length; i += stride)
                        if (pixels[i] != pixels[0] || pixels[i+1] != pixels[1] || pixels[i+2] != pixels[2]) { varied = true; break; }
                    if (!varied) throw new IOException("Native minimap image has uniform color.");
                    stream.Position = 0;
                    using (var hash = SHA256.Create()) sha256 = BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
                }
                enterStage("Preview.Publish");
                Directory.Move(results, outputDir);
                try { Directory.Delete(work, true); }
                catch (IOException error) { log("Could not clean preview staging: " + error.Message); }
                catch (UnauthorizedAccessException error) { log("Could not clean preview staging: " + error.Message); }
                return new { ok = true, path = output, width, height, sha256, format = "tga", origin = "native-editor-renderer",
                    editorViewportVerified = false, gamePackageVerified = false };
            }
            catch { log("Preview diagnostic files kept at " + work); throw; }
        }
    }
}
