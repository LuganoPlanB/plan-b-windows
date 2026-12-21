// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace CairoDesktop.Testing
{
    // Test tooling only: Program.Guard runs before the synthetic native owner exists.
    // A layered appbar spans the screen; only its actual visual surface is captured.
    internal static class TaskSurfaceCapture
    {
        [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint command);
        [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(NativePoint point);
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint flags);

        internal sealed record Observation(IntPtr Handle, Rectangle Crop, Dictionary<string, object> Metrics);

        internal static Observation Inspect(Window owner, FrameworkElement surface, bool popup, Dictionary<string, string> options)
        {
            var metrics = new Dictionary<string, object> { ["surface"] = popup ? "popup" : "appbar" };
            IntPtr awareness = HostedDesktopNative.SetThreadDpiAwarenessContext(new IntPtr(-4));
            Check(awareness != IntPtr.Zero, "capture-awareness");
            try
            {
                IntPtr ownerHandle = new WindowInteropHelper(owner).Handle;
                IntPtr handle = (PresentationSource.FromVisual(surface) as HwndSource)?.Handle ?? IntPtr.Zero;
                metrics["ownerHandle"] = ownerHandle.ToInt64(); metrics["surfaceHandle"] = handle.ToInt64();
                metrics["nativeOwner"] = GetWindow(handle, 4).ToInt64();
                metrics["surfaceSize"] = new[] { surface.ActualWidth, surface.ActualHeight };
                metrics["surfaceMargin"] = new[] { surface.Margin.Left, surface.Margin.Top, surface.Margin.Right, surface.Margin.Bottom };
                Check(ownerHandle != IntPtr.Zero && handle != IntPtr.Zero && surface.IsVisible && surface.IsLoaded &&
                    HostedDesktopNative.WindowProcessId(ownerHandle) == Environment.ProcessId &&
                    HostedDesktopNative.WindowProcessId(handle) == Environment.ProcessId &&
                    (popup ? handle != ownerHandle && GetWindow(handle, 4) == ownerHandle : handle == ownerHandle), "owned-surface-provider");
                int dpi = (int)HostedDesktopNative.GetDpiForWindow(handle);
                var mode = HostedDesktopNative.Current();
                int[] bounds = HostedDesktopNative.WindowBounds(handle);
                metrics["dpi"] = dpi; metrics["expectedDpi"] = int.Parse(options["expected-dpi"]);
                metrics["screenWidth"] = mode.w; metrics["screenHeight"] = mode.h;
                metrics["windowBounds"] = bounds; metrics["workArea"] = HostedDesktopNative.WorkArea();
                // Diagnostic only: a full transparent appbar HWND is not the captured visual.
                metrics["wholeWindowUnoccluded"] = HostedDesktopNative.WindowUnoccluded(handle);
                Check(dpi == int.Parse(options["expected-dpi"]) && HostedDesktopNative.GetDpiForWindow(ownerHandle) == dpi &&
                    mode.w + "x" + mode.h == options["resolution"], "actual-resolution-and-dpi");
                var a = surface.PointToScreen(new System.Windows.Point());
                var b = surface.PointToScreen(new System.Windows.Point(surface.ActualWidth, surface.ActualHeight));
                var crop = Rectangle.FromLTRB((int)Math.Ceiling(a.X), (int)Math.Ceiling(a.Y), (int)Math.Floor(b.X), (int)Math.Floor(b.Y));
                metrics["cropBounds"] = new[] { crop.Left, crop.Top, crop.Right, crop.Bottom };
                Check(crop.Width > 0 && crop.Height > 0 && crop.Left >= 0 && crop.Top >= 0 && crop.Right <= mode.w && crop.Bottom <= mode.h &&
                    crop.Left >= bounds[0] && crop.Top >= bounds[1] && crop.Right <= bounds[2] && crop.Bottom <= bounds[3], "contained-synthetic-crop");
                // Probe the actual opaque interior densely. Four logical pixels avoid the
                // theme's rounded transparent corners; spacing never exceeds eight physical pixels.
                int inset = (int)Math.Ceiling(4 * dpi / 96d);
                Check(crop.Width > 2 * inset && crop.Height > 2 * inset, "measurable-owned-surface");
                var misses = new List<object>(); int probes = 0, missed = 0;
                foreach (int x in Axis(crop.Left + inset, crop.Right - 1 - inset))
                    foreach (int y in Axis(crop.Top + inset, crop.Bottom - 1 - inset))
                    {
                        probes++;
                        IntPtr hit = GetAncestor(WindowFromPoint(new NativePoint { X = x, Y = y }), 2);
                        if (hit != handle)
                        {
                            missed++;
                            if (misses.Count < 8) misses.Add(new { x, y, hitRoot = hit.ToInt64(), hitProcess = HostedDesktopNative.WindowProcessId(hit) });
                        }
                    }
                metrics["probeInset"] = inset; metrics["probeSpacing"] = 8; metrics["probes"] = probes;
                metrics["missedProbes"] = missed; metrics["firstMissedPoints"] = misses;
                metrics["taskbarUnoccluded"] = HostedDesktopNative.TaskbarUnoccluded();
                Check(missed == 0 && (bool)metrics["taskbarUnoccluded"], "unobstructed-owned-surface");
                return new(handle, crop, metrics);
            }
            catch (ProgramsRecoveryScenario.CaptureFailure) { throw; }
            catch (Exception error)
            {
                metrics["causeType"] = error.GetType().FullName; metrics["causeHresult"] = error.HResult;
                throw new ProgramsRecoveryScenario.CaptureFailure("owned-surface-observation", metrics);
            }
            finally { if (awareness != IntPtr.Zero) HostedDesktopNative.SetThreadDpiAwarenessContext(awareness); }

            void Check(bool value, string id)
            { if (!value) throw new ProgramsRecoveryScenario.CaptureFailure(id, metrics); }
        }

        internal static object Capture(Window owner, FrameworkElement surface, bool popup, string output, string name, Dictionary<string, string> options)
        {
            var before = Inspect(owner, surface, popup, options);
            using var bitmap = new Bitmap(before.Crop.Width, before.Crop.Height);
            IntPtr awareness = HostedDesktopNative.SetThreadDpiAwarenessContext(new IntPtr(-4));
            if (awareness == IntPtr.Zero) throw new ProgramsRecoveryScenario.CaptureFailure("capture-awareness", before.Metrics);
            try
            {
                using (var graphics = Graphics.FromImage(bitmap)) graphics.CopyFromScreen(before.Crop.Location, System.Drawing.Point.Empty, before.Crop.Size);
            }
            catch (Exception error)
            {
                before.Metrics["causeType"] = error.GetType().FullName; before.Metrics["causeHresult"] = error.HResult;
                throw new ProgramsRecoveryScenario.CaptureFailure("physical-capture", before.Metrics);
            }
            finally { HostedDesktopNative.SetThreadDpiAwarenessContext(awareness); }
            var after = Inspect(owner, surface, popup, options);
            if (before.Handle != after.Handle || before.Crop != after.Crop)
                throw new ProgramsRecoveryScenario.CaptureFailure("stable-owned-surface", after.Metrics);
            bitmap.Save(Path.Combine(output, name), System.Drawing.Imaging.ImageFormat.Png);
            return new { path = name, sha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(output, name)))),
                before.Crop.X, before.Crop.Y, before.Crop.Width, before.Crop.Height, before = before.Metrics, after = after.Metrics,
                source = "Direct physical crop of contained unobstructed owned synthetic surface" };
        }

        private static IEnumerable<int> Axis(int first, int last) =>
            Enumerable.Range(0, (last - first) / 8 + 1).Select(index => first + index * 8).Append(last).Append((first + last) / 2).Distinct();
    }
}
