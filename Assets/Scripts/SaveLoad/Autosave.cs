using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

// ============================================================================================
// AUTOSAVE AND QUICKSAVE (2026-12-18). "There is no autosave today."
//
// AUTOSAVE. Every N real minutes of UNPAUSED play (Settings > Gameplay: Off / 2 / 5 / 10 / 15, default
// 5, PlayerPrefs "Gameplay.AutosaveMinutes") the game is written to one of three rolling slots,
// "Autosave 1" .. "Autosave 3": the first slot that does not exist yet, else the one with the oldest
// date. They are ordinary saves (GameStateSerializer.Capture + SaveSystem.Save), so the Load menu lists
// them with the rest; SaveLoadMenu tags them AUTO.
//   * The clock is Time.unscaledDeltaTime while the game is running and not paused, so game speed does
//     not change it and a paused game never autosaves.
//   * It restarts whenever the galaxy changes (a new game, a load, the sandbox) and after any manual
//     save or quicksave — a save the player just made is as good as an autosave.
//   * NEVER while saving is not allowed: CanSaveNow is the manual save's own gate, unchanged —
//     EscapeMenu.GameRunning (a galaxy exists, it is not generating, the main menu is not up) and
//     HomeworldOnboarding.BlocksSaving (SaveLoadMenu.DoSave's refusal) — plus the genesis intro, the
//     loading screen and the save menu's own confirm.
//   * Not mid-gesture: a held mouse button (dragging a window, a slider, the camera, a box select) puts
//     it off until release; a build / demolish / orbital placement / colony landing session or a queue
//     drag puts it off too, but for at most a minute — those can last a long time and are runtime-only
//     state a save never held anyway.
//   * A small "Autosaved" note fades in and out at the top of the screen. It does not go through the
//     NotificationManager, so it never fills the notification history and never chimes.
//
// QUICKSAVE. F5 writes the slot "Quicksave" (overwriting it) under the same gate, and says so the same
// way. F5 was free; F9 is CameraController's zoom-report key, so there is NO quick-load hotkey — the
// Quicksave is loaded from the Load menu like any other save.
//
// FOR SCRIPTS AND TESTS: Autosave.AutosaveNow() (respects the gate, ignores the timer),
// Autosave.QuickSave(), Autosave.CanSaveNow(out why), Autosave.IntervalMinutes / SetIntervalMinutes,
// Autosave.SecondsUntilNext, Autosave.LastSlot.
// ============================================================================================
public class Autosave : MonoBehaviour
{
    public static Autosave Instance;

    public const string SlotPrefix = "Autosave ";
    public const int SlotCount = 3;
    public const string QuicksaveName = "Quicksave";
    public static readonly int[] IntervalChoices = { 0, 2, 5, 10, 15 };   // minutes; 0 = Off

    const string PrefKey = "Gameplay.AutosaveMinutes";
    const int DefaultMinutes = 5;
    const float MaxSoftDeferSeconds = 60f;

    static int minutes = -1;

    float elapsed;          // real seconds of unpaused, saveable play since the last save
    float softDeferred;     // seconds the due autosave has waited on a placement session
    object lastGalaxy;

    // ---- the note ----
    CanvasGroup noteGroup;
    TMP_Text noteText;
    float noteShownAt = -100f;
    const float NoteFadeIn = 0.2f, NoteHold = 1.8f, NoteFadeOut = 1.0f;

    /// The slot the last autosave was written to (1..3), or 0 if none this session.
    public static int LastSlot { get; private set; }

    public static void Create(Transform canvas)
    {
        if (Instance != null) return;
        var go = new GameObject("Autosave");
        go.transform.SetParent(canvas, false);
        Instance = go.AddComponent<Autosave>();
        Instance.BuildNote(canvas);
    }

    // ---- the setting ----

    /// Minutes between autosaves; 0 = Off.
    public static int IntervalMinutes
    {
        get
        {
            if (minutes < 0)
            {
                try { minutes = Snap(PlayerPrefs.GetInt(PrefKey, DefaultMinutes)); }
                catch { minutes = DefaultMinutes; }
            }
            return minutes;
        }
    }

    public static void SetIntervalMinutes(int m)
    {
        minutes = Snap(m);
        try { PlayerPrefs.SetInt(PrefKey, minutes); PlayerPrefs.Save(); } catch { }
    }

    static int Snap(int m)
    {
        foreach (int c in IntervalChoices) if (c == m) return m;
        return DefaultMinutes;
    }

    /// Off → 2 → 5 → 10 → 15 → Off (the Settings button).
    public static void CycleInterval()
    {
        int i = System.Array.IndexOf(IntervalChoices, IntervalMinutes);
        SetIntervalMinutes(IntervalChoices[(i + 1) % IntervalChoices.Length]);
    }

    public static string IntervalLabel
        => "Autosave: " + (IntervalMinutes <= 0 ? "Off" : $"every {IntervalMinutes} min");

    /// Real seconds of unpaused play until the next autosave is due; -1 when autosave is off.
    public static float SecondsUntilNext
        => IntervalMinutes <= 0 ? -1f : Mathf.Max(0f, IntervalMinutes * 60f - (Instance != null ? Instance.elapsed : 0f));

    public static bool IsAutosaveName(string saveName)
        => !string.IsNullOrEmpty(saveName) && saveName.StartsWith(SlotPrefix, System.StringComparison.OrdinalIgnoreCase);

    public static bool IsQuicksaveName(string saveName)
        => string.Equals(saveName, QuicksaveName, System.StringComparison.OrdinalIgnoreCase);

    // ---- the gate ----

    /// May the game be saved right now? The manual save's own rules (see the header), with the reason.
    public static bool CanSaveNow(out string why)
    {
        why = null;
        if (!EscapeMenu.GameRunning) { why = "No game is running."; return false; }
        if (GenesisSequence.Running || GenesisReveal.Running) { why = "The intro is still playing."; return false; }
        if (LoadingFiesta.Active || (LoadingScreen.Instance != null && LoadingScreen.Instance.IsOpen))
        { why = "Still loading."; return false; }
        if (HomeworldOnboarding.BlocksSaving)
        { why = "Choose your homeworld and place its capitol before saving."; return false; }
        if (SaveLoadMenu.ConfirmOpen) { why = "The save menu is asking a question."; return false; }
        // 2026-12-18: a battle instance is not saved mid-fight (the arena is not part of the save).
        if (StrategicBattle.Active) { why = "A battle is being fought. Saving is disabled until it ends."; return false; }
        return true;
    }

    /// A gesture in progress that a save would interrupt (a hitch mid-drag). `soft`: a long-lived session
    /// (placement, landing) the autosave waits on only so long.
    static bool Busy(out bool soft)
    {
        soft = false;
        if (Input.GetMouseButton(0) || Input.GetMouseButton(1) || Input.GetMouseButton(2)) return true;
        if (BoxSelectController.Dragging || QueueDragHandle.Dragging) return true;
        soft = true;
        return BuildPlacement.Active || BuildDemolition.Active || OrbitalPlacementTool.Busy || ColonyLanding.Active;
    }

    // ---- the clock ----

    void Update()
    {
        // F5 quicksave — not while a text field has the keyboard.
        if (Input.GetKeyDown(KeyCode.F5) && !UIFactory.IsTypingInField()) QuickSave();

        UpdateNote();

        var gm = GameManager.Instance;
        object galaxy = gm != null ? gm.Galaxy : null;
        if (!ReferenceEquals(galaxy, lastGalaxy)) { lastGalaxy = galaxy; ResetClock(); }

        int m = IntervalMinutes;
        if (m <= 0) { ResetClock(); return; }
        if (TimeControl.IsPaused || !CanSaveNow(out _)) return;

        elapsed += Time.unscaledDeltaTime;
        if (elapsed < m * 60f) return;

        if (Busy(out bool soft))
        {
            if (!soft) return;
            softDeferred += Time.unscaledDeltaTime;
            if (softDeferred < MaxSoftDeferSeconds) return;
        }
        AutosaveNow();
    }

    void ResetClock() { elapsed = 0f; softDeferred = 0f; }

    /// A manual save was just made (SaveLoadMenu): the next autosave is a full interval away.
    public static void NoteSaved() { if (Instance != null) Instance.ResetClock(); }

    // ---- saving ----

    /// Autosave now, into the next rolling slot, if saving is allowed. Ignores the timer and the setting.
    public static bool AutosaveNow()
    {
        if (!CanSaveNow(out string why))
        {
            Debug.Log($"[Autosave] skipped: {why}");
            return false;
        }
        int slot = NextSlot();
        bool ok = Write(SlotPrefix + slot, out long ms);
        if (Instance != null) Instance.ResetClock();
        if (ok)
        {
            LastSlot = slot;
            Debug.Log($"[Autosave] wrote '{SlotPrefix}{slot}' in {ms} ms.");
            Note("Autosaved");
        }
        else Note("<color=#FF6B61>Autosave failed</color>");
        return ok;
    }

    /// F5: write "Quicksave", if saving is allowed; otherwise say why.
    public static bool QuickSave()
    {
        if (!CanSaveNow(out string why))
        {
            // Quietly ignored on the main menu / loading screen; anywhere else the player is told.
            if (EscapeMenu.GameRunning) Note($"<color=#FFC857>Can't quicksave:</color> {why}");
            return false;
        }
        bool ok = Write(QuicksaveName, out long ms);
        if (Instance != null) Instance.ResetClock();
        if (ok)
        {
            Debug.Log($"[Autosave] quicksave written in {ms} ms.");
            SimpleAudio.Instance?.PlaySave();
            Note("Quicksaved");
        }
        else Note("<color=#FF6B61>Quicksave failed</color>");
        return ok;
    }

    static bool Write(string name, out long ms)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        bool ok;
        try
        {
            var game = GameStateSerializer.Capture(name);
            ok = SaveSystem.Save(game);
        }
        catch (System.Exception e)
        {
            Debug.LogError($"[Autosave] '{name}' failed: {e}");
            ok = false;
        }
        ms = sw.ElapsedMilliseconds;
        return ok;
    }

    /// The first autosave slot with no file, else the one written longest ago.
    static int NextSlot()
    {
        List<SaveHeader> saves;
        try { saves = SaveSystem.ListSaves(); } catch { saves = new List<SaveHeader>(); }
        int oldest = 1; string oldestIso = null;
        for (int slot = 1; slot <= SlotCount; slot++)
        {
            string key = SaveSystem.FileKey(SlotPrefix + slot);
            SaveHeader found = null;
            foreach (var h in saves)
                if (string.Equals(h.fileName, key, System.StringComparison.OrdinalIgnoreCase)) { found = h; break; }
            if (found == null) return slot;
            string iso = found.savedAtIso ?? "";
            if (oldestIso == null || string.CompareOrdinal(iso, oldestIso) < 0) { oldestIso = iso; oldest = slot; }
        }
        return oldest;
    }

    // ---- the note ----

    void BuildNote(Transform canvas)
    {
        var panel = UIFactory.Panel(canvas, "AutosaveNote", new Color(0.05f, 0.09f, 0.14f, 0.85f));
        panel.raycastTarget = false;
        var rt = panel.rectTransform;
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1f);
        rt.pivot = new Vector2(0.5f, 1f);
        rt.sizeDelta = new Vector2(420f, 26f);
        // Under the HUD bar and its status strip, like the notification column.
        rt.anchoredPosition = new Vector2(0f, -(40f + GameHUD.StatusStripHeight + 8f));
        noteText = UIFactory.Text(panel.transform, "", UITheme.SmallSize, UITheme.Text, TextAlignmentOptions.Center);
        noteText.raycastTarget = false;
        UIFactory.Stretch(noteText.rectTransform, 10f, 10f, 0f, 0f);
        noteGroup = panel.gameObject.AddComponent<CanvasGroup>();
        noteGroup.blocksRaycasts = false;
        noteGroup.interactable = false;
        noteGroup.alpha = 0f;
        panel.gameObject.SetActive(false);
    }

    static void Note(string text)
    {
        var a = Instance;
        if (a == null || a.noteGroup == null) return;
        a.noteGroup.gameObject.SetActive(true);
        a.noteText.text = text;
        // Fit the width to the words, within reason.
        var rt = (RectTransform)a.noteGroup.transform;
        rt.sizeDelta = new Vector2(Mathf.Clamp(a.noteText.GetPreferredValues(text).x + 28f, 140f, 640f), 26f);
        rt.SetAsLastSibling();
        a.noteShownAt = Time.unscaledTime;
    }

    void UpdateNote()
    {
        if (noteGroup == null || !noteGroup.gameObject.activeSelf) return;
        float t = Time.unscaledTime - noteShownAt;
        float alpha = t < NoteFadeIn ? t / NoteFadeIn
                    : t < NoteFadeIn + NoteHold ? 1f
                    : 1f - (t - NoteFadeIn - NoteHold) / NoteFadeOut;
        if (alpha <= 0f) { noteGroup.alpha = 0f; noteGroup.gameObject.SetActive(false); return; }
        noteGroup.alpha = Mathf.Clamp01(alpha);
    }
}
