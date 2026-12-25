// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Testing.Physical;
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PlanBDesktop.Testing
{
    internal interface IInstalledControllerDpiNative
    {
        IntPtr Current();
        IntPtr ProcessContext();
        IntPtr Set(IntPtr context);
        bool Equal(IntPtr left,IntPtr right);
    }
    // This controller owns its thread, not the shipping app's DPI configuration.
    // Save the effective pre-call context independently of the setter's token,
    // which can encode inherited state. Never publish native token values.
    internal sealed class InstalledControllerDpiScope
    {
        private sealed class Native:IInstalledControllerDpiNative
        {
            [DllImport("user32.dll")] private static extern IntPtr GetThreadDpiAwarenessContext();
            [DllImport("user32.dll")] private static extern IntPtr GetDpiAwarenessContextForProcess(IntPtr process);
            [DllImport("user32.dll")] private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
            [DllImport("user32.dll")] private static extern bool AreDpiAwarenessContextsEqual(IntPtr left,IntPtr right);
            public IntPtr Current()=>GetThreadDpiAwarenessContext();
            public IntPtr ProcessContext(){using var self=Process.GetCurrentProcess();return GetDpiAwarenessContextForProcess(self.Handle);}
            public IntPtr Set(IntPtr context)=>SetThreadDpiAwarenessContext(context);
            public bool Equal(IntPtr left,IntPtr right)=>AreDpiAwarenessContextsEqual(left,right);
        }
        private readonly IInstalledControllerDpiNative native;
        private readonly IntPtr before,token,expected;
        private readonly int kind,owner=Environment.CurrentManagedThreadId;
        internal object Entry {get;}
        internal object Restoration {get;private set;}
        private static string Name(int kind)=>kind switch{1=>"unaware",2=>"system",3=>"per-monitor-v1",4=>"per-monitor-v2",5=>"unaware-gdi-scaled",_=>"unknown"};
        private int Kind(IntPtr value)
        {
            if(value==IntPtr.Zero)return 0;
            foreach(int k in new[]{5,4,3,2,1})if(native.Equal(value,new IntPtr(-k)))return k;
            return 0;
        }
        internal static InstalledControllerDpiScope Enter()=>new(new Native());
        internal InstalledControllerDpiScope(IInstalledControllerDpiNative native)
        {
            this.native=native;before=native.Current();kind=Kind(before);expected=new IntPtr(-kind);
            PhysicalDesktopPolicy.Require(kind!=0,"installed-controller-dpi-original-context");
            int processKind=Kind(native.ProcessContext());token=native.Set(new IntPtr(-4));
            Entry=new{before=Name(kind),processBefore=Name(processKind),setterToken=Name(Kind(token)),setterTokenMatchesBefore=token!=IntPtr.Zero&&native.Equal(token,before),after=Name(Kind(native.Current()))};
            PhysicalDesktopPolicy.Require(token!=IntPtr.Zero && Kind(native.Current())==4,"installed-controller-dpi-enter");
        }
        internal void Restore()
        {
            PhysicalDesktopPolicy.Require(owner==Environment.CurrentManagedThreadId,"installed-controller-dpi-owner");
            int preRestore=Kind(native.Current()),tokenNow=Kind(token);IntPtr result=native.Set(expected);int after=Kind(native.Current());
            bool equal=result!=IntPtr.Zero && native.Equal(native.Current(),expected) && after==kind;
            Restoration=new{expected=Name(kind),beforeRestore=Name(preRestore),setterTokenNow=Name(tokenNow),tokenStillMatchesOriginal=native.Equal(token,expected),afterRestore=Name(after),setSucceeded=result!=IntPtr.Zero,effectiveOriginalRestored=equal};
            PhysicalDesktopPolicy.Require(equal,"installed-controller-dpi-restore");
        }
    }
}
