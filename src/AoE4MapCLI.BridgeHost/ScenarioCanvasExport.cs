using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Windows.Media.Imaging;

namespace AoE4MapCLI.BridgeHost
{
    internal sealed partial class EditPlan
    {
        internal sealed class CanvasImport : Operation
        {
            internal string Canvas, Image;
        }
    }

    internal sealed partial class ScenarioCommands
    {
        private static readonly Dictionary<string, string> ImageCanvases = new Dictionary<string, string> {
            ["colour"] = "ColourMap", ["snow"] = "SnowDepthMap", ["interactivity"] = "InteractivityMap",
            ["land"] = "LandHeightMap", ["water"] = "WaterHeightMap", ["flow"] = "WaterFlowMap", ["foam"] = "WaterFlowMap"
        };

        private object ImageCanvas(object scene, string name)
        {
            var terrain = GetComponent(scene, TypeOf(Blueprints + "TerrainBlueprintComponent"));
            return terrain.GetType().GetMethod("GetComponent", new[] { typeof(Type) })
                .Invoke(terrain, new object[] { TypeOf(Blueprints + ImageCanvases[name] + "BlueprintComponent") })
                ?? throw new ArgumentException("Missing canvas: " + name);
        }

        private static void TransferImage(object canvas, string name, string path, bool import)
        {
            string method = (import ? "Import" : "Export") + (name == "foam" ? "FoamMask" : name == "flow" ? "FlowMap" : "");
            if (!(bool)canvas.GetType().GetMethod(method, new[] { typeof(string) }).Invoke(canvas, new object[] { path }))
                throw new IOException($"Bridge rejected {method} on {name}.");
        }

        private static BitmapFrame DecodePng(Stream stream) => new PngBitmapDecoder(stream,
            BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames.Single();

        private static string PixelHash(BitmapFrame frame)
        {
            int stride = checked((frame.PixelWidth * frame.Format.BitsPerPixel + 7) / 8);
            var pixels = new byte[checked(stride * frame.PixelHeight)];
            frame.CopyPixels(pixels, stride, 0);
            using (var hash = SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(pixels)).Replace("-", "").ToLowerInvariant();
        }

        private static string NativeHash(object canvas, string name)
        {
            string path = Path.Combine(Path.GetTempPath(), "aoe4-" + Guid.NewGuid().ToString("N") + ".png");
            try
            {
                TransferImage(canvas, name, path, false);
                using (var stream = File.OpenRead(path)) return PixelHash(DecodePng(stream));
            }
            finally { if (File.Exists(path)) File.Delete(path); }
        }

        private Change PrepareImportCanvas(object scene, EditPlan.CanvasImport op)
        {
            object canvas = ImageCanvas(scene, op.Canvas);
            if ((bool)Get(canvas, "IsReadOnly") || (bool)Get(canvas, "IsLocked")) throw new ArgumentException("Protected canvas: " + op.Canvas);
            int width = Convert.ToInt32(Get(canvas, "Width")), height = Convert.ToInt32(Get(canvas, "Height"));
            string format = op.Canvas == "flow" || op.Canvas == "colour" ? "Bgra32" : op.Canvas == "snow" ? "Gray16" : "Gray8";
            byte[] bytes;
            using (var file = File.OpenRead(op.Image))
            using (var reader = new BinaryReader(file))
            {
                if (file.Length > 32 * 1024 * 1024) throw new ArgumentException("Canvas image exceeds 32 MiB.");
                bytes = reader.ReadBytes((int)file.Length);
            }
            if (bytes.Length < 33 || ReadBigEndian(bytes, 16) != width || ReadBigEndian(bytes, 20) != height)
                throw new ArgumentException($"Expected {width}x{height} {format} for {op.Canvas}.");
            string source;
            using (var stream = new MemoryStream(bytes, false))
            {
                var frame = DecodePng(stream);
                if (frame.PixelWidth != width || frame.PixelHeight != height || frame.Format.ToString() != format)
                    throw new ArgumentException($"Expected {width}x{height} {format} for {op.Canvas}.");
                source = PixelHash(frame);
            }
            return new Change {
                Preview = new { op = "importCanvas", canvas = op.Canvas, image = op.Image, width, height, format, pixelSha256 = source },
                Write = () => {
                    string path = Path.Combine(Path.GetTempPath(), "aoe4-" + Guid.NewGuid().ToString("N") + ".png");
                    try
                    {
                        using (var f = new FileStream(path, FileMode.CreateNew, FileAccess.Write)) f.Write(bytes, 0, bytes.Length);
                        using var context = (IDisposable)proxy.GetMethod("CreateEditContext", Type.EmptyTypes).Invoke(scene, null);
                        canvas.GetType().GetMethod("EditBegin").Invoke(canvas, null);
                        try { TransferImage(canvas, op.Canvas, path, true); }
                        finally
                        {
                            var undo = new object[2];
                            canvas.GetType().GetMethod("EditEnd").Invoke(canvas, undo);
                            foreach (var item in undo.OfType<IDisposable>()) item.Dispose();
                        }
                        var owner = TypeOf(Blueprints + "BlueprintExtensions").GetMethod("FindOwner").Invoke(null, new[] { canvas });
                        Set(owner, "IsModified", true);
                    }
                    finally { if (File.Exists(path)) File.Delete(path); }
                },
                Verify = reopened => {
                    if (NativeHash(ImageCanvas(reopened, op.Canvas), op.Canvas) != source)
                        throw new IOException("Imported pixels changed on reopen: " + op.Canvas);
                }
            };
        }

        private object ExportCanvases(string input, string output, string query)
        {
            var names = query == null ? ImageCanvases.Keys.ToArray() : query.Split(',');
            if (names.Distinct().Count() != names.Length || names.Any(name => !ImageCanvases.ContainsKey(name)))
                throw new ArgumentException("Expected distinct canvas names: " + String.Join(",", ImageCanvases.Keys));
            var staging = Path.Combine(Path.GetDirectoryName(output), ".aoe4-canvases-" + Guid.NewGuid().ToString("N"));
            var images = new List<object>();
            Directory.CreateDirectory(staging);
            try
            {
                using (var scene = Open(input))
                {
                    foreach (string name in names)
                    {
                        enterStage("Canvas.Export." + name);
                        object canvas = ImageCanvas(scene, name);
                        string file = name + ".png", path = Path.Combine(staging, file);
                        // Use the same short native path as ReadFlowPixels; final directories may contain Unicode.
                        string scratch = Path.Combine(Path.GetTempPath(), "aoe4-" + Guid.NewGuid().ToString("N") + ".png");
                        try
                        {
                            TransferImage(canvas, name, scratch, false);
                            File.Copy(scratch, path);
                        }
                        finally { if (File.Exists(scratch)) File.Delete(scratch); }
                        using (var stream = File.OpenRead(path))
                        using (var hash = SHA256.Create())
                        {
                            var frame = DecodePng(stream);
                            if (frame.PixelWidth != Convert.ToInt32(Get(canvas, "Width")) || frame.PixelHeight != Convert.ToInt32(Get(canvas, "Height")))
                                throw new IOException("Native canvas size mismatch: " + name);
                            stream.Position = 0;
                            images.Add(new { canvas = name, path = Path.Combine(output, file), width = frame.PixelWidth,
                                height = frame.PixelHeight, format = frame.Format.ToString(),
                                sha256 = BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "").ToLowerInvariant() });
                        }
                    }
                }
                Directory.Move(staging, output);
                return new { ok = true, path = output, images };
            }
            catch
            {
                log("Unpublished canvas staging: " + staging);
                throw;
            }
        }
    }
}
