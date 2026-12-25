// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Testing.Physical;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.ExceptionServices;

namespace PlanBDesktop.Testing
{
    // The full desktop admission excludes a controller HWND. It therefore runs
    // outside this owned backdrop lifetime; protected work supplies its own
    // exact identity, backdrop, native-pixel and synthetic UIA proofs.
    internal static class InstalledCaptureScope
    {
        internal static TResult Run<TScope,TResult>(Action live,Func<TScope> create,Func<TScope,TResult> capture,
            Action<string> stage,Action<string,Exception> failure) where TScope:class,IDisposable
        {
            var errors=new List<Exception>();
            void Note(string id,Exception error){try{failure(id,error);}catch(Exception observer){errors.Add(observer);}}
            void Cleanup(string id,Action action)
            {
                try{stage(id);}catch(Exception error){errors.Add(error);Note("stage-"+id,error);}
                try{action();}catch(Exception error){errors.Add(error);Note(id,error);}
            }
            stage("before-backdrop");
            try{live();}catch(Exception error){Note("before-backdrop",error);if(errors.Count>0)throw new AggregateException(new[]{error}.Concat(errors));throw;}
            TScope scope=null;TResult result=default;Exception primary=null;string operation="create-backdrop";
            try
            {
                stage("create-backdrop");scope=create();PhysicalDesktopPolicy.Require(scope!=null,"installed-capture-backdrop-required");
                operation="protected-capture";stage(operation);result=capture(scope);
            }
            catch(Exception error){primary=error;Note(operation,error);}
            if(scope!=null)Cleanup("dispose-backdrop",scope.Dispose);
            // Attempt independently even if disposal failed. A surviving HWND
            // still fails ordinary admission; no failure is silently ignored.
            Cleanup("after-backdrop",live);
            if(primary!=null)errors.Insert(0,primary);
            if(errors.Count==1)ExceptionDispatchInfo.Capture(errors[0]).Throw();
            if(errors.Count>1)throw new AggregateException("installed-capture-scope-failed",errors);
            return result;
        }

        internal static double[] SafeBounds(bool empty,double left,double top,double right,double bottom)=>
            !empty && new[]{left,top,right,bottom}.All(double.IsFinite) && right>left && bottom>top?new[]{left,top,right,bottom}:null;
    }
}
