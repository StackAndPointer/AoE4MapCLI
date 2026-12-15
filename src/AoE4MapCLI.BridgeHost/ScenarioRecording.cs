using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace AoE4MapCLI.BridgeHost
{
    internal sealed partial class ScenarioCommands
    {
        private object RecordScenario(string input, string output, CameraRecording options)
        {
            return ExportViewport(input, output, "Record", (scene, video) =>
            {
                enterStage("Record.RenderTargetImage");
                return WithViewport(scene, options.Width, options.Height, (camera, render, pixels) =>
                {
                    enterStage("Record.SetCamera");
                    var first = options.Mode == "overview" ? FitScreenshotOverview(scene, camera) : options.At(0);
                    if (options.Mode != "overview") SetScreenshotCamera(camera, first.eye, first.target);
                    for (int i = 0; i < 12; i++) render(0);
                    var firstCamera = CameraSummary(camera, options.Mode);
                    var info = new ProcessStartInfo(options.Encoder)
                    {
                        WorkingDirectory = Path.GetDirectoryName(video),
                        Arguments = FormattableString.Invariant($"-hide_banner -loglevel error -xerror -nostdin -n -f rawvideo -pixel_format bgr0 -video_size {options.Width}x{options.Height} -framerate {options.Fps} -i pipe:0 -an -c:v libx264 -preset fast -crf 18 -pix_fmt yuv420p -movflags +faststart \"{video}\""),
                        UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardError = true
                    };
                    enterStage("Record.RenderAndEncode");
                    using var encoder = new Process { StartInfo = info };
                    var errors = new StringBuilder();
                    encoder.ErrorDataReceived += (_, line) =>
                    {
                        if (line.Data == null) return;
                        lock (errors) if (errors.Length < 8192) errors.AppendLine(line.Data);
                    };
                    string EncoderError() { lock (errors) return errors.ToString().Trim(); }
                    if (!encoder.Start()) throw new IOException("FFmpeg failed to start.");
                    try
                    {
                        encoder.BeginErrorReadLine();
                        var inputStream = encoder.StandardInput.BaseStream;
                        for (int i = 0; i < options.Frames; i++)
                        {
                            if (i > 0)
                            {
                                if (options.Mode != "overview" && options.Mode != "fixed")
                                {
                                    var pose = options.At(i);
                                    SetScreenshotCamera(camera, pose.eye, pose.target);
                                }
                                render(1f / options.Fps);
                            }
                            byte[] frame = pixels();
                            try
                            {
                                var write = inputStream.BeginWrite(frame, 0, frame.Length, null, null);
                                if (!write.AsyncWaitHandle.WaitOne(TimeSpan.FromMinutes(1)))
                                    throw new TimeoutException("FFmpeg stopped consuming video frames.");
                                inputStream.EndWrite(write);
                                write.AsyncWaitHandle.Close();
                            }
                            catch (IOException failure)
                            {
                                if (encoder.WaitForExit(2000)) encoder.WaitForExit();
                                throw new IOException($"FFmpeg failed while encoding frame {i}: {EncoderError()}", failure);
                            }
                            if ((i + 1) % (options.Fps * 5) == 0)
                                log(FormattableString.Invariant($"Recorded {i + 1}/{options.Frames} frames"));
                        }
                        enterStage("Record.FinalizeVideo");
                        inputStream.Close();
                        if (!encoder.WaitForExit(120000)) throw new TimeoutException("FFmpeg did not finalize the MP4 in two minutes.");
                        encoder.WaitForExit();
                        if (encoder.ExitCode != 0) throw new IOException($"FFmpeg exited {encoder.ExitCode}: {EncoderError()}");
                        if (!File.Exists(video) || new FileInfo(video).Length == 0) throw new IOException("FFmpeg did not produce an MP4.");
                    }
                    finally
                    {
                        if (!encoder.HasExited)
                        {
                            try { encoder.Kill(); }
                            catch (InvalidOperationException) when (encoder.HasExited) { }
                            encoder.WaitForExit(5000);
                        }
                    }
                    return new { firstCamera, lastCamera = CameraSummary(camera, options.Mode) };
                });
            }, (capture, sha256) => new { ok = true, path = output, format = "mp4", codec = "h264", origin = "native-scenario-viewport", sha256,
                width = options.Width, height = options.Height, fps = options.Fps, frames = options.Frames,
                duration = (double)options.Frames / options.Fps, requestedDuration = options.Duration, keyframeTimes = options.KeyframeTimes,
                capture.firstCamera, capture.lastCamera });
        }
    }
}
