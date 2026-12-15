using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace AoE4MapCLI.BridgeHost
{
    internal sealed partial class ScenarioCommands
    {
        private const string TileAlias = @"data:art\scenarios\textures\tiles\";

        private sealed class LandMaterial
        {
            internal string Id;
            internal string Label;
            internal object Descriptor;
        }

        private IEnumerable<LandMaterial> LandMaterialCatalog()
        {
            var factory = Activator.CreateInstance(TypeOf(Blueprints + "LandTileBrowsableBlueprintFactory"), nonPublic: true);
            var descriptorType = TypeOf(Blueprints + "LandTileBrowsableBlueprint");
            foreach (var descriptor in Items(factory.GetType().GetMethod("GetBrowsableBlueprints").Invoke(factory, null)))
            {
                if (descriptor.GetType() != descriptorType) continue;
                var args = new object[1];
                if (!(bool)descriptorType.GetMethod("GetAliasedFileName").Invoke(descriptor, args)) continue;
                string alias = ((string)args[0]).Replace('/', (char)92);
                if (!alias.StartsWith(TileAlias, StringComparison.OrdinalIgnoreCase)) continue;
                string id = Path.ChangeExtension(alias.Substring(TileAlias.Length), null);
                yield return new LandMaterial { Id = id, Label = (string)Get(descriptor, "DisplayName"), Descriptor = descriptor };
            }
        }

        private object ListLandTiles(string query)
        {
            var matches = LandMaterialCatalog().Where(tile => Contains(tile.Id, query) || Contains(tile.Label, query))
                .OrderBy(tile => tile.Id, StringComparer.Ordinal).ToArray();
            return new { ok = true, query, total = matches.Length,
                materials = matches.Take(100).Select(tile => new { material = tile.Id, label = tile.Label }).ToArray() };
        }

        private object LandTileCanvas(object scene)
        {
            var terrain = GetComponent(scene, TypeOf(Blueprints + "TerrainBlueprintComponent"));
            return terrain?.GetType().GetMethod("GetComponent", new[] { typeof(Type) })
                .Invoke(terrain, new object[] { TypeOf(Blueprints + "LandTileBlueprintComponent") }) ??
                throw new InvalidOperationException("Map has no land tile canvas.");
        }

        private static object[] LandTileCell(object canvas, float x, float z)
        {
            var args = new object[] { x, z, 0u, 0u };
            if (!(bool)canvas.GetType().GetMethod("WorldToCell").Invoke(canvas, args))
                throw new ArgumentException("Position is outside the canvas: " + canvas.GetType().Name);
            return args;
        }

        private object InspectLandTile(object scene, string at)
        {
            var xy = at.Split(',');
            if (xy.Length != 2 || !float.TryParse(xy[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) ||
                !float.TryParse(xy[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float z) ||
                float.IsNaN(x) || float.IsNaN(z) || Math.Abs(x) > 1000000 || Math.Abs(z) > 1000000)
                throw new ArgumentException("Expected --at X,Z with finite world coordinates.");
            object canvas = LandTileCanvas(scene);
            object[] cell = LandTileCell(canvas, x, z);
            return new { ok = true, x, z, cellX = cell[2], cellY = cell[3],
                material = SampleLandTile(canvas, (uint)cell[2], (uint)cell[3]) };
        }

        private IDisposable CreateLandTileBrush(object canvas) => (IDisposable)Activator.CreateInstance(
            TypeOf(Blueprints + "FeatheredTipTileBlueprintComponentBrush"), canvas);

        private string SampleLandTile(object canvas, uint cellX, uint cellY)
        {
            using (var brush = CreateLandTileBrush(canvas))
            {
                var sample = canvas.GetType().GetMethod("Sample", new[] { TypeOf(Blueprints + "ITerrainBlueprintComponentBrush"), typeof(uint), typeof(uint) });
                if (!(bool)sample.Invoke(canvas, new object[] { brush, cellX, cellY })) return null;
                var tile = Get(brush, "Tile");
                return tile == null ? null : (string)Get(tile, "Blueprint");
            }
        }

        private Change PrepareLandTile(object scene, EditPlan.LandTileEdit edit, Dictionary<(uint, uint), string> targets)
        {
            object canvas = LandTileCanvas(scene);
            if ((bool)Get(canvas, "IsReadOnly")) throw new InvalidOperationException("Land tile canvas is read-only.");
            var matches = LandMaterialCatalog().Where(item => SameMaterial(item.Id, edit.Material)).Take(2).ToArray();
            if (matches.Length != 1) throw new ArgumentException("Expected one installed land material: " + edit.Material);
            var picked = matches[0];
            object[] cell = LandTileCell(canvas, edit.X, edit.Z);
            uint cx = (uint)cell[2], cy = (uint)cell[3];
            int radius = edit.Size / 2;
            if (cx < radius || cy < radius || cx + radius >= (uint)Get(canvas, "Width") || cy + radius >= (uint)Get(canvas, "Height"))
                throw new ArgumentException("Land material brush footprint extends outside the canvas.");
            var children = (IList)Get(canvas, "Children");
            var existing = children.Cast<object>().Where(tile => SameMaterial((string)Get(tile, "Blueprint"), picked.Id)).Take(2).ToArray();
            if (existing.Length > 1) throw new ArgumentException("Material occurs more than once on the target map: " + picked.Id);
            string before = SampleLandTile(canvas, cx, cy);
            for (int dz = -radius; dz <= radius; dz++)
                for (int dx = -radius; dx <= radius; dx++)
                    targets[((uint)(cx + dx), (uint)(cy + dz))] = picked.Id;
            return new Change {
                Preview = new { op = "paintLandTile", material = picked.Id, x = edit.X, z = edit.Z, cellX = cx, cellY = cy,
                    size = edit.Size, previousCenterMaterial = before, addsMaterial = existing.Length == 0 },
                Write = () => {
                    using ((IDisposable)proxy.GetMethod("CreateEditContext", Type.EmptyTypes).Invoke(scene, null))
                    {
                        var tile = children.Cast<object>().SingleOrDefault(candidate => SameMaterial((string)Get(candidate, "Blueprint"), picked.Id));
                        if (tile == null)
                        {
                            var descriptor = picked.Descriptor;
                            tile = descriptor.GetType().GetMethod("CreateBlueprint").Invoke(descriptor, new[] { scene, null });
                            if (tile == null || !SameMaterial((string)Get(tile, "Blueprint"), picked.Id))
                                throw new InvalidOperationException("Installed material did not create the expected tile: " + picked.Id);
                            children.Add(tile);
                        }
                        using (var brush = CreateLandTileBrush(canvas))
                        {
                            Set(brush, "Shape", Enum.Parse(TypeOf(Blueprints + "BrushShapeProxy"), "Square"));
                            Set(brush, "Size", edit.Size);
                            Set(brush, "Feather", 0f);
                            Set(brush, "Tile", tile);
                            var t = canvas.GetType();
                            t.GetMethod("EditBegin").Invoke(canvas, null);
                            try
                            {
                                t.GetMethod("Paint", new[] { TypeOf(Blueprints + "ITerrainBlueprintComponentBrush"), typeof(uint), typeof(uint), typeof(float) })
                                    .Invoke(canvas, new object[] { brush, cx, cy, 1f });
                            }
                            finally
                            {
                                var undoRedo = new object[2];
                                t.GetMethod("EditEnd").Invoke(canvas, undoRedo);
                                foreach (var value in undoRedo.OfType<IDisposable>()) value.Dispose();
                            }
                        }
                        Set(scene, "IsModified", true);
                    }
                },
                Verify = reopened => {
                    var opened = LandTileCanvas(reopened);
                    for (int dz = -radius; dz <= radius; dz++)
                        for (int dx = -radius; dx <= radius; dx++)
                        {
                            uint x = (uint)(cx + dx), y = (uint)(cy + dz);
                            var expected = targets[(x, y)];
                            if (!SameMaterial(SampleLandTile(opened, x, y), expected))
                                throw new IOException($"Land material at ({x},{y}) did not persist: {expected}");
                        }
                }
            };
        }

        private Change PrepareLandTilePath(object scene, EditPlan.LandTilePathEdit edit, Dictionary<(uint, uint), string> targets)
        {
            object canvas = LandTileCanvas(scene);
            if ((bool)Get(canvas, "IsReadOnly")) throw new InvalidOperationException("Land tile canvas is read-only.");
            var matches = LandMaterialCatalog().Where(item => SameMaterial(item.Id, edit.Material)).Take(2).ToArray();
            if (matches.Length != 1) throw new ArgumentException("Expected one installed land material: " + edit.Material);
            var material = matches[0];
            var points = edit.Points;
            var centers = new System.Collections.Generic.List<uint[]>();
            var seen = new System.Collections.Generic.HashSet<long>();
            float cellSize = Convert.ToSingle(Get(canvas, "CellSize"));
            if (cellSize <= 0 || float.IsNaN(cellSize) || float.IsInfinity(cellSize))
                throw new InvalidOperationException("Invalid material canvas cell size.");
            int brushCells = Math.Max(1, (int)Math.Ceiling(edit.Width / cellSize));
            if (brushCells % 2 == 0) brushCells++;
            if (brushCells > 63) throw new ArgumentException("Road width exceeds the 63-cell brush maximum.");
            for (int i = 1; i < points.Count; i++)
            {
                float x0 = points[i - 1][0], z0 = points[i - 1][1];
                float x1 = points[i][0], z1 = points[i][1];
                int samples = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(x1 - x0), Math.Abs(z1 - z0)) / Math.Max(cellSize * 0.5f, 0.1f)));
                if (centers.Count + samples > 20000) throw new ArgumentException("Rasterized road exceeds 20000 sample points.");
                for (int step = 0; step <= samples; step++)
                {
                    float t = (float)step / samples;
                    object[] cell = LandTileCell(canvas, x0 + (x1 - x0) * t, z0 + (z1 - z0) * t);
                    uint cx = (uint)cell[2], cy = (uint)cell[3];
                    long key = ((long)cx << 32) | cy;
                    if (seen.Add(key)) centers.Add(new[] { cx, cy });
                }
            }
            int radius = brushCells / 2;
            uint canvasWidth = (uint)Get(canvas, "Width"), canvasHeight = (uint)Get(canvas, "Height");
            foreach (uint[] center in centers)
                if (center[0] < radius || center[1] < radius || center[0] + radius >= canvasWidth || center[1] + radius >= canvasHeight)
                    throw new ArgumentException("Road brush footprint extends outside the canvas.");
            var children = (IList)Get(canvas, "Children");
            var existing = children.Cast<object>().Where(tile => SameMaterial((string)Get(tile, "Blueprint"), material.Id)).Take(2).ToArray();
            if (existing.Length > 1) throw new ArgumentException("Material occurs more than once on the target map: " + material.Id);
            var sampleCells = centers.Where((_, i) => i == 0 || i == centers.Count - 1 || i % Math.Max(1, centers.Count / 31) == 0).ToArray();
            // Only track prior verification cells covered by the path, not every pixel along a wide road.
            foreach (var key in targets.Keys.ToArray())
                if (centers.Any(c => Math.Abs((long)c[0] - key.Item1) <= radius && Math.Abs((long)c[1] - key.Item2) <= radius))
                    targets[key] = material.Id;
            foreach (var center in sampleCells) targets[(center[0], center[1])] = material.Id;
            return new Change {
                Preview = new { op = "paintLandTilePath", pathSemantic = "visual-surface-material-only; no official road spline object", material = material.Id,
                    width = edit.Width, brushWidthCells = brushCells, controlPoints = points.Select(p => new { x = p[0], z = p[1] }).ToArray(),
                    rasterizedCenterSamples = centers.Count, verifiedCenterSamples = sampleCells.Length, addsMaterial = existing.Length == 0 },
                Write = () => {
                    using ((IDisposable)proxy.GetMethod("CreateEditContext", Type.EmptyTypes).Invoke(scene, null))
                    {
                        object tile = children.Cast<object>().SingleOrDefault(candidate => SameMaterial((string)Get(candidate, "Blueprint"), material.Id));
                        if (tile == null)
                        {
                            tile = material.Descriptor.GetType().GetMethod("CreateBlueprint").Invoke(material.Descriptor, new[] { scene, null });
                            if (tile == null || !SameMaterial((string)Get(tile, "Blueprint"), material.Id))
                                throw new InvalidOperationException("Installed material did not create the expected tile: " + material.Id);
                            children.Add(tile);
                        }
                        using (var brush = CreateLandTileBrush(canvas))
                        {
                            Set(brush, "Shape", Enum.Parse(TypeOf(Blueprints + "BrushShapeProxy"), "Square"));
                            Set(brush, "Size", brushCells);
                            Set(brush, "Feather", 0f);
                            Set(brush, "Tile", tile);
                            var t = canvas.GetType();
                            t.GetMethod("EditBegin").Invoke(canvas, null);
                            try
                            {
                                var paint = t.GetMethod("Paint", new[] { TypeOf(Blueprints + "ITerrainBlueprintComponentBrush"), typeof(uint), typeof(uint), typeof(float) });
                                foreach (uint[] center in centers) paint.Invoke(canvas, new object[] { brush, center[0], center[1], 1f });
                            }
                            finally
                            {
                                var undoRedo = new object[2];
                                t.GetMethod("EditEnd").Invoke(canvas, undoRedo);
                                foreach (var value in undoRedo.OfType<IDisposable>()) value.Dispose();
                            }
                        }
                        Set(scene, "IsModified", true);
                    }
                },
                Verify = reopened => {
                    object opened = LandTileCanvas(reopened);
                    foreach (uint[] cell in sampleCells)
                    {
                        var expected = targets[(cell[0], cell[1])];
                        if (!SameMaterial(SampleLandTile(opened, cell[0], cell[1]), expected))
                            throw new IOException("Road surface material did not persist on rasterized centerline: " + expected);
                    }
                }
            };
        }

        private static bool SameMaterial(string a, string b) =>
            String.Equals(a?.Replace('/', (char)92), b?.Replace('/', (char)92), StringComparison.OrdinalIgnoreCase);
    }
}
