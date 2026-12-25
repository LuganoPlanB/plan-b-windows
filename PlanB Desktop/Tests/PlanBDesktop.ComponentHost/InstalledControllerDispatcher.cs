// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Testing.Physical;
using System;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace PlanBDesktop.Testing
{
    // Test controller only: await continuations and shutdown share the owning
    // dispatcher. No shipping application/services are created by this helper.
    internal static class InstalledControllerDispatcher
    {
        internal static T StartProcess<T>(Action preflight,Action markAttempt,Func<T> start)
        {
            preflight();markAttempt?.Invoke();return start();
        }
        internal static void Run(Dispatcher dispatcher,Func<Task> workflow,Action shutdown)
        {
            PhysicalDesktopPolicy.Require(dispatcher.CheckAccess()&&!dispatcher.HasShutdownStarted,"installed-controller-dispatcher-owner");
            var previous=SynchronizationContext.Current;Exception failure=null;bool completed=false;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(new Action(async()=>
            {
                try{await workflow();}
                catch(Exception error){failure=error;}
                finally
                {
                    completed=true;
                    try{shutdown();}
                    catch(Exception error){failure=failure==null?error:new AggregateException(failure,error);}
                    finally{if(!dispatcher.HasShutdownStarted)dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);}
                }
            }),DispatcherPriority.Normal);
            try{Dispatcher.Run();}
            finally{SynchronizationContext.SetSynchronizationContext(previous);}
            PhysicalDesktopPolicy.Require(completed && dispatcher.HasShutdownFinished,"installed-controller-dispatcher-not-stopped");
            if(failure!=null)ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}
