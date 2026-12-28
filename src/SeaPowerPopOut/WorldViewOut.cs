using System;
using HarmonyLib;
using SeaPower;
using SeaPowerPopOut.SmartWindows;
using SeapowerUI.ViewModels;
using UnityEngine;

namespace SeaPowerPopOut;

/// <summary>
/// The game's World View (its 3D picture-in-picture over the fullscreen map) as a popped-out window.
/// <para>The game already draws the 3D world into an image of its own that the World View's Pip3DView paints, so the
/// picture comes along when the window moves to the pop-out screen. Two things need help: the game re-adds its World
/// View to the main screen every frame (<c>SyncWorldViewWindow</c>), and the 3D world reads the mouse from the game's
/// own window only. Mouse buttons and the wheel over the world part of the floating window are passed on to the game's
/// window, and the game's mapping of the mouse into the 3D view (<c>Pip3DView.RemapMouse</c>) takes the floating
/// window's place.</para>
/// <para>Not with desktop mode (the World View is a window of its own there already) and not while the game shows the
/// World View on another monitor itself.</para>
/// </summary>
internal static class WorldViewOut
{
    private const int MK_LBUTTON = 0x01, MK_RBUTTON = 0x02, MK_MBUTTON = 0x10;
    private const int SeenCheckFrames = 3;
    private const int LostReleaseFrames = 3;      // no button down for this long: its release got lost

    // Null when a game update renamed the field: the hooks are then not declared (Patches) and this is never read.
    private static readonly AccessTools.FieldRef<MainGameViewModel, WorldViewWindowViewModel> WorldWindow =
        AccessTools.Field(typeof(MainGameViewModel), "_worldViewWindow") == null ? null
            : AccessTools.FieldRefAccess<MainGameViewModel, WorldViewWindowViewModel>("_worldViewWindow");

    // Mouse buttons pressed over the world and not yet released (MK_ bits); they stay with the world while held.
    private static int pressed;
    private static FloatingWindow holder;
    private static bool inside;
    private static int framesUp;
    private static NoesisView mutedView;

    // One log line each, so a test run can see whether the game took forwarded input.
    private static int checkButton = -1, checkUntilFrame;
    private static bool clickReported, clickWarned, wheelReported;

    /// <summary>The World View may pop out now.</summary>
    public static bool Allowed =>
        Rig.Hooks.IsActive(Patches.WorldViewFeature) && !DesktopMode.On && !(DesktopGame.Vm?.WorldViewDetached ?? false);

    /// <summary>Why the World View may not pop out now, for the log.</summary>
    public static string WhyHome() =>
        !Rig.Hooks.IsActive(Patches.WorldViewFeature) ? "its hooks are not in place"
        : DesktopMode.On ? "desktop mode is on"
        : "the game shows it on another monitor";

    public static bool IsWorldView(string kind) => kind == GameWindows.WorldViewModel;

    /// <summary>The mouse belongs to the 3D world of the popped-out World View this frame.</summary>
    public static bool Active => holder != null && holder.Alive && (inside || pressed != 0);

    // ---- the game's own World View sync -------------------------------------------------------------------------

    /// <summary>
    /// Before the game's per-frame sync: while our pop-out screen holds the World View and the game wants it shown, the
    /// game must not add it to the main screen too; when the game no longer shows it, it leaves the pop-out screen.
    /// </summary>
    public static bool SyncPrefix(MainGameViewModel vm)
    {
        PopOutScreen screen = PopOutScreen.Instance;
        WorldViewWindowViewModel window = WorldWindow?.Invoke(vm);
        if (screen == null || window == null || !screen.HoldsPopped(window))
            return true;
        if (vm.ShowPip3D && Allowed)
            return false;
        screen.DropPopped(window);
        return true;
    }

    /// <summary>After the sync: a World View remembered as popped out that the game just put on the main screen moves over.</summary>
    public static void SyncPostfix(MainGameViewModel vm)
    {
        PopOutScreen screen = PopOutScreen.Instance;
        WorldViewWindowViewModel window = WorldWindow?.Invoke(vm);
        if (screen != null && window != null && Allowed && Layout.IsPopped(GameWindows.WorldViewModel))
            screen.PopOutFromMain(window);
    }

    // ---- the mouse -------------------------------------------------------------------------------------------------

    /// <summary>Once a frame: is the pointer over the world part of the popped-out World View.</summary>
    public static void Update(FloatingBoard board)
    {
        holder = board?.WorldHolder();
        inside = false;
        if (holder != null && holder.WorldRect.width > 0f && Native.OwnWindowUnderCursor() == holder.Handle)
            inside = OverWorld(holder);
        FreeLostPress();
        MuteMainView(Active);
        ReportSeen();
    }

    /// <summary>The mission ends or the screen goes: nothing stays held, the main view takes the mouse again.</summary>
    public static void Reset()
    {
        pressed = 0;
        holder = null;
        inside = false;
        MuteMainView(false);
    }

    /// <summary>
    /// A mouse message of the floating window that holds the World View. True = it was the world's: passed on to the
    /// game's window, not to the window's UI.
    /// </summary>
    public static bool Message(FloatingWindow w, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case Win32Window.WM_LBUTTONDOWN:
            case Win32Window.WM_LBUTTONDBLCLK:
                return Down(w, Win32Window.WM_LBUTTONDOWN, MK_LBUTTON, wParam);
            case Win32Window.WM_RBUTTONDOWN:
                return Down(w, msg, MK_RBUTTON, wParam);
            case Win32Window.WM_MBUTTONDOWN:
                return Down(w, msg, MK_MBUTTON, wParam);
            case Win32Window.WM_LBUTTONUP:
                return Up(msg, MK_LBUTTON, wParam);
            case Win32Window.WM_RBUTTONUP:
                return Up(msg, MK_RBUTTON, wParam);
            case Win32Window.WM_MBUTTONUP:
                return Up(msg, MK_MBUTTON, wParam);
            case Win32Window.WM_MOUSEWHEEL:
                if (!OverWorld(w))
                    return false;
                Win32Window.PostToGame(msg, wParam, lParam);
                return true;
            case Win32Window.WM_MOUSEMOVE:
                // Also to the window's UI (hover); the game hears it too, so its pointer follows.
                if (pressed != 0 || OverWorld(w))
                    Win32Window.PostToGameAtCursor(msg, wParam);
                return false;
            case Win32Window.WM_CAPTURECHANGED:
                LetGo();
                return false;
            default:
                return false;
        }
    }

    // Its menus hang over the 3D picture, and the picture reaches into the band that resizes the window: both go first.
    private static bool OverWorld(FloatingWindow w) =>
        w.WorldRect.width > 0f && !w.MenuShown && w.WorldRect.Contains(w.PictureAtCursor()) && !w.CursorOnEdge();

    private static bool Down(FloatingWindow w, uint msg, int bit, IntPtr wParam)
    {
        if (pressed == 0 && !OverWorld(w))
            return false;
        if (pressed == 0)
            Win32Window.Capture(w.Handle);
        pressed |= bit;
        Win32Window.PostToGameAtCursor(msg, wParam);
        if (!clickReported && !clickWarned && checkButton < 0)
        {
            checkButton = bit == MK_LBUTTON ? 0 : bit == MK_RBUTTON ? 1 : 2;
            checkUntilFrame = Time.frameCount + SeenCheckFrames;
        }
        return true;
    }

    private static bool Up(uint msg, int bit, IntPtr wParam)
    {
        if ((pressed & bit) == 0)
            return false;
        pressed &= ~bit;
        Win32Window.PostToGameAtCursor(msg, wParam);
        if (pressed == 0)
            Win32Window.Release();
        return true;
    }

    /// <summary>A press whose release never came must not keep the mouse from the main screen.</summary>
    private static void FreeLostPress()
    {
        bool held = Win32Window.ButtonHeld(0) || Win32Window.ButtonHeld(1) || Win32Window.ButtonHeld(2);
        framesUp = pressed == 0 || held ? 0 : framesUp + 1;
        if (framesUp < LostReleaseFrames)
            return;
        LetGo();
        Win32Window.Release();
    }

    /// <summary>The floating window lost the mouse capture: a button no longer held is released for the game too.</summary>
    private static void LetGo()
    {
        if (pressed == 0)
            return;
        if ((pressed & MK_LBUTTON) != 0 && !Win32Window.ButtonHeld(0)) Win32Window.PostToGameAtCursor(Win32Window.WM_LBUTTONUP, IntPtr.Zero);
        if ((pressed & MK_RBUTTON) != 0 && !Win32Window.ButtonHeld(1)) Win32Window.PostToGameAtCursor(Win32Window.WM_RBUTTONUP, IntPtr.Zero);
        if ((pressed & MK_MBUTTON) != 0 && !Win32Window.ButtonHeld(2)) Win32Window.PostToGameAtCursor(Win32Window.WM_MBUTTONUP, IntPtr.Zero);
        pressed = 0;
    }

    /// <summary>
    /// Pip3DView.RemapMouse: the mouse as a pixel of the 3D cameras' view. Over the popped-out World View the game's own
    /// mapping (which needs the pointer over the main screen) is done from the floating window, with the game's own math.
    /// </summary>
    public static bool Remap(Vector3 mousePos, ref Vector3 result)
    {
        if (!Active || !Singleton<CameraManager>.InstanceExists())
            return true;
        UnityEngine.Rect r = holder.WorldRect;
        Vector2 p = holder.PictureAtCursor();
        float aspect = (float)Screen.width / Screen.height;
        float fillW = Mathf.Max(r.width, r.height * aspect);
        float fillH = fillW / aspect;
        float u = (p.x - r.xMin - (r.width - fillW) * 0.5f) / fillW;
        float v = (p.y - r.yMin - (r.height - fillH) * 0.5f) / fillH;
        Vector2Int viewport = Singleton<CameraManager>.Instance.PipViewport;
        result = new Vector3(u * viewport.x, (1f - v) * viewport.y, mousePos.z);
        return false;
    }

    /// <summary>Over the world the main screen's UI must not take the clicks the game now hears (the map lies under it).</summary>
    private static void MuteMainView(bool mute)
    {
        if (mute && mutedView == null)
        {
            NoesisView view = DesktopGame.Vm != null ? DesktopGame.Vm.GetComponent<NoesisView>() : null;
            if (view != null && view.EnableMouse)
            {
                view.EnableMouse = false;
                mutedView = view;
            }
        }
        else if (!mute && mutedView != null)
        {
            if (mutedView)
                mutedView.EnableMouse = true;
            mutedView = null;
        }
    }

    private static void ReportSeen()
    {
        if (checkButton >= 0 && !clickReported)
        {
            if (Input.GetMouseButton(checkButton) || Input.GetMouseButtonUp(checkButton))
            {
                Rig.Log.Info($"World View window: the game took a forwarded click (button {checkButton}).");
                clickReported = true;
                checkButton = -1;
            }
            else if (Time.frameCount > checkUntilFrame)
            {
                Rig.Log.Warn($"World View window: the game did not see a forwarded click (button {checkButton}).");
                clickWarned = true;
                checkButton = -1;
            }
        }
        if (Active && !wheelReported && Input.mouseScrollDelta.y != 0f)
        {
            Rig.Log.Info("World View window: the game took the mouse wheel.");
            wheelReported = true;
        }
    }
}
