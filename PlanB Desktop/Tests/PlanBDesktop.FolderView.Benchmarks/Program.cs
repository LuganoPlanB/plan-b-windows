// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PlanBDesktop.Common;
using ManagedShell.ShellFolders;

namespace PlanBDesktop.FolderView.Benchmarks
{
    internal static class Program
    {
        private const int Seed = 314159;
        private const int Warmups = 3;
        private const int Samples = 20;
        private static readonly DateTime Epoch = new DateTime(2025, 1, 2, 12, 0, 0, DateTimeKind.Utc);

        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length != 2) throw new ArgumentException("Supply fixture root and fresh result JSON path.");
            string configuration = typeof(Program).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration;
            if (configuration != "Release") throw new InvalidOperationException("Benchmarks require an actual Release build.");
            if (System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture != System.Runtime.InteropServices.Architecture.X64)
                throw new InvalidOperationException("Benchmarks require Windows AMD64.");
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
            string root = Path.GetFullPath(args[0]);
            string resultPath = Path.GetFullPath(args[1]);
            if (File.Exists(resultPath)) throw new IOException("Never overwrite benchmark evidence.");
            Directory.CreateDirectory(root);
            var results = new List<object>();
            foreach (int count in new[] { 1000, 10000 }) results.Add(Measure(root, count));
            var report = new
            {
                completedUtc = DateTime.UtcNow, seed = Seed, warmups = Warmups, samples = Samples,
                percentile = "nearest-rank ceil(0.95*n), one-based", configuration,
                runtime = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
                os = Environment.OSVersion.VersionString, architecture = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString(),
                culture = CultureInfo.CurrentCulture.Name, stopwatchFrequency = Stopwatch.Frequency,
                production = typeof(Common.FolderView).Assembly.GetName().FullName,
                managedShell = typeof(ShellFolder).Assembly.GetName().FullName,
                productionSha256 = Hash(File.ReadAllBytes(typeof(Common.FolderView).Assembly.Location)),
                benchmarkSha256 = Hash(File.ReadAllBytes(typeof(Program).Assembly.Location)),
                results
            };
            using (var stream = new FileStream(resultPath, FileMode.CreateNew))
                JsonSerializer.Serialize(stream, report, new JsonSerializerOptions { WriteIndented = true });
            return 0;
        }

        private static object Measure(string root, int count)
        {
            string directory = Path.Combine(root, count.ToString(CultureInfo.InvariantCulture));
            var random = new Random(Seed + count);
            var dates = Enumerable.Range(0, count).Select(_ => Epoch.AddSeconds(random.Next(0, count / 4))).ToArray();
            string[] names = Enumerable.Range(0, count).Select(i => "item" + i.ToString("D5") + ".txt").ToArray();
            if (!Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
                int[] order = Enumerable.Range(0, count).ToArray();
                for (int i = count - 1; i > 0; i--) { int j = random.Next(i + 1); int value = order[i]; order[i] = order[j]; order[j] = value; }
                foreach (int i in order)
                {
                    string path = Path.Combine(directory, names[i]);
                    using (var stream = new FileStream(path, FileMode.CreateNew)) stream.WriteByte(1);
                    File.SetLastWriteTimeUtc(path, dates[i]);
                }
            }
            if (Directory.GetFiles(directory).Length != count || Directory.GetDirectories(directory).Length != 0) throw new InvalidDataException("Fixture inventory mismatch.");
            for (int i = 0; i < count; i++)
            {
                string path = Path.Combine(directory, names[i]);
                if (new FileInfo(path).Length != 1 || File.ReadAllBytes(path)[0] != 1 || File.GetLastWriteTimeUtc(path) != dates[i]) throw new InvalidDataException("Fixture content or timestamp mismatch.");
            }
            string inputHash = Hash(Encoding.UTF8.GetBytes(string.Join("\n", names.Select((name, i) => name + "\t" + dates[i].Ticks))));
            using (var folder = new ShellFolder(directory, IntPtr.Zero, false, false))
            {
                if (folder.Files.Count != count) throw new InvalidDataException("Shell enumeration mismatch.");
                string sourceOrderHash = Hash(Encoding.UTF8.GetBytes(string.Join("\n", folder.Files.Select(file => Path.GetFileName(file.Path)))));
                string[] expected = folder.Files.OrderByDescending(file => File.GetLastWriteTimeUtc(file.Path)).ThenBy(file => file.DisplayName, StringComparer.CurrentCultureIgnoreCase).Select(file => file.Path).ToArray();
                long reads = 0;
                var view = new Common.FolderView(folder, path => { reads++; return Common.FolderView.ReadDateModified(path); });
                Action verify = () => { if (!view.DisplayItems.Cast<ShellFile>().Select(file => file.Path).SequenceEqual(expected)) throw new InvalidDataException("Exact sorted order mismatch."); };
                verify();
                for (int i = 0; i < Warmups; i++) { view.DisplayItems.Refresh(); verify(); }
                var elapsed = new List<double>();
                var counts = new List<long>();
                var started = DateTime.UtcNow;
                for (int i = 0; i < Samples; i++)
                {
                    reads = 0;
                    long start = Stopwatch.GetTimestamp();
                    view.DisplayItems.Refresh();
                    long stop = Stopwatch.GetTimestamp();
                    if (reads <= 0) throw new InvalidDataException("The real metadata-reader seam was not exercised.");
                    elapsed.Add((stop - start) * 1000.0 / Stopwatch.Frequency);
                    counts.Add(reads);
                    verify();
                }
                double[] sorted = elapsed.OrderBy(value => value).ToArray();
                double median = sorted.Length % 2 == 0 ? (sorted[sorted.Length / 2 - 1] + sorted[sorted.Length / 2]) / 2 : sorted[sorted.Length / 2];
                double p95 = sorted[(int)Math.Ceiling(0.95 * sorted.Length) - 1];
                string orderHash = Hash(Encoding.UTF8.GetBytes(string.Join("\n", expected.Select(Path.GetFileName))));
                if (Hash(Encoding.UTF8.GetBytes(string.Join("\n", folder.Files.Select(file => Path.GetFileName(file.Path))))) != sourceOrderHash) throw new InvalidDataException("Source enumeration changed during measurement.");
                if (Directory.GetFiles(directory).Length != count || Directory.GetDirectories(directory).Length != 0) throw new InvalidDataException("Fixture inventory changed during measurement.");
                for (int i = 0; i < count; i++)
                {
                    string path = Path.Combine(directory, names[i]);
                    byte[] content = File.ReadAllBytes(path);
                    if (File.GetLastWriteTimeUtc(path) != dates[i] || content.Length != 1 || content[0] != 1) throw new InvalidDataException("Fixture changed during measurement.");
                }
                Console.WriteLine("{0} files: median {1:F3} ms, p95 {2:F3} ms; {3} exact samples", count, median, p95, Samples);
                return new { count, startedUtc = started, completedUtc = DateTime.UtcNow, inputHash, sourceOrderHash, orderHash, exactSamples = Samples, elapsedMilliseconds = elapsed, medianMilliseconds = median, p95Milliseconds = p95, metadataReaderInstrumented = true, metadataReads = counts, watcherEnabled = false };
            }
        }

        private static string Hash(byte[] data)
        {
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "");
        }
    }
}
