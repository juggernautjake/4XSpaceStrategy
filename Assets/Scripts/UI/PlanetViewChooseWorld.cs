using UnityEngine;
using UnityEngine.UI;
using TMPro;

// ============================================================================================
// CHOOSING A STARTING WORLD IN THE SURFACE VIEW (2026-12-09)
//
// "When choosing starting planet, player click should not immediately go into a confirmation. Bring the
// player to the planet surface view first, and then have a confirmation at the right side instead of any
// populated data."
//
// While the opening is asking for a world (HomeworldOnboarding.Choosing), clicking a green-ringed world
// opens this window on it (HomeworldOnboardingUI.Pick) so the player can look at its ground, its index
// overlays and its water before committing. The side panel is NOT the usual tab content then: it is one
// clean card — what the world is, in facts that are safe before anyone lives there — with "Settle here"
// (the old dialog's Yes: the naming window, then HomeworldOnboarding.Claim) and "Keep looking" (close the
// view, frame the home system again). The tab strip is not built, so no colony / economy / build data is
// populated until the world is chosen; the Build tab and every tool that builds are gated on a settled
// world anyway (TabAvailable).
//
// No state of its own: the card is shown whenever the window is open while Choosing, so a Claim (Step moves
// on, which is in the Signature) rebuilds the panel normally, and a load or a new game (Reset) cannot leave
// it stuck.
// ============================================================================================
public partial class PlanetViewWindow
{
    /// Is the side panel the starting-world card right now?
    public bool ChoosingPreview => root != null && root.activeSelf && body != null && HomeworldOnboarding.Choosing;

    /// Close the view the way "Keep looking" needs: drop the world selection (which closes this window via
    /// PlanetUI.OnClosed), and make sure the window is down even when nothing was selected.
    public void ClosePreview()
    {
        if (root == null || !root.activeSelf) return;
        if (PlanetUI.Selected != null && PlanetUI.Instance != null) PlanetUI.Instance.CloseAll();
        if (root.activeSelf) root.SetActive(false);
        if (MapHoverPanel.Instance != null) MapHoverPanel.Instance.Hide();
    }

    /// The card. Built once per Rebuild (the signature carries the world and the step), so nothing here
    /// runs per frame.
    void BuildChoosePanel()
    {
        var b = body;
        Header("STARTING WORLD");

        var title = UIFactory.WrapText(sidePanel, $"<b>{b.name}</b>", UITheme.SmallSize + 6, UITheme.Text);
        title.raycastTarget = false;
        string kind = b.parentBody != null ? $"A moon of {b.parentBody.name}" : TerraformDiagnosis.Pretty(b);
        Note(kind);

        // ---- The facts: what the world IS, nothing about a colony that does not exist yet ----
        var card = Card();
        var sp = SpeciesManager.Current;
        string hex = Habitability.ScoreColorHex(b.habitability);
        Note(card, $"<color=#9FB4C8>Habitability{(sp != null ? $" for {sp.name}" : "")}:</color> " +
                   $"<color={hex}><b>{b.habitability:F0}%</b></color>");
        int w = b.surface != null ? b.surface.width : 0, h = b.surface != null ? b.surface.height : 0;
        string tiles = SphereGrid.IsCube(w, h)
            ? $"6 faces of {SphereGrid.FaceN(w)} × {SphereGrid.FaceN(w)} tiles"   // cube-sphere grid
            : $"{w} × {h} tiles";
        Note(card, $"<color=#9FB4C8>Size:</color> {MassRules.Format(b.mass)} Earths · {tiles}");
        Note(card, $"<color=#9FB4C8>Atmosphere:</color> {b.atmospheres:0.#} atm");

        int moonCount = 0;
        if (b.moons != null) foreach (var m in b.moons) if (m != null) moonCount++;
        if (b.parentBody == null)
            Note(card, $"<color=#9FB4C8>Moons:</color> {(moonCount == 0 ? "none" : moonCount.ToString())}");

        // Water, for a species that drinks it (WaterSupply): a capital must stand near a lake or a coast.
        if (WaterSupply.PlayerNeeds)
        {
            bool sea = WaterSupply.HasSea(b), fresh = WaterSupply.HasFresh(b);
            string water = sea && fresh ? "sea, lakes and rivers"
                         : sea ? "sea" : fresh ? "lakes and rivers" : "<color=#FF6B61>no surface water</color>";
            Note(card, $"<color=#9FB4C8>Water:</color> {water}");
            int seatRange = DesignBalance.Current.waterSiteRange;
            if (!WaterSupply.AnySeatSite(b))
                Note(card, $"<color=#FFC252>Little water near open ground: your capitol may stand anywhere here, but later cities need to be within {seatRange} tiles of a lake or coast, and you'll want a Desalination Plant or Hydro Pump early.</color>");
            else
                Note(card, $"<color=#9FB4C8>Your capitol must stand within {seatRange} tiles of a lake or coast.</color>");
        }

        // The ground: which indexes this world has, with the best reading where the survey has read it.
        var ground = new System.Text.StringBuilder();
        bool anyHidden = false;
        foreach (var k in SurfaceIndex.All)
        {
            if (!SurfaceIndex.Present(b, k)) continue;
            if (ground.Length > 0) ground.Append(" · ");
            ground.Append(SurfaceIndex.ShortName(k));
            // 2026-12-14 Index 2.0: the best MULTIPLIER on the world ("best ×1.20"), or "absent".
            if (SurfaceIndex.Unlocked(b, k))
                ground.Append(Index2.Exists(b, k) ? $" best {Index2.Rich(Index2.BestMult(b, k))}" : " <color=#9FB4C8>absent</color>");
            else anyHidden = true;
        }
        Note(card, $"<color=#9FB4C8>Ground:</color> {(ground.Length > 0 ? ground.ToString() : "nothing of note")}");
        if (anyHidden)
            Note(card, "<size=10>Full index readings arrive with the deep survey you get on settling.</size>");

        // ---- The decision ----
        bool ok = HomeworldOnboarding.Eligible(b, out string why);
        if (!ok)
        {
            UIFactory.WrapText(sidePanel, $"<color=#FF6B61>You can't start here: {why}.</color>",
                               UITheme.SmallSize, UITheme.Text);
        }
        else
        {
            Note("Look around first: the map, its index overlays and its moons. Nothing is decided until you settle.");
            var settle = UIFactory.Button(sidePanel, "Settle here", () =>
            {
                var ui = HomeworldOnboardingUI.Instance;
                if (ui != null) ui.Settle(body);
            }, 38f);
            var simg = settle.GetComponent<Image>();
            if (simg != null) simg.color = new Color(0.16f, 0.48f, 0.26f, 1f);
            var sc = settle.colors;
            sc.normalColor = Color.white; sc.highlightedColor = Color.white; sc.selectedColor = Color.white;
            sc.pressedColor = new Color(0.8f, 0.8f, 0.8f, 1f);
            settle.colors = sc;
            var slbl = settle.GetComponentInChildren<TMP_Text>();
            if (slbl != null) slbl.fontStyle = FontStyles.Bold;
        }

        UIFactory.Button(sidePanel, "Keep looking", () =>
        {
            var ui = HomeworldOnboardingUI.Instance;
            if (ui != null) ui.KeepLooking();
        }, 30f);

        // Step between the candidates without going back out to the map.
        if (HomeworldOnboarding.Options.Count > 1)
        {
            var row = UIFactory.NewUI(sidePanel, "Browse");
            UIFactory.AddLayout(row, 26f);
            var hl = row.AddComponent<HorizontalLayoutGroup>();
            hl.spacing = 6; hl.childControlWidth = true; hl.childControlHeight = true; hl.childForceExpandWidth = true;
            UIFactory.Button(row.transform, "< Previous world", () =>
            {
                var ui = HomeworldOnboardingUI.Instance;
                if (ui != null) ui.Browse(body, -1);
            }, 26f);
            UIFactory.Button(row.transform, "Next world >", () =>
            {
                var ui = HomeworldOnboardingUI.Instance;
                if (ui != null) ui.Browse(body, 1);
            }, 26f);
        }

        Note("<size=10>Esc: keep looking.</size>");
    }
}
