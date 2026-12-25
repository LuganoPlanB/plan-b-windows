// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Testing.Physical;

namespace PlanBDesktop.Testing
{
    // Observation only. A transient never counts as clean admission, and the
    // caller validates the reviewed console/profile/actor on every sample.
    internal sealed class InstalledDesktopQuiet
    {
        internal const long RequiredMilliseconds=4000;
        private readonly long timeout;
        private long previous=-1;
        private long? cleanSince;
        internal InstalledDesktopQuiet(long timeoutMilliseconds)=>timeout=timeoutMilliseconds;
        internal long CleanMilliseconds(long now)=>cleanSince.HasValue?now-cleanSince.Value:0;
        internal bool Sample(long now,bool clean,bool ownedWindowReady)
        {
            PhysicalDesktopPolicy.Require(now>=0 && now>=previous,"installed-quiet-clock");previous=now;
            PhysicalDesktopPolicy.Require(now<timeout,"installed-quiet-timeout");
            if(!clean || !ownedWindowReady){cleanSince=null;return false;}
            cleanSince??=now;return CleanMilliseconds(now)>=RequiredMilliseconds;
        }
        private static bool Base(ConsoleState s,bool live)=>s!=null && s.Explorer && s.TaskbarVisible && s.TaskbarUnoccluded && !s.OtherApplication &&
            (s.DesktopUnoccluded || live && s.DesktopClearExceptOwnedEdgeBars);
        internal static bool IsClean(ConsoleState s,bool live)=>Base(s,live) && !s.UnrelatedWindows && s.UnrelatedWindowCount==0 &&
            s.BlockerCategories?.Count==0 && s.BlockerDetails?.Count==0 && s.OmittedBlockerDetails==0;
        internal static bool CanObserveExplorerTransient(ConsoleState s,bool live,bool exactNativeProof)
        {
            if(!exactNativeProof || !Base(s,live) || !s.UnrelatedWindows || s.OmittedBlockerDetails!=0 || s.BlockerDetails?.Count!=1 ||
                !s.PointerObservationAvailable || s.PointerOverTaskbar || s.BlockerCategories==null ||
                !s.BlockerCategories.TryGetValue("visible-user-window",out int visible) || visible!=1)return false;
            return s.UnrelatedWindowCount==1 && s.BlockerCategories.Count==1 || s.VerifiedClosedSettingsPair && s.UnrelatedWindowCount==2 &&
                s.BlockerCategories.Count==2 && s.BlockerCategories.TryGetValue("cloaked-unverified-frame",out int frames) && frames==1;
        }
    }
}
