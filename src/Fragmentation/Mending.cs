using System;
using KSP.Localization;
using UnityEngine;

namespace Fragmentation
{
    /// <summary>
    /// (Since 0.9.0) Torn parts mended by an engineer on EVA with the game's EVA repair kits, as the game has its own broken parts
    /// mended (a solar panel, a wheel, a parachute): a button on the part's menu, for a kerbal outside within a few metres of it, that
    /// says what it takes. Asked for in Fragmentation's issue 1 (Raptor22a, 2026-12-09): the worse the damage, the more stars and
    /// kits; past a point a part is beyond mending; more than a kerbal carries mends a share of it, a stack of four at a time.
    ///
    /// What it takes goes by how badly the part is hurt, 0 to 1 (see Reckon): the larger of the share of its skin gone over 60%,
    /// past which it is beyond mending, and how far it is pushed in (its deepest crush or dent) over half its size; a part only
    /// blackened, ground flat underneath or with a flap bent back counts as a little. Four repair kits for the whole of that,
    /// rounded up, and an engineer with as many stars as kits:
    ///
    ///     a small dent, a blackened panel, a flap bent back            1 kit     1 star
    ///     a tank torn open, a fifth of its skin gone                   2 kits    2 stars
    ///     a third gone                                                 3 kits    3 stars
    ///     up to 60% gone, or pushed in half its size                   4 kits    4 stars
    ///     more than 60% of its skin gone                               beyond mending
    ///
    /// An engine, a cabin or a command part takes twice the kits (up to 8: two of a kerbal's stacks of four, where the game asks
    /// for 4 at most) and a star more. The stars are asked for only where the game counts kerbals' experience (a career, or where it
    /// is switched on), as the game's own repairs ask for them; the Repair skill (an engineer's) is wanted anywhere, and the kits in
    /// the kerbal's own inventory. A kerbal with fewer kits than it takes uses them all and mends that share of it (2 kits of 4:
    /// half of what was done to it), and the button then says what the rest takes, worked out afresh from what is left: never more
    /// than the kits still owed (the share mended is never less than the kits' share, and the kits go by how hurt it is, not by
    /// steps), so that mending in stacks of four costs no more than at once.
    ///
    /// The button is put on the part itself (Part.Events), not on a module of this mod's: nothing is added to the part's modules,
    /// and nothing of it goes into the save (only events marked persistent are saved). What has been mended is in the save as the
    /// skin is (see Kept): a part mended whole has nothing left to keep.
    /// </summary>
    public static class Mending
    {
        public const string EventName = "FragmentationMend";
        const string KitPart = "evaRepairKit";
        /// <summary>More of its skin gone than this, and it is beyond mending.</summary>
        public const float TooFar = 0.6f;

        public struct Need
        {
            public bool can;            // whether it can be mended at all
            public int stars, kits;     // the engineer's stars it asks for (where the game counts them), and the repair kits
            public float hurt;          // how badly it is hurt, 0 to 1 (1: as much as can be mended)
            public string what;         // how it is, in a few words
        }

        /// <summary>What mending a hurt part takes (see the table above).</summary>
        public static Need Reckon(Part p, Hull hull, Hits hits)
        {
            var n = new Need();
            if (hull == null || !hull.Hurt) { n.what = "nothing to mend"; return n; }
            float lost = 1f - hull.Left, bent = hull.Bent;
            bool holed = hull.PanelsGone;
            string gone = Mathf.Max(1f, Mathf.Round(lost * 100f)).ToString("F0") + "% of its skin gone";
            if (lost > TooFar + 1e-4f) { n.what = gone; n.hurt = 1f; return n; }
            n.hurt = Mathf.Clamp(Mathf.Max(lost / TooFar, bent / 0.5f), 0.01f, 1f);
            bool complex = Complex(p, hull);
            // (a hair under the whole number before rounding up: a share mended to the kits' share exactly is not a kit more for it)
            int steps = Mathf.Clamp(Mathf.CeilToInt(n.hurt * 4f - 1e-3f), 1, 4);
            n.can = true;
            n.stars = Math.Min(5, steps + (complex ? 1 : 0));
            n.kits = Mathf.Clamp(Mathf.CeilToInt(n.hurt * (complex ? 8f : 4f) - 1e-3f), 1, complex ? 8 : 4);
            n.what = holed ? gone : bent > 0.1f ? "crushed in" : bent > 0f ? "dented" : "marked";
            return n;
        }

        /// <summary>An engine, a cabin or a command part: more to it than a tank's or a wing's skin.</summary>
        static bool Complex(Part p, Hull hull)
        {
            if (hull.plan != null && hull.plan.engine) return true;
            if (p == null) return false;
            return p.CrewCapacity > 0 || p.FindModuleImplementing<ModuleCommand>() != null || p.FindModuleImplementing<ModuleEngines>() != null;
        }

        /// <summary>Whether the game counts kerbals' experience here (a career, or where it is switched on): then the stars are asked for.</summary>
        static bool Counted()
        {
            try
            {
                Game g = HighLogic.CurrentGame;
                return g != null && g.Parameters.CustomParams<GameParameters.AdvancedParams>().KerbalExperienceEnabled(g.Mode);
            }
            catch (Exception) { return false; }
        }

        static string Kits(int n) => n == 1 ? "1 repair kit" : n + " repair kits";

        static string Title(Part p) => p == null ? "the part" : p.partInfo != null ? p.partInfo.title : p.name;

        /// <summary>What the button says: what mending it takes, or why it cannot be.</summary>
        static string Label(Need n)
        {
            if (!n.can) return "Beyond mending: " + n.what;
            return "Mend: " + Kits(n.kits) + (Counted() ? ", engineer level " + n.stars : "");
        }

        static BaseEvent Find(Part p)
        {
            if (p == null || p.Events == null) return null;
            for (int i = 0; i < p.Events.Count; i++)
            {
                BaseEvent e = p.Events.GetByIndex(i);
                if (e != null && e.name == EventName) return e;
            }
            return null;
        }

        /// <summary>
        /// The button on a hurt part's menu, put there if it is not (and taken off where mending is switched off), and what it says
        /// brought up to date while a kerbal is out: it is for a kerbal on EVA, and no one else sees it (from Hull.Update, twice a second).
        /// </summary>
        internal static void Offer(Hull hull)
        {
            Part p = hull.part;
            if (p == null || p.Events == null) return;
            BaseEvent e = Find(p);
            bool on = (Frag.Mends == null || Frag.Mends.Value) && hull.Hurt;
            if (!on)
            {
                if (e != null) { p.Events.Remove(e); Refresh(p); }
                return;
            }
            bool fresh = false;
            if (e == null)
            {
                var attr = new KSPEvent { guiActive = false, guiActiveUnfocused = true, externalToEVAOnly = true, unfocusedRange = 4f, guiName = "Mend", active = true };
                e = new BaseEvent(p.Events, EventName, () => Press(p), attr);
                p.Events.Add(e);
                fresh = true;
            }
            Vessel kerbal = FlightGlobals.ActiveVessel;
            if (kerbal != null && kerbal.isEVA)
            {
                string say = Label(Reckon(p, hull, p.GetComponent<Hits>()));
                if (e.guiName != say) e.guiName = say;
                // (within four metres of its skin, more or less: the menu measures from the part's own middle, which on a long tank is
                // further from a kerbal beside it than that)
                if (hull.plan != null) e.unfocusedRange = 4f + hull.plan.mid.magnitude + 0.5f * (hull.plan.hi - hull.plan.lo).magnitude;
            }
            if (fresh) Refresh(p);
        }

        /// <summary>The button taken off (the part's skin mended whole, or gone).</summary>
        internal static void Withdraw(Part p)
        {
            try
            {
                BaseEvent e = Find(p);
                if (e == null) return;
                p.Events.Remove(e);
                Refresh(p);
            }
            catch (Exception) { }
        }

        static void Refresh(Part p)
        {
            try { MonoUtilities.RefreshPartContextWindow(p); } catch (Exception) { }
        }

        static void Press(Part p)
        {
            try { Press(p, -1); }
            catch (Exception ex) { Frag.Log("mending " + Title(p) + " failed: " + ex); }
        }

        /// <summary>
        /// The button pressed by the kerbal flown: mend the part, or say why not (on the screen, and returned). With stars 0 or more
        /// (the development build's tests), the stars are asked for as in a career and the kerbal is taken to have so many.
        /// </summary>
        internal static string Press(Part p, int stars)
        {
            Vessel kerbal = FlightGlobals.ActiveVessel;
            if (kerbal == null || !kerbal.isEVA || kerbal.evaController == null) return Say("Only a kerbal on EVA can mend a part.");
            Hull hull = Hull.Of(p, false);
            Hits hits = p.GetComponent<Hits>();
            if (hull == null || !hull.Hurt) { Withdraw(p); return Say(Title(p) + " has nothing to mend."); }
            if (hits != null && (hits.gone || hits.doomed)) return Say(Title(p) + " cannot be mended now.");
            Need n = Reckon(p, hull, hits);
            if (!n.can) return Say(Title(p) + " is beyond mending: " + n.what + ".");
            // (as the game's own repairs go: the stars first, where they are counted; then the Repair skill; then the kits)
            float skill = stars >= 0 ? stars : kerbal.VesselValues.RepairSkill.value;     // -1 without the skill; 5 where experience is not counted
            if ((stars >= 0 || Counted()) && skill < n.stars) return Say(Localizer.Format("#autoLOC_246904", n.stars.ToString()));
            if (skill <= 0f) return Say(Localizer.Format("#autoLOC_6006098"));
            ModuleInventoryPart carried = kerbal.evaController.ModuleInventoryPartReference;
            int have = carried != null ? carried.TotalAmountOfPartStored(KitPart) : 0;
            if (have <= 0)
            {
                AvailablePart kit = PartLoader.getPartInfoByName(KitPart);
                return Say(Localizer.Format("#autoLOC_6006097", n.kits.ToString(), kit != null ? kit.title : KitPart));
            }
            int used = Math.Min(have, n.kits);
            float share = used / (float)n.kits;
            float leftBefore = hull.Left;
            carried.RemoveNPartsFromInventory(KitPart, used, true);
            bool whole = share >= 0.999f;
            if (whole) hull.Mend(); else hull.MendShare(share);
            whole = whole || !hull.Hurt;
            Ease(hits, share, whole);
            string said;
            if (whole)
            {
                Withdraw(p);
                said = Title(p) + " mended, with " + Kits(used) + ".";
            }
            else
            {
                Need rest = Reckon(p, hull, hits);
                said = Title(p) + " mended in part, with " + used + " of the " + Kits(n.kits) + " it takes: the rest takes " + Kits(rest.kits) +
                    (Counted() && rest.stars != n.stars ? " (engineer level " + rest.stars + ")" : "") + ".";
                BaseEvent e = Find(p);
                if (e != null) e.guiName = Label(rest);
            }
            Frag.Log("mended " + Title(p) + " (" + n.what + ") with " + used + " of " + n.kits + " kits, " + (whole ? "whole" : (share * 100f).ToString("F0") + "%") +
                ": its skin " + (leftBefore * 100f).ToString("F0") + "% there before, " + (whole ? 100f : hull.Left * 100f).ToString("F0") + "% after");
            return Say(said);
        }

        /// <summary>What the physics side keeps of a part's hurt eased by the share mended (all of it, mended whole): how hurt and how
        /// crushed it is, its leaks, what holds it to its parent (see Crashes.Stiffen).</summary>
        static void Ease(Hits h, float share, bool whole)
        {
            if (h == null) return;
            float keep = whole ? 0f : 1f - share;
            h.damage *= keep;
            h.crushed *= keep;
            h.hardest *= keep;
            if (whole)
            {
                h.hull = null;                  // (mended whole: the skin goes, and a new one is made the next time it is hurt)
                h.bite = 0f;
                h.owed = 0f;
                h.shed = 0;
                h.sever = false;
                h.hullMissed = false;
                Crashes.Seal(h);
            }
            Crashes.Stiffen(h);
        }

        static string Say(string text)
        {
            try { ScreenMessages.PostScreenMessage(text, 6f, ScreenMessageStyle.UPPER_CENTER); } catch (Exception) { }
            return text;
        }
    }
}
