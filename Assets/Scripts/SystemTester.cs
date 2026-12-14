using UnityEngine;

public class SystemTester : MonoBehaviour
{
    [Header("References")]
    public GameManager gameManager;        // Assign in Inspector

    private void Update()
    {
        // Ctrl+Shift+R regenerates the galaxy — DEV MODE only (never in normal player mode).
        //
        // CHORD, NOT A BARE R (2026-12-14): a bare R press threw the whole galaxy away and rolled a new one,
        // and R is also ROTATE in the Planet View — so a Dev-Mode player turning a building lost the game
        // under it. Nothing else wants Ctrl+Shift+R (DevCheats' raid is Ctrl+Shift+E, ControlGroups uses digits).
        // And never while a text field has the keyboard: a save or fleet name with an R in it must
        // not wipe anything. UIFactory.IsTypingInField is the shared test the other shortcut handlers use.
        if (!GameMode.DevMode || !Input.GetKeyDown(KeyCode.R)) return;
        bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
        bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        if (!ctrl || !shift || UIFactory.IsTypingInField()) return;

        if (gameManager != null)
            gameManager.GenerateStartingSystem();
        else
            Debug.Log("Assign GameManager in SystemTester!");
    }
}
