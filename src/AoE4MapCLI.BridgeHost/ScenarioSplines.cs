using System;
using System.Collections;
using System.Linq;
using System.Collections.Generic;
using System.IO;

namespace AoE4MapCLI.BridgeHost
{
    internal sealed partial class ScenarioCommands
    {
        private object ListSplineComponents(object scene, string query)
        {
            var factory = Activator.CreateInstance(TypeOf(Blueprints + "SplineBrowsableBlueprintFactory"), System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic, null, null, null);
            var descriptors = Items(factory.GetType().GetMethod("GetBrowsableBlueprints").Invoke(factory, null));
            var list = descriptors.Select(descriptor => new {
                type = descriptor.GetType().FullName,
                displayName = TryGet(descriptor, "DisplayName"),
                description = TryGet(descriptor, "Description"),
                path = TryGet(descriptor, "Path"),
                blueprintType = (TryGet(descriptor, "BlueprintType") as Type)?.FullName,
                transformedBlueprintType = (TryGet(descriptor, "TransformedBlueprintType") as Type)?.FullName
            }).Where(item => String.IsNullOrWhiteSpace(query) ||
                Contains(Convert.ToString(item.displayName), query) || Contains(Convert.ToString(item.path), query) ||
                Contains(Convert.ToString(item.type), query)).ToArray();
            return new { ok = true, query, total = list.Length, components = list };
        }

        private const string StripRoot = @"data:art\scenarios\textures\splats\";

        private object ListStripMaterials(string query)
        {
            var find = TypeOf("Essence.Editor.Bridge.FileSystem.FileSystemProxy")
                .GetMethod("FindFiles", new[] { typeof(string), typeof(SearchOption) });
            var files = (string[])find.Invoke(null, new object[] { StripRoot + "*.rrmaterial", SearchOption.AllDirectories });
            var matches = files.Where(file => file.StartsWith(StripRoot, StringComparison.OrdinalIgnoreCase))
                .Select(file => Path.ChangeExtension(file.Substring(StripRoot.Length), null).Replace((char)92, '/'))
                .Where(id => Contains(id, query)).OrderBy(id => id, StringComparer.OrdinalIgnoreCase).ToArray();
            return new { ok = true, query, total = matches.Length, materials = matches.Take(100).ToArray() };
        }

        private static string NormalizeStripId(string id)
        {
            if (id == null) return null;
            id = id.Replace((char)92, '/');
            const string root = "art/scenarios/textures/splats/";
            foreach (string prefix in new[] { "data:" + root, "generic:" + root, root })
                if (id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) { id = id.Substring(prefix.Length); break; }
            return Path.ChangeExtension(id, null);
        }

        private sealed class RoadPoint
        {
            public float x { get; set; }
            public float z { get; set; }
        }

        private sealed class RoadInfo
        {
            public string name { get; set; }
            public string layer { get; set; }
            public string material { get; set; }
            public float width { get; set; }
            public string positionSplineMode { get; set; }
            public float? optimumMaterialWidth { get; set; }
            public RoadPoint[] points { get; set; }
        }

        private IEnumerable<RoadInfo> ReadRoadStrips(object layer)
        {
            var splineType = TypeOf(Blueprints + "SplineBlueprint");
            var stripType = TypeOf(Blueprints + "StripBlueprintComponent");
            foreach (var spline in Items(Get(layer, "Children")).Where(splineType.IsInstanceOfType))
            {
                foreach (var strip in Items(Get(spline, "Components")).Where(stripType.IsInstanceOfType))
                {
                    object[] args = { 0f };
                    bool optimum = (bool)stripType.GetMethod("GetOptimumWidth").Invoke(strip, args);
                    yield return new RoadInfo {
                        name = (string)Get(spline, "DisplayName"), layer = (string)Get(layer, "Name"),
                        material = NormalizeStripId((string)Get(strip, "Blueprint")), width = (float)Get(strip, "Width"),
                        positionSplineMode = Get(spline, "PositionSplineMode").ToString(), optimumMaterialWidth = optimum ? (float?)args[0] : null,
                        points = Items(Get(spline, "Children")).Select(point => {
                            var v = Get(point, "Position"); return new RoadPoint { x = (float)Get(v, "X"), z = (float)Get(v, "Y") };
                        }).ToArray()
                    };
                }
            }
        }

        private object InspectRoadSplines(object scene, string query)
        {
            var results = Items(Get(scene, "Children")).SelectMany(ReadRoadStrips)
                .Where(road => query == null || Contains(road.name, query) || Contains(road.layer, query) || Contains(road.material, query)).ToArray();
            return new { ok = true, query, total = results.Length, roads = results.Take(100).ToArray() };
        }

        private Change PrepareRoadSpline(object scene, EditPlan.RoadSplineEdit op, HashSet<string> addedLayers)
        {
            string material = op.Material.Replace((char)92, '/');
            if (!System.Text.RegularExpressions.Regex.IsMatch(material, @"\A[A-Za-z0-9_-]+(?:/[A-Za-z0-9_-]+)*\z"))
                throw new ArgumentException("Use a relative strip material ID returned by list-strip-materials.");
            var exists = TypeOf("Essence.Editor.Bridge.FileSystem.FileSystemProxy").GetMethod("FileExists", new[] { typeof(string) });
            string materialPath = StripRoot + material.Replace('/', (char)92) + ".rrmaterial";
            if (!(bool)exists.Invoke(null, new object[] { materialPath }))
                throw new ArgumentException("Installed strip material not found: " + material);
            var splineType = TypeOf(Blueprints + "SplineBlueprint");
            var layer = FindLayer(scene, op.Layer);
            if (layer == null && !addedLayers.Contains(op.Layer)) throw new ArgumentException("Layer not found (add it earlier in the plan): " + op.Layer);
            if (layer != null && ((bool)Get(layer, "IsLocked") || (bool)Get(layer, "IsReadOnly")))
                throw new ArgumentException("Layer is locked or read-only: " + op.Layer);
            if (layer != null && Items(Get(layer, "Children")).Where(splineType.IsInstanceOfType)
                .Any(spline => String.Equals((string)Get(spline, "DisplayName"), op.Name, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException("Spline already exists in layer: " + op.Name);
            // Contain the full linear strip in the terrain, including a width allowance around bends.
            foreach (var point in op.Points)
            {
                float margin = op.Width;
                foreach (int dx in new[] { -1, 1 }) foreach (int dz in new[] { -1, 1 })
                    LandHeight(scene, point[0] + dx * margin, point[1] + dz * margin);
            }
            var pointType = TypeOf(Blueprints + "ControlPointBlueprint");
            var vectorType = TypeOf("Essence.Editor.Bridge.Interop.Vector2fProxy");
            var modeType = TypeOf(Blueprints + "SplineModeProxy");
            var stripType = TypeOf(Blueprints + "StripBlueprintComponent");
            return new Change {
                Preview = new { op = "addRoadSpline", name = op.Name, layer = op.Layer, material, width = op.Width, positionSplineMode = "Linear",
                    points = op.Points.Select(point => new RoadPoint { x = point[0], z = point[1] }).ToArray() },
                Write = () => {
                    var points = TypedArray(pointType, op.Points.Select(p => {
                        object point = Activator.CreateInstance(pointType);
                        Set(point, "Position", Activator.CreateInstance(vectorType, p[0], p[1]));
                        return point;
                    }));
                    object mode = Enum.Parse(modeType, "Linear");
                    object spline = Activator.CreateInstance(splineType, points, mode, mode, mode);
                    Set(spline, "DisplayName", op.Name);
                    object strip = splineType.GetMethod("CreateNewComponent").Invoke(spline, new object[] { stripType });
                    var component = TypeOf(Blueprints + "IBlueprintComponent");
                    if (strip == null || !(bool)splineType.GetMethod("CanInsertComponent", new[] { typeof(int), component })
                        .Invoke(spline, new[] { (object)0, strip })) throw new InvalidOperationException("Bridge would not add a strip component.");
                    splineType.GetMethod("InsertComponent", new[] { typeof(int), component }).Invoke(spline, new[] { (object)0, strip });
                    Set(strip, "Blueprint", materialPath);
                    Set(strip, "Width", op.Width);
                    var target = FindLayer(scene, op.Layer) ?? throw new InvalidOperationException("Layer was not created: " + op.Layer);
                    ((IList)Get(target, "Children")).Add(spline);
                    // The native material getter is stronger evidence than storing a string ID alone.
                    object[] args = { 0f };
                    if (!(bool)stripType.GetMethod("GetOptimumWidth").Invoke(strip, args) || !((float)args[0] > 0f))
                        throw new IOException("Bridge did not resolve the strip material: " + material);
                    object[] tiling = { 0f };
                    if ((bool)stripType.GetMethod("GetOptimumTiling").Invoke(strip, tiling) && (float)tiling[0] > 0f)
                        Set(strip, "Tiling", tiling[0]);
                    MarkEntityLayerModified(scene, target);
                },
                Verify = reopened => {
                    var target = FindLayer(reopened, op.Layer) ?? throw new IOException("Spline layer did not persist: " + op.Layer);
                    var matches = ReadRoadStrips(target).Where(road => String.Equals(road.name, op.Name, StringComparison.Ordinal)).Take(2).ToArray();
                    if (matches.Length != 1) throw new IOException("Road strip did not persist: " + op.Name);
                    var actual = matches[0];
                    if (!String.Equals(actual.material, material, StringComparison.OrdinalIgnoreCase) || actual.positionSplineMode != "Linear" ||
                        !(actual.optimumMaterialWidth > 0f) || !(Math.Abs(actual.width - op.Width) <= 0.001f) || actual.points.Length != op.Points.Count ||
                        !actual.points.Zip(op.Points, (point, expected) => Math.Abs(point.x - expected[0]) <= 0.001f && Math.Abs(point.z - expected[1]) <= 0.001f).All(match => match))
                        throw new IOException("Road strip properties did not persist: " + op.Name);
                }
            };
        }

        private static object TryGet(object value, string name)
        {
            var p = value.GetType().GetProperty(name);
            return p == null ? null : p.GetValue(value);
        }
    }
}
