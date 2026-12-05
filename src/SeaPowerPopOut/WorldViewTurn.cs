using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace SeaPowerPopOut;

/// <summary>
/// Camera turns by drag in the popped-out World View.
/// <para>The game turns its 3D camera from <c>Input.GetAxis("Mouse X/Y")</c>, which Unity fills from raw mouse input of its
/// own window. A drag over the floating window passes the buttons on (the game sees them), but the axes can stay at zero
/// there. The two camera methods read the axes through <see cref="Axis"/> instead: the game's value when it moves, else
/// the pointer's move since the last frame while a button pressed over the world is held.</para>
/// </summary>
internal static class WorldViewTurn
{
    // Unity's default "Mouse X/Y" sensitivity: one pixel of mouse move is 0.1 on the axis.
    private const float AxisPerPixel = 0.1f;

    private static readonly MethodInfo GetAxis = AccessTools.Method(typeof(Input), nameof(Input.GetAxis), new[] { typeof(string) });
    private static readonly MethodInfo OurAxis = AccessTools.Method(typeof(WorldViewTurn), nameof(Axis));

    private static int frame = -1, lastX, lastY, moveX, moveY;
    private static bool tracking, reported;

    /// <summary>Hooks the camera's turn by left drag and the follow camera's turn by right drag; false when neither is found.</summary>
    public static bool Apply(Harmony harmony)
    {
        int hooked = 0;
        foreach (string target in new[] { "SeaPower.CameraBase:handleRotation", "SeaPower.FollowCamera:handleSecondaryRotation" })
        {
            MethodInfo method = AccessTools.Method(target);
            if (method == null)
                continue;
            harmony.Patch(method, transpiler: new HarmonyMethod(typeof(WorldViewTurn), nameof(SwapAxis)));
            hooked++;
        }
        if (hooked == 0)
            Rig.Log.Warn("World View window: the camera's mouse reads were not found (game updated?) - drags do not turn it there.");
        return hooked > 0;
    }

    private static IEnumerable<CodeInstruction> SwapAxis(IEnumerable<CodeInstruction> code)
    {
        foreach (CodeInstruction op in code)
        {
            if (op.Calls(GetAxis))
                op.operand = OurAxis;
            yield return op;
        }
    }

    /// <summary>Stands in for <c>Input.GetAxis</c> in the camera's turn.</summary>
    public static float Axis(string name)
    {
        float game = Input.GetAxis(name);
        if (!WorldViewOut.Dragging)
        {
            tracking = false;
            return game;
        }
        Track();
        float ours = name == "Mouse X" ? moveX * AxisPerPixel : name == "Mouse Y" ? -moveY * AxisPerPixel : 0f;
        Report(name, game, ours);
        return game != 0f ? game : ours;
    }

    // The pointer's move since the last frame, measured once a frame; the first frame of a drag counts as no move.
    private static void Track()
    {
        if (frame == Time.frameCount || !Native.Cursor(out Native.POINT p))
            return;
        frame = Time.frameCount;
        moveX = tracking ? p.X - lastX : 0;
        moveY = tracking ? p.Y - lastY : 0;
        lastX = p.X;
        lastY = p.Y;
        tracking = true;
    }

    // One line for the next test run: did the game's own axis move during a drag, or did ours do the turning.
    private static void Report(string name, float game, float ours)
    {
        if (reported || (game == 0f && ours == 0f))
            return;
        reported = true;
        string held = Input.GetKey(KeyCode.Mouse0) ? "left" : Input.GetKey(KeyCode.Mouse1) ? "right" : "none";
        Rig.Log.Info(game != 0f
            ? $"World View window: the camera turn reads the game's own mouse axis ({name}, button held: {held})."
            : $"World View window: the camera turn reads the pointer's move, the game's axis stayed at zero ({name}, button held: {held}).");
    }
}
