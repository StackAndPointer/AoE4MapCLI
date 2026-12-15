using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

namespace AoE4MapCLI.BridgeHost
{
    internal sealed partial class ScenarioCommands
    {
        private object ExportScenarioScreenshot(string input, string output, ScreenshotOptions options)
        {
            return ExportViewport(input, output, "Screenshot", (scene, imagePath) =>
            {
                if (options.Overlay != null) SetEnum(scene, "Overlay", options.Overlay);
                foreach (string guide in options.Guides) Set(scene, ScreenshotOptions.GuideFlags[guide], true);
                return WithViewport(scene, options.Width, options.Height, (camera, renderFrame, readBack) =>
                {
                    enterStage("Screenshot.SetCamera");
                    var pose = options.Eye.HasValue
                        ? (eye: options.Eye.Value, target: options.Target.Value)
                        : FitScreenshotOverview(scene, camera);
                    if (options.Eye.HasValue) SetScreenshotCamera(camera, pose.eye, pose.target);
                    enterStage("Screenshot.RenderFrames");
                    for (int i = 0; i < 12; i++) renderFrame(0f);
                    VerifyScreenshotCamera(camera, pose.eye, pose.target);
                    enterStage("Screenshot.ReadBack");
                    var opaque = BitmapSource.Create(options.Width, options.Height, 96, 96, PixelFormats.Bgr32,
                        null, readBack(), options.Width * 4);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(opaque));
                    using (var stream = File.Create(imagePath)) encoder.Save(stream);
                    return new { width = options.Width, height = options.Height, format = "png",
                        camera = CameraSummary(camera, options.Eye.HasValue ? "explicit" : "overview") };
                });
            }, (capture, sha256) => new { ok = true, path = output, capture.width, capture.height, sha256,
                capture.format, origin = "native-scenario-viewport", capture.camera, overlay = options.Overlay, guides = options.Guides });
        }

        private TResult ExportViewport<TCapture, TResult>(string input, string output, string label,
            Func<IDisposable, string, TCapture> capture, Func<TCapture, string, TResult> summary)
        {
            string outputDirectory = Path.GetDirectoryName(output);
            string staging = Path.Combine(Path.GetDirectoryName(outputDirectory), ".aoe4-render-" + Guid.NewGuid().ToString("N"));
            string source = Path.Combine(staging, "source");
            string results = Path.Combine(staging, "results");
            string resultPath = Path.Combine(results, Path.GetFileName(output));
            try
            {
                Directory.CreateDirectory(source);
                Directory.CreateDirectory(results);
                enterStage(label + ".CopySource");
                CopyBundle(Path.GetDirectoryName(input), source);
                TCapture report;
                var application = Application.Current ?? throw new InvalidOperationException("Bridge did not create a WPF application.");
                application.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                Window previousWindow = application.MainWindow;
                var window = new Window { ShowInTaskbar = false, ShowActivated = false };
                try
                {
                    // RenderTargetImage uses Application.MainWindow for its device HWND.
                    application.MainWindow = window;
                    new WindowInteropHelper(window).EnsureHandle();
                    using (var scene = Open(Path.Combine(source, Path.GetFileName(input))))
                    using ((IDisposable)proxy.GetMethod("CreateEditContext", Type.EmptyTypes).Invoke(scene, null))
                        report = capture(scene, resultPath);
                }
                finally
                {
                    try { window.Close(); }
                    finally { application.MainWindow = previousWindow; }
                }

                enterStage(label + ".Publish");
                string sha256;
                using (var stream = File.OpenRead(resultPath))
                using (var hash = SHA256.Create())
                    sha256 = BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
                TResult result = summary(report, sha256);
                Directory.Move(results, outputDirectory);
                return result;
            }
            finally
            {
                try { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
                catch (IOException error) { log("Could not clean render staging: " + error.Message); }
                catch (UnauthorizedAccessException error) { log("Could not clean render staging: " + error.Message); }
            }
        }

        private T WithViewport<T>(IDisposable scene, int width, int height,
            Func<object, Action<float>, Func<byte[]>, T> capture)
        {
            Type imageType = TypeOf("Essence.Editor.Bridge.Rendering.RenderTargetImage");
            using var renderTarget = (IDisposable)Activator.CreateInstance(imageType);
            var image = (D3DImage)renderTarget;
            log("Graphics device status: " + Get(image, "ErrorCode"));
            using var camera = (IDisposable)Activator.CreateInstance(TypeOf("Essence.Editor.Bridge.Rendering.CameraOperatorProxy"));
            Type cameraType = camera.GetType();
            Set(scene, "ViewportWidth", width);
            Set(scene, "ViewportHeight", height);
            proxy.GetMethod("OnEditorActivate").Invoke(scene, null);
            try
            {
                cameraType.GetMethod("SetToDefault").Invoke(camera, null);
                var aspect = cameraType.GetMethod("SetAspectRatio");
                var aspectArgs = new object[] { (float)height / width };
                aspect.Invoke(camera, aspectArgs);
                var start = proxy.GetMethod("EditorStartFrame");
                var update = proxy.GetMethod("Update", new[] { typeof(float) });
                var render = proxy.GetMethods().Single(method => method.Name == "Render" && method.GetParameters().Length == 3);
                var end = proxy.GetMethod("EditorEndFrame");
                var getTarget = proxy.GetMethod("GetRenderTarget");
                var compose = imageType.GetMethod("Render");
                var setBackBuffer = imageType.GetMethod("SetSharedBackBuffer");
                var renderArgs = new object[] { camera, null, null };
                Action draw = () => render.Invoke(scene, renderArgs);
                Action ortho = () => { };
                var composeArgs = new object[] { draw, ortho };
                var visual = new DrawingVisual();
                var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                int stride = checked(width * 4);
                var pixels = new byte[checked(stride * height)];
                void RenderFrame(float delta)
                {
                    start.Invoke(scene, null);
                    try
                    {
                        update.Invoke(scene, new object[] { delta });
                        aspect.Invoke(camera, aspectArgs);
                        compose.Invoke(image, composeArgs);
                    }
                    finally { end.Invoke(scene, null); }
                    var buffer = (IntPtr)getTarget.Invoke(scene, null);
                    if (buffer == IntPtr.Zero) throw new InvalidOperationException("Scenario renderer returned an empty render target.");
                    setBackBuffer.Invoke(image, new object[] { buffer });
                }
                byte[] ReadBack()
                {
                    if (image.PixelWidth != width || image.PixelHeight != height)
                        throw new IOException($"Shared back buffer is {image.PixelWidth}x{image.PixelHeight}; expected {width}x{height}.");
                    using (var drawing = visual.RenderOpen())
                        drawing.DrawImage(image, new Rect(0, 0, width, height));
                    bitmap.Clear();
                    bitmap.Render(visual);
                    bitmap.CopyPixels(pixels, stride, 0);
                    if (!HasFrameContent(pixels)) throw new IOException("Shared back buffer readback produced an empty or uniform image.");
                    // Consume as BGR32/BGR0: the engine's fourth byte is not display alpha.
                    return pixels;
                }
                return capture(camera, RenderFrame, ReadBack);
            }
            finally
            {
                try { imageType.GetMethod("ResetSharedBackBuffer").Invoke(image, null); }
                finally { proxy.GetMethod("OnEditorDeactivate").Invoke(scene, null); }
            }
        }

        private static object CameraSummary(object camera, string mode) => new { mode, eye = CameraPoint(Get(camera, "Position")),
            target = CameraPoint(Get(camera, "Target")), forward = CameraPoint(Get(camera, "Forward")) };

        private (Point3D eye, Point3D target) FitScreenshotOverview(object scene, object camera)
        {
            object terrain = GetComponent(scene, TypeOf(Blueprints + "TerrainBlueprintComponent"));
            if (terrain == null) throw new InvalidOperationException("Scenario has no terrain component to frame.");
            var bounds = new object[] { null };
            terrain.GetType().GetMethod("GetTerrainExtents").Invoke(terrain, bounds);
            object min = Get(bounds[0], "Min"), max = Get(bounds[0], "Max");
            float left = (float)Get(min, "X"), right = (float)Get(max, "X");
            float near = (float)Get(min, "Y"), far = (float)Get(max, "Y");
            double span = Math.Max(right - left, far - near);
            if (!(span > 0 && span < 100000) || !(left < right && near < far))
                throw new InvalidOperationException("Bridge returned invalid terrain bounds.");

            float low = Single.PositiveInfinity, high = Single.NegativeInfinity;
            const int samplesPerSide = 25;
            for (int iz = 0; iz < samplesPerSide; iz++)
            for (int ix = 0; ix < samplesPerSide; ix++)
            {
                // The outer maximum edge is exclusive in the height query.
                float x = left + (right - left) * ((ix + 0.5f) / samplesPerSide);
                float z = near + (far - near) * ((iz + 0.5f) / samplesPerSide);
                float land = ReadTerrainHeight(terrain, x, z, false);
                float water = ReadTerrainHeight(terrain, x, z, true);
                low = Math.Min(low, land);
                high = Math.Max(high, Math.Max(land, water));
            }
            if (Single.IsNaN(low) || Single.IsInfinity(low) || Single.IsNaN(high) || Single.IsInfinity(high))
                throw new InvalidOperationException("Bridge returned invalid terrain heights.");

            // Frame the whole terrain, including the non-playable rim. Leave room above ground for objects.
            var vertices = (from x in new[] { left, right }
                            from z in new[] { near, far }
                            from y in new[] { (double)low, high + Math.Max(8, 0.015 * span) }
                            select new Point3D(x, y, z)).ToArray();
            var nativeVertices = vertices.Select(CameraVector).ToArray();
            var target = new Point3D((left + right) * 0.5, (low + high) * 0.5, (near + far) * 0.5);
            double tilt = 72 * Math.PI / 180;
            var offset = new Vector3D(0, Math.Sin(tilt), Math.Cos(tilt));
            SetScreenshotCamera(camera, target + offset * span, target);
            var project = camera.GetType().GetMethod("Project");
            bool Fits(double distance)
            {
                var eye = target + offset * distance;
                Set(camera, "Position", CameraVector(eye));
                for (int i = 0; i < vertices.Length; i++)
                {
                    if (Vector3D.DotProduct(vertices[i] - eye, -offset) <= 1) return false;
                    var screen = project.Invoke(camera, new[] { nativeVertices[i] });
                    if (!(Math.Abs((float)Get(screen, "X")) <= 0.92f && Math.Abs((float)Get(screen, "Y")) <= 0.92f))
                        return false;
                }
                return true;
            }
            double lower = 1, upper = span;
            while (!Fits(upper))
            {
                upper *= 2;
                if (upper > 64 * span) throw new InvalidOperationException("Bridge could not fit terrain in the overview camera.");
            }
            for (int i = 0; i < 22; i++)
            {
                double middle = (lower + upper) * 0.5;
                if (Fits(middle)) upper = middle; else lower = middle;
            }
            var finalEye = target + offset * upper;
            Set(camera, "Position", CameraVector(finalEye));
            log($"Overview terrain: {right - left:F1}x{far - near:F1}; elevation {low:F1}..{high:F1}; camera distance={upper:F1}");
            return (finalEye, target);
        }

        private void SetScreenshotCamera(object camera, Point3D eye, Point3D target)
        {
            var initial = ReadCameraVector(Get(camera, "Forward"));
            Vector3D direction = target - eye;
            direction.Normalize();
            double yaw = Math.Atan2(direction.X, direction.Z) - Math.Atan2(initial.X, initial.Z);
            // Take the shortest rotation. CameraOperator scales yaw by 3 and pitch by 4 radians per unit.
            yaw = Math.Atan2(Math.Sin(yaw), Math.Cos(yaw));
            double pitch = Math.Asin(direction.Y) - Math.Asin(Math.Max(-1, Math.Min(1, initial.Y)));
            Type cameraType = camera.GetType();
            cameraType.GetMethod("OrbitCamera").Invoke(camera, new object[] { (float)(yaw / 3) });
            cameraType.GetMethod("DeclinateCamera").Invoke(camera, new object[] { (float)(pitch / 4) });
            cameraType.GetMethod("Update").Invoke(camera, new object[] { 0f });
            // Update resolves the orbit first. Assign the requested world position afterward.
            Set(camera, "Target", CameraVector(target));
            Set(camera, "Position", CameraVector(eye));
            VerifyScreenshotCamera(camera, eye, target);
        }

        private static void VerifyScreenshotCamera(object camera, Point3D eye, Point3D target)
        {
            var actualEye = ReadCameraVector(Get(camera, "Position"));
            var actualTarget = ReadCameraVector(Get(camera, "Target"));
            var actualForward = ReadCameraVector(Get(camera, "Forward"));
            Vector3D direction = target - eye;
            direction.Normalize();
            if (!((actualEye - (Vector3D)eye).Length <= 0.01 && (actualTarget - (Vector3D)target).Length <= 0.01 &&
                  (actualForward - direction).Length <= 0.002))
                throw new InvalidOperationException("Bridge camera position or direction differs from the requested view.");
        }

        private static Vector3D ReadCameraVector(object value) => new Vector3D(
            Convert.ToDouble(Get(value, "X")), Convert.ToDouble(Get(value, "Y")), Convert.ToDouble(Get(value, "Z")));

        private object CameraVector(Point3D point) => Activator.CreateInstance(TypeOf("Essence.Editor.Bridge.Interop.Vector3fProxy"),
            new object[] { (float)point.X, (float)point.Y, (float)point.Z });

        private static object CameraPoint(object value) => new { x = Get(value, "X"), y = Get(value, "Y"), z = Get(value, "Z") };

        private static bool HasFrameContent(byte[] pixels)
        {
            for (int i = 4; i < pixels.Length; i += 4)
            {
                if (pixels[i] != pixels[0] || pixels[i + 1] != pixels[1] || pixels[i + 2] != pixels[2]) return true;
            }
            return false;
        }
    }
}
