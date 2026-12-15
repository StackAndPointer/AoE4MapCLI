using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows.Media.Media3D;

namespace AoE4MapCLI.BridgeHost
{
    internal sealed class ScreenshotOptions
    {
        public int Width { get; private set; } = 1280;
        public int Height { get; private set; } = 720;
        public Point3D? Eye { get; private set; }
        public Point3D? Target { get; private set; }
        public string Overlay { get; private set; }
        public string[] Guides { get; private set; } = Array.Empty<string>();
        internal static readonly Dictionary<string, string> GuideFlags = new Dictionary<string, string> {
            ["playable"] = "RenderTerrainPlayableArea", ["chunks"] = "RenderTerrainChunks",
            ["construction"] = "RenderConstructionGrid", ["markers"] = "RenderScarMarkers",
            ["markerNames"] = "RenderScarMarkerNames", ["proximity"] = "RenderScarMarkerProximity",
            ["paths"] = "RenderWaypointPaths", ["pathNames"] = "RenderWaypointPathNames",
            ["waterFlow"] = "RenderWaterFlowMarkers", ["flood"] = "RenderWaterFloodMarkers"
        };

        public static ScreenshotOptions Parse(string[] args, bool screenshot)
        {
            var result = new ScreenshotOptions();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 1; i < args.Length; i++)
            {
                string[] option = args[i].Split(new[] { '=' }, 2);
                string name = option[0].ToLowerInvariant();
                if (name != "--width" && name != "--height" && name != "--eye" && name != "--target" &&
                    name != "--overlay" && name != "--guides") continue;
                if (!screenshot) throw new ArgumentException(name + " requires screenshot.");
                if (!seen.Add(name)) throw new ArgumentException("Duplicate option: " + name);
                if (option.Length == 1 && (i + 1 == args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal)))
                    throw new ArgumentException("Missing value for " + name);
                string value = option.Length == 2 ? option[1] : args[++i];
                switch (name)
                {
                    case "--width": result.Width = ParsePixels(name, value); break;
                    case "--height": result.Height = ParsePixels(name, value); break;
                    case "--eye": result.Eye = ParsePoint(name, value); break;
                    case "--target": result.Target = ParsePoint(name, value); break;
                    case "--overlay":
                        var overlays = new[] { "None", "Grid", "GridLines", "Impass", "MaterialMap", "InteractivityMap", "MetadataMap", "AudioRegion" };
                        result.Overlay = Array.Find(overlays, item => item.Equals(value, StringComparison.OrdinalIgnoreCase))
                            ?? throw new ArgumentException("Expected --overlay " + String.Join("|", overlays));
                        break;
                    case "--guides":
                        result.Guides = value.Split(',');
                        foreach (string flag in result.Guides)
                            if (!GuideFlags.ContainsKey(flag)) throw new ArgumentException("Expected comma-separated --guides: " + String.Join(",", GuideFlags.Keys));
                        break;
                }
            }
            if (result.Eye.HasValue != result.Target.HasValue)
                throw new ArgumentException("Specify --eye and --target together.");
            if (result.Eye.HasValue)
            {
                Vector3D delta = result.Target.Value - result.Eye.Value;
                if (delta.Length < 0.01 || delta.Length > 100000 || Math.Sqrt(delta.X * delta.X + delta.Z * delta.Z) < 0.01)
                    throw new ArgumentException("Specify distinct camera points with a horizontal separation and a distance below 100,000 world units.");
            }
            return result;
        }

        private static int ParsePixels(string option, string value)
        {
            if (!Int32.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int pixels) || pixels < 64 || pixels > 3840)
                throw new ArgumentException(option + " requires an integer from 64 through 3840.");
            return pixels;
        }

        private static Point3D ParsePoint(string option, string value)
        {
            string[] pieces = value.Split(',');
            if (pieces.Length != 3) throw new ArgumentException(option + " requires X,Y,Z in world units.");
            float[] coordinates = new float[3];
            for (int i = 0; i < coordinates.Length; i++)
            {
                if (!Single.TryParse(pieces[i], NumberStyles.Float, CultureInfo.InvariantCulture, out coordinates[i]) ||
                    !(Math.Abs(coordinates[i]) <= 100000f))
                    throw new ArgumentException(option + " requires finite X,Y,Z coordinates within ±100,000 world units.");
            }
            return new Point3D(coordinates[0], coordinates[1], coordinates[2]);
        }
    }
}
