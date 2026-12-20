using System;
using System.Collections.Generic;
using UnityEngine;

namespace Fragmentation
{
    /// <summary>The hole a round leaves in a skin (see Hull.Holed): going in, clean (In) or burnt (Burnt: an incendiary round); going
    /// out, its petals bent the way it went (Out), or torn far bigger by the shock in a tank's liquid (Tear); a shell gone off on it
    /// (Blast). (The same order as Holes' own.)</summary>
    public enum HoleKind { In, Burnt, Out, Tear, Blast }

    /// <summary>
    /// (2026-12-18) A round's hole cut into the part's own skin, where the part's skin is drawn by this (see Holes for what a round
    /// does, and the Research page, Bullets). A skin's panels are a few triangles each, as the part's mesh has them: a long tank's
    /// side is strips a metre or two long. About each hole the triangles it touches are cut finer, the finest at the hole (about a
    /// third of its radius, none under a millimetre and a half) and coarser as they go further off; each where it is longest, and
    /// turned between cuts to keep them near even (see Even). An edge shared with the skin about may be cut too: the corner made
    /// there lies on the edge's line, as cut and as the plan's triangles move after (a share of the way between its two corners),
    /// so nothing cracks apart there. Then
    /// the hole is cut out along its outline (an ellipse, the round's path laid on the skin its long way, ragged as torn metal is)
    /// and the metal about it bent as a round bends it:
    ///
    /// * going in, the skin dished in about the hole (its edge bent in most), and the paint knocked off round it (bare metal),
    ///   or burnt (an incendiary round), or blackened over two or three of its widths and pitted by its fragments (a shell gone
    ///   off on it);
    /// * going out, the metal in the hole bent out the way the round went, in petals torn apart along cracks from the middle,
    ///   each curled back about its root; a tear (the shock in a tank's liquid) bulges the wall about it out, its petals longer,
    ///   curled further back and some torn off short, and cracks running out from it.
    ///
    /// Every torn edge is drawn as thick as the wall, the petals' backs bare metal, and behind a small hole a dark hollow (the
    /// inside of the part, unlit through so small a hole); a big one opens the skin, whose inside is then drawn as a torn
    /// panel's is. The holes go with the skin as it is crushed, dented or bent back after: each corner of the finer triangles
    /// is kept as a place in the triangle of the plan it was cut from, moved and turned as that triangle is.
    /// </summary>
    public sealed partial class Hull
    {
        // ================================================================== the figures

        /// <summary>Most holes cut into one part's skin (more are drawn on it as marks: see Holes).</summary>
        public static int MostCut = 48;
        /// <summary>Most triangles one stretch of holed skin is cut into, and all of one part's holes together.</summary>
        public static int MostPatchTris = 8000, MostHoleTris = 40000;
        /// <summary>A hole up to this radius (m) has a dark hollow drawn behind it; a bigger one opens the skin (its inside drawn).</summary>
        public static float HollowUpTo = 0.08f;
        /// <summary>The finest triangles cut at a hole (m), and the coarsest at a big one.</summary>
        public static float FinestCut = 0.0015f, CoarsestCut = 0.06f;
        /// <summary>How fast the triangles grow away from a hole: so much bigger for each metre further off.</summary>
        const float Grade = 0.75f;
        /// <summary>How finely a hole's outline and ring are kept, round it.</summary>
        const int Around = 128;

        // ================================================================== what is kept

        /// <summary>A round's hole, as it was made (kept in the save): in the part's axes.</summary>
        struct Shot
        {
            public Vector3 at, n, d;          // where, on the skin as it lay unbroken; the way out of the skin there; the round's way
            public float ra, rb, bulge;       // its radius along the round's way laid on the skin, and across it; (a tear) the wall about it bulged out so far
            public HoleKind style;
            public int seed;                  // how its outline, ring and petals are torn
        }

        /// <summary>
        /// A stretch of skin cut finer about one or more holes, drawn in place of the plan's triangles it was cut from (source).
        /// Each corner is a place in one of those triangles (k; b, the shares of its second and third corners), moved off it by h
        /// and facing f as the skin lay when it was cut; with its texture's places (outside, and inside) and tangent. Its triangles
        /// are three corners each, in turn: what each is drawn with (use), and whether its back is drawn whatever (a petal's).
        /// </summary>
        sealed class Patch
        {
            public readonly List<int> shots = new List<int>();
            public readonly List<int> source = new List<int>();
            public bool built, open;
            public int[] k;
            public Vector2[] b, uv, uvIn;
            public Vector3[] h, f;
            public Vector4[] tg;
            public int corners, tris, skinTris;   // (its triangles: the skin's first, then the hollows')
            public byte[] use;
            public bool[] both;
            public int[] strips;              // the torn edges: pairs of corners
            public int stripCount;
            public int at;                    // where its corners begin among all the patches'
            public float ms;
            public CutJob job;                // (on the game's thread) its cut, asked of the worker and not yet taken in
        }

        /// <summary>
        /// A stretch to be cut by the worker: what it is cut from as things were when it was asked for (the plan, where its triangles
        /// lie, the holes), and what it came to (a stretch of the same holes and source, cut; its source triangles' facings).
        /// </summary>
        sealed class CutJob
        {
            public Patch of;
            public HullPlan plan;
            public Vector3[] rest, restN;
            public Shot[] shots;
            public float scale;
            public Patch made;
            public Vector3[] faces;
            public Exception error;
            public volatile bool done;
            // (its stretch joined into a bigger one since it was asked for, or mended: not to be cut, or no further)
            public volatile bool dropped;
        }

        const byte UsePaint = 0, UseBare = 1, UseScorch = 2, UseSoot = 3, UseDark = 4;

        readonly List<Shot> shots = new List<Shot>();
        readonly List<Patch> patches = new List<Patch>();
        Patch[] patchOf;                      // each of the plan's triangles' patch (null: none)
        // (the stretches drawn: each cut, and let go only when the stretch cut to follow it is ready, so that a hole near others
        // does not take theirs away while it is cut; and this hull's cuts asked of the worker)
        readonly List<Patch> drawnPatches = new List<Patch>();
        Patch[] drawnOf;
        readonly List<CutJob> jobs = new List<CutJob>();
        Vector3[] builtFace;                  // each such triangle's facing as it lay when its patch was cut
        Quaternion[] turnNow;                 // and how it is turned from that now (worked out at each drawing)
        bool patchesDue, holesOpen;
        int patchCorners, patchStrips, patchTris;
        float patchMs, patchLastMs;
        static Material hollow;
        public static long PatchTicks;
        public static int PatchesCut, PatchFaults;

        /// <summary>How many rounds' holes are cut into this skin.</summary>
        public int HoleCount => shots.Count;

        /// <summary>
        /// A round's hole in this skin: where (the part's axes, on the skin), the way out of the skin there and the round's way (the
        /// part's axes), its radius along its way laid on the skin and across it (the scene's metres), its kind, and (a tear) how far
        /// the wall about it is bulged out (m). False where it cannot be cut here (too many already, no skin of this part facing
        /// that way there, too many triangles already): it is drawn as a mark instead (see Holes).
        /// </summary>
        public bool Holed(Vector3 at, Vector3 n, Vector3 d, float ra, float rb, HoleKind style, float bulge)
        {
            if (plan == null || !plan.ready || plan.engine || part == null || rest == null || shots.Count >= MostCut) return false;
            if (n.sqrMagnitude < 1e-8f || d.sqrMagnitude < 1e-8f) return false;
            float scale = Mathf.Max(1e-3f, Mathf.Abs(part.transform.lossyScale.x));
            var s = new Shot
            {
                at = at, n = n.normalized, d = d.normalized,
                ra = Mathf.Max(ra, 1e-4f) / scale, rb = Mathf.Max(rb, 1e-4f) / scale, bulge = Mathf.Max(0f, bulge) / scale,
                style = style, seed = UnityEngine.Random.Range(1, int.MaxValue)
            };
            if (!Take(s)) return false;
            if (!shown) Show();
            dirty = true;
            return true;
        }

        /// <summary>A hole taken into the stretches of skin to be cut: with those it touches, cut again as one.</summary>
        bool Take(Shot s)
        {
            int T = plan.slot.Length;
            if (patchOf == null || patchOf.Length != T) { patchOf = new Patch[T]; builtFace = new Vector3[T]; turnNow = new Quaternion[T]; }
            List<int> mine = Sources(s, Zone(s));
            if (mine.Count == 0) return false;
            var joined = new List<Patch>();
            foreach (int k in mine) { Patch q = patchOf[k]; if (q != null && !joined.Contains(q)) joined.Add(q); }
            int others = 0, count = mine.Count;
            foreach (Patch q in patches) { if (joined.Contains(q)) count += q.source.Count; else others += q.tris; }
            if (others > MostHoleTris || count > 4000) return false;
            var p = new Patch();
            var seen = new HashSet<int>();
            foreach (Patch q in joined)
            {
                p.shots.AddRange(q.shots);
                foreach (int k in q.source) { patchOf[k] = null; if (seen.Add(k)) p.source.Add(k); }
                patches.Remove(q);
            }
            foreach (int k in mine) if (seen.Add(k)) p.source.Add(k);
            shots.Add(s);
            p.shots.Add(shots.Count - 1);
            foreach (int k in p.source) patchOf[k] = p;
            patches.Add(p);
            patchesDue = true;
            return true;
        }

        /// <summary>All the holes cut again from what is kept of them (after some were mended, or from the save).</summary>
        void Recut()
        {
            var keep = new List<Shot>(shots);
            shots.Clear(); patches.Clear(); patchOf = null; drawnPatches.Clear(); drawnOf = null; patchCorners = patchStrips = patchTris = 0;
            foreach (Shot s in keep) Take(s);
            patchesDue = true; topology = true; dirty = true;
        }

        /// <summary>So many (a share) of the holes mended: the oldest first.</summary>
        void MendHoles(float share)
        {
            if (shots.Count == 0 || share <= 0f) return;
            int drop = Mathf.Clamp(Mathf.RoundToInt(share * shots.Count), 0, shots.Count);
            if (drop == 0) return;
            shots.RemoveRange(0, drop);
            Recut();
        }

        // (how far out from a hole, in its radii, the skin about it is touched: its ring, dish or bulge, pits and cracks)
        static float HoleReach(HoleKind k) => k == HoleKind.In ? 1.9f : k == HoleKind.Burnt ? 3.8f : k == HoleKind.Out ? 1.7f : k == HoleKind.Tear ? 2.5f : 6f;
        static float Zone(Shot s) => Mathf.Max(s.ra, s.rb) * 1.4f * HoleReach(s.style) + 0.003f;

        /// <summary>The plan's triangles a hole touches: within its reach, on panels still on, facing its way.</summary>
        List<int> Sources(Shot s, float zone)
        {
            var list = new List<int>();
            float z2 = zone * zone, pad = zone + 0.05f;
            Vector3 c = s.at;
            for (int ci = 0; ci < plan.cells.Length; ci++)
            {
                if (gone[ci]) continue;
                HullPlan.Cell cell = plan.cells[ci];
                // (the plan's bounds: a few centimetres out for a mesh that has moved since it was cut)
                if (c.x < cell.lo.x - pad || c.x > cell.hi.x + pad || c.y < cell.lo.y - pad || c.y > cell.hi.y + pad || c.z < cell.lo.z - pad || c.z > cell.hi.z + pad) continue;
                foreach (int k in cell.tris)
                {
                    int i = 3 * k;
                    Vector3 nk = restN[i] + restN[i + 1] + restN[i + 2];
                    if (Vector3.Dot(nk, s.n) <= 0.2f * nk.magnitude) continue;
                    if ((Closest(c, rest[i], rest[i + 1], rest[i + 2]) - c).sqrMagnitude < z2) list.Add(k);
                }
            }
            return list;
        }

        /// <summary>The nearest point of a triangle to a point (Ericson's).</summary>
        static Vector3 Closest(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
        {
            Vector3 ab = b - a, ac = c - a, ap = p - a;
            float d1 = Vector3.Dot(ab, ap), d2 = Vector3.Dot(ac, ap);
            if (d1 <= 0f && d2 <= 0f) return a;
            Vector3 bp = p - b;
            float d3 = Vector3.Dot(ab, bp), d4 = Vector3.Dot(ac, bp);
            if (d3 >= 0f && d4 <= d3) return b;
            float vc = d1 * d4 - d3 * d2;
            if (vc <= 0f && d1 >= 0f && d3 <= 0f) return a + ab * (d1 / (d1 - d3));
            Vector3 cp = p - c;
            float d5 = Vector3.Dot(ab, cp), d6 = Vector3.Dot(ac, cp);
            if (d6 >= 0f && d5 <= d6) return c;
            float vb = d5 * d2 - d1 * d6;
            if (vb <= 0f && d2 >= 0f && d6 <= 0f) return a + ac * (d2 / (d2 - d6));
            float va = d3 * d6 - d5 * d4;
            if (va <= 0f && d4 - d3 >= 0f && d5 - d6 >= 0f) return b + (c - b) * ((d4 - d3) / ((d4 - d3) + (d5 - d6)));
            float denom = 1f / (va + vb + vc);
            return a + ab * (vb * denom) + ac * (vc * denom);
        }

        // ================================================================== a hole as cut

        /// <summary>A hole as cut: its frame and outline, and what is done to the skin about it (worked out from its Shot's seed).</summary>
        sealed class Cut
        {
            public HoleKind kind;
            public Vector3 c, n, u, w;
            public float R, mean;                                   // its outline's greatest radius, and its two radii's mean
            public readonly float[] outline = new float[Around + 1], ring = new float[Around + 1];
            public bool removed, hollow;                            // the metal in it gone (going in), or bent out as petals (going out); a dark hollow behind it
            public float dish, dishTo;                              // the wall about it pushed in or bulged out so far at its edge, to so many radii out
            public Vector3 dishWay, bendWay;
            public int sectors;                                     // its petals: how many, where the first begins, each one's bend (radians) and the share of its length left on
            public float sector0;
            public float[] bend, keep;
            public byte ringUse;                                    // what the ring about it is (bare metal, soot), and how far (a share of the ring) a lighter scorch runs past it
            public float scorch;
            public Vector2[] pit; public float[] pitR;              // (a shell) its fragments' pits, in its own plane
            public Vector2[] crackA, crackB; public float[] crackW; // (a tear) cracks running out from it
            public float h0, zin, zmax;                             // the triangles' size at it and out to so far; how far off its plane the skin may lie and be in it

            float Table(float[] t, float th)
            {
                float x = th * (Around / (2f * Mathf.PI));
                x -= Mathf.Floor(x / Around) * Around;
                int i = (int)x;
                if (i >= Around) i = Around - 1;
                float f = x - i;
                return t[i] + (t[i + 1] - t[i]) * f;
            }
            public float OutlineAt(float th) => Table(outline, th);
            public float RingAt(float th) => Table(ring, th);

            /// <summary>How far inside its outline a place is (less than nought: inside), its angle about the middle, its share of the
            /// outline's radius out, and where it lies in the hole's plane.</summary>
            public float Inside(Vector3 p, out float th, out float rho, out Vector2 at)
            {
                float qx = p.x - c.x, qy = p.y - c.y, qz = p.z - c.z;
                float x = qx * u.x + qy * u.y + qz * u.z, y = qx * w.x + qy * w.y + qz * w.z, z = qx * n.x + qy * n.y + qz * n.z;
                at = new Vector2(x, y);
                float r = Mathf.Sqrt(x * x + y * y);
                th = Mathf.Atan2(y, x);
                rho = r / Mathf.Max(1e-7f, OutlineAt(th));
                float f = rho - 1f;
                float az = z < 0f ? -z : z;
                if (az > zmax) f = Mathf.Max(f, (az - zmax) / Mathf.Max(1e-6f, R));
                return f;
            }
        }

        static float Rnd(System.Random r, float lo, float hi) => lo + (float)r.NextDouble() * (hi - lo);

        /// <summary>A hole worked out from what is kept of it: the same every time for the same seed.</summary>
        static Cut Prepare(Shot s, float fine, float coarse, float th, float hollowTo)
        {
            var r = new System.Random(s.seed);
            var x = new Cut { kind = s.style, c = s.at, n = s.n };
            Vector3 u = Vector3.ProjectOnPlane(s.d, s.n);
            if (u.sqrMagnitude < 1e-4f) u = Vector3.ProjectOnPlane(Mathf.Abs(s.n.y) < 0.9f ? Vector3.up : Vector3.right, s.n);
            x.u = u.normalized;
            x.w = Vector3.Cross(s.n, x.u).normalized;
            float m = x.mean = 0.5f * (s.ra + s.rb);
            HoleKind k = s.style;
            bool goingOut = Vector3.Dot(s.d, s.n) > 0f;
            float jag, ringBase;
            switch (k)
            {
                case HoleKind.Out:
                    jag = 0.12f; ringBase = Rnd(r, 1.12f, 1.3f);
                    x.ringUse = UseBare;
                    x.sectors = r.Next(4, 7);
                    x.dish = Rnd(r, 0.06f, 0.14f) * m; x.dishTo = 1.6f;
                    x.dishWay = goingOut ? (s.n * 0.6f + s.d * 0.4f).normalized : s.n;
                    break;
                case HoleKind.Tear:
                    jag = 0.25f; ringBase = Rnd(r, 1.1f, 1.25f);
                    x.ringUse = UseBare;
                    x.sectors = r.Next(5, 9);
                    x.dish = Mathf.Max(s.bulge, 0.12f * m); x.dishTo = 2.2f;
                    x.dishWay = s.n;
                    break;
                case HoleKind.Blast:
                    jag = 0.3f; ringBase = Rnd(r, 2.4f, 3.6f);
                    x.removed = true; x.ringUse = UseSoot; x.scorch = 0.3f;
                    x.dish = Rnd(r, 0.35f, 0.55f) * m; x.dishTo = 1.9f;
                    x.dishWay = -s.n;
                    break;
                case HoleKind.Burnt:
                    jag = 0.06f; ringBase = Rnd(r, 1.8f, 2.6f);
                    x.removed = true; x.ringUse = UseSoot; x.scorch = 0.3f;
                    x.dish = Rnd(r, 0.22f, 0.38f) * m; x.dishTo = 1.6f;
                    x.dishWay = goingOut ? -s.n : (-s.n * 0.6f + s.d * 0.4f).normalized;
                    break;
                default:
                    jag = 0.05f; ringBase = Rnd(r, 1.35f, 1.8f);
                    x.removed = true; x.ringUse = UseBare;
                    x.dish = Rnd(r, 0.22f, 0.38f) * m; x.dishTo = 1.6f;
                    x.dishWay = goingOut ? -s.n : (-s.n * 0.6f + s.d * 0.4f).normalized;
                    break;
            }
            x.bendWay = goingOut ? s.n : -s.n;
            // ---- its outline (an ellipse, ragged by a few waves round it) and the ring about it
            var amp = new float[6];
            var ph = new float[6];
            for (int j = 0; j < 6; j++) { amp[j] = jag * Rnd(r, 0.5f, 1f) * 0.6f / (1f + 0.5f * j); ph[j] = Rnd(r, 0f, 2f * Mathf.PI); }
            float rp1 = Rnd(r, 0f, 2f * Mathf.PI), rp2 = Rnd(r, 0f, 2f * Mathf.PI);
            float R = 0f;
            for (int j = 0; j < Around; j++)
            {
                float a = 2f * Mathf.PI * j / Around;
                float co = Mathf.Cos(a), si = Mathf.Sin(a);
                float e = s.ra * s.rb / Mathf.Sqrt(s.rb * s.rb * co * co + s.ra * s.ra * si * si);
                float J = 1f;
                for (int q = 0; q < 6; q++) J += amp[q] * Mathf.Sin((q + 2) * a + ph[q]);
                x.outline[j] = e * Mathf.Clamp(J, 0.55f, 1.6f);
                x.ring[j] = ringBase * (1f + 0.12f * Mathf.Sin(3f * a + rp1) + 0.08f * Mathf.Sin(7f * a + rp2));
                R = Mathf.Max(R, x.outline[j]);
            }
            x.outline[Around] = x.outline[0];
            x.ring[Around] = x.ring[0];
            x.R = R;
            // ---- its petals: each bent about its root, some torn off short (a petal curled a quarter turn still stands over the hole,
            // its tip a third of the way out; curled half a turn, its tip is back over its root: the hole open, as a round's exit is)
            if (!x.removed)
            {
                x.sector0 = Rnd(r, 0f, 2f * Mathf.PI);
                x.bend = new float[x.sectors];
                x.keep = new float[x.sectors];
                bool tear = k == HoleKind.Tear;
                for (int j = 0; j < x.sectors; j++)
                {
                    x.bend[j] = Mathf.Deg2Rad * (tear ? Rnd(r, 120f, 200f) : Rnd(r, 95f, 170f));
                    x.keep[j] = tear ? Rnd(r, 0.55f, 1f) : Rnd(r, 0.85f, 1f);
                }
            }
            // ---- a shell's fragments' pits about it
            if (k == HoleKind.Blast)
            {
                int pits = r.Next(5, 11);
                x.pit = new Vector2[pits];
                x.pitR = new float[pits];
                for (int j = 0; j < pits; j++)
                {
                    float a = Rnd(r, 0f, 2f * Mathf.PI), far = Rnd(r, 1.6f, 4.5f) * m;
                    x.pit[j] = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * far;
                    x.pitR[j] = Mathf.Max(Rnd(r, 0.06f, 0.14f) * m, 0.8f * fine);
                }
            }
            // ---- a tear's cracks running out from it
            if (k == HoleKind.Tear)
            {
                int cracks = r.Next(2, 5);
                x.crackA = new Vector2[cracks];
                x.crackB = new Vector2[cracks];
                x.crackW = new float[cracks];
                for (int j = 0; j < cracks; j++)
                {
                    float a = Rnd(r, 0f, 2f * Mathf.PI);
                    var out1 = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                    float turn = Rnd(r, -0.4f, 0.4f);
                    var way = new Vector2(out1.x * Mathf.Cos(turn) - out1.y * Mathf.Sin(turn), out1.x * Mathf.Sin(turn) + out1.y * Mathf.Cos(turn));
                    x.crackA[j] = out1 * (0.97f * x.OutlineAt(a));
                    x.crackB[j] = x.crackA[j] + way * (Rnd(r, 0.4f, 1.2f) * m);
                    x.crackW[j] = Mathf.Max(0.05f * m, 0.6f * fine);
                }
            }
            x.h0 = Mathf.Clamp(m / 3.5f, fine, coarse);
            // (fine out to where the wall about it is bent; its ring's edge, further out, is drawn by triangles as they grow from there)
            x.zin = R * x.dishTo + x.h0;
            x.hollow = R < hollowTo;
            x.zmax = 0.6f * R + 3f * th;
            return x;
        }

        // ================================================================== cutting a stretch of skin

        // ---- what a patch is cut in (kept from one to the next: on the game's thread alone)
        struct PE { public int a, b, mid, c0, c1; public float t; public bool border, mark; }
        struct PT { public int v0, v1, v2, e0, e1, e2, k; public Vector2 b0, b1, b2; }
        static Vector3[] wv = new Vector3[2048];
        static float[] wh = new float[2048], wf = new float[2048];
        static int wn;
        static PE[] we = new PE[4096];
        static int wen;
        static PT[] wt = new PT[2048], wt2 = new PT[2048];
        static int wtn;
        static Cut[] cutNow = new Cut[8];
        static int cutN;
        static float wantFine;
        static readonly Dictionary<long, int> weld = new Dictionary<long, int>();
        static readonly Dictionary<long, int> edgeAt = new Dictionary<long, int>();
        static readonly Dictionary<long, int> edgeUses = new Dictionary<long, int>();
        static readonly List<int> firstTris = new List<int>();
        static readonly Dictionary<long, int> slotAt = new Dictionary<long, int>();
        static readonly List<Vector3> slotSum = new List<Vector3>();

        static long PlaceKey(Vector3 p)
        {
            long x = (long)Mathf.Round(p.x * 20000f) & 0x1FFFFF, y = (long)Mathf.Round(p.y * 20000f) & 0x1FFFFF, z = (long)Mathf.Round(p.z * 20000f) & 0x1FFFFF;
            return (x << 42) | (y << 21) | z;
        }
        static long PairKey(int a, int b) => a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;

        /// <summary>The size of triangle wanted about a place: fine at each hole, its pits and its cracks, coarser further off.</summary>
        static float Want(Vector3 p)
        {
            float best = float.MaxValue;
            for (int i = 0; i < cutN; i++)
            {
                Cut x = cutNow[i];
                float qx = p.x - x.c.x, qy = p.y - x.c.y, qz = p.z - x.c.z;
                float dist = Mathf.Sqrt(qx * qx + qy * qy + qz * qz);
                float h = x.h0 + Grade * Mathf.Max(0f, dist - x.zin);
                if (h < best) best = h;
                if (x.ringUse != UsePaint && dist > x.zin)
                {
                    // (along its ring's edge, and its scorch's: a tenth of their radius, or finer)
                    x.Inside(p, out float th, out float rho, out Vector2 _);
                    float o = x.OutlineAt(th), ring = x.RingAt(th);
                    for (int edge = 0; edge < (x.scorch > 0f ? 2 : 1); edge++)
                    {
                        float rr = ring * (edge == 0 ? 1f : 1f + x.scorch);
                        float hr = Mathf.Max(x.h0, 0.1f * rr * o);
                        h = hr + Grade * Mathf.Max(0f, Mathf.Abs(rho - rr) * o - hr);
                        if (h < best) best = h;
                    }
                }
                if (x.pit == null && x.crackA == null) continue;
                var at = new Vector2(qx * x.u.x + qy * x.u.y + qz * x.u.z, qx * x.w.x + qy * x.w.y + qz * x.w.z);
                if (x.pit != null)
                    for (int j = 0; j < x.pit.Length; j++)
                    {
                        float dd = (at - x.pit[j]).magnitude;
                        h = Mathf.Max(wantFine, 0.8f * x.pitR[j]) + Grade * Mathf.Max(0f, dd - x.pitR[j]);
                        if (h < best) best = h;
                    }
                if (x.crackA != null)
                    for (int j = 0; j < x.crackA.Length; j++)
                    {
                        float dd = SegmentGap(at, x.crackA[j], x.crackB[j], out float _);
                        h = Mathf.Max(wantFine, 1.2f * x.crackW[j]) + Grade * Mathf.Max(0f, dd - x.crackW[j]);
                        if (h < best) best = h;
                    }
            }
            return Mathf.Max(best, wantFine);
        }

        static float SegmentGap(Vector2 p, Vector2 a, Vector2 b, out float along)
        {
            Vector2 ab = b - a;
            float l2 = ab.sqrMagnitude;
            along = l2 > 1e-14f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / l2) : 0f;
            return (p - (a + ab * along)).magnitude;
        }

        static int NewVert(Vector3 p)
        {
            if (wn == wv.Length) { Array.Resize(ref wv, wn * 2); Array.Resize(ref wh, wn * 2); Array.Resize(ref wf, wn * 2); }
            wv[wn] = p; wh[wn] = Want(p); wf[wn] = 1f;
            return wn++;
        }

        static int NewEdge(int a, int b, bool border)
        {
            if (wen == we.Length) Array.Resize(ref we, wen * 2);
            we[wen] = new PE { a = a, b = b, mid = -1, c0 = -1, c1 = -1, border = border };
            if (2 * wen + 1 < eTri.Length) { eTri[2 * wen] = -1; eTri[2 * wen + 1] = -1; }
            if (wen < eQueued.Length) eQueued[wen] = false;
            return wen++;
        }

        /// <summary>An edge cut so far along it from its first corner (unless it is already): the corner made there.</summary>
        static int SplitEdge(int e, float t)
        {
            if (we[e].mid >= 0) return we[e].mid;
            int a = we[e].a, b = we[e].b;
            int m = NewVert(Vector3.LerpUnclamped(wv[a], wv[b], t));
            int c0 = NewEdge(a, m, false), c1 = NewEdge(m, b, false);
            we[e].mid = m; we[e].c0 = c0; we[e].c1 = c1; we[e].t = t;
            return m;
        }

        /// <summary>A cut edge's two halves, from one of its corners: the one from that corner first; and how far along from it the cut is.</summary>
        static float Halves(int e, int from, out int first, out int second)
        {
            if (we[e].a == from) { first = we[e].c0; second = we[e].c1; return we[e].t; }
            first = we[e].c1; second = we[e].c0;
            return 1f - we[e].t;
        }

        static void AddTri(ref PT[] list, ref int n, int v0, int v1, int v2, int e0, int e1, int e2, int k, Vector2 b0, Vector2 b1, Vector2 b2)
        {
            if (n == list.Length) Array.Resize(ref list, n * 2);
            list[n++] = new PT { v0 = v0, v1 = v1, v2 = v2, e0 = e0, e1 = e1, e2 = e2, k = k, b0 = b0, b1 = b1, b2 = b2 };
        }

        // (a triangle turned so that its corner j comes first)
        static void Turn(PT T, int j, out int A, out int B, out int C, out int eab, out int ebc, out int eca, out Vector2 bA, out Vector2 bB, out Vector2 bC)
        {
            if (j == 0) { A = T.v0; B = T.v1; C = T.v2; eab = T.e0; ebc = T.e1; eca = T.e2; bA = T.b0; bB = T.b1; bC = T.b2; }
            else if (j == 1) { A = T.v1; B = T.v2; C = T.v0; eab = T.e1; ebc = T.e2; eca = T.e0; bA = T.b1; bB = T.b2; bC = T.b0; }
            else { A = T.v2; B = T.v0; C = T.v1; eab = T.e2; ebc = T.e0; eca = T.e1; bA = T.b2; bB = T.b0; bC = T.b1; }
        }

        static float EdgeLength2(int e) => (wv[we[e].a] - wv[we[e].b]).sqrMagnitude;

        /// <summary>
        /// The stretch cut finer: the edge furthest over the size wanted about it (more than a third over) cut in two at its middle,
        /// each triangle it parts cut in two from there to its third corner, and the edges about turned by Delaunay's rule (Even's);
        /// then the next, until none is over or there is no more room. Cut one at a time so, each where the triangles are as they
        /// are by then, the triangles come out near even and the edges between two thirds and four thirds of the size wanted (cut
        /// all at once, from a skin's long thin triangles, the corners fall in rows and the triangles come out thin).
        /// </summary>
        static void Refine(int most)
        {
            Adjacent();
            heapN = 0;
            for (int e = 0; e < wen; e++) { eQueued[e] = false; Offer(e); }
            evenWork.Clear();
            while (heapN > 0 && wtn + 2 <= most)
            {
                int e = HeapPop();
                if (eTri[2 * e] < 0 || we[e].mid >= 0) continue;
                Lepp(e, most, 0);
            }
        }

        /// <summary>An edge cut (Rivara's longest-edge propagation): where it is not the longest edge of a triangle it parts, that
        /// triangle's longest is cut first (and so on, each longer than the last), so that every triangle is cut along its longest
        /// edge and none comes out thinner than it was; each cut followed by Delaunay's turns about it.</summary>
        static void Lepp(int e, int most, int depth)
        {
            for (int guard = 0; guard < 64; guard++)
            {
                if (eTri[2 * e] < 0 || we[e].mid >= 0 || wtn + 2 > most) return;
                int t1 = eTri[2 * e], t2 = eTri[2 * e + 1];
                int l1 = LongestOf(t1, e), l2 = t2 >= 0 ? LongestOf(t2, e) : e;
                int other = l1 != e ? l1 : l2;
                if (other == e || depth > 48)
                {
                    made.Clear();
                    Halve(e);
                    FlipWork(64 + 16 * made.Count);
                    foreach (int m in made) Offer(m);
                    return;
                }
                Lepp(other, most, depth + 1);
            }
        }

        // (a triangle's longest edge: the one given, where it is as long as the longest to a part in a hundred thousand)
        static int LongestOf(int t, int prefer)
        {
            PT T = wt[t];
            float l0 = EdgeLength2(T.e0), l1 = EdgeLength2(T.e1), l2 = EdgeLength2(T.e2);
            float most = Mathf.Max(l0, Mathf.Max(l1, l2));
            if (EdgeLength2(prefer) >= most * 0.99998f) return prefer;
            return l0 >= l1 && l0 >= l2 ? T.e0 : l1 >= l2 ? T.e1 : T.e2;
        }

        static float[] heapKey = new float[1024];
        static int[] heapEdge = new int[1024];
        static int heapN;
        static readonly List<int> made = new List<int>();
        const float Over2 = (4f / 3f) * (4f / 3f);

        static void HeapPush(float key, int e)
        {
            if (heapN == heapKey.Length) { Array.Resize(ref heapKey, heapN * 2); Array.Resize(ref heapEdge, heapN * 2); }
            int i = heapN++;
            while (i > 0)
            {
                int up = (i - 1) >> 1;
                if (heapKey[up] >= key) break;
                heapKey[i] = heapKey[up]; heapEdge[i] = heapEdge[up];
                i = up;
            }
            heapKey[i] = key; heapEdge[i] = e;
        }

        static int HeapPop()
        {
            int top = heapEdge[0];
            heapN--;
            if (heapN == 0) return top;
            float key = heapKey[heapN];
            int last = heapEdge[heapN];
            int i = 0;
            while (true)
            {
                int c = 2 * i + 1;
                if (c >= heapN) break;
                if (c + 1 < heapN && heapKey[c + 1] > heapKey[c]) c++;
                if (heapKey[c] <= key) break;
                heapKey[i] = heapKey[c]; heapEdge[i] = heapEdge[c];
                i = c;
            }
            heapKey[i] = key; heapEdge[i] = last;
            return top;
        }

        /// <summary>An edge put up to be cut, if it is still drawn and over the size wanted about it.</summary>
        static void Offer(int e)
        {
            if (eTri[2 * e] < 0 || we[e].mid >= 0) return;
            float h = 0.5f * (wh[we[e].a] + wh[we[e].b]);
            float r = EdgeLength2(e) / Mathf.Max(1e-12f, h * h);
            if (r > Over2) HeapPush(r, e);
        }

        /// <summary>Each edge's two triangles (eTri, -1 for none), from the triangles as they are.</summary>
        static void Adjacent()
        {
            Room(wen + 64);
            for (int e = 0; e < wen; e++) { eTri[2 * e] = -1; eTri[2 * e + 1] = -1; }
            for (int t = 0; t < wtn; t++) { PT T = wt[t]; Link(T.e0, t); Link(T.e1, t); Link(T.e2, t); }
        }

        /// <summary>An edge cut in two at its middle, and each triangle it parts cut in two from there to its third corner (keeping
        /// the edges' triangles, eTri).</summary>
        static void Halve(int e)
        {
            int t1 = eTri[2 * e], t2 = eTri[2 * e + 1];
            Room(wen + 8);
            int M = SplitEdge(e, 0.5f);
            eTri[2 * e] = -1; eTri[2 * e + 1] = -1;
            for (int side = 0; side < 2; side++)
            {
                int t = side == 0 ? t1 : t2;
                if (t < 0) continue;
                PT T = wt[t];
                int j = T.e0 == e ? 0 : T.e1 == e ? 1 : 2;
                Turn(T, j, out int A, out int B, out int C, out int _, out int ebc, out int eca, out Vector2 bA, out Vector2 bB, out Vector2 bC);
                Halves(e, A, out int eAM, out int eMB);
                Vector2 bM = 0.5f * (bA + bB);
                Room(wen + 4);
                int eMC = NewEdge(M, C, false);
                wt[t] = new PT { v0 = A, v1 = M, v2 = C, e0 = eAM, e1 = eMC, e2 = eca, k = T.k, b0 = bA, b1 = bM, b2 = bC };
                int t3 = wtn;
                AddTri(ref wt, ref wtn, M, B, C, eMB, ebc, eMC, T.k, bM, bB, bC);
                eTri[2 * eMC] = t; eTri[2 * eMC + 1] = t3;
                Link(eAM, t); Link(eMB, t3);
                Relink(ebc, t, t3);
                made.Add(eMC);
                if (side == 0) { made.Add(eAM); made.Add(eMB); }
                Queue(ebc); Queue(eca);
            }
        }

        static void Queue(int e)
        {
            if (eQueued[e]) return;
            eQueued[e] = true;
            evenWork.Push(e);
        }

        static readonly List<KeyValuePair<float, int>> over = new List<KeyValuePair<float, int>>();

        static int[] eTri = new int[8192];
        static bool[] eQueued = new bool[4096];
        static readonly Stack<int> evenWork = new Stack<int>();
        public static long Flips;

        static void Link(int e, int t)
        {
            if (eTri[2 * e] < 0) eTri[2 * e] = t; else eTri[2 * e + 1] = t;
        }

        static void Relink(int e, int from, int to)
        {
            if (eTri[2 * e] == from) eTri[2 * e] = to; else if (eTri[2 * e + 1] == from) eTri[2 * e + 1] = to;
        }

        static void Room(int edges)
        {
            if (eQueued.Length >= edges) return;
            int n = edges * 2;
            Array.Resize(ref eQueued, n);
            int old = eTri.Length;
            Array.Resize(ref eTri, 2 * n);
            for (int i = old; i < eTri.Length; i++) eTri[i] = -1;
        }

        /// <summary>
        /// The triangles' shapes evened out: each edge between two triangles of one of the plan's triangles turned to join their other
        /// two corners instead, wherever the two angles facing it come to more than half a turn (Delaunay's rule). Cutting a long thin
        /// triangle in two along its longest edge gives two as long and thin, to the finest (a tank's side is strips a metre long and a
        /// few centimetres wide): turned so, they come out near even, and the fewer for it.
        /// </summary>
        static void Even()
        {
            Adjacent();
            evenWork.Clear();
            for (int e = 0; e < wen; e++) { eQueued[e] = false; if (eTri[2 * e + 1] >= 0) Queue(e); }
            made.Clear();
            FlipWork(12 * wtn + 64);
        }

        /// <summary>The edges waiting (evenWork) turned where Delaunay's rule says, and those about each turned one after it (the
        /// edges' triangles, eTri, kept): the edges made so noted (made).</summary>
        static void FlipWork(int budget)
        {
            while (evenWork.Count > 0 && budget-- > 0)
            {
                int e = evenWork.Pop();
                eQueued[e] = false;
                int t1 = eTri[2 * e], t2 = eTri[2 * e + 1];
                if (t1 < 0 || t2 < 0) continue;
                PT T1 = wt[t1], T2 = wt[t2];
                if (T1.k != T2.k) continue;
                int j1 = T1.e0 == e ? 0 : T1.e1 == e ? 1 : 2, j2 = T2.e0 == e ? 0 : T2.e1 == e ? 1 : 2;
                Turn(T1, j1, out int A, out int B, out int C, out int _, out int ebc, out int eca, out Vector2 bA, out Vector2 bB, out Vector2 bC);
                Turn(T2, j2, out int B2, out int A2, out int D, out int _, out int ead, out int edb, out Vector2 _, out Vector2 _, out Vector2 bD);
                if (A2 != A || B2 != B || C == D) continue;
                Vector3 pa = wv[A], pb = wv[B], pc = wv[C], pd = wv[D];
                Vector3 ca = pa - pc, cb = pb - pc, da = pa - pd, db = pb - pd;
                float sc = Vector3.Cross(ca, cb).magnitude, sd = Vector3.Cross(da, db).magnitude;
                if (sc < 1e-14f || sd < 1e-14f) continue;
                // (the cotangents of the two angles facing the edge: below nought together, the angles more than half a turn)
                if (Vector3.Dot(ca, cb) / sc + Vector3.Dot(da, db) / sd > -1e-4f) continue;
                // (turned only where both triangles it makes are clearly triangles: each angle of theirs at the new edge's ends over a
                // hundredth of a degree, so that three corners along a straight edge are never made one)
                Vector3 face = Vector3.Cross(pb - pa, pc - pa);
                float fm = face.magnitude;
                if (fm < 1e-20f) continue;
                face /= fm;
                Vector3 ad = pd - pa, ac = pc - pa, db2 = pb - pd, dc = pc - pd;
                if (Vector3.Dot(Vector3.Cross(ad, ac), face) <= 2e-4f * ad.magnitude * ac.magnitude
                    || Vector3.Dot(Vector3.Cross(db2, dc), face) <= 2e-4f * db2.magnitude * dc.magnitude) continue;
                Room(wen + 2);
                int edc = NewEdge(D, C, false);
                eTri[2 * edc] = t1; eTri[2 * edc + 1] = t2;
                eTri[2 * e] = -1; eTri[2 * e + 1] = -1;
                wt[t1] = new PT { v0 = A, v1 = D, v2 = C, e0 = ead, e1 = edc, e2 = eca, k = T1.k, b0 = bA, b1 = bD, b2 = bC };
                wt[t2] = new PT { v0 = D, v1 = B, v2 = C, e0 = edb, e1 = ebc, e2 = edc, k = T1.k, b0 = bD, b1 = bB, b2 = bC };
                Relink(ead, t2, t1);
                Relink(ebc, t1, t2);
                Flips++;
                made.Add(edc);
                Queue(ead); Queue(edb); Queue(ebc); Queue(eca);
            }
        }

        /// <summary>
        /// Every triangle cut along where the field over the corners (wf) is nought: one across it cut into a triangle on one side and
        /// two on the other, or (a corner on it) in two. A crossing within an eighth of an edge's length of a corner is taken there
        /// instead (the corner as on the line), so that nothing comes out thin. Cut so along a hole's outline, and then where the
        /// skin about it changes (its ring's edge, its scorch's, its pits' and its cracks'): each edge drawn along a line, not
        /// stepped by the triangles as they lie.
        /// </summary>
        static void CutAlong()
        {
            for (int t = 0; t < wtn; t++) { PT T = wt[t]; Snap(T.v0, T.v1); Snap(T.v1, T.v2); Snap(T.v2, T.v0); }
            int n2 = 0;
            for (int t = 0; t < wtn; t++)
            {
                PT T = wt[t];
                int s0 = Sign(wf[T.v0]), s1 = Sign(wf[T.v1]), s2 = Sign(wf[T.v2]);
                if (s0 * s1 >= 0 && s1 * s2 >= 0 && s2 * s0 >= 0) { AddTri(ref wt2, ref n2, T.v0, T.v1, T.v2, T.e0, T.e1, T.e2, T.k, T.b0, T.b1, T.b2); continue; }
                if (s0 == 0 || s1 == 0 || s2 == 0)
                {
                    // (a corner on the line, the other two either side of it: the edge between them cut, and joined to that corner)
                    int on = s0 == 0 ? 0 : s1 == 0 ? 1 : 2;
                    Turn(T, on, out int A, out int B, out int C, out int eab, out int ebc, out int eca, out Vector2 bA, out Vector2 bB, out Vector2 bC);
                    float fB = wf[B], fC = wf[C];
                    float tBC = fB / (fB - fC);
                    int X = SplitEdge(ebc, we[ebc].a == B ? tBC : 1f - tBC);
                    wf[X] = 0f;
                    tBC = Halves(ebc, B, out int eBX, out int eXC);
                    Vector2 bX = Vector2.LerpUnclamped(bB, bC, tBC);
                    int eAX = NewEdge(A, X, false);
                    AddTri(ref wt2, ref n2, A, B, X, eab, eBX, eAX, T.k, bA, bB, bX);
                    AddTri(ref wt2, ref n2, A, X, C, eAX, eXC, eca, T.k, bA, bX, bC);
                    continue;
                }
                int lone = s0 != s1 && s0 != s2 ? 0 : s1 != s0 && s1 != s2 ? 1 : 2;
                {
                    Turn(T, lone, out int A, out int B, out int C, out int eab, out int ebc, out int eca, out Vector2 bA, out Vector2 bB, out Vector2 bC);
                    float fA = wf[A], fB = wf[B], fC = wf[C];
                    // (where the line crosses its two edges from the lone corner: the same point for the triangle beyond each)
                    float tAB = fA / (fA - fB);
                    int X = SplitEdge(eab, we[eab].a == A ? tAB : 1f - tAB);
                    wf[X] = 0f;
                    tAB = Halves(eab, A, out int eAX, out int eXB);
                    float tCA = fC / (fC - fA);
                    int Y = SplitEdge(eca, we[eca].a == C ? tCA : 1f - tCA);
                    wf[Y] = 0f;
                    tCA = Halves(eca, C, out int eCY, out int eYA);
                    Vector2 bX = Vector2.LerpUnclamped(bA, bB, tAB), bY = Vector2.LerpUnclamped(bC, bA, tCA);
                    int eXY = NewEdge(X, Y, false);
                    AddTri(ref wt2, ref n2, A, X, Y, eAX, eXY, eYA, T.k, bA, bX, bY);
                    // (the four-sided rest cut along its shorter diagonal)
                    if ((wv[X] - wv[C]).sqrMagnitude <= (wv[B] - wv[Y]).sqrMagnitude)
                    {
                        int eXC = NewEdge(X, C, false);
                        AddTri(ref wt2, ref n2, X, B, C, eXB, ebc, eXC, T.k, bX, bB, bC);
                        AddTri(ref wt2, ref n2, X, C, Y, eXC, eCY, eXY, T.k, bX, bC, bY);
                    }
                    else
                    {
                        int eBY = NewEdge(B, Y, false);
                        AddTri(ref wt2, ref n2, X, B, Y, eXB, eBY, eXY, T.k, bX, bB, bY);
                        AddTri(ref wt2, ref n2, Y, B, C, eBY, ebc, eCY, T.k, bY, bB, bC);
                    }
                }
            }
            PT[] sw = wt; wt = wt2; wt2 = sw;
            wtn = n2;
        }

        static int Sign(float f) => f < 0f ? -1 : f > 0f ? 1 : 0;


        // (a line crossing an edge within an eighth of its length of one of its corners taken through that corner)
        static void Snap(int a, int b)
        {
            float fa = wf[a], fb = wf[b];
            if (fa == 0f || fb == 0f || (fa < 0f) == (fb < 0f)) return;
            float t = fa / (fa - fb);
            if (t < 0.125f) wf[a] = 0f;
            else if (t > 0.875f) wf[b] = 0f;
        }

        /// <summary>The lines a stretch is cut along, at a place: below nought inside, nought on it. 0: the holes' outlines; 1: their
        /// rings' edges; 2: their scorches'; 3: their pits'; 4: their cracks'. (float.MaxValue: none of that there.)</summary>
        static float Field(int line, Vector3 p)
        {
            float f = float.MaxValue;
            for (int i = 0; i < cutN; i++)
            {
                Cut x = cutNow[i];
                float o = x.Inside(p, out float th, out float rho, out Vector2 flat);
                switch (line)
                {
                    case 0: f = Mathf.Min(f, o); break;
                    case 1: if (x.ringUse != UsePaint) f = Mathf.Min(f, rho / x.RingAt(th) - 1f); break;
                    case 2: if (x.scorch > 0f) f = Mathf.Min(f, rho / (x.RingAt(th) * (1f + x.scorch)) - 1f); break;
                    case 3:
                        if (x.pit != null)
                            for (int j = 0; j < x.pit.Length; j++) f = Mathf.Min(f, (flat - x.pit[j]).magnitude / x.pitR[j] - 1f);
                        break;
                    default:
                        if (x.crackA != null)
                            for (int j = 0; j < x.crackA.Length; j++)
                            {
                                float gap = SegmentGap(flat, x.crackA[j], x.crackB[j], out float along);
                                f = Mathf.Min(f, gap / Mathf.Max(1e-7f, x.crackW[j] * (1f - 0.85f * along)) - 1f);
                            }
                        break;
                }
            }
            return f;
        }

        // ---- each final triangle: what it is (removed: -1; the skin about: 0; a petal: 1 + its hole's number times 16 + which petal), its hole, its use
        static int[] tGroup = new int[2048], tCut = new int[2048], tDrawn = new int[2048];
        static byte[] tUse = new byte[2048];
        static int[] eFirst = new int[4096], eSecond = new int[4096];
        static Vector3[] cPos = new Vector3[4096], cNrm = new Vector3[4096];
        static Vector3[] wFace = new Vector3[1024];
        static readonly List<int> hollowEdges = new List<int>();

        static byte Worse(byte a, byte b) => a > b ? a : b;

        /// <summary>
        /// Cut a stretch of skin about its holes (see the class's own words): its triangles made finer, cut along the outlines, sorted
        /// into the skin about, the petals and what is gone, bent, and laid out as corners to be drawn. Its triangles' facings are kept
        /// as they lay now (builtFace), to turn its corners as they turn.
        /// </summary>
        static readonly long[] phase = new long[6];
        static void Lap(int i, ref long t) { long now = System.Diagnostics.Stopwatch.GetTimestamp(); phase[i] += now - t; t = now; }
        /// <summary>(For the readouts) how long the cutting's steps have taken, all told (ms): laid out, finer, cut along, sorted, bent, drawn as.</summary>
        public static string PhaseSay()
        {
            var b = new System.Text.StringBuilder();
            for (int i = 0; i < phase.Length; i++) b.Append(i > 0 ? " " : "").Append((phase[i] * 1000.0 / System.Diagnostics.Stopwatch.Frequency).ToString("F1"));
            return b.ToString();
        }

        /// <summary>(the worker's, or under cutLock) a stretch cut, as a job asks.</summary>
        static void MakePatch(CutJob job)
        {
            long began = System.Diagnostics.Stopwatch.GetTimestamp(), lap = began;
            Patch q = job.made;
            HullPlan plan = job.plan;
            Vector3[] rest = job.rest, restN = job.restN;
            float scale = job.scale;
            float th = plan.thick;
            float fine = FinestCut / scale, coarse = CoarsestCut / scale;
            if (wFace.Length < plan.slot.Length) wFace = new Vector3[plan.slot.Length];
            // ---- its holes
            cutN = 0;
            if (cutNow.Length < job.shots.Length) cutNow = new Cut[job.shots.Length + 8];
            foreach (Shot sh in job.shots) cutNow[cutN++] = Prepare(sh, fine, coarse, th, HollowUpTo / scale);
            wantFine = fine;
            // ---- the plan's triangles, their corners joined where they meet
            wn = 0; wen = 0; wtn = 0;
            weld.Clear(); edgeAt.Clear(); edgeUses.Clear(); firstTris.Clear();
            foreach (int k in q.source)
            {
                int i = 3 * k;
                int v0 = Weld(rest[i]), v1 = Weld(rest[i + 1]), v2 = Weld(rest[i + 2]);
                Vector3 face = Vector3.Cross(rest[i + 1] - rest[i], rest[i + 2] - rest[i]);
                wFace[k] = face.sqrMagnitude > 1e-20f ? face.normalized : Vector3.up;
                if (v0 == v1 || v1 == v2 || v2 == v0) continue;
                Use(v0, v1); Use(v1, v2); Use(v2, v0);
                firstTris.Add(v0); firstTris.Add(v1); firstTris.Add(v2); firstTris.Add(k);
            }
            for (int j = 0; j < firstTris.Count; j += 4)
            {
                int v0 = firstTris[j], v1 = firstTris[j + 1], v2 = firstTris[j + 2];
                AddTri(ref wt, ref wtn, v0, v1, v2, EdgeOf(v0, v1), EdgeOf(v1, v2), EdgeOf(v2, v0), firstTris[j + 3], Vector2.zero, new Vector2(1f, 0f), new Vector2(0f, 1f));
            }
            Lap(0, ref lap);
            // ---- finer about the holes
            Refine(MostPatchTris);
            Lap(1, ref lap);
            if (job.dropped) return;
            // ---- cut along the outlines, then along where the skin about them changes
            bool rings = false, scorches = false, pits = false, cracks = false;
            for (int i = 0; i < cutN; i++)
            {
                Cut x = cutNow[i];
                rings |= x.ringUse != UsePaint; scorches |= x.scorch > 0f; pits |= x.pit != null; cracks |= x.crackA != null;
            }
            for (int line = 0; line < 5; line++)
            {
                if (line == 1 && !rings || line == 2 && !scorches || line == 3 && !pits || line == 4 && !cracks) continue;
                for (int v = 0; v < wn; v++) wf[v] = Field(line, wv[v]);
                CutAlong();
            }
            Lap(2, ref lap);
            if (job.dropped) return;
            // ---- what each triangle is: gone, the skin about, or a petal; and the skin about's ring, scorch, pits and cracks
            if (tGroup.Length < wtn) { int n = wtn * 2; tGroup = new int[n]; tCut = new int[n]; tDrawn = new int[n]; tUse = new byte[n]; }
            int drawnTris = 0;
            for (int t = 0; t < wtn; t++)
            {
                PT T = wt[t];
                Vector3 mid = (wv[T.v0] + wv[T.v1] + wv[T.v2]) * (1f / 3f);
                float fMin = float.MaxValue, thMin = 0f;
                int ci = -1;
                byte use = UsePaint;
                for (int i = 0; i < cutN; i++)
                {
                    Cut x = cutNow[i];
                    float f = x.Inside(mid, out float tha, out float rho, out Vector2 flat);
                    if (f < fMin) { fMin = f; ci = i; thMin = tha; }
                    if (f < 0f) continue;
                    float ring = x.RingAt(tha);
                    if (rho < ring) use = Worse(use, x.ringUse);
                    else if (x.scorch > 0f && rho < ring * (1f + x.scorch)) use = Worse(use, UseScorch);
                    if (x.pit != null)
                        for (int j = 0; j < x.pit.Length; j++)
                            if ((flat - x.pit[j]).sqrMagnitude < x.pitR[j] * x.pitR[j]) use = UseDark;
                    if (x.crackA != null)
                        for (int j = 0; j < x.crackA.Length; j++)
                        {
                            float gap = SegmentGap(flat, x.crackA[j], x.crackB[j], out float along);
                            if (gap < x.crackW[j] * (1f - 0.85f * along)) use = UseDark;
                        }
                }
                int group = 0;
                if (fMin < 0f)
                {
                    Cut x = cutNow[ci];
                    if (x.removed) group = -1;
                    else
                    {
                        float a = thMin - x.sector0;
                        a -= Mathf.Floor(a / (2f * Mathf.PI)) * 2f * Mathf.PI;
                        int s = Mathf.Min(x.sectors - 1, (int)(a / (2f * Mathf.PI / x.sectors)));
                        group = -fMin > x.keep[s] ? -1 : 1 + ci * 16 + s;
                    }
                    use = UsePaint;
                }
                tGroup[t] = group; tCut[t] = ci; tUse[t] = use;
                tDrawn[t] = group >= 0 ? drawnTris++ : -1;
            }
            Lap(3, ref lap);
            if (job.dropped) return;
            // ---- each corner moved: the skin about dished in or bulged out, the petals curled back
            int corners = drawnTris * 3;
            if (cPos.Length < corners) { cPos = new Vector3[corners * 2]; cNrm = new Vector3[corners * 2]; }
            slotAt.Clear(); slotSum.Clear();
            var slots = new int[corners];
            float[] moved = new float[corners];
            for (int t = 0; t < wtn; t++)
            {
                int dt = tDrawn[t];
                if (dt < 0) continue;
                PT T = wt[t];
                int g = tGroup[t];
                for (int j = 0; j < 3; j++)
                {
                    int v = j == 0 ? T.v0 : j == 1 ? T.v1 : T.v2;
                    Vector3 d = Moved(wv[v], g, out float share);
                    cPos[3 * dt + j] = wv[v] + d;
                    moved[3 * dt + j] = share;
                    long key = ((long)v << 20) | (uint)(g & 0xFFFFF);
                    if (!slotAt.TryGetValue(key, out int sl)) { sl = slotSum.Count; slotAt[key] = sl; slotSum.Add(Vector3.zero); }
                    slots[3 * dt + j] = sl;
                }
                // (its facing, the way the plan's triangle faces out, into each of its corners' sums)
                Vector3 p0 = cPos[3 * dt], p1 = cPos[3 * dt + 1], p2 = cPos[3 * dt + 2];
                Vector3 face = Vector3.Cross(p1 - p0, p2 - p0);
                int i3 = 3 * T.k;
                if (Vector3.Dot(wFace[T.k], restN[i3] + restN[i3 + 1] + restN[i3 + 2]) < 0f) face = -face;
                for (int j = 0; j < 3; j++) slotSum[slots[3 * dt + j]] += face;
            }
            Lap(4, ref lap);
            // ---- what it is drawn as: its corners (each of its triangles' three), then the hollows behind the small holes
            hollowEdges.Clear();
            var strips = new List<int>();
            if (eFirst.Length < wen) { eFirst = new int[wen * 2]; eSecond = new int[wen * 2]; }
            for (int e = 0; e < wen; e++) { eFirst[e] = -1; eSecond[e] = -1; }
            for (int t = 0; t < wtn; t++)
            {
                PT T = wt[t];
                for (int j = 0; j < 3; j++)
                {
                    int e = j == 0 ? T.e0 : j == 1 ? T.e1 : T.e2;
                    if (eFirst[e] < 0) eFirst[e] = t; else eSecond[e] = t;
                }
            }
            bool open = false;
            for (int i = 0; i < cutN; i++) if (!cutNow[i].hollow) open = true;
            for (int t = 0; t < wtn; t++)
            {
                int dt = tDrawn[t];
                if (dt < 0) continue;
                PT T = wt[t];
                int g = tGroup[t];
                for (int j = 0; j < 3; j++)
                {
                    int e = j == 0 ? T.e0 : j == 1 ? T.e1 : T.e2;
                    int other = eFirst[e] == t ? eSecond[e] : eFirst[e];
                    if (other < 0) continue;
                    int go = tGroup[other];
                    if (go == g) continue;
                    int a = 3 * dt + j, b = 3 * dt + (j + 1) % 3;
                    bool hollowBeyond = cutNow[tCut[other]].hollow;
                    if (go < 0)
                    {
                        // (what is gone beyond: a torn edge, and behind a small hole its hollow from it down)
                        strips.Add(a); strips.Add(b);
                        if (g == 0 && hollowBeyond) { hollowEdges.Add(a); hollowEdges.Add(b); hollowEdges.Add(tCut[other]); }
                    }
                    else if (g == 0 || go == 0)
                    {
                        // (a petal's root, still on: no edge; behind it the hollow, from the skin about)
                        if (g == 0 && hollowBeyond) { hollowEdges.Add(a); hollowEdges.Add(b); hollowEdges.Add(tCut[other]); }
                    }
                    else { strips.Add(a); strips.Add(b); }
                }
            }
            int hollows = hollowEdges.Count / 3;
            int total = corners + hollows * 9;
            q.k = new int[total]; q.b = new Vector2[total]; q.h = new Vector3[total]; q.f = new Vector3[total];
            q.uv = new Vector2[total]; q.uvIn = new Vector2[total]; q.tg = new Vector4[total];
            q.tris = drawnTris + hollows * 3;
            q.use = new byte[q.tris]; q.both = new bool[q.tris];
            Vector2[] puv = plan.uv;
            Vector4[] pt = plan.t;
            for (int t = 0; t < wtn; t++)
            {
                int dt = tDrawn[t];
                if (dt < 0) continue;
                PT T = wt[t];
                int g = tGroup[t], i3 = 3 * T.k;
                byte use = tUse[t];
                q.use[dt] = use;
                q.both[dt] = g > 0;
                for (int j = 0; j < 3; j++)
                {
                    int c = 3 * dt + j;
                    Vector2 bb = j == 0 ? T.b0 : j == 1 ? T.b1 : T.b2;
                    float s = bb.x, u = bb.y, r = 1f - s - u;
                    Vector3 rp = rest[i3] * r + rest[i3 + 1] * s + rest[i3 + 2] * u;
                    Vector3 smooth = restN[i3] * r + restN[i3 + 1] * s + restN[i3 + 2] * u;
                    smooth = smooth.sqrMagnitude > 1e-12f ? smooth.normalized : wFace[T.k];
                    Vector3 bent = slotSum[slots[c]];
                    bent = bent.sqrMagnitude > 1e-24f ? bent.normalized : smooth;
                    float k2 = g > 0 ? 1f : Mathf.Clamp01(moved[c]);
                    Vector3 nn = Vector3.Lerp(smooth, bent, k2);
                    nn = nn.sqrMagnitude > 1e-12f ? nn.normalized : smooth;
                    cNrm[c] = nn;
                    q.k[c] = T.k; q.b[c] = bb;
                    q.h[c] = cPos[c] - rp;
                    q.f[c] = nn;
                    Vector3 w = wv[j == 0 ? T.v0 : j == 1 ? T.v1 : T.v2];
                    if (use == UseBare) q.uv[c] = new Vector2(0.5f + 2f * (w.x + w.z), 0.87f + 0.06f * Mathf.Repeat(2f * w.y, 1f));
                    else if (use == UseDark) q.uv[c] = new Vector2(0.5f, 0.6f);
                    else q.uv[c] = puv[i3] * r + puv[i3 + 1] * s + puv[i3 + 2] * u;
                    q.uvIn[c] = new Vector2((w.x + w.z) * 0.9f, Mathf.Repeat(w.y * 0.63f, 0.7f));
                    Vector4 t0 = pt[i3], t1 = pt[i3 + 1], t2 = pt[i3 + 2];
                    var tv = new Vector3(t0.x * r + t1.x * s + t2.x * u, t0.y * r + t1.y * s + t2.y * u, t0.z * r + t1.z * s + t2.z * u);
                    tv = tv.sqrMagnitude > 1e-12f ? tv.normalized : Vector3.right;
                    q.tg[c] = use == UseBare || use == UseDark ? new Vector4(1f, 0f, 0f, 1f) : new Vector4(tv.x, tv.y, tv.z, t0.w);
                }
            }
            // ---- the hollows: from each edge of the skin about a small hole, as deep as it is wide, to a floor
            int at = corners, tri = drawnTris;
            for (int m = 0; m < hollows; m++)
            {
                int a = hollowEdges[3 * m], b = hollowEdges[3 * m + 1];
                Cut x = cutNow[hollowEdges[3 * m + 2]];
                float depth = Mathf.Max(5f * th, 0.9f * x.R);
                Vector3 ta = cPos[a] - cNrm[a] * th, tbp = cPos[b] - cNrm[b] * th;
                Vector3 la = x.c - ta, lb = x.c - tbp;
                la -= x.n * Vector3.Dot(la, x.n); lb -= x.n * Vector3.Dot(lb, x.n);
                Vector3 ba = ta - x.n * depth + la * 0.25f, bbp = tbp - x.n * depth + lb * 0.25f;
                Vector3 floor = x.c + x.dishWay * x.dish - x.n * (th + depth);
                Vector3 toAxis = (la + lb).sqrMagnitude > 1e-14f ? (la + lb).normalized : x.n;
                tri = HollowTri(q, rest, tri, ref at, a, ta, tbp, bbp, toAxis);
                tri = HollowTri(q, rest, tri, ref at, a, ta, bbp, ba, toAxis);
                tri = HollowTri(q, rest, tri, ref at, a, ba, bbp, floor, x.n);
            }
            q.corners = at;
            q.tris = tri;
            q.skinTris = drawnTris;
            q.strips = strips.ToArray();
            q.stripCount = strips.Count / 2;
            q.open = open;
            q.built = true;
            job.faces = new Vector3[q.source.Count];
            for (int i = 0; i < q.source.Count; i++) job.faces[i] = wFace[q.source[i]];
            Lap(5, ref lap);
            long took = System.Diagnostics.Stopwatch.GetTimestamp() - began;
            q.ms = (float)(took * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
            PatchTicks += took;
            PatchesCut++;
        }

        /// <summary>A triangle of a hollow, facing so (its corners, each a place in the triangle of the plan its first corner a is of).</summary>
        static int HollowTri(Patch q, Vector3[] rest, int tri, ref int at, int a, Vector3 p0, Vector3 p1, Vector3 p2, Vector3 facing)
        {
            if (Vector3.Dot(Vector3.Cross(p1 - p0, p2 - p0), facing) < 0f) { Vector3 x = p1; p1 = p2; p2 = x; }
            int k = q.k[a];
            Vector2 bb = q.b[a];
            int i3 = 3 * k;
            float s = bb.x, u = bb.y, r = 1f - s - u;
            Vector3 basePos = rest[i3] * r + rest[i3 + 1] * s + rest[i3 + 2] * u;
            for (int j = 0; j < 3; j++)
            {
                Vector3 p = j == 0 ? p0 : j == 1 ? p1 : p2;
                int c = at + j;
                q.k[c] = k; q.b[c] = bb; q.h[c] = p - basePos; q.f[c] = facing;
                q.uv[c] = new Vector2(0.5f, 0.6f); q.uvIn[c] = q.uv[c]; q.tg[c] = new Vector4(1f, 0f, 0f, 1f);
            }
            q.use[tri] = UseDark;
            q.both[tri] = false;
            at += 3;
            return tri + 1;
        }

        static int Weld(Vector3 p)
        {
            long key = PlaceKey(p);
            if (weld.TryGetValue(key, out int v)) return v;
            v = NewVert(p);
            weld[key] = v;
            return v;
        }

        static void Use(int a, int b)
        {
            long key = PairKey(a, b);
            edgeUses.TryGetValue(key, out int n);
            edgeUses[key] = n + 1;
        }

        // (an edge of the plan's triangles: never cut where only one of the patch's triangles has it, the skin about having the other)
        static int EdgeOf(int a, int b)
        {
            long key = PairKey(a, b);
            if (edgeAt.TryGetValue(key, out int e)) return e;
            edgeUses.TryGetValue(key, out int n);
            e = NewEdge(a, b, n != 2);
            edgeAt[key] = e;
            return e;
        }

        /// <summary>How far a corner of a stretch is moved, as one of the skin about (group 0) or of a petal (its group): and how far
        /// as a share of its hole's size, to bend its facing by.</summary>
        static Vector3 Moved(Vector3 p, int group, out float share)
        {
            Vector3 d = Vector3.zero;
            share = 0f;
            int mine = group > 0 ? (group - 1) / 16 : -1, sector = group > 0 ? (group - 1) % 16 : 0;
            for (int i = 0; i < cutN; i++)
            {
                Cut x = cutNow[i];
                if (i == mine)
                {
                    d += x.dishWay * x.dish + Curl(x, p, sector);
                    share = 1f;
                    continue;
                }
                if (x.dish <= 0f) continue;
                Vector3 q = p - x.c;
                float far = x.dishTo * x.R * 1.05f;
                if (q.sqrMagnitude > far * far) continue;
                x.Inside(p, out float _, out float rho, out Vector2 _);
                if (rho < 1f) rho = 1f;
                if (rho >= x.dishTo) continue;
                float f = 1f - (rho - 1f) / (x.dishTo - 1f);
                float by = x.dish * f * f;
                d += x.dishWay * by;
                share = Mathf.Max(share, by / Mathf.Max(1e-6f, 0.1f * x.mean) * (1f - 0.5f * (rho - 1f) / (x.dishTo - 1f)));
            }
            return d;
        }

        /// <summary>A petal's place curled back: each line of it from its root on the outline in to the middle bent into an arc, as much
        /// bent at the middle as the petal is (its tip turned so far), out the way the round went.</summary>
        static Vector3 Curl(Cut x, Vector3 p, int sector)
        {
            Vector3 q = p - x.c;
            float X = Vector3.Dot(q, x.u), Y = Vector3.Dot(q, x.w);
            float r = Mathf.Sqrt(X * X + Y * Y);
            float th = Mathf.Atan2(Y, X);
            float R = Mathf.Max(1e-6f, x.OutlineAt(th));
            float l = Mathf.Max(0f, R - r);
            Vector3 e;
            if (r > 1e-7f) e = -(x.u * X + x.w * Y) / r;
            else { float a = x.sector0 + (sector + 0.5f) * 2f * Mathf.PI / x.sectors; e = -(x.u * Mathf.Cos(a) + x.w * Mathf.Sin(a)); }
            float kap = x.bend[Mathf.Clamp(sector, 0, x.sectors - 1)] / R;
            float ang = kap * l;
            if (ang < 1e-3f) return x.bendWay * (0.5f * kap * l * l);
            return e * (Mathf.Sin(ang) / kap - l) + x.bendWay * ((1f - Mathf.Cos(ang)) / kap);
        }

        // ================================================================== drawing the cut stretches (see Rebuild)

        // ---- the worker: one for every hull, cutting the stretches asked for one at a time, in turn (the work arrays above are its
        // own: the game's thread never cuts, but under cutLock, as the tests outside the game do)
        static readonly Queue<CutJob> cutQueue = new Queue<CutJob>();
        static readonly object cutLock = new object();
        static System.Threading.Thread cutter;

        static void Ask(CutJob j)
        {
            lock (cutQueue)
            {
                cutQueue.Enqueue(j);
                if (cutter == null)
                {
                    cutter = new System.Threading.Thread(CutAll) { IsBackground = true, Name = "Fragmentation: holes", Priority = System.Threading.ThreadPriority.BelowNormal };
                    cutter.Start();
                }
                System.Threading.Monitor.Pulse(cutQueue);
            }
        }

        static void CutAll()
        {
            for (;;)
            {
                CutJob j;
                lock (cutQueue)
                {
                    while (cutQueue.Count == 0) System.Threading.Monitor.Wait(cutQueue);
                    j = cutQueue.Dequeue();
                }
                if (j.dropped) { j.done = true; continue; }
                try { lock (cutLock) MakePatch(j); }
                catch (Exception ex) { j.error = ex; }
                j.done = true;
            }
        }

        /// <summary>(on the game's thread) the stretches wanted and not cut yet asked of the worker, at once.</summary>
        void AskCuts()
        {
            patchesDue = false;
            // (cuts asked for stretches since joined into bigger ones, or mended, let go: the worker passes over them, or leaves them
            // between its steps)
            foreach (CutJob old in jobs) if (!old.done && !patches.Contains(old.of)) old.dropped = true;
            if (part == null || plan == null || rest == null) return;
            float scale = Mathf.Max(1e-3f, Mathf.Abs(part.transform.lossyScale.x));
            foreach (Patch q in patches)
            {
                if (q.built || q.job != null) continue;
                q.job = NewJob(q, scale);
                jobs.Add(q.job);
                Ask(q.job);
            }
        }

        CutJob NewJob(Patch q, float scale)
        {
            var j = new CutJob { of = q, plan = plan, rest = rest, restN = restN, scale = scale, shots = new Shot[q.shots.Count], made = new Patch() };
            for (int i = 0; i < q.shots.Count; i++) j.shots[i] = shots[q.shots[i]];
            j.made.shots.AddRange(q.shots);
            j.made.source.AddRange(q.source);
            return j;
        }

        /// <summary>(on the game's thread) whether the worker has cut any of this hull's stretches since they were last taken in.</summary>
        bool CutsReady()
        {
            foreach (CutJob j in jobs) if (j.done) return true;
            return false;
        }

        /// <summary>(on the game's thread, at a drawing) the stretches the worker has cut taken in to be drawn: each in place of
        /// those it was cut to follow. Whether what is drawn changed.</summary>
        bool TakeCuts()
        {
            bool changed = false;
            for (int i = jobs.Count - 1; i >= 0; i--)
            {
                CutJob j = jobs[i];
                if (!j.done) continue;
                jobs.RemoveAt(i);
                Patch q = j.of;
                // (joined into another stretch since, or its holes mended: that one is cut instead)
                if (q.job != j || !patches.Contains(q)) continue;
                q.job = null;
                if (j.error != null)
                {
                    // (a stretch that could not be cut: those it was to follow kept as they were, without its new hole)
                    if (PatchFaults++ < 3) Frag.Log("a stretch of " + (part.partInfo != null ? part.partInfo.title : part.name) + "'s skin could not be cut for its holes: " + j.error);
                    Drop(q);
                    continue;
                }
                // (the part's meshes moved since it was asked for: cut again from where they are now)
                if (j.rest != rest) { patchesDue = true; continue; }
                Adopt(q, j);
                changed = true;
            }
            return changed;
        }

        void Adopt(Patch q, CutJob j)
        {
            Patch r = j.made;
            q.k = r.k; q.b = r.b; q.h = r.h; q.f = r.f; q.uv = r.uv; q.uvIn = r.uvIn; q.tg = r.tg; q.use = r.use; q.both = r.both;
            q.strips = r.strips; q.stripCount = r.stripCount; q.corners = r.corners; q.tris = r.tris; q.skinTris = r.skinTris;
            q.open = r.open; q.ms = r.ms;
            q.built = true;
            for (int i = 0; i < q.source.Count; i++) builtFace[q.source[i]] = j.faces[i];
            if (drawnOf == null || drawnOf.Length != patchOf.Length) drawnOf = new Patch[patchOf.Length];
            // (those drawn till now where it lies let go: it holds each of them whole, having been joined from them)
            foreach (int k in q.source)
            {
                Patch old = drawnOf[k];
                if (old == null || old == q) continue;
                foreach (int k2 in old.source) if (drawnOf[k2] == old) drawnOf[k2] = null;
                drawnPatches.Remove(old);
            }
            foreach (int k in q.source) drawnOf[k] = q;
            if (!drawnPatches.Contains(q)) drawnPatches.Add(q);
            patchLastMs = q.ms;
            patchMs += q.ms;
        }

        /// <summary>A stretch that could not be cut let go: those drawn where it lies wanted again in its place (as they were before
        /// its new hole was joined to them).</summary>
        void Drop(Patch q)
        {
            patches.Remove(q);
            foreach (int k in q.source) if (patchOf[k] == q) patchOf[k] = null;
            if (drawnOf == null) return;
            foreach (int k in q.source)
            {
                Patch old = drawnOf[k];
                if (old == null || patches.Contains(old)) continue;
                patches.Add(old);
                foreach (int k2 in old.source) patchOf[k2] = old;
            }
        }

        /// <summary>Where each drawn stretch's corners go among all of theirs.</summary>
        void LayOutPatches()
        {
            int at = 0, strips = 0, tris = 0;
            holesOpen = false;
            foreach (Patch q in drawnPatches)
            {
                q.at = at; at += q.corners; strips += q.stripCount; tris += q.tris;
                if (q.open) holesOpen = true;
            }
            patchCorners = at; patchStrips = strips; patchTris = tris;
            topology = true;
        }

        /// <summary>(Tests outside the game) a stretch cut now, on this thread, and drawn.</summary>
        void CutNow(Patch q, float scale)
        {
            CutJob j = NewJob(q, scale);
            lock (cutLock) MakePatch(j);
            q.job = null;
            Adopt(q, j);
            LayOutPatches();
        }

        /// <summary>The cut stretches' corners where they are now, into the shared buffers: outside from 2V, the same a wall's thickness
        /// inside after them, then their torn edges.</summary>
        void WritePatches(int V, float th)
        {
            foreach (Patch q in drawnPatches)
            {
                if (!q.built) continue;
                foreach (int k in q.source)
                {
                    int i = 3 * k;
                    Vector3 cur = Vector3.Cross(pos[i + 1] - pos[i], pos[i + 2] - pos[i]);
                    float m = cur.sqrMagnitude;
                    if (m < 1e-20f) { turnNow[k] = Quaternion.identity; continue; }
                    cur /= Mathf.Sqrt(m);
                    turnNow[k] = (cur - builtFace[k]).sqrMagnitude < 1e-10f ? Quaternion.identity : Quaternion.FromToRotation(builtFace[k], cur);
                }
            }
            int o = 2 * V, P = patchCorners;
            foreach (Patch q in drawnPatches)
            {
                if (!q.built) continue;
                int[] ks = q.k;
                Vector2[] bs = q.b;
                Vector3[] hs = q.h, fs = q.f;
                for (int j = 0; j < q.corners; j++)
                {
                    int i = 3 * ks[j];
                    float s = bs[j].x, t = bs[j].y, r = 1f - s - t;
                    Vector3 a = pos[i], b = pos[i + 1], c = pos[i + 2];
                    Quaternion turn = turnNow[ks[j]];
                    Vector3 p = new Vector3(a.x * r + b.x * s + c.x * t, a.y * r + b.y * s + c.y * t, a.z * r + b.z * s + c.z * t) + turn * hs[j];
                    Vector3 n = turn * fs[j];
                    int to = o + q.at + j;
                    vb[to] = p; nb[to] = n;
                    vb[to + P] = new Vector3(p.x - n.x * th, p.y - n.y * th, p.z - n.z * th); nb[to + P] = new Vector3(-n.x, -n.y, -n.z);
                }
            }
            int sAt = o + 2 * P;
            foreach (Patch q in drawnPatches)
            {
                if (!q.built) continue;
                for (int m = 0; m < q.stripCount; m++, sAt += 4)
                {
                    int a = o + q.at + q.strips[2 * m], b = o + q.at + q.strips[2 * m + 1];
                    Vector3 pa = vb[a], pb = vb[b], na = nb[a], nbb = nb[b];
                    vb[sAt] = pa; vb[sAt + 1] = pb; vb[sAt + 2] = pb - nbb * th; vb[sAt + 3] = pa - na * th;
                    Vector3 side = Vector3.Cross(pb - pa, na + nbb);
                    side = side.sqrMagnitude > 1e-12f ? side.normalized : Vector3.up;
                    nb[sAt] = side; nb[sAt + 1] = side; nb[sAt + 2] = side; nb[sAt + 3] = side;
                }
            }
        }

        /// <summary>The cut stretches' triangles into the lists they are drawn with (see Rebuild for the lists).</summary>
        void ListPatches(int V, int slots, bool open)
        {
            int o = 2 * V, P = patchCorners, count = lists.Length;
            List<int> inner = lists[count - 1], dark = lists[count - 2];
            foreach (Patch q in drawnPatches)
            {
                if (!q.built) continue;
                for (int t = 0; t < q.tris; t++)
                {
                    int j = 3 * t, k = q.k[j], ci = plan.cellOf[k];
                    if (gone[ci]) continue;
                    byte use = q.use[t];
                    int slot = plan.slot[k];
                    List<int> to = use == UseDark ? dark : use == UseBare ? inner : use == UseSoot || burnt[ci] ? lists[slots + slot] : use == UseScorch ? lists[2 * slots + slot] : lists[slot];
                    int a = o + q.at + j;
                    to.Add(a); to.Add(a + 1); to.Add(a + 2);
                    // (a hollow's walls from behind too: looked into slantwise, its near side is seen from behind)
                    if (t >= q.skinTris) { dark.Add(a); dark.Add(a + 2); dark.Add(a + 1); continue; }
                    if (q.both[t] || (open && use != UseDark)) { inner.Add(a + P); inner.Add(a + P + 2); inner.Add(a + P + 1); }
                }
            }
            int s = o + 2 * P;
            foreach (Patch q in drawnPatches)
            {
                if (!q.built) continue;
                for (int m = 0; m < q.stripCount; m++, s += 4)
                {
                    if (gone[plan.cellOf[q.k[q.strips[2 * m]]]]) continue;
                    inner.Add(s); inner.Add(s + 1); inner.Add(s + 2); inner.Add(s); inner.Add(s + 2); inner.Add(s + 3);
                    inner.Add(s); inner.Add(s + 2); inner.Add(s + 1); inner.Add(s); inner.Add(s + 3); inner.Add(s + 2);
                }
            }
        }

        /// <summary>The cut stretches' texture places and tangents into the shared buffers (when the mesh is laid out afresh).</summary>
        void PatchUV(int V)
        {
            int o = 2 * V, P = patchCorners;
            foreach (Patch q in drawnPatches)
            {
                if (!q.built) continue;
                Array.Copy(q.uv, 0, ub, o + q.at, q.corners);
                Array.Copy(q.tg, 0, tb, o + q.at, q.corners);
                Array.Copy(q.uvIn, 0, ub, o + P + q.at, q.corners);
                for (int j = 0; j < q.corners; j++) tb[o + P + q.at + j] = new Vector4(1f, 0f, 0f, -1f);
            }
            int s = o + 2 * P;
            for (int m = 0; m < patchStrips; m++, s += 4)
            {
                ub[s] = new Vector2(0.1f, 0.85f); ub[s + 1] = new Vector2(0.9f, 0.85f); ub[s + 2] = new Vector2(0.9f, 0.95f); ub[s + 3] = new Vector2(0.1f, 0.95f);
                for (int c = 0; c < 4; c++) tb[s + c] = new Vector4(1f, 0f, 0f, 1f);
            }
        }

        /// <summary>What a small hole's hollow is drawn with: dark, and dull (no shine on the inside of a part seen through a hole).</summary>
        static Material Hollow()
        {
            if (hollow != null) return hollow;
            Shader s = Shader.Find("KSP/Diffuse") ?? Shader.Find("Diffuse");
            hollow = new Material(s) { name = "Fragmentation hollow", color = new Color(0.03f, 0.03f, 0.03f) };
            return hollow;
        }

        // ================================================================== kept in the save

        void SaveHoles(ConfigNode n)
        {
            foreach (Shot s in shots)
                n.AddValue("hole", V(s.at) + " " + V(s.n) + " " + V(s.d) + " " + F(s.ra) + " " + F(s.rb) + " " + F(s.bulge) + " " + (int)s.style + " " + s.seed);
        }

        void RestoreHoles(ConfigNode n)
        {
            shots.Clear(); patches.Clear(); patchOf = null; drawnPatches.Clear(); drawnOf = null; patchCorners = patchStrips = patchTris = 0;
            foreach (string line in n.GetValues("hole"))
            {
                string[] w = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (w.Length < 14) continue;
                float[] v = Floats(string.Join(" ", w, 0, 13));
                int.TryParse(w[13], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int seed);
                var s = new Shot
                {
                    at = new Vector3(v[0], v[1], v[2]), n = new Vector3(v[3], v[4], v[5]), d = new Vector3(v[6], v[7], v[8]),
                    ra = v[9], rb = v[10], bulge = v[11], style = (HoleKind)Mathf.Clamp((int)v[12], 0, 4), seed = seed
                };
                if (s.n.sqrMagnitude < 1e-8f || s.d.sqrMagnitude < 1e-8f) continue;
                s.n.Normalize(); s.d.Normalize();
                Take(s);
            }
        }

        /// <summary>For the development build's readouts: the holes cut into this skin.</summary>
        public string HoleSay() =>
            shots.Count + " holes cut into its skin in " + drawnPatches.Count + " stretches (" + jobs.Count + " being cut), " + patchTris + " triangles, " + patchCorners + " corners, "
            + patchStrips + " torn edges; cut in " + patchMs.ToString("F1") + " ms (the last " + patchLastMs.ToString("F1") + " ms)";
    }
}
