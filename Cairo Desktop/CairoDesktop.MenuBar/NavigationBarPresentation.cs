// SPDX-License-Identifier: GPL-3.0-or-later
using CairoDesktop.Application.Interfaces;
using CairoDesktop.Common;
using CairoDesktop.Common.Localization;
using CairoDesktop.Infrastructure.ObjectModel;
using System;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;

namespace CairoDesktop.MenuBar
{
    // The same renderer, catalog controls and context used by the original bar.
    // No synthetic Window or secondary native owner is constructed.
    internal sealed class NavigationBarPresentation : IDisposable
    {
        private readonly NavigationContext context;
        private readonly HorizontalRegionHost surface;
        private readonly NavigationMenus menus;
        private StacksContainer stacks;
        private readonly Settings settings;
        internal NavigationBarPresentation(HorizontalRegionHost surface, NavigationContext context, ICairoApplication app,
            IConfigurableActionService actions, IConfigurableActionTargets targets, INotifyCollectionChanged running)
        {
            this.surface = surface; this.context = context; settings = context.Settings;
            var menu = new Menu(); menu.SetResourceReference(FrameworkElement.StyleProperty, "CairoMenuBarMainContainerStyle");
            var main = new MenuItem(); main.SetResourceReference(FrameworkElement.StyleProperty, "CairoMenuItemCairoMenuStyle");
            var icon = new Image { Width = 38, Height = 22 }; icon.SetResourceReference(Image.SourceProperty, "MenuIcon"); main.Header = icon;
            var programs = new MenuItem { Header = DisplayString.sProgramsMenu, AllowDrop = true, StaysOpenOnClick = true, FontWeight = FontWeights.SemiBold };
            programs.SetResourceReference(ItemsControl.ItemContainerStyleProperty, "CairoMenuItemContainerStyle");
            var control = new ProgramsMenu { Context = context };
            programs.Items.Add(new MenuItem { Header = control, StaysOpenOnClick = true });
            var places = new MenuItem { Header = DisplayString.sPlacesMenu, FontWeight = FontWeights.SemiBold };
            places.Items.Add(new MenuItem());
            menus = new NavigationMenus(context, app, menu, main, programs, places, control, actions, targets, running, surface);
            Refresh();
        }
        internal void Refresh()
        {
            menus.Renderer.Render(MenuConfigurationState.Current);
            menus.Renderer.SourceVisibility("programs", settings.EnableProgramsMenu);
            menus.Renderer.SourceVisibility("places", settings.EnablePlacesMenu);
            if (surface.Includes("stacks") && stacks == null)
            { stacks = new StacksContainer { Context = context }; surface.Attach("stacks", "stacks", stacks); }
            else if (!surface.Includes("stacks") && stacks != null)
            { surface.Detach("stacks"); stacks.Context = null; stacks = null; }
        }
        internal bool Open(bool programs)
        {
            var root = programs ? menus.Renderer.FindSource("programs") : menus.Renderer.MainRoot;
            if (root == null || !root.IsEnabled || root.Visibility != Visibility.Visible) return false;
            surface.Reveal(root);
            root.SetCurrentValue(MenuItem.IsSubmenuOpenProperty, !root.IsSubmenuOpen); return true;
        }
        internal bool HasRoot(bool programs)
        {
            var root = programs ? menus.Renderer.FindSource("programs") : menus.Renderer.MainRoot;
            return root != null && root.IsEnabled && root.Visibility == Visibility.Visible;
        }
        public void Dispose()
        {
            context.Revoke(); menus.Dispose();
            if (stacks != null) { surface.Detach("stacks"); stacks.Context = null; stacks = null; }
        }
    }
}
