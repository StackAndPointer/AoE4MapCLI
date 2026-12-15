using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Remoting.Messaging;
using System.Runtime.Remoting.Proxies;

namespace AoE4MapCLI.BridgeHost
{
    internal sealed partial class ScenarioCommands
    {
        private object ImpassCanvas(object scene)
        {
            var terrain = GetComponent(scene, TypeOf(Blueprints + "TerrainBlueprintComponent"));
            var canvas = terrain?.GetType().GetMethod("GetComponent", new[] { typeof(Type) })
                .Invoke(terrain, new object[] { TypeOf(Blueprints + "ImpassMapBlueprintComponent") });
            return canvas ?? throw new InvalidOperationException("Map has no impass canvas.");
        }

        private Type PassType => TypeOf(Blueprints + "PassTypeProxy");
        private object[] PassTypes() => Items(PassType.GetMethod("GetPassTypes").Invoke(null, null)).ToArray();

        private object ListPassTypes(object scene)
        {
            var canvas = ImpassCanvas(scene);
            return new { ok = true, width = Get(canvas, "Width"), height = Get(canvas, "Height"),
                passTypes = PassTypes().Select(item => new { name = Get(item, "Name"), index = Get(item, "Index"),
                    flags = Get(item, "ImpassBitFlags") }).ToArray() };
        }

        private object ResolvePassType(string name)
        {
            var matches = PassTypes().Where(p => String.Equals((string)Get(p, "Name"), name, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (matches.Length != 1) throw new ArgumentException("Expected one official pass type named: " + name);
            return matches[0];
        }

        private static object[] ImpassCell(object canvas, float x, float z)
        {
            var cell = new object[] { x, z, 0u, 0u };
            if (!(bool)canvas.GetType().GetMethod("WorldToCell").Invoke(canvas, cell))
                throw new ArgumentException("Position is outside the impass canvas.");
            return cell;
        }

        private object InspectImpass(object scene, string passType, string at)
        {
            var xy = at.Split(',');
            if (xy.Length != 2 || !float.TryParse(xy[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) ||
                !float.TryParse(xy[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float z) ||
                float.IsNaN(x) || float.IsNaN(z) || float.IsInfinity(x) || float.IsInfinity(z) || Math.Abs(x) > 1000000 || Math.Abs(z) > 1000000)
                throw new ArgumentException("Expected --at X,Z with finite world coordinates.");
            var canvas = ImpassCanvas(scene);
            var pass = ResolvePassType(passType);
            var cell = ImpassCell(canvas, x, z);
            return new { ok = true, passType = Get(pass, "Name"), x, z, cellX = cell[2], cellY = cell[3],
                blocked = ReadImpass(scene, canvas, pass, (uint)cell[2], (uint)cell[3]) };
        }

        private object InspectImpassPath(object scene, string passType, string at)
        {
            if (String.IsNullOrWhiteSpace(at) || at.Length > 8192) throw new ArgumentException("Supply --at as x,z;x,z route points.");
            var points = new System.Collections.Generic.List<float[]>();
            foreach (var pair in at.Split(';'))
            {
                var axis = pair.Split(',');
                if (axis.Length != 2 || !float.TryParse(axis[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) ||
                    !float.TryParse(axis[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float z) ||
                    float.IsNaN(x) || float.IsInfinity(x) || float.IsNaN(z) || float.IsInfinity(z) || Math.Abs(x) > 1000000 || Math.Abs(z) > 1000000)
                    throw new ArgumentException("Expected route points as finite x,z;x,z coordinates.");
                points.Add(new[] { x, z });
            }
            if (points.Count < 2 || points.Count > 64) throw new ArgumentException("Route must have 2..64 points.");
            object canvas = ImpassCanvas(scene), pass = ResolvePassType(passType);
            var samples = new System.Collections.Generic.List<object>();
            for (int i = 1; i < points.Count; i++)
            {
                var start = ImpassCell(canvas, points[i - 1][0], points[i - 1][1]);
                var end = ImpassCell(canvas, points[i][0], points[i][1]);
                int count = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(Convert.ToSingle(start[2]) - Convert.ToSingle(end[2])), Math.Abs(Convert.ToSingle(start[3]) - Convert.ToSingle(end[3]))) * 2f));
                if (samples.Count + count > 20000) throw new ArgumentException("Route query exceeds 20000 samples.");
                for (int step = 0; step <= count; step++)
                {
                    float t = (float)step / count;
                    var cell = ImpassCell(canvas,
                        points[i - 1][0] + (points[i][0] - points[i - 1][0]) * t,
                        points[i - 1][1] + (points[i][1] - points[i - 1][1]) * t);
                    if (samples.Count > 0)
                    {
                        var previous = samples[samples.Count - 1];
                        if (Convert.ToUInt32(Get(previous, "cellX")) == (uint)cell[2] && Convert.ToUInt32(Get(previous, "cellY")) == (uint)cell[3]) continue;
                    }
                    samples.Add(new { x = points[i - 1][0] + (points[i][0] - points[i - 1][0]) * t,
                        z = points[i - 1][1] + (points[i][1] - points[i - 1][1]) * t, cellX = (uint)cell[2], cellY = (uint)cell[3],
                        blocked = ReadImpass(scene, canvas, pass, (uint)cell[2], (uint)cell[3]) });
                }
            }
            var typed = ResolvePassType(passType);
            return new { ok = true, passType = Get(typed, "Name"), controlPoints = points.Select(point => new { x = point[0], z = point[1] }).ToArray(),
                sampledCells = samples.Count, blockedCells = samples.Cast<object>().Count(item => (bool)Get(item, "blocked")),
                blockedShare = samples.Count == 0 ? 0d : samples.Cast<object>().Count(item => (bool)Get(item, "blocked")) / (double)samples.Count, samples = samples.ToArray() };
        }

        private Change PrepareImpass(object scene, EditPlan.ImpassEdit op, Dictionary<(string, uint, uint), EditPlan.Operation> targets)
        {
            var canvas = ImpassCanvas(scene);
            if ((bool)Get(canvas, "IsReadOnly")) throw new InvalidOperationException("Impass canvas is read-only.");
            var pass = ResolvePassType(op.PassType);
            var cell = ImpassCell(canvas, op.X, op.Z);
            var cx = (uint)cell[2];
            var cy = (uint)cell[3];
            int radius = op.Size / 2;
            if (cx < radius || cy < radius || cx + radius >= (uint)Get(canvas, "Width") || cy + radius >= (uint)Get(canvas, "Height"))
                throw new ArgumentException("Impass brush footprint extends outside the canvas.");
            bool before = ReadImpass(scene, canvas, pass, cx, cy);
            string name = (string)Get(pass, "Name");
            for (int dz = -radius; dz <= radius; dz++)
                for (int dx = -radius; dx <= radius; dx++)
                    targets[(name, (uint)(cx + dx), (uint)(cy + dz))] = op;
            return new Change {
                Preview = new { op = "paintImpass", passType = Get(pass, "Name"), x = op.X, z = op.Z, cellX = cx, cellY = cy,
                    size = op.Size, previousCenterBlocked = before, blocked = op.Blocked },
                Write = () => {
                    WithImpassBrush(scene, canvas, pass, op.Blocked, op.Size, brush => {
                        using ((IDisposable)proxy.GetMethod("CreateEditContext", Type.EmptyTypes).Invoke(scene, null))
                        {
                            var t = canvas.GetType();
                            t.GetMethod("EditBegin").Invoke(canvas, null);
                            try
                            {
                                var paint = t.GetMethod("Paint", new[] { TypeOf(Blueprints + "ITerrainBlueprintComponentBrush"), typeof(uint), typeof(uint), typeof(float) });
                                paint.Invoke(canvas, new object[] { brush, cx, cy, 1f });
                            }
                            finally
                            {
                                var undoRedo = new object[2];
                                t.GetMethod("EditEnd").Invoke(canvas, undoRedo);
                                foreach (var value in undoRedo.OfType<IDisposable>()) value.Dispose();
                            }
                            Set(canvas, "IsModified", true);
                        }
                        return true;
                    });
                },
                Verify = reopened => {
                    var openedCanvas = ImpassCanvas(reopened);
                    var openedPass = ResolvePassType(op.PassType);
                    for (int dz = -radius; dz <= radius; dz++)
                        for (int dx = -radius; dx <= radius; dx++)
                        {
                            uint x = (uint)(cx + dx), y = (uint)(cy + dz);
                            if (targets[(name, x, y)] == op && ReadImpass(reopened, openedCanvas, openedPass, x, y) != op.Blocked)
                                throw new IOException($"Impass {name} cell ({x},{y}) does not match requested state after reopen.");
                        }
                }
            };
        }

        private Change PrepareImpassPath(object scene, EditPlan.ImpassPathEdit op, Dictionary<(string, uint, uint), EditPlan.Operation> targets)
        {
            var canvas = ImpassCanvas(scene);
            if ((bool)Get(canvas, "IsReadOnly")) throw new InvalidOperationException("Impass canvas is read-only.");
            object pass = ResolvePassType(op.PassType);
            var centers = new System.Collections.Generic.List<uint[]>();
            var seen = new System.Collections.Generic.HashSet<long>();
            for (int i = 1; i < op.Points.Count; i++)
            {
                var from = op.Points[i - 1]; var to = op.Points[i];
                var start = ImpassCell(canvas, from[0], from[1]);
                var end = ImpassCell(canvas, to[0], to[1]);
                float distance = Math.Max(Math.Abs(Convert.ToSingle(start[2]) - Convert.ToSingle(end[2])), Math.Abs(Convert.ToSingle(start[3]) - Convert.ToSingle(end[3])));
                int samples = Math.Max(1, (int)Math.Ceiling(distance * 2f));
                if (centers.Count + samples > 20000) throw new ArgumentException("Ford route exceeds 20000 samples.");
                for (int step = 0; step <= samples; step++)
                {
                    float t = (float)step / samples;
                    var cell = ImpassCell(canvas, from[0] + (to[0] - from[0]) * t, from[1] + (to[1] - from[1]) * t);
                    uint cx = (uint)cell[2], cy = (uint)cell[3];
                    long key = ((long)cx << 32) | cy;
                    if (seen.Add(key)) centers.Add(new[] { cx, cy });
                }
            }
            if (centers.Count < 2) throw new ArgumentException("Ford route must cover at least two distinct cells.");
            string name = (string)Get(pass, "Name");
            foreach (var c in centers) targets[(name, c[0], c[1])] = op;
            bool[] before = centers.Select(cell => ReadImpass(scene, canvas, pass, cell[0], cell[1])).ToArray();
            return new Change {
                Preview = new { op = "paintImpassPath", pathSemantic = "manual-passability-override; gameplay-unverified", passType = Get(pass, "Name"), blocked = op.Blocked,
                    controlPoints = op.Points.Select(point => new { x = point[0], z = point[1] }).ToArray(), sampledCells = centers.Count,
                    beforeBlocked = before.Count(value => value), requestedBlocked = op.Blocked },
                Write = () => {
                    WithImpassBrush(scene, canvas, pass, op.Blocked, 1, brush => {
                        using ((IDisposable)proxy.GetMethod("CreateEditContext", Type.EmptyTypes).Invoke(scene, null))
                        {
                            var t = canvas.GetType(); t.GetMethod("EditBegin").Invoke(canvas, null);
                            try
                            {
                                var paint = t.GetMethod("Paint", new[] { TypeOf(Blueprints + "ITerrainBlueprintComponentBrush"), typeof(uint), typeof(uint), typeof(float) });
                                foreach (var cell in centers) paint.Invoke(canvas, new object[] { brush, cell[0], cell[1], 1f });
                            }
                            finally
                            {
                                var undoRedo = new object[2]; t.GetMethod("EditEnd").Invoke(canvas, undoRedo);
                                foreach (var value in undoRedo.OfType<IDisposable>()) value.Dispose();
                            }
                            Set(canvas, "IsModified", true);
                        }
                        return true;
                    });
                },
                Verify = reopened => {
                    var reopenedCanvas = ImpassCanvas(reopened);
                    var reopenedPass = ResolvePassType(op.PassType);
                    foreach (var c in centers)
                        if (targets[(name, c[0], c[1])] == op && ReadImpass(reopened, reopenedCanvas, reopenedPass, c[0], c[1]) != op.Blocked)
                            throw new IOException($"Impass {name} path cell ({c[0]},{c[1]}) did not persist.");
                }
            };
        }

        private T WithImpassBrush<T>(object scene, object canvas, object pass, bool blocked, int size, Func<object,T> use)
        {
            const string overlays = "OverlayImpassMapPassTypes";
            object old = Get(scene, overlays);
            try
            {
                Set(scene, overlays, TypedArray(PassType, new[] { pass }));
                var type = TypeOf(Blueprints + (blocked ? "ImpassMapBlueprintComponentBrush" : "ImpassMapBlueprintComponentEraserBrush"));
                using (var brush = (IDisposable)Activator.CreateInstance(type, canvas))
                {
                    Set(brush, "Shape", Enum.Parse(TypeOf(Blueprints + "BrushShapeProxy"), "Square"));
                    Set(brush, "Size", size);
                    return use(brush);
                }
            }
            finally { Set(scene, overlays, old); }
        }

        private bool ReadImpass(object scene, object canvas, object pass, uint cx, uint cy)
        {
            var point = new object[] { cx, cy, 0f, 0f };
            if (!(bool)canvas.GetType().GetMethod("CellToWorld").Invoke(canvas, point))
                throw new ArgumentException("Impass cell is outside the canvas.");
            var vector = TypeOf("Essence.Editor.Bridge.Interop.Vector3fProxy");
            object origin = Activator.CreateInstance(vector, point[2], 300f, point[3]);
            object down = Activator.CreateInstance(vector, 0f, -1f, 0f);
            object ray = Activator.CreateInstance(TypeOf("Essence.Editor.Bridge.Interop.Ray3fProxy"), origin, down);
            var camera = new ImpassRayCamera(TypeOf("Essence.Editor.Bridge.Rendering.ICamera"), ray).GetTransparentProxy();
            var pixel = Activator.CreateInstance(TypeOf("Essence.Editor.Bridge.Interop.Vector2fProxy"), 0f, 0f);
            string status = WithImpassBrush(scene, canvas, pass, true, 1, brush => {
                var args = new[] { brush, camera, pixel, null };
                if (!(bool)canvas.GetType().GetMethod("Status").Invoke(canvas, args))
                    throw new InvalidOperationException("Bridge could not query impass status at requested cell.");
                return (string)args[3];
            });
            var resources = Assembly.Load(bridge.GetReferencedAssemblies().Single(refName => refName.Name == "Essence.Editor.Bridge.Resources"));
            var text = resources.GetType("Essence.Editor.Bridge.Resources.Text", true);
            string label = status.Substring(status.LastIndexOf(" | ", StringComparison.Ordinal) + 3);
            foreach (var blocked in new[] { true, false })
            {
                string key = "ImpassMapBlueprintComponent_Status_" + (blocked ? "Impassable" : "Passable");
                string value = (string)text.GetProperty(key, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
                if (label == value) return blocked;
            }
            throw new InvalidOperationException("Unexpected Bridge impass status: " + status);
        }

        // The Bridge editor status API needs only a vertical camera ray, not a render viewport.
        private sealed class ImpassRayCamera : RealProxy
        {
            private readonly object ray;
            internal ImpassRayCamera(Type cameraType, object ray) : base(cameraType) { this.ray = ray; }
            public override IMessage Invoke(IMessage message)
            {
                var call = (IMethodCallMessage)message;
                if (call.MethodName != "PixelToRay")
                    return new ReturnMessage(new NotSupportedException(call.MethodName), call);
                return new ReturnMessage(ray, null, 0, call.LogicalCallContext, call);
            }
        }
    }
}
