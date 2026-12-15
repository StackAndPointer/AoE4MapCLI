using System;
using System.Collections.Generic;
using System.Linq;

namespace AoE4MapCLI.BridgeHost
{
    internal sealed partial class ScenarioCommands
    {
        internal static readonly string[] EditorQueries = { "list-assets", "inspect-canvases", "sample-canvas", "inspect-objects", "inspect-settings", "validate-map" };
        internal static bool IsEditorQuery(string command) => EditorQueries.Contains(command);

        private object EditorQuery(object scene, string command, string query, string at)
        {
            switch (command)
            {
                case "list-assets": return ListAssets(query);
                case "inspect-objects": return InspectObjects(scene, query);
                case "inspect-settings": return InspectSettings(scene);
                case "validate-map": return ValidateMap(scene);
                case "sample-canvas": return SampleCanvas(scene, query, at);
                case "inspect-canvases":
                    var terrain = GetComponent(scene, TypeOf(Blueprints + "TerrainBlueprintComponent"));
                    return new {
                        ok = true,
                        components = Items(Get(scene, "Components")).Select(x => x.GetType().Name).ToArray(),
                        canvases = Items(Get(terrain, "Components")).Select(x => new {
                            type = x.GetType().Name, readOnly = Get(x, "IsReadOnly"), locked = Get(x, "IsLocked"),
                            width = TryGet(x, "Width"), height = TryGet(x, "Height"), cellSize = TryGet(x, "CellSize"),
                            brushes = ((Type[])x.GetType().GetMethod("GetBrushTypes")?.Invoke(x, null))?.Select(t => t.Name).ToArray(),
                            palette = TryGet(x, "Children") is System.Collections.IEnumerable entries
                                ? Items(entries).Take(100).Select(c => new { name = TryGet(c, "DisplayName"), id = TryGet(c, "Blueprint") }).ToArray() : null
                        }).ToArray()
                    };
                default: throw new ArgumentException("Unknown editor query: " + command);
            }
        }

        private static readonly string[] AssetKinds = {
            "Visual", "Splat", "Decal", "Squad", "Grass", "WaterTile", "ScarMarker", "Light", "ActionMarker",
            "WaypointPath", "Prefab", "FogVolume", "AudioRegion", "ShapeDeform", "HeightfieldDeform", "Spline"
        };
        private readonly Dictionary<string, CatalogEntry[]> assets = new Dictionary<string, CatalogEntry[]>();

        private CatalogEntry[] Catalog(string kind)
        {
            if (!AssetKinds.Contains(kind)) throw new ArgumentException("Unknown asset kind: " + kind);
            if (assets.TryGetValue(kind, out var cached)) return cached;
            var factory = Activator.CreateInstance(TypeOf(Blueprints + kind + "BrowsableBlueprintFactory"), true);
            var list = new List<CatalogEntry>();
            foreach (object d in Items(factory.GetType().GetMethod("GetBrowsableBlueprints").Invoke(factory, null)))
            {
                string label = (string)Get(d, "DisplayName"), folder = (string)Get(d, "Path");
                var args = new object[1];
                string id = (bool)d.GetType().GetMethod("GetAliasedFileName").Invoke(d, args)
                    ? (string)args[0] : String.IsNullOrEmpty(folder) ? label : folder.TrimEnd('/', '\\') + "/" + label;
                if (!String.IsNullOrWhiteSpace(id)) list.Add(new CatalogEntry {
                    Id = id.Replace('\\', '/'), Label = label, Folder = folder, Descriptor = d
                });
            }
            return assets[kind] = list.OrderBy(entry => entry.Id, StringComparer.OrdinalIgnoreCase).ToArray();
        }

        private readonly Dictionary<(string, string), CatalogEntry> resolvedAssets = new Dictionary<(string, string), CatalogEntry>();

        private CatalogEntry Asset(string kind, string id)
        {
            if (resolvedAssets.TryGetValue((kind, id), out var hit)) return hit;
            var matches = Catalog(kind).Where(e => SameMaterial(e.Id, id)).Take(2).ToArray();
            if (matches.Length != 1) throw new ArgumentException($"Expected one installed {kind} asset: {id}");
            return resolvedAssets[(kind, id)] = matches[0];
        }

        private object ListAssets(string query)
        {
            if (String.IsNullOrWhiteSpace(query)) return new { ok = true, kinds = AssetKinds };
            var parts = query.Split(new[] { ':' }, 2);
            var kind = AssetKinds.SingleOrDefault(k => k.Equals(parts[0], StringComparison.OrdinalIgnoreCase))
                ?? throw new ArgumentException("Use --query KIND[:filter]; omit --query to list kinds.");
            string filter = parts.Length == 2 ? parts[1] : "";
            var hits = Catalog(kind).Where(e => Contains(e.Id, filter) || Contains(e.Label, filter) || Contains(e.Folder, filter)).ToArray();
            return new { ok = true, kind, total = hits.Length, assets = hits.Take(100).Select(e => new {
                id = e.Id, label = e.Label, path = e.Folder, type = ((Type)Get(e.Descriptor, "BlueprintType"))?.Name
            }).ToArray() };
        }
    }
}
