// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;

namespace PlanBDesktop.Testing
{
    internal static class BaselineProgram
    {
        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                var options = new Dictionary<string, string>(StringComparer.Ordinal);
                for (int i = 0; i < args.Length; i++)
                {
                    if (!args[i].StartsWith("--", StringComparison.Ordinal) || i + 1 == args.Length) throw new InvalidOperationException("arguments");
                    options.Add(args[i++].Substring(2), args[i]);
                }
                // Same independent physical source/identity/console guard as candidate.
                PhysicalDesktopAuthorization.Guard(options);
                if (options["component"] != "DesktopComparison") throw new InvalidOperationException("comparison-only");
                string binaries = Path.GetFullPath(options["binary-directory"]);
                AssemblyLoadContext.Default.Resolving += (context, name) => {
                    string path = Path.Combine(binaries, name.Name + ".dll");
                    return File.Exists(path) ? context.LoadFromAssemblyPath(path) : null;
                };
                // Immutable v0.1.0 assembly identity supplied only by this
                // isolated historical host; the shipping runtime has no alias.
                return DesktopComparisonWorkload.RunPhysical(options, "PlanBDesktop");
            }
            catch (Exception error)
            {
                if (error is Physical.PhysicalGuardException) Console.Error.WriteLine("Physical host refused: " + error.Message);
                else Console.Error.WriteLine("Comparison host failed: " + error.GetType().Name);
                return 1;
            }
        }
    }
}
