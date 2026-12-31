using System;
using System.Collections.Generic;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Fragmentation
{
    /// <summary>
    /// (0.10.0) Craft that break under what they carry in flight: see Strain for how that is worked out. The craft is held stiff, as Kerbal
    /// Joint Reinforcement holds it, until something carries more than it takes; then that goes: a joint lets go, or a tank tears across,
    /// each half of the craft keeping its own torn end. One thing at a time: what is left is worked out anew, and goes on breaking up or
    /// does not.
    /// </summary>
    public sealed partial class Crashes
    {
        readonly Dictionary<Vessel, Strain> strains = new Dictionary<Vessel, Strain>();
        readonly List<Vessel> strainsGone = new List<Vessel>();
        bool strained;
        public static long StrainTicks, StrainSteps;
        public static bool HoldStiff = true;          // the craft held stiff by handing each joint's load across it (see Strain.Hold)
        public static bool LetSnap = true;            // and let break under what it carries
        static int reinforced = -1;                   // whether another mod holds the joints stiff already (Kerbal Joint Reinforcement): looked up once

        /// <summary>Whether another mod that makes joints stiff is installed: it is left to that one.</summary>
        static bool Reinforced
        {
            get
            {
                if (reinforced < 0)
                {
                    reinforced = 0;
                    try
                    {
                        foreach (AssemblyLoader.LoadedAssembly a in AssemblyLoader.loadedAssemblies)
                            if (a != null && a.name != null && a.name.StartsWith("KerbalJointReinforcement", StringComparison.OrdinalIgnoreCase)) reinforced = 1;
                    }
                    catch (Exception) { }
                }
                return reinforced > 0;
            }
        }

        void StrainStart()
        {
            try { TimingManager.FixedUpdateAdd(TimingManager.TimingStage.FashionablyLate, StrainStep); strained = true; }
            catch (Exception ex) { Frag.Log("craft will not break under load: " + ex.Message); }
        }

        void StrainStop()
        {
            if (strained) { try { TimingManager.FixedUpdateRemove(TimingManager.TimingStage.FashionablyLate, StrainStep); } catch (Exception) { } }
            strained = false;
            strains.Clear();
        }

        /// <summary>Whether a craft is one whose loads can be worked out: flying free, with nothing under it that pushes back.</summary>
        static bool Flies(Vessel v)
        {
            if (!Eligible(v) || v.parts.Count < 2 || v.HoldPhysics) return false;
            return !(v.Landed || v.Splashed || v.situation == Vessel.Situations.PRELAUNCH);
        }

        /// <summary>
        /// Every step, once every part has said what pushes on it and before the game hands that to the physics (the game's own stage
        /// just before its FlightIntegrator's).
        /// </summary>
        void StrainStep()
        {
            if (Frag.On == null || !Frag.On || TestOff || !FlightGlobals.ready) return;
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                float dt = Time.fixedDeltaTime, now = Time.fixedTime;
                bool stiff = HoldStiff && Frag.Stiff != null && Frag.Stiff && !Reinforced, snaps = LetSnap && Frag.Snaps != null && Frag.Snaps && !CheatOptions.UnbreakableJoints;
                if (!stiff && !snaps) { strains.Clear(); return; }
                List<Vessel> loaded = FlightGlobals.VesselsLoaded;
                for (int k = 0; k < loaded.Count; k++)
                {
                    Vessel v = loaded[k];
                    if (!Flies(v)) continue;
                    if (!strains.TryGetValue(v, out Strain s)) strains[v] = s = new Strain(v);
                    if (v.IgnoreSpeedActive) { s.Unknown(); continue; }
                    if (!s.Reckon(dt)) continue;
                    if (snaps) Watched(v, s, dt, now);
                    if (stiff) s.Hold();
#if DEV
                    if (s.known) s.Peaks(Time.time);
#endif
                }
                strainsGone.Clear();
                foreach (Vessel v in strains.Keys) if (v == null || !v.loaded || v.packed) strainsGone.Add(v);
                foreach (Vessel v in strainsGone) strains.Remove(v);
            }
            catch (Exception ex)
            {
                if (!complained) Debug.LogError("[Fragmentation] " + ex);
                complained = true;
            }
            StrainTicks += System.Diagnostics.Stopwatch.GetTimestamp() - began;
            StrainSteps++;
        }

        // ================================================================== what gives way

        /// <summary>What was found to give way in one step, to go in this mod's own part of the next (see Give). All places and ways in the part's own axes.</summary>
        struct Giving
        {
            public Part part;
            public bool wall;                         // its wall, torn across; else its joint with the part it hangs from
            public Vector3 at, way;                   // where; and which way: out of the part (a joint), toward its top (a wall)
            public Vector3 pulled;                    // the side of it that is pulled apart as it bends
            public float wide, load, bend, takes, wind, felt;
        }
        Giving giving;
        bool gives;
        float gaveAt = -10f;
        public static int Snapped, Ripped;

        /// <summary>One craft's loads looked at: whether anything has carried too much for long enough, and the craft made ready where it soon may.</summary>
        void Watched(Vessel v, Strain s, float dt, float now)
        {
            if (gives || s.badly <= 0f) return;
            // (its parts' skins are cut into panels on another thread, and drawn ahead a part a frame: asked for in good time)
            if (s.Worst > 0.35f) { Wreck w = Arm(v, now, true); w.riskUntil = Mathf.Max(w.riskUntil, now + 1.5f); }
            // (nothing goes while something not known of pushes on the craft, in its first seconds here, or right after it has come apart)
            if (s.knownFor < 0.08f || now - s.since < Strain.Settles || now - s.changed < 0.12f || now - gaveAt < 0.05f) return;
            Strain.Link l = s.Goes(dt, Frag.Times(Frag.Tough) * Frag.Times(Frag.Joints), out bool wall);
            if (l == null || l.part == null) return;
            Transform t = l.part.transform;
            Vector3 at = wall ? l.mid + l.axis * l.wallAt : l.at, way = wall ? l.axis : -l.way;
            // (what is beyond the place is turned over by the bending there: the side it opens on is the other from the one it falls to)
            Vector3 beyond = wall ? (l.wallTop ? l.axis : -l.axis) : l.way, falls = Vector3.Cross(wall ? l.wallWay : l.bendWay, beyond);
            giving = new Giving
            {
                part = l.part, wall = wall, at = t.InverseTransformPoint(s.Place(at)), way = t.InverseTransformDirection(s.Way(way)).normalized,
                pulled = t.InverseTransformDirection(s.Way(-falls)).normalized, wide = wall ? l.bore : l.wide, load = wall ? l.wall : l.load,
                bend = wall ? l.wallBend : l.bend, takes = wall ? l.wallTakesBend : l.takesBend, wind = s.wind, felt = s.gains.magnitude / 9.81f,
            };
            gives = true;
        }

        /// <summary>What was found to give way in the step before goes now: in this mod's own part of the step, where the game's craft may be split.</summary>
        void Give(float now)
        {
            if (!gives) return;
            gives = false;
            Part p = giving.part;
            if (p == null || p.State == PartStates.DEAD || p.vessel == null || p.vessel.packed) return;
            long t = Prof.Now;
            gaveAt = now;
            didSever = true;
            if (!giving.wall || !Rip(giving, now)) Snap(giving, now);
            Prof.Add(Prof.Sever, t);
        }

        static string Title(Part p) => p != null && p.partInfo != null ? p.partInfo.title : "a part";

        /// <summary>A craft a break has just made, or left: worked out from the next step on without the wait of one fresh in the scene, and watched, since it is falling.</summary>
        void Adopt(Part p, float now)
        {
            if (p == null || p.vessel == null || p.State == PartStates.DEAD) return;
            if (!strains.TryGetValue(p.vessel, out Strain s)) strains[p.vessel] = s = new Strain(p.vessel);
            s.since = now - 10f;
            Wreck w = Arm(p.vessel, now, true);
            w.riskUntil = Mathf.Max(w.riskUntil, now + 4f);
        }

        /// <summary>A joint lets go: the part and all beyond it come away from what they hung from, the skin round the joint torn where it was pulled apart.</summary>
        void Snap(Giving g, float now)
        {
            Part p = g.part, other = p.parent;
            if (other == null)
            {
                // (a wall that cannot be torn, of the part the whole craft hangs from: the joint nearest it goes instead)
                Part near = null;
                float least = float.MaxValue;
                foreach (Part child in p.children)
                {
                    if (child == null || child.rb == null) continue;
                    Vector3 to = JoinedAt(p, child);
                    float far = (to - g.at).sqrMagnitude;
                    if (far < least) { least = far; near = child; g.at = child.transform.InverseTransformPoint(p.transform.TransformPoint(to)); }
                }
                if (near == null) return;
                g.way = near.transform.InverseTransformDirection(p.transform.position - near.transform.position).normalized;
                g.pulled = near.transform.InverseTransformDirection(p.transform.TransformDirection(g.pulled));
                g.part = near; g.wall = false;
                other = p; p = near;
            }
            else if (g.wall) { g.wall = false; g.at = JoinedAt(p, other); g.way = (g.at - Vector3.zero).sqrMagnitude > 1e-4f ? g.at.normalized : g.way; }
            Transform t = p.transform;
            Vector3 at = t.TransformPoint(g.at), way = t.TransformDirection(g.way), pulled = t.TransformDirection(g.pulled);
            string what = Title(p), from = Title(other);
            Note(what + " snaps off " + from + " at " + p.vessel.altitude.ToString("F0") + " m: " + g.bend.ToString("F0") + " kN m of bending where it takes " + g.takes.ToString("F0") + " (" + g.load.ToString("F1") + " of all it takes), "
                 + g.wind.ToString("F0") + " kPa of wind across it, " + g.felt.ToString("F1") + " g");
            // (the game's own word for it, for its flight log and for mods that listen)
            try { GameEvents.onJointBreak.Fire(new EventReport(FlightEvents.JOINTBREAK, p, what, from)); } catch (Exception) { }
            Rigidbody rb = BodyOf(p);
            Vector3 going = rb != null ? rb.GetPointVelocity(at) : Vector3.zero;
            float area = Wrenched(p, at, way, pulled, now) + Wrenched(other, at, -way, pulled, now);
            // (a joint's rivets and rim go with a bang whether or not its skin tears: as much as a hand's width of it all round)
            Sounds.Tear(at, Mathf.Clamp(area + 0.4f * g.wide, 0.2f, 4.7f));
            Shower(at, way, going, g.wide);
            Parting(p);
            try { p.decouple(); } catch (Exception ex) { Note("could not part " + what + ": " + ex.Message); }
            Snapped++;
            Adopt(p, now);
            Adopt(other, now);
            // (what the tanks on either side of it held: one throw of the dice for both, so that a joint either burns or does not)
            if (Frag.Fires && g.wide > 0.3f)
            {
                float roll = Random.value;
                Holed(p, other, at, way, g.wide, HoledShare, roll, now);
                Holed(other, p, at, -way, g.wide, HoledShare, roll, now);
            }
        }

        // ---- what was in the tanks
        readonly List<Pouring> pourings = new List<Pouring>();
        public static float HoledShare = 0.6f;           // how often a tank beside a joint that snapped is holed by it

        /// <summary>
        /// Whether what comes out of a tank torn open in flight catches: not always. Torn metal makes sparks, and a burning engine near by is a
        /// flame, but most of what comes out is swept away behind before it has mixed; Challenger's tank burned with the boosters' flames on
        /// it, and tanks torn by the air alone have left white clouds. What lights itself always does; fuel alone seldom; what has no air
        /// to burn in and nothing of its own to burn with, never.
        /// </summary>
        static float Catches(Part p, Vector3 at, float wide, Vessel other)
        {
            if (Hypergolic(p)) return 1f;
            bool breathes = Breathes(p), oxidiser = Oxidiser(p) > 1.0;
            double fuel = Propellant(p), solid = Propellant(p, true);
            float flame = Mathf.Max(FlameNear(p.vessel, at, 8f + 3f * wide), FlameNear(other, at, 8f + 3f * wide));
            // (solid propellant burns on if it was burning, and does not begin to because its case is torn)
            if (solid > 0.5 * fuel) return flame > 0f ? 1f : 0.1f;
            if (!breathes && !oxidiser && Mono(p) < 0.5 * fuel) return 0f;
            float chance = oxidiser ? 0.22f : Mono(p) > 0.5 * fuel ? 0.15f : 0.1f;
            chance += 0.35f * flame;
            // (the air itself is hot where a craft comes in from space: from 800 K on its skin, all of it at 1,300)
            chance += 0.4f * Mathf.Clamp01(((float)p.skinTemperature - 800f) / 500f);
            return Mathf.Clamp((breathes ? chance : 0.6f * chance) * Frag.Times(Frag.Burning), 0f, 0.95f);
        }

        /// <summary>Whether an engine of a craft burns within so far of a place: 1 if it does, 0 if not.</summary>
        static float FlameNear(Vessel v, Vector3 at, float within)
        {
            if (v == null) return 0f;
            foreach (Part p in v.parts)
            {
                if (p == null || (p.transform.position - at).sqrMagnitude > (within + 6f) * (within + 6f)) continue;
                for (int i = 0; i < p.Modules.Count; i++)
                    if (p.Modules[i] is ModuleEngines e && e.EngineIgnited && e.finalThrust > 0.5f)
                    {
                        if (e.thrustTransforms == null || e.thrustTransforms.Count == 0 || e.thrustTransforms[0] == null) return 1f;
                        if ((e.thrustTransforms[0].position - at).sqrMagnitude < within * within) return 1f;
                    }
            }
            return 0f;
        }

        /// <summary>Whether a tank has just gone up within reach of a place: what streams out there catches from it.</summary>
        bool Beside(Vector3 at, float now)
        {
            for (int n = bursts.Count - 1; n >= 0; n--)
            {
                Blown b = bursts[n];
                if (now - b.at > 0.6f || b.body == null) continue;
                if (((Vector3)b.body.GetWorldSurfacePosition(b.lat, b.lon, b.alt) - at).sqrMagnitude < b.reach * b.reach) return true;
            }
            return false;
        }

        /// <summary>A tank open to the air in flight: what is in it comes out, in a moment or over some seconds, and is alight or not (see Leaks, which empties it, and Say, which shows it).</summary>
        void Opened(Wreck w, Hits h, Vector3 at, Vector3 outOf, float wide, float empties, bool lit, float now)
        {
            Part p = h.part;
            if (!Frag.Fires || h.leaking || h.gone || h.doomed) return;
            double had = Propellant(p);
            if (had < 5.0) return;
            bool solid = Propellant(p, true) > 0.5 * had;
            if (solid && !lit) return;                // (it does not run out)
            h.leaking = true;
            Split++;
            var leak = new Leak
            {
                h = h, wreck = w, local = p.transform.InverseTransformPoint(at), dir = p.transform.InverseTransformDirection(outOf).normalized, began = now, had = had,
                lit = lit, aloft = true, empties = empties, wide = wide,
                // (alight, the rest goes up in a moment: it has mixed with the air it is torn through by then; what does not catch runs out until next to none is left)
                until = now + (lit ? Random.Range(0.06f, 0.45f) : 5f * empties),
            };
            if (solid) { leak.tint = 1; leak.shade = 0.8f; leak.warm = 0.05f; }
            else if (Mono(p) > 0.5 * had) { leak.tint = 2; leak.shade = 0.75f; leak.warm = 0f; }
            leaks.Add(leak);
            Note(Title(p) + " is open: " + had.ToString("F0") + " kg in it " + (lit ? "catches" : "streams out behind, not alight"));
        }

        /// <summary>The tanks at a joint that snapped (each side's part, or the one next to it through a decoupler or the like): each holed by it or not.</summary>
        void Holed(Part p, Part beside, Vector3 at, Vector3 way, float wide, float chance, float roll, float now)
        {
            for (int hop = 0; hop < 2 && p != null; hop++)
            {
                if (Propellant(p) > 20.0)
                {
                    if (Random.value > chance) return;
                    Wreck w = Arm(p.vessel, now, true);
                    Hits h = p.GetComponent<Hits>();
                    if (h != null) Opened(w, h, at, way, Mathf.Clamp(0.12f * wide, 0.1f, 0.6f), Random.Range(1.2f, 3.5f), roll < Catches(p, at, wide, beside != null ? beside.vessel : null), now);
                    return;
                }
                // (next to it, away from the joint: what is joined to its other end)
                Part next = null;
                foreach (AttachNode n in p.attachNodes)
                    if (n != null && n.attachedPart != null && n.attachedPart != beside && n.nodeType == AttachNode.NodeType.Stack && n.attachedPart.vessel == p.vessel) { next = n.attachedPart; break; }
                if (p.FindModuleImplementing<ModuleEngines>() != null) return;       // (an engine between: its tank is behind it, not at the joint)
                beside = p;
                p = next;
            }
        }

        /// <summary>The skin of one of the two parts at a joint that let go, torn and bent where it was pulled apart (returns how much went, m²).</summary>
        float Wrenched(Part p, Vector3 at, Vector3 outOf, Vector3 pulled, float now)
        {
            try
            {
                Wreck w = Arm(p.vessel, now, true);
                Hits h = p.GetComponent<Hits>();
                if (h == null || h.gone || h.doomed || h.plan == null || !h.plan.ready || h.plan.failed || h.plan.engine) return 0f;
                Hull hull = HullFor(h);
                if (hull == null) return 0f;
                float had = hull.Left;
                if (hull.Wrench(at, outOf, pulled, 0.45f) == 0) return 0f;
                float area = (had - hull.Left) * hull.plan.area;
                h.damage = Mathf.Max(h.damage, 0.15f);
                h.why = "being torn off";
                SpawnTorn(w, h, hull);
                return area;
            }
            catch (Exception ex) { Note("could not tear the skin at a joint: " + ex.Message); return 0f; }
        }

        /// <summary>The small stuff of a joint: rivets, bolts, scraps of its rim, thrown off all round it.</summary>
        static void Shower(Vector3 at, Vector3 way, Vector3 going, float wide)
        {
            Vector3 a = Vector3.Cross(way, Mathf.Abs(way.y) < 0.9f ? Vector3.up : Vector3.right).normalized, b = Vector3.Cross(way, a);
            int places = Mathf.Clamp(Mathf.RoundToInt(6f * wide), 4, 20);
            for (int k = 0; k < places; k++)
            {
                float turn = Random.Range(0f, 2f * Mathf.PI);
                Vector3 off = a * Mathf.Cos(turn) + b * Mathf.Sin(turn), from = at + off * (0.5f * wide);
                Vector3 v = going + off * Random.Range(1f, 7f) + way * Random.Range(-2f, 2f);
                float roll = Random.value;
                Bits.Emit(from, v, 2.5f, Random.Range(1, 4), 0.015f, 0.12f * Mathf.Sqrt(wide), roll < 0.5f ? Bits.Kind.Metal : roll < 0.8f ? Bits.Kind.Bolt : Bits.Kind.Foil, 0f, 0f);
            }
        }

        /// <summary>
        /// A tank tears across. The panels its tear runs through part, some of them flying off; the longer end keeps the part, and all that is
        /// joined to it there; the other end goes with what is joined to that, drawn on it (see Stump), or, with nothing on it, falls away
        /// by itself. False where it cannot be torn (its skin not cut yet, or not to be read): then its joint goes.
        /// </summary>
        bool Rip(Giving g, float now)
        {
            Part p = g.part;
            Wreck w = Arm(p.vessel, now, true);
            Hits h = p.GetComponent<Hits>();
            if (h == null || h.gone || h.doomed || h.plan == null || !h.plan.ready || h.plan.failed) return false;
            Hull hull = HullFor(h);
            if (hull == null || hull.Left < 0.6f) return false;
            Transform t = p.transform;
            Vector3 mid = 0.5f * (hull.plan.lo + hull.plan.hi), half = 0.5f * (hull.plan.hi - hull.plan.lo);
            float length = 2f * (Mathf.Abs(g.way.x) * half.x + Mathf.Abs(g.way.y) * half.y + Mathf.Abs(g.way.z) * half.z);
            // (not on the very place the reckoning looks at, a quarter along, its middle or three quarters: anywhere about there)
            float cut = Mathf.Clamp(Vector3.Dot(g.at - mid, g.way) + Random.Range(-0.09f, 0.09f) * length, -0.32f * length, 0.32f * length);
            Vector3 place = mid + g.way * cut;
            float top = 0.5f - cut / Mathf.Max(0.1f, length);                    // how much of it is beyond the tear, toward its top
            bool Above(Vector3 local) => Vector3.Dot(local - place, g.way) > 0f;
            bool parentTop = p.parent != null && Above(JoinedAt(p, p.parent));
            bool keepTop = Mathf.Abs(top - 0.5f) < 0.04f && p.parent != null ? parentTop : top > 0.5f;
            // ---- who is joined to the end that goes
            Part host = null;
            float most = 0f;
            bool letGo = p.parent != null && parentTop != keepTop;
            if (letGo && p.attachMode == AttachModes.STACK) { host = p.parent; most = float.MaxValue; }
            var goes = new List<Part>();
            foreach (Part child in p.children)
            {
                if (child == null || child.State == PartStates.DEAD || Above(JoinedAt(p, child)) == keepTop) continue;
                goes.Add(child);
                float heavy = child.mass + child.GetResourceMass();
                foreach (Part next in child.children) if (next != null) heavy += next.mass + next.GetResourceMass();
                if (child.attachMode == AttachModes.STACK && child.rb != null && heavy > most) { most = heavy; host = child; }
            }
            Vector3 at = t.TransformPoint(place), way = t.TransformDirection(g.way), pulled = t.TransformDirection(g.pulled);
            Rigidbody rb = BodyOf(p);
            Vector3 going = rb != null ? rb.GetPointVelocity(at) : Vector3.zero;
            Note(Title(p) + " tears across at " + p.vessel.altitude.ToString("F0") + " m, " + ((keepTop ? top : 1f - top) * 100f).ToString("F0") + "% of it left on " + (keepTop ? "its top" : "its foot") + ": " + g.bend.ToString("F0")
                 + " kN m of bending where it takes " + g.takes.ToString("F0") + " (" + g.load.ToString("F1") + " of all it takes), " + g.wind.ToString("F0") + " kPa of wind across it, " + g.felt.ToString("F1") + " g; the other end "
                 + (host != null ? "goes with " + Title(host) : "falls away"));
            try { GameEvents.onJointBreak.Fire(new EventReport(FlightEvents.JOINTBREAK, p, Title(p), host != null ? Title(host) : Title(p))); } catch (Exception) { }
            // ---- its skin: the panels on the tear, some flying off, the rest left on whichever end they are more of; then the end that goes
            float had = hull.Left;
            hull.Shown();
            hull.CutRing(at, way, Torn.Broken, 0.45f);
            List<int> off = hull.Beyond(at, keepTop ? -way : way);
            float perArea = Mathf.Max(0.0005f, FullMass(h)) / Mathf.Max(0.05f, hull.plan.area);
            if (host != null && off.Count > 0)
            {
                Mesh mesh = hull.PieceOf(off, 0f, 0f, out Vector3 middle, out Quaternion turn, out Vector3 _, out float area, out Material[] painted, out Color[] tints);
                Stump.On(host, mesh, middle, turn, painted, tints, Mathf.Max(0.003f, perArea * area), area);
            }
            hull.Off(off, host != null);
            hull.Frayed(at, way, pulled, 0.4f);
            hull.ripped = true;
            h.why = "being torn across";
            h.damage = Mathf.Max(h.damage, 0.45f);
            Sounds.Tear(at, Mathf.Clamp((had - hull.Left) * hull.plan.area * 0.5f + g.wide, 1f, 4.7f));
            Shower(at, way, going, g.wide);
            // ---- what was in it: alight, it all goes up where it tore, both ends' together (Opened, GoUp); not, each end's pours out of that end
            bool lit = Frag.Fires && Propellant(p) > 20.0 && Random.value < Catches(p, at, g.wide, null);
            bool solid = Propellant(p, true) > 0.5 * Propellant(p);
            float stays = Mathf.Clamp01(keepTop ? top : 1f - top), hole = Mathf.Clamp(0.3f * g.wide, 0.15f, 2f);
            double poured = 0.0;
            if (!lit && p.Resources != null)
                foreach (PartResource r in p.Resources)
                {
                    if (r == null || r.info == null || r.amount <= 0.0 || Keystone.Propellants.What(r.resourceName) == Keystone.Stuff.Electric) continue;
                    double lost = r.amount * (1.0 - stays);
                    r.amount -= lost;
                    if (Burns(r)) poured += lost * r.info.density * 1000.0;
                }
            // (a tank torn right across is as good as emptied in a second or two: turned over by the air at some g, there is nothing to hold it in)
            float empties = Random.Range(0.5f, 1.1f) * Mathf.Sqrt(Mathf.Max(0.5f, length));
            if (host != null && !solid && poured > 5.0 && Frag.Fires)
                pourings.Add(new Pouring { on = host, local = host.transform.InverseTransformPoint(at), left = (float)poured, empties = empties, wide = hole, id = (int)p.flightID * 7 + 5 });
            Ripped++;
            SpawnTorn(w, h, hull);
            HullPlan plan = hull.plan;
            float kick = Random.Range(3f, 7f);
            Later(() => { if (p != null && p.State != PartStates.DEAD) Frames.Throw(plan, p.transform.TransformPoint(place), p.transform.rotation, going, kick, Random.Range(1, 3), Random.Range(1, 4), 0f, p); });
            // ---- and the craft comes apart there: what was joined to the end that goes goes with it, or, small and with nothing on it, to pieces
            foreach (Part child in goes)
            {
                Hits ch = child.GetComponent<Hits>();
                float skin = ch != null && ch.plan != null && ch.plan.ready ? ch.plan.area : 99f;
                if (child != host && child.children.Count == 0 && ch != null && !ch.gone && !ch.doomed && child.mass < 0.2f && skin < 2.5f && Propellant(child) < 20.0)
                {
                    ch.why = "the end of the tank it was fixed to going";
                    Break(w, ch, false);
                    continue;
                }
                Parting(child);
                try { child.decouple(); } catch (Exception ex) { Note("could not part " + Title(child) + ": " + ex.Message); }
                Adopt(child, now);
            }
            Part was = letGo ? p.parent : null;
            if (letGo)
            {
                Parting(p);
                try { p.decouple(); } catch (Exception ex) { Note("could not part " + Title(p) + ": " + ex.Message); }
            }
            Adopt(p, now);
            if (was != null) Adopt(was, now);
            Opened(Arm(p.vessel, now, true), h, at, keepTop ? -way : way, hole, empties, lit, now);
            return true;
        }

#if DEV
        internal Strain StrainOf(Vessel v) => v != null && strains.TryGetValue(v, out Strain s) ? s : null;
#endif
    }
}
