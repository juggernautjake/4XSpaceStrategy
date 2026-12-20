using UnityEngine;

// Legacy scene component kept for compatibility. TimeControl is now the source of truth for
// simulation speed; this no longer writes Time.timeScale every frame (which used to fight the HUD
// time slider). Space bar toggles pause/resume via TimeControl.
public class TimeController : MonoBehaviour
{
    // Kept so TimeControl.Set can mirror the value here; not applied every frame anymore.
    public static float timeScale = 1f;

    void Update()
    {
        // Space toggles pause, except while the menu is open (there it's the UI submit key).
        bool menuOpen = EscapeMenu.Instance != null && EscapeMenu.Instance.IsOpen;
        // ...nor while a mode that uses Space itself owns input (2026-12-20, Jacob: "spacebar when not
        // in any menus that use spacebar"): the ground battle (Space = jump/stance) and the space battle
        // / station takeover (Space = its own pause / drift) handle the key themselves.
        bool spaceTakenByMode = GroundCombatSandbox.SwallowsEscape || SpaceBattleSandbox.OwnsCamera;
        // ...and not while typing: a space in a world's name is a letter, not a pause.
        if (!menuOpen && !spaceTakenByMode && !UIFactory.IsTypingInField() && Input.GetKeyDown(KeyCode.Space))
            PlayerCommands.TogglePause();
    }
}
