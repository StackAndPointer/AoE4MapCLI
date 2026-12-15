using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace AoE4MapCLI.BridgeHost
{
    internal sealed partial class EditPlan
    {
        internal sealed class CanvasEdit : Operation
        {
            internal string Canvas, Text, State;
            internal int Size, Height;
            internal float Number;
            internal List<float[]> Points;
        }

        internal static readonly Dictionary<string, string> CanvasKinds = new Dictionary<string, string> {
            ["colour"] = "ColourMap", ["snow"] = "SnowDepthMap", ["grass"] = "Grass",
            ["waterTile"] = "WaterTile", ["interactivity"] = "InteractivityMap"
        };

        private static CanvasEdit ParseCanvas(IDictionary<string, object> op)
        {
            if (!op.TryGetValue("canvas", out var kind) || !(kind is string canvas) || !CanvasKinds.ContainsKey(canvas) ||
                !(canvas == "grass" ? HasFields(op, "op", "canvas", "points", "size", "value", "height", "state")
                    : HasFields(op, "op", "canvas", "points", "size", "value")) ||
                !(op["size"] is int size) || size < 1 || size > 31 || size % 2 != 1)
                throw new ArgumentException("Invalid paintCanvas fields or brush size.");
            var edit = new CanvasEdit { Canvas = canvas, Size = size, Text = op["value"] as string, Points = ParsePoints(op["points"], 1) };
            if (canvas == "grass")
            {
                if (!IsEntityText(edit.Text, 512) || !(op["height"] is int h) || h < 0 || h > 255 ||
                    !(op["state"] is string state) || !new[] { "Normal", "Crushed", "Burnt" }.Contains(state))
                    throw new ArgumentException("Expected grass asset, height 0..255 and state Normal, Crushed or Burnt.");
                edit.Height = h;
                edit.State = state;
            }
            else if (canvas == "colour")
            {
                if (!Regex.IsMatch(edit.Text ?? "", @"\A#[0-9a-fA-F]{6}\z")) throw new ArgumentException("Use #RRGGBB.");
            }
            else if (!TryCoordinate(op["value"], out edit.Number) || edit.Number < 0 ||
                (canvas == "snow" ? edit.Number > 10 : !(op["value"] is int) || edit.Number > (canvas == "interactivity" ? 63 : 255)))
                throw new ArgumentException("Expected snow depth 0..10, interactivity 0..63 or water tile index 0..255.");
            return edit;
        }
    }

    internal sealed partial class ScenarioCommands
    {
        private object PaintCanvas(object scene, string kind, bool write)
        {
            if (kind == null || !EditPlan.CanvasKinds.TryGetValue(kind, out string type))
                throw new ArgumentException("Choose canvas: " + String.Join(", ", EditPlan.CanvasKinds.Keys));
            var terrain = GetComponent(scene, TypeOf(Blueprints + "TerrainBlueprintComponent"));
            if (write) return TerrainCanvas(terrain, type);
            return terrain.GetType().GetMethod("GetComponent", new[] { typeof(Type) })
                .Invoke(terrain, new object[] { TypeOf(Blueprints + type + "BlueprintComponent") })
                ?? throw new ArgumentException("Canvas missing: " + kind);
        }

        private IDisposable CanvasBrush(object canvas, string kind)
        {
            string name = kind == "colour" ? "FeatheredTipColourMap" : kind == "waterTile" ? "FeatheredTipTile" : kind == "grass" ? "Grass" : null;
            if (name != null) return (IDisposable)Activator.CreateInstance(TypeOf(Blueprints + name + "BlueprintComponentBrush"), canvas);
            if (kind == "snow")
                return (IDisposable)Activator.CreateInstance(TypeOf(Blueprints + "HeightMapBlueprintComponentBrush"),
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, null, new[] { canvas }, null);
            return (IDisposable)canvas.GetType().GetMethod("CreateDefaultBrush").Invoke(canvas,
                new[] { Enum.Parse(TypeOf(Blueprints + "DefaultBrush"), "Primary") });
        }

        private object ColourValue(string hex)
        {
            object colour = Activator.CreateInstance(TypeOf("Essence.Editor.Bridge.Interop.ColourProxy"));
            for (int i = 0; i < 3; i++) Set(colour, "RGB"[i].ToString(), Convert.ToByte(hex.Substring(1 + i * 2, 2), 16));
            Set(colour, "A", (byte)255);
            return colour;
        }

        private static string HexColour(object colour) => $"#{Get(colour, "R"):X2}{Get(colour, "G"):X2}{Get(colour, "B"):X2}";

        private object CanvasValue(object canvas, string kind, object brush, uint x, uint z)
        {
            var sample = canvas.GetType().GetMethod("Sample", new[] { TypeOf(Blueprints + "ITerrainBlueprintComponentBrush"), typeof(uint), typeof(uint) });
            if (!(bool)sample.Invoke(canvas, new[] { brush, x, z })) return null;
            switch (kind)
            {
                case "colour": return HexColour(Get(brush, "Colour"));
                case "snow": return Get(brush, "Height");
                case "grass": return Get(brush, "Type") is object grass ? Get(grass, "Blueprint") : null;
                case "waterTile": return ((IList)Get(canvas, "Children")).IndexOf(Get(brush, "Tile"));
                default: return Get(brush, "Target");
            }
        }

        private object SampleCanvas(object scene, string kind, string at)
        {
            if (String.IsNullOrWhiteSpace(at) || at.Length > 8192 || at.Split(';').Length > 64)
                throw new ArgumentException("Use --at=x,z[;x,z...] for 1..64 positions.");
            var canvas = PaintCanvas(scene, kind, false);
            using (var brush = CanvasBrush(canvas, kind))
            {
                var samples = at.Split(';').Select(ParseHeightPoint).Select(p => {
                    var cell = LandTileCell(canvas, p.x, p.z);
                    var value = CanvasValue(canvas, kind, brush, (uint)cell[2], (uint)cell[3]);
                    return new { p.x, p.z, value, height = kind == "grass" && value != null ? Get(brush, "Height") : null,
                        state = kind == "grass" && value != null ? Get(brush, "State").ToString() : null };
                }).ToArray();
                return new { ok = true, canvas = kind, samples };
            }
        }

        private Change PrepareCanvas(object scene, EditPlan.CanvasEdit op, Dictionary<(string, uint, uint), EditPlan.CanvasEdit> targets)
        {
            string kind = op.Canvas;
            object canvas = PaintCanvas(scene, kind, true);
            var children = TryGet(canvas, "Children") as IList;
            if (kind == "waterTile" && op.Number >= children.Count) throw new ArgumentException("Unknown water tile index.");
            var asset = kind == "grass" ? Asset("Grass", op.Text) : null;
            string grassId = null;
            var centers = new HashSet<(uint x, uint z)>();
            int r = op.Size / 2;
            uint width = (uint)Get(canvas, "Width"), height = (uint)Get(canvas, "Height");
            float cellSize = (float)Get(canvas, "CellSize");
            for (int i = 0; i < op.Points.Count; i++)
            {
                var a = op.Points[Math.Max(i - 1, 0)];
                var b = op.Points[i];
                int steps = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(b[0] - a[0]), Math.Abs(b[1] - a[1])) * 2 / cellSize));
                if (steps > 20000) throw new ArgumentException("Brush segment too long.");
                for (int k = 0; k <= steps; k++)
                {
                    float t = (float)k / steps;
                    object[] c = LandTileCell(canvas, a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t);
                    uint x = (uint)c[2], z = (uint)c[3];
                    if (x < r || z < r || x + r >= width || z + r >= height) throw new ArgumentException("Brush extends outside " + kind);
                    if (!centers.Add((x, z))) continue;
                    for (int j = -r; j <= r; j++)
                        for (int h = -r; h <= r; h++)
                        {
                            var key = (kind, (uint)(x + h), (uint)(z + j));
                            if (targets.ContainsKey(key) || h == 0 && j == 0) targets[key] = op;
                        }
                    if (targets.Count > 20000) throw new ArgumentException("Too many paintCanvas positions.");
                }
            }
            return new Change {
                Preview = new { op = "paintCanvas", canvas = kind, size = op.Size, centers = centers.Count, value = (object)op.Text ?? op.Number },
                Write = () => {
                    using ((IDisposable)proxy.GetMethod("CreateEditContext", Type.EmptyTypes).Invoke(scene, null))
                    using (var brush = CanvasBrush(canvas, kind))
                    {
                        SetEnum(brush, "Shape", "Square");
                        Set(brush, "Size", op.Size);
                        if (TryGet(brush, "Feather") != null) Set(brush, "Feather", 0f);
                        switch (kind)
                        {
                            case "colour":
                                SetEnum(brush, "Mode", "Normal");
                                Set(brush, "Colour", ColourValue(op.Text));
                                break;
                            case "snow":
                                SetEnum(brush, "Mode", "Set");
                                Set(brush, "Height", op.Number);
                                break;
                            case "waterTile": Set(brush, "Tile", children[(int)op.Number]); break;
                            case "grass":
                                var tile = asset.Descriptor.GetType().GetMethod("CreateBlueprint").Invoke(asset.Descriptor, new[] { scene, null });
                                grassId = (string)Get(tile, "Blueprint");
                                var existing = Items(children).SingleOrDefault(c => SameMaterial((string)Get(c, "Blueprint"), grassId));
                                if (existing == null) children.Add(tile);
                                Set(brush, "LockType", false);
                                Set(brush, "LockHeight", false);
                                Set(brush, "LockState", false);
                                Set(brush, "Type", existing ?? tile);
                                SetEnum(brush, "State", op.State);
                                Set(brush, "Height", (byte)op.Height);
                                break;
                            default: Set(brush, "Target", (byte)op.Number); break;
                        }
                        Type type = canvas.GetType();
                        var paint = type.GetMethod("Paint", new[] { TypeOf(Blueprints + "ITerrainBlueprintComponentBrush"), typeof(uint), typeof(uint), typeof(float) });
                        type.GetMethod("EditBegin").Invoke(canvas, null);
                        try { foreach (var c in centers) paint.Invoke(canvas, new object[] { brush, c.x, c.z, 1f }); }
                        finally
                        {
                            var undo = new object[2];
                            type.GetMethod("EditEnd").Invoke(canvas, undo);
                            foreach (var entry in undo.OfType<IDisposable>()) entry.Dispose();
                        }
                        var owner = TypeOf(Blueprints + "BlueprintExtensions").GetMethod("FindOwner").Invoke(null, new[] { canvas });
                        Set(owner, "IsModified", true);
                    }
                },
                Verify = reopened => {
                    object actual = PaintCanvas(reopened, kind, false);
                    using (var brush = CanvasBrush(actual, kind))
                        foreach (var c in targets.Where(t => t.Value == op).Select(t => (x: t.Key.Item2, z: t.Key.Item3)))
                        {
                            var v = CanvasValue(actual, kind, brush, c.x, c.z);
                            bool match = v != null && (kind == "colour" ? ColourNear((string)v, op.Text) :
                                kind == "grass" ? SameMaterial((string)v, grassId) && Convert.ToInt32(Get(brush, "Height")) == op.Height &&
                                    Get(brush, "State").ToString() == op.State : Math.Abs(Convert.ToSingle(v) - op.Number) <= 0.01f);
                            if (!match) throw new IOException($"Canvas {kind} readback failed at {c}: got {v}, expected {grassId ?? op.Text ?? op.Number.ToString()}." +
                                (kind == "grass" ? $" Height {Get(brush, "Height")}/{op.Height}, state {Get(brush, "State")}/{op.State}." : ""));
                        }
                }
            };
        }

        private static bool ColourNear(string actual, string expected) =>
            new[] { 1, 3, 5 }.All(i => Math.Abs(Convert.ToInt32(actual.Substring(i, 2), 16) -
                Convert.ToInt32(expected.Substring(i, 2), 16)) <= 1);
    }
}
