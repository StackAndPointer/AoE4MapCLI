using System;
using System.Collections.Generic;
using System.Linq;

namespace AoE4MapCLI.BridgeHost
{
    internal sealed partial class EditPlan
    {
        internal sealed class SculptEdit : Operation
        {
            internal bool Water;
            internal string Mode;
            internal float Radius, Feather, Value, EndHeight;
            internal List<float[]> Points;
        }

        private static List<float[]> ParsePoints(object input, int minimum)
        {
            if (!(input is object[] raw) || raw.Length < minimum || raw.Length > 64)
                throw new ArgumentException($"Expected {minimum}..64 points.");
            var points = new List<float[]>();
            foreach (var item in raw)
            {
                if (!(item is IDictionary<string, object> point) || !HasFields(point, "x", "z") ||
                    !TryCoordinate(point["x"], out float x) || !TryCoordinate(point["z"], out float z))
                    throw new ArgumentException("Invalid point; expected numeric x and z.");
                if (points.Count > 0 && Math.Abs(points.Last()[0] - x) + Math.Abs(points.Last()[1] - z) < 0.01f)
                    throw new ArgumentException("Consecutive points must be distinct.");
                points.Add(new[] { x, z });
            }
            return points;
        }

        private static SculptEdit ParseSculpt(IDictionary<string, object> op)
        {
            var fields = new List<string> { "op", "canvas", "mode", "radius", "feather", "points" };
            if (!op.TryGetValue("mode", out var m) || !(m is string mode) ||
                !new[] { "set", "add", "smooth", "ramp" }.Contains(mode))
                throw new ArgumentException("Use sculptTerrain mode set, add, smooth or ramp.");
            if (mode != "smooth") fields.Add("value");
            if (mode == "ramp") fields.Add("endHeight");
            float value = 0, end = 0;
            if (!HasFields(op, fields.ToArray()) || !(op["canvas"] is string canvas) || (canvas != "land" && canvas != "water") ||
                !TryCoordinate(op["radius"], out float radius) || radius < 0.5f || radius > 128 ||
                !TryCoordinate(op["feather"], out float feather) || feather < 0 || feather > 1 ||
                mode != "smooth" && (!TryCoordinate(op["value"], out value) || value < (mode == "add" ? -200 : 0) || value > 200) ||
                mode == "ramp" && (!TryCoordinate(op["endHeight"], out end) || end < 0 || end > 200))
                throw new ArgumentException("Invalid sculptTerrain fields, radius, feather or height.");
            var points = ParsePoints(op["points"], 1);
            if (mode == "ramp" && points.Count != 2) throw new ArgumentException("Ramp needs exactly two endpoints.");
            return new SculptEdit { Water = canvas == "water", Mode = mode, Radius = radius, Feather = feather,
                Value = value, EndHeight = end, Points = points };
        }
    }

    internal sealed partial class ScenarioCommands
    {
        // Compute on a sparse copy so dry-run and apply see the same overlapping strokes.
        private sealed class SculptGrid
        {
            private readonly ScenarioCommands host;
            private readonly object scene, terrain, canvas;
            private readonly bool water;
            private readonly int width, height;
            private readonly float cell, originX, originZ;
            private readonly Dictionary<(int x, int z), HeightSample> original = new Dictionary<(int, int), HeightSample>();
            private readonly Dictionary<(int x, int z), float> values = new Dictionary<(int, int), float>();
            private int work;

            internal SculptGrid(ScenarioCommands host, object scene, bool water)
            {
                this.host = host;
                this.scene = scene;
                this.water = water;
                terrain = host.GetComponent(scene, host.TypeOf(Blueprints + "TerrainBlueprintComponent"));
                canvas = host.TerrainCanvas(terrain, (water ? "Water" : "Land") + "HeightMap");
                width = Convert.ToInt32(Get(canvas, "Width"));
                height = Convert.ToInt32(Get(canvas, "Height"));
                cell = (float)Get(canvas, "CellSize");
                object[] args = { 1u, 1u, 0f, 0f };
                if (!(cell > 0) || !(bool)canvas.GetType().GetMethod("CellToWorld").Invoke(canvas, args))
                    throw new InvalidOperationException("Invalid height grid.");
                originX = (float)args[2] - cell;
                originZ = (float)args[3] - cell;
            }

            private float Read(int x, int z)
            {
                if (values.TryGetValue((x, z), out float v)) return v;
                if (!original.TryGetValue((x, z), out var sample))
                {
                    float wx = originX + x * cell, wz = originZ + z * cell;
                    original.Add((x, z), sample = new HeightSample { x = wx, z = wz, height = host.ReadTerrainHeight(terrain, wx, wz, water) });
                }
                return sample.height;
            }

            internal Change Prepare(EditPlan.SculptEdit stroke, bool last)
            {
                var hits = new Dictionary<(int x, int z), (float distance, float t)>();
                float radius = stroke.Radius;
                for (int i = 0; i < Math.Max(1, stroke.Points.Count - 1); i++)
                {
                    float[] a = stroke.Points[i], b = stroke.Points[Math.Min(i + 1, stroke.Points.Count - 1)];
                    int left = (int)Math.Ceiling((Math.Min(a[0], b[0]) - radius - originX) / cell);
                    int right = (int)Math.Floor((Math.Max(a[0], b[0]) + radius - originX) / cell);
                    int bottom = (int)Math.Ceiling((Math.Min(a[1], b[1]) - radius - originZ) / cell);
                    int top = (int)Math.Floor((Math.Max(a[1], b[1]) + radius - originZ) / cell);
                    if (left < 2 || bottom < 2 || right >= width - 2 || top >= height - 2)
                        throw new ArgumentException("Keep sculptTerrain clear of the outer two rows and columns.");
                    work += (right - left + 1) * (top - bottom + 1);
                    if (work > 8000000) throw new ArgumentException("Split complex terrain strokes into multiple plans.");
                    float dx = b[0] - a[0], dz = b[1] - a[1], length2 = dx * dx + dz * dz;
                    for (int z = bottom; z <= top; z++)
                        for (int x = left; x <= right; x++)
                        {
                            float u = originX + x * cell - a[0], v = originZ + z * cell - a[1];
                            float t = length2 == 0 ? 0 : Math.Min(1, Math.Max(0, (u * dx + v * dz) / length2));
                            u -= dx * t;
                            v -= dz * t;
                            float d = (float)Math.Sqrt(u * u + v * v);
                            if (d <= radius && (!hits.TryGetValue((x, z), out var old) || d < old.distance))
                                hits[(x, z)] = (d, t);
                        }
                }
                if (hits.Count == 0) throw new ArgumentException("No terrain vertex under stroke.");
                var pending = new Dictionary<(int, int), float>();
                foreach (var hit in hits)
                {
                    var (x, z) = hit.Key;
                    float before = Read(x, z), target = stroke.Value;
                    if (stroke.Mode == "smooth")
                    {
                        target = 0;
                        for (int j = -1; j <= 1; j++)
                            for (int k = -1; k <= 1; k++) target += Read(x + k, z + j);
                        target /= 9;
                    }
                    else if (stroke.Mode == "ramp") target += (stroke.EndHeight - target) * hit.Value.t;
                    else if (stroke.Mode == "add") target += before;
                    float f = stroke.Feather == 0 ? 1 : Math.Min(1, (1 - hit.Value.distance / radius) / stroke.Feather);
                    float result = before + (target - before) * (f * f * (3 - 2 * f));
                    if (!(result >= 0 && result <= 200)) throw new ArgumentException("Sculpted height outside [0,200].");
                    pending[hit.Key] = result;
                }
                foreach (var vertex in pending) values[vertex.Key] = vertex.Value;
                if (values.Count > 20000) throw new ArgumentException("Maximum 20000 sculpted vertices per canvas.");
                var preview = new { op = "sculptTerrain", canvas = water ? "water" : "land", mode = stroke.Mode,
                    vertices = pending.Count, minimum = pending.Values.Min(), maximum = pending.Values.Max() };
                if (!last) return new Change { Preview = preview, Write = () => { }, Verify = _ => { } };
                foreach (var key in values.Keys)
                    for (int j = -1; j <= 1; j++)
                        for (int k = -1; k <= 1; k++) Read(key.x + k, key.z + j);
                return host.HeightChanges(scene, canvas, water,
                    values.Select(v => ((uint)v.Key.x, (uint)v.Key.z, original[v.Key], v.Value)),
                    original.Where(v => !values.ContainsKey(v.Key)).Select(v => v.Value), preview);
            }
        }

        private object TerrainCanvas(object terrain, string kind)
        {
            var canvas = terrain?.GetType().GetMethod("GetComponent", new[] { typeof(Type) })
                .Invoke(terrain, new object[] { TypeOf(Blueprints + kind + "BlueprintComponent") });
            if (canvas == null || (bool)Get(canvas, "IsReadOnly") || (bool)Get(canvas, "IsLocked"))
                throw new InvalidOperationException("Missing, read-only or locked canvas: " + kind);
            return canvas;
        }
    }
}
