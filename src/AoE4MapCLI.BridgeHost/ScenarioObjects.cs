using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AoE4MapCLI.BridgeHost
{
    internal sealed partial class EditPlan
    {
        internal sealed class ObjectEdit : Operation
        {
            internal string Op, Layer, ToLayer, Name, NewName, Kind, Asset;
            internal float? X, Y, Z, Yaw;
            internal float[] Scale;
            internal int? Owner;
            internal List<float[]> Points;
            internal IDictionary<string, object> Values;
        }

        private static string ObjectKey(string layer, string name) => "object:" + layer.ToUpperInvariant() + ":" + name.ToUpperInvariant();

        private static ObjectEdit ParseObject(IDictionary<string, object> op, string action, HashSet<string> keys)
        {
            var edit = new ObjectEdit { Op = action, Layer = Text(op, "layer"), Name = Text(op, "name"), Values = Properties(op, true) };
            bool add = action == "addObject", copy = action == "copyObject";
            if (action == "deleteObject") Fields(op, "layer", "name");
            else
            {
                Fields(op, "name", "layer", "newName", "toLayer", "kind", "asset", "x", "y", "z", "yawDegrees", "scale", "owner", "points", "properties");
                if (add)
                {
                    edit.Kind = Text(op, "kind");
                    if (!ScenarioCommands.ObjectKinds.Contains(edit.Kind) || op.ContainsKey("newName") || op.ContainsKey("toLayer"))
                        throw new ArgumentException("Invalid addObject kind or destination.");
                    if (new[] { "Squad", "Visual", "Splat", "Decal", "ScarMarker" }.Contains(edit.Kind))
                        edit.Asset = Text(op, "asset", 512);
                    else if (op.ContainsKey("asset")) throw new ArgumentException("This object kind does not take an asset.");
                    if (edit.Kind == "WaypointPath" ? !op.ContainsKey("points") : !op.ContainsKey("x"))
                        throw new ArgumentException("Supply points for a path, x/z for a placed object.");
                }
                else if (op.ContainsKey("kind") || op.ContainsKey("asset") || op.Count == 3)
                    throw new ArgumentException("Edit the existing object without kind or asset.");
                if (op.ContainsKey("x") || op.ContainsKey("z"))
                {
                    edit.X = Number(op, "x");
                    edit.Z = Number(op, "z");
                }
                if (op.ContainsKey("y")) edit.Y = Number(op, "y");
                if (op.ContainsKey("yawDegrees")) edit.Yaw = Number(op, "yawDegrees", -360, 360);
                if (op.ContainsKey("points")) edit.Points = ParsePoints(op["points"], 2);
                if (op.ContainsKey("owner"))
                {
                    if (!(op["owner"] is int owner) || owner < 0 || owner > 16) throw new ArgumentException("Expected owner 0..16.");
                    edit.Owner = owner;
                }
                if (op.TryGetValue("scale", out var value))
                {
                    if (!(value is object[] parts) || parts.Length < 2 || parts.Length > 3) throw new ArgumentException("Expected 2D or 3D scale.");
                    edit.Scale = parts.Select(p => TryCoordinate(p, out float n) && n > 0 && n <= 256 ? n :
                        throw new ArgumentException("Scale must be in (0,256].")).ToArray();
                }
            }
            edit.ToLayer = op.ContainsKey("toLayer") ? Text(op, "toLayer") : edit.Layer;
            edit.NewName = copy || op.ContainsKey("newName") ? Text(op, "newName") : edit.Name;
            var source = ObjectKey(edit.Layer, edit.Name);
            var dest = ObjectKey(edit.ToLayer, edit.NewName);
            if (!copy && !keys.Add(source) || (copy || dest != source) && !keys.Add(dest) || copy && source == dest)
                throw new ArgumentException("Conflicting object name or operation: " + edit.Name);
            return edit;
        }
    }

    internal sealed partial class ScenarioCommands
    {
        internal static readonly string[] ObjectKinds = { "Visual", "Squad", "Splat", "Decal", "Light", "FogVolume", "ScarMarker", "WaypointPath" };
        private const string ObjectFields = "Comment ExcludeFromGame ExcludeFromScenarioReferences";

        private static string EditableFields(string kind)
        {
            switch (kind)
            {
                case "Entity": return ObjectFields + " Scale DisplayName GroupNames ApplyPlacementConstraint Offset AlignConstraint HeightConstraint OffsetConstraint";
                case "Visual": return ObjectFields + " Scale IsSelectable Offset AlignConstraint HeightConstraint OffsetConstraint";
                case "Squad": return ObjectFields + " GroupNames";
                case "Splat": return ObjectFields + " MirrorX MirrorY Colour RemoveGrass OnSnow AllowDecalBake";
                case "Decal": return ObjectFields + " Colour AngleThreshold EmissiveIntensity DecalType";
                case "Light": return ObjectFields + " Colour LightType Intensity AttenuationStart AttenuationEnd CastShadows SpotInner SpotOuter";
                case "FogVolume": return ObjectFields + " Emissive Albedo FogVolumeType Phase Extinction AttenuationStart AttenuationEnd NoiseAmplitude MaxNoiseDisplacement NoiseAnimationSpeed";
                case "ScarMarker": return ObjectFields + " HeightConstraint";
                default: return ObjectFields;
            }
        }

        private static string KindOf(object obj) => obj.GetType().Name.Replace("Blueprint", "");
        private static string ObjectName(object obj) =>
            (string)(TryGet(obj, "Name") ?? TryGet(obj, "DisplayName"));

        private static IEnumerable<object> NamedObjects(object layer, string name) =>
            layer == null ? Enumerable.Empty<object>() : Items(Get(layer, "Children")).Where(o =>
                String.Equals(ObjectName(o), name, StringComparison.OrdinalIgnoreCase));

        private static float[] Coordinates(object v)
        {
            if (v == null) return null;
            return (TryGet(v, "Z") == null ? new[] { "X", "Y" } : new[] { "X", "Y", "Z" }).Select(k => (float)Get(v, k)).ToArray();
        }

        private static float[] ObjectRotation(object value)
        {
            if (value == null) return null;
            if (value.GetType().Name == "Matrix3fProxy") return OrientationSummary(value);
            if (value.GetType().Name == "QuaternionfProxy") return new[] { "X", "Y", "Z", "W" }.Select(k => (float)Get(value, k)).ToArray();
            return null;
        }

        private static object ObjectDetails(object o, string layer)
        {
            string kind = KindOf(o);
            object scale = TryGet(o, "Scale");
            var orientation = TryGet(o, "Orientation");
            return new {
                kind, layer, name = ObjectName(o), blueprint = TryGet(o, "Blueprint") as string, markerType = TryGet(o, "Type") as string,
                locked = TryGet(o, "IsLocked"), readOnly = TryGet(o, "IsReadOnly"), nativePlayerId = TryGet(o, "PlayerID"),
                position = Coordinates(TryGet(o, "Position")), scale = scale is float ? scale : Coordinates(scale),
                rotation = TryGet(o, "Rotation") is float angle ? (float?)angle : null, orientation = ObjectRotation(orientation),
                points = kind == "WaypointPath" || kind == "Spline" ? Items(Get(o, "Children")).Select(p => Coordinates(Get(p, "Position"))).ToArray() : null,
                properties = ReadFields(o, EditableFields(kind))
            };
        }

        private object InspectObjects(object scene, string query)
        {
            var matches = Items(Get(scene, "Children")).SelectMany(l => Items(Get(l, "Children")).Select(o =>
                (layer: (string)Get(l, "Name"), obj: o))).Where(item => String.IsNullOrWhiteSpace(query) ||
                    Contains(item.layer, query) || Contains(KindOf(item.obj), query) || Contains(ObjectName(item.obj), query) ||
                    Contains(TryGet(item.obj, "Blueprint") as string, query)).ToArray();
            return new { ok = true, query, total = matches.Length, editableKinds = ObjectKinds,
                countsByKind = matches.GroupBy(m => KindOf(m.obj)).ToDictionary(g => g.Key, g => g.Count()),
                objects = matches.Take(100).Select(m => ObjectDetails(m.obj, m.layer)).ToArray() };
        }

        private object Vector(params float[] components) => Activator.CreateInstance(
            TypeOf("Essence.Editor.Bridge.Interop.Vector" + components.Length + "fProxy"), components.Cast<object>().ToArray());

        private static void VerifyVector(object value, float[] expected, string label)
        {
            if (expected == null) return;
            var actual = Coordinates(value);
            if (actual.Length != expected.Length || !actual.Zip(expected, (a, b) => Math.Abs(a - b) <= 0.01).All(v => v))
                throw new IOException($"{label}: read [{String.Join(",", actual)}], expected [{String.Join(",", expected)}].");
        }

        private Change PrepareObject(object scene, EditPlan.ObjectEdit op, HashSet<string> addedLayers, HashSet<string> symbols)
        {
            bool add = op.Op == "addObject", copy = op.Op == "copyObject", delete = op.Op == "deleteObject";
            object layer = FindLayer(scene, op.Layer);
            object destination = FindLayer(scene, op.ToLayer);
            if (destination == null && !addedLayers.Contains(op.ToLayer) ||
                destination != null && ((bool)Get(destination, "IsLocked") || (bool)Get(destination, "IsReadOnly")))
                throw new ArgumentException("Missing, locked or read-only layer: " + op.ToLayer);
            object source = null;
            if (!add)
            {
                var hits = NamedObjects(layer, op.Name).Take(2).ToArray();
                if (hits.Length != 1) throw new ArgumentException("Expected one named object: " + op.Name);
                source = hits[0];
                RequireWritableParent(source);
            }
            string kind = add ? op.Kind : KindOf(source);
            if (!ObjectKinds.Contains(kind)) throw new ArgumentException("Unsupported object kind: " + kind);
            if (NamedObjects(destination, op.NewName).Any(o => !ReferenceEquals(o, source)))
                throw new ArgumentException("Object name already in use: " + op.NewName);
            bool path = kind == "WaypointPath", symbol = path || kind == "ScarMarker";
            if (symbol && !delete && (add || copy || op.NewName != op.Name))
            {
                if (!System.Text.RegularExpressions.Regex.IsMatch(op.NewName, @"\A[A-Za-z_][A-Za-z0-9_]{0,63}\z") ||
                    !symbols.Add(op.NewName) || Items(Get(scene, "Children")).SelectMany(l => NamedObjects(l, op.NewName)).Any())
                    throw new ArgumentException("Invalid or duplicate scenario symbol: " + op.NewName);
            }
            var type = TypeOf(Blueprints + kind + "Blueprint");
            var fields = BindFields(type, EditableFields(kind), op.Values);
            if (fields.TryGetValue("Scale", out object scale) && !((float)scale > 0 && (float)scale <= 256))
                throw new ArgumentException("Scale must be in (0,256].");
            if (op.Owner.HasValue)
            {
                if (kind != "Squad") throw new ArgumentException("Only squads take owner.");
                if (op.Owner != 0 && !PlayerItems(scene).Any(p => Convert.ToInt32(Get(p, "PlayerID")) == NativePlayerId(op.Owner.Value)))
                    throw new ArgumentException("Player slot not found: " + op.Owner);
                fields.Add("PlayerID", op.Owner == 0 ? 0u : (uint)NativePlayerId(op.Owner.Value));
            }
            var entry = op.Asset == null ? null : Asset(kind, op.Asset);
            if (entry != null && (Type)Get(entry.Descriptor, "BlueprintType") != type)
                throw new ArgumentException("Asset creates a different object kind.");
            bool flat = kind == "Splat";
            if (path && (op.X.HasValue || op.Y.HasValue) || !path && op.Points != null || flat && op.Y.HasValue ||
                op.Scale != null && op.Scale.Length != (flat ? 2 : kind == "Decal" || kind == "FogVolume" ? 3 : 0))
                throw new ArgumentException("Invalid transform or path for " + kind);
            if (op.Points != null) foreach (var p in op.Points) LandHeight(scene, p[0], p[1]);
            float[] position = null, orientation = null;
            if (op.X.HasValue)
            {
                float x = op.X.Value, z = op.Z.Value, ground = LandHeight(scene, x, z);
                position = flat ? new[] { x, z } : new[] { x, op.Y ?? ground, z };
            }
            else if (op.Y.HasValue)
            {
                position = Coordinates(Get(source, "Position"));
                position[1] = op.Y.Value;
            }
            object rotation = null;
            if (op.Yaw.HasValue)
            {
                float angle = op.Yaw.Value * (float)(Math.PI / 180);
                if (flat) fields.Add("Rotation", angle);
                else
                {
                    Type matrix = type.GetProperty("Orientation")?.PropertyType;
                    if (matrix?.Name != "Matrix3fProxy" && matrix?.Name != "QuaternionfProxy") throw new ArgumentException("No yaw on " + kind);
                    rotation = matrix.GetMethod("MakeRotateY", new[] { typeof(float) }).Invoke(null, new object[] { angle });
                    orientation = ObjectRotation(rotation);
                }
            }
            string expectedAsset = null;
            return new Change {
                Preview = new { op = op.Op, kind, layer = op.Layer, name = op.Name, destination = op.ToLayer, newName = op.NewName,
                    asset = op.Asset, position, points = op.Points, properties = op.Values, owner = op.Owner, yawDegrees = op.Yaw, scale = op.Scale },
                Write = () => {
                    using var context = (IDisposable)proxy.GetMethod("CreateEditContext", Type.EmptyTypes).Invoke(scene, null);
                    var target = FindLayer(scene, op.ToLayer);
                    if (!add && !copy && (delete || !ReferenceEquals(target, layer)))
                    {
                        ((IList)Get(layer, "Children")).Remove(source);
                        MarkEntityLayerModified(scene, layer);
                    }
                    if (delete) return;
                    object obj = source;
                    if (copy) obj = type.GetMethod("Clone").Invoke(source, null);
                    if (add) obj = entry == null ? Activator.CreateInstance(type) :
                        entry.Descriptor.GetType().GetMethod("CreateBlueprint").Invoke(entry.Descriptor, new[] { scene, null });
                    if (!type.IsInstanceOfType(obj)) throw new IOException("Cannot create " + kind);
                    Set(obj, symbol ? "Name" : "DisplayName", op.NewName);
                    if (position != null) Set(obj, "Position", Vector(position));
                    if (op.Scale != null) Set(obj, "Scale", Vector(op.Scale));
                    if (rotation != null) Set(obj, "Orientation", rotation);
                    if (op.Points != null) UpdatePoints(obj, op.Points, "WaypointBlueprint");
                    WriteFields(obj, fields);
                    expectedAsset = TryGet(obj, "Blueprint") as string ?? TryGet(obj, "Type") as string;
                    if (entry != null && String.IsNullOrWhiteSpace(expectedAsset)) throw new IOException("Asset not resolved: " + entry.Id);
                    if (add || copy || !ReferenceEquals(layer, target)) ((IList)Get(target, "Children")).Add(obj);
                    MarkEntityLayerModified(scene, target);
                },
                Verify = reopened => {
                    bool moved = !String.Equals(op.Layer, op.ToLayer, StringComparison.OrdinalIgnoreCase) ||
                        !String.Equals(op.Name, op.NewName, StringComparison.OrdinalIgnoreCase);
                    if ((delete || !add && !copy && moved) && NamedObjects(FindLayer(reopened, op.Layer), op.Name).Any())
                        throw new IOException("Original object remains: " + op.Name);
                    if (delete) return;
                    var hits = NamedObjects(FindLayer(reopened, op.ToLayer), op.NewName).Take(2).ToArray();
                    if (hits.Length != 1 || hits[0].GetType() != type) throw new IOException($"{kind} did not persist: {op.NewName}");
                    var obj = hits[0];
                    if (expectedAsset != (TryGet(obj, "Blueprint") as string ?? TryGet(obj, "Type") as string))
                        throw new IOException("Asset changed: " + op.NewName);
                    VerifyFields(obj, fields);
                    if (position != null) VerifyVector(Get(obj, "Position"), position, "Position");
                    if (op.Scale != null) VerifyVector(Get(obj, "Scale"), op.Scale, "Scale");
                    if (orientation != null)
                    {
                        var actual = ObjectRotation(Get(obj, "Orientation"));
                        bool Close(int sign) => actual.Zip(orientation, (a, b) => Math.Abs(a - sign * b) < 0.001).All(v => v);
                        if (!Close(1) && !(orientation.Length == 4 && Close(-1))) throw new IOException("Orientation changed: " + op.NewName);
                    }
                    if (op.Points != null)
                    {
                        var points = (IList)Get(obj, "Children");
                        if (points.Count != op.Points.Count) throw new IOException("Path length changed.");
                        for (int i = 0; i < points.Count; i++) VerifyVector(Get(points[i], "Position"), op.Points[i], "Waypoint");
                    }
                }
            };
        }
    }
}
