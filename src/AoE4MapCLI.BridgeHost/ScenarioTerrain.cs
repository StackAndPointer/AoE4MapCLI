using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AoE4MapCLI.BridgeHost
{
    internal sealed partial class ScenarioCommands
    {
        private sealed class HeightSample
        {
            public float x { get; set; }
            public float z { get; set; }
            public float height { get; set; }
        }

        private HeightSample[] SampleHeights(object scene, bool water = false, string at = null)
        {
            var terrain = GetComponent(scene, TypeOf(Blueprints + "TerrainBlueprintComponent"));
            if (terrain == null) throw new InvalidOperationException("Scenario has no terrain component.");
            if (at != null)
            {
                if (at.Length > 8192) throw new ArgumentException("Height query exceeds 8192 characters.");
                string[] points = at.Split(';');
                if (points.Length > 64) throw new ArgumentException("Height query supports up to 64 points.");
                return points.Select(point =>
                {
                    var coordinate = ParseHeightPoint(point);
                    return new HeightSample { x = coordinate.x, z = coordinate.z,
                        height = ReadTerrainHeight(terrain, coordinate.x, coordinate.z, water) };
                }).ToArray();
            }
            var bounds = new object[] { null };
            terrain.GetType().GetMethod("GetTerrainExtents").Invoke(terrain, bounds);
            object min = Get(bounds[0], "Min"), max = Get(bounds[0], "Max");
            float left = (float)Get(min, "X"), right = (float)Get(max, "X");
            float top = (float)Get(min, "Y"), bottom = (float)Get(max, "Y");
            var fractions = new[] { 0.125f, 0.3125f, 0.5f, 0.6875f, 0.875f };
            return (from row in fractions from col in fractions
                    let x = left + col * (right - left) let z = top + row * (bottom - top)
                    select new HeightSample { x = x, z = z, height = ReadTerrainHeight(terrain, x, z, water) }).ToArray();
        }

        private static (float x, float z) ParseHeightPoint(string point)
        {
            var axis = point.Split(',');
            var style = System.Globalization.NumberStyles.Float;
            var culture = System.Globalization.CultureInfo.InvariantCulture;
            if (axis.Length != 2 || !Single.TryParse(axis[0], style, culture, out float x) ||
                !Single.TryParse(axis[1], style, culture, out float z) || Math.Abs(x) > 1000000 || Math.Abs(z) > 1000000 ||
                Single.IsNaN(x) || Single.IsNaN(z))
                throw new ArgumentException("Expected --at as finite x,z or x,z;x,z coordinates.");
            return (x, z);
        }

        private object InspectTerrainArea(object scene, string at, float step)
        {
            var corners = at.Split(';');
            if (corners.Length != 2) throw new ArgumentException("Provide exactly two opposite rectangle corners with --at.");
            var min = ParseHeightPoint(corners[0]);
            var max = ParseHeightPoint(corners[1]);
            if (min.x >= max.x || min.z >= max.z)
                throw new ArgumentException("Rectangle requires xMin < xMax and zMin < zMax.");
            double width = (double)max.x - min.x, height = (double)max.z - min.z;
            int nx = (int)Math.Ceiling(width / step) + 1, nz = (int)Math.Ceiling(height / step) + 1;
            if ((long)nx * nz > 20000) throw new ArgumentException("Terrain area exceeds 20000 samples; increase --step or split the area.");
            var terrain = GetComponent(scene, TypeOf(Blueprints + "TerrainBlueprintComponent"));
            if (terrain == null) throw new InvalidOperationException("Scenario has no terrain component.");
            var dx = width / (nx - 1);
            var dz = height / (nz - 1);
            float low = Single.PositiveInfinity, high = Single.NegativeInfinity;
            float minClearance = Single.PositiveInfinity, maxDepth = 0;
            double maxGrade = 0;
            int wet = 0;
            var previous = new float[nx];
            for (int iz = 0; iz < nz; iz++)
            {
                float z = iz == nz - 1 ? max.z : (float)(min.z + iz * dz);
                float left = 0;
                for (int ix = 0; ix < nx; ix++)
                {
                    float x = ix == nx - 1 ? max.x : (float)(min.x + ix * dx);
                    float land = ReadTerrainHeight(terrain, x, z, false);
                    float clearance = land - ReadTerrainHeight(terrain, x, z, true);
                    low = Math.Min(low, land); high = Math.Max(high, land);
                    minClearance = Math.Min(minClearance, clearance); maxDepth = Math.Max(maxDepth, -clearance);
                    if (clearance < 0) wet++;
                    if (ix > 0) maxGrade = Math.Max(maxGrade, Math.Abs(land - left) / dx);
                    if (iz > 0) maxGrade = Math.Max(maxGrade, Math.Abs(land - previous[ix]) / dz);
                    left = previous[ix] = land;
                }
            }
            return new { ok = true, semantic = "terrain-only; not footprint or gameplay validation",
                bounds = new { xMin = min.x, zMin = min.z, xMax = max.x, zMax = max.z }, width, height,
                columns = nx, rows = nz, stepX = dx, stepZ = dz, sampleCount = nx * nz, wetSamples = wet,
                landMin = low, landMax = high, relief = high - low, minLandMinusWater = minClearance,
                maxWaterDepth = maxDepth, maxSampledGrade = maxGrade };
        }

        private Change PrepareHeightMap(object scene, EditPlan.HeightMapEdit op)
        {
            var terrainType = TypeOf(Blueprints + "TerrainBlueprintComponent");
            string kind = op.Water ? "Water" : "Land";
            var mapType = TypeOf(Blueprints + kind + "HeightMapBlueprintComponent");
            var modeType = TypeOf(Blueprints + "HeightMapImportMode");
            var terrain = GetComponent(scene, terrainType);
            var canvas = terrain == null ? null : terrainType.GetMethod("GetComponent", new[] { typeof(Type) }).Invoke(terrain, new object[] { mapType });
            if (canvas == null || (bool)Get(canvas, "IsReadOnly")) throw new InvalidOperationException("Writable " + kind + " height component is required.");
            byte[] png = ReadHeightPng(op.ImagePath, out int width, out int height, out int bits);
            bool relative = op.Mode != "absolute";
            if (relative && (width != Convert.ToInt32(Get(canvas, "Width")) || height != Convert.ToInt32(Get(canvas, "Height"))))
                throw new ArgumentException($"Relative {kind.ToLowerInvariant()} height PNG must match the native vertex grid ({Get(canvas, "Width")}x{Get(canvas, "Height")}); implicit resizing is not allowed.");
            string sha256;
            using (var hash = SHA256.Create()) sha256 = BitConverter.ToString(hash.ComputeHash(png)).Replace("-", "").ToLowerInvariant();
            if (relative) return PrepareRelativeHeight(scene, terrain, canvas, op, png, width, height, bits, sha256);
            HeightSample[] expected = null;
            return new Change {
                Preview = new { op = op.Water ? "importWaterHeightMap" : "importHeightMap", image = op.ImagePath, width, height, bitsPerPixel = bits, sha256,
                    mode = "absolute", minHeight = op.Min, maxHeight = op.Max, before = SampleHeights(scene, op.Water) },
                Write = () => {
                    string scratch = Path.Combine(Path.GetTempPath(), "aoe4-height-" + Guid.NewGuid().ToString("N") + ".png");
                    try
                    {
                        using (var file = new FileStream(scratch, FileMode.CreateNew, FileAccess.Write, FileShare.None)) file.Write(png, 0, png.Length);
                        using ((IDisposable)proxy.GetMethod("CreateEditContext", Type.EmptyTypes).Invoke(scene, null))
                        {
                            mapType.GetMethod("EditBegin", Type.EmptyTypes).Invoke(canvas, null);
                            try
                            {
                                if (!(bool)mapType.GetMethod("Import", new[] { typeof(string), modeType, typeof(float), typeof(float) }).Invoke(canvas,
                                    new object[] { scratch, Enum.Parse(modeType, "Absolute"), op.Min, op.Max }))
                                    throw new IOException("Bridge rejected the height map.");
                            }
                            finally
                            {
                                var undoRedo = new object[2];
                                mapType.GetMethod("EditEnd").Invoke(canvas, undoRedo);
                                foreach (var value in undoRedo.OfType<IDisposable>()) value.Dispose();
                            }
                            var owner = TypeOf(Blueprints + "BlueprintExtensions").GetMethod("FindOwner").Invoke(null, new[] { canvas });
                            if (owner == null) throw new InvalidOperationException("Height map has no modifiable owner.");
                            Set(owner, "IsModified", true);
                        }
                        expected = SampleHeights(scene, op.Water);
                    }
                    finally { if (File.Exists(scratch)) File.Delete(scratch); }
                },
                Verify = reopened => {
                    var actual = SampleHeights(reopened, op.Water);
                    if (expected == null || !actual.Zip(expected, (a, b) => a.x == b.x && a.z == b.z &&
                        (a.height == b.height || Math.Abs(a.height - b.height) <= 0.05f)).All(match => match))
                        throw new IOException("Imported terrain heights did not persist.");
                }
            };
        }

        private Change PrepareRelativeHeight(object scene, object terrain, object canvas, EditPlan.HeightMapEdit op,
            byte[] png, int width, int height, int bits, string sha256)
        {
            // Native relative image import altered unrelated height data in persistence tests.
            // Convert each nonzero mask pixel to an absolute target and apply a one-vertex brush.
            Type t = canvas.GetType();
            var cellToWorld = t.GetMethod("CellToWorld");
            var cells = new System.Collections.Generic.List<(uint ix, uint iz, HeightSample before, float target)>();
            var unchanged = new System.Collections.Generic.List<HeightSample>();
            int stride = width * (bits / 8);
            var pixels = new byte[stride * height];
            using (var stream = new MemoryStream(png, false))
                new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad)
                    .Frames.Single().CopyPixels(pixels, stride, 0);
            int dir = op.Mode == "additive" ? 1 : -1;
            int Gray(int col, int row) => bits == 8 ? pixels[row * stride + col] :
                pixels[row * stride + col * 2] | (pixels[row * stride + col * 2 + 1] << 8);
            (uint ix, uint iz, HeightSample sample) ReadPixel(int col, int row)
            {
                // Bridge canvas rows increase toward world +Z; PNG rows run from north to south.
                uint ix = (uint)col, iz = (uint)(height - 1 - row);
                var origin = new object[] { ix, iz, 0f, 0f };
                if (!(bool)cellToWorld.Invoke(canvas, origin)) throw new ArgumentException("Height pixel is outside the canvas.");
                float x = (float)origin[2], z = (float)origin[3];
                return (ix, iz, new HeightSample { x = x, z = z, height = ReadTerrainHeight(terrain, x, z, op.Water) });
            }
            var first = ReadPixel(1, 1);
            var last = ReadPixel(width - 2, height - 2);
            if (first.sample.x >= last.sample.x || first.sample.z <= last.sample.z)
                throw new InvalidOperationException("Height canvas coordinates do not match PNG +X/-Z orientation.");
            for (int row = 0; row < height; row++)
                for (int col = 0; col < width; col++)
                {
                    int gray = Gray(col, row);
                    if (gray == 0) continue;
                    if (col < 2 || col >= width - 2 || row < 2 || row >= height - 2)
                        throw new ArgumentException("Relative mask must leave the outer two vertex rows and columns black for boundary verification.");
                    if (cells.Count == 20000) throw new ArgumentException("Relative height edits are limited to 20000 nonzero vertices per plan.");
                    var vertex = ReadPixel(col, row);
                    float target = vertex.sample.height + dir * op.Max * (gray / (bits == 8 ? 255f : 65535f));
                    if (!(target >= 0f && target <= 200f)) throw new ArgumentException($"Relative target is outside [0,200] at ({vertex.sample.x},{vertex.sample.z}).");
                    cells.Add((vertex.ix, vertex.iz, vertex.sample, target));
                }
            if (cells.Count == 0) throw new ArgumentException("Relative mask has no nonzero vertices.");
            var seen = new System.Collections.Generic.HashSet<(int, int)>();
            foreach (var cell in cells)
                for (int dz = -1; dz <= 1; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int col = (int)cell.ix + dx, row = height - 1 - (int)cell.iz + dz;
                        if (col >= 0 && col < width && row >= 0 && row < height && Gray(col, row) == 0 && seen.Add((col, row)))
                            unchanged.Add(ReadPixel(col, row).sample);
                    }
            return HeightChanges(scene, canvas, op.Water, cells, unchanged,
                new { op = op.Water ? "importWaterHeightMap" : "importHeightMap", image = op.ImagePath, width, height, bitsPerPixel = bits, sha256,
                    mode = op.Mode, displacement = op.Max, changedVertices = cells.Count, adjacentUnchangedVertices = unchanged.Count,
                    before = SampleHeights(scene, op.Water) });
        }

        private Change HeightChanges(object scene, object canvas, bool water,
            System.Collections.Generic.IEnumerable<(uint ix, uint iz, HeightSample before, float target)> cells,
            System.Collections.Generic.IEnumerable<HeightSample> unchanged, object preview)
        {
            Type t = canvas.GetType();
            var brushType = TypeOf(Blueprints + "HeightMapBlueprintComponentBrush");
            var create = brushType.GetConstructor(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic,
                null, new[] { TypeOf(Blueprints + "IHeightMapBlueprintComponent") }, null);
            if (create == null) throw new MissingMethodException(brushType.FullName, ".ctor(IHeightMapBlueprintComponent)");
            var paint = t.GetMethod("Paint", new[] { TypeOf(Blueprints + "ITerrainBlueprintComponentBrush"), typeof(uint), typeof(uint), typeof(float) });
            return new Change {
                Preview = preview,
                Write = () => {
                    using ((IDisposable)proxy.GetMethod("CreateEditContext", Type.EmptyTypes).Invoke(scene, null))
                    using (var brush = (IDisposable)create.Invoke(new[] { canvas }))
                    {
                        Set(brush, "Mode", Enum.Parse(TypeOf(Blueprints + "HeightMapComponentBrushModeProxy"), "Set"));
                        Set(brush, "Size", 1);
                        Set(brush, "Shape", Enum.Parse(TypeOf(Blueprints + "BrushShapeProxy"), "Square"));
                        Set(brush, "Feather", 0f);
                        t.GetMethod("EditBegin").Invoke(canvas, null);
                        try
                        {
                            var args = new object[] { brush, 0u, 0u, 1f };
                            foreach (var cell in cells)
                            {
                                Set(brush, "Height", cell.target);
                                args[1] = cell.ix;
                                args[2] = cell.iz;
                                paint.Invoke(canvas, args);
                            }
                        }
                        finally
                        {
                            var undoRedo = new object[2];
                            t.GetMethod("EditEnd").Invoke(canvas, undoRedo);
                            foreach (var value in undoRedo.OfType<IDisposable>()) value.Dispose();
                        }
                        var owner = TypeOf(Blueprints + "BlueprintExtensions").GetMethod("FindOwner").Invoke(null, new[] { canvas });
                        if (owner == null) throw new InvalidOperationException("Height map has no modifiable owner.");
                        Set(owner, "IsModified", true);
                    }
                },
                Verify = reopened => {
                    var reopenedTerrain = GetComponent(reopened, TypeOf(Blueprints + "TerrainBlueprintComponent"));
                    void Check(HeightSample sample, float target)
                    {
                        float actual = ReadTerrainHeight(reopenedTerrain, sample.x, sample.z, water);
                        if (!(Math.Abs(actual - target) <= 0.025f))
                            throw new IOException($"Relative-height readback failed at ({sample.x},{sample.z}): expected {target}, got {actual}.");
                    }
                    foreach (var cell in cells) Check(cell.before, cell.target);
                    foreach (var point in unchanged) Check(point, point.height);
                }
            };
        }

        private static byte[] ReadHeightPng(string path, out int width, out int height, out int bits)
        {
            byte[] png;
            using (var file = File.OpenRead(path))
            {
                if (file.Length < 33 || file.Length > 32 * 1024 * 1024) throw new ArgumentException("Height PNG size must be 33 bytes to 32 MiB.");
                using (var reader = new BinaryReader(file)) png = reader.ReadBytes((int)file.Length);
            }
            byte[] signature = { 137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13, 73, 72, 68, 82 };
            if (!png.Take(signature.Length).SequenceEqual(signature)) throw new ArgumentException("Invalid PNG header: " + path);
            width = ReadBigEndian(png, 16);
            height = ReadBigEndian(png, 20);
            bits = png[24];
            if (width < 2 || height < 2 || width > 4097 || height > 4097 || (bits != 8 && bits != 16) || png[25] != 0)
                throw new ArgumentException("Use an 8- or 16-bit grayscale PNG, 2..4097 pixels on each axis.");
            using (var stream = new MemoryStream(png, false))
            {
                var decoder = new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                var frame = decoder.Frames.Single();
                if (frame.PixelWidth != width || frame.PixelHeight != height ||
                    frame.Format != (bits == 8 ? PixelFormats.Gray8 : PixelFormats.Gray16))
                    throw new ArgumentException("PNG does not decode as grayscale.");
                int stride = width * (bits / 8);
                frame.CopyPixels(new byte[stride * height], stride, 0);
            }
            return png;
        }

        private static int ReadBigEndian(byte[] bytes, int offset) =>
            bytes[offset] << 24 | bytes[offset + 1] << 16 | bytes[offset + 2] << 8 | bytes[offset + 3];
    }
}
