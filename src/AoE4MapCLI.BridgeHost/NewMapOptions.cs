using System;
using System.Globalization;

namespace AoE4MapCLI.BridgeHost
{
    internal sealed class NewMapOptions
    {
        internal ushort Width, Height;
        internal int PlayableWidth, PlayableHeight;
        internal float Elevation;
        internal uint Starts;
        internal string Template;

        internal static NewMapOptions Parse(string[] args, string command, ushort width, ushort height, bool withStarts)
        {
            var result = new NewMapOptions { Width = width, Height = height, PlayableWidth = width - 32,
                PlayableHeight = height - 32, Starts = withStarts ? 2u : 0u };
            var seen = new System.Collections.Generic.HashSet<string>();
            for (int i = 1; i < args.Length; i++)
            {
                var parts = args[i].Split(new[] { '=' }, 2);
                var key = parts[0].ToLowerInvariant();
                if (key != "--starts" && key != "--playable-size" && key != "--default-height" && key != "--template") continue;
                if (command != "new-fixture" || !seen.Add(key)) throw new ArgumentException("Expected one " + key + " on new-fixture.");
                var text = parts.Length == 2 ? parts[1] : ++i < args.Length ? args[i] : null;
                if (String.IsNullOrWhiteSpace(text) || text.StartsWith("--")) throw new ArgumentException("Missing value for " + key);
                switch (key)
                {
                    case "--starts":
                        if (withStarts || !UInt32.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out result.Starts) || result.Starts > 16)
                            throw new ArgumentException("Use --starts 0..16 or --with-starts, not both.");
                        break;
                    case "--default-height":
                        if (!Single.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out result.Elevation) ||
                            !(result.Elevation >= 0 && result.Elevation <= 200))
                            throw new ArgumentException("--default-height expects 0..200.");
                        break;
                    case "--template": result.Template = text; break;
                    case "--playable-size":
                        var sides = text.Split('x', 'X');
                        bool Side(string s, int max, out int n) => Int32.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out n)
                            && n >= 64 && n <= max && n % 32 == 0;
                        if (sides.Length > 2 || !Side(sides[0], width, out result.PlayableWidth) ||
                            !Side(sides[sides.Length - 1], height, out result.PlayableHeight))
                            throw new ArgumentException("Use --playable-size SIZE or WIDTHxHEIGHT, multiples of 32 from 64 up to the terrain dimensions.");
                        break;
                }
            }
            return result;
        }
    }
}
