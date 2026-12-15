using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AoE4MapCLI.BridgeHost
{
    internal sealed partial class EditPlan
    {
        internal sealed class SplineEdit : Operation
        {
            internal string Name, Layer, Mode;
            internal bool Wall, Delete;
            internal List<float[]> Points;
            internal IDictionary<string, object> Values;
        }

        private static SplineEdit ParseSpline(IDictionary<string, object> op, string action, HashSet<string> keys)
        {
            var kind = Text(op, "kind");
            var edit = new SplineEdit { Name = Text(op, "name"), Layer = Text(op, "layer"), Wall = kind == "wall",
                Delete = action == "deleteSpline", Values = Properties(op, true) };
            if (!edit.Wall && kind != "road") throw new ArgumentException("Expected spline kind road or wall.");
            if (edit.Delete) Fields(op, "kind", "name", "layer");
            else
            {
                Fields(op, "kind", "name", "layer", "mode", "points", "properties");
                if (op.Count == 4) throw new ArgumentException("No spline changes.");
                if (op.ContainsKey("mode"))
                {
                    edit.Mode = Text(op, "mode");
                    if (edit.Wall || !new[] { "Linear", "CatRom", "BSpline" }.Contains(edit.Mode))
                        throw new ArgumentException("Only roads support Linear, CatRom or BSpline mode.");
                }
                if (op.ContainsKey("points"))
                {
                    edit.Points = ParsePoints(op["points"], 2);
                    for (int i = 1; i < edit.Points.Count; i++)
                    {
                        var a = edit.Points[i - 1];
                        var b = edit.Points[i];
                        if (Math.Pow(a[0] - b[0], 2) + Math.Pow(a[1] - b[1], 2) < 0.25)
                            throw new ArgumentException("Separate control points by at least 0.5 world units.");
                    }
                }
                if (edit.Values.ContainsKey("Width")) Number(edit.Values, "Width", 0.5f, 32f);
                if (edit.Values.ContainsKey("Tiling")) Number(edit.Values, "Tiling", 0.01f, 1000f);
            }
            if (!keys.Add("spline:" + edit.Layer.ToUpperInvariant() + ":" + edit.Name.ToUpperInvariant()))
                throw new ArgumentException("Conflicting spline operations: " + edit.Name);
            return edit;
        }
    }

    internal sealed partial class ScenarioCommands
    {
        private void UpdatePoints(object path, List<float[]> coordinates, string pointType)
        {
            var points = (IList)Get(path, "Children");
            // The native collection supports item changes but rejects Reset (Clear).
            for (int i = 0; i < coordinates.Count; i++)
            {
                var point = i < points.Count ? points[i] : Activator.CreateInstance(TypeOf(Blueprints + pointType));
                Set(point, "Position", Vector(coordinates[i]));
                if (i == points.Count) points.Add(point);
            }
            while (points.Count > coordinates.Count) points.RemoveAt(points.Count - 1);
        }

        private static object FindSpline(object layer, EditPlan.SplineEdit op)
        {
            var children = Items(Get(layer, "Children"));
            var lines = op.Wall ? children.Where(o => KindOf(o) == "SlottedSplineGroup").SelectMany(g => Items(Get(g, "Children")))
                : children.Where(o => KindOf(o) == "Spline");
            var matches = lines.Where(line => String.Equals((string)Get(line, "DisplayName"), op.Name, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
            if (matches.Length > 1) throw new ArgumentException("Ambiguous spline: " + op.Name);
            return matches.SingleOrDefault();
        }

        private static object SingleStrip(object line)
        {
            var components = Items(Get(line, "Components")).ToArray();
            if (components.Length != 1 || components[0].GetType().Name != "StripBlueprintComponent")
                throw new ArgumentException("Road editing requires exactly one strip and no other components.");
            return components[0];
        }

        private Change PrepareSpline(object scene, EditPlan.SplineEdit op)
        {
            object layer = FindLayer(scene, op.Layer) ?? throw new ArgumentException("Missing spline layer: " + op.Layer);
            object line = FindSpline(layer, op) ?? throw new ArgumentException("Missing spline: " + op.Name);
            var parent = RequireWritableParent(line);
            if (op.Wall) RequireWritableParent(parent);
            object target = op.Wall ? line : SingleStrip(line);
            if (!op.Wall) RequireWritableParent(target);
            if (Items(Get(line, "Children")).Any(p => (bool)Get(p, "IsReadOnly") || (bool)Get(p, "IsLocked")))
                throw new ArgumentException("Cannot edit a spline with protected points.");
            var properties = BindFields(target.GetType(), op.Wall ? "Seed CanPlaceOverImpass Comment" :
                "Width Tiling RemoveGrass MirrorX MirrorY OnSnow AllowDecalBake Offset WidthVariation Comment", op.Values);
            var points = op.Points ?? Items(Get(line, "Children")).Select(p => Coordinates(Get(p, "Position"))).ToList();
            if (!op.Delete)
            {
                float width = op.Wall ? 0 : (float)(properties.TryGetValue("Width", out var value) ? value : Get(target, "Width"));
                foreach (var p in points)
                    foreach (int dx in new[] { -1, 1 }) foreach (int dz in new[] { -1, 1 })
                        LandHeight(scene, p[0] + dx * width, p[1] + dz * width);
            }
            return new Change {
                Preview = new { op = op.Delete ? "deleteSpline" : "editSpline", kind = op.Wall ? "wall" : "road",
                    name = op.Name, layer = op.Layer, mode = op.Mode, points, properties = op.Values },
                Write = () => {
                    using var context = (IDisposable)proxy.GetMethod("CreateEditContext", Type.EmptyTypes).Invoke(scene, null);
                    if (op.Delete)
                    {
                        var siblings = (IList)Get(parent, "Children");
                        if (op.Wall && siblings.Count == 1) ((IList)Get(layer, "Children")).Remove(parent);
                        else siblings.Remove(line);
                    }
                    else
                    {
                        if (op.Points != null) UpdatePoints(line, points, op.Wall ? "SlottedSplineEndPointBlueprint" : "ControlPointBlueprint");
                        if (op.Mode != null) SetEnum(line, "PositionSplineMode", op.Mode);
                        WriteFields(target, properties);
                    }
                    MarkEntityLayerModified(scene, layer);
                },
                Verify = reopened => {
                    var actual = FindSpline(FindLayer(reopened, op.Layer), op);
                    if ((actual == null) != op.Delete) throw new IOException("Unexpected spline after reopen: " + op.Name);
                    if (op.Delete) return;
                    VerifyFields(op.Wall ? actual : SingleStrip(actual), properties);
                    if (op.Mode != null && Get(actual, "PositionSplineMode").ToString() != op.Mode)
                        throw new IOException("Spline mode changed: " + op.Name);
                    var children = (IList)Get(actual, "Children");
                    if (children.Count != points.Count) throw new IOException("Spline point count changed: " + op.Name);
                    for (int i = 0; i < children.Count; i++) VerifyVector(Get(children[i], "Position"), points[i], "Spline point");
                }
            };
        }
    }
}
