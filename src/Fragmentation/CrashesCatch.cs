using System.Collections.Generic;
using UnityEngine;

namespace Fragmentation
{
    /// <summary>
    /// (0.11.0) What lights fuel that has been running out unlit. "If it's a flammable fuel, fire from engines and whatever else would make sense should be able to light it. If that fire can travel fast enough,
    /// it could travel back to the tank and explode the craft" (a player, 2026-12-30). A stream out of a torn tank is laid out from its hole, down the wind and falling, and where the flame of a running engine, a
    /// leak that burns or a burning puddle reaches into it, it catches there. The fire runs back up the stream as fast as it burns less the wind that carries the stream away: with its own oxidizer in it nearly
    /// always, fuel alone in the air only at some speed. Once it is back at the hole the tank burns, and goes up some moments later. A puddle on the ground catches the same way, and the leak over it from it.
    /// </summary>
    public sealed partial class Crashes
    {
        struct Flame { public Vector3 at, way; public float far, wide; public Leak of; }
        readonly List<Flame> flames = new List<Flame>();
        float flamesAt = -1f;
        /// <summary>How fast a fire runs up a spray, m/s: fuel in the air, and fuel with its own oxidizer in it; how much of the wind past the craft the stream feels in the wake it lies in.</summary>
        public static float RunsInAir = 30f, RunsMixed = 110f, WindFelt = 0.3f;

        /// <summary>The flames there are near the leaks, ten times a second: engines that run, tanks that burn and puddles that do.</summary>
        void FindFlames(float now)
        {
            flames.Clear(); flamesAt = now;
            foreach (Vessel v in FlightGlobals.VesselsLoaded)
            {
                if (v == null || v.packed) continue;
                for (int n = 0; n < v.parts.Count; n++)
                {
                    Part p = v.parts[n];
                    if (p == null || p.State == PartStates.DEAD) continue;
                    for (int i = 0; i < p.Modules.Count; i++)
                    {
                        if (!(p.Modules[i] is ModuleEngines e) || !e.EngineIgnited || e.finalThrust < 0.5f || e.thrustTransforms == null) continue;
                        float root = Mathf.Sqrt(e.finalThrust / Mathf.Max(1, e.thrustTransforms.Count));
                        // (a flame some twenty meters long for two hundred kilonewtons, forty for a big booster)
                        foreach (Transform t in e.thrustTransforms) if (t != null) flames.Add(new Flame { at = t.position, way = t.forward, far = 3f + 1.1f * root, wide = 0.3f + 0.035f * root });
                    }
                }
            }
            foreach (Leak l in leaks)
                if (l.lit && l.h != null && l.h.part != null)
                    flames.Add(new Flame { at = l.h.part.transform.TransformPoint(l.local), way = l.h.part.transform.TransformDirection(l.dir), far = 4f, wide = 0.6f + l.wide, of = l });
            Vector3 at, up; float r;
            for (int k = 0; Marks.Alight(k, out at, out up, out r); k++) flames.Add(new Flame { at = at, way = up, far = 1f + 1.5f * r, wide = 0.7f * r });
        }

        /// <summary>Whether a flame reaches a ball there, so wide.</summary>
        bool Reached(Vector3 at, float wide, Leak but)
        {
            for (int n = 0; n < flames.Count; n++)
            {
                Flame f = flames[n];
                if (f.of != null && f.of == but) continue;
                float s = Vector3.Dot(at - f.at, f.way);
                if (s < -wide || s > f.far + wide) continue;
                float room = f.wide + 0.1f * Mathf.Max(s, 0f) + wide;
                if ((at - f.at - f.way * s).sqrMagnitude < room * room) return true;
            }
            return false;
        }

        /// <summary>Where what left the hole so many seconds ago is by now: driven out a few meters, taken along by the wind within half a second, and falling where the craft stands still.</summary>
        static Vector3 Stream(Vector3 hole, Vector3 way, Vector3 up, Vector3 wind, bool aloft, float t)
        {
            const float drag = 0.5f;
            return hole + way * (8f * t * Mathf.Exp(-t)) + wind * (t - drag * (1f - Mathf.Exp(-t / drag))) - up * (aloft ? 0f : 4.9f * t * t);
        }

        /// <summary>The fire on its way back up a stream, shown as flame laid along what has burnt so far (each frame, with the leaks).</summary>
        void RunsBack(Leak leak, Part p, Vector3d going, float now)
        {
            if (noTrails || leak.lit || !(leak.back > now) || leak.at <= 0f || p == null || p.vessel == null) return;
            Vector3 hole = p.transform.TransformPoint(leak.local), way = p.transform.TransformDirection(leak.dir), up = FlightGlobals.getUpAxis(hole);
            Vector3 wind = p.vessel.atmDensity > 1e-4 ? -(Vector3)p.vessel.srf_velocity : Vector3.zero;
            float front = Mathf.Clamp01((leak.back - now) / Mathf.Max(0.02f, leak.back - leak.from));
            for (int k = 0; k < 3; k++)
            {
                float x = Mathf.Lerp(front, 1f, 0.33f * k);
                try { Feed.Trail((int)p.flightID * 7 + 4 + k, Stream(hole, way, up, wind, leak.aloft, leak.at * x), going, 0.35f + 0.5f * leak.wide + 0.5f * x, 0.4f, 0.9f, leak.shade, leak.warm, leak.tint, 1f); }
                catch (System.Exception) { noTrails = true; }
            }
        }

        /// <summary>One leak that isn't lit, this step: caught by a flame somewhere along its stream, and lit once the fire is back at the tank.</summary>
        void CatchAlong(Leak leak, Part p, float now)
        {
            if (leak.lit || leak.tint == 1 || !Frag.Fires) return;
            if (leak.back > 0f)
            {
                if (now < leak.back) return;
                if (Propellant(p) < 5.0) { leak.back = -1f; return; }
                leak.lit = true; leak.back = 0f;
                leak.until = Mathf.Min(leak.until, now + Random.Range(0.5f, 2.6f) / Mathf.Max(0.3f, Frag.Times(Frag.Burning)));
                Note(Name(leak.h) + ": the fire has run back to it");
                return;
            }
            if (leak.back < 0f || now - leak.looked < 0.1f || Frag.Times(Frag.Burning) < 0.01f) return;
            leak.looked = now;
            bool own = Oxidiser(p) > 1.0;
            if (!own && !Breathes(p)) return;
            if (now - flamesAt > 0.09f || now < flamesAt) FindFlames(now);
            if (flames.Count == 0) return;
            Vector3 hole = p.transform.TransformPoint(leak.local), way = p.transform.TransformDirection(leak.dir), up = FlightGlobals.getUpAxis(hole);
            Vessel v = p.vessel;
            Vector3 wind = v != null && v.atmDensity > 1e-4 ? -(Vector3)v.srf_velocity : Vector3.zero;
            float speed = wind.magnitude;
            Vector3 was = hole; float along = 0f;
            for (int k = 0; k <= 9; k++)
            {
                float t = 0.02f * k * k;                     // (out to a second and a half)
                Vector3 at = Stream(hole, way, up, wind, leak.aloft, t);
                along += (at - was).magnitude; was = at;
                if (along > 70f) break;
                if (!Reached(at, leak.wide + 0.06f * along, leak)) continue;
                float runs = (own ? RunsMixed : RunsInAir) - WindFelt * speed;
                if (runs < 3f) { if (!leak.told) { leak.told = true; Note(Name(leak.h) + " streams through a flame, but at " + speed.ToString("F0") + " m/s the fire can't run back to it"); } return; }
                leak.back = now + 0.05f + along / runs; leak.from = now; leak.at = t;
                Note(Name(leak.h) + ": what runs out of it is lit " + along.ToString("F0") + " m behind the hole, and the fire is back in " + (along / runs).ToString("F1") + " s");
                return;
            }
            // (and from its own puddle, if a flame has lit that: some ten meters a second over the fuel)
            float wide;
            if (!leak.aloft && Marks.LitUnder(leak, out wide)) { leak.back = now + 0.2f + wide / 10f; Note(Name(leak.h) + ": its puddle burns, and the fire climbs back to it"); }
        }

        /// <summary>The puddles that flames reach catch, ten times a second.</summary>
        void PuddlesCatch(float now)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (!Frag.Fires || (now - puddlesAt < 0.1f && now >= puddlesAt) || Frag.Times(Frag.Burning) < 0.01f || v == null || !Breathes(v.rootPart) || !Marks.AnyUnlit()) return;
            puddlesAt = now;
            if (now - flamesAt > 0.09f || now < flamesAt) FindFlames(now);
            if (flames.Count > 0) Marks.Catch((at, r) => Reached(at, 0.6f * r + 0.3f, null));
        }
        float puddlesAt = -1f;
    }
}
