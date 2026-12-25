// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using System.Collections.Generic;

namespace PlanBDesktop.Infrastructure.ExtensionMethods
{
    public static class ListExtensions
    {
        public static void AddRange<TSource>(this IList<TSource> source, params TSource[] items) 
        {
            foreach (TSource item in items)
            {
                source.Add(item);
            }
        }

        public static void RemoveFrom<TSource, TSource2>(this IEnumerable<TSource> source, IList<TSource2> destination) where TSource : TSource2
        {
            foreach (TSource sourceItem in source)
            {
                destination.Remove(sourceItem);
            }
        }

        public static void AddTo<TSource, TSource2>(this IEnumerable<TSource> source, IList<TSource2> destination) where TSource : TSource2
        {
            foreach (TSource sourceItem in source)
            {
                destination.Add(sourceItem);
            }
        }
    }
}