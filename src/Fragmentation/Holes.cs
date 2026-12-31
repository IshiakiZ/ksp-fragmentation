using System;
using System.Reflection;
using System.Collections.Generic;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Fragmentation
{
    /// <summary>
    /// (0.9.0, 2026-12-18) Where a round goes through a part. BD Armory makes the hit (its damage, its flash, a flat mark on the
    /// skin) and the explosions mod tells this one of it, with the round, in the physics step it struck (VolumetricExplosions'
    /// Sources.Holed, its way in's Level 10). What a round does to a thin metal skin is known from test firings and the papers on
    /// the Research page (Bullets): it punches a clean hole going in, a ring of paint knocked off round it, and bends the metal it
    /// pushes ahead of it into petals going out, rougher than the hole it went in by, its petals bent the way it was going. What a
    /// tank holds is what matters more: a liquid stops a rifle round within a metre (its drag, a liquid's density times the round's
    /// face, slows it as e to the minus its path over 2m/(rho Cd A)), a cannon shell gets through a small tank much slowed, and the
    /// speed it loses goes into the liquid as a shock and a cavity that bulge and tear the far wall (hydrodynamic ram, the main
    /// way aircraft wing tanks are lost to gunfire): the exit is torn far bigger than the round, and a tear longer than the crack
    /// a tank's pressure drives (its walls' fracture toughness against the hoop stress) bursts the tank. BD Armory reckons a part's
    /// skin, not what it holds, so its rounds go through a full tank as through an empty one: the speed a round leaves the part at
    /// is answered back, and BD Armory's round is slowed or stopped so (Frag.Stops off: left as BD Armory has it).
    ///
    /// The holes are drawn as one mesh a part, in the part's own axes (so they go where it goes): for each, a black core (the hole:
    /// the skin is not cut), a ring of bare metal or soot about it, and its petals (two sides each: the paint outside, in the
    /// part's own material and the texture where they were torn from, and bare metal inside), bent about their roots and curled.
    /// A round's hole is small: the mesh is not drawn where the biggest hole on the part would be under a pixel or two.
    /// </summary>
    public sealed class Holes : MonoBehaviour
    {
        // ---- the figures (see the Research page, Bullets)
        /// <summary>The share of a part's dry mass that is its skin (the rest its rings, domes, stringers and fittings): a tank's
        /// skin as thick as that leaves an FL-T400's 4.7 mm, a Falcon 9's.</summary>
        public static float SkinShare = 0.5f;
        /// <summary>Of the speed's energy a round gives up in the last RamNear metres of liquid before the far wall, the share that
        /// goes into bulging and tearing that wall.</summary>
        public static float RamShare = 0.25f, RamNear = 0.4f;
        /// <summary>The skin's metal: yield stress (Pa), the strain it tears at as it is bulged, and its fracture toughness (Pa m^0.5,
        /// an aluminium alloy, 2219 or 2024).</summary>
        public static float Yield = 3e8f, Strain = 0.2f, Toughness = 3e7f;
        /// <summary>Most holes drawn on one part (more are reckoned, not drawn).</summary>
        public static int MostHoles = 300;
        /// <summary>How far off a hole is drawn: so many times its radius (1200: about a pixel and a half across, at a 60 degree view
        /// on a screen 1080 high).</summary>
        public static float SeenOut = 1200f;
        /// <summary>(2026-12-18) Holes cut into the part's own skin where it is drawn by this mod (Hull.Holed), the metal about them
        /// bent; off, or where it cannot be (a part whose meshes move, an engine, its plan not ready): drawn as marks on it.</summary>
        public static bool CutIn = true;

        // ---- what was done (for the readouts)
        internal static int Shots, Through, Stopped, Exits, Tears, Bursts, Faults, CutHoles, Marked, DecalsLetGo, Leaks;
        // ((2026-12-18) the ram's peak pressure over the air at the last torn tank, Pa; aluminium's stiffness, Pa)
        internal static float LastPeak;
        const float Stiffness = 7e10f;
        internal static string Last = "";
#if DEV
        // (for the log: the plan a shot's skin was reckoned from, the part's mass and meshes as it struck)
        internal static string Seen = "";
#endif

        Part part;
        MeshFilter filter;
        MeshRenderer drawn;
        Mesh mesh;
        int holes;
        float biggest;
        bool dirty;
        float lookAt;
        List<MeshFilter> filters;
        readonly List<Vector3> V = new List<Vector3>(), N = new List<Vector3>();
        readonly List<Vector2> U = new List<Vector2>();
        readonly List<Vector4> T = new List<Vector4>();
        readonly List<List<int>> subs = new List<List<int>>();
        readonly List<Material> mats = new List<Material>();

        const int Core = 0, Bare = 1, Soot = 2;
        static Material black, metal, soot;

        // ================================================================== a round strikes

        /// <summary>
        /// A round struck a part: where (in the scene), the way out of the face it struck, its motion (m/s, the scene's frame; zero
        /// if not known), its calibre (mm), its mass (kg, 0 if not known) and what it is (bits: 1 explosive, 2 starts fires, 4 a
        /// sabot's dart, 8 it is BD Armory's own round, found, 16 BD Armory has it gone on through the skin). Answers with the speed
        /// it leaves the part at (0: stopped in it), or less than 0 to leave BD Armory's round as it is: -1 with nothing reckoned,
        /// below that (2026-12-18) -1 less the speed it left a part holding nothing at, by this mod's reckoning of its skin, for
        /// the parts behind it.
        /// </summary>
        public static float Shot(Part p, Vector3 at, Vector3 face, Vector3 going, float caliber, float mass, int kind)
        {
            try
            {
                float on = ShotNow(p, at, face, going, caliber, mass, kind);
#if DEV
                Frag.Log("hole (kind " + kind + "): " + Last + " -> " + (on < -1f ? "left as it was, on at " + (-1f - on).ToString("F0") + " m/s" : on < 0f ? "left as it was"
                         : on.ToString("F0") + " m/s") + " [" + Seen + "]");
#endif
                return on;
            }
            catch (Exception ex)
            {
                if (Faults++ == 0) Frag.Log("a round's hole could not be made: " + ex);
                return -1f;
            }
        }

        static float ShotNow(Part p, Vector3 at, Vector3 face, Vector3 going, float caliber, float mass, int kind)
        {
            if (!Frag.On || !Frag.Holes || p == null || p.transform == null || p.vessel == null || p.vessel.packed || p.vessel.isEVA) return -1f;
            Shots++;
            bool found = (kind & 8) != 0, wentOn = (kind & 16) != 0, he = (kind & 1) != 0, fiery = (kind & 2) != 0, dart = (kind & 4) != 0;
            float calMm = Mathf.Clamp(caliber, 2f, 500f), cal = calMm * 0.001f;
            // (a dart is a sabot's, 20 mm across or more: BD Armory calls a round a sabot by its mass for its calibre, and with its own
            // lists' masses some rifle rounds come out so, its 7.62x39 mm round at 96.5 g)
            dart = dart && calMm >= 20f;
            // (a round's mass from its calibre where it is not known, and where BD Armory's is far off a round of that size: some of its
            // own lists have a 9 mm bullet of 114 grams and a 7.62x39 of 96.5, against 8 to 10 g; real rounds are within half and
            // 1.6 times this guess. A sabot's dart is a long rod, some twenty calibres long, of tungsten or uranium: up to 25 times
            // it (BD Armory's 120 mm dart, 27 mm across, 4.9 kg, was taken as 1.06))
            float guess = 1.8e-5f * calMm * calMm * calMm;
            float m = mass > 0f ? Mathf.Clamp(mass, (dart ? 0.3f : 0.5f) * guess, (dart ? 25f : 1.6f) * guess) : (dart ? 12f : 1f) * guess;
            face = face.sqrMagnitude > 1e-6f ? face.normalized : -going.normalized;
            Rigidbody body = p.Rigidbody;
            Vector3 partGoing = (body != null ? body.velocity : Vector3.zero) + (Vector3)Krakensbane.GetFrameVelocity();
            Vector3 rel = going.sqrMagnitude > 1f ? going - partGoing : Vector3.zero;
            float v0 = rel.magnitude;
            Vector3 d = v0 > 1f ? rel / v0 : -face;
            if (Vector3.Dot(d, face) > -0.05f) d = -face;
            if (v0 <= 1f) v0 = he ? 600f : 800f;
            float cosIn = Mathf.Clamp(Vector3.Dot(d, -face), 0.1f, 1f);
            // (the plan its hull was drawn from, where it has one: a hull hides the part's own meshes, and a plan asked for afresh then
            // was cut from what is left in sight, the hull's own mesh, its area that of both its faces: session 485's tank read 1.7 mm
            // thick and empty after its first hole was cut)
            Hull drawn = p.GetComponent<Hull>();
            HullPlan plan = drawn != null && drawn.plan != null ? drawn.plan : HullPlan.For(p);
            bool ready = plan != null && plan.ready && !plan.failed;
            float area = ready ? plan.area : BoxArea(p);
#if DEV
            Seen = (drawn != null ? "the hull's plan" : "a plan asked for") + ", " + (plan == null ? "none" : plan.failed ? "failed" : !plan.ready ? "not ready"
                   : plan.area.ToString("F1") + " m2 of " + plan.filters + " meshes") + "; box " + BoxArea(p).ToString("F1") + " m2; mass " + (p.mass * 1000f).ToString("F0")
                   + " kg, built " + (p.partInfo != null && p.partInfo.partPrefab != null ? (p.partInfo.partPrefab.mass * 1000f).ToString("F0") : "?") + " kg; drawn now: "
                   + HullPlan.Names(HullPlan.Drawn(p)) + "; round " + (m * 1000f).ToString("F0") + " g" + (dart ? ", a dart" : "");
#endif
            // (the skin's thickness, aluminium, from the part's dry mass: see SkinShare)
            float t = Mathf.Clamp(SkinShare * Mathf.Max(0.001f, p.mass) * 1000f / Mathf.Max(0.05f, area) / 2700f, 0.0005f, 0.02f);
            float heavier = Mathf.Clamp(Mathf.Sqrt(guess / m), 0.6f, 1.6f);
            Holes h = Of(p);
            // ---- through the near wall?
            bool through;
            float vIn;
            if (found)
            {
                // (BD Armory's round: through the skin or not as BD Armory has it, its speed in from the speed it came at by this mod's
                // limit, as a made-up round's: the explosions mod tells the speed it came at the part with (from 2026-12-18), BD Armory's
                // own going being after its own slowing through every part it went through in that physics step)
                float lim = Limit(t, calMm, cosIn, dart) * heavier;
                through = wentOn && !he;
                vIn = through ? Mathf.Sqrt(Mathf.Max(v0 * v0 - lim * lim, 0.04f * v0 * v0)) : 0f;
            }
            else
            {
                float lim = Limit(t, calMm, cosIn, dart) * heavier;
                through = !he && v0 > lim;
                vIn = through ? Mathf.Sqrt(v0 * v0 - lim * lim) : 0f;
            }
            Skin entry = h.SkinOf(plan, ready, at, face, d, 0f, true);
            float r0 = 0.5f * cal;
            if (he)
            {
                // (a shell gone off on the skin: a ragged hole two or three calibres across, soot about it, and its fragments' pits)
                Draw(p, h, plan, ready, entry, d, 2.5f * r0 * Random.Range(0.8f, 1.25f), 2.5f * r0 * Random.Range(0.8f, 1.2f), Style.Blast, 0f);
                Flakes(entry.world, face, partGoing, calMm, true, h, entry);
                Last = Say(p, "explosive shell, a blast hole", calMm, v0, t, 0f, 0f, 0f, 0f);
                return -1f;
            }
            Draw(p, h, plan, ready, entry, d, Mathf.Min(r0 / cosIn, 3f * r0) * 1.05f, r0 * 1.05f, fiery ? Style.Burnt : Style.In, 0f);
            Flakes(entry.world, face, partGoing, calMm, fiery, h, entry);
            if (!through)
            {
                Last = Say(p, "stopped in the skin", calMm, v0, t, 0f, 0f, 0f, 0f);
                return -1f;
            }
            Through++;
            // ---- across the inside, to the far wall
            if (!FarWall(p, at, d, out Vector3 exitAt, out Vector3 exitFace, out float path) || path < 3f * t + cal)
            {
                Last = Say(p, "through a corner of it", calMm, v0, t, 0f, 0f, 0f, 0f);
                return -1f;
            }
            Contents(p, out float liquid, out float liquidKg, out bool solid, out float pressure);
            float room = Room(p, plan, ready);
            float fill = room > 0f ? Mathf.Clamp01(liquid / room) : 0f;
            // (what a tank holds not reckoned: rounds go through tanks as BD Armory has them, and only their holes are drawn)
            if (!Frag.Stops) fill = 0f;
            float rho = liquid > 1e-6f ? liquidKg / liquid : 0f;
            // (its speed along its path, a step at a time: slowed by the liquid where the path is under the liquid's top)
            const int Steps = 24;
            float ds = path / Steps;
            float lambda = rho > 1f ? 2f * m / (rho * (dart ? 0.5f : 0.9f) * Mathf.PI * r0 * r0) : float.MaxValue;
            float v = vIn, vNear = vIn, wet = 0f;
            bool exitWet = false;    // ((2026-12-18) whether the far wall's hole is under the liquid's top: it leaks, below)
            if (fill > 0.001f && lambda < 1e6f)
            {
                Vector3 up = Felt(p, out bool loose);
                float top = loose || solid ? 0f : Top(p, plan, ready, up, fill);
                bool nearYet = false;
                for (int k = 0; k < Steps; k++)
                {
                    float x0 = k * ds, x = x0 + 0.5f * ds;
                    // (its speed as it comes within RamNear of the far wall)
                    if (!nearYet && path - x0 <= RamNear) { nearYet = true; vNear = v; }
                    float share = loose || solid ? fill : (Vector3.Dot(at + d * x, up) <= top ? 1f : 0f);
                    wet += share * ds;
                    v *= Mathf.Exp(-share * ds / lambda);
                }
                exitWet = !solid && (loose ? fill > 0.3f : Vector3.Dot(exitAt, up) <= top);
            }
            float vFar = v;
            // ---- the ram: what the liquid took of the round's speed near the far wall bulges and tears it
            float eNear = 0.5f * m * Mathf.Max(0f, vNear * vNear - vFar * vFar);
            float rTear = Mathf.Sqrt(RamShare * eNear / (Mathf.PI * t * Yield * Strain));
            // (torn only where the tear is wider than the round turned over in the liquid is long, two calibres: a rifle round's
            // centimetre of tear does not let it out)
            bool torn = wet > 0f && rTear > 2f * cal;
            // ---- through the far wall?
            float cosOut = Mathf.Clamp(Vector3.Dot(d, exitFace), 0.1f, 1f);
            float limOut = Limit(t, calMm, cosOut, dart) * heavier;
            float vOut = vFar > limOut ? Mathf.Sqrt(vFar * vFar - limOut * limOut) : torn && vFar > 30f ? 0.5f * vFar : 0f;
            bool reckoned = wet > 0f && Frag.Stops;
            // (a part with nothing in it, or the liquid not reckoned: BD Armory's round has gone on, and goes out of the far side)
            if (!reckoned && vOut <= 0f) vOut = Mathf.Max(30f, 0.7f * vIn);
            Skin exit = h.SkinOf(plan, ready, exitAt, exitFace, d, path, false);
            // (a round slowed and turned over in a liquid comes out sideways: its hole longer than it is wide, a keyhole)
            float tumble = vIn > 1f ? Mathf.Clamp01(1f - vFar / vIn) : 0f;
            float ra = r0 * (1.15f + 1.6f * tumble), rb = r0 * (1.1f + 0.3f * tumble);
            if (torn)
            {
                Tears++;
                Draw(p, h, plan, ready, exit, d, Mathf.Max(ra, rTear) * Random.Range(0.9f, 1.15f), Mathf.Max(rb, rTear) * Random.Range(0.8f, 1.05f), Style.Tear, 0.15f * rTear);
            }
            else if (vOut > 0f) Draw(p, h, plan, ready, exit, d, ra, rb, Style.Out, 0f);
            if (vOut > 0f)
            {
                Exits++;
                Bits.Emit(exit.world, partGoing + d * (0.12f * vOut), 0.06f * vOut + 2f, Mathf.Clamp(2 + Mathf.RoundToInt(calMm / 6f), 2, 14), cal * 0.15f, cal * 0.7f,
                          Bits.Kind.Metal, fiery ? 0.3f : 0f, 0f);
            }
            if (torn)
            {
                int n = Mathf.Clamp(4 + Mathf.RoundToInt(rTear * 60f), 4, 30);
                Bits.Emit(exit.world, partGoing + exitFace * 6f + d * 4f, 5f, n, 0.15f * rTear, 0.7f * rTear, Bits.Kind.Metal, fiery ? 0.3f : 0f, 0f);
            }
            // ---- ((2026-12-18) a hole in the far wall under the liquid's top leaks too, as BD Armory's own hole going in does: its leak,
            // with its settings and drain, at the round's calibre or, torn, the tear's width (to 40 mm); never a fire of its own there, BD
            // Armory having rolled for that at the way in)
            if ((vOut > 0f || torn) && exitWet && reckoned && Leak(p, exitAt, exitFace, torn ? Mathf.Clamp(2000f * rTear, calMm, 40f) : calMm)) Leaks++;
            if (vOut <= 0f) Stopped++;
            // ---- a tear longer than the crack the tank's pressure drives bursts it: the part goes as a weapon's kill does. ((2026-12-18)
            // at the ram's peak: the cavity the round opened in the liquid as it slowed squeezes the ullage's gas and stretches the walls
            // for a few milliseconds; session 489's 30 mm round tore a full FL-T400 8.5 cm against a crack of 26 cm at its resting 2.5 bar)
            float radius = Radius(p, plan, ready);
            bool burst = false;
            float peakSaid = 0f;
            if (torn && pressure > 0f && fill > 0.02f)
            {
                float air = Mathf.Max(0f, (float)p.staticPressureAtm * 101325f);
                float peak = RamPeak(pressure + air, RamShare * 0.5f * m * Mathf.Max(0f, vIn * vIn - vFar * vFar), Mathf.Max(0f, room - liquid),
                                     2f * room * radius / (t * Stiffness)) - air;
                LastPeak = peakSaid = peak;
                float hoop = Mathf.Max(pressure, peak) * radius / t;
                float crack = Toughness / hoop;
                crack = crack * crack / Mathf.PI;
                if (rTear >= crack) { burst = true; Bursts++; h.StartCoroutine(BurstSoon(p)); }
            }
            Last = Say(p, burst ? "burst" : torn ? (vOut > 0f ? "torn out through" : "stopped, its far wall torn") : vOut > 0f ? "out through" : "stopped in it", calMm, v0, t, wet, vFar, rTear, vOut);
            if (peakSaid > 0f) Last += ", the ram's peak " + (peakSaid / 1e5f).ToString("F1") + " bar over the air";
            // (BD Armory's round left as it is, and the speed it goes on at told for the parts behind it: see Shot)
            if (!reckoned) return -1f - Mathf.Max(1f, vOut);
            return vOut;
        }

        /// <summary>The speed a round of so many mm needs to go through a plate so thick (m) at an angle (its cosine), m/s: a 7.62 mm
        /// ball round, 2 mm of aluminium at 120 m/s, rising as the thickness to the 0.7; a bigger round, of its shape, more easily
        /// (as the square root of its calibre); a sabot's dense dart more easily still.</summary>
        static float Limit(float t, float calMm, float cos, bool dart)
        {
            float tEff = Mathf.Min(t / Mathf.Max(0.33f, cos), 3f * t);
            float v = 120f * Mathf.Pow(Mathf.Max(0.05f, tEff * 1000f / 2f), 0.7f) * Mathf.Sqrt(7.62f / Mathf.Max(2f, calMm));
            return dart ? 0.6f * v : v;
        }

        /// <summary>(2026-12-18) The pressure (Pa, absolute) a tank's contents reach as a round's cavity takes up so much energy (J) in
        /// them: its ullage's gas squeezed (so much of it, m^3, at p0) and its walls stretched (so many m^3 a pascal): p0 Vu ln(p/p0)
        /// + C (p^2 - p0^2) / 2 = E (Either alone bounds it).</summary>
        internal static float RamPeak(float p0, float energy, float ullage, float compliance)
        {
            if (energy <= 0f || p0 <= 0f) return p0;
            double hi = double.MaxValue;
            if (ullage > 1e-6f) hi = Math.Min(hi, p0 * Math.Exp(Math.Min(50.0, energy / (p0 * (double)ullage))));
            if (compliance > 1e-15f) hi = Math.Min(hi, Math.Sqrt((double)p0 * p0 + 2.0 * energy / compliance));
            if (hi >= double.MaxValue) return p0;
            double lo = p0;
            for (int k = 0; k < 48; k++)
            {
                double mid = 0.5 * (lo + hi);
                double e = (ullage > 1e-6f ? p0 * (double)ullage * Math.Log(mid / p0) : 0.0) + 0.5 * compliance * (mid * mid - (double)p0 * p0);
                if (e > energy) hi = mid; else lo = mid;
            }
            return (float)(0.5 * (lo + hi));
        }

        static MethodInfo attachLeak;
        static bool leakLooked;

        /// <summary>(2026-12-18) BD Armory's own leak of a tank (BulletHitFX.AttachLeak) at a place on a part's skin facing so, so wide
        /// (mm), as at a hole of its own going in; told the tank does not burn, so that it rolls no fire. It is fixed to a real hit on
        /// the part's own collider there, from just outside. False without BD Armory, or with no skin of the part's there.</summary>
        static bool Leak(Part p, Vector3 at, Vector3 face, float mm)
        {
            if (!leakLooked)
            {
                leakLooked = true;
                foreach (AssemblyLoader.LoadedAssembly a in AssemblyLoader.loadedAssemblies)
                {
                    Type t = a.assembly.GetType("BDArmory.FX.BulletHitFX", false);
                    if (t == null) continue;
                    attachLeak = t.GetMethod("AttachLeak", BindingFlags.Public | BindingFlags.Static);
                    break;
                }
            }
            if (attachLeak == null || p == null) return false;
            RaycastHit[] hits = Physics.RaycastAll(at + face * 0.3f, -face, 0.6f, ~0, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            RaycastHit chosen = default;
            bool found = false;
            foreach (RaycastHit hit in hits)
            {
                if (hit.collider == null || HullPlan.Foreign(hit.collider.transform, p.transform)) continue;
                if (hit.collider.GetComponentInParent<Part>() != p) continue;
                if (hit.distance < best) { best = hit.distance; chosen = hit; found = true; }
            }
            if (!found)
            {
#if DEV
                Debug.Log("[Fragmentation] leak at the way out of " + p.partInfo.title + ": no collider of its there (" + hits.Length + " hit)");
#endif
                return false;
            }
#if DEV
            int before = LeaksAlive(p);
#endif
            try { attachLeak.Invoke(null, new object[] { chosen, p, mm, false, false, "", true, Vector3.zero }); }
            catch (Exception e)
            {
#if DEV
                Debug.Log("[Fragmentation] leak at the way out of " + p.partInfo.title + " failed: " + (e.InnerException ?? e));
#endif
                return false;
            }
#if DEV
            string path = chosen.collider.name;
            for (Transform t = chosen.collider.transform.parent; t != null && t != p.transform; t = t.parent) path = t.name + "/" + path;
            Debug.Log("[Fragmentation] leak at the way out of " + p.partInfo.title + ": " + mm.ToString("F1") + " mm, on " + path + ", "
                      + (chosen.point - at).magnitude.ToString("F3") + " m from the hole; BD Armory's leaks alive on it " + before + " -> " + LeaksAlive(p));
#endif
            return true;
        }

#if DEV
        /// <summary>(Development build) each of BD Armory's leaks on a part: alive, where, its life and drain, its plumes.</summary>
        static string LeaksSaid(Part p)
        {
            var sb = new System.Text.StringBuilder();
            foreach (MonoBehaviour b in p.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (b == null || b.GetType().Name != "FuelLeakFX") continue;
                Type t = b.GetType();
                object life = t.GetField("lifeTime")?.GetValue(b), drain = t.GetField("drainRate")?.GetValue(b);
                object start = t.GetField("startTime", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(b);
                object off = t.GetField("disableTime", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(b);
                Vector3 local = p.transform.InverseTransformPoint(b.transform.position);
                sb.Append(" [" + (b.gameObject.activeInHierarchy ? "alive" : "asleep") + " at (" + local.x.ToString("F2") + ", " + local.y.ToString("F2") + ", "
                          + local.z.ToString("F2") + "), life " + life + ", drain " + drain + ", started " + start + ", off " + off + ", now " + Time.time.ToString("F2"));
                foreach (ParticleSystem ps in b.GetComponentsInChildren<ParticleSystem>(true))
                    sb.Append("; " + ps.name + " " + ps.particleCount + (ps.isPlaying ? " playing" : "") + (ps.isEmitting ? " emitting" : "")
                              + (ps.emission.enabled ? "" : " emission off") + " rate " + ps.emission.rateOverTimeMultiplier.ToString("F0"));
                sb.Append("]");
            }
            return sb.Length > 0 ? sb.ToString() : " none";
        }

        /// <summary>(Development build) BD Armory's leaks alive on a part (FuelLeakFX, wherever under it they are fixed).</summary>
        static int LeaksAlive(Part p)
        {
            int n = 0;
            foreach (MonoBehaviour b in p.GetComponentsInChildren<MonoBehaviour>(true))
                if (b != null && b.GetType().Name == "FuelLeakFX" && b.gameObject.activeInHierarchy) n++;
            return n;
        }
#endif

        static System.Collections.IEnumerator BurstSoon(Part p)
        {
            yield return new WaitForFixedUpdate();
            if (p != null && p.vessel != null && p.State != PartStates.DEAD) p.explode();
        }

        /// <summary>A hole drawn: cut into the part's own skin where it can be (see Hull.Holed), else as a mark on it.</summary>
        static void Draw(Part p, Holes h, HullPlan plan, bool ready, Skin s, Vector3 dWorld, float ra, float rb, Style style, float bulge)
        {
            if (CutIn && ready && !plan.engine && !Moves(p, plan))
            {
                Hull hull = Hull.Of(p);
                if (hull != null && hull.Holed(s.at, s.n, p.transform.InverseTransformDirection(dWorld), ra, rb, (HoleKind)(int)style, bulge))
                {
                    CutHoles++;
                    LetDecalsGo(p, s.world, Mathf.Max(ra, rb));
                    return;
                }
            }
            Marked++;
            h.Hole(s, dWorld, ra, rb, style, 0f);
        }

        /// <summary>(2026-12-18) BD Armory's decals of a round's hole, where this mod has cut the hole itself into the part's skin, let
        /// go to BD Armory's pool (made inactive, as it lets them go): the hole is drawn, and a flat picture of one over it, at the skin
        /// as it was before it was dished in, would hide it.</summary>
        static void LetDecalsGo(Part p, Vector3 world, float radius)
        {
            float near = 3f * radius + 0.05f;
            float near2 = near * near;
            foreach (Transform t in p.GetComponentsInChildren<Transform>(false))
            {
                if (t == null || !t.name.StartsWith("BDAbulletDecal", StringComparison.Ordinal)) continue;
                if ((t.position - world).sqrMagnitude > near2) continue;
                t.gameObject.SetActive(false);
                DecalsLetGo++;
            }
        }

        /// <summary>
        /// Whether a part has meshes that move in it, or whose look its modules change (a control surface, a gimbal, wheels, anything
        /// animated or deployed, lights): its skin is drawn by its own renderers, not by this mod (which would hold them as they were),
        /// so its holes are drawn as marks on it.
        /// </summary>
        static bool Moves(Part p, HullPlan plan = null)
        {
            for (int i = 0; i < p.Modules.Count; i++)
            {
                PartModule m = p.Modules[i];
                if (m == null) continue;
                string t = m.GetType().Name;
                // ((2026-12-18) the heat's glow, colour alone and not shape; and a solid booster's engine (its plan's: a tank of propellant
                // first, see HullPlan), whose case does not move: session 488's Kickback had its rounds' holes drawn as flat marks)
                if (t.Contains("AnimateHeat") || (plan != null && !plan.engine && t.Contains("Engine"))) continue;
                if (t.Contains("ControlSurface") || t.Contains("AeroSurface") || t.Contains("Gimbal") || t.Contains("Wheel") || t.Contains("Animat")
                    || t.Contains("Deploy") || t.Contains("Parachute") || t.Contains("Docking") || t.Contains("Robotic") || t.Contains("Servo")
                    || t.Contains("Fairing") || t.Contains("CargoBay") || t.Contains("Retract") || t.Contains("ColorChanger") || t.Contains("Light")
                    || t.Contains("Grapple") || t.Contains("Engine") || t.Contains("Rotor") || t.Contains("Propeller")) return true;
            }
            return false;
        }

        static string Say(Part p, string what, float calMm, float v0, float t, float wet, float vFar, float rTear, float vOut) =>
            (p.partInfo != null ? p.partInfo.title : p.name) + ": " + calMm.ToString("F1") + " mm at " + v0.ToString("F0") + " m/s, skin "
            + (t * 1000f).ToString("F1") + " mm, " + what + (wet > 0f ? "; " + wet.ToString("F2") + " m of liquid, " + vFar.ToString("F0") + " m/s at the far wall" : "")
            + (rTear > 0f ? ", ram tear " + (rTear * 100f).ToString("F1") + " cm" : "") + (vOut > 0f ? ", out at " + vOut.ToString("F0") + " m/s" : "");

        // ================================================================== the part and what it holds

        /// <summary>The area of a part's skin as its solid shapes' boxes have it (before its plan is ready): a box's sides, less a fifth
        /// for the roundness of most parts.</summary>
        static float BoxArea(Part p)
        {
            Bounds b = LocalBox(p);
            Vector3 s = b.size;
            return Mathf.Max(0.05f, 0.8f * 2f * (s.x * s.y + s.y * s.z + s.z * s.x));
        }

        static Bounds LocalBox(Part p)
        {
            bool any = false;
            var b = new Bounds();
            foreach (Collider c in p.FindModelComponents<Collider>())
            {
                if (c == null || !c.enabled || c.isTrigger || HullPlan.Foreign(c.transform, p.transform)) continue;
                Bounds w = c.bounds;
                Vector3 e = w.extents;
                for (int k = 0; k < 8; k++)
                {
                    Vector3 corner = w.center + new Vector3((k & 1) != 0 ? e.x : -e.x, (k & 2) != 0 ? e.y : -e.y, (k & 4) != 0 ? e.z : -e.z);
                    Vector3 l = p.transform.InverseTransformPoint(corner);
                    if (!any) { b = new Bounds(l, Vector3.zero); any = true; }
                    else b.Encapsulate(l);
                }
            }
            if (!any) b = new Bounds(Vector3.zero, Vector3.one);
            return b;
        }

        /// <summary>The far wall: where a path from a place along a way leaves the part's solid shapes (the furthest of them), the way out
        /// of it there, and how far along the path it is.</summary>
        static bool FarWall(Part p, Vector3 at, Vector3 d, out Vector3 exitAt, out Vector3 exitFace, out float path)
        {
            exitAt = at; exitFace = d; path = 0f;
            float reach = 2f * LocalBox(p).size.magnitude * Mathf.Max(1f, p.transform.lossyScale.magnitude / 1.732f) + 2f;
            var back = new Ray(at + d * reach, -d);
            bool any = false;
            foreach (Collider c in p.FindModelComponents<Collider>())
            {
                if (c == null || !c.enabled || c.isTrigger || HullPlan.Foreign(c.transform, p.transform)) continue;
                if (!c.Raycast(back, out RaycastHit hit, reach)) continue;
                float along = reach - hit.distance;
                if (along <= path) continue;
                path = along; exitAt = hit.point; exitFace = hit.normal; any = true;
            }
            return any;
        }

        /// <summary>What a part holds: the room its liquids take (m^3) and their mass (kg); whether most of it is solid (a rocket's
        /// propellant, ore: it stops a round as a liquid would, but lies against the walls); and the pressure its tank is held at (Pa:
        /// a tank with oxidiser in it 2.5 bar over the air, as rocket tanks are; fuel alone 1.5; monopropellant 15, a blowdown tank's).</summary>
        static void Contents(Part p, out float room, out float kg, out bool solid, out float pressure)
        {
            room = 0f; kg = 0f; solid = false; pressure = 0f;
            if (p.Resources == null) return;
            float solidKg = 0f;
            bool ox = false, mono = false;
            foreach (PartResource r in p.Resources)
            {
                if (r == null || r.info == null || r.amount <= 0.0) continue;
                float mass = (float)(r.amount * r.info.density) * 1000f;
                if (mass <= 0f) continue;
                float rho = Density(r.resourceName, out bool isSolid);
                if (rho <= 0f) continue;
                room += mass / rho;
                kg += mass;
                if (isSolid) solidKg += mass;
                Keystone.Stuff stuff = Keystone.Propellants.What(r.resourceName);
                if (Keystone.Propellants.IsOxidiser(stuff)) ox = true;
                // (hydrazine and peroxide are held as the game's monopropellant is, in a blowdown tank; the other fuels that keep
                // fill a booster's tanks as kerosene does, pumped from them)
                if (stuff == Keystone.Stuff.Mono || stuff == Keystone.Stuff.Hydrazine || stuff == Keystone.Stuff.Peroxide) mono = true;
            }
            solid = solidKg > 0.5f * kg;
            if (kg > 0f && !solid) pressure = mono ? 15e5f : ox ? 2.5e5f : 1.5e5f;
        }

        /// <summary>A resource's density (kg/m^3) as it is really held, and whether it is solid; 0 for what is not a liquid or a solid
        /// filling the part (gases, charge, air).</summary>
        static float Density(string name, out bool isSolid)
        {
            isSolid = false;
            switch (name)
            {
                case "LiquidFuel": return 810f;              // (kerosene, RP-1)
                case "Oxidizer": return 1141f;               // (liquid oxygen)
                case "MonoPropellant": return 1004f;         // (hydrazine)
                case "LqdHydrogen": case "LH2": return 71f;
                case "LqdMethane": case "LCH4": return 423f;
                case "LqdOxygen": case "LOX": return 1141f;
                case "Kerosene": return 810f;
                case "Water": return 1000f;
                case "SolidFuel": isSolid = true; return 1800f;
                case "Ore": isSolid = true; return 1600f;
            }
            // Other mods' names, read as Keystone reads them (since 2026-12-23: until then a tank of "CooledLOX" or of the
            // fuels that keep leaked nothing).
            switch (Keystone.Propellants.What(name))
            {
                case Keystone.Stuff.LiquidFuel: case Keystone.Stuff.SomeFuel: case Keystone.Stuff.Kerosene: return 810f;
                case Keystone.Stuff.Alcohol: return 790f;
                case Keystone.Stuff.Oxygen: return 1141f;
                case Keystone.Stuff.Oxidiser: return 1440f;                 // (nitrogen tetroxide; the nitric acids are as dense)
                case Keystone.Stuff.Peroxide: return 1450f;
                case Keystone.Stuff.Nitrous: return 1220f;
                case Keystone.Stuff.Hydrogen: return 71f;
                case Keystone.Stuff.Methane: return 423f;
                case Keystone.Stuff.Ammonia: return 682f;
                case Keystone.Stuff.Storable: return 880f;
                case Keystone.Stuff.Hydrazine: case Keystone.Stuff.Mono: return 1004f;
                case Keystone.Stuff.Kerolox: return 1030f;
                case Keystone.Stuff.Methalox: return 830f;
                case Keystone.Stuff.Hydrolox: return 360f;
                case Keystone.Stuff.Water: return 1000f;
                case Keystone.Stuff.Solid: isSolid = true; return 1800f;
                case Keystone.Stuff.Ore: isSolid = true; return 1600f;
                default: return 0f;
            }
        }

        /// <summary>The room inside a part (m^3): a round one's cylinder, else nearly its box (a cylinder of the box).</summary>
        static float Room(Part p, HullPlan plan, bool ready)
        {
            Vector3 scale = p.transform.lossyScale;
            if (ready && Frames.Round(plan, out float radius, out float length)) return Mathf.PI * radius * radius * length * Mathf.Abs(scale.x * scale.y * scale.z);
            Bounds b = ready ? new Bounds(0.5f * (plan.lo + plan.hi), plan.hi - plan.lo) : LocalBox(p);
            Vector3 s = b.size;
            return 0.785f * Mathf.Abs(s.x * s.y * s.z * scale.x * scale.y * scale.z);
        }

        static float Radius(Part p, HullPlan plan, bool ready)
        {
            if (ready && Frames.Round(plan, out float radius, out float length)) return radius * Mathf.Abs(p.transform.lossyScale.x);
            Vector3 s = (ready ? plan.hi - plan.lo : LocalBox(p).size);
            return 0.5f * Mathf.Min(s.x, Mathf.Min(s.y, s.z)) * Mathf.Abs(p.transform.lossyScale.x);
        }

        /// <summary>Which way the liquid in a craft's tanks lies from (its top's way: the way the craft is pushed, by the ground it stands
        /// on, its engines or the air), in the scene; loose where nothing pushes it (under half a metre a second squared: it floats).</summary>
        static Vector3 Felt(Part p, out bool loose)
        {
            Vessel v = p.vessel;
            // (on the ground, the ground's push, against the pull; else what the craft feels, its perturbation: its engines, the air)
            Vector3 felt = v.LandedOrSplashed || v.situation == Vessel.Situations.PRELAUNCH ? -(Vector3)FlightGlobals.getGeeForceAtPosition(v.CoMD) : (Vector3)v.perturbation;
            loose = felt.magnitude < 0.5f;
            return loose ? Vector3.up : felt.normalized;
        }

        static Vector3[] inside;

        /// <summary>The height (along up, in the scene) of the top of a liquid filling so much of a part: of points spread evenly through
        /// its room (a cylinder about its own long axis if round, else its box), the one that so much of them lies under.</summary>
        static float Top(Part p, HullPlan plan, bool ready, Vector3 up, float fill)
        {
            if (inside == null)
            {
                // (the same points every time: evenly through a cylinder of radius 1 and length 1 about y, its middle at nought)
                var luck = new System.Random(1218);
                inside = new Vector3[192];
                for (int k = 0; k < inside.Length; k++)
                {
                    float a = (float)(luck.NextDouble() * 2.0 * Math.PI), rr = Mathf.Sqrt((float)luck.NextDouble());
                    inside[k] = new Vector3(rr * Mathf.Cos(a), (float)luck.NextDouble() - 0.5f, rr * Mathf.Sin(a));
                }
            }
            Vector3 mid, half;
            bool round = ready && Frames.Round(plan, out float radius, out float length);
            if (ready) { mid = 0.5f * (plan.lo + plan.hi); half = 0.5f * (plan.hi - plan.lo); }
            else { Bounds b = LocalBox(p); mid = b.center; half = b.extents; }
            var heights = new float[inside.Length];
            for (int k = 0; k < inside.Length; k++)
            {
                Vector3 q = inside[k];
                // (in a box the cylinder's points are spread to its corners: x and z as the square the disc is in)
                Vector3 local = round ? new Vector3(mid.x + q.x * half.x, mid.y + 2f * q.y * half.y, mid.z + q.z * half.z)
                                      : new Vector3(mid.x + Square(q.x, q.z) * half.x, mid.y + 2f * q.y * half.y, mid.z + Square(q.z, q.x) * half.z);
                heights[k] = Vector3.Dot(p.transform.TransformPoint(local), up);
            }
            Array.Sort(heights);
            int at = Mathf.Clamp(Mathf.RoundToInt(fill * heights.Length) - 1, 0, heights.Length - 1);
            return fill >= 0.999f ? float.MaxValue : heights[at];
        }

        // (a point of the disc to the square round it, along its own line from the middle)
        static float Square(float a, float b)
        {
            float r = Mathf.Sqrt(a * a + b * b), most = Mathf.Max(Mathf.Abs(a), Mathf.Abs(b));
            return most > 1e-5f ? a * r / most : a;
        }

        // ================================================================== bits thrown

        /// <summary>A few flakes of paint knocked off about the hole going in, and soot where it burned.</summary>
        static void Flakes(Vector3 at, Vector3 face, Vector3 partGoing, float calMm, bool burnt, Holes h, Skin s)
        {
            int n = Mathf.Clamp(1 + Mathf.RoundToInt(calMm / 12f), 1, 6);
            Bits.Kind kind = Bits.Kind.Paint;
            if (burnt) kind = Bits.Kind.Burnt;
            else if (s.paint != null && s.uvOk && Paints.At(s.paint, s.uv, out Color c)) kind = Bits.Skin(c * s.paint.color);
            Bits.Emit(at + face * 0.01f, partGoing + face * 3f, 2f, n, calMm * 0.0003f, calMm * 0.0012f, kind, 0f, 0f);
        }

        // ================================================================== where on the drawn skin

        /// <summary>A place on the part's drawn skin: in the scene and in the part's axes, the way out of the skin there, and its paint
        /// (the part's material and the texture's place there, and how the texture runs over the skin about it).</summary>
        struct Skin
        {
            public Vector3 world, at, n;
            public Material paint;
            public bool uvOk;
            public Vector2 uv, du, dv;          // the texture's place at the hole's middle, and its change a metre along the hole's two ways
            public Vector3 u, w;                // the hole's two ways along the skin (in the part's axes): along the round's path, and across it
            public Vector4 tangent;
        }

        /// <summary>The skin where the round went in (or out): the drawn skin's triangle nearest the solid shape's place along the round's
        /// path, if the part's plan is ready; else the solid shape's place.</summary>
        Skin SkinOf(HullPlan plan, bool ready, Vector3 world, Vector3 face, Vector3 d, float along, bool entering)
        {
            var s = new Skin { world = world };
            Transform tr = part.transform;
            s.at = tr.InverseTransformPoint(world);
            s.n = tr.InverseTransformDirection(face).normalized;
            Vector3 dl = tr.InverseTransformDirection(d).normalized;
            int tri = -1;
            if (ready && plan.p != null && plan.uv != null)
            {
                // (from a little before the place, along the path, to a little past it: the drawn skin within a few centimetres of the
                // solid shape's)
                float reach = Mathf.Max(0.25f, 0.05f * plan.size);
                Vector3 o = s.at - dl * reach;
                float best = float.MaxValue;
                for (int ci = 0; ci < plan.cells.Length; ci++)
                {
                    HullPlan.Cell c = plan.cells[ci];
                    if (!Crosses(o, dl, 2f * reach, c.lo - Vector3.one * 0.01f, c.hi + Vector3.one * 0.01f)) continue;
                    foreach (int k in c.tris)
                    {
                        Vector3 a = plan.p[3 * k], b = plan.p[3 * k + 1], e = plan.p[3 * k + 2];
                        if (!Meets(o, dl, a, b, e, out float tt)) continue;
                        if (tt < 0f || tt > 2f * reach) continue;
                        Vector3 nk = (plan.n[3 * k] + plan.n[3 * k + 1] + plan.n[3 * k + 2]);
                        // (the skin faced as the round goes: going in, against it; going out, with it)
                        if (entering ? Vector3.Dot(nk, dl) > 0f : Vector3.Dot(nk, dl) < 0f) continue;
                        float off = Mathf.Abs(tt - reach);
                        if (off >= best) continue;
                        best = off; tri = k;
                        s.at = o + dl * tt;
                        s.n = nk.normalized;
                    }
                }
                if (tri >= 0) s.world = tr.TransformPoint(s.at);
            }
            // (the hole's two ways along the skin: the round's path laid on it, and across)
            Vector3 u = Vector3.ProjectOnPlane(dl, s.n);
            if (u.sqrMagnitude < 1e-4f) u = Vector3.ProjectOnPlane(Mathf.Abs(s.n.y) < 0.9f ? Vector3.up : Vector3.right, s.n);
            s.u = u.normalized;
            s.w = Vector3.Cross(s.n, s.u).normalized;
            if (tri >= 0)
            {
                Vector3 a = plan.p[3 * tri], b = plan.p[3 * tri + 1], e = plan.p[3 * tri + 2];
                Vector2 ua = plan.uv[3 * tri], ub = plan.uv[3 * tri + 1], ue = plan.uv[3 * tri + 2];
                if (UvAt(a, b, e, ua, ub, ue, s.at, out s.uv) && UvAt(a, b, e, ua, ub, ue, s.at + s.u, out Vector2 uu) && UvAt(a, b, e, ua, ub, ue, s.at + s.w, out Vector2 uw))
                {
                    s.du = uu - s.uv; s.dv = uw - s.uv;
                    s.uvOk = true;
                    s.paint = Paint(plan, tri);
                    s.tangent = plan.t != null && 3 * tri < plan.t.Length ? plan.t[3 * tri] : new Vector4(s.u.x, s.u.y, s.u.z, 1f);
                }
            }
            return s;
        }

        /// <summary>The material a triangle of the plan is drawn with (the part's own).</summary>
        Material Paint(HullPlan plan, int tri)
        {
            if (plan.slot == null || tri >= plan.slot.Length) return null;
            int slot = plan.slot[tri];
            if (slot < 0 || plan.slotFilter == null || slot >= plan.slotFilter.Length) return null;
            if (filters == null) filters = HullPlan.Drawn(part);
            int fi = plan.slotFilter[slot], sub = plan.slotSub[slot];
            if (fi < 0 || fi >= filters.Count || filters[fi] == null) return null;
            MeshRenderer r = filters[fi].GetComponent<MeshRenderer>();
            if (r == null) return null;
            Material[] ms = r.sharedMaterials;
            if (ms == null || ms.Length == 0) return null;
            return ms[Mathf.Clamp(sub, 0, ms.Length - 1)];
        }

        // (a point of a triangle's plane to its texture's place there)
        static bool UvAt(Vector3 a, Vector3 b, Vector3 c, Vector2 ua, Vector2 ub, Vector2 uc, Vector3 q, out Vector2 uv)
        {
            Vector3 e1 = b - a, e2 = c - a, f = q - a;
            float d11 = Vector3.Dot(e1, e1), d12 = Vector3.Dot(e1, e2), d22 = Vector3.Dot(e2, e2);
            float det = d11 * d22 - d12 * d12;
            uv = ua;
            if (Mathf.Abs(det) < 1e-12f) return false;
            float f1 = Vector3.Dot(f, e1), f2 = Vector3.Dot(f, e2);
            float s = (d22 * f1 - d12 * f2) / det, t = (d11 * f2 - d12 * f1) / det;
            uv = ua + s * (ub - ua) + t * (uc - ua);
            return true;
        }

        // (a ray through a box, between nought and so far along it)
        static bool Crosses(Vector3 o, Vector3 d, float far, Vector3 lo, Vector3 hi)
        {
            float t0 = 0f, t1 = far;
            for (int k = 0; k < 3; k++)
            {
                float ok = o[k], dk = d[k];
                if (Mathf.Abs(dk) < 1e-8f) { if (ok < lo[k] || ok > hi[k]) return false; continue; }
                float a = (lo[k] - ok) / dk, b = (hi[k] - ok) / dk;
                if (a > b) { float x = a; a = b; b = x; }
                t0 = Mathf.Max(t0, a); t1 = Mathf.Min(t1, b);
                if (t0 > t1) return false;
            }
            return true;
        }

        // (a ray meeting a triangle, either side of it: Moller and Trumbore's)
        static bool Meets(Vector3 o, Vector3 d, Vector3 a, Vector3 b, Vector3 c, out float t)
        {
            t = 0f;
            Vector3 e1 = b - a, e2 = c - a, pv = Vector3.Cross(d, e2);
            float det = Vector3.Dot(e1, pv);
            if (Mathf.Abs(det) < 1e-12f) return false;
            float inv = 1f / det;
            Vector3 tv = o - a;
            float u = Vector3.Dot(tv, pv) * inv;
            if (u < 0f || u > 1f) return false;
            Vector3 qv = Vector3.Cross(tv, e1);
            float v = Vector3.Dot(d, qv) * inv;
            if (v < 0f || u + v > 1f) return false;
            t = Vector3.Dot(e2, qv) * inv;
            return true;
        }

        // ================================================================== the holes drawn

        enum Style { In, Burnt, Out, Tear, Blast }

        static Holes Of(Part p)
        {
            Holes h = p.GetComponent<Holes>();
            if (h != null) return h;
            h = p.gameObject.AddComponent<Holes>();
            h.part = p;
            return h;
        }

        void Make()
        {
            if (mesh != null) return;
            Materials();
            var go = new GameObject("Fragmentation holes");
            go.layer = part.gameObject.layer;
            go.transform.SetParent(part.transform, false);
            filter = go.AddComponent<MeshFilter>();
            drawn = go.AddComponent<MeshRenderer>();
            drawn.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            drawn.receiveShadows = true;
            mesh = new Mesh { name = "Fragmentation holes", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.MarkDynamic();
            filter.sharedMesh = mesh;
            mats.Add(black); mats.Add(metal); mats.Add(soot);
            for (int k = 0; k < 3; k++) subs.Add(new List<int>());
        }

        static void Materials()
        {
            if (black != null) return;
            Shader diffuse = Shader.Find("KSP/Diffuse") ?? Shader.Find("Diffuse");
            Shader shiny = Shader.Find("KSP/Specular") ?? diffuse;
            black = new Material(diffuse) { name = "Fragmentation hole", color = new Color(0.012f, 0.012f, 0.012f) };
            metal = new Material(shiny) { name = "Fragmentation bare metal", color = new Color(0.62f, 0.62f, 0.6f) };
            if (metal.HasProperty("_SpecColor")) metal.SetColor("_SpecColor", new Color(0.45f, 0.45f, 0.45f));
            if (metal.HasProperty("_Shininess")) metal.SetFloat("_Shininess", 0.3f);
            soot = new Material(diffuse) { name = "Fragmentation soot", color = new Color(0.07f, 0.065f, 0.06f) };
        }

        int SubOf(Material paint)
        {
            if (paint == null) return Bare;
            int k = mats.IndexOf(paint);
            if (k >= 0) return k;
            mats.Add(paint);
            subs.Add(new List<int>());
            return mats.Count - 1;
        }

        /// <summary>One hole on the part: at a place of its skin, the round going a way; its radius along the round's path laid on
        /// the skin and across it (m), its style, and a lift off the skin over the usual.</summary>
        void Hole(Skin s, Vector3 dWorld, float ra, float rb, Style style, float lift)
        {
            if (holes >= MostHoles) return;
            Make();
            holes++;
            biggest = Mathf.Max(biggest, Mathf.Max(ra, rb));
            Vector3 c = s.at, n = s.n, u = s.u, w = s.w;
            // (the part's axes may be scaled: a hole's size is the scene's, its place the part's)
            float scale = Mathf.Max(1e-3f, Mathf.Abs(part.transform.lossyScale.x));
            ra /= scale; rb /= scale;
            float r = Mathf.Max(ra, rb);
            float eps = Mathf.Max(0.0006f / scale, 0.03f * r) + lift;
            bool ragged = style == Style.Tear || style == Style.Blast;
            int around = style == Style.Tear || style == Style.Blast ? 20 : 12;
            float jag = style == Style.Blast ? 0.35f : style == Style.Tear ? 0.28f : style == Style.Out ? 0.14f : 0.06f;
            var rim = new Vector3[around];
            var rimFlat = new Vector3[around];
            for (int j = 0; j < around; j++)
            {
                float a = 2f * Mathf.PI * j / around + Random.Range(-0.2f, 0.2f) * Mathf.PI / around;
                float k = 1f + Random.Range(-jag, jag);
                rimFlat[j] = c + (u * (ra * Mathf.Cos(a)) + w * (rb * Mathf.Sin(a))) * k;
                rim[j] = rimFlat[j] + n * (1.3f * eps);
            }
            // ---- the core: the hole
            Vector3 mid = c + n * (1.3f * eps);
            for (int j = 0; j < around; j++) Tri(Core, mid, rim[j], rim[(j + 1) % around], n, s, false);
            // ---- the ring: paint knocked off about it, bare metal; soot where it burned or a shell went off
            float ringOut = style == Style.Blast ? Random.Range(2.4f, 3.6f) : style == Style.Burnt ? Random.Range(1.8f, 2.6f) : style == Style.In ? Random.Range(1.35f, 1.8f) : Random.Range(1.12f, 1.3f);
            int ringSub = style == Style.Blast || style == Style.Burnt ? Soot : Bare;
            var outer = new Vector3[around];
            for (int j = 0; j < around; j++) outer[j] = c + (rimFlat[j] - c) * (ringOut * Random.Range(0.85f, 1.15f)) + n * eps;
            for (int j = 0; j < around; j++)
            {
                int q = (j + 1) % around;
                Vector3 a = rimFlat[j] + n * eps, b = rimFlat[q] + n * eps;
                Tri(ringSub, a, outer[j], outer[q], n, s, false);
                Tri(ringSub, a, outer[q], b, n, s, false);
            }
            // ---- a shell's fragments: pits about the blast
            if (style == Style.Blast)
            {
                int pits = Random.Range(5, 11);
                for (int k = 0; k < pits; k++)
                {
                    float a = Random.Range(0f, 2f * Mathf.PI), far = r * Random.Range(1.6f, 4.5f), pr = r * Random.Range(0.06f, 0.14f);
                    Vector3 pc = c + (u * Mathf.Cos(a) + w * Mathf.Sin(a)) * far + n * (1.4f * eps);
                    for (int j = 0; j < 6; j++)
                    {
                        float b0 = 2f * Mathf.PI * j / 6f, b1 = 2f * Mathf.PI * (j + 1) / 6f;
                        Tri(Core, pc, pc + (u * Mathf.Cos(b0) + w * Mathf.Sin(b0)) * pr, pc + (u * Mathf.Cos(b1) + w * Mathf.Sin(b1)) * pr, n, s, false);
                    }
                }
            }
            // ---- the petals: going out, the metal the round pushed ahead of it, bent out of the skin the way it went and curled; a tear's
            // longer, curled further back, and cracks running out from it
            if (style == Style.Out || style == Style.Tear)
            {
                int petals = style == Style.Tear ? Random.Range(5, 8) : Random.Range(4, 7);
                float turn0 = Random.Range(0f, 2f * Mathf.PI);
                for (int i = 0; i < petals; i++)
                {
                    float a0 = turn0 + 2f * Mathf.PI * i / petals, a1 = turn0 + 2f * Mathf.PI * (i + 1) / petals;
                    float k0 = 1f + Random.Range(-jag, jag) * 0.5f, k1 = 1f + Random.Range(-jag, jag) * 0.5f;
                    Vector3 A = c + (u * (ra * Mathf.Cos(a0)) + w * (rb * Mathf.Sin(a0))) * k0 + n * eps;
                    Vector3 B = c + (u * (ra * Mathf.Cos(a1)) + w * (rb * Mathf.Sin(a1))) * k1 + n * eps;
                    float length = style == Style.Tear ? Random.Range(0.9f, 1.35f) : Random.Range(0.8f, 1.12f);
                    Vector3 root = 0.5f * (A + B), tip0 = c + n * eps + (u * Random.Range(-0.12f, 0.12f) * ra + w * Random.Range(-0.12f, 0.12f) * rb);
                    Vector3 tip = root + (tip0 - root) * length;
                    Vector3 Ma = Vector3.Lerp(A, tip, 0.5f), Mb = Vector3.Lerp(B, tip, 0.5f);
                    Vector3 Mm = 0.5f * (Ma + Mb);
                    Ma = Vector3.Lerp(Ma, Mm, 0.15f); Mb = Vector3.Lerp(Mb, Mm, 0.15f);
                    float bend = style == Style.Tear ? Random.Range(70f, 135f) : Random.Range(55f, 95f);
                    Vector3 axis = (B - A).normalized;
                    // (bent so that its tip goes out of the skin)
                    Quaternion q1 = Quaternion.AngleAxis(0.6f * bend, axis);
                    if (Vector3.Dot(q1 * (tip - A), n) < 0f) { axis = -axis; q1 = Quaternion.AngleAxis(0.6f * bend, axis); }
                    Quaternion q2 = Quaternion.AngleAxis(0.4f * bend, axis);
                    Vector3 ma = A + q1 * (Ma - A), mb = A + q1 * (Mb - A);
                    Vector3 tp = ma + q2 * ((A + q1 * (tip - A)) - ma);
                    Vector3 n1 = q1 * n, n2 = q2 * q1 * n;
                    // (the paint's side: outside, as it was on the skin; and the bare metal's, inside)
                    int inner = Bare;
                    Petal(A, B, mb, ma, tp, n1, n2, s, A, B, Mb, Ma, tip, inner);
                }
                if (style == Style.Tear)
                {
                    int cracks = Random.Range(2, 5);
                    for (int k = 0; k < cracks; k++)
                    {
                        int j = Random.Range(0, around);
                        Vector3 outward = (rimFlat[j] - c);
                        float len = outward.magnitude * Random.Range(0.4f, 1.2f);
                        outward = outward.normalized;
                        Vector3 side = Vector3.Cross(n, outward) * (0.05f * r);
                        Vector3 a = rimFlat[j] + n * (1.5f * eps);
                        Tri(Core, a - side, a + side, a + outward * len + n * (0.5f * eps), n, s, false);
                    }
                }
            }
            dirty = true;
        }

        /// <summary>A petal's two sides: its root A B, the middle of it (bent), its tip, the two halves' facings; and where each corner
        /// was on the skin before it was bent (for the paint's texture).</summary>
        void Petal(Vector3 A, Vector3 B, Vector3 mb, Vector3 ma, Vector3 tip, Vector3 n1, Vector3 n2, Skin s, Vector3 A0, Vector3 B0, Vector3 Mb0, Vector3 Ma0, Vector3 T0, int innerSub)
        {
            int paint = SubOf(s.uvOk ? s.paint : null);
            // outside (the paint), facing as the skin's outside was turned
            Quad(paint, A, B, mb, ma, n1, s, A0, B0, Mb0, Ma0, true);
            TriUv(paint, ma, mb, tip, n2, s, Ma0, Mb0, T0, true);
            // inside (bare metal)
            Quad(innerSub, A, B, mb, ma, -n1, s, A0, B0, Mb0, Ma0, false);
            TriUv(innerSub, ma, mb, tip, -n2, s, Ma0, Mb0, T0, false);
        }

        void Quad(int sub, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n, Skin s, Vector3 a0, Vector3 b0, Vector3 c0, Vector3 d0, bool uv)
        {
            TriUv(sub, a, b, c, n, s, a0, b0, c0, uv);
            TriUv(sub, a, c, d, n, s, a0, c0, d0, uv);
        }

        void Tri(int sub, Vector3 a, Vector3 b, Vector3 c, Vector3 n, Skin s, bool uv) => TriUv(sub, a, b, c, n, s, a, b, c, uv);

        /// <summary>A triangle facing n (its corners put in the order that faces it that way), its texture's places from where its corners
        /// were on the skin.</summary>
        void TriUv(int sub, Vector3 a, Vector3 b, Vector3 c, Vector3 n, Skin s, Vector3 a0, Vector3 b0, Vector3 c0, bool uv)
        {
            if (Vector3.Dot(Vector3.Cross(b - a, c - a), n) < 0f)
            {
                Vector3 x = b; b = c; c = x;
                x = b0; b0 = c0; c0 = x;
            }
            int at = V.Count;
            V.Add(a); V.Add(b); V.Add(c);
            N.Add(n); N.Add(n); N.Add(n);
            U.Add(UvOf(s, a0, uv)); U.Add(UvOf(s, b0, uv)); U.Add(UvOf(s, c0, uv));
            Vector4 tg = s.uvOk ? s.tangent : new Vector4(s.u.x, s.u.y, s.u.z, 1f);
            T.Add(tg); T.Add(tg); T.Add(tg);
            List<int> list = subs[sub];
            list.Add(at); list.Add(at + 1); list.Add(at + 2);
        }

        static Vector2 UvOf(Skin s, Vector3 q, bool uv)
        {
            if (!uv || !s.uvOk) return Vector2.zero;
            Vector3 f = q - s.at;
            return s.uv + s.du * Vector3.Dot(f, s.u) + s.dv * Vector3.Dot(f, s.w);
        }

        void LateUpdate()
        {
            if (mesh == null) return;
            if (dirty)
            {
                dirty = false;
                mesh.Clear();
                mesh.subMeshCount = subs.Count;
                mesh.SetVertices(V);
                mesh.SetNormals(N);
                mesh.SetUVs(0, U);
                mesh.SetTangents(T);
                for (int k = 0; k < subs.Count; k++) mesh.SetTriangles(subs[k], k, false);
                mesh.RecalculateBounds();
                drawn.sharedMaterials = mats.ToArray();
            }
            // (not drawn where the biggest hole would be under a pixel or two: looked at a few times a second)
            if (Time.unscaledTime >= lookAt)
            {
                lookAt = Time.unscaledTime + 0.25f;
                Camera cam = FlightCamera.fetch != null ? FlightCamera.fetch.mainCamera : Camera.main;
                bool near = cam == null || (cam.transform.position - part.transform.position).magnitude < SeenOut * biggest + 2f;
                if (drawn.enabled != near) drawn.enabled = near;
            }
        }

        void OnDestroy()
        {
            if (mesh != null) Destroy(mesh);
            if (filter != null) Destroy(filter.gameObject);
        }

#if DEV
        /// <summary>(Development build) the holes on a part, and what was done since the flight began.</summary>
        internal static string Readout(Part p)
        {
            Holes h = p != null ? p.GetComponent<Holes>() : null;
            Hull hull = p != null ? p.GetComponent<Hull>() : null;
            return "holes: shots " + Shots + ", through " + Through + ", out " + Exits + ", ram tears " + Tears + ", stopped " + Stopped + ", bursts " + Bursts
                   + ", cut " + CutHoles + (DecalsLetGo > 0 ? " (BD Armory's decals over them let go: " + DecalsLetGo + ")" : "") + (Leaks > 0 ? ", leaks at the way out " + Leaks : "")
                   + (p != null ? "; BD Armory's leaks on it:" + LeaksSaid(p) : "") + ", marks " + Marked + (Faults > 0 ? ", faults " + Faults : "") + (Hull.PatchFaults > 0 ? ", stretch faults " + Hull.PatchFaults : "")
                   + (h != null ? "; on " + (p.partInfo != null ? p.partInfo.title : p.name) + " " + h.holes + " marks, "
                   + h.V.Count + " corners, biggest " + (h.biggest * 100f).ToString("F1") + " cm" : "")
                   + (hull != null && hull.HoleCount > 0 ? "; " + hull.HoleSay() : "") + (Hull.PatchesCut > 0 ? "; all cutting's steps (ms: laid out, finer, cut along, sorted, bent, drawn as) " + Hull.PhaseSay() + ", " + Hull.Flips + " turns" : "")
                   + "; last: " + Last;
        }
#endif
    }
}
