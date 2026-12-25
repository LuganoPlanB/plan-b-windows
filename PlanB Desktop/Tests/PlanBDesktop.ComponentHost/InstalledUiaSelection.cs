// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Testing.Physical;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace PlanBDesktop.Testing
{
    internal sealed record InstalledUiaCandidate(int[] RuntimeId,bool Visible);
    internal sealed record InstalledUiaOwnerProof(bool PinnedProcessLive,bool SameSession,bool LogicalChainOwned,bool NativeOwned,bool NativeVisible,bool BoundsValid,bool InsideWindow);
    internal enum InstalledAliasScroll { Bottom,Top,Next }

    internal static class InstalledUiaSelection
    {
        // Focus follows the owned logical HWND. A merged popup peer can extend
        // beyond that HWND; pixel capture additionally requires containment.
        internal static bool CanFocusOwner(InstalledUiaOwnerProof proof)=>proof is not null && proof.PinnedProcessLive && proof.SameSession && proof.LogicalChainOwned && proof.NativeOwned && proof.NativeVisible;
        internal static bool CanCaptureSurface(InstalledUiaOwnerProof proof)=>CanFocusOwner(proof) && proof.BoundsValid && proof.InsideWindow;
        internal static async Task<T> FindSyntheticAlias<T>(string label,Func<T> query,Func<InstalledAliasScroll,Task<bool>> scroll) where T:class
        {
            PhysicalDesktopPolicy.Require((label==PhysicalInstalledPolicy.InitialAlias || label==PhysicalInstalledPolicy.EditedAlias) && query!=null && scroll!=null,"installed-synthetic-alias-search-identity");
            var result=query();if(result!=null)return result;
            // Undiscovered custom aliases are appended after discovery results.
            // Query only the exact synthetic caption, never enumerate those rows.
            foreach(var step in new[]{InstalledAliasScroll.Bottom,InstalledAliasScroll.Top}.Concat(Enumerable.Repeat(InstalledAliasScroll.Next,64)))
            {
                if(!await scroll(step)){if(step==InstalledAliasScroll.Next)break;continue;}
                result=query();if(result!=null)return result;
            }
            throw new PhysicalGuardException("installed-synthetic-alias-row-not-found");
        }

        internal static int Pick(IReadOnlyList<InstalledUiaCandidate> candidates,bool allowOffscreen=false)
        {
            PhysicalDesktopPolicy.Require(candidates!=null && candidates.Count<=64 && candidates.All(x=>x?.RuntimeId?.Length is >0 and <=32),"installed-uia-runtime-identity");
            var groups=candidates.Select((value,index)=>(value,index)).GroupBy(x=>string.Join(",",x.value.RuntimeId),StringComparer.Ordinal).ToArray();
            var visible=groups.Select(g=>g.Where(x=>x.value.Visible).Select(x=>x.index).DefaultIfEmpty(-1).First()).Where(x=>x>=0).ToArray();
            PhysicalDesktopPolicy.Require(visible.Length<=1,"installed-uia-ambiguous-known-control");
            if(visible.Length==1)return visible[0];
            if(!allowOffscreen)return -1;
            PhysicalDesktopPolicy.Require(groups.Length<=1,"installed-uia-ambiguous-hidden-control");
            return groups.Length==0?-1:groups[0].First().index;
        }
    }
}
