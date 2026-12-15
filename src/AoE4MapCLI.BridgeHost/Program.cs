using System;
using System.IO;
using System.Reflection;
using System.Text;

namespace AoE4MapCLI.BridgeHost
{
    internal static class Program
    {
        private static string logPath;
        private static string stage;
        [STAThread]
        private static int Main(string[] args)
        {
            if (Array.IndexOf(args, "--help") >= 0) { PrintUsage(); return 0; }
            if (args.Length == 1 && args[0] == "--version")
            {
                Console.WriteLine(typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>().InformationalVersion);
                return 0;
            }
            EditorHost host = null;
            try
            {
                if (Array.Exists(args, arg => arg.Equals("--aoe4-dir", StringComparison.OrdinalIgnoreCase) || arg.StartsWith("--aoe4-dir=", StringComparison.OrdinalIgnoreCase)))
                    throw new ArgumentException("Deploy and run the CLI in the Age of Empires IV installation directory; --aoe4-dir has been removed.");
                string command = args.Length > 0 && !args[0].StartsWith("--", StringComparison.Ordinal) ? args[0] : "probe";
                string input = GetOption(args, "--map");
                string output = GetOption(args, "--out");
                if (input != null) input = Path.GetFullPath(input);
                if (output != null) output = Path.GetFullPath(output);
                bool withStarts = Array.IndexOf(args, "--with-starts") >= 0;
                if (withStarts && command != "new-fixture") throw new ArgumentException("--with-starts requires new-fixture.");
                ushort terrainWidth = 128, terrainHeight = 128;
                string sizeOption = GetOption(args, "--terrain-size");
                if (sizeOption != null || Array.Exists(args, arg => arg.Equals("--terrain-size", StringComparison.OrdinalIgnoreCase)))
                {
                    var dimensions = (sizeOption ?? "").Split('x', 'X');
                    if (command != "new-fixture" || dimensions.Length > 2 || !TryTerrainSide(dimensions[0], out terrainWidth) ||
                        (dimensions.Length == 2 && !TryTerrainSide(dimensions[1], out terrainHeight)))
                        throw new ArgumentException("--terrain-size requires new-fixture and SIZE or WIDTHxHEIGHT; each side must be a multiple of 16 from 128 to 1024.");
                    if (dimensions.Length == 1) terrainHeight = terrainWidth;
                }
                var creation = NewMapOptions.Parse(args, command, terrainWidth, terrainHeight, withStarts);
                string scenarioType = GetOption(args, "--scenario-type");
                if (scenarioType != null || Array.Exists(args, arg => arg.Equals("--scenario-type", StringComparison.OrdinalIgnoreCase)))
                {
                    if (command != "new-fixture" || !TryScenarioType(scenarioType, out scenarioType))
                        throw new ArgumentException("--scenario-type requires new-fixture and Campaign, SingleplayerMod, or Multiplayer.");
                }
                bool screenshot = command == "screenshot";
                bool record = command == "record";
                var recording = CameraRecording.Parse(args, command, output);
                if (command == "camera-path-validate")
                {
                    Console.WriteLine(new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(new { ok = true,
                        fps = recording.Fps, frames = recording.Frames, duration = (double)recording.Frames / recording.Fps,
                        requestedDuration = recording.Duration, keyframeTimes = recording.KeyframeTimes }));
                    return 0;
                }
                bool canvasExport = command == "export-canvases";
                if (canvasExport)
                {
                    if (output == null) throw new ArgumentException("export-canvases requires --out NEW_DIRECTORY.");
                    output = output.TrimEnd(Path.DirectorySeparatorChar);
                }
                bool previewExport = screenshot || record || command == "export-minimap" || canvasExport;
                string imageExtension = screenshot ? ".png" : ".tga";
                if (previewExport && !canvasExport && !record && (output == null || !String.Equals(Path.GetExtension(output), imageExtension, StringComparison.OrdinalIgnoreCase)))
                    throw new ArgumentException(command + " requires --out NEW_DIRECTORY/FILE" + imageExtension + ".");
                var screenshotOptions = record ? null : ScreenshotOptions.Parse(args, screenshot);
                bool apply = command == "apply";
                bool listEntities = command == "list-entities" || command == "inspect-entities";
                string query = GetOption(args, "--query");
                if (listEntities && (String.IsNullOrWhiteSpace(query) || query.Length > 128))
                    throw new ArgumentException(command + " requires --query (1..128 characters).");
                bool dryRun = Array.IndexOf(args, "--dry-run") >= 0;
                if (dryRun && (!apply || output != null)) throw new ArgumentException("--dry-run requires apply without --out.");
                EditPlan plan = apply || command == "plan-validate" ? EditPlan.Load(GetOption(args, "--plan")) : null;
                if (command == "plan-validate")
                {
                    Console.WriteLine(new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(new { ok = true, schemaVersion = 1, operations = plan.Operations.Count }));
                    return 0;
                }
                bool passQuery = command == "list-pass-types" || command == "inspect-impass" || command == "inspect-impass-path" || command == "inspect-route-connectivity";
                bool splineQuery = command == "list-spline-components" || command == "list-strip-materials" || command == "inspect-road-splines" || command == "inspect-wall-splines";
                bool footprintQuery = command == "inspect-building-footprints";
                if (command == "list-strip-materials" && (String.IsNullOrWhiteSpace(query) || query.Length > 128))
                    throw new ArgumentException("list-strip-materials requires --query (1..128 characters).");
                bool tileQuery = command == "list-land-tiles" || command == "inspect-land-tile" || ScenarioCommands.IsEditorQuery(command);
                if (command == "list-land-tiles" && (String.IsNullOrWhiteSpace(query) || query.Length > 128))
                    throw new ArgumentException("list-land-tiles requires --query (1..128 characters).");
                string at = GetOption(args, "--at");
                bool flowQuery = command == "inspect-water-flow";
                if (flowQuery && String.IsNullOrWhiteSpace(at)) throw new ArgumentException("inspect-water-flow requires --at X,Z.");
                bool terrainArea = command == "inspect-terrain-area";
                string stepOption = GetOption(args, "--step");
                float terrainStep = 1f;
                if (stepOption != null && (!terrainArea || !Single.TryParse(stepOption,
                        System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out terrainStep) ||
                    !(terrainStep >= 0.25f && terrainStep <= 64f)))
                    throw new ArgumentException("--step requires inspect-terrain-area and a value from 0.25 to 64.");
                if (terrainArea && String.IsNullOrWhiteSpace(at))
                    throw new ArgumentException("inspect-terrain-area requires --at=xMin,zMin;xMax,zMax.");
                if (command == "inspect-land-tile" && at == null)
                    throw new ArgumentException("inspect-land-tile requires --at X,Z.");
                if ((command == "inspect-impass" || command == "inspect-impass-path") && String.IsNullOrWhiteSpace(query))
                    throw new ArgumentException(command + " requires --query PASS_TYPE.");
                if (command == "inspect-route-connectivity" && (String.IsNullOrWhiteSpace(query) || String.IsNullOrWhiteSpace(at)))
                    throw new ArgumentException("inspect-route-connectivity requires --query PASS_TYPE --at=startX,startZ;endX,endZ;minX,minZ;maxX,maxZ.");
                if (command == "inspect-impass" && at == null)
                    throw new ArgumentException("inspect-impass requires --query PASS_TYPE --at X,Z.");
                if (command != "probe" && command != "inspect" && command != "new-fixture" && command != "roundtrip" && !apply && !listEntities && !passQuery && !tileQuery && !splineQuery && !footprintQuery && !flowQuery && !terrainArea && !previewExport && command != "sample-heights" && command != "sample-water-heights")
                    throw new ArgumentException("Unknown command: " + command);
                if ((command == "inspect" || command == "roundtrip" || apply || listEntities || passQuery || tileQuery || splineQuery || footprintQuery || flowQuery || terrainArea || previewExport || command == "sample-heights" || command == "sample-water-heights") && (input == null || !File.Exists(input)))
                    throw new ArgumentException("Supply an existing map with --map.");
                if ((command == "new-fixture" || command == "roundtrip" || (apply && !dryRun)) && output == null)
                    throw new ArgumentException("Supply an output file with --out.");
                string gameDirectory = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory);
                foreach (string file in new[] { "EssenceEditor.exe", "Essence.Editor.Core.dll", "Essence.Editor.Bridge.dll" })
                    if (!File.Exists(Path.Combine(gameDirectory, file)))
                        throw new FileNotFoundException("Deploy the CLI to the Age of Empires IV installation directory. Missing: " + file, Path.Combine(gameDirectory, file));
                if (command == "roundtrip" || previewExport || (apply && !dryRun))
                {
                    string source = Path.GetDirectoryName(input);
                    string sourcePrefix = source.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                    if (gameDirectory.StartsWith(sourcePrefix, StringComparison.OrdinalIgnoreCase))
                        throw new ArgumentException("Use a dedicated map bundle; its directory must not contain the game installation.");
                    if (String.Equals(source, Path.GetPathRoot(source), StringComparison.OrdinalIgnoreCase))
                        throw new ArgumentException("Use a dedicated map directory, not a drive root.");
                    if (output.StartsWith(source.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                        throw new ArgumentException("Output must be outside the input bundle.");
                    RequireOrdinaryAncestors(source);
                }
                if (command == "roundtrip" || command == "new-fixture" || previewExport || (apply && !dryRun))
                {
                    string destination = canvasExport ? output : Path.GetDirectoryName(output);
                    if (Directory.Exists(destination) || File.Exists(destination))
                        throw new IOException("Output must be in a new directory: " + destination);
                    RequireOrdinaryAncestors(Path.GetDirectoryName(destination));
                }
                InitializeTrace();
                host = new EditorHost(gameDirectory, name => { stage = name; Log(name); }, Log);
                host.Start(previewExport && !canvasExport, command == "probe", command == "new-fixture" ? creation : null);
                stage = command;
                object result = command == "probe"
                    ? (object)new { ok = true, stage = "bridge-loaded", bridgeVersion = host.Bridge.GetName().Version.ToString() }
                    : new ScenarioCommands(host.Bridge, host.Factory, Log, name => { stage = name; Log("stage=" + name); })
                        .Run(command, input, output, plan, dryRun, creation, query, at, terrainStep, scenarioType, screenshotOptions, recording);
                stage = "shutdown";
                host.Shutdown();
                host = null;
                Console.WriteLine(new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(result));
                return 0;
            }
            catch (TargetInvocationException ex) { WriteFailure(stage ?? "invoke", ex.InnerException ?? ex); return 1; }
            catch (Exception ex) { WriteFailure(stage ?? "startup", ex); return 1; }
            finally
            {
                try { host?.CaptureNativeLog(logPath); }
                catch (Exception ex) { WriteFailure("native-log", ex); }
                try { host?.Shutdown(); }
                catch (Exception ex) { WriteFailure("shutdown", ex); }
            }
        }
        private static void RequireOrdinaryAncestors(string path)
        {
            if (path == null || !Directory.Exists(path)) throw new DirectoryNotFoundException("Parent directory must exist: " + path);
            for (var parent = new DirectoryInfo(path); parent != null; parent = parent.Parent)
                if ((parent.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Map bundle paths must not traverse reparse points: " + parent.FullName);
        }

        private static void InitializeTrace()
        {
            try
            {
                string directory = Path.Combine(Path.GetTempPath(), "AoE4MapCLI");
                Directory.CreateDirectory(directory);
                string path = Path.Combine(directory, "BridgeHost-" + Guid.NewGuid().ToString("N") + ".trace.log");
                File.WriteAllText(path, "BridgeHost start " + DateTime.UtcNow.ToString("O") + Environment.NewLine);
                logPath = path;
                Console.Error.WriteLine("trace=" + path);
            }
            catch (IOException) { Console.Error.WriteLine("File trace unavailable; using stderr."); }
            catch (UnauthorizedAccessException) { Console.Error.WriteLine("File trace unavailable; using stderr."); }
        }

        private static void AppendTrace(string text)
        {
            if (logPath == null) return;
            try { File.AppendAllText(logPath, text); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static void Log(string s) { AppendTrace(DateTime.UtcNow.ToString("O") + " " + s + Environment.NewLine); Console.Error.WriteLine(s); }
        private static void WriteFailure(string s, Exception ex) { var b = new StringBuilder(); b.AppendLine("FAILED stage=" + s); b.AppendLine("type=" + ex.GetType().FullName); try { b.AppendLine("message=" + ex.Message); } catch { } try { b.AppendLine("hresult=0x" + ex.HResult.ToString("X8")); } catch { } try { b.AppendLine("stack=" + ex.StackTrace); } catch { } AppendTrace(b.ToString()); Console.Error.WriteLine(b.ToString()); }
        private static string GetOption(string[] a, string n) { for (int i = 0; i < a.Length; i++) { if (String.Equals(a[i], n, StringComparison.OrdinalIgnoreCase) && i + 1 < a.Length) return a[i + 1]; if (a[i].StartsWith(n + "=", StringComparison.OrdinalIgnoreCase)) return a[i].Substring(n.Length + 1).Trim('\"'); } return null; }
        private static bool TryScenarioType(string value, out string type)
        {
            type = Array.Find(new[] { "Campaign", "SingleplayerMod", "Multiplayer" },
                name => String.Equals(name, value, StringComparison.OrdinalIgnoreCase));
            return type != null;
        }

        private static bool TryTerrainSide(string value, out ushort side) =>
            UInt16.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out side) &&
            side >= 128 && side <= 1024 && side % 16 == 0;

        private static void PrintUsage()
        {
            Console.WriteLine("AoE4MapCLI.BridgeHost <command> [--map <file>] [--plan <json>] [--out <new-directory/file> | --dry-run]");
            Console.WriteLine("  --help --version");
            Console.WriteLine("  probe inspect new-fixture roundtrip plan-validate apply");
            Console.WriteLine("  list-entities inspect-entities inspect-building-footprints sample-heights sample-water-heights inspect-terrain-area");
            Console.WriteLine("  list-pass-types inspect-impass inspect-impass-path inspect-route-connectivity list-land-tiles inspect-land-tile");
            Console.WriteLine("  list-spline-components list-strip-materials inspect-road-splines inspect-wall-splines inspect-water-flow");
            Console.WriteLine("  " + String.Join(" ", ScenarioCommands.EditorQueries));
            Console.WriteLine("  export-minimap screenshot record camera-path-validate");
            Console.WriteLine("  export-canvases --map FILE --out NEW_DIRECTORY [--query land,water,snow,colour,interactivity,flow,foam]");
            Console.WriteLine("New map: [--with-starts | --starts N] [--terrain-size SIZE|WIDTHxHEIGHT] [--playable-size SIZE|WIDTHxHEIGHT]");
            Console.WriteLine("  [--template NAME] [--default-height 0..200] [--scenario-type Campaign|SingleplayerMod|Multiplayer]");
            Console.WriteLine("Query: [--query TEXT] [--at X,Z[;X,Z...]] [--step DISTANCE]  list-assets: --query KIND[:filter]");
            Console.WriteLine("Viewport: [--width PIXELS] [--height PIXELS] [--eye X,Y,Z --target X,Y,Z]");
            Console.WriteLine("Screenshot: [--overlay NAME] [--guides " + String.Join(",", ScreenshotOptions.GuideFlags.Keys) + "]");
            Console.WriteLine("Recording: [--duration SECONDS | --camera-path JSON] [--fps 1..60] [--ffmpeg EXE]");
        }
    }
}
