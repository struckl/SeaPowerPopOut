using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Noesis;
using Noesis.Interactivity;
using SeaPower;
using SeapowerUI;
using UnityEngine;
using ContextMenu = Noesis.ContextMenu;
using GameWindow = SeapowerUI.Window;

namespace SeaPowerPopOut;

/// <summary>
/// The pop-out screen: a second Noesis view that draws into a picture of its own, never onto a monitor; each window
/// on it is shown in a desktop window of its own (<see cref="FloatingBoard"/>), so it moves like any Windows window.
/// <para>Its root carries a second instance of the game's own <see cref="WindowHost"/> and the main game view's
/// resources, so a window's content (FormationManagerViewModel, EventLogViewModel, UnitStatusViewModel ...) renders
/// over there with the game's own templates, title bar, dragging and resizing. Popping a window out only moves its
/// content object from the main host's <c>Windows</c> to ours; its close button routes to our host and the main
/// host is patched to know about it (see <see cref="Patches"/>).</para>
/// <para>The screen is created the first time a window pops out in a mission and thrown away when the mission unloads.</para>
/// </summary>
[DefaultExecutionOrder(10000)]   // LateUpdate after the NoesisViews: the floating windows show this frame's picture
internal sealed partial class PopOutScreen : RigHost
{
    internal static PopOutScreen Instance => (PopOutScreen)Rig.Mod.Host;

    // The map stays on the main screen: it leans on its layout, and the game has its own option to put it on another
    // monitor. The World View (its 3D inset) may pop out, except where WorldViewOut says no.
    private static bool StaysHome(string kind) =>
        kind == SmartWindows.GameWindows.MapViewModel || (WorldViewOut.IsWorldView(kind) && !WorldViewOut.Allowed);

    // The World View the game just put on the main screen, already queued to move over.
    private object worldViewQueued;

    private const float SaveInterval = 3f;
    private const int UpdateErrorsLogged = 3;          // the floating windows update every frame: an error is not logged each time
    private const float FrameWidth = 5f;          // resize border around popped-out windows (window units)

    private static readonly MethodInfo CreateView = AccessTools.Method(typeof(NoesisView), "CreateView", new[] { typeof(FrameworkElement) });
    private static readonly MethodInfo SetCurrentHost = AccessTools.PropertySetter(typeof(WindowHostManager), nameof(WindowHostManager.CurrentHost));

    private const string RootXaml = @"
<local:ScalableUserControl
    xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
    xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
    xmlns:i='http://schemas.microsoft.com/expression/2010/interactivity'
    xmlns:local='clr-namespace:SeapowerUI'>
    <i:Interaction.Behaviors>
        <local:WindowHost x:Name='PopOutHost' />
    </i:Interaction.Behaviors>
    <Grid>
        <Grid>
            <Grid.LayoutTransform>
                <ScaleTransform x:Name='Scale' ScaleX='1' ScaleY='1' />
            </Grid.LayoutTransform>
            <ItemsControl x:Name='Items' ItemsSource='{Binding ElementName=PopOutHost, Path=Windows}'>
                <ItemsControl.ItemsPanel>
                    <ItemsPanelTemplate>
                        <Grid />
                    </ItemsPanelTemplate>
                </ItemsControl.ItemsPanel>
                <ItemsControl.ItemTemplate>
                    <DataTemplate>
                        <ContentControl Content='{Binding}' HorizontalAlignment='Stretch' VerticalAlignment='Stretch' />
                    </DataTemplate>
                </ItemsControl.ItemTemplate>
            </ItemsControl>
            <Canvas x:Name='MenuCanvas' />
        </Grid>
    </Grid>
</local:ScalableUserControl>";

    // The mission's main game view and its window host.
    private MainGameView mainView;
    private WindowHost mainHost;

    // The pop-out screen, while open.
    private MainGameView builtFor;
    private GameObject screen;
    private ScalableUserControl root;
    private WindowHost host;
    private ScaleTransform scale;
    private float appliedScale;
    private FloatingBoard board;
    private readonly ScreenCutOut cutOut = new ScreenCutOut();
    private static bool overlayHooks;
    private int updateErrors;

    private UnitMenuCopy unitMenu;

    private readonly Queue<Action> deferred = new Queue<Action>();
    private float nextSave;

    // Stage two of the patches (see Patches) goes in once the game's first window host exists; the Smart Windows hooks follow.
    private Harmony smartHarmony;

    // Until the game's first window host exists.
    protected override float HookPollSeconds => 0.5f;

    protected override void Tick()
    {
        SmartWindows.SmartFeatures.Update();
        if (smartHarmony == null && Rig.Hooks.IsActive(Patches.WindowsFeature))
            ApplySmartHooks();
        CheckHotkeys();
        board?.FollowMouse();
        FoldAtEdges();
        while (deferred.Count > 0)
        {
            try { deferred.Dequeue()(); }
            catch (Exception ex) { Rig.Log.Error($"{ex}"); }
        }
        if (host != null)
        {
            try
            {
                unitMenu?.Return();
                // Unity sees only clicks on the game's own window: one there closes the unit menu of the pop-out screen.
                if (Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1) || Input.GetMouseButtonDown(2))
                    unitMenu?.CloseOnClick(onFloating: false);
                UpdateScreen(force: false);
            }
            catch (Exception ex) { Rig.Log.Error($"screen update: {ex.Message}"); }
        }
        // Not in the middle of a drag: writing the file would make it stutter.
        if (Time.unscaledTime >= nextSave && !(board?.Busy ?? false))
        {
            nextSave = Time.unscaledTime + SaveInterval;
            Layout.Save();
        }
    }

    private void LateUpdate()
    {
        if (host == null || board == null)
        {
            WorldViewOut.Update(null);
            return;
        }
        try
        {
            board.Update(cutOut.Current(), cutOut.Overlays());
            board.KeepOnTop(Settings.OnTop.Value);
            WorldViewOut.Update(board);
        }
        catch (Exception ex)
        {
            if (updateErrors++ < UpdateErrorsLogged)
                Rig.Log.Error($"floating windows: {ex}");
        }
    }

    /// <summary>
    /// The game closes (RigHost calls this from OnApplicationQuit, before any OnDestroy): the pop-out screen goes now, while
    /// every Noesis view is still alive. The game's GameMain.OnDestroy (the mission-end hook) used to tear the screen down later,
    /// in the middle of the shutdown, when Noesis was being taken apart already - an access violation in Noesis.dll on quit
    /// (Keel report #6).
    /// </summary>
    protected override void Teardown()
    {
        Layout.Save();
        SmartWindows.SmartFeatures.Save();
        if (host != null)
            TearDownScreen();
        mainView = null;
        mainHost = null;
    }

    private void ApplySmartHooks()
    {
        smartHarmony = new Harmony(Plugin.Guid);
        SmartWindows.SmartFeatures.Apply(smartHarmony);

        // Listed here rather than at plugin load, where Unity reported only the game's monitor.
        List<Native.RECT> areas = Win32Window.WorkAreas();
        for (int i = 0; i < areas.Count; i++)
            Rig.Log.Info($"Monitor {i + 1}: work area {areas[i]}" + (i == 0 ? " (game)" : ""));
        Rig.Log.Info("Window hooks in place.");
    }

    protected override void OnMissionReady()
    {
        try
        {
            // A screen left over from another mission goes; one opened while this mission's UI was loading stays.
            if (host != null && !ReferenceEquals(builtFor, MainGameView.Instance))
                TearDownScreen();
            if (MainHost == null)
            {
                Rig.Log.Warn("The main screen's window host wasn't found - pop-out is off for this mission.");
                return;
            }
            // Windows the game opened while the mission UI was loading (the formation manager, if it starts open)
            // went to the main screen; the ones remembered as popped out move over once the mission runs.
            deferred.Enqueue(() =>
            {
                if (MainHost == null)
                    return;
                foreach (object content in MainHost.Windows.Where(w => Layout.IsPopped(Kind(w)) && !StaysHome(Kind(w))).ToList())
                    Move(content, toPopOut: true, remember: false);
            });
        }
        catch (Exception ex)
        {
            Rig.Log.Error($"mission start: {ex}");
        }
    }

    protected override void OnMissionEnded()
    {
        try
        {
            Layout.Save();
            TearDownScreen();
            mainView = null;
            mainHost = null;
        }
        catch (Exception ex)
        {
            Rig.Log.Error($"mission end: {ex}");
        }
    }

    /// <summary>The main game view's own window host; re-resolved whenever the game builds a new main view.</summary>
    private WindowHost MainHost
    {
        get
        {
            MainGameView current = MainGameView.Instance;
            if (!ReferenceEquals(current, mainView))
            {
                mainView = current;
                mainHost = current == null ? null : FindHost(current);
            }
            return mainHost;
        }
    }

    /// <summary>A window is opening in <paramref name="opening"/>. False = we took it (the game skips its own code).</summary>
    internal bool HostOpening(WindowHost opening, object content)
    {
        try
        {
            if (content == null || ReferenceEquals(opening, host) || !ReferenceEquals(opening, MainHost))
                return true;
            if (host != null && host.Windows.Contains(content))
                return false;                         // already open on the pop-out screen
            string kind = Kind(content);
            if (!Layout.IsPopped(kind) || StaysHome(kind) || !Open())
                return true;
            CopyNewResources();
            AddTo(host, content);
            WindowHostCommands.CloseWindowCommand.UpdateCanExecute();
            Rig.Log.Debug($"{kind} opened on the pop-out screen");
            return false;
        }
        catch (Exception ex)
        {
            Rig.Log.Error($"open window: {ex}");
            return true;
        }
    }

    /// <summary>The main host is asked whether it can close <paramref name="content"/>: yes, if it's popped out.</summary>
    internal bool HoldsFor(WindowHost asked, object content) =>
        content != null && host != null && ReferenceEquals(asked, MainHost) && host.Windows.Contains(content);

    /// <summary>The main host is told to close <paramref name="content"/> (its bottom-bar toggle was clicked).</summary>
    internal bool HostClosing(WindowHost closing, object content)
    {
        try
        {
            if (!HoldsFor(closing, content))
                return true;
            host.Windows.Remove(content);
            (content as IDisposeOnClose)?.Dispose();
            WindowHostCommands.CloseWindowCommand.UpdateCanExecute();
            return false;
        }
        catch (Exception ex)
        {
            Rig.Log.Error($"close window: {ex}");
            return true;
        }
    }

    /// <summary>The pop-out screen holds this window's content.</summary>
    internal bool HoldsPopped(object content) => host != null && host.Windows.Contains(content);

    /// <summary>The game stopped showing a popped-out window it manages itself (the World View): it leaves our screen.</summary>
    internal void DropPopped(object content)
    {
        host.Windows.Remove(content);
        WindowHostCommands.CloseWindowCommand.UpdateCanExecute();
        Rig.Log.Debug($"{Kind(content)} closed by the game on the pop-out screen");
    }

    /// <summary>
    /// A window the game put on the main screen by itself (the World View) that is remembered as popped out moves over,
    /// once the click or frame that added it is done.
    /// </summary>
    internal void PopOutFromMain(object content)
    {
        if (ReferenceEquals(worldViewQueued, content) || MainHost == null || !MainHost.Windows.Contains(content))
            return;
        worldViewQueued = content;
        deferred.Enqueue(() =>
        {
            worldViewQueued = null;
            Move(content, toPopOut: true, remember: false);
        });
    }

    /// <summary>True unless the window's content lives on the pop-out screen (where <see cref="Layout"/> places it).</summary>
    internal bool OnMainScreen(GameWindow window) => host == null || !host.Windows.Contains(ItemOf(window));

    /// <summary>
    /// The item a window stands for in its host's Windows list. Most game windows carry it as their DataContext; the
    /// World View's window carries the game's main view model instead, and its item sits on the content holder the host
    /// made for it, a few levels up.
    /// </summary>
    internal object ItemOf(GameWindow window)
    {
        object context = window.DataContext;
        if (InAHost(context))
            return context;
        int budget = 12;
        for (DependencyObject d = VisualTreeHelper.GetParent(window); d != null && budget-- > 0; d = VisualTreeHelper.GetParent(d))
        {
            object held = d is ContentPresenter presenter ? presenter.Content : d is ContentControl control ? control.Content : null;
            if (held != null && InAHost(held))
                return held;
        }
        return context;
    }

    private bool InAHost(object item) =>
        item != null && ((host != null && host.Windows.Contains(item)) || (MainHost != null && MainHost.Windows.Contains(item)));

    /// <summary>
    /// A window finished loading on either screen. Windows of the main host get a pop-out button, windows on the
    /// pop-out screen a pop-in button, their remembered place and size, and no size limit.
    /// </summary>
    internal void Decorate(GameWindow window)
    {
        try
        {
            CornerResize.Attach(window);
            object content = ItemOf(window);
            if (content == null || !TopLevel(window))
                return;
            if (StaysHome(Kind(content)))
            {
                if (WorldViewOut.IsWorldView(Kind(content)))
                    Rig.Log.Info($"World View stays on the main screen ({WorldViewOut.WhyHome()}).");
                return;
            }
            // A window's content sits in exactly one of the two hosts (Move takes it out of one before adding it to
            // the other), so membership says which screen the window is on.
            bool popped = host != null && host.Windows.Contains(content);
            if (!popped && (MainHost == null || !MainHost.Windows.Contains(content)))
                return;                               // not one of the host's windows (a dialog of some other view)

            AddButton(window, popped);
            AddEntries(window, popped);
            if (WorldViewOut.IsWorldView(Kind(content)))
                Rig.Log.Info(popped ? "World View loaded on the pop-out screen." : "World View: pop-out entry added.");
            if (!popped)
                HookDragOut(window);
            else
            {
                Place(window, Kind(content));
                Track(window);
                LayoutMenu.AddButton(window, LoadLayout, SaveLayout, HasLayout);
                // A loading window hands the game's window commands its own keyboard; the main screen's is meant.
                if (mainView != null)
                    GameWindow.CloseWindowCommand.Keyboard = mainView.Keyboard;
            }
        }
        catch (Exception ex)
        {
            Rig.Log.Error($"window decoration: {ex}");
        }
    }

    // A box with an arrow leaving it (pop out) or coming back into it (pop in).
    private const string OutIcon = SmartWindows.TitleMenu.Mark;
    private const string InIcon = "M1,4 L1,11 L8,11 L8,8 M11,1 L5,7 M5,3 L5,7 L9,7";

    private void AddButton(GameWindow window, bool popped)
    {
        string label = popped ? "Back to the main screen" : "Pop out into a window of its own";
        SmartWindows.TitleMenu.Set(window, "popout", 0, label, popped ? InIcon : OutIcon, anchor =>
        {
            object content = ItemOf(window);
            // Not while the click is still being routed through the window that's about to be unloaded.
            deferred.Enqueue(() => Move(content, toPopOut: !popped, remember: true));
        });
    }

    /// <summary>Moves a window's content between the main host and ours; the window is rebuilt on the other screen.</summary>
    private void Move(object content, bool toPopOut, bool remember)
    {
        if (content == null)
            return;
        if (toPopOut && !Open())
            return;
        WindowHost from = toPopOut ? MainHost : host;
        WindowHost to = toPopOut ? host : MainHost;
        if (from == null || to == null)
            return;
        int index = from.Windows.IndexOf(content);
        if (index < 0)
        {
            Rig.Log.Warn($"{Kind(content)} was not found on the {(toPopOut ? "main" : "pop-out")} screen - it stays where it is.");
            return;
        }
        from.Windows.RemoveAt(index);
        if (toPopOut)
            CopyNewResources();
        AddTo(to, content);
        string kind = Kind(content);
        if (remember)
            Layout.SetPopped(kind, toPopOut);
        WindowHostCommands.CloseWindowCommand.UpdateCanExecute();
        Rig.Log.Info(toPopOut ? $"{kind} popped out" : $"{kind} back on the main screen");
    }

    private static void AddTo(WindowHost target, object content)
    {
        if (content is IHostedAtBack)
            target.Windows.Insert(0, content);
        else
            target.Windows.Add(content);
    }

    private void Place(GameWindow window, string kind)
    {
        if (Settings.UnlimitedSize.Value)
        {
            window.MaxWidth = float.PositiveInfinity;
            window.MaxHeight = float.PositiveInfinity;
        }
        // The resize border lies outside the window; it shows as a thin frame.
        if (window.ResizeHandleWidth > FrameWidth)
            window.ResizeHandleWidth = FrameWidth;
        // Its place in the picture is the board's: anchors to the bottom right (unit status) must not move it.
        GameMouse.MarkUserPositioned?.Invoke(window, null);
        SmartWindows.HostArea.ReleaseAnchors(window);
        if (Layout.TryGetPlacement(kind, out SmartWindows.SavedLayout p))
        {
            // A size is only remembered once it was resized, also for windows that size themselves (formation
            // manager): then it is the player's.
            if (!float.IsNaN(p.W)) window.Width = p.W;
            if (!float.IsNaN(p.H)) window.Height = p.H;
        }
        window.SizeChanged += (sender, args) => Remember(window);
    }

    private static void Remember(GameWindow window)
    {
        object content = Instance?.ItemOf(window) ?? window.DataContext;
        if (content == null || window.Maximized || (Instance?.board?.IsMaximized(window) ?? false))
            return;
        Layout.SetPlacement(Kind(content), new SmartWindows.SavedLayout
        {
            X = float.NaN,
            Y = float.NaN,
            W = float.IsNaN(window.Width) ? float.NaN : window.Width,
            H = float.IsNaN(window.Height) ? float.NaN : window.Height,
        });
    }

    private bool Open()
    {
        if (host != null)
            return true;
        if (Mod.Quitting)
            return false;
        if (MainHost == null)
            return false;
        try
        {
            BuildRoot();
            BuildView();
            // Our host and view grabbed the game's window commands for their own keyboard; give it back.
            WindowHostCommands.OpenWindowCommand.Keyboard = mainView.Keyboard;
            WindowHostCommands.CloseWindowCommand.Keyboard = mainView.Keyboard;
            UpdateScreen(force: true);
            LogOpened();
            return true;
        }
        catch (Exception ex)
        {
            Rig.Log.Error($"Could not open the pop-out screen: {ex}");
            TearDownScreen();
            return false;
        }
    }

    /// <summary>The screen's XAML root: our window host, the scaled layer of the windows and the unit menu.</summary>
    private void BuildRoot()
    {
        root = (ScalableUserControl)Noesis.GUI.ParseXaml(RootXaml);
        host = FindHost(root);
        if (host == null)
            throw new InvalidOperationException("pop-out window host missing");
        // WindowHost's constructor makes itself the game's "current" host; the game means the main one by that.
        SetCurrentHost?.Invoke(Singleton<WindowHostManager>.Instance, new object[] { mainHost });
        scale = (ScaleTransform)root.FindName("Scale");
        root.PreviewMouseRightButtonDown += (sender, args) => unitMenu?.Lend();
        root.PreviewMouseRightButtonUp += (sender, args) => unitMenu?.Lend();
        root.GotMouseCapture += OnCapture;
        HookOverlays();
        root.Resources = ScreenResources.Flatten(mainView.Resources);
        root.DataContext = mainView.DataContext;
        builtFor = mainView;
        unitMenu = UnitMenuCopy.Build(mainView, (Noesis.Canvas)root.FindName("MenuCanvas"));
    }

    /// <summary>
    /// A NoesisView of the root that draws into the board's picture instead of onto a monitor; the mouse comes from
    /// the floating windows, the keyboard stays with the game's own view.
    /// </summary>
    private void BuildView()
    {
        screen = new GameObject("SeaPowerPopOut screen");
        UnityEngine.Object.DontDestroyOnLoad(screen);
        board = new FloatingBoard(root, (ItemsControl)root.FindName("Items"), () => unitMenu?.CloseOnClick(onFloating: true));
        var view = screen.AddComponent<NoesisView>();
        view.UseRealTimeClock = true;             // windows keep animating while the game is paused
        view.EnableMouse = false;
        view.EnableKeyboard = false;
        view.EnableTouch = false;
        if (DM._noesisView != null)
            view.DPIScale = DM._noesisView.DPIScale;
        view.Texture = board.Texture;
        CreateView.Invoke(view, new object[] { root });
        board.View = view;
    }

    private static void LogOpened()
    {
        Rig.Log.Info($"Pop-out screen open: windows float on the desktop, first on monitor {DefaultMonitor() + 1}.");
    }

    private void UpdateScreen(bool force)
    {
        ApplyScale(force);
        if (mainView != null && !ReferenceEquals(root.DataContext, mainView.DataContext))
            root.DataContext = mainView.DataContext;
    }

    /// <summary>Index (Windows' order, the game's first) of the monitor windows open on before they were moved.</summary>
    private static int DefaultMonitor()
    {
        int count = Win32Window.WorkAreas().Count;
        int monitor = UnityEngine.Mathf.RoundToInt(Settings.Monitor.Value);
        int wanted = monitor <= 0 ? 1 : monitor - 1;
        return Mathf.Clamp(wanted, 0, count - 1);
    }

    /// <summary>
    /// The game scales its UI by the screen's height. Same here, by the short side of the monitor windows open on, so
    /// a portrait monitor gets the size a landscape one of that resolution would (by its long side the windows would
    /// come out huge).
    /// </summary>
    private void ApplyScale(bool force)
    {
        Native.RECT area = Win32Window.WorkAreas()[DefaultMonitor()];
        int shortSide = Mathf.Max(1, Mathf.Min(area.Width, area.Height));
        float s = SmartWindows.HostArea.UiScale(shortSide) * Settings.Scale.Value;
        if (!force && Mathf.Abs(s - appliedScale) <= 0.001f)
            return;
        scale.ScaleX = s;
        scale.ScaleY = s;
        board.Scale = s;
        board.SetBaseMonitor(area);
        appliedScale = s;
    }

    /// <summary>
    /// Over a floating window the mouse belongs to the UI, not to the map or the world under it; over the 3D picture of
    /// the popped-out World View it belongs to the world.
    /// </summary>
    internal void ClaimMouse(MouseControlState state)
    {
        if (board == null)
            return;
        try
        {
            if (WorldViewOut.Active)
                GameMouse.GiveToWorld(state);
            else if (board.Owns(Native.OwnWindowUnderCursor()))
                GameMouse.ClaimForUi(state);
        }
        catch (Exception ex)
        {
            Rig.Log.Debug($"mouse: {ex.Message}");
        }
    }

    private void TearDownScreen()
    {
        deferred.Clear();
        worldViewQueued = null;
        WorldViewOut.Reset();
        try
        {
            unitMenu?.Return();
            host?.Windows.Clear();
            board?.Clear();
        }
        catch (Exception ex)
        {
            Rig.Log.Debug($"teardown: {ex.Message}");
        }
        if (screen != null)
            Destroy(screen);
        unitMenu = null;
        board = null;
        cutOut.Clear();
        builtFor = null;
        screen = null;
        root = null;
        host = null;
        scale = null;
        appliedScale = 0f;
        WindowHostCommands.CloseWindowCommand.UpdateCanExecute();
    }

    /// <summary>A window on the pop-out screen gets a floating window of its own.</summary>
    private void Track(GameWindow window) => cutOut.Track(window);

    /// <summary>
    /// Tooltips and context menus open in popups of their own, which may reach past the window: while open they are
    /// part of the cut-out. Class handlers are for good, so registered once per game.
    /// </summary>
    private static void HookOverlays()
    {
        if (overlayHooks)
            return;
        overlayHooks = true;
        try
        {
            var opened = new RoutedEventHandler((sender, args) => Instance?.OverlayOpened(sender as UIElement));
            EventManager.RegisterClassHandler(typeof(ToolTip), ToolTip.OpenedEvent, opened, true);
            EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent, opened, true);
            EventManager.RegisterClassHandler(typeof(MenuItem), MenuItem.SubmenuOpenedEvent,
                new RoutedEventHandler((sender, args) => Instance?.SubmenuOpened(sender as MenuItem)), true);
        }
        catch (Exception ex)
        {
            Rig.Log.Warn($"Tooltips and context menus may be cut off at the edge of a popped-out window: {ex.Message}");
        }
    }

    /// <summary>A sub menu of a menu on the pop-out screen opened: its popup is shown with the window.</summary>
    private void SubmenuOpened(MenuItem item)
    {
        try
        {
            if (item != null && root != null && ReferenceEquals(item.View, root.View)
                && SmartWindows.VisualSearch.First<Popup>(item, budget: 200) is Popup popup)
                cutOut.TrackOverlay(popup);
        }
        catch (Exception ex)
        {
            Rig.Log.Debug($"sub menu: {ex.Message}");
        }
    }

    private void OverlayOpened(UIElement overlay)
    {
        try
        {
            if (overlay == null || root == null)
                return;
            UIElement target = overlay is ToolTip tip ? tip.PlacementTarget
                : overlay is ContextMenu menu ? menu.PlacementTarget : null;
            if (target != null ? root.IsAncestorOf(target) : ReferenceEquals(overlay.View, root.View))
                cutOut.TrackOverlay(overlay);
        }
        catch (Exception ex)
        {
            Rig.Log.Debug($"overlay: {ex.Message}");
        }
    }

    /// <summary>A popup of the mod's own (settings, look menu) opened on the pop-out screen: its window shows it too.</summary>
    internal void PopupOpened(Popup popup, UIElement anchor)
    {
        if (popup != null && anchor != null && root != null && root.IsAncestorOf(anchor))
        {
            cutOut.TrackOverlay(popup);
            folding.Add((popup, anchor, FoldTries));
        }
    }

    // A drop-down list holds the mouse while open; its popup is part of its template.
    private void OnCapture(object sender, MouseEventArgs e)
    {
        if (e.Source is ComboBox box && SmartWindows.VisualSearch.First<Popup>(box, budget: 200) is Popup popup)
            cutOut.TrackOverlay(popup);
    }

    private static string Kind(object content) => content?.GetType().Name ?? "";

    private static WindowHost FindHost(DependencyObject element)
    {
        BehaviorCollection behaviors = Interaction.GetBehaviors(element);
        if (behaviors != null)
        {
            for (int i = 0; i < behaviors.Count; i++)
            {
                if (behaviors[i] is WindowHost found)
                    return found;
            }
        }
        return null;
    }

    private void CopyNewResources()
    {
        if (root?.Resources != null && mainView != null)
            ScreenResources.CopyMissing(mainView.Resources, root.Resources);
    }

    /// <summary>Not a window inside another window's content.</summary>
    private static bool TopLevel(GameWindow window)
    {
        for (Visual v = VisualTreeHelper.GetParent(window) as Visual; v != null; v = VisualTreeHelper.GetParent(v) as Visual)
        {
            if (v is GameWindow)
                return false;
        }
        return true;
    }
}
