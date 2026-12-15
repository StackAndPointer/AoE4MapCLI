using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AoE4MapCLI.BridgeHost
{
    internal sealed partial class ScenarioCommands
    {
        private object WaterFlowCanvas(object scene)
        {
            var terrain = GetComponent(scene, TypeOf(Blueprints + "TerrainBlueprintComponent"));
            return terrain?.GetType().GetMethod("GetComponent", new[] { typeof(Type) })
                .Invoke(terrain, new object[] { TypeOf(Blueprints + "WaterFlowMapBlueprintComponent") })
                ?? throw new InvalidOperationException("Map has no water-flow canvas.");
        }

        private static (uint x, uint z) WaterFlowCell(object canvas, float x, float z)
        {
            var args = new object[] { x, z, 0u, 0u };
            if (!(bool)canvas.GetType().GetMethod("WorldToCell").Invoke(canvas, args))
                throw new ArgumentException("Position is outside the water-flow canvas.");
            return ((uint)args[2], (uint)args[3]);
        }

        private IDisposable NewFlowBrush(object canvas) => (IDisposable)Activator.CreateInstance(
            TypeOf(Blueprints + "FlowWaterFlowMapBlueprintComponentBrush"), canvas);

        private FlowPixels ReadFlowPixels(object canvas)
        {
            string path = Path.Combine(Path.GetTempPath(), "aoe4-flow-" + Guid.NewGuid().ToString("N") + ".png");
            try
            {
                if (!(bool)canvas.GetType().GetMethod("ExportFlowMap").Invoke(canvas, new object[] { path }))
                    throw new IOException("Bridge could not export its water-flow canvas.");
                using (var stream = File.OpenRead(path))
                {
                    var frame = new System.Windows.Media.Imaging.PngBitmapDecoder(stream,
                        System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat,
                        System.Windows.Media.Imaging.BitmapCacheOption.OnLoad).Frames.Single();
                    var bitmap = new System.Windows.Media.Imaging.FormatConvertedBitmap(frame, System.Windows.Media.PixelFormats.Bgra32, null, 0);
                    if (bitmap.PixelWidth != Convert.ToInt32(Get(canvas, "Width")) || bitmap.PixelHeight != Convert.ToInt32(Get(canvas, "Height")))
                        throw new IOException("Water-flow export dimensions differ from the native canvas.");
                    int stride = checked(bitmap.PixelWidth * 4);
                    var bytes = new byte[checked(stride * bitmap.PixelHeight)];
                    bitmap.CopyPixels(bytes, stride, 0);
                    return new FlowPixels { Width = bitmap.PixelWidth, Height = bitmap.PixelHeight, Bytes = bytes };
                }
            }
            finally { if (File.Exists(path)) File.Delete(path); }
        }

        private sealed class FlowPixels
        {
            internal int Width, Height;
            internal byte[] Bytes;
            internal (int r, int g, int b) Sample(uint x, uint z)
            {
                int i = ((Height - 1 - (int)z) * Width + (int)x) * 4;
                return (Bytes[i + 2], Bytes[i + 1], Bytes[i]);
            }
        }

        private object InspectWaterFlow(object scene, string at)
        {
            if (at.Length > 4096) throw new ArgumentException("Water-flow sample coordinates are too long.");
            var points = at.Split(';');
            if (points.Length > 64) throw new ArgumentException("Supply at most 64 water-flow sample points.");
            var canvas = WaterFlowCanvas(scene);
            var image = ReadFlowPixels(canvas);
            var samples = points.Select(point => {
                var position = ParseHeightPoint(point);
                var cell = WaterFlowCell(canvas, position.x, position.z);
                var rgb = image.Sample(cell.x, cell.z);
                return new { position.x, position.z, cellX = cell.x, cellZ = cell.z, rgb.r, rgb.g, rgb.b };
            }).ToArray();
            return new { ok = true, semantic = "editor-water-flow-canvas", renderingVerified = false,
                width = image.Width, height = image.Height, cellSize = Get(canvas, "CellSize"), samples };
        }

        private sealed class FlowBatch
        {
            internal FlowPixels Before, Persisted;
            internal readonly Dictionary<(uint, uint), EditPlan.WaterFlowEdit> Last = new Dictionary<(uint, uint), EditPlan.WaterFlowEdit>();
        }

        private FlowBatch PrepareFlows(object scene, IEnumerable<EditPlan.WaterFlowEdit> strokes)
        {
            var canvas = WaterFlowCanvas(scene);
            if ((bool)Get(canvas, "IsReadOnly") || (bool)Get(canvas, "IsLocked"))
                throw new InvalidOperationException("Water-flow canvas is locked or read-only.");
            var batch = new FlowBatch { Before = ReadFlowPixels(canvas) };
            foreach (var op in strokes)
            {
                var (x, z) = WaterFlowCell(canvas, op.X, op.Z);
                int r = op.Size / 2;
                if (x <= r || z <= r || x + r + 1 >= batch.Before.Width || z + r + 1 >= batch.Before.Height)
                    throw new ArgumentException("The flow brush and its one-cell verification boundary must fit the canvas.");
                for (int i = -r; i <= r; i++) for (int j = -r; j <= r; j++)
                    batch.Last[((uint)(x + i), (uint)(z + j))] = op;
            }
            return batch;
        }

        private Change PrepareWaterFlow(object scene, EditPlan.WaterFlowEdit op, FlowBatch batch)
        {
            var canvas = WaterFlowCanvas(scene);
            var center = WaterFlowCell(canvas, op.X, op.Z);
            int radius = op.Size / 2, cx = (int)center.x, cz = (int)center.z;
            var image = batch.Before;
            var before = image.Sample(center.x, center.z);
            var boundary = new List<(uint x, uint z, (int r, int g, int b) rgb)>();
            int border = radius + 1;
            for (int x = -border; x <= border; x++) for (int z = -border; z <= border; z++)
            {
                if (Math.Abs(x) != border && Math.Abs(z) != border) continue;
                uint bx = (uint)(cx + x), bz = (uint)(cz + z);
                if (!batch.Last.ContainsKey((bx, bz))) boundary.Add((bx, bz, image.Sample(bx, bz)));
            }
            (int r, int g, int b) expected = default;
            return new Change {
                Preview = new { op = "paintWaterFlow", x = op.X, z = op.Z, cellX = center.x, cellZ = center.z, size = op.Size,
                    before = new { before.r, before.g, before.b }, after = new { directionDegrees = op.Direction, strength = op.Strength },
                    unchangedBoundaryCells = boundary.Count, renderingVerified = false },
                Write = () => {
                    using ((IDisposable)proxy.GetMethod("CreateEditContext", Type.EmptyTypes).Invoke(scene, null))
                    using (var brush = NewFlowBrush(canvas))
                    {
                        var type = canvas.GetType();
                        Set(brush, "Mode", Enum.Parse(TypeOf(Blueprints + "WaterComponentBrushModeProxy"), "Normal"));
                        Set(brush, "Blend", 1f);
                        Set(brush, "Feather", 0f);
                        Set(brush, "Size", op.Size);
                        Set(brush, "Shape", Enum.Parse(TypeOf(Blueprints + "BrushShapeProxy"), "Square"));
                        Set(brush, "Strength", op.Strength);
                        Set(brush, "Direction", op.Direction);
                        type.GetMethod("EditBegin").Invoke(canvas, null);
                        try
                        {
                            type.GetMethod("Paint", new[] { TypeOf(Blueprints + "ITerrainBlueprintComponentBrush"), typeof(uint), typeof(uint), typeof(float) })
                                .Invoke(canvas, new object[] { brush, center.x, center.z, 1f });
                        }
                        finally
                        {
                            var undoRedo = new object[2];
                            type.GetMethod("EditEnd").Invoke(canvas, undoRedo);
                            foreach (var value in undoRedo.OfType<IDisposable>()) value.Dispose();
                        }
                        var owner = TypeOf(Blueprints + "BlueprintExtensions").GetMethod("FindOwner").Invoke(null, new[] { canvas });
                        Set(owner ?? throw new InvalidOperationException("Water-flow canvas has no modifiable owner."), "IsModified", true);
                    }
                    expected = ReadFlowPixels(canvas).Sample(center.x, center.z);
                    log($"Water flow paint RGB: before={before}, after={expected}, center=({cx},{cz})");
                },
                Verify = reopened => {
                    var persisted = batch.Persisted ??= ReadFlowPixels(WaterFlowCanvas(reopened));
                    for (int x = -radius; x <= radius; x++) for (int z = -radius; z <= radius; z++)
                    {
                        if (batch.Last[((uint)(cx + x), (uint)(cz + z))] != op) continue;
                        var rgb = persisted.Sample((uint)(cx + x), (uint)(cz + z));
                        if (!rgb.Equals(expected))
                            throw new IOException($"Water-flow cell ({cx+x},{cz+z}) did not persist: expected {expected}, got {rgb}.");
                    }
                    foreach (var cell in boundary)
                        if (!persisted.Sample(cell.x, cell.z).Equals(cell.rgb))
                            throw new IOException($"Adjacent water-flow cell ({cell.x},{cell.z}) changed.");
                }
            };
        }
    }
}
