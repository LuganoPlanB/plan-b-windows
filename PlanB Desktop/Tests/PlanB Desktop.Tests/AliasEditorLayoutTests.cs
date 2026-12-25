// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml.Linq;
using PlanBDesktop.Common;
using PlanBDesktop.Tests.Fixtures;
using Xunit;

namespace PlanBDesktop.Tests
{
    [Collection("Application aliases")]
    public sealed class AliasEditorLayoutTests
    {
        // Load the production ListBox, item template and container style. Only
        // converters normally supplied by its parent are added to this isolated
        // offscreen layout surface. No Application, HWND or shell is started.
        public sealed class SyntheticAliasRow
        {
            public string Caption{get;set;}
            public AppNameSource CurrentSource{get;set;}
            public string ProposedAlias{get;set;}
            public string PreviewLabel{get;set;}
            public bool IsSelected{get;set;}
            public bool IsReset{get;set;}
            public bool RequiresSelection{get;set;}
            public int AffectedTargets{get;set;}
        }

        private static (Grid Scope,ListBox List) ProductionList()
        {
            XNamespace p="http://schemas.microsoft.com/winfx/2006/xaml/presentation",x="http://schemas.microsoft.com/winfx/2006/xaml";
            XNamespace support="clr-namespace:PlanBDesktop.SupportingClasses;assembly=PlanBDesktop";
            var source=XDocument.Load(Path.Combine(AppContext.BaseDirectory,"layout-inputs","ApplicationAliasesPanel.xaml"));
            var list=new XElement(source.Descendants(p+"ListBox").Single(node=>(string)node.Attribute(x+"Name")=="AliasEditorRows"));
            // Resources must exist in the ancestor before the ListBox start-tag
            // attributes resolve StaticResource (not in its later Resources node).
            var scope=new XElement(p+"Grid",
                new XAttribute(XNamespace.Xmlns+"x",x.NamespaceName),
                new XAttribute(XNamespace.Xmlns+"support",support.NamespaceName),
                new XAttribute(XNamespace.Xmlns+"l10n","clr-namespace:PlanBDesktop.Common.Localization;assembly=PlanBDesktop.Common"),
                new XElement(p+"Grid.Resources",
                    new XElement(support+"AliasEditorTextConverter",new XAttribute(x+"Key","AliasText")),
                    new XElement(support+"InvertBoolConverter",new XAttribute(x+"Key","NotBusy")),
                    new XElement(p+"BooleanToVisibilityConverter",new XAttribute(x+"Key","VisibleWhen"))),
                list);
            var root=(Grid)XamlReader.Parse(scope.ToString());
            return (root,root.Children.OfType<ListBox>().Single());
        }

        [Fact]
        public Task SyntheticAliasRowsFitViewportAtBothAcceptanceScales()=>MenuSourcesTests.OnSta(async()=>
        {
            foreach(var scale in new[]{1d,1.5d})
            {
                var row=new SyntheticAliasRow
                {
                    Caption="Seed Studio synthetic application with a wrapped caption",
                    CurrentSource=AppNameSource.UserExecutableAlias,
                    ProposedAlias="Edited Studio",
                    PreviewLabel="Edited Studio synthetic preview with a deliberately long safe label",
                    IsSelected=false,IsReset=false,RequiresSelection=false,AffectedTargets=1
                };
                var (scope,list)=ProductionList();list.Width=520;list.FontFamily=new FontFamily("Segoe UI");list.FontSize=12*(scale>1?1.25:1);
                list.ItemsSource=new[]{row};
                var root=new Border{Width=520,Height=240,Background=Brushes.White,Child=scope,LayoutTransform=new ScaleTransform(scale,scale)};
                var frame=new Border{Width=520*scale,Height=240*scale,Child=root};
                void Layout(){frame.Measure(new Size(520*scale,240*scale));frame.Arrange(new Rect(0,0,520*scale,240*scale));frame.UpdateLayout();}
                Layout();await Dispatcher.Yield(DispatcherPriority.Loaded);Layout();
                var transform=root.TransformToAncestor(frame);var origin=transform.Transform(new Point(0,0));
                var xAxis=transform.Transform(new Point(1,0))-origin;var yAxis=transform.Transform(new Point(0,1))-origin;
                Assert.True(Math.Abs(xAxis.X-scale)<1e-9 && Math.Abs(xAxis.Y)<1e-9 && Math.Abs(yAxis.X)<1e-9 && Math.Abs(yAxis.Y-scale)<1e-9,
                    $"Root axes {xAxis}/{yAxis} do not apply scale {scale} in the clipping coordinate frame");
                var item=(ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0);Assert.NotNull(item);
                var scroll=Descendants<ScrollViewer>(list).First();var presenter=Descendants<ScrollContentPresenter>(scroll).First();
                var viewport=presenter.TransformToAncestor(list).TransformBounds(new Rect(presenter.RenderSize));
                Assert.True(scroll.ExtentWidth<=scroll.ViewportWidth+0.5,FormattableString.Invariant($"Horizontal extent {scroll.ExtentWidth:R} exceeds viewport {scroll.ViewportWidth:R} at scale {scale:R}"));
                var input=Descendants<TextBox>(item).Single();var selected=Descendants<CheckBox>(item).Single();
                input.Text="Edited Studio binding round trip";input.GetBindingExpression(TextBox.TextProperty).UpdateSource();
                selected.IsChecked=true;selected.GetBindingExpression(CheckBox.IsCheckedProperty).UpdateSource();
                Assert.Equal("Edited Studio binding round trip",row.ProposedAlias);Assert.True(row.IsSelected);
                Layout();await Dispatcher.Yield(DispatcherPriority.Loaded);Layout();
                var text=Descendants<TextBlock>(item).Where(value=>value.Visibility==Visibility.Visible && value.ActualHeight>0 && !string.IsNullOrEmpty(value.Text)).ToArray();
                Assert.Contains(text,value=>value.Text==row.Caption);Assert.Contains(text,value=>value.Text==row.PreviewLabel);
                var controls=text.Cast<FrameworkElement>().Concat(new FrameworkElement[]{input,selected,item});
                foreach(var control in controls)
                {
                    var bounds=control.TransformToAncestor(list).TransformBounds(new Rect(control.RenderSize));
                    Assert.True(bounds.Width>0 && bounds.Height>0 && bounds.Left>=viewport.Left-0.5 && bounds.Top>=viewport.Top-0.5 &&
                        bounds.Right<=viewport.Right+0.5 && bounds.Bottom<=viewport.Bottom+0.5,$"{control.GetType().Name} {bounds} outside viewport {viewport} at scale {scale}");
                }
                foreach(var label in text)
                {
                    Assert.True(RenderedAppearanceProbe.InkPixels(label)>0);
                    var ink=VisualTreeHelper.GetContentBounds(label);Assert.False(ink.IsEmpty);
                    ink=label.TransformToAncestor(frame).TransformBounds(ink);var visible=RenderedAppearanceProbe.ClippingBounds(label,frame);
                    Assert.True(!visible.IsEmpty && ink.Left>=visible.Left-0.5 && ink.Top>=visible.Top-0.5 && ink.Right<=visible.Right+0.5 && ink.Bottom<=visible.Bottom+0.5,
                        $"Wrapped glyph bounds {ink} outside visible region {visible} at scale {scale}");
                }
            }
        });

        private static IEnumerable<T> Descendants<T>(DependencyObject root) where T:DependencyObject
        {
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            {
                var child=VisualTreeHelper.GetChild(root,i);if(child is T match)yield return match;
                foreach(var matchChild in Descendants<T>(child))yield return matchChild;
            }
        }
    }
}
