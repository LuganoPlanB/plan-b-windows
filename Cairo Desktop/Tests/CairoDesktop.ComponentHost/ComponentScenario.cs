using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using CairoDesktop.Application.Interfaces;
using CairoDesktop.Application.Structs;
using CairoDesktop.Common;
using CairoDesktop.DynamicDesktop;
using CairoDesktop.DynamicDesktop.Services;
using CairoDesktop.MenuBar;
using ManagedShell.ShellFolders;
using WpfApplication = System.Windows.Application;

namespace CairoDesktop.Testing
{
    internal static class ComponentScenario
    {
        private static readonly DateTime Epoch = new DateTime(2025, 1, 2, 12, 0, 0, DateTimeKind.Utc);
        private static readonly Dictionary<string, object> report = new Dictionary<string, object>();
        private static readonly List<object> images = new List<object>();
        private static string stage = "setup";
        private static readonly System.Collections.Concurrent.ConcurrentQueue<object> eventFaults = new System.Collections.Concurrent.ConcurrentQueue<object>();

        internal static int Run(Dictionary<string, string> options)
        {
            try { return RunCore(options); }
            catch (Exception error)
            {
                report["status"] = "failed";
                report["failure"] = Failure(error);
                SaveReport(options);
                WpfApplication.Current?.Shutdown(1);
                return 1;
            }
        }

        private static object Failure(Exception error)
        {
            while (error.InnerException != null) error = error.InnerException;
            MethodBase method = new StackTrace(error, false).GetFrame(0)?.GetMethod();
            string key = (error as ResourceReferenceKeyNotFoundException)?.Key as string;
            if (key != null && !System.Text.RegularExpressions.Regex.IsMatch(key, "^[A-Za-z0-9_.]{1,80}$")) key = null;
            return new { stage, type = error.GetType().FullName, hresult = error.HResult, location = method?.DeclaringType?.FullName + "." + method?.Name, resourceKey = key };
        }

        private static void SaveReport(Dictionary<string, string> options)
        {
            string name = options["component"] + "-" + options["variant"] + "-" + options["load-mode"] + "-" + options["resolution"] + ".json";
            using var stream = new FileStream(Path.Combine(options["output-directory"], name), FileMode.CreateNew);
            JsonSerializer.Serialize(stream, report, new JsonSerializerOptions { WriteIndented = true });
        }

        private static int RunCore(Dictionary<string, string> options)
        {
            string output = Path.GetFullPath(options["output-directory"]);
            Directory.CreateDirectory(output);
            string fixtures = Path.Combine(Environment.GetEnvironmentVariable("RUNNER_TEMP"), "CairoComponents-" + Guid.NewGuid().ToString("N"));
            string[] expected = CreateFixtures(fixtures, 1000);
            stage = "settings";
            string config = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Cairo Desktop", "settings.json");
            if (File.Exists(config)) throw new InvalidOperationException("Existing application profile");
            var settings = new Settings();
            typeof(Settings).GetField("instance", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, settings);
            typeof(Settings).GetField("_isInitializing", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, true);
            settings.DesktopDirectory = fixtures;
            settings.EnableDynamicDesktop = false;
            settings.FoldersOpenDesktopOverlay = false;
            settings.ShowStacksRemovableDrives = false;
            var app = new WpfApplication { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
            app.DispatcherUnhandledException += (_, args) => { eventFaults.Enqueue(Failure(args.Exception)); args.Handled = true; };
            TaskScheduler.UnobservedTaskException += (_, args) =>
            {
                Exception error = args.Exception.GetBaseException();
                eventFaults.Enqueue(new { type = error.GetType().FullName, hresult = error.HResult });
                args.SetObserved();
            };
            stage = "theme-Cairo.xaml";
            app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/CairoDesktop;component/Themes/Cairo.xaml") });
            var area = SystemParameters.WorkArea;
            var window = new Window { Title = "Cairo component check", ShowInTaskbar = false, ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = area.Left + 24, Top = area.Top + 24,
                Width = Math.Min(1100, area.Width - 48), Height = Math.Min(600, area.Height - 48), Background = (Brush)app.Resources["MenuBackgroundGradient"] };
            var grid = new Grid { Margin = new Thickness(12) };
            window.Content = grid;
            ShellFolder folder = null;
            NavigationManager navigation = null;
            System.ComponentModel.PropertyChangedEventHandler navigationHandler = null;
            FrameworkElement component;
            ItemsControl items;
            stage = "construct-" + options["component"];
            if (options["component"] == "DesktopIcons")
            {
                navigation = new NavigationManager();
                navigation.NavigateTo(fixtures);
                if (!SamePath(navigation.CurrentItem.Path, fixtures)) throw new InvalidOperationException("Navigation fixture guard");
                var manager = (DesktopManager)RuntimeHelpers.GetUninitializedObject(typeof(DesktopManager));
                typeof(DesktopManager).GetProperty(nameof(DesktopManager.NavigationManager)).SetValue(manager, navigation);
                var desktop = new DesktopIcons(manager, new NoCommands(), settings);
                typeof(DesktopManager).GetProperty(nameof(DesktopManager.DesktopIconsControl)).SetValue(manager, desktop);
                navigationHandler = (System.ComponentModel.PropertyChangedEventHandler)Delegate.CreateDelegate(typeof(System.ComponentModel.PropertyChangedEventHandler), manager,
                    typeof(DesktopManager).GetMethod("NavigationManager_PropertyChanged", BindingFlags.NonPublic | BindingFlags.Instance));
                navigation.PropertyChanged += navigationHandler;
                component = desktop;
                folder = desktop.Location;
                if (!SamePath(folder.Path, fixtures)) throw new InvalidOperationException("Desktop fixture guard");
                items = (ItemsControl)desktop.FindName("IconsControl");
            }
            else
            {
                folder = new ShellFolder(fixtures, IntPtr.Zero, true, false);
                var stacks = new StacksScroller { DataContext = folder, VerticalAlignment = VerticalAlignment.Top };
                component = stacks;
                items = (ItemsControl)stacks.FindName("Scroller");
            }
            if (options["load-mode"] == "cold") grid.Children.Add(component);
            var inputGaps = new List<double>();
            long previousTick = Stopwatch.GetTimestamp();
            TaskCompletionSource<bool> awaitedTick = null;
            var timer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(10) };
            timer.Tick += (_, _) => { long now = Stopwatch.GetTimestamp(); inputGaps.Add((now - previousTick) * 1000.0 / Stopwatch.Frequency); previousTick = now; awaitedTick?.TrySetResult(true); };
            timer.Start();
            int exit = 1;
            var started = Stopwatch.StartNew();
            report["component"] = options["component"];
            report["variant"] = options["variant"];
            report["loadMode"] = options["load-mode"];
            report["theme"] = "pack://application:,,,/CairoDesktop;component/Themes/Cairo.xaml";
            report["binarySha256"] = new[] { "CairoDesktop.dll", "CairoDesktop.Common.dll", "CairoDesktop.DynamicDesktop.dll", "CairoDesktop.MenuBar.dll", "ManagedShell.ShellFolders.dll" }.ToDictionary(name => name, name => Hash(File.ReadAllBytes(Path.Combine(options["binary-directory"], name))));
            report["inputHash"] = Hash(Encoding.UTF8.GetBytes(string.Join("\n", Directory.GetFiles(fixtures).OrderBy(Path.GetFileName).Select(path => Path.GetFileName(path) + "\t" + File.GetLastWriteTimeUtc(path).Ticks))));
            window.Loaded += async (_, _) =>
            {
                try
                {
                    if (options["load-mode"] == "stable")
                    {
                        stage = "off-tree-population";
                        var populationClock = Stopwatch.StartNew();
                        var source = folder.Files;
                        await WaitFor(() => source.Count == expected.Length && (options["component"] != "DesktopIcons" || items.Items.Count == expected.Length), 90);
                        if (!eventFaults.IsEmpty) throw new InvalidOperationException("Component event fault");
                        report["offTreePopulation"] = new { milliseconds = populationClock.Elapsed.TotalMilliseconds, sourceCount = source.Count, viewCount = options["component"] == "DesktopIcons" ? (int?)items.Items.Count : null, componentLoaded = component.IsLoaded };
                        grid.Children.Add(component);
                    }
                    stage = "ready";
                    var readiness = new List<object>();
                    var readyClock = Stopwatch.StartNew();
                    double nextSample = 0;
                    bool Ready() => items.Items.Count == expected.Length && Find<Icon>(items.ItemContainerGenerator.ContainerFromIndex(0))?.File != null;
                    while (true)
                    {
                        CheckDeadline(readyClock, 90_000, "Component readiness deadline");
                        bool ready = Ready();
                        CheckDeadline(readyClock, 90_000, "Component readiness deadline");
                        if (ready) break;
                        if (!eventFaults.IsEmpty) throw new InvalidOperationException("Component event fault");
                        if (readyClock.Elapsed.TotalSeconds >= nextSample)
                        {
                            if (readiness.Count < 20) readiness.Add(Readiness(folder, component, items, fixtures));
                            report["readinessSamples"] = readiness;
                            report["lastReadiness"] = Readiness(folder, component, items, fixtures);
                            nextSample += 1;
                        }
                        await Task.Delay(100);
                    }
                    report["lastReadiness"] = Readiness(folder, component, items, fixtures);
                    CheckDeadline(readyClock, 90_000, "Component readiness deadline");
                    report["readyMilliseconds"] = started.Elapsed.TotalMilliseconds;
                    window.Activate();
                    AssertOrder(items, expected);
                    ScrollViewer scroll = Find<ScrollViewer>(items) ?? throw new InvalidOperationException("Scroll viewer");
                    bool desktop = options["component"] == "DesktopIcons";
                    stage = "layout";
                    var layout = ReadLayout(items, scroll, desktop);
                    report["layout"] = layout;
                    if (!(bool)layout["horizontal"] || !(bool)layout["labelsInsideIcons"]) throw new InvalidOperationException("Component layout");
                    stage = "refresh";
                    var view = (System.ComponentModel.ICollectionView)items.ItemsSource;
                    view.Refresh();
                    await Task.Delay(100);
                    inputGaps.Clear(); previousTick = Stopwatch.GetTimestamp();
                    var refresh = new List<double>();
                    var inputProbes = new List<object>();
                    report["refreshMilliseconds"] = refresh;
                    report["inputProbes"] = inputProbes;
                    report["inputGapsMilliseconds"] = inputGaps;
                    report["inputObservationDeadlineMilliseconds"] = 30_000;
                    for (int sample = 0; sample < 3; sample++)
                    {
                        var probeReceipt = new Dictionary<string, object> { ["sample"] = sample, ["queuedBeforeRefresh"] = true, ["delivered"] = false, ["timerTickDelivered"] = false };
                        inputProbes.Add(probeReceipt);
                        var inclusiveClock = Stopwatch.StartNew();
                        awaitedTick = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                        var inputProbe = window.Dispatcher.InvokeAsync(() => inclusiveClock.Elapsed.TotalMilliseconds, DispatcherPriority.Input);
                        long start = Stopwatch.GetTimestamp();
                        view.Refresh();
                        refresh.Add((Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency);
                        double inputLatency = await AwaitInput(inputProbe.Task, inclusiveClock);
                        probeReceipt["delivered"] = true;
                        probeReceipt["inclusiveLatencyMilliseconds"] = inputLatency;
                        await AwaitInput(awaitedTick.Task, inclusiveClock);
                        probeReceipt["timerTickDelivered"] = true;
                        awaitedTick = null;
                        AssertOrder(items, expected);
                    }
                    report["inputProbes"] = inputProbes;
                    if (inputProbes.Count != 3) throw new InvalidOperationException("Missing input probe");
                    report["refreshMilliseconds"] = refresh;
                    if (inputGaps.Count == 0) throw new InvalidOperationException("Input observer did not run");
                    report["inputGapCount"] = inputGaps.Count;
                    report["inputGapsMilliseconds"] = inputGaps.ToArray();
                    report["maximumInputGapMilliseconds"] = inputGaps.DefaultIfEmpty(0).Max();
                    stage = "ordered-capture";
                    await Present(window);
                    string orderedPixels = Capture(window, scroll, output, options["component"] + "-" + options["variant"] + "-" + options["load-mode"] + "-ordered-" + options["resolution"] + ".png", int.Parse(options["expected-dpi"], CultureInfo.InvariantCulture), options["resolution"]);
                    stage = "scroll";
                    FrameworkElement tracked = items.ItemContainerGenerator.ContainerFromIndex(3) as FrameworkElement;
                    Point before = tracked.PointToScreen(new Point());
                    double initialOffset = desktop ? scroll.VerticalOffset : scroll.HorizontalOffset;
                    var wheelClock = Stopwatch.StartNew();
                    items.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120) { RoutedEvent = UIElement.PreviewMouseWheelEvent });
                    double nextInputTurn = await AwaitWithin(window.Dispatcher.InvokeAsync(() => wheelClock.Elapsed.TotalMilliseconds, DispatcherPriority.Input).Task,
                        wheelClock, 5_000, "Wheel observation deadline");
                    await WaitForUntil(() => (desktop ? scroll.VerticalOffset : scroll.HorizontalOffset) > initialOffset, wheelClock, 5_000, 10);
                    window.UpdateLayout();
                    tracked = items.ItemContainerGenerator.ContainerFromIndex(3) as FrameworkElement;
                    Point after = tracked.PointToScreen(new Point());
                    double finalOffset = desktop ? scroll.VerticalOffset : scroll.HorizontalOffset;
                    bool moved = finalOffset > initialOffset && (desktop ? after.Y < before.Y : after.X < before.X);
                    CheckDeadline(wheelClock, 5_000, "Wheel observation deadline");
                    double movementMilliseconds = wheelClock.Elapsed.TotalMilliseconds;
                    report["scroll"] = new { axis = desktop ? "vertical" : "horizontal", initialOffset, finalOffset, physicalDeltaX = after.X - before.X, physicalDeltaY = after.Y - before.Y, nextInputTurnMilliseconds = nextInputTurn, movementMilliseconds, moved };
                    if (!moved) throw new InvalidOperationException("Actual scroll movement");
                    AssertOrder(items, expected);
                    await Present(window);
                    string scrolledPixels = Capture(window, scroll, output, options["component"] + "-" + options["variant"] + "-" + options["load-mode"] + "-scrolled-" + options["resolution"] + ".png", int.Parse(options["expected-dpi"], CultureInfo.InvariantCulture), options["resolution"]);
                    report["scrollPixelsChanged"] = orderedPixels != scrolledPixels;
                    if (orderedPixels == scrolledPixels) throw new InvalidOperationException("Stale control-region capture");
                    stage = "reload";
                    object oldSource = items.ItemsSource;
                    object selection = null;
                    if (items is ListView list) { list.SelectedIndex = 3; selection = list.SelectedItem; }
                    grid.Children.Remove(component);
                    await Task.Delay(100);
                    grid.Children.Add(component);
                    await WaitFor(() => component.IsLoaded && items.Items.Count == expected.Length, 10);
                    await Task.Delay(100);
                    ScrollViewer reloadedScroll = Find<ScrollViewer>(items);
                    bool reload = desktop ? ReferenceEquals(oldSource, items.ItemsSource) : ReferenceEquals(selection, ((ListView)items).SelectedItem) && reloadedScroll != null && Math.Abs(reloadedScroll.HorizontalOffset - finalOffset) < 0.01;
                    bool settingsReload = true;
                    if (component is DesktopIcons icons)
                    {
                        settings.DesktopLabelPosition = 1;
                        await Task.Delay(50);
                        settingsReload = ((DockPanel)icons.FindName("panel")).Margin.Left == 0;
                        settings.DesktopLabelPosition = 0;
                    }
                    report["lifecycle"] = new { reload, settingsReload };
                    if (options["variant"] == "after" && (!reload || !settingsReload)) throw new InvalidOperationException("Reload lifecycle");
                    stage = "navigation";
                    string nextRoot = Path.Combine(Environment.GetEnvironmentVariable("RUNNER_TEMP"), "CairoComponents-next-" + Guid.NewGuid().ToString("N"));
                    string[] nextOrder = CreateFixtures(nextRoot, 3);
                    ShellFile obsolete = folder.Files[0];
                    bool rebound, clearedWhileUnloaded = true, borrowedSourceAlive = true, managerNavigation = true, originalOwnedReleased = true;
                    var nextFolder = new ShellFolder(nextRoot, IntPtr.Zero, false, false);
                    try
                    {
                        if (component is StacksScroller stacks)
                        {
                            grid.Children.Remove(stacks);
                            await Task.Delay(100);
                            stacks.DataContext = nextFolder;
                            clearedWhileUnloaded = items.ItemsSource == null && ((ListView)items).SelectedItem == null;
                            grid.Children.Add(stacks);
                        }
                        else ((DesktopIcons)component).Location = nextFolder;
                        await Task.Delay(150);
                        await Task.Run(() => obsolete.Refresh());
                        await Task.Delay(150);
                        rebound = items.Items.Cast<ShellFile>().Select(file => file.Path).SequenceEqual(nextOrder);
                        if (component is DesktopIcons desktopIcons)
                        {
                            desktopIcons.Location = folder;
                            borrowedSourceAlive = nextFolder.Files.Count == 3;
                            bool originalRestored = items.Items.Count == 1000 && !FolderDisposed(folder);
                            desktopIcons.Location = nextFolder;
                            ShellFolder originalOwned = folder;
                            string thirdRoot = Path.Combine(Environment.GetEnvironmentVariable("RUNNER_TEMP"), "CairoComponents-navigation-" + Guid.NewGuid().ToString("N"));
                            string[] thirdOrder = CreateFixtures(thirdRoot, 3);
                            navigation.NavigateTo(thirdRoot);
                            folder = desktopIcons.Location;
                            await WaitFor(() => items.Items.Count == thirdOrder.Length, 10);
                            managerNavigation = items.Items.Cast<ShellFile>().Select(file => file.Path).SequenceEqual(thirdOrder);
                            originalOwnedReleased = originalRestored && FolderDisposed(originalOwned);
                            borrowedSourceAlive &= !FolderDisposed(nextFolder) && nextFolder.Files.Count == 3;
                            if (!FolderDisposed(nextFolder))
                                using (var usable = new ShellFile(nextFolder, nextOrder[0])) borrowedSourceAlive &= usable.Path == nextOrder[0];
                            if (!FolderDisposed(originalOwned)) originalOwned.Dispose();
                        }
                        else ((StacksScroller)component).DataContext = null;
                    }
                    finally { if (!FolderDisposed(nextFolder)) nextFolder.Dispose(); }
                    report["navigation"] = new { rebound, clearedWhileUnloaded, borrowedSourceAlive, managerNavigation, originalOwnedReleased, obsoleteNotificationSent = true };
                    if (options["variant"] == "after" && (!rebound || !clearedWhileUnloaded || !borrowedSourceAlive || !managerNavigation || !originalOwnedReleased)) throw new InvalidOperationException("Navigation lifecycle");
                    if (!eventFaults.IsEmpty) throw new InvalidOperationException("Component event fault");
                    report["status"] = "passed";
                    exit = 0;
                }
                catch (Exception error) { report["status"] = "failed"; report["failure"] = Failure(error); }
                finally
                {
                    timer.Stop();
                    if (!report.ContainsKey("inputGapCount")) report["inputGapCount"] = inputGaps.Count;
                    if (!report.ContainsKey("maximumInputGapMilliseconds")) report["maximumInputGapMilliseconds"] = inputGaps.DefaultIfEmpty(0).Max();
                    report["sceneInputGapCount"] = inputGaps.Count;
                    report["sceneMaximumInputGapMilliseconds"] = inputGaps.DefaultIfEmpty(0).Max();
                    grid.Children.Clear();
                    (component as IDisposable)?.Dispose();
                    if (!FolderDisposed(folder)) folder.Dispose();
                    if (navigationHandler != null) navigation.PropertyChanged -= navigationHandler;
                    navigation?.Dispose();
                    report["images"] = images;
                    report["eventFaults"] = eventFaults.ToArray();
                    report["completedUtc"] = DateTime.UtcNow;
                    SaveReport(options);
                    window.Close();
                    app.Shutdown(exit);
                }
            };
            app.Run(window);
            return exit;
        }

        private static string[] CreateFixtures(string root, int count)
        {
            Directory.CreateDirectory(root);
            var random = new Random(314159 + count);
            var paths = new List<string>();
            for (int index = 0; index < count; index++)
            {
                string path = Path.Combine(root, "file" + index.ToString("D4", CultureInfo.InvariantCulture) + ".txt");
                using (var stream = new FileStream(path, FileMode.CreateNew)) stream.WriteByte(1);
                File.SetLastWriteTimeUtc(path, Epoch.AddSeconds(random.Next(count / 4)));
                paths.Add(path);
            }
            return paths.OrderByDescending(File.GetLastWriteTimeUtc).ThenBy(Path.GetFileName, StringComparer.InvariantCultureIgnoreCase).ToArray();
        }

        private static void AssertOrder(ItemsControl items, string[] expected)
        {
            if (!items.Items.Cast<ShellFile>().Select(file => file.Path).SequenceEqual(expected)) throw new InvalidOperationException("Exact displayed order");
        }

        private static bool FolderDisposed(ShellFolder folder)
        {
            return (bool)typeof(ShellFolder).GetField("_isDisposed", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(folder);
        }

        private static bool SamePath(string first, string second)
        {
            return !string.IsNullOrEmpty(first) && string.Equals(Path.GetFullPath(first).TrimEnd(Path.DirectorySeparatorChar), Path.GetFullPath(second).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);
        }

        private static object Readiness(ShellFolder folder, FrameworkElement component, ItemsControl items, string fixtures)
        {
            DependencyObject container = items.ItemContainerGenerator.ContainerFromIndex(0);
            Icon icon = Find<Icon>(container);
            return new { elapsedUtc = DateTime.UtcNow, folderMatchesFixtures = SamePath(folder.Path, fixtures), folder.IsFileSystem, folder.IsDesktop,
                folderLoaded = folder.GetType().GetProperty("Loaded")?.GetValue(folder), sourceCount = folder.Files.Count, itemsCount = items.Items.Count,
                viewCount = (items.ItemsSource as System.Windows.Data.CollectionView)?.Count, generator = items.ItemContainerGenerator.Status.ToString(),
                componentLoaded = component.IsLoaded, componentVisible = component.IsVisible, componentWidth = component.ActualWidth, componentHeight = component.ActualHeight,
                itemsLoaded = items.IsLoaded, itemsVisible = items.IsVisible, itemsWidth = items.ActualWidth, itemsHeight = items.ActualHeight,
                containerPresent = container != null, iconPresent = icon != null, iconLoaded = icon?.IsLoaded, filePresent = icon?.File != null,
                synchronizationContext = SynchronizationContext.Current?.GetType().FullName, apartment = Thread.CurrentThread.GetApartmentState().ToString(), eventFaultCount = eventFaults.Count };
        }

        private static Dictionary<string, object> ReadLayout(ItemsControl items, ScrollViewer scroll, bool desktop)
        {
            var panel = desktop ? (Panel)Find<WrapPanel>(items) : Find<System.Windows.Controls.VirtualizingStackPanel>(items);
            bool horizontal = desktop ? ((WrapPanel)panel).Orientation == Orientation.Horizontal : ((VirtualizingStackPanel)panel).Orientation == Orientation.Horizontal;
            horizontal &= panel.FlowDirection == FlowDirection.LeftToRight;
            var rows = new List<object>();
            var points = new List<Point>();
            bool labelsInside = true;
            for (int index = 0; index < Math.Min(40, items.Items.Count); index++)
            {
                if (!(items.ItemContainerGenerator.ContainerFromIndex(index) is FrameworkElement container)) continue;
                Icon icon = Find<Icon>(container);
                if (icon?.File == null) continue;
                Point point = icon.PointToScreen(new Point());
                points.Add(point);
                var label = (TextBlock)icon.FindName("txtFilename");
                Rect bounds = label.TransformToAncestor(icon).TransformBounds(new Rect(0, 0, label.ActualWidth, label.ActualHeight));
                labelsInside &= bounds.Left >= -0.5 && bounds.Top >= -0.5 && bounds.Right <= icon.ActualWidth + 0.5 && bounds.Bottom <= icon.ActualHeight + 0.5;
                rows.Add(new { index, name = Path.GetFileName(icon.File.Path), x = point.X, y = point.Y, width = icon.ActualWidth, height = icon.ActualHeight });
            }
            horizontal &= points.Count >= 2 && points[1].X > points[0].X && Math.Abs(points[1].Y - points[0].Y) < 1;
            return new Dictionary<string, object> { ["horizontal"] = horizontal, ["labelsInsideIcons"] = labelsInside, ["rows"] = rows, ["viewportWidth"] = scroll.ActualWidth, ["viewportHeight"] = scroll.ActualHeight };
        }

        private static T Find<T>(DependencyObject root) where T : DependencyObject
        {
            if (root == null) return null;
            if (root is T found) return found;
            for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
            {
                T child = Find<T>(VisualTreeHelper.GetChild(root, index));
                if (child != null) return child;
            }
            return null;
        }

        private static Task WaitFor(Func<bool> condition, int seconds, int interval = 100)
        {
            return WaitForUntil(condition, Stopwatch.StartNew(), seconds * 1000.0, interval);
        }

        private static async Task WaitForUntil(Func<bool> condition, Stopwatch elapsed, double milliseconds, int interval)
        {
            while (true)
            {
                CheckDeadline(elapsed, milliseconds, "Condition deadline");
                bool ready = condition();
                CheckDeadline(elapsed, milliseconds, "Condition deadline");
                if (ready) return;
                await Task.Delay(interval);
            }
        }

        private static void CheckDeadline(Stopwatch clock, double milliseconds, string message)
        {
            if (clock.Elapsed.TotalMilliseconds >= milliseconds) throw new TimeoutException(message);
        }

        private static Task<T> AwaitInput<T>(Task<T> operation, Stopwatch clock)
        {
            return AwaitWithin(operation, clock, 30_000, "Input observation deadline");
        }

        private static async Task<T> AwaitWithin<T>(Task<T> operation, Stopwatch clock, double milliseconds, string message)
        {
            double remaining = milliseconds - clock.Elapsed.TotalMilliseconds;
            if (remaining <= 0 || await Task.WhenAny(operation, Task.Delay(TimeSpan.FromMilliseconds(remaining))) != operation) throw new TimeoutException(message);
            T result = await operation;
            CheckDeadline(clock, milliseconds, message);
            return result;
        }

        internal static async Task Present(Window window)
        {
            var clock = Stopwatch.StartNew();
            int count = 0;
            TimeSpan previous = TimeSpan.MinValue;
            var frames = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            EventHandler rendering = (_, args) =>
            {
                TimeSpan time = ((RenderingEventArgs)args).RenderingTime;
                if (time == previous) return;
                previous = time;
                if (++count >= 3) frames.TrySetResult(true);
            };
            CompositionTarget.Rendering += rendering;
            try
            {
                window.UpdateLayout();
                window.InvalidateVisual();
                if (await Task.WhenAny(frames.Task, Task.Delay(10_000)) != frames.Task) throw new TimeoutException("Composition frames");
            }
            finally { CompositionTarget.Rendering -= rendering; }
            var idle = window.Dispatcher.InvokeAsync(() => window.UpdateLayout(), DispatcherPriority.ApplicationIdle);
            double remaining = 10_000 - clock.Elapsed.TotalMilliseconds;
            if (remaining <= 0 || await Task.WhenAny(idle.Task, Task.Delay(TimeSpan.FromMilliseconds(remaining))) != idle.Task) throw new TimeoutException("Composition idle");
            if (HostedDesktopNative.DwmFlush() != 0 || clock.ElapsedMilliseconds > 10_000) throw new InvalidOperationException("Compositor presentation");
        }

        internal static IReadOnlyList<object> Captures => images.AsReadOnly();

        internal static string Capture(Window window, FrameworkElement control, string output, string name, int dpi, string resolution)
        {
            IntPtr handle = new WindowInteropHelper(window).Handle;
            if (!eventFaults.IsEmpty) throw new InvalidOperationException("Component event fault");
            if (HostedDesktopNative.GetDpiForWindow(handle) != dpi || !HostedDesktopNative.TaskbarUnoccluded() || !HostedDesktopNative.WindowUnoccluded(handle)) throw new InvalidOperationException("Unoccluded component capture");
            var mode = HostedDesktopNative.Current();
            if (mode.w + "x" + mode.h != resolution) throw new InvalidOperationException("Physical resolution");
            IntPtr awareness = HostedDesktopNative.SetThreadDpiAwarenessContext(new IntPtr(-4));
            if (awareness == IntPtr.Zero) throw new InvalidOperationException("Capture awareness");
            string controlPixels;
            System.Drawing.Rectangle region;
            try
            {
                using var bitmap = new System.Drawing.Bitmap((int)mode.w, (int)mode.h);
                using (var graphics = System.Drawing.Graphics.FromImage(bitmap))
                    graphics.CopyFromScreen(0, 0, 0, 0, new System.Drawing.Size((int)mode.w, (int)mode.h), System.Drawing.CopyPixelOperation.SourceCopy);
                Point start = control.PointToScreen(new Point());
                Point end = control.PointToScreen(new Point(control.ActualWidth, control.ActualHeight));
                region = System.Drawing.Rectangle.Intersect(new System.Drawing.Rectangle(0, 0, (int)mode.w, (int)mode.h), System.Drawing.Rectangle.FromLTRB((int)Math.Floor(start.X), (int)Math.Floor(start.Y), (int)Math.Ceiling(end.X), (int)Math.Ceiling(end.Y)));
                if (region.Width <= 0 || region.Height <= 0) throw new InvalidOperationException("Empty control capture region");
                var pixels = bitmap.LockBits(region, System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                try
                {
                    using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    byte[] row = new byte[region.Width * 4];
                    for (int y = 0; y < region.Height; y++)
                    {
                        System.Runtime.InteropServices.Marshal.Copy(IntPtr.Add(pixels.Scan0, y * pixels.Stride), row, 0, row.Length);
                        digest.AppendData(row);
                    }
                    controlPixels = Convert.ToHexString(digest.GetHashAndReset());
                }
                finally { bitmap.UnlockBits(pixels); }
                using var stream = new FileStream(Path.Combine(output, name), FileMode.CreateNew);
                bitmap.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
            }
            finally { HostedDesktopNative.SetThreadDpiAwarenessContext(awareness); }
            images.Add(new { path = name, sha256 = Hash(File.ReadAllBytes(Path.Combine(output, name))), width = mode.w, height = mode.h, controlRegion = new { region.X, region.Y, region.Width, region.Height }, controlPixelsSha256 = controlPixels, taskbarUnoccluded = true, hostUnoccluded = true });
            return controlPixels;
        }

        private static string Hash(byte[] bytes) { return Convert.ToHexString(SHA256.HashData(bytes)); }

        private sealed class NoCommands : ICommandService
        {
            public IReadOnlyCollection<ICairoCommandInfo> Commands => Array.Empty<ICairoCommandInfo>();
            public event EventHandler<CommandInvokedEventArgs> CommandInvoked { add { } remove { } }
            public bool InvokeCommand(string identifier, params (string name, object value)[] parameters) { throw new InvalidOperationException("Commands disabled in component host"); }
            public void Start() { }
            public void Dispose() { }
        }
    }
}
