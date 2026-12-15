using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AoE4MapCLI.BridgeHost
{
    internal sealed partial class EditPlan
    {
        internal sealed class TileReplacement : Operation { internal string From, To; }
        internal sealed class ScatterEdit : Operation
        {
            internal string Layer, Name, Asset;
            internal float X, Z, Radius, Spacing, Min, Max;
            internal int Count, Seed;
        }

        private static ScatterEdit ParseScatter(IDictionary<string, object> op)
        {
            if (!HasFields(op, "op", "layer", "name", "asset", "x", "z", "radius", "spacing", "count", "seed", "minScale", "maxScale") ||
                !(op["count"] is int count) || count < 1 || count > 512 || !(op["seed"] is int seed) || seed < 0)
                throw new ArgumentException("scatterObjects needs count 1..512 and a non-negative integer seed.");
            float min = Number(op, "minScale", 0.01f, 16);
            return new ScatterEdit { Name = Text(op, "name", 64), Layer = Text(op, "layer"), Asset = Text(op, "asset", 512),
                X = Number(op, "x"), Z = Number(op, "z"), Radius = Number(op, "radius", 0.5f, 512),
                Spacing = Number(op, "spacing", 0.1f, 512), Count = count, Seed = seed, Min = min, Max = Number(op, "maxScale", min, 16) };
        }
    }

    internal sealed partial class ScenarioCommands
    {
        private Change PrepareReplacement(object scene, EditPlan.TileReplacement op)
        {
            var palette = LandTileCanvas(scene);
            var tiles = Items(Get(palette, "Children")).ToArray();
            var sources = tiles.Where(t => SameMaterial((string)Get(t, "Blueprint"), op.From)).ToArray();
            var matches = LandMaterialCatalog().Where(m => SameMaterial(m.Id, op.To)).Take(2).ToArray();
            if (sources.Length != 1 || matches.Length != 1 || tiles.Any(t => SameMaterial((string)Get(t, "Blueprint"), op.To)))
                throw new ArgumentException("Expected a unique map material and a different installed material not yet in the palette.");
            var source = sources[0];
            RequireWritableParent(source);
            string id = matches[0].Id;
            int index = Array.IndexOf(tiles, source);
            return new Change {
                Preview = new { op = "replaceLandTile", from = op.From, to = id, index },
                Write = () => {
                    using var context = (IDisposable)proxy.GetMethod("CreateEditContext", Type.EmptyTypes).Invoke(scene, null);
                    Set(source, "Blueprint", id);
                    Set(scene, "IsModified", true);
                },
                Verify = reopened => {
                    var actual = Items(Get(LandTileCanvas(reopened), "Children")).ToArray();
                    if (actual.Length != tiles.Length || !SameMaterial((string)Get(actual[index], "Blueprint"), id) ||
                        actual.Any(t => SameMaterial((string)Get(t, "Blueprint"), op.From)))
                        throw new IOException("Land palette replacement did not persist.");
                }
            };
        }

        private Change PrepareScatter(object scene, EditPlan.ScatterEdit op, HashSet<string> addedLayers, HashSet<string> symbols,
            List<(float x, float z)> scattered)
        {
            var terrain = GetComponent(scene, TypeOf(Blueprints + "TerrainBlueprintComponent"));
            foreach (int sx in new[] { -1, 1 }) foreach (int sz in new[] { -1, 1 })
                LandHeight(scene, op.X + sx * op.Radius, op.Z + sz * op.Radius);
            Asset("Visual", op.Asset);
            // Fixed-size spatial hash: every point closer than spacing lies in this or a neighboring cell.
            var buckets = new Dictionary<(int, int), List<(float x, float z)>>();
            int Bin(float f) => (int)Math.Floor(f / op.Spacing);
            void Add(float x, float z)
            {
                var key = (Bin(x), Bin(z));
                if (!buckets.TryGetValue(key, out var bucket)) buckets.Add(key, bucket = new List<(float, float)>());
                bucket.Add((x, z));
            }
            bool Occupied(float x, float z)
            {
                for (int i = -1; i <= 1; i++) for (int j = -1; j <= 1; j++)
                    if (buckets.TryGetValue((Bin(x) + i, Bin(z) + j), out var bucket))
                        foreach (var p in bucket)
                            if ((x-p.x)*(x-p.x) + (z-p.z)*(z-p.z) < op.Spacing * op.Spacing) return true;
                return false;
            }
            foreach (var obj in Items(Get(scene, "Children")).SelectMany(l => Items(Get(l, "Children"))))
            {
                var position = TryGet(obj, "Position");
                if (position?.GetType().Name == "Vector3fProxy") Add((float)Get(position, "X"), (float)Get(position, "Z"));
            }
            foreach (var p in scattered) Add(p.x, p.z);
            var random = new Random(op.Seed);
            var changes = new List<Change>();
            for (int tries = 0; tries < Math.Max(512, op.Count * 100) && changes.Count < op.Count; tries++)
            {
                double a = random.NextDouble() * Math.PI * 2;
                double radius = Math.Sqrt(random.NextDouble()) * op.Radius;
                float x = op.X + (float)(radius * Math.Cos(a)), z = op.Z + (float)(radius * Math.Sin(a));
                if (Occupied(x, z) || ReadTerrainHeight(terrain, x, z, true) > ReadTerrainHeight(terrain, x, z, false)) continue;
                var edit = new EditPlan.ObjectEdit {
                    Op = "addObject", Kind = "Visual", Layer = op.Layer, ToLayer = op.Layer, Asset = op.Asset,
                    Name = op.Name + "_" + (changes.Count + 1), X = x, Z = z, Yaw = (float)(random.NextDouble() * 360),
                    Values = new Dictionary<string, object> { ["Scale"] = op.Min + random.NextDouble() * (op.Max - op.Min) }
                };
                edit.NewName = edit.Name;
                changes.Add(PrepareObject(scene, edit, addedLayers, symbols));
                Add(x, z);
                scattered.Add((x, z));
            }
            if (changes.Count != op.Count)
                throw new ArgumentException($"Only {changes.Count}/{op.Count} positions available; increase radius or reduce spacing.");
            return new Change {
                Preview = new { op = "scatterObjects", layer = op.Layer, asset = op.Asset, seed = op.Seed, count = changes.Count,
                    first = changes.Take(10).Select(c => c.Preview).ToArray() },
                Write = () => { foreach (var change in changes) change.Write(); },
                Verify = reopened => { foreach (var change in changes) change.Verify(reopened); }
            };
        }
    }
}
