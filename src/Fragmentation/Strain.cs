using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Fragmentation
{
    /// <summary>
    /// (0.10.0) What a craft in flight carries at each of its joints and in the walls of its tanks, worked out from what pushes on it.
    ///
    /// Asked for as: "if a part experiences too much force that would break a joint (like in stock KSP, if a rocket's flying up and
    /// then goes sideways), it's going to snap", at the joints "or the parts themselves could break, tear, or rip".
    ///
    /// The physics engine's own figure for the force at a joint is no use for this: it leaves out what the joint's springs carry, it
    /// jumps from step to step where a joint is held rigid, and with a strut across a joint it says nothing of what the two carry
    /// together. So the craft is taken as one stiff body, as Body takes it for a blow. Everything that pushes on it from outside is
    /// known, part by part, since the game applies it so: its engines, its wings and its fins (each part's own list of forces, just
    /// before the game hands it to the physics), and the drag and the lift of each part's body. All of it together gives how the craft
    /// is speeding up and how its turning changes; what each part needs to go along with that, taken from what pushes on it, is what
    /// is left over for its neighbours to carry. Added up from the far ends of the craft inwards, that is what goes through each
    /// joint: how hard it is pulled or pressed, pushed sideways, bent and twisted. Gravity pulls every part alike and loads nothing.
    ///
    /// It is all worked out in the root part's own axes, from places looked up now and then (a craft that is stiff keeps them), with
    /// nothing asked of the engine for each part and step: some tens of microseconds for a hundred parts.
    /// </summary>
    sealed class Strain
    {
        /// <summary>One body of the craft (a part with a rigid body of its own), with what joins it to the one it hangs from.</summary>
        internal sealed class Link
        {
            public Part part;
            public int up = -1;                       // which body it hangs from (its place in the list), -1 for the root
            public readonly List<int> kids = new List<int>();
            public readonly List<Part> light = new List<Part>();      // the parts on it with no body of their own
            // ---- as looked up now and then, in the root's axes
            public Vector3 c;                         // its middle
            public Quaternion q = Quaternion.identity;// its own axes
            public Vector3 own;                       // how hard it is to turn, about the axes of ownQ (t m²)
            public Quaternion ownQ = Quaternion.identity;
            public Vector3 drag, lift;                // where its drag and its body's lift push
            public Vector3 at, way;                   // where it is joined to what it hangs from, and which way it stands off from it
            // ---- its joint
            public bool stack;                        // joined end to end; else fixed on the other's side
            public bool moves;                        // a joint that is meant to move (a robotic part's, the claw's): left alone
            public float wide;                        // how wide the joint is, metres (the narrower of the two)
            public Vector3 side;                      // how much of it a wind blows on, from the root's x, y and z, m²
            public float wing, thrust, size;          // its wings, m²; what its engines push at most, kN; its longest side, m (all with those of the parts on it that have no body)
            // ---- what is on it and beyond it (its own included): tonnes, and times where; its wings, and times where; its engines' push
            public float mass, wings, push;
            public Vector3 masses, winged;
            // ---- what the joint takes, bent (kN m) and pulled or pressed (kN); and its own wall
            public float takesBend, takesPull, wallTakesBend, wallTakesPull;
            // ---- its wall, if it is a length of tube between two ends
            public bool tube;
            public Vector3 mid, axis;                 // its middle and its axis (from its bottom end to its top)
            public float length, bore;                // metres, and how wide
            // ---- this step
            public float m, least;                    // tonnes, as the physics has it; and the least the physics is told
            public int group;                         // which stiff piece of the craft it is in: a joint that is meant to move parts two of them
            public Vector3 f, t;                      // what pushes on it from outside (kN), and turns it about its middle (kN m)
            public Vector3 F, M;                      // what it and all beyond it leave for the joint to carry: the force, and its turning about the craft's middle
            public Vector3 R, Q;                      // its own share of that, about its own middle
            // ---- what the joint carries: pulled apart (+) or pressed together (-), pushed sideways, kN; bent, twisted, kN m
            public float pull, shear, bend, twist;
            public Vector3 bendWay;                   // the way it is bent about (the root's axes)
            // ---- what its wall carries at the worst of three places along it
            public float wallBend, wallPull, wallAt;  // kN m, kN, and how far from its middle (metres, toward its top)
            public Vector3 wallWay;                   // the way it is bent about there: what turns the end toward its top (wallTop), or the other
            public bool wallTop;
            // ---- how much of what it takes that is (1: all of it), and how far past it, for how long (seconds of it)
            public float load, wall, over, wallOver;
            public float luck = 1f;                   // no two joints are quite as strong as each other
            public bool tears;                        // a tube of skin that can be torn across: a tank, a booster, a length of hull with nobody in it
            public float strutBend, strutPull, wallStrut;      // what the struts across its joint, and along its wall, take of it: kN m, kN, kN m
            public float autos, wallAutos;            // and what autostruts add, as a share of what each takes itself
#if DEV
            public float peak, peakAt, peakBend, peakPull, peakShear, peakTwist, peakQ, wallPeak, wallPeakAt, wallPeakBend, wallPeakPlace;
#endif
        }

        public readonly Vessel vessel;
        public readonly List<Link> links = new List<Link>();
        readonly Dictionary<Part, int> places = new Dictionary<Part, int>();
        int partsSeen = -1, sinceLook = 1000;
        Part rootSeen;
        /// <summary>Tonnes; the craft's middle (the root's axes); how it speeds up by what pushes on it (m/s², gravity left out).</summary>
        public float mass;
        public Vector3 middle, gains, turning;

        /// <summary>One stiff piece of the craft: all of it, unless it has joints that are meant to move.</summary>
        sealed class Group { public float m; public Vector3 c, f, turn, a, e; public Mat3 I; }
        readonly List<Group> groups = new List<Group>();
        /// <summary>The same as the game measured it over the last step, and as worked out for that step: they agree while everything that pushes is known.</summary>
        public Vector3 measured, expected;
        public bool known;                            // whether they agree
        public float knownFor;                        // for how long they have, seconds
        public float worst;

        // ---- how strong: see the wiki's Research page
        /// <summary>
        /// What a joint between two tubes takes before it buckles, bent: this times the cube of its width (kN m, metres). A thin-walled
        /// tube goes by the square of its width and the thickness of its wall, and a wider tank has the thicker wall: so by the cube.
        /// A 1.25 m tank with a wall as thin for its width as real rockets' (1.4 mm of aluminium, a 440th of its radius; Falcon 9's is a
        /// 390th) buckles at some 78 kN m bent, which is what this gives it: at 0.6 of its stiffness times its thickness over its radius,
        /// and really at some 46 hundredths of that, never being quite round (NASA's SP-8007), 44 MPa. Side on in 18 kPa of wind a stock
        /// Kerbal X's boosters are bent by 70 to 130, and a short Kerbal 1 by 35.
        /// </summary>
        public static float BendStack = 40f;
        /// <summary>Pulled or pressed: this times the square of its width, kN. Ends pressed together take far more than ends bent.</summary>
        public static float PullStack = 2400f;
        public static float WallEmpty = 0.85f, WallFull = 1.15f;       // a tank's own wall against its joints: weaker empty, held out by what is in it when full
        /// <summary>
        /// And no craft is built weaker than it needs: a joint takes at least so many g, across, of what is on the lighter side of it.
        /// What has wings is built for what they can pull: a wing for so many kN on every square metre of it (a fighter's, at nine g and
        /// half as much again, some 55), and the craft for the g that makes, up to PlaneG. What is fixed on another's side is built for
        /// SideG of all that hangs on it.
        /// </summary>
        public static float LeastG = 0.35f, PullG = 15f, WingTakes = 200f, PlaneG = 25f, SideG = 10f, SideQ = 60f, SideBend = 40f, SidePull = 80f, StrutTakes = 300f, AutoTakes = 0.25f;
        /// <summary>
        /// Flying as a craft should breaks nothing, however thin a joint somebody built into it (a probe core 0.6 m across under a nose
        /// 2.5 m wide is common): what is carried counts only as far as the craft is being flown badly. That is so much wind across it, the
        /// dynamic pressure times the sine of how far it points off its way (from WindFrom kPa on, all of it from WindFull: 20 degrees off
        /// at 25 kPa, or side on at 8, is where it begins); or so many g; or so many g at its far end as it tumbles.
        /// </summary>
        public static float WindFrom = 8f, WindFull = 12f, FeltFrom = 12f, FeltFull = 20f, SpinFrom = 5f, SpinFull = 9f;
        /// <summary>How far past what it takes, times how long, before it goes: 0.03 s at twice what it takes, 0.3 s at a tenth over.</summary>
        public static float GoesAfter = 0.03f;
        /// <summary>Seconds from when a craft is first worked out until anything may go (a craft just loaded settles first).</summary>
        public static float Settles = 3f;
        /// <summary>How badly it is being flown, 0 to 1 (see WindFrom); the wind across it, kPa.</summary>
        public float badly, wind;
        Vector3 seen;                                 // how much of the whole craft a wind blows on from the root's x, y and z
        float reach;                                  // how far its furthest part is from its middle
        /// <summary>When it was first worked out, and when it last lost or gained a part (the physics' clock): nothing breaks in its first
        /// seconds, nor right after it has come apart.</summary>
        public float since, changed;

        public Strain(Vessel v) { vessel = v; since = Time.fixedTime; }

        /// <summary>Which body a part's forces go to: its own, or that of the one it is fixed on.</summary>
        int PlaceOf(Part p)
        {
            for (int hop = 0; p != null && hop < 64; hop++, p = p.parent)
                if (places.TryGetValue(p, out int k)) return k;
            return -1;
        }

        /// <summary>The craft's bodies listed from the root outwards, each after the one it hangs from.</summary>
        void List()
        {
            links.Clear();
            places.Clear();
            changed = Time.fixedTime;
            knownFor = 0f;
            partsSeen = vessel.parts.Count;
            rootSeen = vessel.rootPart;
            if (rootSeen == null || rootSeen.rb == null) return;
            var next = new Queue<Part>();
            next.Enqueue(rootSeen);
            while (next.Count > 0)
            {
                Part p = next.Dequeue();
                if (p.rb != null)
                {
                    var link = new Link { part = p, up = p.parent != null ? PlaceOf(p.parent) : -1, least = p.partInfo != null ? p.partInfo.MinimumRBMass : 0f };
                    places[p] = links.Count;
                    if (link.up >= 0) links[link.up].kids.Add(links.Count);
                    links.Add(link);
                }
                else
                {
                    int k = PlaceOf(p);
                    if (k >= 0) links[k].light.Add(p);
                }
                for (int n = 0; n < p.children.Count; n++) if (p.children[n] != null) next.Enqueue(p.children[n]);
            }
            groups.Clear();
            foreach (Link l in links)
            {
                Joined(l);
                Fitted(l, l.part);
                foreach (Part p in l.light) Fitted(l, p);
                l.luck = 0.92f + 0.16f * Mathf.Repeat(l.part.flightID * 0.6180339f, 1f);
                l.tears = l.tube && Torn(l);
                if (l.up >= 0 && !l.moves) { l.group = links[l.up].group; continue; }
                l.group = groups.Count;
                groups.Add(new Group());
            }
        }

        /// <summary>What a node's size stands for, metres across: the game's 0, 1, 2, 3, 4 are 0.625, 1.25, 2.5, 3.75 and 5 m.</summary>
        static float Across(int size) => size <= 0 ? 0.625f : 1.25f * size;

        /// <summary>Whether a tube is one of skin that can be torn across.</summary>
        static bool Torn(Link l)
        {
            Part p = l.part;
            if (p.CrewCapacity > 0 || l.length < 0.8f * l.bore || p.FindModuleImplementing<ModuleDecouplerBase>() != null || p.FindModuleImplementing<ModuleDockingNode>() != null
                || p.FindModuleImplementing<ModuleProceduralFairing>() != null || p.FindModuleImplementing<ModuleCargoBay>() != null) return false;
            // (an engine, but for a booster, which is a tank of solid propellant with a nozzle)
            if (p.FindModuleImplementing<ModuleEngines>() == null) return true;
            for (int i = 0; p.Resources != null && i < p.Resources.Count; i++)
                if (p.Resources[i] != null && Keystone.Propellants.What(p.Resources[i].resourceName) == Keystone.Stuff.Solid) return true;
            return false;
        }

        /// <summary>A part's wings, engines and size, added to those of the body it is on.</summary>
        static void Fitted(Link l, Part p)
        {
            if (p == null) return;
            Vector3 s = Size(p);
            l.size = Mathf.Max(l.size, Mathf.Max(s.x, Mathf.Max(s.y, s.z)));
            for (int i = 0; i < p.Modules.Count; i++)
            {
                // (the game's wings go by a coefficient that is 1 for 3.52 square metres)
                if (p.Modules[i] is ModuleLiftingSurface wing) l.wing += 3.52f * Mathf.Abs(wing.deflectionLiftCoeff);
                else if (p.Modules[i] is ModuleEngines engine) l.thrust = Mathf.Max(l.thrust, engine.maxThrust);
            }
        }

        /// <summary>
        /// How big a part is, along its own axes: by the picture the game took of it for its drag. (What the game keeps as a part's size is of
        /// no use here: it has the shuttle's cockpit 0.4 m wide and a docking port 0.1.)
        /// </summary>
        static Vector3 Size(Part p)
        {
            Vector3 s = Vector3.zero;
            if (p.DragCubes != null && !p.DragCubes.None && p.DragCubes.Cubes != null)
            {
                float most = -1f;
                for (int i = 0; i < p.DragCubes.Cubes.Count; i++)
                {
                    DragCube c = p.DragCubes.Cubes[i];
                    if (c != null && c.Weight > most) { most = c.Weight; s = c.Size; }
                }
            }
            return s.x > 0.02f && s.y > 0.02f && s.z > 0.02f ? s : p.prefabSize;
        }

        static float Narrow(Part p)
        {
            Vector3 s = Size(p);
            return Mathf.Max(0.1f, Mathf.Min(Mathf.Max(s.x, 0.1f), Mathf.Max(s.z, 0.1f)));
        }

        /// <summary>
        /// Between an engine and what is under its nozzle there is no joint to speak of but the shroud round the engine, from the tank over
        /// it to what is under it, as wide as they are. That width; 0 where this node of this part is no such place.
        /// </summary>
        static float Shroud(Part engine, AttachNode node, Part under)
        {
            if (engine == null || node == null) return 0f;
            ModuleEngines e = engine.FindModuleImplementing<ModuleEngines>();
            if (e == null || e.thrustTransforms == null || e.thrustTransforms.Count == 0 || e.thrustTransforms[0] == null) return 0f;
            Transform t = engine.partTransform != null ? engine.partTransform : engine.transform;
            if (Vector3.Dot(t.TransformDirection(node.orientation).normalized, e.thrustTransforms[0].forward) < 0.7f) return 0f;
            float over = Narrow(engine);
            for (int i = 0; i < engine.attachNodes.Count; i++)
            {
                AttachNode n = engine.attachNodes[i];
                if (n == null || n == node || n.attachedPart == null || n.nodeType != AttachNode.NodeType.Stack) continue;
                if (Vector3.Dot(n.orientation.normalized, node.orientation.normalized) < -0.7f) over = Mathf.Max(over, Narrow(n.attachedPart));
            }
            return Mathf.Min(over, Narrow(under));
        }

        /// <summary>How a body is joined to the one it hangs from, and whether it is a length of tube itself.</summary>
        static void Joined(Link l)
        {
            Part p = l.part;
            float narrow = Narrow(p);
            // (which of its ends are open to a neighbour: the two that face away from each other make it a tube)
            AttachNode a = null, b = null;
            for (int i = 0; i < p.attachNodes.Count; i++)
            {
                AttachNode n = p.attachNodes[i];
                if (n == null || n.nodeType != AttachNode.NodeType.Stack) continue;
                for (int k = i + 1; k < p.attachNodes.Count; k++)
                {
                    AttachNode o = p.attachNodes[k];
                    if (o == null || o.nodeType != AttachNode.NodeType.Stack) continue;
                    if (Vector3.Dot(n.orientation.normalized, o.orientation.normalized) > -0.95f) continue;
                    if (a == null || (n.position - o.position).sqrMagnitude > (a.position - b.position).sqrMagnitude) { a = n; b = o; }
                }
            }
            if (a != null)
            {
                Vector3 along = a.position - b.position;
                l.length = along.magnitude;
                l.bore = Mathf.Min(Mathf.Max(Across(a.size), Across(b.size)), narrow);
                l.tube = l.length > 0.6f * l.bore && l.length > 0.5f;
            }
            Part up = p.parent;
            if (up == null) return;
            AttachNode mine = p.FindAttachNodeByPart(up), theirs = up.FindAttachNodeByPart(p);
            l.stack = p.attachMode == AttachModes.STACK && (mine != null || theirs != null);
            float wide = l.stack ? Mathf.Min(narrow, Narrow(up)) : narrow;
            if (l.stack)
            {
                if (mine != null) wide = Mathf.Min(wide, Across(mine.size));
                if (theirs != null) wide = Mathf.Min(wide, Across(theirs.size));
                wide = Mathf.Max(wide, Mathf.Max(Shroud(up, theirs, p), Shroud(p, mine, up)));
            }
            l.wide = wide;
            l.moves = p.isRobotic() || up.isRobotic() || p.FindModuleImplementing<ModuleGrappleNode>() != null || up.FindModuleImplementing<ModuleGrappleNode>() != null;
        }

        /// <summary>Where everything is, in the root's axes.</summary>
        void Look()
        {
            Transform r = rootSeen.transform;
            Quaternion back = Quaternion.Inverse(r.rotation);
            Vector3 o = r.position;
            foreach (Link l in links)
            {
                l.side = Seen(l.part, back);
                for (int i = 0; i < l.light.Count; i++) l.side += Seen(l.light[i], back);
                Part p = l.part;
                Transform t = p.partTransform != null ? p.partTransform : p.transform;
                Vector3 at = t.position;
                Quaternion turned = t.rotation;
                l.q = back * turned;
                l.c = back * (p.rb.worldCenterOfMass - o);
                l.own = p.rb.inertiaTensor;
                l.ownQ = back * (p.rb.rotation * p.rb.inertiaTensorRotation);
                Vector3 place = back * (at - o);
                l.drag = place + l.q * p.CoPOffset;
                l.lift = place + l.q * p.CoLOffset;
                if (l.tube)
                {
                    AttachNode a = null, b = null;
                    Ends(p, ref a, ref b);
                    if (a != null) { l.mid = place + l.q * (0.5f * (a.position + b.position)); l.axis = l.q * (a.position - b.position).normalized; }
                    else l.tube = false;
                }
                if (p.parent == null) { l.at = l.c; l.way = l.q * Vector3.up; continue; }
                AttachNode mine = p.FindAttachNodeByPart(p.parent), theirs = p.parent.FindAttachNodeByPart(p);
                if (l.stack && mine != null) { l.at = place + l.q * mine.position; l.way = -(l.q * mine.orientation.normalized); }
                else if (l.stack && theirs != null)
                {
                    Transform u = p.parent.partTransform != null ? p.parent.partTransform : p.parent.transform;
                    l.at = back * (u.TransformPoint(theirs.position) - o); l.way = back * u.TransformDirection(theirs.orientation).normalized;
                }
                else
                {
                    l.at = p.srfAttachNode != null ? place + l.q * p.srfAttachNode.position : place;
                    Vector3 off = l.c - l.at;
                    l.way = off.sqrMagnitude > 1e-6f ? off.normalized : l.q * Vector3.up;
                }
            }
            seen = Vector3.zero;
            foreach (Link l in links) seen += l.side;
            // (parts beside one another hide one another from the wind: no more than two thirds of the box the craft fills)
            Vector3 lo = Vector3.zero, hi = Vector3.zero;
            foreach (Link l in links)
            {
                Vector3 at = Quaternion.Inverse(rootSeen.transform.rotation) * (l.part.transform.position - rootSeen.transform.position);
                float half = 0.5f * Mathf.Sqrt(Mathf.Max(0.01f, Mathf.Min(l.side.x, Mathf.Min(l.side.y, l.side.z))));
                lo = Vector3.Min(lo, at - Vector3.one * half); hi = Vector3.Max(hi, at + Vector3.one * half);
            }
            Vector3 box = hi - lo;
            seen = Vector3.Min(seen, 0.66f * new Vector3(box.y * box.z, box.z * box.x, box.x * box.y));
            reach = 0f;
            foreach (Link l in links) reach = Mathf.Max(reach, (l.c - middle).magnitude);
            Struts();
            Built();
            sinceLook = 0;
        }

        /// <summary>
        /// What each joint and each wall takes: by how wide it is, and no less than what a craft like this is built for (see LeastG). What is
        /// on each side of it counts, the lighter side: what a joint carries is what the one side needs to be taken along with the other.
        /// </summary>
        void Built()
        {
            const float g = 9.81f;
            float all = 0f, wings = 0f;
            Vector3 masses = Vector3.zero, winged = Vector3.zero;
            foreach (Link l in links)
            {
                l.mass = Mathf.Max(1e-4f, Mathf.Max(l.least, (float)l.part.physicsMass));
                l.masses = l.mass * l.c;
                l.wings = l.wing;
                l.winged = l.wing * l.c;
                l.push = l.thrust;
                all += l.mass; masses += l.masses; wings += l.wings; winged += l.winged;
            }
            for (int k = links.Count - 1; k > 0; k--)
            {
                Link l = links[k];
                if (l.up < 0) continue;
                Link u = links[l.up];
                u.mass += l.mass; u.masses += l.masses; u.wings += l.wings; u.winged += l.winged; u.push += l.push;
            }
            // (how many g its wings could pull: what has wings enough to fly on, one square metre to the tonne and more, is built for that; a
            // rocket with fins, a tenth of that, is not, nor a shuttle on its tank, four tenths)
            float flies = Mathf.Clamp01((wings / Mathf.Max(all, 0.01f) - 0.5f) / 0.5f);
            float pulls = flies * Mathf.Min(PlaneG, WingTakes * wings / Mathf.Max(all * g, 0.1f));
            foreach (Link l in links)
            {
                if (l.up >= 0)
                {
                    float beyond = (l.masses - l.mass * l.at).magnitude, d = Mathf.Max(0.2f, l.wide);
                    l.takesBend = BendStack * d * d * d;
                    l.takesPull = PullStack * d * d;
                    if (l.stack)
                    {
                        float lighter = Mathf.Min(beyond, (masses - l.masses - (all - l.mass) * l.at).magnitude);
                        float tail = Mathf.Min((l.winged - l.wings * l.at).magnitude, (winged - l.winged - (wings - l.wings) * l.at).magnitude);
                        l.takesBend = Mathf.Max(l.takesBend, Mathf.Max(LeastG * g * lighter, pulls * g * lighter + flies * WingTakes * tail));
                        l.takesPull = Mathf.Max(l.takesPull, Mathf.Max(PullG * g * Mathf.Min(l.mass, all - l.mass), 3f * l.thrust));
                    }
                    else
                    {
                        l.takesBend = Mathf.Max(l.takesBend, SideG * g * beyond + 3f * l.push * Mathf.Max((l.c - l.at).magnitude, 0.3f))
                                      + WingTakes * (l.winged - l.wings * l.at).magnitude + 0.5f * SideQ * l.size * l.size * l.size;
                        l.takesPull = Mathf.Max(l.takesPull, SideG * g * l.mass + 3f * l.push) + WingTakes * l.wings + SideQ * l.size * l.size;
                        l.takesBend = Mathf.Max(l.takesBend, SideBend);
                        l.takesPull = Mathf.Max(l.takesPull, SidePull);
                    }
                    l.takesBend = (l.takesBend * (1f + l.autos) + l.strutBend) * l.luck;
                    l.takesPull = (l.takesPull * (1f + l.autos) + l.strutPull) * l.luck;
                }
                if (l.tube)
                {
                    // (cut across its middle: what is beyond that on the side toward its top, and all the rest)
                    float d = Mathf.Max(0.2f, l.bore), ownM = l.mass, ownW = l.wings;
                    Vector3 ownMs = l.masses, ownWs = l.winged;
                    float m = 0f, w = 0f;
                    Vector3 ms = Vector3.zero, ws = Vector3.zero;
                    foreach (int k in l.kids)
                    {
                        Link kid = links[k];
                        ownM -= kid.mass; ownMs -= kid.masses; ownW -= kid.wings; ownWs -= kid.winged;
                        if (Vector3.Dot(kid.at - l.mid, l.axis) <= 0f) continue;
                        m += kid.mass; ms += kid.masses; w += kid.wings; ws += kid.winged;
                    }
                    if (l.up >= 0 && Vector3.Dot(l.at - l.mid, l.axis) > 0f) { m += all - l.mass; ms += masses - l.masses; w += wings - l.wings; ws += winged - l.winged; }
                    m += 0.5f * ownM; ms += 0.5f * ownM * (l.mid + 0.25f * l.length * l.axis);
                    w += 0.5f * ownW; ws += 0.5f * ownWs;
                    float lighter = Mathf.Min((ms - m * l.mid).magnitude, (masses - ms - (all - m) * l.mid).magnitude);
                    float tail = Mathf.Min((ws - w * l.mid).magnitude, (winged - ws - (wings - w) * l.mid).magnitude);
                    float filled = Filled(l.part), wall = Mathf.Lerp(WallEmpty, WallFull, filled) * (2f - l.luck);
                    l.wallTakesBend = wall * Mathf.Max(BendStack * d * d * d, Mathf.Max(LeastG * g * lighter, pulls * g * lighter + flies * WingTakes * tail)) * (1f + l.wallAutos) + l.wallStrut;
                    l.wallTakesPull = wall * Mathf.Max(PullStack * d * d, PullG * g * Mathf.Min(m, all - m)) * (1f + l.wallAutos);
                }
            }
        }

        /// <summary>
        /// What the struts add: a strut from one part to another carries with every joint on the way from the one to the other, and with the
        /// walls of the parts between, so much along itself, and that much times how far it passes from the joint against its being bent.
        /// (An autostrut has no place of its own: each adds a share of what the joint takes, twice as much at the most.)
        /// </summary>
        void Struts()
        {
            foreach (Link l in links) l.strutBend = l.strutPull = l.wallStrut = l.autos = l.wallAutos = 0f;
            Transform r = rootSeen.transform;
            Quaternion back = Quaternion.Inverse(r.rotation);
            Part heaviest = null;
            float most = -1f;
            foreach (Link l in links) { float m = (float)l.part.physicsMass; if (m > most) { most = m; heaviest = l.part; } }
            for (int i = 0; i < vessel.parts.Count; i++)
            {
                Part p = vessel.parts[i];
                if (p == null) continue;
                Part to = null;
                bool auto = false;
                Vector3 from = Vector3.zero, along = Vector3.up;
                if (p is CompoundPart strut)
                {
                    if (strut.attachState != CompoundPart.AttachState.Attached || strut.target == null || p.Modules.Contains("CModuleFuelLine")) continue;
                    to = strut.target;
                    from = back * (p.transform.position - r.position);
                    along = back * (p.transform.TransformPoint(strut.targetPosition) - r.position) - from;
                    if (along.sqrMagnitude < 1e-4f) continue;
                    along.Normalize();
                }
                else if (p.autoStrutMode != Part.AutoStrutMode.Off)
                {
                    auto = true;
                    Part.AutoStrutMode how = p.autoStrutMode;
                    to = how == Part.AutoStrutMode.Root || how == Part.AutoStrutMode.ForceRoot ? vessel.rootPart
                       : how == Part.AutoStrutMode.Grandparent || how == Part.AutoStrutMode.ForceGrandparent ? (p.parent != null ? p.parent.parent : null) : heaviest;
                }
                if (to == null || to.vessel != vessel) continue;
                int a = PlaceOf(p), b = PlaceOf(to);
                if (a < 0 || b < 0 || a == b) continue;
                // (the bodies are listed from the root outwards: of two, the one further down the list is the one to go up from)
                int cameA = -1, cameB = -1;
                while (a != b)
                {
                    int k = Mathf.Max(a, b);
                    Link l = links[k];
                    if (l.up < 0) break;
                    int came = k == a ? cameA : cameB;
                    if (auto)
                    {
                        l.autos = Mathf.Min(1f, l.autos + AutoTakes);
                        if (came >= 0) l.wallAutos = Mathf.Min(1f, l.wallAutos + AutoTakes);
                    }
                    else
                    {
                        l.strutBend += Vector3.Cross(l.at - from, along).magnitude * StrutTakes;
                        l.strutPull += StrutTakes;
                        if (came >= 0) l.wallStrut += Vector3.Cross(l.mid - from, along).magnitude * StrutTakes;
                    }
                    if (k == a) { cameA = a; a = l.up; } else { cameB = b; b = l.up; }
                }
            }
        }

        /// <summary>How full a tank is, by weight, 0 to 1 (0 for what holds nothing that weighs).</summary>
        static float Filled(Part p)
        {
            double has = 0.0, most = 0.0;
            for (int i = 0; p.Resources != null && i < p.Resources.Count; i++)
            {
                PartResource r = p.Resources[i];
                if (r == null || r.info == null) continue;
                has += r.amount * r.info.density; most += r.maxAmount * r.info.density;
            }
            return most > 1e-4 ? Mathf.Clamp01((float)(has / most)) : 0f;
        }

        /// <summary>
        /// How much of a part a wind blows on from each of the root's three axes, m²: by the game's own figures for its six sides, what its
        /// neighbours cover left out; nothing of one inside a fairing or a cargo bay.
        /// </summary>
        static Vector3 Seen(Part p, Quaternion back)
        {
            if (p == null || p.ShieldedFromAirstream) return Vector3.zero;
            Vector3 a;                                 // seen along its own x, y and z
            float[] faces = p.DragCubes != null && !p.DragCubes.None ? p.DragCubes.AreaOccluded : null;
            if (faces != null && faces.Length == 6) a = 0.5f * new Vector3(faces[0] + faces[1], faces[2] + faces[3], faces[4] + faces[5]);
            else { Vector3 s = Size(p); a = new Vector3(s.y * s.z, s.x * s.z, s.x * s.y); }
            Quaternion q = back * (p.partTransform != null ? p.partTransform : p.transform).rotation;
            Vector3 x = q * Vector3.right, y = q * Vector3.up, z = q * Vector3.forward;
            return new Vector3(Mathf.Abs(x.x) * a.x + Mathf.Abs(y.x) * a.y + Mathf.Abs(z.x) * a.z,
                               Mathf.Abs(x.y) * a.x + Mathf.Abs(y.y) * a.y + Mathf.Abs(z.y) * a.z,
                               Mathf.Abs(x.z) * a.x + Mathf.Abs(y.z) * a.y + Mathf.Abs(z.z) * a.z);
        }

        /// <summary>A tube's two ends: the pair of its nodes furthest apart that face away from each other.</summary>
        static void Ends(Part p, ref AttachNode a, ref AttachNode b)
        {
            for (int i = 0; i < p.attachNodes.Count; i++)
            {
                AttachNode n = p.attachNodes[i];
                if (n == null || n.nodeType != AttachNode.NodeType.Stack) continue;
                for (int k = i + 1; k < p.attachNodes.Count; k++)
                {
                    AttachNode o = p.attachNodes[k];
                    if (o == null || o.nodeType != AttachNode.NodeType.Stack) continue;
                    if (Vector3.Dot(n.orientation.normalized, o.orientation.normalized) > -0.95f) continue;
                    if (a == null || (n.position - o.position).sqrMagnitude > (a.position - b.position).sqrMagnitude) { a = n; b = o; }
                }
            }
        }

        /// <summary>
        /// One step: what pushes on each part gathered (called after every part's own work of the step and before the game hands the forces
        /// to the physics, which empties them), and what goes through each joint worked out. False where there is nothing to go by.
        /// </summary>
        public bool Reckon(float dt)
        {
            Vessel v = vessel;
            if (partsSeen != v.parts.Count || rootSeen != v.rootPart) { List(); sinceLook = 1000; }
            int n = links.Count;
            if (n < 2 || rootSeen == null || rootSeen.rb == null) return false;
            foreach (Link l in links) if (l.part == null || l.part.rb == null) { partsSeen = -1; return false; }
            if (++sinceLook > 12) Look();
            Transform rt = rootSeen.transform;
            Quaternion back = Quaternion.Inverse(rt.rotation);
            Vector3 o = rt.position;

            // ---- what pushes on each
            mass = 0f;
            Vector3 c = Vector3.zero, sum = Vector3.zero;
            for (int k = 0; k < n; k++)
            {
                Link l = links[k];
                Part p = l.part;
                l.m = Mathf.Max(1e-4f, Mathf.Max(l.least, (float)p.physicsMass));
                Vector3 f = back * (Vector3)p.force;
                l.t = back * (Vector3)p.torque;
                List<Part.ForceHolder> forces = p.forces;
                for (int i = 0; i < forces.Count; i++)
                {
                    Vector3 one = back * (Vector3)forces[i].force, at = back * ((Vector3)forces[i].pos - o);
                    f += one;
                    l.t += Vector3.Cross(at - l.c, one);
                }
                if (p.dynamicPressurekPa > 0.0 || p.submergedDynamicPressurekPa > 0.0)
                {
                    if (p.dragScalar > 0f)
                    {
                        Vector3 one = back * (p.dragVectorDir * -p.dragScalar);
                        f += one;
                        l.t += Vector3.Cross(l.drag - l.c, one);
                    }
                    if (!p.hasLiftModule && p.bodyLiftScalar != 0f)
                    {
                        Vector3 one = l.q * p.bodyLiftLocalVector;
                        f += one;
                        l.t += Vector3.Cross(l.lift - l.c, one);
                    }
                }
                // (the parts with no body of their own: the game has their drag push at the middle of the body they are on)
                for (int i = 0; i < l.light.Count; i++)
                {
                    Part s = l.light[i];
                    if (s == null || !(s.dynamicPressurekPa > 0.0)) continue;
                    if (s.dragScalar > 0f) f += back * (s.dragVectorDir * -s.dragScalar);
                    if (!s.hasLiftModule && s.bodyLiftScalar != 0f && s.partTransform != null) f += back * s.partTransform.TransformDirection(s.bodyLiftLocalVector);
                }
                l.f = f;
                mass += l.m;
                c += l.c * l.m;
                sum += f;
            }
            c /= mass;
            middle = c;

            // ---- whether that is all that pushes: how the craft sped up over the last step, against what was worked out for it
            measured = back * (Vector3)v.perturbation_immediate;
            expected = gains;
            float off = (measured - expected).magnitude;
            known = off < 1.5f + 0.25f * Mathf.Max(measured.magnitude, expected.magnitude);
            knownFor = known ? knownFor + dt : 0f;
            gains = sum / mass;

            // ---- how each stiff piece of it speeds up, and how its turning changes (one piece, but for a craft with joints that move)
            Vector3 w = back * (v.ReferenceTransform.rotation * v.angularVelocity);
            for (int k = 0; k < groups.Count; k++) { Group g = groups[k]; g.m = 0f; g.c = g.f = g.turn = Vector3.zero; g.I = new Mat3(); }
            for (int k = 0; k < n; k++) { Link l = links[k]; Group g = groups[l.group]; g.m += l.m; g.c += l.c * l.m; g.f += l.f; }
            for (int k = 0; k < groups.Count; k++) { Group g = groups[k]; g.c /= g.m; g.a = g.f / g.m; }
            for (int k = 0; k < n; k++)
            {
                Link l = links[k];
                Group g = groups[l.group];
                Vector3 r = l.c - g.c;
                g.I.AddPoint(l.m, r);
                g.I.AddTurned(l.ownQ, l.own);
                g.turn += l.t + Vector3.Cross(r, l.f);
            }
            for (int k = 0; k < groups.Count; k++) { Group g = groups[k]; g.e = g.I.Inverse().Mul(g.turn - Vector3.Cross(w, g.I.Mul(w))); }
            turning = groups[0].e;
            badly = Badly(back, w);

            // ---- what each leaves for its neighbours, added up from the far ends inwards
            for (int k = 0; k < n; k++)
            {
                Link l = links[k];
                Group g = groups[l.group];
                Vector3 r = l.c - g.c;
                l.R = l.f - l.m * (g.a + Vector3.Cross(g.e, r) + Vector3.Cross(w, Vector3.Cross(w, r)));
                l.Q = l.t - Turned(l, g.e) - Vector3.Cross(w, Turned(l, w));
                l.F = l.R;
                l.M = l.Q + Vector3.Cross(l.c - c, l.R);
            }
            for (int k = n - 1; k > 0; k--)
            {
                Link l = links[k];
                if (l.up < 0 || l.moves) continue;
                Link u = links[l.up];
                u.F += l.F;
                u.M += l.M;
            }

            // ---- what goes through each joint and each wall, and how much of what they take that is
            worst = 0f;
            for (int k = 0; k < n; k++)
            {
                Link l = links[k];
                if (l.up >= 0)
                {
                    Vector3 m = l.M - Vector3.Cross(l.at - c, l.F);
                    l.pull = Vector3.Dot(l.F, l.way);
                    l.shear = (l.F - l.way * l.pull).magnitude;
                    l.twist = Vector3.Dot(m, l.way);
                    l.bendWay = m - l.way * l.twist;
                    l.twist = Mathf.Abs(l.twist);
                    l.bend = l.bendWay.magnitude;
                    l.load = l.moves ? 0f : Share(l);
                    worst = Mathf.Max(worst, l.load);
                }
                if (l.tube) { Walls(k, c); worst = Mathf.Max(worst, l.wall); }
            }
            return true;
        }

        /// <summary>
        /// A step in which the game leaves the air out of a craft it has just moved (Vessel.IgnoreSpeed: twenty steps of it): what its
        /// wings said pushes on it is only heaped up meanwhile, never applied, and nothing worked out from that is so.
        /// </summary>
        public void Unknown() { known = false; knownFor = 0f; badly = wind = worst = 0f; foreach (Link l in links) l.over = l.wallOver = 0f; }

        /// <summary>How badly it is being flown, 0 to 1: see WindFrom.</summary>
        float Badly(Quaternion back, Vector3 w)
        {
            Vector3 way = back * (Vector3)vessel.srf_velocity;
            float speed = way.magnitude;
            wind = 0f;
            if (speed > 1f)
            {
                // (how far off its way it points: from the way the wind sees least of it, whichever way that is, so that it does not matter
                // which part it is controlled from; and a craft as wide as it is long is never side on)
                float least = Mathf.Min(seen.x, Mathf.Min(seen.y, seen.z)), most = Mathf.Max(seen.x, Mathf.Max(seen.y, seen.z));
                float along = (seen.y <= least ? way.y : seen.x <= least ? way.x : way.z) / speed;
                wind = (float)vessel.dynamicPressurekPa * Mathf.Sqrt(Mathf.Max(0f, 1f - along * along)) * Mathf.Clamp01(2f * (1f - least / Mathf.Max(most, 0.01f)));
            }
            float blown = (wind - WindFrom) / Mathf.Max(0.1f, WindFull - WindFrom);
            float felt = (gains.magnitude / 9.81f - FeltFrom) / Mathf.Max(0.1f, FeltFull - FeltFrom);
            float spun = (w.sqrMagnitude * reach / 9.81f - SpinFrom) / Mathf.Max(0.1f, SpinFull - SpinFrom);
            return Mathf.Clamp01(Mathf.Max(blown, Mathf.Max(felt, spun)));
        }

        /// <summary>
        /// What has been carrying more than it takes for long enough to go: the furthest past it, a joint or a wall; null if nothing has.
        /// Asked once a step. (Metal bends before it breaks: a load past what it takes has to last a little, the less the further past.)
        /// </summary>
        public Link Goes(float dt, float tough, out bool wall)
        {
            wall = false;
            Link goes = null;
            float most = GoesAfter;
            for (int k = 0; k < links.Count; k++)
            {
                Link l = links[k];
                if (l.up >= 0 && !l.moves)
                {
                    float past = badly * l.load / tough - 1f;
                    l.over = past > 0f ? l.over + past * dt : Mathf.Max(0f, l.over - dt);
                    if (l.over > most) { most = l.over; goes = l; wall = false; }
                }
                if (l.tears)
                {
                    float past = badly * l.wall / tough - 1f;
                    l.wallOver = past > 0f ? l.wallOver + past * dt : Mathf.Max(0f, l.wallOver - dt);
                    if (l.wallOver > most) { most = l.wallOver; goes = l; wall = true; }
                }
            }
            return goes;
        }

        /// <summary>The hardest-loaded joint or wall now, as a share of what it takes, as badly as it is flown (see badly).</summary>
        public float Worst => badly * worst;

        /// <summary>How much of the craft a wind blows on that comes from the way it goes (m²).</summary>
        public float Facing(Vector3 going)
        {
            if (rootSeen == null || going.sqrMagnitude < 1f) return 0f;
            Vector3 w = Quaternion.Inverse(rootSeen.transform.rotation) * going.normalized;
            return Mathf.Abs(w.x) * seen.x + Mathf.Abs(w.y) * seen.y + Mathf.Abs(w.z) * seen.z;
        }

        /// <summary>A place and a way in the root's axes, in the scene's.</summary>
        public Vector3 Place(Vector3 local) => rootSeen.transform.position + rootSeen.transform.rotation * local;
        public Vector3 Way(Vector3 local) => rootSeen.transform.rotation * local;

        /// <summary>
        /// The craft held stiff. What a joint has to carry is handed across it at once: each part is given, with the forces the game is about
        /// to hand to the physics, just what it needs to go along with the craft as one stiff body (what is left over at each part, turned
        /// about). All of these together push and turn nothing, so the craft flies as it did; but its joints have nothing left to carry, and
        /// their springs, which let a tall rocket bend and wobble, nothing to be bent by. (Kerbal Joint Reinforcement does it with more and
        /// stiffer joints, which the physics has to work out one after another; this is the answer they are working toward.)
        /// </summary>
        public void Hold()
        {
            Quaternion turned = rootSeen.transform.rotation;
            for (int k = 0; k < links.Count; k++)
            {
                Link l = links[k];
                if (l.R.sqrMagnitude < 1e-10f && l.Q.sqrMagnitude < 1e-10f) continue;
                l.part.force -= (Vector3d)(turned * l.R);
                l.part.torque -= (Vector3d)(turned * l.Q);
            }
        }

        /// <summary>A body's own turning by its own axes: how hard it is to turn, times that turning.</summary>
        static Vector3 Turned(Link l, Vector3 w)
        {
            Vector3 own = Quaternion.Inverse(l.ownQ) * w;
            return l.ownQ * Vector3.Scale(l.own, own);
        }

        /// <summary>How much of what it takes a joint carries. (Tubes end to end buckle by the two together; what is fixed on a side goes by the worse.)</summary>
        static float Share(Link l)
        {
            float bent = l.bend / Mathf.Max(l.takesBend, 0.01f);
            return l.stack ? bent + (Mathf.Abs(l.pull) + 2f * l.shear) / Mathf.Max(l.takesPull, 0.01f)
                           : Mathf.Max(bent, (Mathf.Abs(l.pull) + l.shear) / Mathf.Max(l.takesPull, 0.01f));
        }

        /// <summary>
        /// What the wall of a tube carries at three places along it: all that is on one side of the cut, the tube's own part of it spread
        /// along its length. (The side away from what it hangs from: both sides carry the same, and what hangs on it is known.)
        /// </summary>
        void Walls(int k, Vector3 c)
        {
            Link l = links[k];
            l.wall = 0f;
            float half = 0.5f * l.length;
            float upAt = l.up >= 0 ? Vector3.Dot(l.at - l.mid, l.axis) : float.MinValue;       // where along it what it hangs from is
            for (int i = -1; i <= 1; i++)
            {
                float s = i * 0.25f * l.length;
                Vector3 cut = l.mid + l.axis * s;
                // (the side toward its top, unless what it hangs from is there)
                bool top = upAt <= s;
                float share = Mathf.Clamp01(top ? (half - s) / l.length : (half + s) / l.length);
                Vector3 F = l.R * share;
                Vector3 centre = l.mid + l.axis * (top ? 0.5f * (half + s) : 0.5f * (s - half));
                Vector3 M = (l.Q + Vector3.Cross(l.c - l.mid, l.R)) * share + Vector3.Cross(centre - c, F);
                for (int j = 0; j < l.kids.Count; j++)
                {
                    Link kid = links[l.kids[j]];
                    float at = Vector3.Dot(kid.at - l.mid, l.axis);
                    if (at > s != top) continue;
                    F += kid.F;
                    M += kid.M;
                }
                Vector3 m = M - Vector3.Cross(cut - c, F);
                m -= l.axis * Vector3.Dot(m, l.axis);
                float bend = m.magnitude, pull = Vector3.Dot(F, l.axis) * (top ? 1f : -1f);
                float took = bend / Mathf.Max(l.wallTakesBend, 0.01f) + Mathf.Abs(pull) / Mathf.Max(l.wallTakesPull, 0.01f);
                if (took <= l.wall) continue;
                l.wall = took; l.wallBend = bend; l.wallPull = pull; l.wallAt = s; l.wallWay = m; l.wallTop = top;
            }
        }

#if DEV
        /// <summary>(development build) The hardest each joint and wall has been loaded since last cleared.</summary>
        public void Peaks(float now)
        {
            float q = (float)vessel.dynamicPressurekPa;
            foreach (Link l in links)
            {
                if (l.load > l.peak) { l.peak = l.load; l.peakAt = now; l.peakBend = l.bend; l.peakPull = l.pull; l.peakShear = l.shear; l.peakTwist = l.twist; l.peakQ = q; }
                if (l.tube && l.wall > l.wallPeak) { l.wallPeak = l.wall; l.wallPeakAt = now; l.wallPeakBend = l.wallBend; l.wallPeakPlace = l.wallAt; }
            }
        }

        /// <summary>(development build) All of it as it stands, a line for each body, for working out the strengths elsewhere.</summary>
        public string All()
        {
            var say = new System.Text.StringBuilder();
            var c = System.Globalization.CultureInfo.InvariantCulture;
            Func<Vector3, string> V = x => x.x.ToString("G5", c) + " " + x.y.ToString("G5", c) + " " + x.z.ToString("G5", c);
            foreach (Link l in links)
                say.Append(string.Join("|", new[] { l.part.partInfo.name, l.up.ToString(), l.stack ? "1" : "0", l.moves ? "1" : "0", l.tube ? "1" : "0",
                    string.Join(" ", new[] { l.wide, l.bore, l.length, l.m, l.wing, l.thrust, l.size, l.mass, l.wings, l.push }.Select(x => x.ToString("G5", c)).ToArray()),
                    string.Join(" ", new[] { l.pull, l.shear, l.bend, l.twist, l.wallBend, l.wallPull, l.wallAt, l.load, l.wall, l.takesBend, l.takesPull, l.wallTakesBend, l.wallTakesPull }.Select(x => x.ToString("G5", c)).ToArray()),
                    V(l.c), V(l.at), V(l.way), V(l.f), V(l.F), V(l.M), V(l.side), l.luck.ToString("G4", c) })).Append('\n');
            return say.ToString();
        }

        public void Forget() { foreach (Link l in links) { l.peak = l.wallPeak = 0f; } }
#endif
    }
}
