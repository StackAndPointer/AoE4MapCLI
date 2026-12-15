using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace AoE4MapCLI.BridgeHost
{
    internal sealed partial class EditPlan
    {
        internal abstract class Operation { }

        internal sealed class WallSplineEdit : Operation
        {
            internal string Name, Layer, Blueprint;
            internal int Owner;
            internal IReadOnlyList<float[]> Points;
        }

        internal sealed class RoadSplineEdit : Operation
        {
            internal string Name { get; }
            internal string Layer { get; }
            internal string Material { get; }
            internal float Width { get; }
            internal IReadOnlyList<float[]> Points { get; }
            internal RoadSplineEdit(string name, string layer, string material, float width, IReadOnlyList<float[]> points)
            { Name = name; Layer = layer; Material = material; Width = width; Points = points; }
        }

        internal sealed class WaterFlowEdit : Operation
        {
            internal float X { get; }
            internal float Z { get; }
            internal int Size { get; }
            internal float Strength { get; }
            internal float Direction { get; }
            internal WaterFlowEdit(float x, float z, int size, float strength, float direction)
            { X = x; Z = z; Size = size; Strength = strength; Direction = direction; }
        }

        internal sealed class LandTileEdit : Operation
        {
            internal string Material { get; }
            internal float X { get; }
            internal float Z { get; }
            internal int Size { get; }
            internal LandTileEdit(string material, float x, float z, int size)
            { Material = material; X = x; Z = z; Size = size; }
        }

        internal sealed class LandTilePathEdit : Operation
        {
            internal string Material { get; }
            internal float Width { get; }
            internal IReadOnlyList<float[]> Points { get; }
            internal LandTilePathEdit(string material, float width, IReadOnlyList<float[]> points)
            { Material = material; Width = width; Points = points; }
        }

        internal sealed class ImpassEdit : Operation
        {
            internal string PassType { get; }
            internal float X { get; }
            internal float Z { get; }
            internal int Size { get; }
            internal bool Blocked { get; }
            internal ImpassEdit(string passType, float x, float z, int size, bool blocked)
            { PassType = passType; X = x; Z = z; Size = size; Blocked = blocked; }
        }

        internal sealed class ImpassPathEdit : Operation
        {
            internal string PassType { get; }
            internal bool Blocked { get; }
            internal IReadOnlyList<float[]> Points { get; }
            internal ImpassPathEdit(string passType, bool blocked, IReadOnlyList<float[]> points)
            { PassType = passType; Blocked = blocked; Points = points; }
        }

        internal sealed class HeightMapEdit : Operation
        {
            internal string ImagePath { get; }
            internal float Min { get; }
            internal float Max { get; }
            internal bool Water { get; }
            internal string Mode { get; }
            internal HeightMapEdit(string imagePath, float min, float max, bool water, string mode)
            { ImagePath = imagePath; Min = min; Max = max; Water = water; Mode = mode; }
        }

        internal sealed class RenameLayerEdit : Operation
        {
            internal string From { get; }
            internal string To { get; }
            internal RenameLayerEdit(string from, string to) { From = from; To = to; }
        }
        internal sealed class DeleteLayerEdit : Operation
        {
            internal string Name { get; }
            internal DeleteLayerEdit(string name) { Name = name; }
        }

        internal sealed class AddLayerEdit : Operation
        {
            internal string Name { get; }
            internal string Tags { get; }
            internal bool Locked { get; }
            internal AddLayerEdit(string name, string tags, bool locked) { Name = name; Tags = tags; Locked = locked; }
        }

        internal sealed class PlaceEntityEdit : Operation
        {
            internal float? Y, Yaw;
            internal IDictionary<string, object> Values = new Dictionary<string, object>();
            internal string Blueprint { get; }
            internal string Layer { get; }
            internal int Owner { get; }
            internal float X { get; }
            internal float Z { get; }
            internal PlaceEntityEdit(string blueprint, string layer, int owner, float x, float z)
            { Blueprint = blueprint; Layer = layer; Owner = owner; X = x; Z = z; }
        }

        internal sealed class ModifyEntityEdit : Operation
        {
            internal int? Owner;
            internal IDictionary<string, object> Values;
            internal PlaceEntityEdit Selector { get; }
            internal bool Delete { get; }
            internal float? X { get; }
            internal float? Z { get; }
            internal float? Y { get; }
            internal float? Yaw { get; }
            internal ModifyEntityEdit(PlaceEntityEdit selector, bool delete, float? x, float? z, float? y, float? yaw)
            { Selector = selector; Delete = delete; X = x; Z = z; Y = y; Yaw = yaw; }
        }

        internal abstract class PlayerEdit : Operation
        {
            internal int PlayerId { get; }
            protected PlayerEdit(int playerId) { PlayerId = playerId; }
        }

        internal sealed class TeamEdit : PlayerEdit
        {
            internal int TeamId { get; }
            internal TeamEdit(int playerId, int teamId) : base(playerId) { TeamId = teamId; }
        }

        internal sealed class StartEdit : PlayerEdit
        {
            internal float X { get; }
            internal float Z { get; }
            internal StartEdit(int playerId, float x, float z) : base(playerId) { X = x; Z = z; }
        }

        internal sealed class CreateStartEdit : PlayerEdit
        {
            internal string Layer { get; }
            internal float X { get; }
            internal float Z { get; }
            internal CreateStartEdit(int playerId, string layer, float x, float z) : base(playerId)
            { Layer = layer; X = x; Z = z; }
        }

        internal sealed class DeleteStartEdit : PlayerEdit
        {
            internal DeleteStartEdit(int playerId) : base(playerId) { }
        }

        internal IReadOnlyList<Operation> Operations { get; }
        private EditPlan(IReadOnlyList<Operation> operations) { Operations = operations; }

        internal static EditPlan Load(string path)
        {
            if (path == null) throw new ArgumentException("Supply --plan FILE.");
            var file = new FileInfo(Path.GetFullPath(path));
            if (file.Length > 1024 * 1024) throw new ArgumentException("Plan exceeds 1 MiB.");
            var serializer = new JavaScriptSerializer { MaxJsonLength = 1024 * 1024, RecursionLimit = 16 };
            var root = serializer.DeserializeObject(File.ReadAllText(path)) as IDictionary<string, object>;
            if (root == null || !HasFields(root, "schemaVersion", "operations") || !(root["schemaVersion"] is int version) || version != 1)
                throw new ArgumentException("Expected schemaVersion 1 and operations.");
            if (!(root["operations"] is object[] items) || items.Length < 1 || items.Length > 256)
                throw new ArgumentException("Plan must contain 1 to 256 operations.");
            var edits = new List<Operation>();
            var keys = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < items.Length; i++)
            {
                var op = items[i] as IDictionary<string, object>;
                if (op == null || !op.TryGetValue("op", out var rawName) || !(rawName is string name))
                    throw new ArgumentException("Missing operation name at index " + i + ".");
                if (name == "setScenario" || name == "setPlayer" || name == "setLayer" || name == "setTerrain" ||
                    name == "setWaterTile" || name == "setAtmosphereState")
                {
                    edits.Add(ParseSettings(op, name, keys));
                    continue;
                }
                if (name == "addObject" || name == "editObject" || name == "copyObject" || name == "deleteObject")
                {
                    edits.Add(ParseObject(op, name, keys));
                    continue;
                }
                if (name == "importCanvas")
                {
                    Fields(op, "canvas", "image");
                    var canvas = Text(op, "canvas");
                    string png = Text(op, "image", 1024);
                    if (!new[] { "colour", "snow", "interactivity", "flow", "foam" }.Contains(canvas) ||
                        !String.Equals(Path.GetExtension(png), ".png", StringComparison.OrdinalIgnoreCase) || !keys.Add(name + ":" + canvas))
                        throw new ArgumentException("Expected a distinct importCanvas target and a .png image.");
                    edits.Add(new CanvasImport { Canvas = canvas, Image = Path.GetFullPath(Path.Combine(file.DirectoryName, png)) });
                    continue;
                }
                if (name == "replaceLandTile")
                {
                    Fields(op, "from", "to");
                    if (!keys.Add(name)) throw new ArgumentException("Replace one land material per plan.");
                    edits.Add(new TileReplacement { From = Text(op, "from", 260), To = Text(op, "to", 260) });
                    continue;
                }
                if (name == "scatterObjects")
                {
                    var scatter = ParseScatter(op);
                    if (edits.OfType<ScatterEdit>().Sum(s => s.Count) + scatter.Count > 1024)
                        throw new ArgumentException("At most 1024 scattered instances per plan.");
                    for (int n = 1; n <= scatter.Count; n++)
                        if (!keys.Add(ObjectKey(scatter.Layer, scatter.Name + "_" + n)))
                            throw new ArgumentException("Conflicting scatter object names.");
                    edits.Add(scatter);
                    continue;
                }
                if (name == "paintCanvas")
                {
                    edits.Add(ParseCanvas(op));
                    continue;
                }
                if (name == "sculptTerrain")
                {
                    edits.Add(ParseSculpt(op));
                    continue;
                }
                if (name == "editSpline" || name == "deleteSpline")
                {
                    edits.Add(ParseSpline(op, name, keys));
                    continue;
                }
                if (name == "addWallSpline")
                {
                    if (!HasFields(op, "op", "name", "layer", "blueprint", "owner", "points") ||
                        !(op["name"] is string wallName) || !IsEntityText(wallName, 64) ||
                        !(op["layer"] is string wallLayer) || !IsEntityText(wallLayer, 128) ||
                        !(op["blueprint"] is string wallBlueprint) || !IsEntityText(wallBlueprint, 260) ||
                        !(op["owner"] is int wallOwner) || wallOwner < 0 || wallOwner > 16 ||
                        !(op["points"] is object[] wallPoints) || wallPoints.Length < 2 || wallPoints.Length > 64)
                        throw new ArgumentException("Invalid addWallSpline at index " + i + ".");
                    if (!keys.Add("spline:" + wallLayer.ToUpperInvariant() + ":" + wallName.ToUpperInvariant()))
                        throw new ArgumentException("Duplicate spline name in layer: " + wallName);
                    var points = new List<float[]>();
                    foreach (object rawPoint in wallPoints)
                    {
                        if (!(rawPoint is IDictionary<string, object> point) || !HasFields(point, "x", "z") ||
                            !TryCoordinate(point["x"], out float px) || !TryCoordinate(point["z"], out float pz))
                            throw new ArgumentException("Invalid wall control point at index " + i + ".");
                        if (points.Count > 0)
                        {
                            var last = points[points.Count - 1];
                            float dx = px - last[0], dz = pz - last[1];
                            if (dx * dx + dz * dz < 0.25f) throw new ArgumentException("Wall control points must be at least 0.5 world units apart.");
                        }
                        points.Add(new[] { px, pz });
                    }
                    edits.Add(new WallSplineEdit { Name = wallName, Layer = wallLayer, Blueprint = wallBlueprint, Owner = wallOwner, Points = points });
                    continue;
                }
                if (name == "addRoadSpline")
                {
                    if (!HasFields(op, "op", "name", "layer", "material", "width", "points") ||
                        !(op["name"] is string roadName) || !IsEntityText(roadName, 64) ||
                        !(op["layer"] is string roadLayer) || !IsEntityText(roadLayer, 128) ||
                        !(op["material"] is string roadMaterial) || !IsEntityText(roadMaterial, 260) ||
                        !TryCoordinate(op["width"], out float width) || width < 0.5f || width > 32f ||
                        !(op["points"] is object[] raw) || raw.Length < 2 || raw.Length > 64)
                        throw new ArgumentException("Invalid addRoadSpline at index " + i + ".");
                    if (!keys.Add("spline:" + roadLayer.ToUpperInvariant() + ":" + roadName.ToUpperInvariant()))
                        throw new ArgumentException("Duplicate spline name in layer: " + roadName);
                    var points = new List<float[]>();
                    foreach (object rawPoint in raw)
                    {
                        if (!(rawPoint is IDictionary<string, object> point) || !HasFields(point, "x", "z") ||
                            !TryCoordinate(point["x"], out float px) || !TryCoordinate(point["z"], out float pz))
                            throw new ArgumentException("Invalid road control point at index " + i + ".");
                        if (points.Count > 0)
                        {
                            var previous = points[points.Count - 1];
                            float dx = px - previous[0], dz = pz - previous[1];
                            if (dx * dx + dz * dz < 0.25f) throw new ArgumentException("Road control points must be at least 0.5 world units apart.");
                        }
                        points.Add(new[] { px, pz });
                    }
                    edits.Add(new RoadSplineEdit(roadName, roadLayer, roadMaterial, width, points));
                    continue;
                }
                if (name == "paintWaterFlow")
                {
                    if (!HasFields(op, "op", "x", "z", "size", "strength", "directionDegrees") ||
                        !TryCoordinate(op["x"], out float wx) || !TryCoordinate(op["z"], out float wz) ||
                        !(op["size"] is int brushSize) || brushSize < 1 || brushSize > 31 || brushSize % 2 == 0 ||
                        !TryCoordinate(op["strength"], out float strength) || strength < 0f || strength > 1f ||
                        !TryCoordinate(op["directionDegrees"], out float direction) || direction < 0f || direction >= 360f)
                        throw new ArgumentException("Invalid paintWaterFlow at operation index " + i + ".");
                    edits.Add(new WaterFlowEdit(wx, wz, brushSize, strength, direction));
                    continue;
                }
                if (name == "paintLandTile")
                {
                    if (!HasFields(op, "op", "material", "x", "z", "size") ||
                        !(op["material"] is string material) || String.IsNullOrWhiteSpace(material) || material.Length > 260 || material.Any(Char.IsControl) ||
                        !(op["size"] is int tileSize) || tileSize < 1 || tileSize > 31 || tileSize % 2 == 0 ||
                        !TryCoordinate(op["x"], out float tileX) || !TryCoordinate(op["z"], out float tileZ))
                        throw new ArgumentException("Invalid paintLandTile at operation index " + i + ".");
                    edits.Add(new LandTileEdit(material, tileX, tileZ, tileSize));
                    continue;
                }
                if (name == "paintImpassPath")
                {
                    if (!HasFields(op, "op", "passType", "blocked", "points") ||
                        !(op["passType"] is string routePass) || String.IsNullOrWhiteSpace(routePass) || routePass.Length > 128 || routePass.Any(Char.IsControl) ||
                        !(op["blocked"] is bool routeBlocked) || !(op["points"] is object[] routeRaw) || routeRaw.Length < 2 || routeRaw.Length > 64)
                        throw new ArgumentException("Invalid paintImpassPath at operation index " + i + ".");
                    var routePoints = new List<float[]>();
                    foreach (object rawPoint in routeRaw)
                    {
                        if (!(rawPoint is IDictionary<string, object> point) || !HasFields(point, "x", "z") ||
                            !TryCoordinate(point["x"], out float px) || !TryCoordinate(point["z"], out float pz))
                            throw new ArgumentException("Invalid impass path point at operation index " + i + ".");
                        routePoints.Add(new[] { px, pz });
                    }
                    edits.Add(new ImpassPathEdit(routePass, routeBlocked, routePoints));
                    continue;
                }
                if (name == "paintLandTilePath")
                {
                    if (!HasFields(op, "op", "material", "width", "points") ||
                        !(op["material"] is string pathMaterial) || String.IsNullOrWhiteSpace(pathMaterial) || pathMaterial.Length > 260 || pathMaterial.Any(Char.IsControl) ||
                        !TryCoordinate(op["width"], out float pathWidth) || pathWidth < 1 || pathWidth > 63 ||
                        !(op["points"] is object[] rawPoints) || rawPoints.Length < 2 || rawPoints.Length > 64)
                        throw new ArgumentException("Invalid paintLandTilePath at operation index " + i + ".");
                    var points = new List<float[]>();
                    foreach (object rawPoint in rawPoints)
                    {
                        if (!(rawPoint is IDictionary<string, object> point) || !HasFields(point, "x", "z") ||
                            !TryCoordinate(point["x"], out float px) || !TryCoordinate(point["z"], out float pz))
                            throw new ArgumentException("Invalid path point at operation index " + i + ".");
                        points.Add(new[] { px, pz });
                    }
                    for (int k = 1; k < points.Count; k++)
                        if (Math.Abs(points[k][0] - points[k-1][0]) + Math.Abs(points[k][1] - points[k-1][1]) < 0.5f)
                            throw new ArgumentException("Road path points must be at least 0.5 world units apart.");
                    edits.Add(new LandTilePathEdit(pathMaterial, pathWidth, points));
                    continue;
                }
                if (name == "paintImpass")
                {
                    if (!HasFields(op, "op", "passType", "x", "z", "size", "blocked") ||
                        !(op["passType"] is string passType) || String.IsNullOrWhiteSpace(passType) || passType.Length > 128 ||
                        !(op["size"] is int size) || size < 1 || size > 31 || size % 2 == 0 ||
                        !(op["blocked"] is bool blocked) || !TryCoordinate(op["x"], out float paintX) || !TryCoordinate(op["z"], out float paintZ))
                        throw new ArgumentException("Invalid paintImpass at operation index " + i + ".");
                    edits.Add(new ImpassEdit(passType, paintX, paintZ, size, blocked));
                    continue;
                }
                if (name == "importHeightMap" || name == "importWaterHeightMap")
                {
                    if (!op.TryGetValue("image", out var imageValue) || !(imageValue is string image) ||
                        String.IsNullOrWhiteSpace(image) || image.Any(Char.IsControl) ||
                        !String.Equals(Path.GetExtension(image), ".png", StringComparison.OrdinalIgnoreCase))
                        throw new ArgumentException("Invalid PNG path for " + name + " at index " + i + ".");
                    const string expected = "Use minHeight/maxHeight for absolute import, or mode=additive/subtractive with displacement in (0, 200].";
                    float min = 0, max;
                    string mode = "absolute";
                    if (HasFields(op, "op", "image", "minHeight", "maxHeight"))
                    {
                        if (!TryCoordinate(op["minHeight"], out min) || !TryCoordinate(op["maxHeight"], out max) ||
                            min < 0f || max > 200f || min >= max) throw new ArgumentException(expected);
                    }
                    else if (HasFields(op, "op", "image", "mode", "displacement") &&
                        op["mode"] is string relative && (relative == "additive" || relative == "subtractive") &&
                        TryCoordinate(op["displacement"], out max) && max > 0f && max <= 200f)
                        mode = relative;
                    else throw new ArgumentException(expected);
                    if (!keys.Add(name)) throw new ArgumentException("Only one " + name + " is allowed per plan.");
                    edits.Add(new HeightMapEdit(Path.GetFullPath(Path.Combine(file.DirectoryName, image)), min, max, name == "importWaterHeightMap", mode));
                    continue;
                }
                if (name == "renameLayer")
                {
                    if (!HasFields(op, "op", "from", "to") || !(op["from"] is string from) || !IsLayerName(from) ||
                        !(op["to"] is string to) || !IsLayerName(to) || String.Equals(from, to, StringComparison.OrdinalIgnoreCase))
                        throw new ArgumentException("Invalid renameLayer at operation index " + i + ".");
                    if (!keys.Add("layer:" + from.ToUpperInvariant()) || !keys.Add("layer:" + to.ToUpperInvariant()))
                        throw new ArgumentException("Conflicting layer operation: " + from + " -> " + to);
                    edits.Add(new RenameLayerEdit(from.ToLowerInvariant(), to.ToLowerInvariant()));
                    continue;
                }
                if (name == "deleteLayer")
                {
                    if (!HasFields(op, "op", "name") || !(op["name"] is string deleteName) || !IsLayerName(deleteName))
                        throw new ArgumentException("Invalid deleteLayer at operation index " + i + ".");
                    if (!keys.Add("layer:" + deleteName.ToUpperInvariant())) throw new ArgumentException("Conflicting layer operation: " + deleteName);
                    edits.Add(new DeleteLayerEdit(deleteName.ToLowerInvariant()));
                    continue;
                }
                if (name == "addLayer")
                {
                    if (op.Keys.Any(key => key != "op" && key != "name" && key != "layerSetTags" && key != "locked") ||
                        !op.TryGetValue("name", out var rawLayer) || !(rawLayer is string layer) || !IsLayerName(layer))
                        throw new ArgumentException("Invalid addLayer at index " + i + ".");
                    string tags = null;
                    bool locked = false;
                    if (op.TryGetValue("layerSetTags", out var rawTags))
                    {
                        if (!(rawTags is string value) || value.Length > 256 ||
                            !System.Text.RegularExpressions.Regex.IsMatch(value, @"\A[A-Za-z0-9_-]{1,32}(?: [A-Za-z0-9_-]{1,32}){0,15}\z"))
                            throw new ArgumentException("Invalid layerSetTags at index " + i + ".");
                        tags = value;
                    }
                    if (op.TryGetValue("locked", out var rawLocked))
                    {
                        if (!(rawLocked is bool flag)) throw new ArgumentException("Invalid locked flag at index " + i + ".");
                        locked = flag;
                    }
                    if (!keys.Add("layer:" + layer.ToUpperInvariant())) throw new ArgumentException("Conflicting layer operation: " + layer + ".");
                    edits.Add(new AddLayerEdit(layer.ToLowerInvariant(), tags, locked));
                    continue;
                }
                if (name == "placeEntity")
                {
                    Fields(op, "blueprint", "layer", "owner", "x", "z", "y", "yawDegrees", "properties");
                    if (new[] { "blueprint", "layer", "owner", "x", "z" }.Any(k => !op.ContainsKey(k)) ||
                        !(op["blueprint"] is string blueprint) || String.IsNullOrWhiteSpace(blueprint) || blueprint.Length > 260 || blueprint.Any(Char.IsControl) ||
                        !(op["layer"] is string targetLayer) || String.IsNullOrWhiteSpace(targetLayer) || targetLayer.Length > 128 || targetLayer.Any(Char.IsControl) ||
                        !(op["owner"] is int owner) || owner < 0 || owner > 16 ||
                        !TryCoordinate(op["x"], out float entityX) || !TryCoordinate(op["z"], out float entityZ))
                        throw new ArgumentException("Invalid placeEntity at operation index " + i + ".");
                    if (String.Equals(blueprint, ScenarioCommands.StartBlueprint, StringComparison.OrdinalIgnoreCase))
                        throw new ArgumentException("Use createPlayerStart to place a player start marker.");
                    if (edits.OfType<PlaceEntityEdit>().Any(previous => previous.Owner == owner &&
                        String.Equals(previous.Blueprint, blueprint, StringComparison.OrdinalIgnoreCase) &&
                        String.Equals(previous.Layer, targetLayer, StringComparison.OrdinalIgnoreCase) &&
                        Math.Abs(previous.X - entityX) <= 0.02f && Math.Abs(previous.Z - entityZ) <= 0.02f))
                        throw new ArgumentException("Overlapping placeEntity operations for " + blueprint + ".");
                    var placement = new PlaceEntityEdit(blueprint, targetLayer, owner, entityX, entityZ) { Values = Properties(op, true) };
                    if (op.ContainsKey("y")) placement.Y = Number(op, "y");
                    if (op.ContainsKey("yawDegrees")) placement.Yaw = Number(op, "yawDegrees", -360, 360);
                    edits.Add(placement);
                    continue;
                }
                if (name == "editEntity" || name == "deleteEntity")
                {
                    bool delete = name == "deleteEntity";
                    bool hasX = op.ContainsKey("x"), hasZ = op.ContainsKey("z"),
                        hasY = op.ContainsKey("y"), hasYaw = op.ContainsKey("yawDegrees");
                    Fields(op, "target", "x", "z", "y", "yawDegrees", "owner", "properties");
                    if ((delete && !HasFields(op, "op", "target")) ||
                        (!delete && (hasX != hasZ || !(hasX || hasY || hasYaw || op.ContainsKey("owner") || op.ContainsKey("properties")))) ||
                        !op.TryGetValue("target", out var rawTarget) || !(rawTarget is IDictionary<string, object> target) ||
                        !HasFields(target, "blueprint", "layer", "owner", "x", "z") ||
                        !(target["blueprint"] is string id) || !IsEntityText(id, 260) ||
                        !(target["layer"] is string layer) || !IsEntityText(layer, 128) ||
                        !(target["owner"] is int slot) || slot < 0 || slot > 16 ||
                        !TryCoordinate(target["x"], out float oldX) || !TryCoordinate(target["z"], out float oldZ))
                        throw new ArgumentException("Invalid " + name + " at operation index " + i + ".");
                    if (String.Equals(id, ScenarioCommands.StartBlueprint, StringComparison.OrdinalIgnoreCase))
                        throw new ArgumentException("Use the player start operations to edit start markers.");
                    float? moveX = null, moveZ = null, moveY = null, yaw = null;
                    if (op.TryGetValue("y", out var rawY))
                    {
                        if (!TryCoordinate(rawY, out float height))
                            throw new ArgumentException("Invalid entity elevation at index " + i + ".");
                        moveY = height;
                    }
                    if (op.TryGetValue("x", out var rawX))
                    {
                        if (!TryCoordinate(rawX, out float destX) || !TryCoordinate(op["z"], out float destZ))
                            throw new ArgumentException("Invalid entity destination at index " + i + ".");
                        moveX = destX; moveZ = destZ;
                    }
                    if (op.TryGetValue("yawDegrees", out var rawYaw))
                    {
                        if (!TryCoordinate(rawYaw, out float angle) || angle < -360f || angle > 360f)
                            throw new ArgumentException("yawDegrees must be between -360 and 360.");
                        yaw = angle;
                    }
                    var modify = new ModifyEntityEdit(new PlaceEntityEdit(id, layer, slot, oldX, oldZ), delete, moveX, moveZ, moveY, yaw) { Values = Properties(op, true) };
                    if (op.ContainsKey("owner"))
                    {
                        if (!(op["owner"] is int newOwner) || newOwner < 0 || newOwner > 16) throw new ArgumentException("Expected owner 0..16.");
                        modify.Owner = newOwner;
                    }
                    edits.Add(modify);
                    continue;
                }
                if (!op.TryGetValue("playerId", out var rawPlayer) || !(rawPlayer is int playerId) || playerId < 1 || playerId > 16)
                    throw new ArgumentException("Invalid player operation at index " + i + ": expected op and playerId 1..16.");
                string playerKey = name == "setPlayerTeam" ? name : "playerStart";
                if (!keys.Add(playerKey + ":" + playerId)) throw new ArgumentException("Conflicting " + playerKey + " operation for playerId " + playerId + ".");
                if (name == "setPlayerTeam" && HasFields(op, "op", "playerId", "teamId") &&
                    op["teamId"] is int teamId && teamId >= 0 && teamId <= 15)
                    edits.Add(new TeamEdit(playerId, teamId));
                else if (name == "setPlayerStart" && HasFields(op, "op", "playerId", "x", "z") &&
                    TryCoordinate(op["x"], out float x) && TryCoordinate(op["z"], out float z))
                    edits.Add(new StartEdit(playerId, x, z));
                else if (name == "createPlayerStart" && HasFields(op, "op", "playerId", "layer", "x", "z") &&
                    op["layer"] is string layerName && !String.IsNullOrWhiteSpace(layerName) && layerName.Length <= 128 && !layerName.Any(Char.IsControl) &&
                    TryCoordinate(op["x"], out float startX) && TryCoordinate(op["z"], out float startZ))
                    edits.Add(new CreateStartEdit(playerId, layerName, startX, startZ));
                else if (name == "deletePlayerStart" && HasFields(op, "op", "playerId"))
                    edits.Add(new DeleteStartEdit(playerId));
                else throw new ArgumentException("Invalid " + name + " at operation index " + i + ".");
            }
            var changingLayers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var rename in edits.OfType<RenameLayerEdit>()) { changingLayers.Add(rename.From); changingLayers.Add(rename.To); }
            foreach (var delete in edits.OfType<DeleteLayerEdit>()) changingLayers.Add(delete.Name);
            var lockedLayers = new HashSet<string>(edits.OfType<AddLayerEdit>().Where(add => add.Locked).Select(add => add.Name), StringComparer.OrdinalIgnoreCase);
            foreach (var settings in edits.OfType<SettingsEdit>())
                if (settings.Layer != null && settings.Values.ContainsKey("IsNodeLocked")) lockedLayers.Add(settings.Layer);
            foreach (var item in edits.OfType<ObjectEdit>())
            {
                if (new[] { item.Layer, item.ToLayer }.Any(layer => changingLayers.Contains(layer) || lockedLayers.Contains(layer)))
                    throw new ArgumentException("Object touches a renamed, deleted or newly locked layer.");
                if (item.Op == "copyObject" && keys.Contains(ObjectKey(item.Layer, item.Name)))
                    throw new ArgumentException("Copy an existing object separately from changes to its source: " + item.Name);
            }
            foreach (var item in edits.OfType<SplineEdit>())
                if (changingLayers.Contains(item.Layer) || lockedLayers.Contains(item.Layer))
                    throw new ArgumentException("Spline touches a renamed, deleted or newly locked layer.");
            if (edits.Any(op => op is TileReplacement) && edits.Any(op => op is LandTileEdit || op is LandTilePathEdit))
                throw new ArgumentException("Replace palette entries separately from painting land tiles.");
            if (edits.Any(op => op is CanvasImport) && edits.Any(op => op is WaterFlowEdit || op is CanvasEdit))
                throw new ArgumentException("Import canvas PNGs separately from paintCanvas and paintWaterFlow.");
            if (edits.Any(op => op is ScatterEdit) && edits.Any(op => op is HeightMapEdit || op is SculptEdit))
                throw new ArgumentException("Save terrain and water heights before scattering.");
            foreach (var op in edits)
            {
                string layer = (op as PlaceEntityEdit)?.Layer ?? (op as ModifyEntityEdit)?.Selector.Layer ?? (op as CreateStartEdit)?.Layer ?? (op as RoadSplineEdit)?.Layer ?? (op as WallSplineEdit)?.Layer ?? (op as ScatterEdit)?.Layer;
                if (layer != null && changingLayers.Contains(layer))
                    throw new ArgumentException("Entity/start/spline operation touches a layer being renamed or deleted: " + layer);
                if (layer != null && lockedLayers.Contains(layer))
                    throw new ArgumentException("Entity/start/spline operation targets a newly locked layer: " + layer);
            }
            if (edits.Any(op => op is SculptEdit) && edits.Any(op => op is HeightMapEdit))
                throw new ArgumentException("Import height maps before sculpting in a separate plan.");
            if ((edits.OfType<HeightMapEdit>().Any(op => !op.Water) || edits.OfType<SculptEdit>().Any(op => !op.Water)) &&
                edits.Any(op => op is PlaceEntityEdit || op is StartEdit || op is CreateStartEdit || op is ObjectEdit obj && obj.X.HasValue || op is ModifyEntityEdit entity && entity.X.HasValue))
                throw new ArgumentException("Import height first, then place entities or edit starts in a separate plan.");
            if (edits.Any(op => op is HeightMapEdit) && edits.Any(op => op is WaterFlowEdit))
                throw new ArgumentException("Import terrain heights before painting water flow in a separate plan.");
            if (edits.Any(op => op is HeightMapEdit) && edits.Any(op => op is ImpassPathEdit))
                throw new ArgumentException("Import terrain heights before editing ford traversal in a separate plan.");
            if (edits.Any(op => op is HeightMapEdit) && edits.Any(op => op is LandTilePathEdit))
                throw new ArgumentException("Import terrain heights before painting roads in a separate plan.");
            if (edits.Any(op => op is HeightMapEdit) && edits.Any(op => op is ImpassEdit))
                throw new ArgumentException("Import terrain heights before painting impass cells in a separate plan.");
            if (edits.Any(op => op is HeightMapEdit) && edits.Any(op => op is LandTileEdit))
                throw new ArgumentException("Import terrain heights before painting land tiles in a separate plan.");
            return new EditPlan(edits);
        }

        private static bool IsEntityText(string value, int max) =>
            !String.IsNullOrWhiteSpace(value) && value.Length <= max && !value.Any(Char.IsControl);

        private static bool IsLayerName(string name) => System.Text.RegularExpressions.Regex.IsMatch(name,
            @"\A[A-Za-z][A-Za-z0-9_-]{0,63}\z", System.Text.RegularExpressions.RegexOptions.CultureInvariant) &&
            !System.Text.RegularExpressions.Regex.IsMatch(name, @"\A(?:CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])\z",
                System.Text.RegularExpressions.RegexOptions.CultureInvariant | System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        private static bool TryCoordinate(object value, out float coordinate)
        {
            coordinate = 0f;
            if (!(value is int || value is long || value is decimal || value is double)) return false;
            var number = Convert.ToDouble(value);
            if (Double.IsNaN(number) || Double.IsInfinity(number) || Math.Abs(number) > 1000000d) return false;
            coordinate = (float)number;
            return true;
        }

        private static bool HasFields(IDictionary<string, object> value, params string[] fields) =>
            value.Count == fields.Length && fields.All(value.ContainsKey);
    }
}
