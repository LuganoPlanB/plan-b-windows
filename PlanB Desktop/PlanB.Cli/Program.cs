// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using PlanBDesktop.Services;

namespace PlanB.Cli;
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = new System.Text.UTF8Encoding(false);
        return DesktopOfflineCli.Run(args, Console.Out, Console.Error);
    }
}
