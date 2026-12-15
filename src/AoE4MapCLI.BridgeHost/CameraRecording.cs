using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows.Media.Media3D;

namespace AoE4MapCLI.BridgeHost
{
    internal sealed class CameraRecording
    {
        internal int Width = 1280, Height = 720, Fps = 30;
        internal double Duration, MotionSeconds;
        internal string Encoder;
        private Point3D[] eyes, targets;
        private Segment[] segments;
        private CameraFormula.Expression[] eyeFormula, targetFormula;
        private string pathMode;
        internal int Frames => (int)Math.Ceiling(Duration * Fps - 1e-9);
        internal string Mode => pathMode ?? (eyes != null ? "fixed" : "overview");

        private sealed class Segment
        {
            internal double time, duration, distance, speed, acceleration;
            internal string transition;
        }

        internal static CameraRecording Parse(string[] args, string command, string output)
        {
            var flags = new[] { "--camera-path", "--fps", "--duration", "--ffmpeg" };
            bool recording = command == "record", validate = command == "camera-path-validate";
            if (!recording && !validate)
            {
                if (args.Skip(1).Any(x => flags.Contains(x.Split('=')[0], StringComparer.OrdinalIgnoreCase)))
                    throw new ArgumentException("Recording options require record or camera-path-validate.");
                return null;
            }
            var allowed = validate ? new[] { "--camera-path", "--fps" }
                : flags.Concat(new[] { "--map", "--out", "--width", "--height", "--eye", "--target" }).ToArray();
            var options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 1; i < args.Length; i++)
            {
                var pair = args[i].Split(new[] { '=' }, 2);
                if (!allowed.Contains(pair[0], StringComparer.OrdinalIgnoreCase) || options.ContainsKey(pair[0]))
                    throw new ArgumentException("Unexpected or duplicate option: " + pair[0]);
                string value = pair.Length == 2 ? pair[1] : i + 1 < args.Length ? args[++i] : null;
                if (String.IsNullOrWhiteSpace(value) || value.StartsWith("--", StringComparison.Ordinal))
                    throw new ArgumentException("Missing value for " + pair[0]);
                options.Add(pair[0], value);
            }
            string Option(string name) => options.TryGetValue(name, out var value) ? value : null;
            int Integer(string name, int fallback, int min, int max) => Option(name) == null ? fallback :
                Int32.TryParse(Option(name), NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n >= min && n <= max ? n :
                throw new ArgumentException($"{name} requires an integer in {min}..{max}.");
            var result = new CameraRecording { Width = Integer("--width", 1280, 64, 3840), Height = Integer("--height", 720, 64, 3840),
                Fps = Integer("--fps", 30, 1, 60) };
            if ((result.Width & 1) != 0 || (result.Height & 1) != 0)
                throw new ArgumentException("H.264 yuv420p requires even width and height.");
            if (Option("--camera-path") is string path)
            {
                if (Option("--duration") != null || Option("--eye") != null || Option("--target") != null)
                    throw new ArgumentException("--camera-path provides its own duration and poses; omit --duration, --eye and --target.");
                result.Load(path);
            }
            else
            {
                if (validate) throw new ArgumentException("Supply --camera-path FILE.json.");
                if (!Double.TryParse(Option("--duration"), NumberStyles.Float, CultureInfo.InvariantCulture, out result.Duration))
                    throw new ArgumentException("Supply --duration SECONDS for a fixed view, or --camera-path FILE.json.");
                var view = ScreenshotOptions.Parse(args, true);
                if (view.Eye.HasValue)
                {
                    ValidateView(view.Eye.Value, view.Target.Value);
                    result.eyes = new[] { view.Eye.Value };
                    result.targets = new[] { view.Target.Value };
                }
            }
            if (!(result.Duration > 0 && result.Duration <= 600) || result.Frames < 2 || result.Frames > 21600)
                throw new ArgumentException("Recording must be at most 600 seconds and contain 2..21600 frames at the requested FPS.");
            if (result.pathMode != null)
                for (int i = 0; i < result.Frames; i++)
                {
                    try
                    {
                        var pose = result.At(i);
                        ValidateView(pose.eye, pose.target);
                    }
                    catch (ArgumentException error) { throw new ArgumentException($"Invalid camera at frame {i}: {error.Message}", error); }
                }
            if (recording)
            {
                if (output == null || !String.Equals(Path.GetExtension(output), ".mp4", StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException("record requires --out NEW_DIRECTORY/FILE.mp4.");
                result.Encoder = FindEncoder(Option("--ffmpeg"));
            }
            return result;
        }

        private void Load(string path)
        {
            var file = new FileInfo(Path.GetFullPath(path));
            if (file.Length > 256 * 1024) throw new ArgumentException("Camera path exceeds 256 KiB.");
            var parser = new JavaScriptSerializer { MaxJsonLength = 256 * 1024, RecursionLimit = 12 };
            var root = RequireObject(parser.DeserializeObject(File.ReadAllText(file.FullName)), "camera path", "schemaVersion", "mode", "keyframes", "holdSeconds", "duration", "eye", "target");
            Number(root, "schemaVersion", 1, 1);
            if (!root.TryGetValue("mode", out var rawMode) || !(rawMode is string mode) || (mode != "timed" && mode != "kinematic" && mode != "cinematic" && mode != "function"))
                throw new ArgumentException("Camera path mode must be timed, kinematic, cinematic, or function.");
            pathMode = mode;
            double hold = root.ContainsKey("holdSeconds") ? Number(root, "holdSeconds", 0, 600) : 0;
            if (mode == "function")
            {
                if (root.ContainsKey("keyframes")) throw new ArgumentException("Function paths do not take keyframes.");
                MotionSeconds = Number(root, "duration", 0.000001, 600);
                Duration = MotionSeconds + hold;
                eyeFormula = Formulas(root, "eye");
                targetFormula = Formulas(root, "target");
                var end = FunctionPose(MotionSeconds);
                ValidateView(end.eye, end.target);
                return;
            }
            if (root.ContainsKey("duration") || root.ContainsKey("eye") || root.ContainsKey("target"))
                throw new ArgumentException("Top-level duration, eye and target require function mode.");
            if (!root.TryGetValue("keyframes", out var raw) || !(raw is object[] frames) || frames.Length < 2 || frames.Length > 128)
                throw new ArgumentException("Camera path requires 2..128 keyframes.");
            eyes = new Point3D[frames.Length];
            targets = new Point3D[frames.Length];
            segments = new Segment[frames.Length - 1];
            bool cinematic = mode == "cinematic";
            bool timed = mode != "kinematic";
            double previousTime = 0;
            for (int i = 0; i < frames.Length; i++)
            {
                var frame = RequireObject(frames[i], "keyframe " + i, timed ? (cinematic && i > 0 ? new[] { "eye", "target", "time", "transition" } : new[] { "eye", "target", "time" }) :
                    i == 0 ? new[] { "eye", "target" } : new[] { "eye", "target", "speed", "acceleration" });
                eyes[i] = Point(frame, "eye");
                targets[i] = Point(frame, "target");
                ValidateView(eyes[i], targets[i]);
                double time = timed ? Number(frame, "time", 0, 600) : 0;
                if (i == 0)
                {
                    if (time != 0) throw new ArgumentException("First timed keyframe must have time 0.");
                    continue;
                }
                string transition = cinematic ? "smooth" : "linear";
                if (frame.TryGetValue("transition", out var rawTransition))
                {
                    transition = rawTransition as string;
                    if (transition != "smooth" && transition != "ease-in-out" && transition != "linear" && transition != "cut")
                        throw new ArgumentException("transition must be smooth, ease-in-out, linear, or cut.");
                }
                Vector3D start = targets[i - 1] - eyes[i - 1], delta = targets[i] - eyes[i] - start;
                double squared = delta.X * delta.X + delta.Z * delta.Z;
                double closest = squared == 0 ? 0 : Math.Max(0, Math.Min(1, -(start.X * delta.X + start.Z * delta.Z) / squared));
                var closestDirection = start + closest * delta;
                if (transition != "cut" && transition != "smooth" && closestDirection.X * closestDirection.X + closestDirection.Z * closestDirection.Z < 0.0001)
                    throw new ArgumentException($"Segment {i} crosses a vertical view. Add an intermediate keyframe to turn around the target.");
                double distance = (eyes[i] - eyes[i - 1]).Length;
                var segment = new Segment { time = previousTime, distance = distance, transition = transition };
                if (timed)
                {
                    segment.duration = time - previousTime;
                    if (!(segment.duration > 0)) throw new ArgumentException("Timed keyframes must have strictly increasing time.");
                    segment.speed = distance / segment.duration;
                    if (Double.IsInfinity(segment.speed)) throw new ArgumentException("Timed segment duration is too small.");
                }
                else
                {
                    if (distance < 0.01) throw new ArgumentException("Kinematic segments require eye movement. Use timed mode for static shots or pans.");
                    segment.speed = Number(frame, "speed", 0, 100000);
                    segment.acceleration = Number(frame, "acceleration", -100000, 100000);
                    double finalSquared = segment.speed * segment.speed + 2 * segment.acceleration * distance;
                    if (finalSquared < 0 || !(segment.speed + Math.Sqrt(finalSquared) > 0))
                        throw new ArgumentException($"Segment {i} cannot reach the next eye position with the specified speed and acceleration.");
                    segment.duration = 2 * distance / (segment.speed + Math.Sqrt(finalSquared));
                }
                segments[i - 1] = segment;
                previousTime += segment.duration;
            }
            MotionSeconds = previousTime;
            Duration = MotionSeconds + hold;
        }

        internal (Point3D eye, Point3D target) At(int frame)
        {
            double time = (double)frame / Fps;
            if (eyeFormula != null) return FunctionPose(Math.Min(time, MotionSeconds));
            if (segments == null) return (eyes[0], targets[0]);
            int index = 0;
            while (index + 1 < segments.Length && time >= segments[index + 1].time) index++;
            var segment = segments[index];
            double elapsed = time - segment.time;
            double u = elapsed >= segment.duration ? 1 : segment.distance == 0 || segment.acceleration == 0
                ? elapsed / segment.duration : (segment.speed + 0.5 * segment.acceleration * elapsed) * elapsed / segment.distance;
            u = Math.Max(0, Math.Min(1, u));
            if (segment.transition == "cut") u = u >= 1 ? 1 : 0;
            else if (segment.transition == "ease-in-out") u = u * u * (3 - 2 * u);
            else if (segment.transition == "smooth") return (Smooth(eyes, index, u), Smooth(targets, index, u));
            return (eyes[index] + (eyes[index + 1] - eyes[index]) * u, targets[index] + (targets[index + 1] - targets[index]) * u);
        }

        private (Point3D eye, Point3D target) FunctionPose(double time)
        {
            double u = time / MotionSeconds;
            Point3D Evaluate(CameraFormula.Expression[] coordinates)
            {
                double Axis(int axis)
                {
                    double x = coordinates[axis](time, u);
                    if (!(Math.Abs(x) <= 100000)) throw new ArgumentException("Camera function coordinate is not finite or exceeds ±100,000.");
                    return x;
                }
                return new Point3D(Axis(0), Axis(1), Axis(2));
            }
            return (Evaluate(eyeFormula), Evaluate(targetFormula));
        }

        private static CameraFormula.Expression[] Formulas(IDictionary<string, object> obj, string key)
        {
            if (!obj.TryGetValue(key, out var value) || !(value is object[] coords) || coords.Length != 3)
                throw new ArgumentException(key + " requires three coordinate expressions [X,Y,Z].");
            return coords.Select((coordinate, i) =>
            {
                if (coordinate is string text)
                {
                    try { return CameraFormula.Parse(text); }
                    catch (ArgumentException error) { throw new ArgumentException($"{key}[{i}]: {error.Message}", error); }
                }
                double constant = Number(new Dictionary<string, object> { [key] = coordinate }, key, -100000, 100000);
                return (CameraFormula.Expression)((t, u) => constant);
            }).ToArray();
        }

        // Monotone cubic Hermite interpolation per axis. Smooth neighbors share a time-based tangent.
        // Stop at the ends of a smooth run instead of estimating velocity across a cut or hold.
        private Point3D Smooth(Point3D[] points, int index, double u)
        {
            double h = segments[index].duration;
            double Axis(Func<Point3D, double> select)
            {
                double a = select(points[index]), b = select(points[index + 1]), velocity = (b - a) / h;
                if (velocity == 0) return a;
                double m0 = 0, m1 = 0;
                if (index > 0 && segments[index - 1].transition == "smooth")
                {
                    double p = segments[index - 1].duration;
                    m0 = Tangent((a - select(points[index - 1])) / p, velocity, p, h);
                }
                if (index + 1 < segments.Length && segments[index + 1].transition == "smooth")
                {
                    double n = segments[index + 1].duration;
                    m1 = Tangent(velocity, (select(points[index + 2]) - b) / n, h, n);
                }
                double blend = u * u * (3 - 2 * u);
                return a + (b - a) * blend + h * (m0 * u * (1 - u) * (1 - u) + m1 * u * u * (u - 1));
            }
            return new Point3D(Axis(p => p.X), Axis(p => p.Y), Axis(p => p.Z));
        }

        private static double Tangent(double left, double right, double previous, double next)
        {
            if (left == 0 || right == 0 || Math.Sign(left) != Math.Sign(right)) return 0;
            double a = 2 * next + previous, b = next + 2 * previous;
            return (a + b) / (a / left + b / right);
        }

        internal double[] KeyframeTimes => segments == null ? Array.Empty<double>() : segments.Select(x => x.time).Concat(new[] { MotionSeconds }).ToArray();

        private static void ValidateView(Point3D eye, Point3D target)
        {
            var d = target - eye;
            double horizontal = Math.Sqrt(d.X * d.X + d.Z * d.Z);
            if (!(horizontal >= 0.01 && d.Length <= 100000 && horizontal / d.Length >= 0.003))
                throw new ArgumentException("Keep eye and target distinct and the view away from Bridge's vertical camera limit.");
        }

        private static IDictionary<string, object> RequireObject(object value, string label, params string[] fields)
        {
            if (!(value is IDictionary<string, object> obj) || obj.Keys.Any(key => !fields.Contains(key)))
                throw new ArgumentException("Unexpected fields in " + label + ".");
            return obj;
        }

        private static double Number(IDictionary<string, object> obj, string key, double min, double max)
        {
            if (obj.TryGetValue(key, out var value) && (value is int || value is long || value is decimal || value is double))
            {
                double n = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                if (n >= min && n <= max) return n;
            }
            throw new ArgumentException($"{key} must be a number in {min}..{max}.");
        }

        private static Point3D Point(IDictionary<string, object> obj, string key)
        {
            if (!obj.TryGetValue(key, out var value) || !(value is object[] coords) || coords.Length != 3)
                throw new ArgumentException(key + " requires [X,Y,Z].");
            var map = new Dictionary<string, object> { ["X"] = coords[0], ["Y"] = coords[1], ["Z"] = coords[2] };
            return new Point3D(Number(map, "X", -100000, 100000), Number(map, "Y", -100000, 100000), Number(map, "Z", -100000, 100000));
        }

        private static string FindEncoder(string explicitPath)
        {
            if (explicitPath != null)
            {
                string path = Path.GetFullPath(explicitPath);
                if (File.Exists(path)) return path;
                throw new FileNotFoundException("FFmpeg executable not found.", path);
            }
            string pathVariable = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (var folder in new[] { AppDomain.CurrentDomain.BaseDirectory }.Concat(pathVariable.Split(Path.PathSeparator)))
            {
                string directory = folder.Trim().Trim('"');
                if (!(directory.StartsWith(@"\\", StringComparison.Ordinal) || (directory.Length >= 3 && directory[1] == ':' &&
                    (directory[2] == '\\' || directory[2] == '/')))) continue;
                string candidate = Path.Combine(directory, "ffmpeg.exe");
                if (File.Exists(candidate)) return candidate;
            }
            throw new FileNotFoundException("Install FFmpeg with libx264 or pass --ffmpeg PATH_TO_FFMPEG.exe.");
        }
    }
}
