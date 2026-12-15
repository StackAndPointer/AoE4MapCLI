using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace AoE4MapCLI.BridgeHost
{
    internal sealed partial class EditPlan
    {
        internal sealed class SettingsEdit : Operation
        {
            internal string Op, Layer;
            internal int Index;
            internal IDictionary<string, object> Values;
        }

        private static SettingsEdit ParseSettings(IDictionary<string, object> op, string name, HashSet<string> keys)
        {
            var edit = new SettingsEdit { Op = name, Values = Properties(op) };
            string key = name;
            switch (name)
            {
                case "setPlayer":
                    Fields(op, "playerId", "properties");
                    if (!op.TryGetValue("playerId", out var raw) || !(raw is int player) || player < 1 || player > 16)
                        throw new ArgumentException("setPlayer needs playerId 1..16.");
                    edit.Index = player;
                    key += ":" + player;
                    break;
                case "setLayer":
                    Fields(op, "layer", "properties");
                    edit.Layer = Text(op, "layer");
                    key = "layer:" + edit.Layer.ToUpperInvariant();
                    if (edit.Values.TryGetValue("LayerSetTags", out var value) && (!(value is string tags) ||
                        tags.Length > 256 || tags != "" && !Regex.IsMatch(tags, @"\A[A-Za-z0-9_-]{1,32}(?: [A-Za-z0-9_-]{1,32}){0,15}\z")))
                        throw new ArgumentException("Invalid layer tags.");
                    break;
                case "setAtmosphereState":
                case "setWaterTile":
                    Fields(op, "index", "properties");
                    if (!op.TryGetValue("index", out var slot) || !(slot is int index) || index < 0 || index > 255)
                        throw new ArgumentException(name + " needs index 0..255.");
                    edit.Index = index;
                    key += ":" + index;
                    break;
                default: Fields(op, "properties"); break;
            }
            var supported = ScenarioCommands.SettingsFields(name).Split(' ');
            foreach (var property in edit.Values.Keys)
                if (!supported.Contains(property)) throw new ArgumentException("Unknown " + name + " property: " + property);
            if (!keys.Add(key)) throw new ArgumentException("Conflicting settings: " + key);
            return edit;
        }
    }

    internal sealed partial class ScenarioCommands
    {
        internal static string SettingsFields(string op)
        {
            switch (op)
            {
                case "setScenario": return "Name AbbreviatedName Description LongDescription ScenarioType StartLocation WinCondition PlayerDropBehavior PlayerKilledBehavior HasScriptedAI DisablePathfinding AudioRiverDetectionEnabled SoundBiome Visible SortIndex CameraOverrideGlobalSettings CameraAngle CameraDeclination CameraHeight CameraFocusOnStartingPos";
                case "setPlayer": return "Status Race AIDifficulty PaintScheme StartingConditions DoNotRandomize LockPaintScheme LockTeam LockRace LockAIDifficulty LockStatus LockSwap";
                case "setLayer": return "Description LayerSetTags IsNodeLocked";
                case "setAtmosphereState": return "TimeOfDayProp SunLightOrbit SunLightAngle SunLightDiffuseColour SunLightDiffuseIntensity SunLightShadowIntensity SunLightShadowPenumbraSize SunLightShadowPenumbraDistance AmbientLightRotation AmbientScale AmbientScaleFX SunCloudIntensity SunCloudScale SunCloudScrollDirection SunCloudScrollSpeed SkyProbeCloudsThickness SkyProbeCloudsDensityScale FogBaseHeight FogAwaySunStart FogAwaySunEnd FogTowardsSunStart FogTowardsSunEnd FogVolumeExtinction FogVolumePhase WindStrength WindStrengthWater WindDirection WindDirectionWater WindDeclination Exposure BloomStrength BloomThreshold BloomBlurScale";
                case "setTerrain": return "CompositeMinHeight CompositeMinHeightEnabled UIProjectionMinimumHeight DesiredTexelsPerMeter BlendTextureNormals BlendPaintSpread BlendPaintSmoothing";
                case "setWaterTile": return "DisplayName DeepWaterColour DeepWaterDepth IsReflective Bumpiness EmissiveFactor WaterHeightBlendScale WaterHeightBlendOffset FlowMaterialScale FlowResetTimePeriod FlowStrength FlowMaxWaveHeight FlowMaxWaveLength FlowMaxWaveSteepness FlowWaveSpread FlowWaveVariance FoamMaterialScale FoamFlowResetTimePeriod FoamFlowStrength WindMaterialScale WindFactor WindMinWaveHeight WindMaxWaveHeight WindMaxWaveLength WindMaxWaveSteepness WindWaveSpread WindWaveVariance";
                default: throw new ArgumentException("Unknown settings group: " + op);
            }
        }

        private object SettingsTarget(object scene, EditPlan.SettingsEdit op)
        {
            switch (op.Op)
            {
                case "setScenario": return scene;
                case "setPlayer": return PlayerItems(scene).SingleOrDefault(p => Convert.ToInt32(Get(p, "PlayerID")) == NativePlayerId(op.Index));
                case "setLayer": return FindLayer(scene, op.Layer);
                case "setTerrain": return GetComponent(scene, TypeOf(Blueprints + "TerrainBlueprintComponent"));
                case "setAtmosphereState":
                    var atmosphere = GetComponent(scene, TypeOf(Blueprints + "AtmosphereBlueprintComponent"));
                    if (atmosphere == null) return null;
                    var state = Items(Get(atmosphere, "Components")).ElementAtOrDefault(op.Index);
                    if (state?.GetType().Name != "AtmosphereStateBlueprintComponent")
                        throw new ArgumentException("Expected an embedded atmosphere state, not a missing or referenced preset.");
                    return state;
                case "setWaterTile": return Items(Get(PaintCanvas(scene, "waterTile", false), "Children")).ElementAtOrDefault(op.Index);
                default: throw new ArgumentException("Unknown settings group.");
            }
        }

        private object InspectSettings(object scene)
        {
            var enums = new Dictionary<string, string[]>();
            Dictionary<string, object> Read(string op, object source)
            {
                var values = ReadFields(source, SettingsFields(op));
                foreach (var key in values.Keys)
                {
                    var t = source.GetType().GetProperty(key).PropertyType;
                    if (t.IsEnum) enums[op + "." + key] = Enum.GetNames(t);
                }
                return values;
            }
            var terrain = GetComponent(scene, TypeOf(Blueprints + "TerrainBlueprintComponent"));
            var tiles = Items(Get(terrain, "Components")).SingleOrDefault(c => c.GetType().Name == "WaterTileBlueprintComponent");
            var atmosphere = GetComponent(scene, TypeOf(Blueprints + "AtmosphereBlueprintComponent"));
            return new {
                ok = true, scenario = Read("setScenario", scene), terrain = Read("setTerrain", terrain),
                states = atmosphere == null ? null : Items(Get(atmosphere, "Components")).Select((state,index) => new {
                    index, name = TryGet(state, "SettingsName"), reference = TryGet(state, "Reference"),
                    properties = state.GetType().Name == "AtmosphereStateBlueprintComponent" ? Read("setAtmosphereState", state) : null
                }).ToArray(),
                players = PlayerItems(scene).Select(p => new { playerId = Convert.ToInt32(Get(p, "PlayerID")) - 999,
                    teamId = Get(p, "TeamID"), properties = Read("setPlayer", p) }).ToArray(),
                layers = Items(Get(scene, "Children")).Select(layer => new { layer = Get(layer, "Name"),
                    properties = Read("setLayer", layer) }).ToArray(),
                waterTiles = tiles == null ? null : Items(Get(tiles, "Children")).Select((tile, index) =>
                    new { index, properties = Read("setWaterTile", tile) }).ToArray(), enums
            };
        }

        private Change PrepareSettings(object scene, EditPlan.SettingsEdit op)
        {
            object target = SettingsTarget(scene, op) ?? throw new ArgumentException("Missing target: " + op.Op + " " + op.Layer + op.Index);
            bool unlock = op.Op == "setLayer" && op.Values.Count == 1 && op.Values.TryGetValue("IsNodeLocked", out var flag) && Equals(false, flag);
            if ((bool)Get(target, "IsReadOnly") || (bool)Get(target, "IsLocked") && !unlock)
                throw new ArgumentException("Read-only or locked settings. Unlock the layer separately.");
            var fields = BindFields(target.GetType(), SettingsFields(op.Op), op.Values);
            foreach (var entry in fields)
            {
                if (entry.Value is string s && new[] { "Race", "PaintScheme", "StartingConditions", "WinCondition", "SoundBiome" }.Contains(entry.Key)
                    && !Regex.IsMatch(s, @"\A[A-Za-z0-9_-]{0,128}\z"))
                    throw new ArgumentException("Invalid identifier: " + entry.Key);
                if (entry.Value is float f && (Math.Abs(f) > 10000 || (entry.Key == "DesiredTexelsPerMeter" ||
                    entry.Key == "DeepWaterDepth" || entry.Key == "CameraHeight" || entry.Key.EndsWith("Period")) && f <= 0))
                    throw new ArgumentException("Invalid numeric setting: " + entry.Key);
            }
            return new Change {
                Preview = new { op = op.Op, layer = op.Layer, index = op.Index,
                    before = ReadFields(target, String.Join(" ", fields.Keys)), after = op.Values },
                Write = () => {
                    WriteFields(target, fields);
                    if (op.Layer != null) MarkEntityLayerModified(scene, target);
                    else Set(scene, "IsModified", true);
                },
                Verify = reopened => VerifyFields(SettingsTarget(reopened, op) ?? throw new IOException("Settings target disappeared."), fields)
            };
        }
    }
}
