using System;
using System.ComponentModel.Composition.Hosting;
using System.IO;
using System.Linq;
using System.Reflection;

namespace AoE4MapCLI.BridgeHost
{
    // One editor lifetime per CLI process. Offline validators never construct a host.
    internal sealed class EditorHost
    {
        private const BindingFlags PublicStatic = BindingFlags.Public | BindingFlags.Static;
        private readonly string directory;
        private readonly Action<string> stage;
        private readonly Action<string> log;
        private Type bridgeType;
        private object instance;
        private bool initialized;

        internal EditorHost(string directory, Action<string> stage, Action<string> log)
        {
            this.directory = directory;
            this.stage = stage;
            this.log = log;
        }

        internal Assembly Bridge { get; private set; }
        internal Type Factory { get; private set; }

        private Assembly Load(string file) => Assembly.LoadFrom(Path.Combine(directory, file));

        private Assembly Resolve(object sender, ResolveEventArgs args)
        {
            string file = new AssemblyName(args.Name).Name + ".dll";
            if (!File.Exists(Path.Combine(directory, file))) return null;
            log("resolve " + file);
            return Load(file);
        }

        internal void Start(bool render, bool probe, NewMapOptions creation)
        {
            AppDomain.CurrentDomain.AssemblyResolve += Resolve;
            Directory.SetCurrentDirectory(directory);
            stage("load-assemblies");
            Assembly editor = Load("EssenceEditor.exe");
            Assembly core = Load("Essence.Editor.Core.dll");
            Bridge = Load("Essence.Editor.Bridge.dll");
            bridgeType = Bridge.GetType("Essence.Editor.Bridge.Bridge", true);
            stage("Bridge.Configure");
            bridgeType.GetMethod("Configure", PublicStatic).Invoke(null, null);
            stage("construct-App");
            Type appType = core.GetType("Essence.Editor.Core.App", true);
            object app = Activator.CreateInstance(appType, new object[] { null });
            stage("GlobalFactory.Compose");
            Compose(core, editor, app);
            stage("Bridge.Initialize");
            bridgeType.GetMethod("Initialize", PublicStatic).Invoke(null, new object[] { !render });
            initialized = true;
            stage("Bridge.LoadAll");
            instance = bridgeType.GetProperty("Instance", PublicStatic).GetValue(null);
            var args = new object[] { String.Empty };
            if (!(bool)bridgeType.GetMethod("LoadAll", BindingFlags.Public | BindingFlags.Instance).Invoke(instance, args))
                throw new InvalidOperationException("LoadAll failed at " + args[0]);
            log("Bridge.LoadAll complete");
            if (probe) return;

            stage("IDevelopmentEnvironment.Initialize");
            var environment = appType.GetProperty("DevelopmentEnvironment",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).GetValue(app);
            var environmentType = core.GetType("Essence.Editor.Core.IDevelopmentEnvironment", true);
            if (!(bool)environmentType.GetMethod("Initialize").Invoke(environment, null))
                throw new InvalidOperationException("Official development environment initialization failed.");
            if (creation != null) ValidateConfiguredTerrainSize(environmentType, environment, creation);
        }

        private void ValidateConfiguredTerrainSize(Type environmentType, object environment, NewMapOptions creation)
        {
            var option = environmentType.GetMethod("TryGetOption", new[] { typeof(string), typeof(string), typeof(string).MakeByRefType() });
            if (option == null) throw new MissingMethodException("IDevelopmentEnvironment.TryGetOption");
            uint ReadLimit(string key, uint fallback)
            {
                var args = new object[] { "ScenarioEditor", key, null };
                return (bool)option.Invoke(environment, args) && UInt32.TryParse((string)args[2],
                    System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out uint limit)
                    ? limit : fallback;
            }
            uint maxSize = ReadLimit("MaximumTerrainSize", 1024);
            uint maxTerrainArea = ReadLimit("MaximumTerrainArea", 0);
            var playableArgs = new object[] { "ScenarioEditor", "MaximumPlayableArea", null };
            float maxPlayableArea = (bool)option.Invoke(environment, playableArgs) && Single.TryParse((string)playableArgs[2],
                System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float area) ? area : 0;
            log($"Editor limits: terrain side={maxSize}; terrain area={maxTerrainArea}; playable area={maxPlayableArea} (0 area is unlimited)");
            int playableWidth = creation.PlayableWidth, playableHeight = creation.PlayableHeight;
            ushort terrainWidth = creation.Width, terrainHeight = creation.Height;
            if (terrainWidth > maxSize || terrainHeight > maxSize || (maxTerrainArea > 0 && (uint)terrainWidth * terrainHeight > maxTerrainArea) ||
                (maxPlayableArea > 0 && playableWidth * playableHeight > maxPlayableArea))
                throw new ArgumentException($"Requested terrain {terrainWidth}x{terrainHeight} / playable {playableWidth}x{playableHeight} exceeds the installed ScenarioEditor dimensions or area limits.");
        }

        private void Compose(Assembly core, Assembly editor, object app)
        {
            Factory = core.GetType("Essence.Editor.Core.GlobalFactory", true);
            var catalog = (AggregateCatalog)Factory.GetMethod("CreateDefaultCatalog", PublicStatic).Invoke(null, null);
            foreach (var existing in catalog.Catalogs.OfType<AssemblyCatalog>().ToArray())
                if (existing.Assembly == editor) catalog.Catalogs.Remove(existing);
            // Keep the editor's other exports but isolate the CLI's settings and log files.
            var config = HostConfiguration.Bind(core.GetType("Essence.Editor.Core.IConfiguration", true));
            catalog.Catalogs.Add(new TypeCatalog(editor.GetTypes()
                .Where(type => type.FullName != "Essence.Editor.Configuration").Concat(new[] { config })));
            foreach (string file in new[] { "Essence.Editor.Attributes.dll", "Essence.Editor.Localization.dll", "Essence.Editor.Modding.dll" })
            {
                log("catalog " + file);
                catalog.Catalogs.Add(new AssemblyCatalog(Load(file)));
            }
            var compose = Factory.GetMethods(PublicStatic).Single(m => m.Name == "Compose" && m.GetParameters().Length == 4);
            object flags = Enum.Parse(core.GetType("Essence.Editor.Core.ConfigurationFlags", true), "RTM");
            compose.Invoke(null, new[] { catalog, flags, null, app });
        }

        internal void CaptureNativeLog(string path)
        {
            if (!initialized || instance == null || path == null) return;
            string messages = (string)bridgeType.GetMethod("GetConsoleMessages").Invoke(instance, null);
            if (!String.IsNullOrWhiteSpace(messages)) File.WriteAllText(Path.ChangeExtension(path, ".native.log"), messages);
        }

        internal void Shutdown()
        {
            try
            {
                if (!initialized) return;
                initialized = false;
                try { if (instance != null) bridgeType.GetMethod("Unload").Invoke(instance, null); }
                finally { bridgeType.GetMethod("Shutdown", PublicStatic).Invoke(null, null); }
            }
            finally { AppDomain.CurrentDomain.AssemblyResolve -= Resolve; }
        }
    }
}
