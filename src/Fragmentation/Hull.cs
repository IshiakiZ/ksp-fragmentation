using System;
using System.Collections.Generic;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Fragmentation
{
    /// <summary>Why a panel came off: it decides what it becomes (see Crashes.Spawn).</summary>
    public enum Torn { Ground, Crushed, Blown, Broken, Cut }

    /// <summary>
    /// One part's own skin, torn where it is hurt: the part itself stays where it is, joined to the parts beside it, and
    /// is drawn by this in its place, panel by panel (see HullPlan), with what has happened to it:
    ///
    /// * **crushed** where it hit: the end that hit is pushed in, the skin within so far of it folded up as a thin tube
    ///   folds when it is driven end on (rings of folds, bulging out), the panels flattened right down torn off;
    /// * **ground away** where it is dragged along the ground: everything below a plane that moves up into the part as
    ///   the drag does its work is torn off, and the skin just above it is flattened, so that a tank sliding on its side
    ///   loses its underside first and keeps its top;
    /// * **dented** where a blow did not break it;
    /// * **blown open** where what was in it went up: the panels near the burst torn off, those round the hole bent back
    ///   like petals and blackened;
    /// * and wherever a panel is gone the inside of the skin shows, and its torn edges, as thick as the wall.
    ///
    /// What is torn off becomes pieces (see Crashes.Spawn). The part's collider becomes a box round what is left of its
    /// skin as soon as any of it is gone (so that a tank that has lost its underside sits lower, and a torn one no longer
    /// rolls), and its mass goes down with its skin.
    /// </summary>
    public sealed partial class Hull : MonoBehaviour
    {
        struct Crush { public Vector3 at, way; public float depth, zone; }
        struct Dent { public Vector3 at, way; public float depth, radius; }
        struct Peel { public Vector3 hinge, axis; public float angle; }

        public Part part;
        public HullPlan plan;
        public bool shown, boxed;
        public float leftArea;
        bool[] gone, burnt;
        readonly List<Crush> crushes = new List<Crush>();
        readonly List<Dent> dents = new List<Dent>();
        readonly Dictionary<int, Peel> peels = new Dictionary<int, Peel>();
        /// <summary>Panels torn off since this was last emptied, and why (see Crashes.Spawn).</summary>
        public readonly List<KeyValuePair<int, Torn>> removed = new List<KeyValuePair<int, Torn>>();
        Material[] slotMats;
        Color[] slotColours;
        GameObject drawnObject, boxObject;
        MeshRenderer drawn;
        Mesh mesh;
        Collider box;                        // what stands in for the part's own colliders once it is torn: the hull round what is left of its skin
        MeshCollider hullShape;
        Mesh shapeMesh;
        float shapeAt = -10f;
        float[] fold;                        // each corner's fold, worked out the first time it is wanted (the noise is dear, and the same every time)
        readonly List<Collider> hidden = new List<Collider>();
        readonly List<Renderer> hiddenRenderers = new List<Renderer>();
        float prefabMass = -1f;
        bool mended;                         // (since 0.9.0) mended whole: going, and nothing more to draw or keep (see Mend)
        float offerDue;                      // (since 0.9.0) when the button for mending it on EVA is next brought up to date (see Mending)
        bool dirty;                          // something to draw afresh: the shape of some panels (see reshape), or which panels there are (topology)
        bool topology = true;
        bool[] reshape;                      // the panels whose corners are to be worked out again
        float shapeDue;
        Vector3 biteWay;
        float bite;
        // ---- the game's guard against a part going through the ground, told how far this part's middle lies outside its hull (see Guard)
        float guardDue;
        /// <summary>The least move a step the game's guard was told for this part, squared (0: left as the game has it, 0.1 m).</summary>
        public float GuardSq { get; private set; }

        // ---- the skin as last drawn, in the part's axes (each corner of each triangle)
        Vector3[] pos, nrm;
        Vector3[] rest, restN;               // (0.9.0) its skin unbroken, in the part's axes as its meshes sit (the plan's, or Repose's)
        Matrix4x4[] posedAs;                 // (0.9.0) how its meshes sat in the part when rest was laid out
        // ---- what the mesh is made from: each corner outside, the same inside, then the torn edges. Shared by every part's skin (each
        // redrawing fills them afresh from its own corners): a megabyte or more each, they were made for every torn part, and so much made
        // at once in a crash brought the garbage collector's long pauses on sooner
        static Vector3[] vb, nb;
        static Vector2[] ub;
        static Vector4[] tb;
        int vertexCount;
        List<int>[] lists;
        static Material inside;
        static readonly int ColorId = Shader.PropertyToID("_Color");
        MaterialPropertyBlock block;

        // (Since 0.9.0) The glow the game gives the part's own renderers (a cabin's windows lit or dark: ModuleColorChanger, through the
        // part's property block) carried over to the panels drawn from them. The drawing's materials are the part's own, whose glow left
        // to itself is the material's (lit): until 0.9.0 a torn cabin's windows shone whatever its lights were doing.
        ModuleColorChanger[] slotGlow;        // (the changer that lights each slot's renderer, or null; null for none at all)
        Color[] glowSet;                      // (what each slot's glow was last given)
        int[] subSlot;                        // (each submesh of the drawing: its slot, -1 for the inside; and whether it is blackened)
        bool[] subBurnt;
        static System.Reflection.FieldInfo changerColour, changerRenderers;

        public float Left => plan != null && plan.area > 0f ? leftArea / plan.area : 1f;

        /// <summary>
        /// The part's own mass as it was built, before this mod lowered it for the skin torn away (see where the mass is set after each
        /// redrawing). Its strength is reckoned by this, not by what is left: what is left of a part is a share of its strength, kept
        /// as the share it has been crushed (Hits.crushed), and reckoning that share of a strength already lowered for the same loss
        /// counted the loss twice, so that a part being ground along weakened faster with every redrawing.
        /// </summary>
        public float FullMass => prefabMass >= 0f ? prefabMass : part != null ? part.prefabMass : 0f;

        /// <summary>For the development build's readouts: how deep it has been ground away from below, and crushed in, at most (metres).</summary>
        public string Damage()
        {
            float ground = 0f, crushed = 0f;
            foreach (Crush c in crushes) { if (c.zone <= 0.05f) ground = Mathf.Max(ground, c.depth); else crushed = Mathf.Max(crushed, c.depth); }
            return "ground away " + ground.ToString("F2") + " m, crushed " + crushed.ToString("F2") + " m, dents " + dents.Count + ", bite " + bite.ToString("F2");
        }
        public bool Gone(int cell) => gone[cell];

        /// <summary>(Since 0.9.0) Whether anything has happened to this skin that mending would undo (see Mending): a panel gone or
        /// blackened, a crush, a dent, a flap bent back, a bite into the ground.</summary>
        public bool Hurt
        {
            get
            {
                if (mended || gone == null) return false;
                if (crushes.Count > 0 || dents.Count > 0 || peels.Count > 0 || bite > 0.001f || shots.Count > 0) return true;
                for (int ci = 0; ci < gone.Length; ci++) if (gone[ci] || burnt[ci]) return true;
                return false;
            }
        }

        /// <summary>(Since 0.9.0) Whether any of its panels are gone.</summary>
        public bool PanelsGone
        {
            get
            {
                if (gone == null) return false;
                for (int ci = 0; ci < gone.Length; ci++) if (gone[ci]) return true;
                return false;
            }
        }

        /// <summary>(Since 0.9.0) How far it is pushed in at worst, against its size that way, 0 to 1: the deepest crush (not the ground's
        /// grinding, which takes skin off: see Left), the deepest dent.</summary>
        public float Bent
        {
            get
            {
                if (plan == null) return 0f;
                float b = 0f;
                foreach (Crush c in crushes) if (c.zone > 0.05f) b = Mathf.Max(b, c.depth / Mathf.Max(0.05f, Extent(c.way)));
                foreach (Dent d in dents) b = Mathf.Max(b, d.depth / Mathf.Max(0.05f, plan.size));
                return Mathf.Clamp01(b);
            }
        }
        public int Cells => plan.cells.Length;

        /// <summary>The hull of a part, made now if its plan is ready and it has none. Null where the part cannot be torn (nothing could be read of it, or its plan is not ready yet).</summary>
        public static Hull Of(Part p, bool make = true, HullPlan kept = null)
        {
            if (p == null) return null;
            Hull h = p.GetComponent<Hull>();
            if (h != null || !make) return h;
            HullPlan plan = HullPlan.For(p);
            List<MeshFilter> filters = HullPlan.Drawn(p);
            // ((0.9.0) the plan it was armed with, if its own kind's is not cut (yet, or again) and its meshes are the same)
            if ((plan == null || !plan.ready) && kept != null && kept.Fits(filters)) plan = kept;
            if (plan == null || !plan.ready) return null;
            if (filters.Count != plan.filters) return null;           // (it has changed since: a variant switched, a shroud cast off)
            h = p.gameObject.AddComponent<Hull>();
            if (!h.Begin(p, plan, filters)) { Destroy(h); return null; }
            return h;
        }

        bool Begin(Part p, HullPlan pl, List<MeshFilter> filters)
        {
            part = p; plan = pl;
            gone = new bool[plan.cells.Length];
            burnt = new bool[plan.cells.Length];
            leftArea = plan.area;
            slotMats = new Material[plan.slotFilter.Length];
            slotColours = new Color[slotMats.Length];
            for (int s = 0; s < slotMats.Length; s++)
            {
                int f = plan.slotFilter[s];
                if (f >= filters.Count) return false;
                Material[] mats = filters[f].GetComponent<MeshRenderer>().sharedMaterials;
                Material m = mats[Mathf.Min(plan.slotSub[s], mats.Length - 1)];
                slotMats[s] = m;
                slotColours[s] = m != null && m.HasProperty(ColorId) ? m.GetColor(ColorId) : Color.white;
                Paints.Ask(m);              // (its paint read for its shreds, if it was not when the craft was first flown: see Paints)
            }
            FindGlows(filters);
            foreach (MeshFilter f in filters) { MeshRenderer r = f.GetComponent<MeshRenderer>(); if (r != null) hiddenRenderers.Add(r); }
            Repose(filters);
            pos = new Vector3[plan.p.Length];
            nrm = new Vector3[plan.p.Length];
            Array.Copy(rest, pos, pos.Length);
            Array.Copy(restN, nrm, nrm.Length);
            reshape = new bool[plan.cells.Length];
            for (int ci = 0; ci < reshape.Length; ci++) reshape[ci] = true;
            return true;
        }

        /// <summary>
        /// (0.9.0) Its unbroken skin laid out as its meshes sit in the part now. A part's panels are cut once for its kind, whatever the
        /// pose of the meshes that move in it (a control surface deflected, a strut's piston, a nozzle on its gimbal); a mesh that has
        /// moved since is moved here, its triangles with it. True if anything was laid out again. The panels' middles and bounds stay
        /// the plan's, a few centimetres out for a moved mesh, for where blows fall.
        /// </summary>
        bool Repose(List<MeshFilter> filters)
        {
            Matrix4x4[] cut = plan.poses;
            if (cut == null || filters == null || filters.Count != cut.Length)
            {
                if (rest == null) { rest = plan.p; restN = plan.n; }
                return false;
            }
            Matrix4x4 toPart = part.transform.worldToLocalMatrix;
            var now = new Matrix4x4[filters.Count];
            bool changed = posedAs == null, any = false;
            bool[] moved = new bool[filters.Count];
            for (int f = 0; f < filters.Count; f++)
            {
                now[f] = filters[f] != null ? toPart * filters[f].transform.localToWorldMatrix : cut[f];
                if (posedAs != null && !Near(now[f], posedAs[f])) changed = true;
                if (!Near(now[f], cut[f])) { moved[f] = true; any = true; }
            }
            if (!changed && rest != null) return false;
            posedAs = now;
            if (!any) { rest = plan.p; restN = plan.n; return true; }
            var d = new Matrix4x4[filters.Count];
            for (int f = 0; f < filters.Count; f++) if (moved[f]) d[f] = now[f] * cut[f].inverse;
            rest = new Vector3[plan.p.Length];
            restN = new Vector3[plan.n.Length];
            int T = plan.slot.Length;
            for (int k = 0; k < T; k++)
            {
                int f = plan.slotFilter[plan.slot[k]];
                bool m = f >= 0 && f < moved.Length && moved[f];
                for (int c = 0; c < 3; c++)
                {
                    int i = k * 3 + c;
                    if (!m) { rest[i] = plan.p[i]; restN[i] = plan.n[i]; continue; }
                    rest[i] = d[f].MultiplyPoint3x4(plan.p[i]);
                    Vector3 nn = d[f].MultiplyVector(plan.n[i]);
                    restN[i] = nn.sqrMagnitude > 1e-12f ? nn.normalized : plan.n[i];
                }
            }
            return true;
        }

        /// <summary>Two poses of a mesh in its part the same, to two millimetres and a tenth of a degree.</summary>
        static bool Near(Matrix4x4 a, Matrix4x4 b)
        {
            for (int e = 0; e < 16; e++) if (Mathf.Abs(a[e] - b[e]) > 0.002f) return false;
            return true;
        }

        /// <summary>(Since 0.9.0) Which of the part's colour changers lights each slot's renderer (see slotGlow).</summary>
        void FindGlows(List<MeshFilter> filters)
        {
            slotGlow = null;
            List<ModuleColorChanger> changers = part.FindModulesImplementing<ModuleColorChanger>();
            if (changers == null || changers.Count == 0) return;
            if (changerColour == null || changerRenderers == null)
            {
                const System.Reflection.BindingFlags inner = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                changerColour = typeof(ModuleColorChanger).GetField("color", inner);
                changerRenderers = typeof(ModuleColorChanger).GetField("renderers", inner);
                if (changerColour == null || changerRenderers == null) return;
            }
            for (int s = 0; s < slotMats.Length; s++)
            {
                Renderer r = filters[plan.slotFilter[s]].GetComponent<MeshRenderer>();
                foreach (ModuleColorChanger c in changers)
                {
                    if (c == null || string.IsNullOrEmpty(c.shaderProperty) || !(changerRenderers.GetValue(c) is List<Renderer> lit) || !lit.Contains(r)) continue;
                    if (slotGlow == null) { slotGlow = new ModuleColorChanger[slotMats.Length]; glowSet = new Color[slotMats.Length]; }
                    slotGlow[s] = c;
                    break;
                }
            }
        }

        /// <summary>(Since 0.9.0) A submesh's glow as its renderer's changer has it now (a blackened panel's dimmed by the soot).</summary>
        void Glow(MaterialPropertyBlock b, int sub)
        {
            if (slotGlow == null || subSlot == null || sub >= subSlot.Length) return;
            int s = subSlot[sub];
            if (s < 0 || slotGlow[s] == null) return;
            Color c = (Color)changerColour.GetValue(slotGlow[s]);
            glowSet[s] = c;
            b.SetColor(slotGlow[s].shaderPropertyInt, subBurnt[sub] ? c * 0.3f : c);
        }

#if DEV
        /// <summary>(Development build) What each of the drawing's submeshes was given for its glow, and from which changer.</summary>
        internal string GlowSaid()
        {
            if (drawn == null || subSlot == null) return "not drawn";
            var said = new System.Text.StringBuilder();
            var b = new MaterialPropertyBlock();
            for (int sub = 0; sub < subSlot.Length; sub++)
            {
                int sl = subSlot[sub];
                drawn.GetPropertyBlock(b, sub);
                Material m = sub < drawn.sharedMaterials.Length ? drawn.sharedMaterials[sub] : null;
                said.Append(" [sub ").Append(sub).Append(" slot ").Append(sl).Append(subBurnt[sub] ? " burnt" : "").Append(" ").Append(m != null ? m.name : "null")
                    .Append(slotGlow != null && sl >= 0 && slotGlow[sl] != null ? " lit by " + slotGlow[sl].shaderProperty + " block " + b.GetColor(slotGlow[sl].shaderPropertyInt) : " unlit").Append("]");
            }
            return said.ToString();
        }
#endif

        /// <summary>(Since 0.9.0) The glow followed while it is drawn torn: its lights switched on or off, as they fade.</summary>
        void FollowGlows()
        {
            bool changed = false;
            for (int s = 0; s < slotGlow.Length && !changed; s++)
                if (slotGlow[s] != null && (Color)changerColour.GetValue(slotGlow[s]) != glowSet[s]) changed = true;
            if (!changed) return;
            block = block ?? new MaterialPropertyBlock();
            for (int sub = 0; sub < subSlot.Length; sub++)
            {
                if (subSlot[sub] < 0 || slotGlow[subSlot[sub]] == null) continue;
                drawn.GetPropertyBlock(block, sub);
                Glow(block, sub);
                drawn.SetPropertyBlock(block, sub);
            }
        }

        // ================================================================== what happens to it

        /// <summary>Take over the drawing of the part: its own renderers are hidden and this draws it, panel by panel.</summary>
        public void Show()
        {
            if (shown) return;
            shown = true;
            // (drawn ahead while the craft was watched: only what has been struck since is drawn again; see Prepare. (0.9.0) Unless
            // its moving meshes have moved since: then all of it, where they are now)
            if (prepared)
            {
                try
                {
                    if (Repose(HullPlan.Drawn(part)))
                    {
                        Array.Copy(rest, pos, pos.Length);
                        Array.Copy(restN, nrm, nrm.Length);
                        for (int ci = 0; ci < reshape.Length; ci++) reshape[ci] = true;
                    }
                }
                catch (Exception) { }
                dirty = true; shapeDue = 0f; return;
            }
            Make();
        }

        /// <summary>
        /// (Since 2026-10-24) The first drawing made ahead, while the craft is watched and nothing has touched this part yet: the mesh
        /// laid out and filled once, its renderer off and the part drawn by its own as ever, until the first blow (Show). A part's first
        /// drawing is the most work its skin ever takes (every panel laid out, its corners, triangles, maps and materials: 3 to 12 ms of
        /// a crash's frame on the PC); a drawing after it moves the corners of what was struck and hands them over. Made one part a
        /// frame by Crashes.Prepare; let go again (Crashes.Disarm) if the craft is left untouched.
        /// </summary>
        public void Prepare()
        {
            if (shown || prepared || part == null) return;
            Make();
            Rebuild();
            prepared = true;
        }

        public bool prepared;

        void Make()
        {
            drawnObject = new GameObject("Fragmentation hull") { layer = part.gameObject.layer };
            drawnObject.transform.SetParent(part.transform, false);
            drawnObject.AddComponent<MeshFilter>().sharedMesh = mesh = new Mesh { name = "Fragmentation hull" };
            mesh.MarkDynamic();
            if (plan.p.Length * 2 > 60000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            drawn = drawnObject.AddComponent<MeshRenderer>();
            drawn.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            drawn.receiveShadows = true;
            drawn.enabled = false;
            // (drawn from the next frame: the part's own renderers are hidden when this has something to draw in their place)
            dirty = true;
            shapeDue = 0f;
        }

        /// <summary>Its collider becomes a box round what is left of its skin (the part's own colliders are switched off).</summary>
        public void UseBox()
        {
            if (boxed || part == null) return;
            boxed = true;
            PhysicMaterial surface = null;
            foreach (Collider c in part.GetComponentsInChildren<Collider>(false))
            {
                if (c == null || !c.enabled || c.isTrigger || c.GetComponent<Stump>() != null) continue;       // (a torn end of the tank beside it is not its own skin)
                if (surface == null) surface = c.sharedMaterial;
                c.enabled = false;
                hidden.Add(c);
            }
            boxObject = new GameObject("Fragmentation hull collider") { layer = part.gameObject.layer };
            boxObject.transform.SetParent(part.transform, false);
            // (the hull round what is left, not a box: a box round a round tank stands out of it at its corners, and a torn tank lying on one of
            // them was thrown up off the ground when it took it)
            hullShape = boxObject.AddComponent<MeshCollider>();
            hullShape.convex = true;
            hullShape.sharedMaterial = surface;
            box = hullShape;
            Fit();
            Crashes.Own(box, part.GetComponent<Hits>());
            try { if (part.vessel != null) CollisionManager.IgnoreCollidersOnVessel(part.vessel, box); } catch (Exception) { }
        }

        /// <summary>(0.10.0) The part is to go, and waits its turn: what is left of its skin holds nothing up any more.</summary>
        public void HoldNothing() { if (box != null) box.enabled = false; }

        /// <summary>How far it has dug into soft ground, and which way the ground is (the part's axes): the box is that much shallower on that side, so that it sits down in the ground.</summary>
        public void Bite(Vector3 worldDown, float depth)
        {
            Vector3 way = part.transform.InverseTransformDirection(worldDown);
            if (Mathf.Abs(depth - bite) < 0.02f && Vector3.Dot(way, biteWay) > 0.95f) return;
            biteWay = way.normalized; bite = depth;
            if (boxed) Fit();
        }

        /// <summary>A blow: the skin within so far of where it hit is pushed in by so much, along the way it was hit (into the part).</summary>
        public int CrushAt(Vector3 worldAt, Vector3 worldInto, float depth)
        {
            if (depth <= 0.005f) return 0;
            Vector3 at = part.transform.InverseTransformPoint(worldAt), way = part.transform.InverseTransformDirection(worldInto).normalized;
            float length = Extent(way);
            depth = Mathf.Min(depth, length);
            int k = -1;
            for (int i = 0; i < crushes.Count; i++)
                if (crushes[i].zone > 0.05f && Vector3.Dot(crushes[i].way, way) > 0.9f && Lateral(at - crushes[i].at, way) < 0.35f * length + 0.3f) { k = i; break; }
            Crush c = k >= 0 ? crushes[k] : new Crush { at = at, way = way };
            c.depth = Mathf.Min(length, c.depth + depth);
            c.zone = Mathf.Clamp(c.depth * 1.6f + 0.15f, 0.2f, Mathf.Max(0.2f, length));
            if (k >= 0) crushes[k] = c; else { if (crushes.Count >= 6) crushes.RemoveAt(0); crushes.Add(c); }
            // (flattened right down: torn off and shredded; round the tear some of the skin left bent back)
            int count = 0;
            for (int ci = 0; ci < gone.Length; ci++)
            {
                if (gone[ci]) continue;
                float top = Highest(ci, c.at, c.way);
                if (top < c.depth * 0.55f) { Remove(ci, Torn.Crushed); count++; }
            }
            if (count > 0) Flaps(0.2f, 20f, 70f);
            Touch(c.at, c.way, c.zone + 0.1f);
            return count;
        }

        /// <summary>
        /// Dragged along the ground with so much work done on the skin there (kilojoules): the plane below which it is torn away moves up into
        /// it by as much as that work tears off. Returns the number of panels torn off.
        /// </summary>
        public int Grind(Vector3 worldAt, Vector3 worldUp, float work, float toughness)
        {
            if (work <= 0f) return 0;
            Vector3 at = part.transform.InverseTransformPoint(worldAt), way = part.transform.InverseTransformDirection(worldUp).normalized;
            int k = -1;
            for (int i = 0; i < crushes.Count; i++)
                if (crushes[i].zone <= 0.05f && Vector3.Dot(crushes[i].way, way) > 0.85f) { k = i; break; }
            Crush c;
            if (k >= 0) c = crushes[k];
            else
            {
                // (a new plane, at the lowest point of the skin that way: where it touches)
                float lowest = float.MaxValue;
                for (int ci = 0; ci < gone.Length; ci++) if (!gone[ci]) lowest = Mathf.Min(lowest, Lowest(ci, at, way));
                c = new Crush { at = at + way * (lowest < float.MaxValue ? lowest : 0f), way = way, depth = 0f, zone = 0f };
            }
            // How much of the skin a metre further up holds: what the box round it covers, seen from below.
            float swept = Mathf.Max(0.15f, Footprint(way) * 0.5f);
            float deeper = work / Mathf.Max(1e-3f, toughness * swept);
            c.depth = Mathf.Min(Extent(way), c.depth + Mathf.Min(deeper, 0.25f * plan.edge + 0.02f));
            if (k >= 0) crushes[k] = c; else { if (crushes.Count >= 6) crushes.RemoveAt(0); crushes.Add(c); }
            int count = 0;
            for (int ci = 0; ci < gone.Length; ci++)
            {
                if (gone[ci]) continue;
                // (a panel half ground away is torn off: its edge caught, it does not stay on as a flattened strip)
                if (0.5f * (Lowest(ci, c.at, c.way) + Highest(ci, c.at, c.way)) < c.depth) { Remove(ci, Torn.Ground); count++; }
            }
            // (torn skin dragged along: now and then a flap of it bent back, hanging from the edge of the tear)
            if (count > 0) Flaps(0.03f, 15f, 50f);
            // (only the panels the plane now cuts: those wholly above it are as they were)
            Touch(c.at, c.way, c.depth + 0.03f);
            return count;
        }

        /// <summary>
        /// A part whose meshes come away whole (an engine: its bell, its pump, its mounting), worn by being dragged and knocked along the
        /// ground: they go one after another as the wear grows (0 whole, 1 worn right through), the one nearest the ground first, until one
        /// is left (it goes when the part does). Returns how many came away this time.
        /// </summary>
        public int Wear(Vector3 worldAt, Vector3 worldUp, float worn)
        {
            if (plan.area <= 0f || worn <= 0f) return 0;
            Vector3 at = part.transform.InverseTransformPoint(worldAt), way = part.transform.InverseTransformDirection(worldUp).normalized;
            int count = 0;
            for (int guard = 0; guard < 6; guard++)
            {
                int pick = -1, on = 0;
                float lowest = float.MaxValue;
                for (int ci = 0; ci < gone.Length; ci++)
                {
                    if (gone[ci] || !plan.cells[ci].whole) continue;
                    on++;
                    float low = 0.5f * (Lowest(ci, at, way) + Highest(ci, at, way));
                    if (low < lowest) { lowest = low; pick = ci; }
                }
                if (on <= 1 || pick < 0) break;
                // (it goes once the wear has got half way through its share of the part)
                if (1f - Left + 0.5f * plan.cells[pick].area / plan.area > worn) break;
                Remove(pick, Torn.Ground);
                count++;
            }
            return count;
        }

        /// <summary>A dent where a blow did not break it.</summary>
        public void DentAt(Vector3 worldAt, Vector3 worldInto, float depth, float radius)
        {
            if (depth < 0.01f) return;
            if (dents.Count >= 8) dents.RemoveAt(0);
            var d = new Dent { at = part.transform.InverseTransformPoint(worldAt), way = part.transform.InverseTransformDirection(worldInto).normalized, depth = Mathf.Min(depth, 0.3f * plan.size), radius = radius };
            dents.Add(d);
            for (int ci = 0; ci < gone.Length; ci++)
            {
                HullPlan.Cell c = plan.cells[ci];
                Vector3 nearest = Vector3.Max(c.lo, Vector3.Min(c.hi, d.at));
                if ((nearest - d.at).sqrMagnitude < radius * radius) reshape[ci] = true;
            }
            dirty = true;
        }

        /// <summary>
        /// What was in it went up, from a place: the panels nearest that place are torn off (more, the more there was), until no more than
        /// so much of the skin is left; those round the hole are bent back and blackened. The top of it, as it lies, is kept longest.
        /// </summary>
        public List<int> BlowOff(Vector3 worldAt, float leaveShare, Vector3 worldUp)
        {
            var torn = new List<int>();
            Vector3 at = part.transform.InverseTransformPoint(worldAt), up = part.transform.InverseTransformDirection(worldUp).normalized;
            float want = Mathf.Clamp01(leaveShare) * plan.area;
            var order = new List<KeyValuePair<float, int>>();
            for (int ci = 0; ci < gone.Length; ci++)
            {
                if (gone[ci]) continue;
                HullPlan.Cell cell = plan.cells[ci];
                // nearest first; those high up (as the part lies) and facing up last
                float rank = (cell.mid - at).magnitude * Random.Range(0.7f, 1.3f) - 0.35f * plan.size * (Vector3.Dot(cell.mid - plan.mid, up) / Mathf.Max(0.1f, plan.size) + 0.3f * Vector3.Dot(cell.normal, up));
                order.Add(new KeyValuePair<float, int>(rank, ci));
            }
            order.Sort((a, b) => a.Key.CompareTo(b.Key));
            foreach (KeyValuePair<float, int> o in order)
            {
                if (leftArea <= want) break;
                Remove(o.Value, Torn.Blown);
                torn.Add(o.Value);
            }
            // blackened round the hole, and some of its edge bent back
            float reach = 0.5f * plan.size;
            for (int ci = 0; ci < gone.Length; ci++)
            {
                if (gone[ci]) continue;
                if ((plan.cells[ci].mid - at).magnitude < reach * Random.Range(0.8f, 1.6f)) burnt[ci] = true;
                if (Random.value < 0.35f && Borders(ci)) PeelBack(ci, Random.Range(35f, 110f));
            }
            dirty = true; topology = true;
            return torn;
        }

        /// <summary>Blacken the panels near a place (a fire on it or beside it).</summary>
        public void Scorch(Vector3 worldAt, float reach)
        {
            Vector3 at = part.transform.InverseTransformPoint(worldAt);
            bool any = false;
            for (int ci = 0; ci < gone.Length; ci++)
                if (!gone[ci] && !burnt[ci] && (plan.cells[ci].mid - at).magnitude < reach * Random.Range(0.7f, 1.3f)) { burnt[ci] = true; any = true; }
            if (any) { dirty = true; topology = true; }
        }

        /// <summary>Every panel still on goes (the part is breaking up altogether).</summary>
        public List<int> TearAll(Torn why)
        {
            var torn = new List<int>();
            for (int ci = 0; ci < gone.Length; ci++) if (!gone[ci]) { Remove(ci, why); torn.Add(ci); }
            return torn;
        }

        /// <summary>
        /// Panels no longer joined, through panels still on, to the rest of the piece of skin they were part of: they are a piece of their own
        /// now (a tank torn right round comes away in two; the smaller part goes). Each group comes back as one list; they are counted gone.
        /// (A part's separate meshes are separate pieces of skin from the start, and are not loose for that.)
        /// </summary>
        public List<List<int>> CutLoose()
        {
            var loose = new List<List<int>>();
            int cells = gone.Length;
            var seen = new bool[cells];
            var bestOf = new Dictionary<int, List<int>>();
            var bestArea = new Dictionary<int, float>();
            var all = new List<List<int>>();
            for (int ci = 0; ci < cells; ci++)
            {
                if (gone[ci] || seen[ci]) continue;
                var group = new List<int>();
                var stack = new Stack<int>();
                stack.Push(ci); seen[ci] = true;
                float area = 0f;
                while (stack.Count > 0)
                {
                    int c = stack.Pop();
                    group.Add(c);
                    area += plan.cells[c].area;
                    foreach (int o in plan.cells[c].near) if (!gone[o] && !seen[o]) { seen[o] = true; stack.Push(o); }
                }
                all.Add(group);
                int island = plan.cells[ci].island;
                if (!bestArea.TryGetValue(island, out float most) || area > most) { bestArea[island] = area; bestOf[island] = group; }
            }
            foreach (List<int> g in all) if (bestOf[plan.cells[g[0]].island] != g) loose.Add(g);
            foreach (List<int> g in loose) foreach (int c in g) Remove(c, Torn.Cut);
            return loose;
        }

        /// <summary>A tear right round the part across a plane (world place and way): the panels the plane passes through are torn off (returns how many).</summary>
        // ((0.10.0) or a share of them: the others stay on, each a tooth of the torn edge on the side more of it is on)
        public int CutRing(Vector3 worldAt, Vector3 worldWay, Torn why = Torn.Blown, float share = 1f)
        {
            Vector3 at = part.transform.InverseTransformPoint(worldAt), way = part.transform.InverseTransformDirection(worldWay).normalized;
            int count = 0;
            for (int ci = 0; ci < gone.Length; ci++)
            {
                if (gone[ci]) continue;
                if (Lowest(ci, at, way) < 0f && Highest(ci, at, way) > 0f && (share >= 1f || Random.value < share)) { Remove(ci, why); count++; }
            }
            return count;
        }

        /// <summary>((0.10.0)) Torn right across, its other end gone with another part (Crashes.Rip): not to be mended.</summary>
        public bool ripped;

        /// <summary>
        /// ((0.10.0)) The skin at an end that was wrenched off its neighbour (world: where, the way out of the part there, and the side that was
        /// pulled apart): of the panels along that edge so many (a share, where it was pulled hardest) are torn off, and others bent out.
        /// What comes away whole (a bell, a pump) stays (returns how many went).
        /// </summary>
        public int Wrench(Vector3 worldAt, Vector3 worldOut, Vector3 worldPulled, float share)
        {
            Vector3 at = part.transform.InverseTransformPoint(worldAt), way = part.transform.InverseTransformDirection(worldOut).normalized, pulled = part.transform.InverseTransformDirection(worldPulled).normalized;
            float near = 0.35f * plan.edge;
            int count = 0;
            var bent = new List<int>();
            for (int ci = 0; ci < gone.Length; ci++)
            {
                HullPlan.Cell c = plan.cells[ci];
                // (round the rim, not the end itself: what faces out of the end is its dome or its bulkhead)
                if (gone[ci] || c.whole || Highest(ci, at, way) < -near || Lowest(ci, at, way) > near || Mathf.Abs(Vector3.Dot(c.normal, way)) > 0.7f) continue;
                Vector3 out_ = c.mid - at;
                out_ -= way * Vector3.Dot(out_, way);
                float here = out_.sqrMagnitude > 1e-6f ? 0.5f + 0.5f * Vector3.Dot(out_.normalized, pulled) : 0.5f;     // 1 where it was pulled apart, 0 where it was pressed together
                if (Random.value < share * here * here) { Remove(ci, Torn.Broken); count++; }
                else if (Random.value < 0.2f + 0.5f * here) bent.Add(ci);
            }
            if (count > 0) foreach (int ci in bent) if (!peels.ContainsKey(ci)) PeelBack(ci, Random.Range(12f, 65f));
            return count;
        }

        /// <summary>((0.10.0)) The torn edge at a tear across it bent about: so many (a share) of the panels beside what is gone there, most on the side that was pulled apart.</summary>
        public void Frayed(Vector3 worldAt, Vector3 worldWay, Vector3 worldPulled, float share)
        {
            Vector3 at = part.transform.InverseTransformPoint(worldAt), way = part.transform.InverseTransformDirection(worldWay).normalized, pulled = part.transform.InverseTransformDirection(worldPulled).normalized;
            float near = 1.2f * plan.edge;
            for (int ci = 0; ci < gone.Length; ci++)
            {
                HullPlan.Cell c = plan.cells[ci];
                if (gone[ci] || c.whole || peels.ContainsKey(ci) || Mathf.Abs(Vector3.Dot(c.mid - at, way)) > near || !Borders(ci)) continue;
                Vector3 out_ = c.mid - at;
                out_ -= way * Vector3.Dot(out_, way);
                float here = out_.sqrMagnitude > 1e-6f ? 0.5f + 0.5f * Vector3.Dot(out_.normalized, pulled) : 0.5f;
                if (Random.value < share * (0.4f + here)) PeelBack(ci, Random.Range(10f, 55f));
            }
            dirty = true; topology = true;
        }

        /// <summary>((0.10.0)) The panels still on beyond a plane (world place and way), by their middles.</summary>
        public List<int> Beyond(Vector3 worldAt, Vector3 worldWay)
        {
            Vector3 at = part.transform.InverseTransformPoint(worldAt), way = part.transform.InverseTransformDirection(worldWay).normalized;
            var beyond = new List<int>();
            for (int ci = 0; ci < gone.Length; ci++) if (!gone[ci] && Vector3.Dot(plan.cells[ci].mid - at, way) > 0f) beyond.Add(ci);
            return beyond;
        }

        /// <summary>((0.10.0)) These panels are off, and nothing is made of them here: whoever took them has them (see Stump). Or, not taken, they come away as one piece.</summary>
        public void Off(List<int> cells, bool taken)
        {
            int before = removed.Count;
            foreach (int ci in cells) Remove(ci, Torn.Cut);
            if (taken) removed.RemoveRange(before, removed.Count - before);
        }

        /// <summary>((0.10.0)) Drawn by this from now on, if it is not yet: what PieceOf cuts its pieces from.</summary>
        public void Shown() { if (!shown) Show(); }

        /// <summary>Whether any of the skin is left within so far of a place (the part's axes): what holds it to a part joined to it there.</summary>
        public bool Holds(Vector3 local, float reach)
        {
            for (int ci = 0; ci < gone.Length; ci++)
            {
                if (gone[ci]) continue;
                HullPlan.Cell c = plan.cells[ci];
                Vector3 nearest = Vector3.Max(c.lo, Vector3.Min(c.hi, local));
                if ((nearest - local).sqrMagnitude < reach * reach) return true;
            }
            return false;
        }

        /// <summary>How much of the skin is left within so far of a place (0 to 1, by area against what was there).</summary>
        public float HeldAt(Vector3 local, float reach)
        {
            float had = 0f, left = 0f;
            for (int ci = 0; ci < gone.Length; ci++)
            {
                HullPlan.Cell c = plan.cells[ci];
                Vector3 nearest = Vector3.Max(c.lo, Vector3.Min(c.hi, local));
                if ((nearest - local).sqrMagnitude >= reach * reach) continue;
                had += c.area;
                if (!gone[ci]) left += c.area;
            }
            return had > 0f ? left / had : 1f;
        }

        void Remove(int ci, Torn why)
        {
            if (gone[ci]) return;
            gone[ci] = true;
            leftArea -= plan.cells[ci].area;
            peels.Remove(ci);
            removed.Add(new KeyValuePair<int, Torn>(ci, why));
            measured = false;
            shapeStale = true;
            // (its collider given way to the hull round what is left in a frame or two: making one takes a millisecond or so, and a dozen
            // parts are torn in the first step of a crash; until then the part's own colliders stand)
            if (!boxed) wantBox = true;
            if (!shown) Show();
            dirty = true; topology = true;
        }

        // ================================================================== (since 0.3.0) kept in the save

        static string F(float f) => f.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        static string V(Vector3 v) => F(v.x) + " " + F(v.y) + " " + F(v.z);
        static float[] Floats(string s)
        {
            if (string.IsNullOrEmpty(s)) return new float[0];
            string[] w = s.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var f = new float[w.Length];
            for (int i = 0; i < w.Length; i++) float.TryParse(w[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out f[i]);
            return f;
        }

        /// <summary>
        /// What has happened to this skin, for the game's save (see Kept): which panels are gone and which are burnt, where it was
        /// crushed and dented and how far, which panels are bent back and how, how far it has dug into the ground. All of it in the
        /// part's own axes, as it is kept here. Nothing if nothing has happened to it.
        /// </summary>
        public ConfigNode Saved()
        {
            if (part == null || mended || (!shown && crushes.Count == 0 && dents.Count == 0)) return null;
            var n = new ConfigNode("HULL");
            n.AddValue("part", part.persistentId);
            n.AddValue("name", part.partInfo != null ? part.partInfo.name : part.name);
            n.AddValue("cells", gone.Length);
            var g = new System.Text.StringBuilder(); var b = new System.Text.StringBuilder();
            for (int ci = 0; ci < gone.Length; ci++) { if (gone[ci]) g.Append(ci).Append(' '); if (burnt[ci]) b.Append(ci).Append(' '); }
            n.AddValue("gone", g.ToString().Trim());
            n.AddValue("burnt", b.ToString().Trim());
            foreach (Crush c in crushes) n.AddValue("crush", V(c.at) + " " + V(c.way) + " " + F(c.depth) + " " + F(c.zone));
            foreach (Dent d in dents) n.AddValue("dent", V(d.at) + " " + V(d.way) + " " + F(d.depth) + " " + F(d.radius));
            foreach (KeyValuePair<int, Peel> pe in peels) n.AddValue("peel", pe.Key + " " + V(pe.Value.hinge) + " " + V(pe.Value.axis) + " " + F(pe.Value.angle));
            n.AddValue("bite", F(bite) + " " + V(biteWay));
            n.AddValue("boxed", boxed || wantBox);
            SaveHoles(n);
            return n;
        }

        /// <summary>
        /// (Since 0.3.0.) The same done again to this skin from the save, on loading: the panels gone are simply not there (nothing is
        /// thrown: what was is gone), the rest crushed, dented, bent back and burnt as it was, and drawn so.
        /// </summary>
        public bool Restore(ConfigNode n)
        {
            if (n == null || plan == null) return false;
            int.TryParse(n.GetValue("cells"), out int cells);
            if (cells != gone.Length) return false;                   // (another shape of part since: a variant, a mod changed)
            foreach (float f in Floats(n.GetValue("gone"))) { int ci = (int)f; if (ci >= 0 && ci < gone.Length && !gone[ci]) { gone[ci] = true; leftArea -= plan.cells[ci].area; } }
            foreach (float f in Floats(n.GetValue("burnt"))) { int ci = (int)f; if (ci >= 0 && ci < burnt.Length) burnt[ci] = true; }
            crushes.Clear(); dents.Clear(); peels.Clear();
            foreach (string s in n.GetValues("crush")) { float[] v = Floats(s); if (v.Length >= 8) crushes.Add(new Crush { at = new Vector3(v[0], v[1], v[2]), way = new Vector3(v[3], v[4], v[5]), depth = v[6], zone = v[7] }); }
            foreach (string s in n.GetValues("dent")) { float[] v = Floats(s); if (v.Length >= 8) dents.Add(new Dent { at = new Vector3(v[0], v[1], v[2]), way = new Vector3(v[3], v[4], v[5]), depth = v[6], radius = v[7] }); }
            foreach (string s in n.GetValues("peel")) { float[] v = Floats(s); if (v.Length >= 8 && (int)v[0] < gone.Length) peels[(int)v[0]] = new Peel { hinge = new Vector3(v[1], v[2], v[3]), axis = new Vector3(v[4], v[5], v[6]), angle = v[7] }; }
            float[] bw = Floats(n.GetValue("bite"));
            if (bw.Length >= 4) { bite = bw[0]; biteWay = new Vector3(bw[1], bw[2], bw[3]); }
            RestoreHoles(n);
            for (int ci = 0; ci < reshape.Length; ci++) reshape[ci] = true;
            measured = false; shapeStale = true; topology = true; dirty = true;
            Show();
            if (n.GetValue("boxed") == "True" && !boxed) wantBox = true;
            return true;
        }

        /// <summary>The panels a change below so far from a place, along a way, may have moved: to be worked out again.</summary>
        void Touch(Vector3 at, Vector3 way, float reach)
        {
            for (int ci = 0; ci < gone.Length; ci++) if (!gone[ci] && Lowest(ci, at, way) < reach) reshape[ci] = true;
            dirty = true;
        }

        /// <summary>Of the panels at the edge of a tear, so many (a share) bent back by between so many degrees.</summary>
        void Flaps(float share, float least, float most)
        {
            for (int ci = 0; ci < gone.Length; ci++)
                if (!gone[ci] && !peels.ContainsKey(ci) && Random.value < share && Borders(ci)) PeelBack(ci, Random.Range(least, most));
        }

        bool Borders(int ci)
        {
            foreach (int o in plan.cells[ci].near) if (gone[o]) return true;
            return false;
        }

        /// <summary>Bend a panel back about the longest of its edges that it still shares with a panel that is on and not bent (it is torn along the rest).</summary>
        void PeelBack(int ci, float angle)
        {
            HullPlan.Cell c = plan.cells[ci];
            int best = -1;
            float longest = 0f;
            for (int e = 0; e < c.edgeA.Length; e++)
            {
                int o = c.edgeOther[e];
                if (o < 0 || gone[o] || peels.ContainsKey(o)) continue;
                float l = (rest[c.edgeA[e]] - rest[c.edgeB[e]]).sqrMagnitude;
                if (l > longest) { longest = l; best = e; }
            }
            if (best < 0) return;
            Vector3 a = rest[c.edgeA[best]], b = rest[c.edgeB[best]];
            Vector3 axis = (b - a).normalized;
            // (outwards: so that the far side of the panel goes the way the panel faces)
            Vector3 lever = c.mid - a;
            lever -= axis * Vector3.Dot(lever, axis);
            float sign = Vector3.Dot(Vector3.Cross(axis, lever), c.normal) >= 0f ? 1f : -1f;
            peels[ci] = new Peel { hinge = a, axis = axis * sign, angle = angle };
            burnt[ci] = burnt[ci] || Random.value < 0.6f;
            reshape[ci] = true;
            dirty = true; topology = true;
        }

        // ================================================================== shape

        float Extent(Vector3 way)
        {
            Vector3 s = plan.hi - plan.lo;
            return Mathf.Abs(way.x) * s.x + Mathf.Abs(way.y) * s.y + Mathf.Abs(way.z) * s.z;
        }

        float Footprint(Vector3 way)
        {
            Vector3 s = plan.hi - plan.lo;
            return Mathf.Abs(way.x) * s.y * s.z + Mathf.Abs(way.y) * s.x * s.z + Mathf.Abs(way.z) * s.x * s.y;
        }

        static float Lateral(Vector3 d, Vector3 way) => (d - way * Vector3.Dot(d, way)).magnitude;

        float Highest(int ci, Vector3 at, Vector3 way)
        {
            HullPlan.Cell c = plan.cells[ci];
            Vector3 d0 = c.lo - at, d1 = c.hi - at;
            return Mathf.Max(d0.x * way.x, d1.x * way.x) + Mathf.Max(d0.y * way.y, d1.y * way.y) + Mathf.Max(d0.z * way.z, d1.z * way.z);
        }

        float Lowest(int ci, Vector3 at, Vector3 way)
        {
            HullPlan.Cell c = plan.cells[ci];
            Vector3 d0 = c.lo - at, d1 = c.hi - at;
            return Mathf.Min(d0.x * way.x, d1.x * way.x) + Mathf.Min(d0.y * way.y, d1.y * way.y) + Mathf.Min(d0.z * way.z, d1.z * way.z);
        }

        static int rebuildFrame, rebuildsNow, firstsWanted, firstsWaiting;
        const float BudgetMs = 3f;
        static float budgetMs = BudgetMs;
        public static long RebuildTicks;
        public static int Rebuilds;
        bool built;

        bool wantBox;
        static int boxFrame, boxesNow;

        void Update()
        {
            if (plan == null || part == null || mended) return;
            // ((2026-12-18) new holes' stretches asked of the worker at once, and drawn at the next drawing after it has cut them)
            if (patchesDue) AskCuts();
            if (!dirty && jobs.Count > 0 && CutsReady()) dirty = true;
            // (since 0.9.0: the button for mending it on EVA, put on its menu and kept saying what it takes, twice a second)
            if (shown && Time.unscaledTime >= offerDue) { offerDue = Time.unscaledTime + 0.5f; Mending.Offer(this); }
            // (and the glow of its windows kept as its lights have it)
            if (shown && slotGlow != null && subSlot != null && drawn != null) FollowGlows();
            // (the guard is made afresh whenever the part comes off the rails, and forgets what it was told)
            if (GuardSq > 0f && part.collisionEnhancer != null && part.collisionEnhancer.instanceMinDistSqr != GuardSq) part.collisionEnhancer.instanceMinDistSqr = GuardSq;
            // (and measured again five times a second: the hull is set into the ground by its bite, and made again as panels come off)
            if (boxed && Time.unscaledTime >= guardDue) { guardDue = Time.unscaledTime + 0.2f; Guard(); }
            if (wantBox && !boxed)
            {
                if (Time.frameCount != boxFrame) { boxFrame = Time.frameCount; boxesNow = 0; }
                if (boxesNow < 2)
                {
                    boxesNow++;
                    wantBox = false;
                    long t = Prof.Now;
                    UseBox();
                    Prof.Add(Prof.Shape, t);
                }
            }
            if (dirty && shown && Time.unscaledTime >= shapeDue)
            {
                // (a few times a second at most, however often it is hurt: each time is every corner of the skin; and in a big crash a
                // few parts a frame, those not yet drawn at all first)
                // (one a frame: a part's first drawing, the most work, before any other's redrawing; a dozen parts hurt at once are all
                // drawn torn within a fifth of a second, and no frame takes them all)
                // (and redrawings no more than about three milliseconds a frame on average: a dozen parts being ground along the ground at once
                // are redrawn in turn, each a few times a second, rather than one every frame. A first drawing is not held back for that)
                if (Time.frameCount != rebuildFrame)
                {
                    rebuildFrame = Time.frameCount; rebuildsNow = 0; firstsWaiting = firstsWanted; firstsWanted = 0;
                    budgetMs = Mathf.Min(budgetMs + BudgetMs, 3f * BudgetMs);
                }
                if (!built) firstsWanted++;
                if (rebuildsNow >= 1 || (built && (firstsWaiting > 0 || budgetMs <= 0f))) return;
                rebuildsNow++;
                if (!built && firstsWaiting > 0) firstsWaiting--;
                bool firstTime = !built;
                shapeDue = Time.unscaledTime + 0.2f;
                long began = System.Diagnostics.Stopwatch.GetTimestamp();
                Rebuild();
                long tm = Prof.Now;
                Measure();
                if (!built)
                {
                    built = true;
                    drawn.enabled = true;
                    foreach (Renderer r in hiddenRenderers) if (r != null) r.enabled = false;
                }
                if (boxed) Fit();
                Prof.Add(Prof.Measure, tm);
                tm = Prof.Now;
                if (prefabMass < 0f) prefabMass = part.prefabMass;
                part.prefabMass = Mathf.Max(0.0005f, prefabMass * Mathf.Max(0.08f, Left));
                try { part.UpdateMass(); } catch (Exception) { }
                Prof.Add(Prof.Mass, tm);
                long took = System.Diagnostics.Stopwatch.GetTimestamp() - began;
                budgetMs -= (float)(took * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
                Prof.Ticks[firstTime ? Prof.FirstSkin : Prof.Skin] += took;
                Crashes.FixedTicks += took;
                RebuildTicks += took;
                Rebuilds++;
            }
        }

        Vector3 boxLo, boxHi;
        bool measured, anyLeft = true;

        /// <summary>The box round what is left of the skin as it is now drawn (worked out again when it changes, not every step).</summary>
        void Measure()
        {
            Vector3 lo = Vector3.one * float.MaxValue, hi = Vector3.one * float.MinValue;
            bool any = false;
            for (int ci = 0; ci < gone.Length; ci++)
            {
                // (a flap bent back is not counted: it would stand out of the box into the ground, and the ground throw the part up)
                if (gone[ci] || peels.ContainsKey(ci)) continue;
                foreach (int k in plan.cells[ci].tris)
                    for (int c = 0; c < 3; c++) { Vector3 v = pos[k * 3 + c]; lo = Vector3.Min(lo, v); hi = Vector3.Max(hi, v); }
                any = true;
            }
            // (and no bigger than the part was: folds bulging out are drawn, not stood on)
            if (any) { lo = Vector3.Max(lo, plan.lo); hi = Vector3.Min(hi, plan.hi); hi = Vector3.Max(hi, lo + Vector3.one * 0.05f); }
            boxLo = lo; boxHi = hi; anyLeft = any; measured = true;
        }

        /// <summary>The bite kept, its way as it was (it is wearing off).</summary>
        public void SetBite(float depth)
        {
            if (Mathf.Abs(depth - bite) < 0.02f) return;
            bite = depth;
            if (boxed) Fit();
        }

        /// <summary>
        /// What stands in for the part's colliders: the convex hull round what is left of its skin (a few corners of each panel still on, and
        /// as many on its inside, within the part as it was), made again when panels come off (a few times a second at most); set back into the
        /// part on the side that has dug into the ground by as much as it has, so that it sits down in the ground.
        /// </summary>
        void Fit()
        {
            if (box == null) return;
            if (!measured) Measure();
            if (!anyLeft) { box.enabled = false; return; }
            if (hullShape != null && (shapeMesh == null || shapeStale) && Time.unscaledTime - shapeAt > 0.25f)
            {
                long t = Prof.Now;
                shapeAt = Time.unscaledTime;
                shapeStale = false;
                if (!Shape()) { Destroy(hullShape); hullShape = null; BoxCollider b = boxObject.AddComponent<BoxCollider>(); b.sharedMaterial = box.sharedMaterial; box = b; Crashes.Own(b, part.GetComponent<Hits>()); try { if (part.vessel != null) CollisionManager.IgnoreCollidersOnVessel(part.vessel, b); } catch (Exception) { } }
                Prof.Add(Prof.Shape, t);
            }
            if (box is BoxCollider bc)
            {
                Vector3 lo = boxLo, hi = boxHi;
                bc.center = (lo + hi) * 0.5f;
                bc.size = Vector3.Max(hi - lo, Vector3.one * 0.1f);
            }
            boxObject.transform.localPosition = bite > 0.01f ? -biteWay * bite : Vector3.zero;
            Guard();
        }

        /// <summary>
        /// (Since 2026-11-10) The game's guard against a fast part going clean through the ground between two steps (CollisionEnhancer) goes by
        /// the part's middle: when that has moved more than 0.1 m in a step and the line from where it was to where it is crosses the ground,
        /// the part is put 0.25 m above the crossing and sent back at a fifth of its speed. The hull that stands in for a torn part's
        /// colliders here (round what is left of its skin, set into soft ground by its bite) can leave the middle outside it: a nose cone's
        /// 0.18 m under it. Lying on the ground such a part has its middle under the ground's surface, and a move of more than 0.1 m a step
        /// that crossed the surface was taken for going through: after a crash by the pad on 2026-11-10 one nose cone was put back on top 18
        /// times in ten seconds, at 7 to 9 m/s (the owner: "everything is glitching and teleporting up and down rapidly"). So for such a part
        /// the guard is told its own least move a step, the game's 0.1 m and as far as the middle can lie outside the hull, at most 0.6 m
        /// (30 m/s at the game's 50 steps a second: a part falling fast is still caught). A part whose middle lies within its hull is left to
        /// the game's own 0.1 m. The guard is made afresh when the part comes off the rails, so it is told again then (Update); and left as
        /// the game had it when this goes.
        /// </summary>
        void Guard()
        {
            // (the middle is as far outside the hull as the hull's nearest point to it is from it; nought within it)
            float outside = 0f;
            if (box != null && box.enabled && anyLeft && part != null)
            {
                Vector3 o = part.transform.position;
                try { outside = (box.ClosestPoint(o) - o).magnitude; } catch (Exception) { outside = 0f; }
            }
            float want = outside > 0.02f ? Mathf.Min(0.6f, 0.1f + outside) : 0f;
            want *= want;
            CollisionEnhancer guard = part != null ? part.collisionEnhancer : null;
            if (guard != null)
            {
                if (want > 0f) guard.instanceMinDistSqr = want;
                else if (GuardSq > 0f && guard.instanceMinDistSqr == GuardSq) guard.instanceMinDistSqr = 0f;
            }
#if DEV
            if (want > 0f && Mathf.Abs(want - GuardSq) > 0.01f)
                Crashes.Note((part.partInfo != null ? part.partInfo.title : part.name) + "'s middle " + outside.ToString("F2") + " m outside its hull: the game's guard told " + Mathf.Sqrt(want).ToString("F2") + " m a step");
#endif
            GuardSq = want;
        }

        bool shapeStale = true;
        static readonly List<Vector3> shapePoints = new List<Vector3>();
        static readonly List<int> shapeTris = new List<int>();

        /// <summary>The hull's points: some corners of each panel still on (not those bent back), and the same a wall's thickness and more inside.</summary>
        bool Shape()
        {
            shapePoints.Clear();
            int cells = 0;
            for (int ci = 0; ci < gone.Length; ci++) if (!gone[ci] && !peels.ContainsKey(ci)) cells++;
            if (cells == 0) return false;
            int each = Mathf.Clamp(120 / cells, 2, 8);
            float inward = Mathf.Max(plan.thick, 0.04f);
            for (int ci = 0; ci < gone.Length; ci++)
            {
                if (gone[ci] || peels.ContainsKey(ci)) continue;
                int[] tris = plan.cells[ci].tris;
                int step = Mathf.Max(1, tris.Length * 3 / each);
                for (int j = 0; j < tris.Length * 3; j += step)
                {
                    int i = tris[j / 3] * 3 + j % 3;
                    Vector3 v = Vector3.Max(plan.lo, Vector3.Min(plan.hi, pos[i]));
                    shapePoints.Add(v);
                    shapePoints.Add(v - nrm[i] * inward);
                }
            }
            if (shapePoints.Count < 4) return false;
            shapeTris.Clear();
            for (int k = 0; k + 2 < shapePoints.Count; k += 3) { shapeTris.Add(k); shapeTris.Add(k + 1); shapeTris.Add(k + 2); }
            if (shapeTris.Count == 0) return false;
            try
            {
                if (shapeMesh == null) shapeMesh = new Mesh { name = "Fragmentation hull shape" };
                shapeMesh.Clear();
                shapeMesh.SetVertices(shapePoints);
                shapeMesh.SetTriangles(shapeTris, 0);
                hullShape.sharedMesh = null;
                hullShape.sharedMesh = shapeMesh;
                return hullShape.sharedMesh != null && hullShape.bounds.size.sqrMagnitude > 1e-6f;
            }
            catch (Exception) { return false; }
        }

        static readonly int[] crushOn = new int[8], dentOn = new int[8];

        /// <summary>
        /// Where the corners of one panel are now (the part's axes), and which way each faces, into pos and nrm and the mesh's own copies. Only
        /// what bears on this panel is gone through for each corner (the crushes it lies within, the dents it is near); a panel nothing bears on
        /// is as it was.
        /// </summary>
        void ReshapeCell(int ci, int V, float th)
        {
            HullPlan.Cell cell = plan.cells[ci];
            int nc = 0, nd = 0;
            for (int k = 0; k < crushes.Count && nc < crushOn.Length; k++)
            {
                Crush c = crushes[k];
                if (Lowest(ci, c.at, c.way) < (c.zone <= 0.05f ? c.depth : c.zone)) crushOn[nc++] = k;
            }
            for (int k = 0; k < dents.Count && nd < dentOn.Length; k++)
            {
                Dent e = dents[k];
                Vector3 nearest = Vector3.Max(cell.lo, Vector3.Min(cell.hi, e.at));
                if ((nearest - e.at).sqrMagnitude < e.radius * e.radius) dentOn[nd++] = k;
            }
            bool turned = peels.TryGetValue(ci, out Peel pe);
            int[] tris = cell.tris;
            if (nc == 0 && nd == 0 && !turned)
            {
                for (int t = 0; t < tris.Length; t++)
                {
                    int i = tris[t] * 3;
                    for (int q = 0; q < 3; q++)
                    {
                        int j = i + q;
                        pos[j] = rest[j]; nrm[j] = restN[j];
                    }
                }
                return;
            }
            Quaternion turn = turned ? Quaternion.AngleAxis(pe.angle, pe.axis) : Quaternion.identity;
            float freq = 2.2f / Mathf.Max(0.15f, plan.edge * 0.5f);
            // (Since 0.3.0: an engine's meshes are whole, not panels, so its folds were reckoned from a whole bell's size, a metre or
            // more long: a crushed bell was bent, not crumpled. Thin steel crushed folds in lengths of about 1.8 times the square root
            // of its radius times its wall, under a tenth of a metre for a bell; on a bell's few points, folds a few to the metre and
            // a little deeper show as a crumpled cone.)
            bool steel = plan.engine;
            if (steel) freq = Mathf.Max(freq, 12f);
            if (fold == null) { fold = new float[plan.p.Length]; for (int f = 0; f < fold.Length; f++) fold[f] = float.NaN; }
            for (int t = 0; t < tris.Length; t++)
            {
                int i = tris[t] * 3;
                float m0 = 0f, m1 = 0f, m2 = 0f;
                for (int q = 0; q < 3; q++)
                {
                    int j = i + q;
                    Vector3 x = rest[j], n = restN[j];
                    float dx = 0f, dy = 0f, dz = 0f, crumple = 0f;
                    for (int a = 0; a < nc; a++)
                    {
                        Crush c = crushes[crushOn[a]];
                        float h = (x.x - c.at.x) * c.way.x + (x.y - c.at.y) * c.way.y + (x.z - c.at.z) * c.way.z;
                        if (c.zone <= 0.05f)
                        {
                            // ground away to a plane: what is below it is brought up to it, a little torn
                            if (h < c.depth) { float u = c.depth - h; dx += c.way.x * u; dy += c.way.y * u; dz += c.way.z * u; crumple += 0.25f * u + 0.02f; }
                        }
                        else if (h < c.zone)
                        {
                            float s = c.depth * (1f - (h > 0f ? h : 0f) / c.zone);
                            dx += c.way.x * s; dy += c.way.y * s; dz += c.way.z * s;
                            crumple += s;
                        }
                    }
                    for (int a = 0; a < nd; a++)
                    {
                        Dent e = dents[dentOn[a]];
                        float ex = x.x - e.at.x, ey = x.y - e.at.y, ez = x.z - e.at.z, r2 = ex * ex + ey * ey + ez * ez, R2 = e.radius * e.radius;
                        if (r2 >= R2) continue;
                        float f = 1f - r2 / R2;
                        f *= f;
                        float s = e.depth * f;
                        dx += e.way.x * s; dy += e.way.y * s; dz += e.way.z * s;
                        crumple += 0.5f * s;
                    }
                    if (crumple > 0f)
                    {
                        // Folds: thin skin pushed in does not stay smooth. Bulging out more than in, as a tube driven end on folds.
                        float bend = fold[j];
                        if (float.IsNaN(bend)) bend = fold[j] = HullPlan.Noise(x * freq, 3);
                        float s = (crumple < 0.6f ? crumple : 0.6f) * (0.45f * bend + 0.15f) * (steel ? 1.35f : 1f);
                        dx += n.x * s; dy += n.y * s; dz += n.z * s;
                    }
                    float moved = Mathf.Sqrt(dx * dx + dy * dy + dz * dz);
                    Vector3 y = new Vector3(x.x + dx, x.y + dy, x.z + dz);
                    if (turned) { y = pe.hinge + turn * (y - pe.hinge); moved += 0.05f; }
                    pos[j] = y;
                    if (q == 0) m0 = moved; else if (q == 1) m1 = moved; else m2 = moved;
                }
                Vector3 p0 = pos[i], p1 = pos[i + 1], p2 = pos[i + 2];
                Vector3 face = Vector3.Cross(p1 - p0, p2 - p0);
                face = face.sqrMagnitude > 1e-14f ? face.normalized : restN[i];
                nrm[i] = Blend(turned ? turn * restN[i] : restN[i], face, m0);
                nrm[i + 1] = Blend(turned ? turn * restN[i + 1] : restN[i + 1], face, m1);
                nrm[i + 2] = Blend(turned ? turn * restN[i + 2] : restN[i + 2], face, m2);
            }
        }

        /// <summary>
        /// Draw the skin as it now is: every panel still on, its inside (once there is a hole to see it through), and the torn edges of every
        /// hole. Only the panels a change touched have their corners worked out again; the lists of which triangles are drawn with what are
        /// made again only when panels have come off, been bent back or blackened (and the torn edges whenever either changed).
        /// </summary>
        void Rebuild()
        {
            dirty = false;
            if (mesh == null) return;
            // ((2026-12-18) the stretches of skin cut about new holes, taken in from the worker that cut them: see Hull.Holes)
            if (patchesDue) AskCuts();
            if (jobs.Count > 0 && TakeCuts()) LayOutPatches();
            int V = plan.p.Length, slots = slotMats.Length;
            float th = plan.thick;
            // (the corners: the plan's outside, the same inside, the cut stretches' outside and inside and their torn edges; then the torn edges of the panels)
            int P = patchCorners, fixedEnd = V * 2 + P * 2 + patchStrips * 4;
            if (vb == null || vb.Length < fixedEnd + 4096) Grow(fixedEnd + 4096);
            // ---- where the corners of the panels that were touched are now
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            for (int ci = 0; ci < gone.Length; ci++)
            {
                if (gone[ci] || !reshape[ci]) continue;
                reshape[ci] = false;
                ReshapeCell(ci, V, th);
            }
            // (every corner, outside and in, from this skin's own: the buffers were last filled by another part's skin)
            for (int i = 0; i < V; i++)
            {
                Vector3 p = pos[i], n = nrm[i];
                vb[i] = p; nb[i] = n;
                vb[V + i] = new Vector3(p.x - n.x * th, p.y - n.y * th, p.z - n.z * th); nb[V + i] = new Vector3(-n.x, -n.y, -n.z);
            }
            if (P > 0 || patchStrips > 0) WritePatches(V, th);
            long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
            if (inside == null) inside = Inside();
            bool open = leftArea < plan.area * 0.9999f || peels.Count > 0 || holesOpen;
            // (the lists: each paint, the same blackened, the same scorched (about a hole), a hole's dark hollow, and the inside and torn edges)
            int count = slots * 3 + 2;
            if (lists == null || lists.Length != count) { lists = new List<int>[count]; for (int s2 = 0; s2 < count; s2++) lists[s2] = new List<int>(); topology = true; }
            List<int> inner = lists[count - 1];
            int was = vertexCount;
            // (the torn edges written again at every redrawing, as the corners are)
            bool edges = open;
            if (topology)
            {
                foreach (List<int> l in lists) l.Clear();
                for (int ci = 0; ci < gone.Length; ci++)
                {
                    if (gone[ci]) continue;
                    bool black = burnt[ci];
                    foreach (int k in plan.cells[ci].tris)
                    {
                        if (drawnOf != null && drawnOf[k] != null) continue;      // (drawn by the stretch cut from it)
                        int i = k * 3;
                        List<int> outer = lists[plan.slot[k] + (black ? slots : 0)];
                        outer.Add(i); outer.Add(i + 1); outer.Add(i + 2);
                        if (open) { inner.Add(V + i); inner.Add(V + i + 2); inner.Add(V + i + 1); }
                    }
                }
                if (P > 0 || patchStrips > 0) ListPatches(V, slots, open);
                innerOwn = inner.Count;
            }
            else if (edges && inner.Count > innerOwn) inner.RemoveRange(innerOwn, inner.Count - innerOwn);    // (the inside's own triangles kept; the edges made again)
            if (edges)
            {
                int strips = fixedEnd;
                for (int ci = 0; ci < gone.Length; ci++)
                {
                    if (gone[ci]) continue;
                    HullPlan.Cell c = plan.cells[ci];
                    bool bent = peels.ContainsKey(ci);
                    for (int e = 0; e < c.edgeA.Length; e++)
                    {
                        int o = c.edgeOther[e];
                        if (o < 0) continue;
                        if (!gone[o] && peels.ContainsKey(o) == bent) continue;
                        if (strips + 4 > vb.Length) Grow(strips + 4096);
                        int a = c.edgeA[e], b = c.edgeB[e];
                        int s0 = strips;
                        vb[s0] = pos[a]; vb[s0 + 1] = pos[b]; vb[s0 + 2] = pos[b] - nrm[b] * th; vb[s0 + 3] = pos[a] - nrm[a] * th;
                        Vector3 side = Vector3.Cross(pos[b] - pos[a], nrm[a] + nrm[b]);
                        side = side.sqrMagnitude > 1e-12f ? side.normalized : Vector3.up;
                        for (int q = 0; q < 4; q++) { nb[s0 + q] = side; tb[s0 + q] = new Vector4(1f, 0f, 0f, 1f); }
                        ub[s0] = new Vector2(0.1f, 0.85f); ub[s0 + 1] = new Vector2(0.9f, 0.85f); ub[s0 + 2] = new Vector2(0.9f, 0.95f); ub[s0 + 3] = new Vector2(0.1f, 0.95f);
                        // (both ways round: which way the hole is from this edge is not worth working out)
                        inner.Add(s0); inner.Add(s0 + 1); inner.Add(s0 + 2); inner.Add(s0); inner.Add(s0 + 2); inner.Add(s0 + 3);
                        inner.Add(s0); inner.Add(s0 + 2); inner.Add(s0 + 1); inner.Add(s0); inner.Add(s0 + 3); inner.Add(s0 + 2);
                        strips += 4;
                    }
                }
                vertexCount = strips;
            }
            else if (topology || vertexCount == 0 || vertexCount != fixedEnd) vertexCount = fixedEnd;
            long t2 = System.Diagnostics.Stopwatch.GetTimestamp();
            // (which triangles there are changed: the mesh is laid out afresh; only corners moved: their places are handed over again, and nothing else)
            bool relist = topology || edges || vertexCount != was;
            if (vertexCount > 65000 && mesh.indexFormat != UnityEngine.Rendering.IndexFormat.UInt32) { mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32; relist = true; }
            if (relist) mesh.Clear();
            mesh.SetVertices(vb, 0, vertexCount);
            mesh.SetNormals(nb, 0, vertexCount);
            if (relist)
            {
                PlanUV(V);
                if (P > 0 || patchStrips > 0) PatchUV(V);
                mesh.SetUVs(0, ub, 0, vertexCount);
                mesh.SetTangents(tb, 0, vertexCount);
                // ---- only the lists that have something in them, each with its material
                int used = 0;
                foreach (List<int> l in lists) if (l.Count > 0) used++;
                mesh.subMeshCount = Mathf.Max(1, used);
                var mats = new Material[Mathf.Max(1, used)];
                var tints = new Color[mats.Length];
                subSlot = new int[mats.Length];
                subBurnt = new bool[mats.Length];
                for (int k = 0; k < subSlot.Length; k++) subSlot[k] = -1;
                int sub = 0;
                for (int s2 = 0; s2 < count; s2++)
                {
                    if (lists[s2].Count == 0) continue;
                    mesh.SetTriangles(lists[s2], sub, false);
                    if (s2 == count - 1) { mats[sub] = inside; tints[sub] = new Color(0.86f, 0.85f, 0.82f, 1f); }
                    else if (s2 == count - 2) { mats[sub] = Hollow(); tints[sub] = new Color(0.03f, 0.03f, 0.03f, 1f); }
                    else
                    {
                        int slot = s2 % slots;
                        mats[sub] = slotMats[slot];
                        subSlot[sub] = slot;
                        subBurnt[sub] = s2 >= slots;
                        Color c = slotColours[slot];
                        // (blackened: soot over paint, the darker the paint the less it shows; scorched about a hole: less so)
                        tints[sub] = s2 >= 2 * slots ? new Color(c.r * 0.62f + 0.02f, c.g * 0.6f + 0.02f, c.b * 0.57f + 0.018f, c.a)
                                   : s2 >= slots ? new Color(c.r * 0.3f + 0.035f, c.g * 0.28f + 0.033f, c.b * 0.26f + 0.03f, c.a) : c;
                    }
                    sub++;
                }
                drawn.sharedMaterials = mats;
                block = block ?? new MaterialPropertyBlock();
                for (int s2 = 0; s2 < mats.Length; s2++)
                {
                    drawn.GetPropertyBlock(block, s2);
                    block.SetColor(ColorId, tints[s2]);
                    Glow(block, s2);
                    drawn.SetPropertyBlock(block, s2);
                }
            }
            mesh.RecalculateBounds();
            topology = false;
            long t3 = System.Diagnostics.Stopwatch.GetTimestamp();
            ShapeTicks += t1 - t0; ListTicks += t2 - t1; UploadTicks += t3 - t2;
        }

        public static long ShapeTicks, ListTicks, UploadTicks;

        int innerOwn;

        static void Grow(int room)
        {
            Array.Resize(ref vb, room); Array.Resize(ref nb, room); Array.Resize(ref ub, room); Array.Resize(ref tb, room);
        }

        /// <summary>The corners' texture places and tangents, outside and in, into the shared buffers: this kind of part's own, worked out once.</summary>
        void PlanUV(int V)
        {
            if (plan.uv2 == null || plan.uv2.Length != V * 2)
            {
                var u = new Vector2[V * 2];
                var t = new Vector4[V * 2];
                for (int i = 0; i < V; i++)
                {
                    u[i] = plan.uv[i]; t[i] = plan.t[i];
                    Vector3 q = rest[i];
                    u[V + i] = new Vector2((q.x + q.z) * 0.9f, Mathf.Repeat(q.y * 0.63f, 0.7f));
                    t[V + i] = new Vector4(1f, 0f, 0f, -1f);
                }
                plan.uv2 = u; plan.t2 = t;
            }
            Array.Copy(plan.uv2, ub, V * 2);
            Array.Copy(plan.t2, tb, V * 2);
        }

        static Vector3 Blend(Vector3 smooth, Vector3 face, float moved)
        {
            float k = Mathf.Clamp01(moved / 0.05f);
            if (k <= 0f) return smooth;
            Vector3 n = Vector3.Lerp(smooth, Vector3.Dot(face, smooth) < 0f ? -face : face, k);
            return n.sqrMagnitude > 1e-12f ? n.normalized : smooth;
        }

        /// <summary>
        /// The inside of a skin, and its torn edges: bare metal, grey and a little mottled (the edges, in the top band of the picture,
        /// lighter). (Since 0.3.0, the structure inside: a tank's wall is held round by ring frames, flanges standing in from the
        /// wall every metre or so, with lighter ribs between, which a torn tank shows through its holes. Painted on the inside as
        /// it comes round every 1.1 m up the part (its picture's height there): each frame its lit top edge, its face and the
        /// shadow it throws down the wall, so that it follows every dent and tear of the wall it is on.)
        /// </summary>
        public static Material Inside()
        {
            if (inside != null) return inside;
            Shader s = Shader.Find("KSP/Specular") ?? Shader.Find("KSP/Diffuse") ?? Shader.Find("Diffuse");
            const int W = 64, H = 128;
            var tex = new Texture2D(W, H, TextureFormat.RGB24, true) { name = "Fragmentation inside", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear };
            var px = new Color[W * H];
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    float n = 0.5f + 0.5f * HullPlan.Noise(new Vector3(x * 0.2f, y * 0.1f, 0f), 7) * 0.6f + 0.15f * HullPlan.Noise(new Vector3(x * 0.9f, y * 0.45f, 0f), 9);
                    float u = y / (float)H;
                    float v;
                    if (u >= 0.82f) v = 0.8f + 0.12f * n;                                   // (the torn edges: bright bare metal)
                    else
                    {
                        v = 0.5f + 0.16f * n;
                        // (the inside's own height runs 0 to 0.7 of the picture, one frame in each: its flange's lit top, its face,
                        // the shadow under it; and two lighter ribs between)
                        float f = u - 0.3f;
                        if (f >= 0f && f < 0.008f) v = 0.78f + 0.08f * n;
                        else if (f >= 0.008f && f < 0.03f) v = 0.6f + 0.1f * n;
                        else if (f >= 0.03f && f < 0.05f) v *= Mathf.Lerp(0.55f, 1f, (f - 0.03f) / 0.02f);
                        foreach (float rib in new[] { 0.07f, 0.53f })
                        {
                            float g = u - rib;
                            if (g >= 0f && g < 0.005f) v = Mathf.Max(v, 0.66f + 0.06f * n);
                            else if (g >= 0.005f && g < 0.016f) v *= 0.82f;
                        }
                    }
                    px[y * W + x] = new Color(v, v * 0.99f, v * 0.96f);
                }
            tex.SetPixels(px);
            tex.Apply(true, true);
            var m = new Material(s) { name = "Fragmentation inside" };
            m.mainTexture = tex;
            if (m.HasProperty("_SpecColor")) m.SetColor("_SpecColor", new Color(0.35f, 0.35f, 0.35f));
            if (m.HasProperty("_Shininess")) m.SetFloat("_Shininess", 0.25f);
            return m;
        }

        // ================================================================== pieces

        /// <summary>
        /// A piece made of some of the panels (as they are now): its mesh laid out about its own middle (the second axis the way it faces),
        /// with its inside and its torn edges, bent and crumpled by so much (0 to 1), and blackened by so much; and where it is, how it is
        /// turned, how big it is, and what it is drawn with.
        /// </summary>
        // (what PieceOf builds a piece in, kept from one piece to the next: made afresh for each, the lists, the set, the map and a
        // little array a triangle came to tens of kilobytes a piece, seventy pieces in two or three frames of a crash (2026-10-24,
        // the PC). PieceOf runs on the game's thread alone.)
        static readonly List<int> pieceTris = new List<int>();
        static readonly HashSet<int> pieceCells = new HashSet<int>();
        static readonly List<Vector3> pieceV = new List<Vector3>(), pieceN = new List<Vector3>();
        static readonly List<Vector2> pieceU = new List<Vector2>();
        static readonly List<Vector4> pieceT = new List<Vector4>();
        static List<int>[] pieceSubs = new List<int>[0];
        static int[] pieceAt = new int[0], pieceAtStamp = new int[0];
        static int pieceStamp;

        public Mesh PieceOf(List<int> cells, float crumple, float soot, out Vector3 worldMiddle, out Quaternion turn, out Vector3 extent, out float area, out Material[] mats, out Color[] tints)
        {
            int slots = slotMats.Length;
            List<int> tris = pieceTris;
            tris.Clear();
            area = 0f;
            Vector3 mid = Vector3.zero, facing = Vector3.zero;
            HashSet<int> inSet = pieceCells;
            inSet.Clear();
            foreach (int ci in cells) inSet.Add(ci);
            foreach (int ci in cells)
            {
                HullPlan.Cell c = plan.cells[ci];
                tris.AddRange(c.tris);
                area += c.area;
                mid += c.mid * c.area;
                facing += c.normal * c.area;
            }
            mid /= Mathf.Max(1e-6f, area);
            Vector3 up = facing.sqrMagnitude > 1e-8f ? facing.normalized : Vector3.up;
            Vector3 far = Vector3.zero;
            float farthest = -1f;
            foreach (int k in tris)
                for (int c = 0; c < 3; c++)
                {
                    Vector3 d = pos[k * 3 + c] - mid;
                    d -= up * Vector3.Dot(d, up);
                    if (d.sqrMagnitude > farthest) { farthest = d.sqrMagnitude; far = d; }
                }
            Vector3 right = far.sqrMagnitude > 1e-8f ? far.normalized : Vector3.Cross(up, Mathf.Abs(up.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            Vector3 forward = Vector3.Cross(right, up);
            Quaternion local = Quaternion.LookRotation(forward, up);
            Quaternion back = Quaternion.Inverse(local);
            // ---- bent: folded about a line across it, by up to seventy degrees; and crumpled
            Vector3 foldAxis = Quaternion.AngleAxis(Random.Range(0f, 180f), Vector3.up) * Vector3.right;
            Vector3 foldAcross = Vector3.Cross(Vector3.up, foldAxis);
            float foldAt = Random.Range(-0.3f, 0.3f) * Mathf.Sqrt(farthest), foldAngle = crumple * Random.Range(15f, 70f) * (Random.value < 0.5f ? -1f : 1f);
            Quaternion fold = Quaternion.AngleAxis(foldAngle, foldAxis);
            float wrinkle = crumple * Mathf.Clamp(Mathf.Sqrt(Mathf.Max(farthest, 1e-6f)) * 0.08f, 0.01f, 0.12f);
            int seed = Random.Range(0, 10000);
            float th = plan.thick;
            List<Vector3> v = pieceV, nn = pieceN;
            List<Vector2> u = pieceU;
            List<Vector4> tg = pieceT;
            v.Clear(); nn.Clear(); u.Clear(); tg.Clear();
            if (pieceSubs.Length < slots + 1) Array.Resize(ref pieceSubs, slots + 1);
            for (int s = 0; s <= slots; s++) { if (pieceSubs[s] == null) pieceSubs[s] = new List<int>(); else pieceSubs[s].Clear(); }
            List<int>[] subs = pieceSubs;
            Vector3 lo = Vector3.one * float.MaxValue, hi = Vector3.one * float.MinValue;
            Vector3 Bend(Vector3 x)
            {
                if (crumple <= 0f) return x;
                Vector3 y = x;
                if (Vector3.Dot(x, foldAcross) > foldAt) y = foldAcross * foldAt + fold * (x - foldAcross * foldAt);
                y += Vector3.up * (wrinkle * HullPlan.Noise(x * 4.5f, seed));
                return y;
            }
            // (where each of the skin's corners went in the piece, by the corner's number: stamped, so as not to be cleared each time)
            if (pieceAt.Length < pos.Length) { pieceAt = new int[pos.Length]; pieceAtStamp = new int[pos.Length]; pieceStamp = 0; }
            if (pieceStamp == int.MaxValue) { Array.Clear(pieceAtStamp, 0, pieceAtStamp.Length); pieceStamp = 0; }
            int stamp = ++pieceStamp;
            foreach (int k in tris)
            {
                int i = k * 3, start = v.Count;
                Vector3 a = Bend(back * (pos[i] - mid)), b = Bend(back * (pos[i + 1] - mid)), c = Bend(back * (pos[i + 2] - mid));
                Vector3 face = Vector3.Cross(b - a, c - a);
                face = face.sqrMagnitude > 1e-14f ? face.normalized : back * nrm[i];
                for (int q = 0; q < 3; q++)
                {
                    Vector3 corner = q == 0 ? a : q == 1 ? b : c;
                    Vector3 n0 = back * nrm[i + q];
                    Vector3 n1 = crumple > 0f ? Blend(n0, face, crumple * 0.06f + 0.01f) : n0;
                    v.Add(corner); nn.Add(n1); u.Add(plan.uv[i + q]); tg.Add(plan.t[i + q]);
                    lo = Vector3.Min(lo, corner); hi = Vector3.Max(hi, corner);
                }
                for (int q = 0; q < 3; q++)
                {
                    Vector3 corner = q == 0 ? a : q == 1 ? b : c;
                    v.Add(corner - nn[start + q] * th); nn.Add(-nn[start + q]);
                    Vector3 pp = rest[i + q];
                    u.Add(new Vector2((pp.x + pp.z) * 0.9f, Mathf.Repeat(pp.y * 0.63f, 0.7f))); tg.Add(new Vector4(1f, 0f, 0f, -1f));
                }
                List<int> outer = subs[plan.slot[k]];
                outer.Add(start); outer.Add(start + 1); outer.Add(start + 2);
                subs[slots].Add(start + 3); subs[slots].Add(start + 5); subs[slots].Add(start + 4);
                pieceAt[i] = start; pieceAt[i + 1] = start + 1; pieceAt[i + 2] = start + 2;
                pieceAtStamp[i] = stamp; pieceAtStamp[i + 1] = stamp; pieceAtStamp[i + 2] = stamp;
            }
            // ---- its torn edges, all round
            foreach (int ci in cells)
            {
                HullPlan.Cell c = plan.cells[ci];
                for (int e = 0; e < c.edgeA.Length; e++)
                {
                    int o = c.edgeOther[e];
                    if (o >= 0 && inSet.Contains(o)) continue;
                    int ea = c.edgeA[e], eb = c.edgeB[e];
                    if (pieceAtStamp[ea] != stamp || pieceAtStamp[eb] != stamp) continue;
                    int ia = pieceAt[ea], ib = pieceAt[eb];
                    int s0 = v.Count;
                    v.Add(v[ia]); v.Add(v[ib]); v.Add(v[ib + 3]); v.Add(v[ia + 3]);
                    Vector3 side = Vector3.Cross(v[ib] - v[ia], nn[ia] + nn[ib]);
                    side = side.sqrMagnitude > 1e-12f ? side.normalized : Vector3.up;
                    for (int q = 0; q < 4; q++) { nn.Add(side); tg.Add(new Vector4(1f, 0f, 0f, 1f)); }
                    u.Add(new Vector2(0.1f, 0.85f)); u.Add(new Vector2(0.9f, 0.85f)); u.Add(new Vector2(0.9f, 0.95f)); u.Add(new Vector2(0.1f, 0.95f));
                    List<int> l = subs[slots];
                    l.Add(s0); l.Add(s0 + 1); l.Add(s0 + 2); l.Add(s0); l.Add(s0 + 2); l.Add(s0 + 3);
                    l.Add(s0); l.Add(s0 + 2); l.Add(s0 + 1); l.Add(s0); l.Add(s0 + 3); l.Add(s0 + 2);
                }
            }
            extent = hi - lo;
            Vector3 centre = (lo + hi) * 0.5f;
            for (int q = 0; q < v.Count; q++) v[q] -= centre;
            var m = new Mesh { name = "Fragmentation piece" };
            if (v.Count > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            m.SetVertices(v); m.SetNormals(nn); m.SetUVs(0, u); m.SetTangents(tg);
            int used = 0;
            for (int s = 0; s <= slots; s++) if (subs[s].Count > 0) used++;
            m.subMeshCount = Mathf.Max(1, used);
            mats = new Material[Mathf.Max(1, used)];
            tints = new Color[mats.Length];
            if (inside == null) inside = Inside();
            int sub = 0;
            for (int s = 0; s <= slots; s++)
            {
                if (subs[s].Count == 0) continue;
                m.SetTriangles(subs[s], sub);
                if (s == slots) { mats[sub] = inside; tints[sub] = new Color(0.86f * Mathf.Lerp(1f, 0.3f, soot), 0.85f * Mathf.Lerp(1f, 0.29f, soot), 0.82f * Mathf.Lerp(1f, 0.28f, soot), 1f); }
                else
                {
                    mats[sub] = slotMats[s];
                    Color c = slotColours[s];
                    float k = Mathf.Lerp(1f, 0.2f, soot);
                    tints[sub] = new Color(c.r * k + 0.02f * soot, c.g * k * 0.98f + 0.02f * soot, c.b * k * 0.95f + 0.02f * soot, c.a);
                }
                sub++;
            }
            m.RecalculateBounds();
            turn = part.transform.rotation * local;
            worldMiddle = part.transform.TransformPoint(mid + local * centre);
            return m;
        }

        public bool Burnt(int cell) => burnt[cell];

        /// <summary>
        /// (Since 2026-11-19.) The colour of a panel's paint, outside, at one of its triangles chosen by chance: its material's texture
        /// there as Paints read it, times the material's own colour. False: not read (yet). For the shreds it throws, see Bits.Skin.
        /// </summary>
        public bool SkinAt(int cell, out Color c)
        {
            c = Color.white;
            if (plan == null || cell < 0 || cell >= plan.cells.Length) return false;
            int[] tris = plan.cells[cell].tris;
            if (tris == null || tris.Length == 0) return false;
            int t = tris[UnityEngine.Random.Range(0, tris.Length)];
            int s = t < plan.slot.Length ? plan.slot[t] : -1;
            if (s < 0 || s >= slotMats.Length || 3 * t + 2 >= plan.uv.Length) return false;
            Vector2 uv = (plan.uv[3 * t] + plan.uv[3 * t + 1] + plan.uv[3 * t + 2]) / 3f;
            if (!Paints.At(slotMats[s], uv, out Color paint)) return false;
            Color tint = slotColours[s];
            c = new Color(paint.r * tint.r, paint.g * tint.g, paint.b * tint.b, 1f);
            return true;
        }

        /// <summary>How deep the deepest grinding has gone (metres into the part).</summary>
        public float GroundDepth { get { float d = 0f; foreach (Crush c in crushes) if (c.zone <= 0.05f) d = Mathf.Max(d, c.depth); return d; } }

        public bool Whole(int cell) => plan.cells[cell].whole;

        public Vector3 WorldMiddle(int cell) => part.transform.TransformPoint(plan.cells[cell].mid);

        public Vector3 WorldFacing(int cell) => part.transform.TransformDirection(plan.cells[cell].normal);

        /// <summary>Not drawn any more, at once (the part is going: see Crashes.Hide).</summary>
        public void Hide()
        {
            if (drawn != null) drawn.enabled = false;
            if (drawnObject != null) drawnObject.SetActive(false);
        }

        /// <summary>
        /// The part as it was before anything happened to its skin: its own renderers and colliders back (kept from touching the
        /// rest of its craft, as the game keeps them), its mass as built, this gone. (Since 0.9.0 in every build, for an engineer's
        /// mending: see Mending. Before, the development build's, for trying the save's damage done again.)
        /// </summary>
        public void Mend()
        {
            if (mended) return;
            mended = true;
            foreach (Renderer r in hiddenRenderers) if (r != null) r.enabled = true;
            var back = new List<Collider>();
            foreach (Collider c in hidden) if (c != null) { c.enabled = true; back.Add(c); }
            hidden.Clear();
            if (back.Count > 0 && part != null && part.vessel != null)
                try { CollisionManager.IgnoreCollidersOnVessel(part.vessel, back.ToArray()); } catch (Exception) { }
            if (prefabMass >= 0f && part != null) { part.prefabMass = prefabMass; try { part.UpdateMass(); } catch (Exception) { } }
            if (drawn != null) drawn.enabled = false;
            if (boxObject != null) boxObject.SetActive(false);
            Destroy(this);
        }

        /// <summary>
        /// (Since 0.9.0) So much (a share, 0 to 1) of what has happened to this skin undone: an engineer's mending with fewer repair
        /// kits than the whole of it takes (see Mending). Each crush and dent pushed back out by that share, each flap bent back down by
        /// it, the ground's plane let down by it; of the panels torn off, that share put back on, clean: first those the crushes as
        /// they now are would not tear off again, then those with the most skin round them (a hole is closed from its edges in); and
        /// of the blackened panels, about that share cleaned (all of it undone: Mend).
        /// </summary>
        public void MendShare(float share)
        {
            if (plan == null || gone == null || mended) return;
            if (share >= 0.999f) { Mend(); return; }
            share = Mathf.Clamp01(share);
            float keep = 1f - share;
            for (int k = crushes.Count - 1; k >= 0; k--)
            {
                Crush c = crushes[k];
                c.depth *= keep;
                if (c.zone > 0.05f) c.zone = Mathf.Clamp(c.depth * 1.6f + 0.15f, 0.2f, Mathf.Max(0.2f, Extent(c.way)));
                if (c.depth < 0.005f) crushes.RemoveAt(k); else crushes[k] = c;
            }
            for (int k = dents.Count - 1; k >= 0; k--)
            {
                Dent d = dents[k];
                d.depth *= keep;
                if (d.depth < 0.005f) dents.RemoveAt(k); else dents[k] = d;
            }
            var flaps = new List<int>(peels.Keys);
            foreach (int ci in flaps)
            {
                Peel q = peels[ci];
                q.angle *= keep;
                if (Mathf.Abs(q.angle) < 3f) peels.Remove(ci); else peels[ci] = q;
            }
            bite *= keep;
            // (and that share of the bullet holes patched, the oldest first: Hull.Holes.cs)
            MendHoles(share);
            // (as much of the skin torn off put back as the share mended, or a panel more: never less, so that what is left to mend
            // is never more than the kits still owed for it; see Mending)
            float owed = share * (plan.area - leftArea);
            if (owed > 0f)
            {
                // (each torn panel's claim to go back first: a hundred if the crushes as they now are would leave it on, and one for
                // each panel on beside it; a panel put back adds one to each of its neighbours')
                var claim = new int[gone.Length];
                for (int ci = 0; ci < gone.Length; ci++)
                {
                    if (!gone[ci]) continue;
                    int c = WouldTear(ci) ? 0 : 100;
                    foreach (int o in plan.cells[ci].near) if (!gone[o]) c++;
                    claim[ci] = c;
                }
                while (owed > 0f)
                {
                    int best = -1;
                    for (int ci = 0; ci < gone.Length; ci++) if (gone[ci] && (best < 0 || claim[ci] > claim[best])) best = ci;
                    if (best < 0) break;
                    gone[best] = false;
                    burnt[best] = false;
                    leftArea += plan.cells[best].area;
                    owed -= plan.cells[best].area;
                    foreach (int o in plan.cells[best].near) claim[o]++;
                }
            }
            bool anyGone = false;
            for (int ci = 0; ci < gone.Length; ci++)
            {
                if (gone[ci]) { anyGone = true; continue; }
                if (burnt[ci] && Random.value < share) burnt[ci] = false;
            }
            if (!anyGone || leftArea > plan.area) leftArea = anyGone ? Mathf.Min(leftArea, plan.area) : plan.area;
            for (int ci = 0; ci < reshape.Length; ci++) reshape[ci] = true;
            measured = false; shapeStale = true; topology = true; dirty = true; shapeDue = 0f;
            if (!Hurt) Mend();
        }

        /// <summary>Whether the crushes and the ground's planes as they are would tear this panel off, were it on (see CrushAt, Grind).</summary>
        bool WouldTear(int ci)
        {
            foreach (Crush c in crushes)
            {
                if (c.zone <= 0.05f) { if (0.5f * (Lowest(ci, c.at, c.way) + Highest(ci, c.at, c.way)) < c.depth) return true; }
                else if (Highest(ci, c.at, c.way) < c.depth * 0.55f) return true;
            }
            return false;
        }

        void OnDestroy()
        {
            Mending.Withdraw(part);
            if (GuardSq > 0f && part != null && part.collisionEnhancer != null && part.collisionEnhancer.instanceMinDistSqr == GuardSq) part.collisionEnhancer.instanceMinDistSqr = 0f;
            if (drawnObject != null) Destroy(drawnObject);
            if (boxObject != null) Destroy(boxObject);
            if (mesh != null) Destroy(mesh);
            // (and the hull round what was left, its own mesh: since 0.9.0 a skin can go with its part still there, mended)
            if (shapeMesh != null) Destroy(shapeMesh);
        }
    }
}
