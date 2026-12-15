using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace AoE4MapCLI.BridgeHost
{
    internal sealed partial class ScenarioCommands
    {
        private const string ScenarioNamespace = "Essence.Editor.Bridge.Scenario.";
        private const string Blueprints = ScenarioNamespace + "Blueprints.";
        private readonly Assembly bridge;
        private readonly Action<string> log;
        private readonly Action<string> enterStage;
        private readonly Type proxy;
        private readonly Type factoryType;
        private readonly Type init;
        private readonly object factories;
        private readonly string extension;

        public ScenarioCommands(Assembly bridge, Type globalFactory, Action<string> log, Action<string> enterStage)
        {
            this.bridge = bridge;
            this.log = log;
            this.enterStage = enterStage;
            proxy = TypeOf(ScenarioNamespace + "ScenarioProxy");
            init = TypeOf(ScenarioNamespace + "ScenarioInit");
            factoryType = TypeOf(Blueprints + "IBlueprintFactory");
            extension = "." + ((string)proxy.GetProperty("Extension").GetValue(null)).TrimStart('.');
            var getExports = globalFactory.GetMethods().Single(m => m.Name == "GetExportedValues" &&
                m.IsGenericMethodDefinition && m.GetParameters().Length == 0);
            factories = TypedArray(factoryType, (IEnumerable)getExports.MakeGenericMethod(factoryType).Invoke(null, null));
            log("scenario extension=" + extension + "; factories=" + ((Array)factories).Length);
        }

        public object Run(string command, string input, string output, EditPlan plan, bool dryRun, NewMapOptions creation, string query, string at, float terrainStep, string scenarioType, ScreenshotOptions screenshotOptions, CameraRecording recording)
        {
            if (input != null) CheckMapPath(input);
            if (command == "export-canvases") return ExportCanvases(input, output, query);
            if (command == "export-minimap") return ExportScenarioMinimap(input, output);
            if (command == "record") return RecordScenario(input, output, recording);
            if (command == "screenshot") return ExportScenarioScreenshot(input, output, screenshotOptions);
            if (output != null) CheckMapPath(output);
            if (IsEditorQuery(command))
            {
                using (var scene = Open(input)) return EditorQuery(scene, command, query, at);
            }
            if (command == "list-entities" || command == "inspect-entities")
            {
                using (var scenario = Open(input))
                    return command == "list-entities" ? ListEntities(query) : InspectEntities(scenario, input, query);
            }
            if (command == "inspect-building-footprints")
            {
                using (var scenario = Open(input))
                {
                    enterStage("BuildingFootprints.Measure");
                    return InspectBuildingFootprints(scenario, query);
                }
            }
            if (command == "list-strip-materials")
            {
                using (var scenario = Open(input)) return ListStripMaterials(query);
            }
            if (command == "inspect-road-splines")
            {
                using (var scenario = Open(input)) return InspectRoadSplines(scenario, query);
            }
            if (command == "inspect-wall-splines")
            {
                using (var scenario = Open(input)) return InspectWallSplines(scenario, query);
            }
            if (command == "list-spline-components")
            {
                using (var scenario = Open(input)) return ListSplineComponents(scenario, query);
            }
            if (command == "list-land-tiles" || command == "inspect-land-tile")
            {
                using (var scenario = Open(input))
                    return command == "list-land-tiles" ? ListLandTiles(query) : InspectLandTile(scenario, at);
            }
            if (command == "inspect-route-connectivity")
            {
                using (var scenario = Open(input)) return InspectRouteConnectivity(scenario, query, at);
            }
            if (command == "inspect-impass-path")
            {
                using (var scenario = Open(input)) return InspectImpassPath(scenario, query, at);
            }
            if (command == "list-pass-types" || command == "inspect-impass")
            {
                using (var scenario = Open(input))
                    return command == "list-pass-types" ? ListPassTypes(scenario) : InspectImpass(scenario, query, at);
            }
            if (command == "inspect-water-flow")
            {
                using (var scenario = Open(input))
                {
                    enterStage("WaterFlow.Sample");
                    return InspectWaterFlow(scenario, at);
                }
            }
            if (command == "inspect-terrain-area")
            {
                using (var scenario = Open(input)) return InspectTerrainArea(scenario, at, terrainStep);
            }
            if (command == "sample-heights" || command == "sample-water-heights")
            {
                using (var scenario = Open(input))
                    return new { ok = true, path = input, samples = SampleHeights(scenario, command == "sample-water-heights", at) };
            }
            if (command == "inspect")
            {
                using (var scenario = Open(input)) return Summary(scenario, input);
            }
            if (command == "apply" && dryRun)
            {
                using (var scenario = Open(input))
                {
                    var changes = PreparePlan(scenario, plan, input).Select(change => change.Preview).ToArray();
                    return new { ok = true, dryRun = true, path = input, changes, summary = Summary(scenario, input) };
                }
            }
            if (output == null) throw new ArgumentException("Output path is required.");
            string outputDir = Path.GetDirectoryName(output);
            if (Directory.Exists(outputDir) || File.Exists(outputDir))
                throw new IOException("Output must be in a new directory: " + outputDir);
            string parent = Path.GetDirectoryName(outputDir);
            if (parent == null || !Directory.Exists(parent)) throw new DirectoryNotFoundException("Output parent directory must exist.");
            if (input != null && !String.Equals(Path.GetFileName(input), Path.GetFileName(output), StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Output must keep the source filename.");
            string staging = Path.Combine(parent, ".aoe4map-" + Guid.NewGuid().ToString("N"));
            enterStage("Bundle.Staging");
            log("Staging bundle: " + staging + "; output: " + output);
            Directory.CreateDirectory(staging);
            string map = Path.Combine(staging, Path.GetFileName(output));
            try
            {
                if (command == "roundtrip" || command == "apply") CopyBundle(Path.GetDirectoryName(input), staging);
                Change[] changes = null;
                using (IDisposable scene = command == "new-fixture" ? New(map, creation, scenarioType) : Open(map))
                {
                    if (command == "apply")
                    {
                        enterStage("EditPlan.Prepare");
                        changes = PreparePlan(scene, plan, map);
                        enterStage("EditPlan.Write");
                        foreach (var change in changes) change.Write();
                    }
                    Save(scene);
                    if (plan != null) FinalizeLayerFiles(map, plan);
                }
                if (!File.Exists(map)) throw new IOException("Bridge returned success but did not produce the map file.");
                object summary;
                using (var reopened = Open(map))
                {
                    enterStage("Bundle.Verify");
                    if (changes != null) foreach (var change in changes) change.Verify(reopened);
                    if (command == "new-fixture")
                    {
                        var terrain = GetComponent(reopened, TypeOf(Blueprints + "TerrainBlueprintComponent"));
                        if (terrain == null || Convert.ToInt32(Get(terrain, "Width")) != creation.Width + 1 ||
                            Convert.ToInt32(Get(terrain, "Height")) != creation.Height + 1 ||
                            Convert.ToSingle(Get(terrain, "PlayableWidth")) != creation.PlayableWidth ||
                            Convert.ToSingle(Get(terrain, "PlayableHeight")) != creation.PlayableHeight)
                            throw new IOException("Created scenario dimensions did not persist.");
                        if (Math.Abs(LandHeight(reopened, 0, 0) - creation.Elevation) > 0.025f)
                            throw new IOException("Initial terrain elevation did not persist.");
                        var slots = MapEntities(reopened).Where(IsStart).Select(e => Convert.ToInt32(Get(e, "PlayerID"))).OrderBy(n => n);
                        if (!slots.SequenceEqual(Enumerable.Range(1000, (int)creation.Starts)))
                            throw new IOException("Unexpected player starts after reopen.");
                        if (scenarioType != null && !String.Equals(scenarioType, Get(reopened, "ScenarioType")?.ToString(), StringComparison.Ordinal))
                            throw new IOException("Created scenario type did not persist: " + scenarioType);
                    }
                    summary = Summary(reopened, output);
                }
                enterStage("Bundle.Publish");
                Directory.Move(staging, outputDir);
                return command == "apply"
                    ? (object)new { ok = true, dryRun = false, path = output, operations = plan.Operations.Count, summary }
                    : summary;
            }
            catch
            {
                log("Diagnostic files kept at " + staging);
                throw;
            }
        }

        private void CheckMapPath(string path)
        {
            if (!Path.GetExtension(path).Equals(extension, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Expected a " + extension + " file: " + path);
        }

        private IDisposable Open(string path)
        {
            if (!File.Exists(path)) throw new FileNotFoundException("Map not found.", path);
            enterStage("ScenarioInit.Open");
            log("Opening: " + path);
            Type format = TypeOf(ScenarioNamespace + "ScenarioFormat");
            return RequireScenario(init.GetMethod("Open").Invoke(null, new object[] {
                Enum.Parse(format, "Scenario"), true, "tool:" + path, factories,
                Activator.CreateInstance(TypeOf(ScenarioNamespace + "OpenScenarioSettings")), Progress() }));
        }

        private IDisposable New(string path, NewMapOptions creation, string scenarioType)
        {
            ushort terrainWidth = creation.Width, terrainHeight = creation.Height;
            enterStage("ScenarioInit.New");
            Type settings = TypeOf(ScenarioNamespace + "NewScenarioSettings");
            object defaults = TypeOf(ScenarioNamespace + "NewScenarioOptions").GetMethod("Get").Invoke(null, null);
            if (defaults == null) throw new InvalidOperationException("Bridge did not load map template options.");
            string[] templates = Items(Get(defaults, "Blueprints")).Select(x => (string)Get(x, "Name")).ToArray();
            string template = templates.Length == 1 ? templates[0] : templates.FirstOrDefault(x => x.Equals("default", StringComparison.OrdinalIgnoreCase));
            log("Available templates: " + String.Join(", ", templates));
            if (creation.Template != null)
                template = templates.SingleOrDefault(t => String.Equals(t, creation.Template, StringComparison.OrdinalIgnoreCase))
                    ?? throw new ArgumentException("Unknown --template; installed: " + String.Join(", ", templates));
            if (creation.Starts > Convert.ToInt32(Get(defaults, "MaxPlayers")))
                throw new ArgumentException("Too many starts for installed editor: maximum " + Get(defaults, "MaxPlayers"));
            ushort chunkSize = Math.Max(terrainWidth, terrainHeight) > 512 && terrainWidth % 32 == 0 && terrainHeight % 32 == 0
                ? (ushort)32 : (ushort)16;
            object options = Activator.CreateInstance(settings, new object[] { template, terrainWidth, terrainHeight,
                1f, chunkSize, creation.Elevation, (float)creation.PlayableWidth, (float)creation.PlayableHeight, creation.Starts, true });
            var create = init.GetMethods().Single(m => m.Name == "New" && m.GetParameters()[2].ParameterType == settings);
            log($"Create request: template={template ?? "<none>"}; scenarioType={scenarioType ?? "<template-default>"}; terrain={terrainWidth}x{terrainHeight}; " +
                $"playable={creation.PlayableWidth}x{creation.PlayableHeight}; cell=1; chunk={chunkSize}; starts={creation.Starts}; height={creation.Elevation}; path={path}");
            var scene = RequireScenario(create.Invoke(null, new object[] { "tool:" + path, factories, options, Progress() }));
            try
            {
                if (scenarioType != null)
                {
                    enterStage("ScenarioInit.ConfigureType");
                    SetEnum(scene, "ScenarioType", scenarioType);
                    // Mirror ScenarioControl.InitializeScenarioType for explicit single-player types.
                    if (scenarioType == "Campaign" || scenarioType == "SingleplayerMod")
                    {
                        SetEnum(scene, "StartLocation", "Fixed");
                        Set(scene, "WinCondition", "no_win_condition");
                        int slot = 0;
                        foreach (object player in PlayerItems(scene))
                        {
                            SetEnum(player, "Status", slot == 0 ? "Open" : slot == 1 ? "AI" : "Closed");
                            slot++;
                        }
                    }
                }
                return scene;
            }
            catch { scene.Dispose(); throw; }
        }

        private static void SetEnum(object target, string property, string value)
        {
            var member = target.GetType().GetProperty(property) ?? throw new MissingMemberException(target.GetType().FullName, property);
            member.SetValue(target, Enum.Parse(member.PropertyType, value));
        }

        private Func<string, float, bool> Progress() => (message, _) => { if (!String.IsNullOrEmpty(message)) log(message); return true; };

        private static IDisposable RequireScenario(object value) => value as IDisposable ??
            throw new InvalidOperationException("Bridge did not return a usable scene.");

        private IEnumerable<object> MapEntities(object scene)
        {
            Type entityType = TypeOf(Blueprints + "EntityBlueprint");
            return Items(Get(scene, "Children"))
                .SelectMany(layer => Items(Get(layer, "Children")))
                .Where(entityType.IsInstanceOfType);
        }

        private static object PositionSummary(object entity)
        {
            object position = Get(entity, "Position");
            return new { x = Get(position, "X"), y = Get(position, "Y"), z = Get(position, "Z") };
        }

        private object Summary(object scene, string path)
        {
            var terrain = GetComponent(scene, TypeOf(Blueprints + "TerrainBlueprintComponent"));
            var player = GetComponent(scene, TypeOf(Blueprints + "ScenarioPlayerBlueprintComponent"));
            return new {
                ok = true, path, scenarioType = Get(scene, "ScenarioType")?.ToString(),
                startLocation = Get(scene, "StartLocation")?.ToString(), winCondition = Get(scene, "WinCondition"),
                width = terrain == null ? null : Get(terrain, "Width"),
                height = terrain == null ? null : Get(terrain, "Height"),
                cellSize = terrain == null ? null : Get(terrain, "CellSize"),
                playableWidth = terrain == null ? null : Get(terrain, "PlayableWidth"),
                playableHeight = terrain == null ? null : Get(terrain, "PlayableHeight"),
                layers = Items(Get(scene, "Children")).Select(x => (string)Get(x, "Name")).ToArray(),
                playerSlots = player == null ? (int?)null : Items(Get(player, "Players")).Count(),
                layerDetails = Items(Get(scene, "Children")).Select(layer => new { name = Get(layer, "Name"),
                    isDefault = Get(layer, "IsDefaultLayer"), locked = Get(layer, "IsLocked"), readOnly = Get(layer, "IsReadOnly"),
                    tags = Get(layer, "LayerSetTags"), instances = Items(Get(layer, "Instances")).Count() }).ToArray(),
                players = player == null ? new object[0] : Items(Get(player, "Players")).Select(x => new { playerId = Get(x, "PlayerID"), teamId = Get(x, "TeamID"), status = Get(x, "Status")?.ToString() }).ToArray(),
                entityCount = MapEntities(scene).Count(),
                playerStarts = MapEntities(scene).Where(IsStart).Select(x => new {
                    playerId = Convert.ToInt32(Get(x, "PlayerID")) - 999, position = PositionSummary(x) }).ToArray(),
                bridgeVersion = bridge.GetName().Version.ToString()
            };
        }

        private sealed class Change
        {
            internal object Preview;
            internal Action Write;
            internal Action<object> Verify;
        }

        private Change[] PreparePlan(object scene, EditPlan plan, string mapPath)
        {
            var players = new Lazy<Dictionary<int, object>>(() =>
                PlayerItems(scene).ToDictionary(x => Convert.ToInt32(Get(x, "PlayerID"))));
            var catalog = new Lazy<ILookup<string, CatalogEntry>>(() => EntityCatalog().ToLookup(entry => entry.Id, StringComparer.OrdinalIgnoreCase));
            var addedLayers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var editedEntities = new List<object>();
            var sculpt = new Dictionary<bool, SculptGrid>();
            var tileTargets = new Dictionary<(uint, uint), string>();
            var impassTargets = new Dictionary<(string, uint, uint), EditPlan.Operation>();
            var flows = new Lazy<FlowBatch>(() => PrepareFlows(scene, plan.Operations.OfType<EditPlan.WaterFlowEdit>()));
            var canvasTargets = new Dictionary<(string, uint, uint), EditPlan.CanvasEdit>();
            var symbols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var scattered = new List<(float x, float z)>();
            return plan.Operations.Select(operation =>
            {
                if (operation is EditPlan.CanvasImport import) return PrepareImportCanvas(scene, import);
                if (operation is EditPlan.TileReplacement replacement) return PrepareReplacement(scene, replacement);
                if (operation is EditPlan.ScatterEdit scatter) return PrepareScatter(scene, scatter, addedLayers, symbols, scattered);
                if (operation is EditPlan.SettingsEdit settings) return PrepareSettings(scene, settings);
                if (operation is EditPlan.ObjectEdit obj) return PrepareObject(scene, obj, addedLayers, symbols);
                if (operation is EditPlan.SplineEdit line) return PrepareSpline(scene, line);
                if (operation is EditPlan.CanvasEdit paint) return PrepareCanvas(scene, paint, canvasTargets);
                if (operation is EditPlan.SculptEdit stroke)
                {
                    if (!sculpt.TryGetValue(stroke.Water, out var grid))
                        sculpt.Add(stroke.Water, grid = new SculptGrid(this, scene, stroke.Water));
                    return grid.Prepare(stroke, stroke == plan.Operations.OfType<EditPlan.SculptEdit>().Last(s => s.Water == stroke.Water));
                }
                if (operation is EditPlan.ImpassPathEdit impassPath) return PrepareImpassPath(scene, impassPath, impassTargets);
                if (operation is EditPlan.LandTilePathEdit road) return PrepareLandTilePath(scene, road, tileTargets);
                if (operation is EditPlan.WaterFlowEdit flow) return PrepareWaterFlow(scene, flow, flows.Value);
                if (operation is EditPlan.LandTileEdit tile) return PrepareLandTile(scene, tile, tileTargets);
                if (operation is EditPlan.ImpassEdit impass) return PrepareImpass(scene, impass, impassTargets);
                if (operation is EditPlan.HeightMapEdit heightMap) return PrepareHeightMap(scene, heightMap);
                if (operation is EditPlan.RenameLayerEdit rename) return PrepareRenameLayer(scene, mapPath, rename);
                if (operation is EditPlan.DeleteLayerEdit delete) return PrepareDeleteLayer(scene, mapPath, delete);
                if (operation is EditPlan.AddLayerEdit add)
                {
                    var change = PrepareAddLayer(scene, mapPath, add);
                    addedLayers.Add(add.Name);
                    return change;
                }
                if (operation is EditPlan.WallSplineEdit wall)
                {
                    if (wall.Owner != 0 && !players.Value.ContainsKey(NativePlayerId(wall.Owner)))
                        throw new ArgumentException("Player slot not found: " + wall.Owner);
                    return PrepareWallSpline(scene, wall, catalog.Value, addedLayers);
                }
                if (operation is EditPlan.RoadSplineEdit spline) return PrepareRoadSpline(scene, spline, addedLayers);
                if (operation is EditPlan.PlaceEntityEdit entity)
                {
                    if (entity.Owner != 0 && !players.Value.ContainsKey(NativePlayerId(entity.Owner)))
                        throw new ArgumentException("Player slot not found: " + entity.Owner);
                    return PreparePlaceEntity(scene, entity, catalog.Value, addedLayers);
                }
                if (operation is EditPlan.ModifyEntityEdit edit) return PrepareModifyEntity(scene, edit, plan, editedEntities);
                var op = (EditPlan.PlayerEdit)operation;
                int id = NativePlayerId(op.PlayerId);
                if (!players.Value.TryGetValue(id, out var player))
                    throw new InvalidOperationException("Player slot not found: " + op.PlayerId);
                if (op is EditPlan.TeamEdit team)
                {
                    return new Change {
                        Preview = new { op = "setPlayerTeam", playerId = op.PlayerId, beforeTeamId = Get(player, "TeamID"), afterTeamId = team.TeamId },
                        Write = () => Set(player, "TeamID", team.TeamId),
                        Verify = reopened => {
                            var actual = PlayerItems(reopened).Single(x => Convert.ToInt32(Get(x, "PlayerID")) == id);
                            if (!Equals(Get(actual, "TeamID"), team.TeamId)) throw new IOException("Team did not persist for player " + op.PlayerId);
                        }
                    };
                }
                if (op is EditPlan.CreateStartEdit create) return PrepareCreateStart(scene, create, id, catalog.Value, addedLayers);
                if (op is EditPlan.DeleteStartEdit || op is EditPlan.StartEdit)
                {
                    object marker = FindStart(scene, id);
                    string layerName = (string)Get(Get(marker, "Parent"), "Name");
                    if (plan.Operations.OfType<EditPlan.RenameLayerEdit>().Any(item => String.Equals(item.From, layerName, StringComparison.OrdinalIgnoreCase)) ||
                        plan.Operations.OfType<EditPlan.DeleteLayerEdit>().Any(item => String.Equals(item.Name, layerName, StringComparison.OrdinalIgnoreCase)))
                        throw new ArgumentException("Start operation touches a layer being renamed or deleted: " + layerName);
                    if (plan.Operations.OfType<EditPlan.SettingsEdit>().Any(item => String.Equals(item.Layer, layerName, StringComparison.OrdinalIgnoreCase)
                            && item.Values.ContainsKey("IsNodeLocked")))
                        throw new ArgumentException("Start operation touches a layer whose lock is changing: " + layerName);
                    if (op is EditPlan.DeleteStartEdit deleteStart) return PrepareDeleteStart(scene, deleteStart, id);
                    return PrepareMoveStart(scene, (EditPlan.StartEdit)op, id);
                }
                throw new NotSupportedException(op.GetType().Name);
            }).ToArray();
        }

        private object FindEditableLayer(object scene, string name)
        {
            var matches = Items(Get(scene, "Children")).Where(layer => String.Equals((string)Get(layer, "Name"), name,
                StringComparison.OrdinalIgnoreCase)).ToArray();
            if (matches.Length != 1) throw new ArgumentException(matches.Length == 0 ? "Layer not found: " + name : "Ambiguous layer: " + name);
            object layer = matches[0];
            if ((bool)Get(layer, "IsDefaultLayer")) throw new ArgumentException("The default layer cannot be renamed or deleted.");
            if ((bool)Get(layer, "IsReadOnly") || (bool)Get(layer, "IsLocked")) throw new ArgumentException("Layer is locked or read-only: " + name);
            // Native instance counts also include ordinary live content; they do not identify external references.
            if (!String.IsNullOrWhiteSpace((string)Get(layer, "LayerSetTags")))
                throw new ArgumentException("Layer has layer-set tags: " + name);
            return layer;
        }

        private void CheckLayerFileTargets(object layer, string mapPath, string name, bool allowExisting)
        {
            string directory = Path.ChangeExtension(mapPath, null);
            var type = layer.GetType();
            foreach (string property in new[] { "Extension", "ExcludeExtension" })
            {
                string extension = (string)type.GetProperty(property).GetValue(null);
                string path = Path.Combine(directory, name + extension);
                if ((File.Exists(path) || Directory.Exists(path)) && !allowExisting)
                    throw new IOException("Layer path is occupied: " + path);
            }
        }

        private Change PrepareRenameLayer(object scene, string mapPath, EditPlan.RenameLayerEdit op)
        {
            object layer = FindEditableLayer(scene, op.From);
            if (Items(Get(scene, "Children")).Any(other => !ReferenceEquals(other, layer) &&
                String.Equals((string)Get(other, "Name"), op.To, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException("Layer already exists: " + op.To);
            CheckLayerFileTargets(layer, mapPath, op.To, false);
            return new Change {
                Preview = new { op = "renameLayer", from = op.From, to = op.To },
                Write = () => { Set(layer, "Name", op.To); Set(layer, "IsModified", true); },
                Verify = reopened => {
                    if (!Items(Get(reopened, "Children")).Any(item => !(bool)Get(item, "IsDefaultLayer") &&
                        String.Equals((string)Get(item, "Name"), op.To, StringComparison.Ordinal)))
                        throw new IOException("Renamed layer did not persist: " + op.To);
                    if (Items(Get(reopened, "Children")).Any(item => String.Equals((string)Get(item, "Name"), op.From, StringComparison.OrdinalIgnoreCase)))
                        throw new IOException("Old layer name remained after rename: " + op.From);
                }
            };
        }

        private Change PrepareDeleteLayer(object scene, string mapPath, EditPlan.DeleteLayerEdit op)
        {
            object layer = FindEditableLayer(scene, op.Name);
            CheckLayerFileTargets(layer, mapPath, op.Name, true);
            var children = (IList)Get(scene, "Children");
            var contents = Items(Get(layer, "Children")).ToArray();
            var entityType = TypeOf(Blueprints + "EntityBlueprint");
            if (contents.Any(item => !entityType.IsInstanceOfType(item)))
                throw new ArgumentException("Layer contains non-entity objects; remove or relocate them explicitly: " + op.Name);
            if (contents.Any(IsStart))
                throw new ArgumentException("Layer contains a player start marker; resolve it with a separate start edit: " + op.Name);
            if (contents.Any(item => (bool)Get(item, "IsReadOnly") || (bool)Get(item, "IsLocked") ||
                Items(Get(item, "Children")).Any() || !String.IsNullOrWhiteSpace((string)Get(item, "GroupNames"))))
                throw new ArgumentException("Layer contains protected, grouped, or scripted entities: " + op.Name);
            int entityCount = contents.Length;
            return new Change {
                Preview = new { op = "deleteLayer", name = op.Name, entitiesRemoved = entityCount },
                Write = () => { children.Remove(layer); },
                Verify = reopened => {
                    if (Items(Get(reopened, "Children")).Any(item => String.Equals((string)Get(item, "Name"), op.Name, StringComparison.OrdinalIgnoreCase)))
                        throw new IOException("Deleted layer remained after reopen: " + op.Name);
                }
            };
        }

        private void FinalizeLayerFiles(string mapPath, EditPlan plan)
        {
            var renamed = plan.Operations.OfType<EditPlan.RenameLayerEdit>().ToArray();
            var deleted = plan.Operations.OfType<EditPlan.DeleteLayerEdit>().ToArray();
            foreach (var operation in renamed.Select(item => new { From = item.From, To = item.To })
                .Concat(deleted.Select(item => new { From = item.Name, To = (string)null })))
            {
                string directory = Path.ChangeExtension(mapPath, null);
                var type = TypeOf(Blueprints + "LayerBlueprint");
                foreach (string property in new[] { "Extension", "ExcludeExtension" })
                {
                    string extension = (string)type.GetProperty(property).GetValue(null);
                    string source = Path.Combine(directory, operation.From + extension);
                    if (!File.Exists(source)) continue;
                    string target = operation.To == null ? null : Path.Combine(directory, operation.To + extension);
                    if (target == null || File.Exists(target)) File.Delete(source);
                    else File.Move(source, target);
                }
            }
        }

        private Change PrepareAddLayer(object scene, string mapPath, EditPlan.AddLayerEdit operation)
        {
            string name = operation.Name;
            var layerType = TypeOf(Blueprints + "LayerBlueprint");
            var children = (IList)Get(scene, "Children");
            if (Items(children).Any(layer => String.Equals((string)Get(layer, "Name"), name, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException("Layer already exists: " + name);
            string layerDirectory = Path.ChangeExtension(mapPath, null);
            if (File.Exists(layerDirectory)) throw new IOException("Layer directory is occupied: " + layerDirectory);
            foreach (string property in new[] { "Extension", "ExcludeExtension" })
            {
                string extension = (string)layerType.GetProperty(property).GetValue(null);
                string target = Path.Combine(layerDirectory, name + extension);
                if (File.Exists(target) || Directory.Exists(target)) throw new IOException("Layer path is occupied: " + target);
            }
            return new Change {
                Preview = new { op = "addLayer", name, locked = operation.Locked, layerSetTags = operation.Tags },
                Write = () => {
                    object layer = Activator.CreateInstance(layerType, name);
                    Set(layer, "IsModified", true);
                    children.Add(layer);
                    if (operation.Tags != null) Set(layer, "LayerSetTags", operation.Tags);
                    if (operation.Locked) Set(layer, "IsNodeLocked", true);
                },
                Verify = reopened => {
                    var layer = FindLayer(reopened, name);
                    if (layer == null || (bool)Get(layer, "IsDefaultLayer") ||
                        !String.Equals((string)Get(layer, "Name"), name, StringComparison.Ordinal))
                        throw new IOException("Layer did not persist: " + name);
                    if (operation.Tags != null && !String.Equals((string)Get(layer, "LayerSetTags"), operation.Tags, StringComparison.Ordinal))
                        throw new IOException("Layer-set tags did not persist: " + name);
                    if (operation.Locked && (!(bool)Get(layer, "IsNodeLocked") || !(bool)Get(layer, "IsLocked")))
                        throw new IOException("Layer lock did not persist: " + name);
                }
            };
        }

        private static bool Near(object position, string axis, float expected) =>
            Math.Abs((float)Get(position, axis) - expected) <= 0.01f;

        private float LandHeight(object scene, float x, float z)
        {
            var terrain = GetComponent(scene, TypeOf(Blueprints + "TerrainBlueprintComponent"));
            if (terrain == null) throw new InvalidOperationException("Scenario has no terrain component.");
            return ReadTerrainHeight(terrain, x, z, false);
        }

        private float ReadTerrainHeight(object terrain, float x, float z, bool water)
        {
            var point = Activator.CreateInstance(TypeOf("Essence.Editor.Bridge.Interop.Vector2fProxy"), x, z);
            var args = new object[] { point, 0f };
            if (!(bool)terrain.GetType().GetMethod(water ? "GetWaterHeight" : "GetLandHeight").Invoke(terrain, args))
                throw new ArgumentException("Position is outside the terrain: (" + x + ", " + z + ")");
            return (float)args[1];
        }

        private static void Set(object source, string name, object value)
        {
            var property = source.GetType().GetProperty(name);
            if (property == null || !property.CanWrite) throw new MissingMemberException(source.GetType().FullName, name);
            property.SetValue(source, value);
        }

        private static int NativePlayerId(int playerSlot) => 999 + playerSlot;

        private IEnumerable<object> PlayerItems(object scene)
        {
            object component = GetComponent(scene, TypeOf(Blueprints + "ScenarioPlayerBlueprintComponent"));
            if (component == null) throw new InvalidOperationException("Scenario has no player component.");
            return Items(Get(component, "Players"));
        }

        private void Save(object scene)
        {
            enterStage("ScenarioProxy.Save");
            var layers = Items(Get(scene, "Children")).Where(x => !(bool)Get(x, "IsDefaultLayer"));
            Type overridable = TypeOf(Blueprints + "IOverridableBlueprint");
            object terrain = GetComponent(scene, TypeOf(Blueprints + "TerrainBlueprintComponent"));
            var overrides = terrain == null ? Enumerable.Empty<object>() : Items(Get(terrain, "Components"))
                .Where(x => overridable.IsInstanceOfType(x) && (bool)Get(x, "IsModified"));
            if (!(bool)proxy.GetMethod("Save").Invoke(scene, new[] { (object)true,
                TypedArray(TypeOf(Blueprints + "LayerBlueprint"), layers), TypedArray(overridable, overrides) }))
                throw new IOException("ScenarioProxy.Save returned false.");
            enterStage("ScenarioBlueprint.SaveScenarioInfo");
            if (!(bool)proxy.GetMethod("SaveScenarioInfo").Invoke(scene, null)) throw new IOException("SaveScenarioInfo returned false.");
        }

        private object GetComponent(object source, Type type) => proxy.GetMethods().Single(m => m.Name == "GetComponent" &&
            m.IsGenericMethodDefinition && m.GetParameters().Length == 0).MakeGenericMethod(type).Invoke(source, null);

        private Type TypeOf(string name) => bridge.GetType(name, true);
        private static object Get(object source, string name) => (source.GetType().GetProperty(name) ??
            throw new MissingMemberException(source.GetType().FullName, name)).GetValue(source);
        private static IEnumerable<object> Items(object sequence) => ((IEnumerable)sequence).Cast<object>();
        private static Array TypedArray(Type type, IEnumerable items)
        {
            object[] values = items.Cast<object>().ToArray();
            Array result = Array.CreateInstance(type, values.Length);
            for (int i = 0; i < values.Length; i++) result.SetValue(values[i], i);
            return result;
        }

        private static void CopyBundle(string source, string destination)
        {
            // The caller supplies a dedicated map directory; copy its tree without following links.
            if ((File.GetAttributes(source) & FileAttributes.ReparsePoint) != 0) throw new IOException("Reparse point: " + source);
            foreach (string path in Directory.EnumerateFileSystemEntries(source))
            {
                var attributes = File.GetAttributes(path);
                if ((attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("Reparse point: " + path);
                string target = Path.Combine(destination, Path.GetFileName(path));
                if ((attributes & FileAttributes.Directory) != 0)
                {
                    Directory.CreateDirectory(target);
                    CopyBundle(path, target);
                }
                else File.Copy(path, target);
            }
        }
    }
}
