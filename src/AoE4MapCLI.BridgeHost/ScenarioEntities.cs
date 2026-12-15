using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AoE4MapCLI.BridgeHost
{
    internal sealed partial class ScenarioCommands
    {
        private sealed class CatalogEntry
        {
            internal string Id;
            internal string Folder;
            internal string Label;
            internal object Descriptor;
        }

        private IEnumerable<CatalogEntry> EntityCatalog()
        {
            var factory = Activator.CreateInstance(TypeOf(Blueprints + "EntityBrowsableBlueprintFactory"), nonPublic: true);
            var factoryMethod = factory.GetType().GetMethod("GetBrowsableBlueprints");
            foreach (var descriptor in Items(factoryMethod.Invoke(factory, null)))
            {
                if (descriptor.GetType().FullName != Blueprints + "EntityBrowsableBlueprint") continue;
                var attributes = Items(descriptor.GetType().GetMethod("GetAttributes").Invoke(descriptor, null)).ToArray();
                // The installed entity descriptor appends its qualified name after optional display attributes.
                if (attributes.Length == 0) continue;
                string id = (string)Get(attributes[attributes.Length - 1], "Value");
                if (!String.IsNullOrEmpty(id)) yield return new CatalogEntry {
                    Id = id, Folder = (string)Get(descriptor, "Path"), Label = (string)Get(descriptor, "DisplayName"), Descriptor = descriptor };
            }
        }

        private object ListEntities(string query)
        {
            var matches = EntityCatalog().Where(x => Contains(x.Id, query) || Contains(x.Folder, query) || Contains(x.Label, query))
                .OrderBy(x => x.Id, StringComparer.Ordinal).ThenBy(x => x.Folder, StringComparer.Ordinal).ToArray();
            return new { ok = true, query, total = matches.Length,
                entities = matches.Take(100).Select(x => new { blueprint = x.Id, path = x.Folder, label = x.Label }).ToArray() };
        }

        private object InspectEntities(object scene, string path, string query)
        {
            var type = TypeOf(Blueprints + "EntityBlueprint");
            var matches = Items(Get(scene, "Children")).SelectMany(layer => Items(Get(layer, "Children"))
                .Where(type.IsInstanceOfType)
                .Select(entity => new { entity, blueprint = (string)Get(entity, "Blueprint"), layer = (string)Get(layer, "Name") }))
                .Where(entry => Contains(entry.blueprint, query) || Contains(entry.layer, query)).ToArray();
            return new { ok = true, path, query, total = matches.Length,
                countsByBlueprint = matches.GroupBy(entry => entry.blueprint, StringComparer.OrdinalIgnoreCase)
                    .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
                    .Select(group => new { blueprint = group.Key, count = group.Count() }).ToArray(),
                entities = matches.Take(100).Select(entry => new {
                    entry.blueprint, entry.layer, nativePlayerId = Get(entry.entity, "PlayerID"), position = PositionSummary(entry.entity),
                    orientation = OrientationSummary(Get(entry.entity, "Orientation")),
                    properties = ReadFields(entry.entity, EditableFields("Entity"))
                }).ToArray() };
        }

        private sealed class FootprintInfo
        {
            public string blueprint { get; set; }
            public string layer { get; set; }
            public uint nativePlayerId { get; set; }
            public float x { get; set; }
            public float z { get; set; }
            public float sizeX { get; set; }
            public float sizeZ { get; set; }
            public float minX { get; set; }
            public float minZ { get; set; }
            public float maxX { get; set; }
            public float maxZ { get; set; }
            public bool orientationAffectsSize { get; set; }
        }

        private FootprintInfo MeasureFootprint(object entity, string layer)
        {
            var measurable = TypeOf(Blueprints + "IMeasurableBlueprint");
            if (!measurable.IsInstanceOfType(entity)) return null;
            var parametersType = TypeOf(Blueprints + "InstanceParameters");
            object parameters = (parametersType.GetField("Default") ?? throw new MissingFieldException(parametersType.FullName, "Default")).GetValue(null);
            object[] args = { parameters, false, null };
            if (!(bool)measurable.GetMethod("Measure").Invoke(entity, args) || args[2] == null) return null;
            bool orientationAffects = (bool)args[1];
            object size = args[2];
            if (orientationAffects)
            {
                size = TypeOf(Blueprints + "MeasurableBlueprint").GetMethod("Transform", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
                    .Invoke(null, new[] { Get(entity, "Orientation"), size });
            }
            float sx = Math.Abs((float)Get(size, "X")), sz = Math.Abs((float)Get(size, "Z"));
            if (!(sx > 0f) || !(sz > 0f) || Single.IsInfinity(sx) || Single.IsInfinity(sz)) return null;
            object position = Get(entity, "Position");
            float x = (float)Get(position, "X"), z = (float)Get(position, "Z");
            if (Single.IsNaN(x) || Single.IsNaN(z) || Single.IsInfinity(x) || Single.IsInfinity(z)) return null;
            return new FootprintInfo { blueprint = (string)Get(entity, "Blueprint"), layer = layer, nativePlayerId = Convert.ToUInt32(Get(entity, "PlayerID")),
                x = x, z = z, sizeX = sx, sizeZ = sz, minX = x - sx / 2f, minZ = z - sz / 2f, maxX = x + sx / 2f, maxZ = z + sz / 2f,
                orientationAffectsSize = orientationAffects };
        }

        private object InspectBuildingFootprints(object scene, string query)
        {
            var type = TypeOf(Blueprints + "EntityBlueprint");
            // This is a direct-node audit for the installed building_* blueprint naming convention.
            var matches = Items(Get(scene, "Children")).SelectMany(layer => Items(Get(layer, "Children"))
                .Where(type.IsInstanceOfType).Select(entity => new { entity, layer = (string)Get(layer, "Name"), blueprint = (string)Get(entity, "Blueprint") }))
                .Where(item => item.blueprint != null && item.blueprint.StartsWith("building_", StringComparison.OrdinalIgnoreCase) &&
                    (query == null || Contains(item.blueprint, query) || Contains(item.layer, query)))
                .Take(1001).ToArray();
            if (matches.Length > 1000) throw new ArgumentException("Footprint audit exceeds 1000 matched buildings; narrow --query by layer or blueprint.");
            var measurements = matches.Select(item => new { item, footprint = MeasureFootprint(item.entity, item.layer) }).ToArray();
            var measured = measurements.Where(entry => entry.footprint != null).Select(entry => entry.footprint).ToArray();
            var conflicts = new List<object>();
            var otherPairs = new List<object>();
            float minimumClearance = Single.PositiveInfinity;
            int overlaps = 0, touching = 0;
            for (int i = 0; i < measured.Length; i++) for (int j = i + 1; j < measured.Length; j++)
            {
                var a = measured[i]; var b = measured[j];
                float separationX = Math.Max(a.minX - b.maxX, b.minX - a.maxX);
                float separationZ = Math.Max(a.minZ - b.maxZ, b.minZ - a.maxZ);
                float gapX = Math.Max(0f, separationX), gapZ = Math.Max(0f, separationZ);
                float clearance = (float)Math.Sqrt(gapX * gapX + gapZ * gapZ);
                bool overlap = separationX < -0.001f && separationZ < -0.001f;
                bool touches = !overlap && separationX <= 0.001f && separationZ <= 0.001f;
                if (overlap) overlaps++;
                if (touches) touching++;
                minimumClearance = Math.Min(minimumClearance, clearance);
                var list = overlap ? conflicts : otherPairs;
                if (list.Count < 200)
                    list.Add(new { first = new { a.blueprint, a.layer, a.nativePlayerId, a.x, a.z },
                        second = new { b.blueprint, b.layer, b.nativePlayerId, b.x, b.z }, overlap, touching = touches, clearance });
            }
            int pairCount = measured.Length * (measured.Length - 1) / 2;
            return new { ok = true, query, semantic = "editor-measured-axis-aligned-footprints; not placement-or-gameplay collision",
                gameplayVerified = false, matched = matches.Length, measured = measured.Length, unmeasured = matches.Length - measured.Length,
                unmeasuredBuildings = measurements.Where(entry => entry.footprint == null).Take(100)
                    .Select(entry => new { entry.item.blueprint, entry.item.layer, position = PositionSummary(entry.item.entity) }).ToArray(),
                pairCount, overlapPairs = overlaps, touchingPairs = touching,
                minimumClearance = Single.IsPositiveInfinity(minimumClearance) ? (float?)null : minimumClearance,
                footprints = measured.Take(100).ToArray(), footprintsTruncated = measured.Length > 100,
                pairs = conflicts.Concat(otherPairs).Take(200).ToArray(), pairsTruncated = pairCount > 200 };
        }

        private object FindLayer(object scene, string name) => Items(Get(scene, "Children")).SingleOrDefault(layer =>
            String.Equals((string)Get(layer, "Name"), name, StringComparison.OrdinalIgnoreCase));

        private Dictionary<string, object> EntityFields(IDictionary<string, object> values)
        {
            var fields = BindFields(TypeOf(Blueprints + "EntityBlueprint"), EditableFields("Entity"), values);
            if (fields.TryGetValue("Scale", out var scale) && !((float)scale > 0 && (float)scale <= 256))
                throw new ArgumentException("Scale must be in (0,256].");
            return fields;
        }

        private Change PreparePlaceEntity(object scene, EditPlan.PlaceEntityEdit op,
            ILookup<string, CatalogEntry> catalog, HashSet<string> addedLayers)
        {
            var matches = catalog[op.Blueprint].Take(2).ToArray();
            if (matches.Length != 1) throw new ArgumentException(matches.Length == 0
                ? "Unknown entity blueprint: " + op.Blueprint : "Ambiguous entity blueprint: " + op.Blueprint);
            var entry = matches[0];
            object layer = FindLayer(scene, op.Layer);
            if (layer == null && !addedLayers.Contains(op.Layer))
                throw new ArgumentException("Layer not found (add it earlier in the plan): " + op.Layer);
            if (layer != null && ((bool)Get(layer, "IsReadOnly") || (bool)Get(layer, "IsLocked")))
                throw new ArgumentException("Layer is locked or read-only: " + op.Layer);
            float ground = LandHeight(scene, op.X, op.Z);
            float y = op.Y ?? ground;
            var fields = EntityFields(op.Values);
            object orientation = op.Yaw.HasValue ? TypeOf("Essence.Editor.Bridge.Interop.Matrix3fProxy")
                .GetMethod("MakeRotateY", new[] { typeof(float) }).Invoke(null, new object[] { op.Yaw.Value * (float)(Math.PI / 180) }) : null;
            uint owner = op.Owner == 0 ? 0u : (uint)NativePlayerId(op.Owner);
            int baseline = layer == null ? 0 : CountEntities(layer, entry.Id, owner, op.X, y, op.Z);
            bool customized = fields.Count > 0 || orientation != null || op.Y.HasValue;
            if (customized && layer != null && SelectEntities(layer, op).Any()) throw new ArgumentException("Ambiguous custom placement.");
            return new Change
            {
                Preview = new { op = "placeEntity", blueprint = entry.Id, layer = op.Layer, owner = op.Owner, position = new { x = op.X, y, z = op.Z },
                    yawDegrees = op.Yaw, properties = op.Values },
                Write = () => {
                    var matrixType = TypeOf("Essence.Editor.Bridge.Interop.Matrix43fProxy");
                    object matrix = matrixType.GetField("Identity").GetValue(null);
                    Set(matrix, "Translation", Activator.CreateInstance(TypeOf("Essence.Editor.Bridge.Interop.Vector3fProxy"), op.X, y, op.Z));
                    var descriptor = entry.Descriptor;
                    var entity = descriptor.GetType().GetMethod("CreateTransformedBlueprint").Invoke(descriptor, new[] { scene, null, matrix });
                    if (!TypeOf(Blueprints + "EntityBlueprint").IsInstanceOfType(entity))
                        throw new InvalidOperationException("Blueprint did not create an entity: " + entry.Id);
                    Set(entity, "PlayerID", owner);
                    if (orientation != null) Set(entity, "Orientation", orientation);
                    WriteFields(entity, fields);
                    var target = FindLayer(scene, op.Layer) ?? throw new InvalidOperationException("Layer was not created: " + op.Layer);
                    ((IList)Get(target, "Children")).Add(entity);
                    MarkEntityLayerModified(scene, target);
                },
                Verify = reopened => {
                    var actualLayer = FindLayer(reopened, op.Layer);
                    if (actualLayer == null || CountEntities(actualLayer, entry.Id, owner, op.X, y, op.Z) != baseline + 1)
                        throw new IOException("Placement did not persist: " + entry.Id + " in " + op.Layer);
                    if (customized)
                    {
                        var placed = SelectEntities(actualLayer, op).Single();
                        VerifyFields(placed, fields);
                        if (orientation != null && !OrientationSummary(Get(placed, "Orientation")).Zip(OrientationSummary(orientation),
                            (a,b) => Math.Abs(a-b) <= 0.001f).All(v => v)) throw new IOException("Entity rotation did not persist.");
                    }
                }
            };
        }

        private int CountEntities(object layer, string blueprint, uint owner, float x, float y, float z)
        {
            var type = TypeOf(Blueprints + "EntityBlueprint");
            return Items(Get(layer, "Children")).Count(entity => {
                if (!type.IsInstanceOfType(entity) || !String.Equals((string)Get(entity, "Blueprint"), blueprint, StringComparison.OrdinalIgnoreCase) ||
                    Convert.ToUInt32(Get(entity, "PlayerID")) != owner) return false;
                var position = Get(entity, "Position");
                return Near(position, "X", x) && Near(position, "Y", y) && Near(position, "Z", z);
            });
        }

        private static readonly string[] OrientationFields = {
            "M00", "M01", "M02", "M10", "M11", "M12", "M20", "M21", "M22"
        };

        private static float[] OrientationSummary(object orientation) =>
            OrientationFields.Select(field => (float)Get(orientation, field)).ToArray();

        private IEnumerable<object> SelectEntities(object layer, EditPlan.PlaceEntityEdit selector)
        {
            var type = TypeOf(Blueprints + "EntityBlueprint");
            uint owner = selector.Owner == 0 ? 0u : (uint)NativePlayerId(selector.Owner);
            return Items(Get(layer, "Children")).Where(entity => {
                if (!type.IsInstanceOfType(entity) || Convert.ToUInt32(Get(entity, "PlayerID")) != owner ||
                    !String.Equals((string)Get(entity, "Blueprint"), selector.Blueprint, StringComparison.OrdinalIgnoreCase)) return false;
                var position = Get(entity, "Position");
                return Near(position, "X", selector.X) && Near(position, "Z", selector.Z);
            });
        }

        private Change PrepareModifyEntity(object scene, EditPlan.ModifyEntityEdit op, EditPlan plan, List<object> edited)
        {
            var selector = op.Selector;
            object layer = FindLayer(scene, selector.Layer) ?? throw new ArgumentException("Entity layer not found: " + selector.Layer);
            var matches = SelectEntities(layer, selector).Take(2).ToArray();
            if (matches.Length != 1) throw new ArgumentException(matches.Length == 0 ? "Entity target not found." : "Entity target is ambiguous.");
            object entity = matches[0];
            if (edited.Any(other => ReferenceEquals(other, entity))) throw new ArgumentException("Multiple operations target the same entity.");
            edited.Add(entity);
            RequireWritableParent(entity);
            object previousPosition = Get(entity, "Position");
            float oldX = (float)Get(previousPosition, "X"), oldZ = (float)Get(previousPosition, "Z");
            float x = op.X ?? oldX, z = op.Z ?? oldZ;
            // Horizontal moves still validate the destination even when overriding its elevation.
            float defaultY = op.X.HasValue ? LandHeight(scene, x, z) : (float)Get(previousPosition, "Y");
            float y = op.Y ?? defaultY;
            int owner = op.Owner ?? selector.Owner;
            if (owner != 0 && !PlayerItems(scene).Any(p => Convert.ToInt32(Get(p, "PlayerID")) == NativePlayerId(owner)))
                throw new ArgumentException("Unknown entity owner: " + owner);
            var fields = EntityFields(op.Values);
            var finalSelector = new EditPlan.PlaceEntityEdit(selector.Blueprint, selector.Layer, owner, x, z);
            if (SelectEntities(layer, finalSelector).Any(other => !ReferenceEquals(other, entity)))
                throw new ArgumentException("Entity destination would be ambiguous.");
            bool SameTargetKind(EditPlan.PlaceEntityEdit other) =>
                String.Equals(other.Layer, selector.Layer, StringComparison.OrdinalIgnoreCase) &&
                String.Equals(other.Blueprint, selector.Blueprint, StringComparison.OrdinalIgnoreCase);
            bool Close(float ax, float az, float bx, float bz) => Math.Abs(ax - bx) <= 0.02f && Math.Abs(az - bz) <= 0.02f;
            foreach (var other in plan.Operations)
            {
                if (other is EditPlan.PlaceEntityEdit placement && SameTargetKind(placement) &&
                    (placement.Owner == owner && Close(placement.X, placement.Z, x, z) ||
                     placement.Owner == selector.Owner && Close(placement.X, placement.Z, oldX, oldZ)))
                    throw new ArgumentException("Placement overlaps an entity edit target or destination; split the plans.");
                if (other is EditPlan.ModifyEntityEdit edit && !ReferenceEquals(edit, op) && SameTargetKind(edit.Selector) &&
                    !op.Delete && !edit.Delete && (edit.Owner ?? edit.Selector.Owner) == owner &&
                    Close(edit.X ?? edit.Selector.X, edit.Z ?? edit.Selector.Z, x, z))
                    throw new ArgumentException("Entity edit destinations overlap; split the plans.");
            }
            object orientation = Get(entity, "Orientation");
            object finalOrientation = op.Yaw.HasValue
                ? orientation.GetType().GetMethod("MakeRotateY", new[] { typeof(float) }).Invoke(null, new object[] { op.Yaw.Value * (float)(Math.PI / 180.0) })
                : orientation;
            var expectedOrientation = OrientationSummary(finalOrientation);
            return new Change {
                Preview = new { op = op.Delete ? "deleteEntity" : "editEntity", blueprint = selector.Blueprint, layer = selector.Layer,
                    owner = selector.Owner, afterOwner = owner, properties = op.Values, before = PositionSummary(entity),
                    after = op.Delete ? null : new { x, y, z }, beforeOrientation = OrientationSummary(orientation),
                    afterOrientation = op.Delete ? null : expectedOrientation, yawDegrees = op.Yaw },
                Write = () => {
                    if (op.Delete) ((IList)Get(layer, "Children")).Remove(entity);
                    else
                    {
                        if (op.X.HasValue || op.Y.HasValue)
                            Set(entity, "Position", Activator.CreateInstance(TypeOf("Essence.Editor.Bridge.Interop.Vector3fProxy"), x, y, z));
                        if (op.Yaw.HasValue) Set(entity, "Orientation", finalOrientation);
                        if (op.Owner.HasValue) Set(entity, "PlayerID", owner == 0 ? 0u : (uint)NativePlayerId(owner));
                        WriteFields(entity, fields);
                    }
                    MarkEntityLayerModified(scene, layer);
                },
                Verify = reopened => {
                    var reopenedLayer = FindLayer(reopened, selector.Layer) ?? throw new IOException("Entity layer disappeared: " + selector.Layer);
                    if ((op.Delete || owner != selector.Owner || Math.Abs(x - selector.X) > 0.01f || Math.Abs(z - selector.Z) > 0.01f) &&
                        SelectEntities(reopenedLayer, selector).Any())
                        throw new IOException("Entity remained at the old position: " + selector.Blueprint);
                    if (op.Delete) return;
                    var result = SelectEntities(reopenedLayer, finalSelector).Take(2).ToArray();
                    if (result.Length != 1 || !Near(Get(result[0], "Position"), "Y", y) ||
                        !OrientationSummary(Get(result[0], "Orientation")).Zip(expectedOrientation, (a, b) => Math.Abs(a - b) <= 0.001f).All(match => match))
                        throw new IOException("Entity edit did not persist: " + selector.Blueprint);
                    VerifyFields(result[0], fields);
                }
            };
        }

        private static bool Contains(string value, string query) => value != null && value.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
    }
}
