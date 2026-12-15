using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AoE4MapCLI.BridgeHost
{
    internal sealed partial class ScenarioCommands
    {
        private sealed class WallInfo
        {
            public string name { get; set; }
            public string layer { get; set; }
            public string blueprint { get; set; }
            public uint nativePlayerId { get; set; }
            public RoadPoint[] points { get; set; }
        }

        private IEnumerable<WallInfo> ReadWallSplines(object layer)
        {
            var groupType = TypeOf(Blueprints + "SlottedSplineGroupBlueprint");
            foreach (var group in Items(Get(layer, "Children")).Where(groupType.IsInstanceOfType))
            foreach (var line in Items(Get(group, "Children")))
                yield return new WallInfo {
                    name = (string)Get(line, "DisplayName"), layer = (string)Get(layer, "Name"),
                    blueprint = (string)Get(line, "Blueprint"), nativePlayerId = (uint)Get(line, "PlayerID"),
                    points = Items(Get(line, "Children")).Select(point => {
                        var position = Get(point, "Position");
                        return new RoadPoint { x = (float)Get(position, "X"), z = (float)Get(position, "Y") };
                    }).ToArray()
                };
        }

        private object InspectWallSplines(object scene, string query)
        {
            var results = Items(Get(scene, "Children")).SelectMany(ReadWallSplines).Where(wall =>
                String.IsNullOrWhiteSpace(query) || Contains(wall.name, query) || Contains(wall.layer, query) || Contains(wall.blueprint, query)).ToArray();
            return new { ok = true, query, total = results.Length, walls = results.Take(100).ToArray() };
        }

        private Change PrepareWallSpline(object scene, EditPlan.WallSplineEdit op, ILookup<string, CatalogEntry> catalog, HashSet<string> addedLayers)
        {
            var entries = catalog[op.Blueprint].Take(2).ToArray();
            if (entries.Length != 1) throw new ArgumentException("Unknown or ambiguous entity blueprint: " + op.Blueprint);
            string blueprint = entries[0].Id;
            if ((!Contains(blueprint, "wall") && !Contains(blueprint, "palisade")) ||
                Contains(blueprint, "_bastion") || Contains(blueprint, "_gate") || Contains(blueprint, "_tower"))
                throw new ArgumentException("Use a wall or palisade body blueprint, not a gate, tower or bastion: " + blueprint);
            var owner = op.Owner == 0 ? 0u : (uint)NativePlayerId(op.Owner);
            var layer = FindLayer(scene, op.Layer);
            if (layer == null && !addedLayers.Contains(op.Layer)) throw new ArgumentException("Layer not found (add it earlier in the plan): " + op.Layer);
            if (layer != null && ((bool)Get(layer, "IsLocked") || (bool)Get(layer, "IsReadOnly")))
                throw new ArgumentException("Layer is locked or read-only: " + op.Layer);
            if (layer != null && ReadWallSplines(layer).Any(wall => String.Equals(wall.name, op.Name, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException("Wall spline already exists in layer: " + op.Name);
            foreach (var point in op.Points) LandHeight(scene, point[0], point[1]);
            var expected = op.Points.Select(point => new RoadPoint { x = point[0], z = point[1] }).ToArray();
            return new Change {
                Preview = new { op = "addWallSpline", name = op.Name, layer = op.Layer, blueprint, owner = op.Owner, points = expected },
                Write = () => {
                    using var editContext = (IDisposable)proxy.GetMethod("CreateEditContext", Type.EmptyTypes).Invoke(scene, null);
                    // The slotted spline generates wall spans and corner/end pieces; an ordinary WallBlueprintComponent is a different editor tool.
                    var group = Activator.CreateInstance(TypeOf(Blueprints + "SlottedSplineGroupBlueprint"));
                    var line = Activator.CreateInstance(TypeOf(Blueprints + "SlottedSplineBlueprint"));
                    Set(line, "Blueprint", blueprint);
                    Set(line, "DisplayName", op.Name);
                    Set(line, "PlayerID", owner);
                    var children = (IList)Get(line, "Children");
                    while (children.Count > expected.Length) children.RemoveAt(children.Count - 1);
                    var endpointType = TypeOf(Blueprints + "SlottedSplineEndPointBlueprint");
                    var positionType = endpointType.GetProperty("Position").PropertyType;
                    for (int i = 0; i < expected.Length; i++)
                    {
                        var pt = expected[i];
                        var node = i < children.Count ? children[i] : Activator.CreateInstance(endpointType);
                        Set(node, "Position", Activator.CreateInstance(positionType, pt.x, pt.z));
                        if (i == children.Count) children.Add(node);
                    }
                    ((IList)Get(group, "Children")).Add(line);
                    var target = FindLayer(scene, op.Layer) ?? throw new InvalidOperationException("Layer was not created: " + op.Layer);
                    ((IList)Get(target, "Children")).Add(group);
                    MarkEntityLayerModified(scene, target);
                },
                Verify = reopened => {
                    var target = FindLayer(reopened, op.Layer) ?? throw new IOException("Wall layer did not persist: " + op.Layer);
                    var actual = ReadWallSplines(target).SingleOrDefault(wall => wall.name == op.Name);
                    if (actual == null || actual.nativePlayerId != owner || !String.Equals(actual.blueprint, blueprint, StringComparison.OrdinalIgnoreCase) ||
                        actual.points.Length != expected.Length || !actual.points.Zip(expected, (a, b) =>
                            Math.Abs(a.x - b.x) <= 0.01f && Math.Abs(a.z - b.z) <= 0.01f).All(match => match))
                        throw new IOException("Native slotted wall properties did not persist: " + op.Name);
                }
            };
        }
    }
}
