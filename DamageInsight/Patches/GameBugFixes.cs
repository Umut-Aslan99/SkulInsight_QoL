using HarmonyLib;
using UserInput;

namespace DamageInsight.Patches;

/// <summary>Fixes of the game's own bugs that the players' logs show (they happen without any mod too).</summary>
public static class GameBugFixes
{
    /// <summary>
    /// The pause menu's Controls page subscribes to "keyboard / controller changed" each time it opens and never lets
    /// go. After it closed (or its scene was gone), every switch between keyboard and controller ran the old pages'
    /// handlers: "Coroutine couldn't be started because the game object 'Controls' is inactive!" (14,673 lines in the
    /// co-op logs), Dialogue.Focus NullReferenceExceptions (5,273) and the Selectable.set_interactable NRE that
    /// SirGtheGodGamer sent (COOP_LOG 74 S1). Now the page lets go when it closes, and never holds two subscriptions.
    /// </summary>
    [HarmonyPatch(typeof(global::UI.Pause.Controls), "OnEnable")]
    public static class ControlsPageSubscribesOnce
    {
        private static void Prefix(global::UI.Pause.Controls __instance) => Safe(__instance);
    }

    [HarmonyPatch(typeof(global::UI.Pause.Controls), "OnDisable")]
    public static class ControlsPageLetsGo
    {
        private static void Postfix(global::UI.Pause.Controls __instance) => Safe(__instance);
    }

    private static void Safe(global::UI.Pause.Controls page) => Unsubscribe(page); // (guarded inside)

    private static void Unsubscribe(global::UI.Pause.Controls page)
    {
        try
        {
            var map = KeyMapper.Map;
            if (map != null && page != null)
                map.OnSimplifiedLastInputTypeChanged -= page.OnSimplifiedLastInputTypeChanged;
        }
        catch (System.Exception e)
        {
            Guard.Report("Controls page fix", e);
        }
    }
}
