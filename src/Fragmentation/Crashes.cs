using System;
using System.Collections.Generic;
using KSP.Localization;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Fragmentation
{
    /// <summary>A craft that this mod is watching because it may hit something.</summary>
    public sealed class Wreck
    {
        public Vessel vessel;
        public readonly Body body = new Body();
        public readonly List<Hits> hits = new List<Hits>();
        public int partsSeen = -1;
        public float riskUntil, touched = -100f, since, calmSince;
        public bool inContact, calm;
        public bool wrecked;                 // hurt by a blow or by being dragged, or a piece come off a craft that was: it no longer bounds or rolls (see Blow, Slide)
        public float lastGround = -100f;     // when it last touched the ground (Time.fixedTime)
        public float slid, fastest, hardest;
        public Vector3 dustAt, dustNormal, dustGoing;
        public float dustSpeed, dustSize;
        public bool dustPaved;
        // ---- what the ground under it is (since 0.3.0: see Ground.KindAt), looked up twice a second
        public Ground.Feel feel = Ground.Soft;
        public float feelAt = -10f;
        // ---- (since 2026-11-23) the dust it raises in the colour of the ground under it (see Ground.Dust), looked at as the ground is
        public bool dustKnown;
        public float dustShade, dustWarm;
        public string name = "";
        // ---- its fire, after a tank went up on it: where (on which part, in that part's axes), how big, and until when
        public Part firePart;
        public Vector3 fireLocal;
        public float fireUntil, fireBig, fireBegan;
        // ---- where it first touched anything (a place on the planet), for saying how far it went from there
        public bool firstKnown;
        public double firstLat, firstLon;
        // ---- (since 0.4.0) the game's own ranges for it, while its own are widened (see Crashes.Reach)
        public VesselRanges rangesWas;
    }

    /// <summary>A tank split open: what is in it comes out for a moment before the rest goes up.</summary>
    public sealed class Leak
    {
        public Hits h;
        public Wreck wreck;
        public Vector3 local, dir;           // where the hole is and which way it faces, in the part's own axes
        public float began, until;
        public bool lit;
        public bool pools;                   // (since 2026-11-30) whether what has run out and lies on the ground goes on burning there, if it is lit: see Breathes
        public float flow;                   // tonnes a second, last step
        public double had;                   // kilograms of propellant when it split
        public int tint;                     // the fire's colours, as the explosions mod has them: 0 fuel, 1 solid propellant, 2 monopropellant
        public float shade = 0.06f, warm = 0.35f;     // its smoke where it burns: how light, how brown
        // ---- (0.10.0) torn open in flight (see Crashes.Opened): what does not catch streams out behind it as a white mist
        public bool aloft;
        public float empties = 2.5f;         // seconds for all but a third of it to run out
        public float wide = 0.2f;            // half the width of what comes out, metres
        // ---- (0.11.0) what a flame lights somewhere along it (see CatchAlong): when the fire is back at the hole (0: not lit, under 0: never), since when it runs, how old what it lit there was, and when last looked for
        public float back, from, at, looked;
        public bool told;
    }

    /// <summary>(0.10.0) What was in the end of a tank that went with the part beside it (see Stump): it pours out of that end, or what is left of it does.</summary>
    public sealed class Pouring
    {
        public Part on;                      // the part the torn end is on
        public Vector3 local;                // where it comes out, in that part's axes
        public float left, empties, flow, wide;       // kilograms; seconds; kilograms a second, last step; metres
        public int id;
    }

    /// <summary>
    /// The crashes themselves. Every step of the physics:
    ///
    /// * **Who may crash.** A craft going faster than its weakest part can take, near enough to the ground (or to another
    ///   craft) to reach it within a second or so, is armed: the crash tolerance of each of its parts is raised past
    ///   anything the game could measure, so that the game no longer destroys a part the instant it is touched, and each
    ///   part reports what it touches (see Hits). Its parts' skins are cut into panels meanwhile (see HullPlan). A craft
    ///   that has come to rest, or is out of reach of anything, is given its tolerances back. Over the sea likewise (since 0.3.0): see Water.
    /// * **A blow.** As much of the craft's energy goes into the ground at a part as half the mass a push there has to
    ///   move (less than the whole, at the end of a long craft, which turns as it is stopped) times the square of the speed
    ///   into the ground, beyond what the part takes unharmed. A part's structure takes so much before it is crushed right
    ///   through (its dry mass times the square of a few times its crash tolerance): a blow crushes it that share of its
    ///   length, at the end that hit (see Hull: folded up, the panels flattened right down torn off), and a small one dents
    ///   it. If it holds, the craft's going into the ground is stopped there; if not, it goes on, slower, for the next part.
    ///   The craft is pushed as one rigid body (see Body).
    /// * **The slide.** A craft on the ground moving along it is slowed by friction and, on soil, by ploughing, which grows
    ///   with speed and with how deep each part has dug in (it digs deeper the further it slides, and sits down in the
    ///   ground), and a round part rolling over soil is held back as a wheel in mud is; on paving the friction grows as the
    ///   skin is torn, torn metal gouging. The drag's work tears the touching part's underside away from below (see Hull):
    ///   a tank sliding on its side loses its bottom first and keeps its top, and sheds shreds and bits behind it.
    /// * **What becomes of a part.** A tank torn open leaks for a moment, and if it catches, what is in it goes up, the
    ///   game's own explosion (the Volumetric Explosions mod makes it from what was in it), blowing the skin near the
    ///   tear away and leaving the rest, blackened, its edges bent back; the fire then goes on with the wreck. A part torn
    ///   right through comes apart in two; one that has lost the skin that held it to the next part comes away from it;
    ///   one with almost nothing left goes altogether. Coming apart where the parts are joined is otherwise rare.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public sealed partial class Crashes : MonoBehaviour
    {
        public static Crashes Instance;
        readonly Dictionary<Vessel, Wreck> wrecks = new Dictionary<Vessel, Wreck>();
        readonly List<Wreck> stepping = new List<Wreck>();
        readonly List<Hits> touching = new List<Hits>();
        readonly List<Leak> leaks = new List<Leak>();
        readonly Dictionary<Vessel, float> tolerances = new Dictionary<Vessel, float>();
        readonly Dictionary<Vessel, float> sizes = new Dictionary<Vessel, float>();
        float sizesAt;
        static readonly Dictionary<Collider, Hits> owners = new Dictionary<Collider, Hits>();
        static readonly Dictionary<Collider, bool> paving = new Dictionary<Collider, bool>();
        bool hooked, complained, noMovers, noTrails, noBurst, breaking, holing;
        float slowFrames = 0.02f;                      // how long the frames have lately been taking, seconds (see Spawn)
        public static string Report = "", Why = "";
        public static bool TestOff;                    // (development build: the mod stood aside, to compare with the game's own crashes, without touching the player's settings)
        public static int Broken, TornAway, Split, Made, Burst, CrewKilled;

        // ---- the figures the crashes are worked out by (see the wiki's Research page). Fields, so that the development build can try others.
        public static float Restitution = 0.12f;      // how much of its speed into the ground a craft keeps, bouncing off
        public static float Toughness = 6f;           // a part's structure takes, before it is crushed through, the energy of its own dry mass at this many times its crash tolerance (times the setting)
        public static float Bite = 0.45f, BitePaved = 0.25f;               // the ground's grip in a blow: speed along it lost for each unit of speed into it stopped
        public static float Friction = 0.5f, FrictionPaved = 0.35f;        // sliding friction on soil and on paving (the latter growing to Gouge as the skin is torn)
        public static float Gouge = 0.9f;              // torn metal dragged along paving: the friction of a skin torn all over
        public static float Plough = 0.18f, PloughPaved = 0.04f;           // and what ploughing adds, per metre a second of speed (on soil, growing as it digs in: see Dig)
        public static float Dig = 0.18f;               // metres: dug in this deep, a part ploughs twice as hard as at the surface
        public static float Scoop = 2.6f;              // a skin torn open scoops the earth up: ploughing this many times harder (its full share once two fifths of it is gone)
        public static float Anchor = 1.4f;             // and torn and dug in, its jagged metal holds in the earth: friction up by this share of itself
        public static float Rolling = 0.15f;           // a round part rolling over soil: held back by this much of its weight (more as it sinks in)
        public static float GrindSoil = 0.025f, GrindPaved = 0.03f;        // of the work the drag does, the share that tears at the skin that touches
        public static float SkinShare = 0.6f;          // grinding a part's whole skin away takes this share of what crushing it right through would
        public static float GrazeFriction = 0.5f;      // metal dragged along metal: the share of the push between them that tears at them
        // (a round tank struck side-on: the mean force it is flattened by, as a share of the force it folds up by end-on, empty and full. See Capacity(h, way))
        public static float LatEmpty = 0.3f, LatFull = 0.7f;
        // (and never weaker side-on than this share of end-on, however long and thin the tank: its rings and its domes still hold its
        // round. The stock FL-T800 empty comes to a tenth by LatEmpty, so this floors only what is longer and thinner than that)
        public static float SideLeast = 0.1f;
        // ---- a part with no skin to tear (an engine: steel, its meshes whole)
        public static float FrictionSteel = 0.7f, GougeSteel = 1.2f;       // dragged along paving: its friction whole, and broken (jagged steel gouging the paving)
        public static float CatchPaved = 0.35f;        // and what its catching on the paving as it tumbles adds, per metre a second of speed
        public static float WearPaved = 0.4f, WearSoil = 0.3f;             // of the work the drag does on it, the share that breaks it up
        // (each of 0.2.2's rules for wrecks by itself, so that the development build can stand one aside and see what it does)
        public static bool HoldWrecks = true, BrakeRolling = true, GripStrikes = true, BridgeHops = true, TellLawn = true;
        public static float RollPlough = 0.35f;        // a wreck rolling or tumbling over soil ploughs this share of what one dragged through it does
        public static float SpinLost = 0.3f;           // and a wreck loses this share of its turning at each blow (shared among the parts that strike together)
        public static float Vault = 0.1f;              // a blow throws a craft up off the ground by no more than this share of the blow's speed (what struck gives way)
        public static int TestGround = -1;             // (development build: every ground that is not paving taken as this kind, Ground.Kind; -1 as the biome has it)
        // ---- (since 0.5.0) cabins: the parts the crew sit in (see Structure, CabinBroken)
        public static float CabinTolerance = 14f;     // a cabin's structure is reckoned at no more than a capsule's crash tolerance (the Mk1 pod's)
        public static float CabinCrush = 0.25f;       // a crewed cabin crushed in by this share of its length is broken open
        public static float CabinLeft = 0.6f;         // and one with less than this share of its shell left (torn off, ground away, blown off)

        /// <summary>
        /// (Since 0.5.0.) The crash tolerance a part's structure is reckoned by: the game's own, but for a cabin (a part with seats in it) no more
        /// than a capsule's. The game gives an aeroplane's cockpit 40 to 50 m/s (the Mk1-3 pod 20) so that a hard landing does not lose the crew;
        /// what a part takes before it is crushed through goes as the square of it (see Capacity), so a cockpit was 8 to 13 times harder to crush
        /// than a pod of its weight (the Mk1 Cockpit 35,000 kJ, an FL-T400 tank 160): it came out of every crash whole, its crew alive, the rest of
        /// the craft in pieces round it. A capsule built to come down on land at the end of a parachute takes 14 m/s (the Mk1 pod's own).
        /// </summary>
        public static float Structure(Part p, float tolerance)
        {
            if (p == null || p.CrewCapacity <= 0 || Frag.Cabins == null || !Frag.Cabins) return tolerance;
            return Mathf.Min(tolerance, CabinTolerance);
        }

        /// <summary>(Since 0.5.0.) Whether a part has crew in it (as the setting has cabins taken).</summary>
        static bool Crewed(Part p) => p != null && p.protoModuleCrew != null && p.protoModuleCrew.Count > 0 && Frag.Cabins != null && Frag.Cabins;

        /// <summary>
        /// (Since 0.5.0.) Whether a crewed cabin is broken open: crushed in by a quarter of its length, or with less than three fifths of its shell
        /// left. The game kills a crew only with their part (Part.Die: each of them dies, and a new one comes in their place where the game is set
        /// so), so a cabin broken open goes to pieces, its crew with it. Until 0.5.0 a pod ground down to a quarter of its shell, its own fuel
        /// gone up in it, lay on the runway with its kerbal sitting in it unhurt.
        /// </summary>
        static bool CabinBroken(Hits h, Hull hull) => hull != null ? h.crushed >= CabinCrush || hull.Left < CabinLeft : h.damage >= 0.5f;

        /// <summary>(Since 0.5.0.) The crew of a part, by name, for the log.</summary>
        static string Crew(Part p)
        {
            if (p == null || p.protoModuleCrew == null || p.protoModuleCrew.Count == 0) return "";
            var names = new List<string>();
            foreach (ProtoCrewMember c in p.protoModuleCrew) if (c != null) names.Add(c.name);
            return string.Join(", ", names.ToArray());
        }

        /// <summary>(Since 0.3.0.) What the ground is under a wreck: looked up twice a second from the world's biome there (Ground.KindAt).</summary>
        static Ground.Feel FeelFor(Wreck w, Vector3 at, float now)
        {
            if (now - w.feelAt < 0.5f) return w.feel;
            w.feelAt = now;
            if (TestGround >= 0 && TestGround <= (int)Ground.Kind.Regolith) return w.feel = Ground.FeelOf((Ground.Kind)TestGround);
            CelestialBody body = w.vessel != null ? w.vessel.mainBody : FlightGlobals.currentMainBody;
            if (body == null) return w.feel;
            Vector3d world = (Vector3d)at;
            Ground.Kind kind = Ground.KindAt(body, body.GetLatitude(world), body.GetLongitude(world));
            w.feel = Ground.FeelOf(kind);
            // (since 2026-11-23: the dust it raises in the ground's own colour, as the terrain is drawn there; its kind's own where that
            // cannot be read, as on the space centre's lawns)
            w.dustKnown = false;
            if (Marks.ReadColours && Ground.SeenUnder(at, (Vector3)(world - body.position).normalized, body, out Color groundSeen))
            {
                Ground.Dust(Ground.EarthUnder(groundSeen, kind, Marks.TableSoil(body, kind)), out w.dustShade, out w.dustWarm);
                w.dustKnown = true;
            }
            return w.feel;
        }

        void Awake()
        {
            Instance = this;
            Frag.Setup();
            Frag.Page.Panel = Panel;
        }

        void Start()
        {
            Layers.Choose();
            GameEvents.OnCollisionEnhancerHit.Add(Punched);
            GameEvents.onVesselGoOnRails.Add(OnRails);
            // (Everything that names the explosions mod is in Feed, and Feed is not touched unless that mod is there: so
            // this one loads, and works, where it is not.)
            if (!Installed()) Why = "Leaks, fires and dust need Volumetric Explosions";
            else
            {
                try { Feed.Hook(Asked); hooked = true; }
                catch (Exception ex) { Why = "Update Volumetric Explosions (" + ex.GetType().Name + ")"; }
                // ((0.9.0) and a part destroyed by a weapon or heat, as that mod asks: an older one does not, and this throws)
                // ((0.9.0) and each of BD Armory's rounds that strikes a part, as that mod tells it (its Level 10): an older one does not)
                if (hooked) { try { Feed.HookHoled(Holes.Shot); holing = true; } catch (Exception) { Frag.Log("bullet holes need a newer Volumetric Explosions: the one installed does not tell of rounds striking parts"); } }
                if (hooked) { try { Feed.HookBreaking(Struck); breaking = true; } catch (Exception) { Frag.Log("parts destroyed by weapons and heat are left to the explosions mod: the one installed does not ask (it is older than this mod's download)"); } }
            }
            if (Why.Length > 0) Frag.Log(Why);
            if (hooked) StartCoroutine(WarmUp());
            StrainStart();
        }

        /// <summary>
        /// A few seconds into the flight, the explosions mod's first patch of air of the scene is begun and put away out of sight: the first one
        /// takes it half a second and more (measured on 2026-10-09), and begun in a crash it stopped the game for that long at the first blast.
        /// </summary>
        System.Collections.IEnumerator WarmUp()
        {
            float until = Time.time + 30f;
            while (Time.time < until && (!FlightGlobals.ready || FlightGlobals.ActiveVessel == null || FlightGlobals.ActiveVessel.packed)) yield return new WaitForSeconds(0.5f);
            yield return new WaitForSeconds(2f);
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null) yield break;
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            try { Feed.Warm(v.CoM + (Vector3)FlightGlobals.getUpAxis(v.mainBody, v.CoMD) * 300f); }
            catch (Exception) { yield break; }
            // (and this mod's own materials and textures made now, not at the first blow)
            try { Hull.Inside(); Marks.Prepare(v.CoM); Bits.Prepare(); Sparks.Prepare(); Sounds.Prepare(); Paints.Warm(v); } catch (Exception ex) { Frag.Log("could not make ready: " + ex.Message); }
            // (and, near the space centre, its ground's masks: which of it is lawn and which tarmac, see Ground)
            try { Ground.Prepare(v.CoM); } catch (Exception ex) { Frag.Log("could not read the space centre's ground: " + ex.Message); }
            // (and the craft being flown armed once and let go again at once, its skin cut into panels on another thread as at any arming:
            // the first arming of a game, at the first lift-off, stopped the game for 47 ms of first-time work, measured 2026-10-18. A craft
            // already being watched is left as it is.)
            try { if (Frag.On && !TestOff && Eligible(v) && !wrecks.ContainsKey(v)) Disarm(Arm(v, Time.fixedTime, true)); }
            catch (Exception ex) { Frag.Log("could not arm ahead: " + ex.Message); }
            Frag.Log("the explosions mod's first patch of air begun and put away in " + ((System.Diagnostics.Stopwatch.GetTimestamp() - began) * 1000.0 / System.Diagnostics.Stopwatch.Frequency).ToString("F0") + " ms, before any crash");
            // (and each drawn once, too small and too far off to be seen: what drawing a material the first time costs is not paid in a crash)
            GameObject shown = null;
            try { shown = DrawOnce(); } catch (Exception ex) { Frag.Log("could not draw ahead: " + ex.Message); }
            yield return null;
            yield return null;
            yield return null;
            if (shown != null) Destroy(shown);
            if (drawnAhead != null) Destroy(drawnAhead);
            // ((0.9.0) and this mod's own code made ready, two milliseconds of it a frame: the first part a weapon destroyed in a game
            // took 20 ms to break and came away in one piece, its time gone before its second (sessions 440 and 441's kil1), its
            // code compiled as it went, as a crash's first was before the craft was armed once ahead)
            long readied = System.Diagnostics.Stopwatch.GetTimestamp();
            int methods = 0;
            foreach (Type t in new[] { typeof(Crashes), typeof(Hull), typeof(HullPlan), typeof(Piece), typeof(Bits), typeof(Frames), typeof(Hits), typeof(Mending) })
            {
                System.Reflection.MethodInfo[] all;
                try { all = t.GetMethods(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly); }
                catch (Exception) { continue; }
                long slice = System.Diagnostics.Stopwatch.GetTimestamp();
                foreach (System.Reflection.MethodInfo m in all)
                {
                    if (m.IsAbstract || m.ContainsGenericParameters || m.IsGenericMethodDefinition) continue;
                    try { m.MethodHandle.GetFunctionPointer(); methods++; } catch (Exception) { }
                    if ((System.Diagnostics.Stopwatch.GetTimestamp() - slice) * 1000 > 2 * System.Diagnostics.Stopwatch.Frequency) { yield return null; slice = System.Diagnostics.Stopwatch.GetTimestamp(); }
                }
                yield return null;
            }
            // ((0.9.0) and the physics engine's cooking of a convex collider, which a big piece stands on, its first time: on an object
            // too small and far to be met, and let go)
            try
            {
                var cook = new GameObject("Fragmentation cooked ahead") { layer = 2 };
                Transform eye = FlightCamera.fetch != null && FlightCamera.fetch.mainCamera != null ? FlightCamera.fetch.mainCamera.transform : null;
                cook.transform.position = (eye != null ? eye.position : Vector3.zero) + Vector3.up * 5000f;
                var tet = new Mesh { name = "Fragmentation cooked ahead" };
                tet.vertices = new[] { Vector3.zero, Vector3.right * 0.01f, Vector3.up * 0.01f, Vector3.forward * 0.01f, new Vector3(0.004f, 0.004f, 0.004f) };
                tet.triangles = new[] { 0, 1, 2, 0, 2, 3, 0, 3, 1, 1, 3, 2 };
                var mc = cook.AddComponent<MeshCollider>();
                mc.convex = true;
                mc.sharedMesh = tet;
                Destroy(cook);
                Destroy(tet);
            }
            catch (Exception) { }
            Frag.Log(methods + " of its own methods made ready ahead, " + ((System.Diagnostics.Stopwatch.GetTimestamp() - readied) * 1000.0 / System.Diagnostics.Stopwatch.Frequency).ToString("F0") + " ms over a few frames");
        }

        static Mesh drawnAhead;

        static GameObject DrawOnce()
        {
            Camera eye = FlightCamera.fetch != null ? FlightCamera.fetch.mainCamera : Camera.main;
            if (eye == null) return null;
            Transform e = eye.transform;
            var holder = new GameObject("Fragmentation drawn ahead");
            var tri = drawnAhead = new Mesh { name = "Fragmentation drawn ahead" };
            tri.vertices = new[] { new Vector3(-1f, 0f, -1f), new Vector3(1f, 0f, -1f), new Vector3(0f, 0f, 1f) };
            tri.normals = new[] { Vector3.up, Vector3.up, Vector3.up };
            tri.tangents = new[] { new Vector4(1f, 0f, 0f, 1f), new Vector4(1f, 0f, 0f, 1f), new Vector4(1f, 0f, 0f, 1f) };
            tri.uv = new Vector2[3];
            tri.triangles = new[] { 0, 1, 2, 0, 2, 1 };
            var mats = new List<Material> { Hull.Inside() };
            mats.AddRange(Marks.Materials());
            for (int k = 0; k < mats.Count; k++)
            {
                if (mats[k] == null) continue;
                var go = new GameObject("drawn ahead") { layer = k == 0 ? 0 : 15 };
                go.transform.SetParent(holder.transform, false);
                go.transform.position = e.position + e.forward * 3f;
                go.transform.localScale = Vector3.one * 0.0004f;
                go.AddComponent<MeshFilter>().sharedMesh = tri;
                go.AddComponent<MeshRenderer>().sharedMaterial = mats[k];
            }
            for (int kind = 0; kind < Bits.Kinds; kind++) Bits.Emit(e.position + e.forward * 60f, Vector3.zero, 0f, 1, 0.0005f, 0.0005f, (Bits.Kind)kind, 0f, 0f);
            Sparks.Emit(e.position + e.forward * 600f, Vector3.zero, Vector3.up, 1);
            return holder;
        }

        static bool Installed()
        {
            foreach (System.Reflection.Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                if (a.GetType("VolumetricExplosions.Sources", false) != null) return true;
            return false;
        }

        void OnDestroy()
        {
            GameEvents.OnCollisionEnhancerHit.Remove(Punched);
            GameEvents.onVesselGoOnRails.Remove(OnRails);
            StrainStop();
            if (hooked) { try { Feed.Unhook(Asked); } catch (Exception) { } }
            if (breaking) { try { Feed.UnhookBreaking(Struck); } catch (Exception) { } }
            if (holing) { try { Feed.UnhookHoled(Holes.Shot); } catch (Exception) { } }
            DisarmAll(true);
            Written();
            Piece.Clear();
            Bits.Clear();
            Marks.Clear();
            Sparks.Clear();
            Sounds.Clear();
            Shatter.Forget();
            if (Frag.Page != null && Frag.Page.Panel == Panel) Frag.Page.Panel = null;
            if (Instance == this) Instance = null;
        }

        void Panel()
        {
            if (Why.Length > 0) GUILayout.Label(Why, Keystone.Host.Small);
        }

        // ================================================================== who may crash

        /// <summary>The part whose collider this is (one with no body of its own is told what it touched through its parent's).</summary>
        public static Hits OwnerOf(Collider c) => c != null && owners.TryGetValue(c, out Hits h) && h != null ? h : null;

        /// <summary>A collider a part has been given (its torn skin's box: see Hull): what it touches is the part's.</summary>
        public static void Own(Collider c, Hits h) { if (c != null && h != null) owners[c] = h; }

        /// <summary>
        /// Whether a collider is paving (a runway, a launch pad, the hard standing round them): smoother and harder than soil. The game
        /// tells where a craft has landed by the tag on what it touches ("Runway", "LaunchPad"); the space centre's grounds are hard
        /// standing too, but not tagged so.
        /// </summary>
        public static bool Paved(Collider c)
        {
            if (c == null) return false;
            if (paving.TryGetValue(c, out bool paved)) return paved;
            string tag = c.gameObject.tag;
            paved = tag == "Runway" || tag == "LaunchPad" || tag.IndexOf("Runway", StringComparison.OrdinalIgnoreCase) >= 0 || tag.IndexOf("Pad", StringComparison.OrdinalIgnoreCase) >= 0
                    || tag.StartsWith("KSC", StringComparison.Ordinal);
            if (paving.Count > 2000) paving.Clear();
            paving[c] = paved;
#if DEV
            string seen = tag + " (" + c.name + (c.GetComponentInParent<PQSCity>() != null ? ", space centre" : c.GetComponentInParent<PQSCity2>() != null ? ", launch site" : "") + "): " + (paved ? "paving" : "soil");
            if (!Surfaces.Contains(seen) && Surfaces.Count < 40) Surfaces.Add(seen);
#endif
            return paved;
        }
#if DEV
        public static readonly List<string> Surfaces = new List<string>();
#endif

        static readonly Dictionary<Collider, bool> things = new Dictionary<Collider, bool>();
        /// <summary>
        /// (0.10.2) Whether a collider of the ground's layer is something that stands on it, and neither the land itself (whose pieces each carry a PQ) nor the space center's own ground: a light, a
        /// building or a rock of another mod's. A plane that ran into a runway's lights left a furrow down the side of them (a player, 2026-12-30).
        /// </summary>
        public static bool Thing(Collider c)
        {
            if (c == null) return false;
            if (things.TryGetValue(c, out bool thing)) return thing;
            thing = !Paved(c) && c.GetComponentInParent<PQ>() == null;
            if (things.Count > 2000) things.Clear();
            things[c] = thing;
            return thing;
        }

        static bool Eligible(Vessel v)
        {
            if (v == null || !v.loaded || v.packed || v.state == Vessel.State.DEAD || v.isEVA || v.rootPart == null || v.parts == null || v.parts.Count == 0) return false;
            if (v.vesselType == VesselType.Flag || v.vesselType == VesselType.SpaceObject || v.vesselType == VesselType.DeployedScienceController || v.vesselType == VesselType.DeployedSciencePart) return false;
            // (Over the sea as over land since 0.3.0: what the water does to a craft that strikes it is this mod's, see Water. Until then
            // water was the game's, and a rocket that went into the sea at a hundred metres a second was whole or gone, part by part.)
            return true;
        }

        float LeastTolerance(Vessel v)
        {
            if (tolerances.TryGetValue(v, out float t)) return t;
            t = float.MaxValue;
            foreach (Part p in v.parts)
            {
                if (p == null) continue;
                Hits h = p.GetComponent<Hits>();
                float own = Structure(p, h != null && h.armed ? h.original : p.crashTolerance);
                t = Mathf.Min(t, own);
            }
            if (t == float.MaxValue) t = 8f;
            tolerances[v] = t;
            return t;
        }

        float Size(Vessel v)
        {
            if (sizes.TryGetValue(v, out float s)) return s;
            s = 1.5f;
            Vector3 c = v.CoM;
            foreach (Part p in v.parts) if (p != null) s = Mathf.Max(s, (p.transform.position - c).magnitude + 1.5f);
            sizes[v] = s;
            return s;
        }

        /// <summary>Arm every craft that may hit something within a second or so; give back the tolerances of those that are past it.</summary>
        void Watch(float now)
        {
            if (now > sizesAt) { sizes.Clear(); tolerances.Clear(); sizesAt = now + 2f; }
            List<Vessel> loaded = FlightGlobals.VesselsLoaded;
            for (int n = 0; n < loaded.Count; n++)
            {
                Vessel v = loaded[n];
                bool known = v != null && wrecks.ContainsKey(v);
                if (!Eligible(v)) { if (known) Disarm(wrecks[v]); continue; }
                bool risk = false;
                float speed = (float)v.srf_velocity.magnitude, least = LeastTolerance(v), size = Size(v);
                if (speed > 0.7f * least)
                {
                    // (over the sea, how high over the water: the game's own figure there is taken over the sea bed)
                    float height = (float)v.radarAltitude;
                    if (v.mainBody != null && v.mainBody.ocean) height = Mathf.Min(height, (float)(v.altitude - Math.Max(0.0, v.terrainAltitude)) - Fragmentation.Water.Height(v.CoMD));
                    // (a little further ahead than the blow itself: the parts' skins are to be cut into panels before it, on another thread)
                    if (height < speed * 2f + size + 15f) risk = true;
                }
                // ...or another craft, coming together faster than the weaker can take
                for (int k = 0; k < loaded.Count; k++)
                {
                    Vessel o = loaded[k];
                    if (o == v || !Eligible(o)) continue;
                    float rel = (float)(v.obt_velocity - o.obt_velocity).magnitude;
                    if (rel < 0.7f * Mathf.Min(least, LeastTolerance(o))) continue;
                    float apart = (float)(v.CoMD - o.CoMD).magnitude - size - Size(o);
                    if (apart < rel * 2f + 20f) { risk = true; break; }
                }
                // (a piece just torn off an armed craft is armed already: its parts' tolerances are still raised)
                if (!known && !risk && !ArmedAlready(v)) continue;
                Wreck w = Arm(v, now);
                if (risk) w.riskUntil = now + 1.5f;
            }
            stepping.Clear();
            stepping.AddRange(wrecks.Values);
            foreach (Wreck w in stepping)
            {
                Vessel v = w.vessel;
                if (v == null || v.state == Vessel.State.DEAD || !v.loaded) { wrecks.Remove(v); continue; }
                // (its ranges widened or given back as the setting and the speed of the craft flown say: see Reach)
                if ((w.rangesWas != null) != Widened) Reach(w, Widened);
                // Past it: nothing near to hit, and nothing touched for a while, or come to rest where it lies.
                if (now > w.riskUntil && (now - w.touched > 1.5f || (w.calm && now - w.calmSince > 2f))) Disarm(w);
            }
        }

        /// <summary>
        /// (Since 0.4.0.) A wreck kept in the game's physics as far off as a craft in the air is, while it is watched: on the ground or
        /// the sea the game puts a craft on rails, frozen where it is, once it is 350 m from the craft flown, and a wreck still sliding
        /// or its pieces still tumbling there stopped dead (Physics Range Extender widens every craft's ranges for that; here only the
        /// wrecks', and only for as long as they are watched). Out to 2.25 km, as the game has it for a craft flying; given back as
        /// the game had them when the wreck is left as it lies, and at once for all while the craft flown goes faster than 250 m/s
        /// (where that mod's wide ranges let craft far off on the ground be thrown about as the game moves its frame of reference).
        /// </summary>
        void Reach(Wreck w, bool wide)
        {
            Vessel v = w.vessel;
            if (v == null) return;
            if (!wide || !Widened)
            {
                if (w.rangesWas != null) { v.vesselRanges = w.rangesWas; w.rangesWas = null; }
                return;
            }
            if (w.rangesWas != null || v.vesselRanges == null) return;
            Vessel flown = FlightGlobals.ActiveVessel;
            if (flown != null && flown.srfSpeed > 250.0) return;
            w.rangesWas = v.vesselRanges;
            var made = new VesselRanges(v.vesselRanges);
            VesselRanges.Situation air = made.flying;
            made.landed = new VesselRanges.Situation(air.load, air.unload, Mathf.Max(made.landed.pack, Mathf.Min(air.load, air.unload - 100f)), Mathf.Max(made.landed.unpack, Mathf.Min(air.load - 250f, air.unload - 300f)));
            made.splashed = new VesselRanges.Situation(air.load, air.unload, Mathf.Max(made.splashed.pack, Mathf.Min(air.load, air.unload - 100f)), Mathf.Max(made.splashed.unpack, Mathf.Min(air.load - 250f, air.unload - 300f)));
            v.vesselRanges = made;
        }

        /// <summary>(Since 0.4.0.) Whether wrecks are kept in physics further off (see Reach): the setting, and the craft flown not going fast.</summary>
        static bool Widened => Frag.FarWrecks != null && Frag.FarWrecks && (FlightGlobals.ActiveVessel == null || FlightGlobals.ActiveVessel.srfSpeed <= 250.0);

        static bool ArmedAlready(Vessel v)
        {
            Hits h = v.rootPart != null ? v.rootPart.GetComponent<Hits>() : null;
            return h != null && h.armed;
        }

        Wreck Arm(Vessel v, float now, bool quiet = false)
        {
            if (!wrecks.TryGetValue(v, out Wreck w))
            {
                // (a piece just come off a craft that was being watched is a wreck from the first)
                w = new Wreck { vessel = v, since = now, name = v.GetDisplayName(), wrecked = ArmedAlready(v) };
                wrecks[v] = w;
                Paints.Warm(v);             // (its parts' paint read for their shreds, those not read yet: see Paints)
                Reach(w, true);
                if (!quiet) Note("watching " + w.name + " (" + v.parts.Count + " parts, " + v.srf_velocity.magnitude.ToString("F0") + " m/s, " + v.radarAltitude.ToString("F0") + " m up)");
            }
            if (w.partsSeen != v.parts.Count)
            {
                w.partsSeen = v.parts.Count;
                w.hits.Clear();
                if (owners.Count > 4000)
                {
                    // (the colliders of parts long since destroyed)
                    var dead = new List<Collider>();
                    foreach (KeyValuePair<Collider, Hits> pair in owners) if (pair.Key == null || pair.Value == null) dead.Add(pair.Key);
                    foreach (Collider c in dead) owners.Remove(c);
                }
                foreach (Part p in v.parts)
                {
                    if (p == null) continue;
                    Hits h = p.GetComponent<Hits>() ?? p.gameObject.AddComponent<Hits>();
                    h.Arm(p);
                    w.hits.Add(h);
                    foreach (Collider c in p.FindModelComponents<Collider>()) if (c != null) owners[c] = h;
                    // (its skin cut into panels, on another thread, before it is needed)
                    if (!h.planAsked) { h.planAsked = true; try { h.plan = HullPlan.For(p); } catch (Exception) { h.plan = null; } }
                }
            }
            return w;
        }

        /// <summary>
        /// One untouched part's skin of a craft that may crash drawn ahead, a frame (see Hull.Prepare): its first drawing, the most work its
        /// skin takes, is then not in the frame of the first blow. Only in a frame that was not slow, and only parts whose skin is cut.
        /// </summary>
        void Prepare()
        {
            if (Time.unscaledDeltaTime > 1f / 40f) return;
            foreach (Wreck w in wrecks.Values)
                foreach (Hits h in w.hits)
                {
                    if (h == null || h.part == null || h.gone || h.doomed || h.plan == null || !h.plan.ready || h.plan.failed) continue;
                    if (h.hull != null && (h.hull.prepared || h.hull.shown)) continue;
                    long t = Prof.Now;
                    Hull hull = HullFor(h);
                    if (hull != null) hull.Prepare();
                    Prof.Add(Prof.Prepared, t);
                    return;
                }
        }

        void Disarm(Wreck w)
        {
            if (w.vessel != null)
                foreach (Part p in w.vessel.parts)
                {
                    Hits h = p != null ? p.GetComponent<Hits>() : null;
                    if (h != null) h.Disarm();
                }
            // (skins drawn ahead that nothing touched are let go: the craft came through)
            foreach (Hits h in w.hits)
                if (h != null && h.hull != null && !h.hull.shown && h.hull.prepared) { Destroy(h.hull); h.hull = null; }
            foreach (Hits h in w.hits) if (h != null) h.Disarm();
            Reach(w, false);
            if (w.vessel != null) wrecks.Remove(w.vessel);
            // (what it was and how far it went, for the log: a line that must never stop a craft being given its tolerances back)
            string what = "", went = "";
            try { what = What(w); went = Went(w); } catch (Exception) { }
            if (w.slid > 1f) Note(w.name + what + " is left as it lies: slid " + w.slid.ToString("F0") + " m" + went + ", fastest on the ground " + w.fastest.ToString("F0") + " m/s, hardest blow " + w.hardest.ToString("F0") + " m/s");
            else if (w.hardest > 0f) Note(w.name + what + " is left as it is: hardest blow " + w.hardest.ToString("F0") + " m/s");
        }

        /// <summary>What a craft is made of, for the log: its heaviest part, how many more, and its mass.</summary>
        static string What(Wreck w)
        {
            Vessel v = w.vessel;
            if (v == null || v.parts == null || v.parts.Count == 0) return "";
            Part heaviest = null;
            float mass = 0f;
            foreach (Part p in v.parts)
            {
                if (p == null) continue;
                float m = p.mass + p.GetResourceMass();
                mass += m;
                if (heaviest == null || m > heaviest.mass + heaviest.GetResourceMass()) heaviest = p;
            }
            if (heaviest == null) return "";
            return " (" + (heaviest.partInfo != null ? heaviest.partInfo.title : heaviest.name) + (v.parts.Count > 1 ? " and " + (v.parts.Count - 1) + " more" : "") + ", " + mass.ToString("F2") + " t)";
        }

        /// <summary>How far a craft now lies from where it first touched (along the ground), for the log.</summary>
        static string Went(Wreck w)
        {
            Vessel v = w.vessel;
            if (v == null || !w.firstKnown || v.mainBody == null) return "";
            double alt = v.mainBody.GetAltitude(v.CoMD);
            double far = (v.mainBody.GetWorldSurfacePosition(w.firstLat, w.firstLon, alt) - v.CoMD).magnitude;
            return " and lies " + far.ToString("F0") + " m from where it first touched";
        }

        void DisarmAll(bool remove)
        {
            foreach (Hits h in FindObjectsOfType<Hits>())
            {
                if (h == null) continue;
                h.Disarm();
                if (remove) Destroy(h);
            }
            wrecks.Clear();
            leaks.Clear();
            doomed.Clear();
            if (remove) owners.Clear();
        }

        void OnRails(Vessel v)
        {
            if (v != null && wrecks.TryGetValue(v, out Wreck w)) Disarm(w);
        }

        /// <summary>The game's guard against a fast part going clean through the ground between two steps has put it back on top: that was a blow.</summary>
        void Punched(Part p, RaycastHit hit)
        {
            if (p == null) return;
#if DEV
            PunchedSays(p, hit);
#endif
            Hits h = p.GetComponent<Hits>();
            if (h == null || !h.armed) return;
            Vector3 up = (Vector3)FlightGlobals.getUpAxis(p.transform.position);
            Vector3 normal = hit.normal;
            if (Vector3.Dot(normal, up) < 0f) normal = -normal;
            h.touches++;
            h.point += hit.point;
            h.normal += normal;
            // (and what it went through, by its own face: a mast is as good a thing to run into as the ground)
            float went = h.lastKnown ? Mathf.Abs(Vector3.Dot(h.lastVelocity + (Vector3)Krakensbane.GetFrameVelocity(), hit.normal)) : 0f;
            if (went > h.hard) { h.hard = went; h.hardPoint = hit.point; h.hardNormal = hit.normal; }
            if (hit.collider != null && Thing(hit.collider)) h.paved = true;
            h.fresh = true;
            h.ground = true;
            h.punched = true;
        }

#if DEV
        /// <summary>
        /// (development build, 2026-11-10) Each time the game's guard puts a part back on top (it has moved more than 0.1 m in a step, and
        /// the line from where its middle was to where it is crossed the ground: CollisionEnhancer), how fast it goes on (the guard has by
        /// then put it 0.25 m above where the line crossed and sent it back at a fifth of its speed; KSP.log's own "Collision Enhancer
        /// Punch Through - vel" line just before gives the speed it came at), where its middle is against the underside of its colliders
        /// straight below it (the guard goes by the middle; a part whose colliders all stand
        /// above it rests with its middle under the ground), whether those are this mod's hull, how far it has dug in, and what was crossed.
        /// After a crash by the pad that day one nose cone was put back on top 18 times in ten seconds, every third of a second, the
        /// owner: "everything is glitching and teleporting up and down rapidly".
        /// </summary>
        static void PunchedSays(Part p, RaycastHit hit)
        {
            Vector3 o = p.transform.position;
            Vector3 up = (Vector3)FlightGlobals.getUpAxis(o);
            float lowest = float.MaxValue;
            int n = 0;
            foreach (Collider c in p.GetComponentsInChildren<Collider>(false))
            {
                if (c == null || !c.enabled || c.isTrigger) continue;
                // (its own only: the parts fixed on below it hang under it, and theirs gave "30 m" (the probe's own depth) for a
                // part in the middle of a whole rocket; and only those whose nearest point the physics can find)
                if (c.GetComponentInParent<Part>() != p) continue;
                if (!(c is BoxCollider || c is SphereCollider || c is CapsuleCollider || (c is MeshCollider mc && mc.convex))) continue;
                Vector3 under = c.ClosestPoint(o - up * 30f);
                lowest = Mathf.Min(lowest, Vector3.Dot(under - o, up));
                n++;
            }
            Hits h = p.GetComponent<Hits>();
            string where = n == 0 ? "no colliders to stand on" : lowest <= 0f ? "its middle " + (-lowest).ToString("F2") + " m above the underside of its colliders"
                : "its middle " + lowest.ToString("F2") + " m BELOW all its colliders";
            Note((h != null ? Name(h) : p.partInfo != null ? p.partInfo.title : p.name) + " put back on top by the game at " + (p.rb != null ? p.rb.velocity.magnitude.ToString("F1") : "?")
                 + " m/s: " + where + (h != null && h.hull != null && h.hull.boxed ? "; its colliders this mod's hull" + (h.hull.GuardSq > 0f ? ", the guard told " + Mathf.Sqrt(h.hull.GuardSq).ToString("F2") + " m a step" : "") : "") + (h != null && h.bite > 0.01f ? "; dug in " + h.bite.ToString("F2") + " m" : "")
                 + "; across " + (hit.collider != null ? hit.collider.name : "?") + (h != null && !h.armed ? " (not watched)" : ""));
        }
#endif

        /// <summary>A part's torn skin: made the first time it is wanted, if its panels are cut by then (they are cut while the craft falls).</summary>
        static Hull HullFor(Hits h)
        {
            // (a part gone already, blown up by an earlier blow in the same step, has no skin to crush: its kept one is of nothing,
            // and crushing it threw)
            if (h.part == null) return null;
            if (h.hull != null) return h.hull;
            if (h.part == null || h.plan == null || !h.plan.ready)
            {
                // (said once: a part hurt before its skin is cut breaks up the old way, whole)
                if (h.part != null && !h.hullMissed) { h.hullMissed = true; Note(Name(h) + "'s skin is " + (h.plan == null ? "not to be read" : h.plan.failed ? "not to be cut (" + h.plan.problem + ")" : "not cut yet") + ": it breaks up whole"); }
                return null;
            }
            try { h.hull = Hull.Of(h.part, true, h.plan); }
            catch (Exception ex) { Note("could not take " + Name(h) + "'s skin: " + ex.Message); h.plan = null; }
            if (h.hull == null && !h.hullMissed)
            {
                h.hullMissed = true;
                string now = "";
                try { now = HullPlan.Names(HullPlan.Drawn(h.part)); } catch (Exception) { }
                Note(Name(h) + "'s skin has changed since it was cut: it breaks up whole (cut: " + (h.plan != null ? h.plan.names : "") + "; now: " + now + ")"
                     + (h.plan != null ? " [key cut " + h.plan.key + "; now " + HullPlan.KeyNow(h.part) + "]" : ""));
            }
            return h.hull;
        }

        // ================================================================== every step

        void FixedUpdate()
        {
            if (Frag.On == null) return;
#if DEV
            Tests.Pending();
#endif
            if (!Frag.On || TestOff)
            {
                if (wrecks.Count > 0) DisarmAll(false);
                Piece.Step(Time.fixedDeltaTime);
                return;
            }
            float dt = Time.fixedDeltaTime, now = Time.fixedTime;
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            stepBegan = began;
            if (Time.frameCount != budgetFrame) { budgetFrame = Time.frameCount; frameSpent = 0; didBreak = didSever = didSpawn = didLater = didGoUp = false; }
            HoldParted();
            try
            {
                long t = Prof.Now;
                Watch(now);
                Prof.Add(Prof.Watch, t);
                stepping.Clear();
                stepping.AddRange(wrecks.Values);
                foreach (Wreck w in stepping) { Step(w, dt, now); Water(w, dt, now); }
                Give(now);
                t = Prof.Now;
                Leaks(dt, now);
                Pools(dt * WarpRate);
                Prof.Add(Prof.Leaks, t);
                t = Prof.Now;
                // (a part going and a part let go each split the craft, which is the game's own heavy work: one of the two a frame at
                // least, the other waiting where the budget is spent, and which comes first taking turns frame by frame)
                if ((budgetFrame & 1) == 0) { BreakSome(); SeverSome(); } else { SeverSome(); BreakSome(); }
                RunLater();
                SpawnSome();
                Prof.Add(Prof.Break, t);
                t = Prof.Now;
                Piece.Step(dt);
                Prof.Add(Prof.Pieces, t);
                // (how each part is moving going into the next step: a blow is measured by how fast the part was going before the physics stopped it)
                foreach (Wreck w in wrecks.Values) Remember(w);
            }
            catch (Exception ex)
            {
                if (!complained) Debug.LogError("[Fragmentation] " + ex);
                complained = true;
            }
            Written();
            long spent = System.Diagnostics.Stopwatch.GetTimestamp() - began;
            FixedTicks += spent;
            frameSpent += spent;
        }

        // ---- one budget a frame for what can wait
        // (A frame of a crash has two physics steps, or three; each step had its own budgets, and did at least one of each kind of
        // thing that can wait whatever it had spent: up to 70 ms of this mod's in one frame on the PC, 2026-10-24, the worst frame
        // 131 ms. A part going costs the game itself 5 to 18 ms of that (Prof "the game's parting": its own destroying, the craft it
        // splits into, every mod hearing of them). Now what can wait (parts going, parts let go, the pieces of what was torn off,
        // what is left over of a blow) shares one budget a frame: past it, the rest waits for the next frame. And at least one of
        // each kind a frame, however busy the frame, so that nothing waits long: a dozen parts going at once go over a few frames.)
        // (0.10.2: and a quarter of the frame's time in a game that runs slowly. By eight milliseconds alone a rocket that hit the ground at 168 m/s on a laptop had its tanks wait for their turn for a second)
        float FrameBudgetMs => Mathf.Clamp(250f * slowFrames, 8f, 30f);
        int budgetFrame = -1;
        long frameSpent;
        bool didBreak, didSever, didSpawn, didLater, didGoUp;

        /// <summary>Whether this frame's budget for what can wait is spent (this mod's time in its earlier steps of the frame, and in this one so far).</summary>
        bool Spent() => frameSpent + (System.Diagnostics.Stopwatch.GetTimestamp() - stepBegan) > (long)(System.Diagnostics.Stopwatch.Frequency * (double)FrameBudgetMs / 1000.0);

        float reportAt;

#if DEV
        public static bool TestQuiet;           // (development build: the wrecks' hurt parts' own modules stopped, to see what they cost each frame)
        float quietAt;

        void Quiet()
        {
            if (!TestQuiet || Time.unscaledTime < quietAt) return;
            quietAt = Time.unscaledTime + 0.5f;
            foreach (Vessel v in FlightGlobals.VesselsLoaded)
            {
                if (v == null) continue;
                foreach (Part p in v.parts)
                {
                    Hits h = p != null ? p.GetComponent<Hits>() : null;
                    if (h == null || (h.hull == null && h.damage < 0.01f)) continue;
                    foreach (PartModule m in p.Modules)
                        if (m != null && m.enabled && !(m is ModuleCommand)) { m.isEnabled = false; m.enabled = false; }
                }
            }
        }
#endif

        /// <summary>
        /// (Since 2026-11-30, not released yet: ksp-volumetric-explosions issue 6.) How many seconds of the game's time go by for each of
        /// Unity's: 1 but on rails, where the game's clock runs at the warp's rate and Unity's does not (physics warp runs Unity's own
        /// faster). What burns goes by the game's: pools of fuel, burning pieces and bits, and the smoke and the glow of hot ones. Until
        /// then a wreck's pieces warped past for hours burned on afterwards for as long as if a few seconds had gone by, which by
        /// Unity's clock they had. (A wreck itself is let go as it goes on rails, and the fire on it ends there, as it always has: see
        /// OnRails. How long pieces lie about, and what is physics, as leaks are, still goes by Unity's clock.)
        /// </summary>
        internal static float WarpRate => TimeWarp.WarpMode == TimeWarp.Modes.HIGH ? Mathf.Max(1f, TimeWarp.CurrentRate) : 1f;

        void Update()
        {
#if DEV
            Quiet();
#endif
            slowFrames = Mathf.Lerp(slowFrames, Mathf.Min(0.2f, Time.unscaledDeltaTime), 0.1f);
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            try { long t = Prof.Now; Bits.Step(Time.deltaTime); Prof.Add(Prof.Bits, t); t = Prof.Now; Marks.Restore(); Kept.Restore(); Marks.Step(); Prof.Add(Prof.Marks, t); Sounds.Frame(); }
            catch (Exception ex) { if (!complained) Debug.LogError("[Fragmentation] " + ex); complained = true; }
            // (pieces made ahead while a craft that may crash is watched: see Piece.MakeAhead)
            if (wrecks.Count > 0 && Frag.On != null && Frag.On) { try { Piece.MakeAhead(96, 3); } catch (Exception) { } try { Prepare(); } catch (Exception) { } }
            if (Frag.On != null && Frag.On) { try { WarmLoaded(); } catch (Exception) { } }
            if (warmPool && wrecks.Count == 0) { try { Piece.MakeAhead(24, 1); } catch (Exception) { } }
            if (toPlan.Count > 0) { try { PlanAhead(); } catch (Exception) { } }
            Written();
            FixedTicks += System.Diagnostics.Stopwatch.GetTimestamp() - began;
            Tell();
            if (Time.unscaledTime < reportAt) return;
            reportAt = Time.unscaledTime + 0.5f;
            int moving = 0;
            foreach (Piece p in Piece.All) if (p != null && !p.resting) moving++;
            Report = (wrecks.Count > 0 ? wrecks.Count + " craft that may crash " + (wrecks.Count == 1 ? "is" : "are") + " being watched. " : "") +
                     (Piece.Count > 0 ? Piece.Count + " pieces of wreckage (" + moving + " moving), " + Bits.Count + " bits. " : "") +
                     (Broken + TornAway + Split + Burst > 0 ? "So far " + Broken + " parts broken up, " + TornAway + " torn away, " + Split + " tanks split, " + Burst + " gone up" + (CrewKilled > 0 ? ", " + CrewKilled + " of their crews killed with them." : ".") : "No crash yet.");
        }

        // ---- (0.11.1) what Keystone's anonymous reports hear from this mod, of the players who send them: what broke (Keystone 0.14), whether anything of a wreck lies or flies
        // about, and what it costs (0.18, asked for by name: an older Keystone has neither word).
        static void Did(string what) { if (counts) try { Counted(Frag.Page, what); } catch (Exception) { counts = false; } }
        static bool counts = true, asked;
        static Action<bool?> showing;
        static Action<string, double> measured;
        float tellAt;
        long toldTicks;
        int toldFrame;

        void Tell()
        {
            if (Frag.Page == null) return;
            try
            {
                if (!asked)
                {
                    asked = true;
                    System.Reflection.MethodInfo says = typeof(Keystone.Mod).GetProperty("Showing")?.GetSetMethod(), takes = typeof(Keystone.Mod).GetMethod("Measured", new[] { typeof(string), typeof(double) });
                    if (says == null || takes == null) return;
                    measured = (Action<string, double>)Delegate.CreateDelegate(typeof(Action<string, double>), Frag.Page, takes);
                    showing = (Action<bool?>)Delegate.CreateDelegate(typeof(Action<bool?>), Frag.Page, says);
                }
                if (showing == null) return;
                bool about = Piece.Count > 0 || Bits.Count > 0;
                showing(about);
                if (Time.unscaledTime < tellAt) return;
                tellAt = Time.unscaledTime + 5f;
                int frames = Time.frameCount - toldFrame;
                if (about && frames > 0 && toldTicks > 0 && FixedTicks >= toldTicks)
                {
                    measured("pieces", Piece.Count);
                    measured("processor ms", (FixedTicks - toldTicks) * 1000.0 / System.Diagnostics.Stopwatch.Frequency / frames);
                }
                toldTicks = FixedTicks; toldFrame = Time.frameCount;
            }
            catch (Exception) { showing = null; }
        }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)] static void Counted(Keystone.Mod page, string what) => page?.Happened(what);

        static void Remember(Wreck w)
        {
            foreach (Hits h in w.hits)
            {
                if (h == null || h.part == null) continue;
                Rigidbody rb = BodyOf(h.part);
                if (rb == null) { h.lastKnown = false; continue; }
                h.lastVelocity = rb.velocity;
                h.lastSpin = rb.angularVelocity;
                h.lastCentre = rb.worldCenterOfMass;
                h.lastKnown = true;
            }
        }

        /// <summary>The rigid body a part moves with: its own, or (a small part the game hangs on its parent) its parent's.</summary>
        public static Rigidbody BodyOf(Part p)
        {
            if (p == null) return null;
            if (p.rb != null) return p.rb;
            Part holder = p.FindNonPhysicslessParent();
            return holder != null ? holder.rb : null;
        }

        void Step(Wreck w, float dt, float now)
        {
            Vessel v = w.vessel;
            touching.Clear();
            foreach (Hits h in w.hits)
            {
                if (h == null) continue;
                // (dug in no longer, once it is off the ground a while)
                if (h.bite > 0f && now - h.onSoil > 0.3f) { h.bite = Mathf.Max(0f, h.bite - dt * 0.5f); if (h.hull != null) h.hull.SetBite(h.bite); }
                if (h.touches == 0) continue;
                if (h.gone || h.doomed) { h.Clear(); continue; }
                touching.Add(h);
            }
            if (touching.Count == 0) { w.inContact = false; w.calm = false; w.dustSpeed = 0f; return; }
#if DEV
            Clock.Touched();
#endif
            try
            {
                w.touched = now;
                w.inContact = true;
                if (!w.body.Of(v)) return;
                Body b = w.body;
                // (where it first touched: how far it went from there is said when it is left, see Disarm)
                if (!w.firstKnown && v.mainBody != null) { w.firstKnown = true; w.firstLat = v.mainBody.GetLatitude(b.C); w.firstLon = v.mainBody.GetLongitude(b.C); }
                Vector3 V0 = b.V, W0 = b.W;
                Vector3 frame = (Vector3)Krakensbane.GetFrameVelocity();
                Vector3 g = (Vector3)FlightGlobals.getGeeForceAtPosition(b.C);
                w.fastest = Mathf.Max(w.fastest, (b.V + frame).magnitude);
                // (lying still on the ground: it will be given its tolerances back, see Watch)
                bool calm = (b.V + frame).sqrMagnitude < 0.64f && b.W.sqrMagnitude < 0.04f;
                if (calm && !w.calm) w.calmSince = now;
                w.calm = calm;

                // ---- blows
                long t0 = Prof.Now;
                // (how many of its parts strike the ground in this step: the ground's grip in the blow is shared among them, see Blow)
                strikes = 0;
                // (and the energy those strikes have between them: see energyScale. Summed over the parts that strike beyond their tolerance,
                // each by the mass a push there has to move and by how fast it was going into the ground before this step)
                float s1 = 0f, s2 = 0f, s3 = 0f;
                foreach (Hits h in touching)
                {
                    if (!h.ground) continue;
                    Touch(h, (Vector3)v.upAxis, h.lastVelocity + frame, out Vector3 c, out Vector3 n, out bool _);
                    Vector3 before = h.lastKnown ? h.lastVelocity + Vector3.Cross(h.lastSpin, c - h.lastCentre) + g * dt : b.At(c);
                    float into = -Vector3.Dot(before + frame, n);
                    if (into > Floor(h)) strikes++;
                    if (into > h.Tolerance && n.sqrMagnitude > 0.5f)
                    {
                        float mi = b.MassAlong(c, n);
                        s1 += mi;
                        s2 += mi * into;
                        s3 += mi * into * into;
                    }
                }
                // The blows of one step spend no more energy than the craft brings into the ground. Each part's blow is worked out as if
                // that part alone stopped the mass a push there has to move (see Blow), and the pushes of the parts before it in this step
                // never lessen the speed the next one's energy is reckoned from. One strike alone is right so (half the mass along it, times
                // its speed squared, is the energy that point of the craft has into the ground); but a beam of five equal tanks coming down
                // flat has masses along it of about a third, two thirds, the whole, two thirds and a third of the craft at its five parts,
                // and all five blows together asked three times the craft's own energy into the ground, the middle tank crushed as if it
                // alone had stopped the whole craft. What the craft has is half its mass times the speed its strikes come down at, on
                // average by the mass behind each (s2/s1); what the blows ask is half the sum of each one's mass times its speed squared
                // (s3). So every blow of the step is scaled by the one to the other, never above one: a single strike, whose mass along it
                // is never more than the craft's, is as it was, and so is a nose-first or corner-first crash; a craft that comes down flat
                // shares one budget among the parts it lands on, as a real belly landing does (which is why one is survivable and a
                // nose-first crash at the same speed is not). The craft's turning is left out, which errs on the side of less: a tumbling
                // wreck's corner strikes are single strikes, and scaled by one anyway.
                energyScale = 1f;
                if (s3 > 0f && s1 > 0f)
                {
                    float mean = s2 / s1;
                    // (never below a thousandth, only so as never to divide by nothing in Blow: strikes that come down alike give the craft's
                    // mass over the sum of their masses along them, a few tenths for a craft that lands flat)
                    float scale = Mathf.Clamp(b.M * mean * mean / s3, 1e-3f, 1f);
                    if (EnergyBudget) energyScale = scale;
#if DEV
                    // (reckoned with the budget stood aside as well, to compare: what the blows asked is then what they spent)
                    BudgetLast = scale;
                    BudgetAsked = 0.5f * s3;
                    BudgetHad = 0.5f * b.M * mean * mean;
                    if (scale < BudgetLeast) BudgetLeast = scale;
                    if (scale < 0.95f)
                    {
                        BudgetSteps++;
                        Note(w.name + "'s blows of one step: asked " + BudgetAsked.ToString("F1") + " kJ, had " + BudgetHad.ToString("F1") + " kJ, " + (EnergyBudget ? "each scaled by " : "budget off, would be scaled by ") + scale.ToString("F2"));
                    }
#endif
                }
                bool jolted = strikes > 0;
                // ((0.10.0) Can anything that touches the ground hold the craft up? The physics takes every part for hard as rock and has
                // stopped the whole craft in the one step, whatever it stands on. Where each part that touches is crushed right through by its
                // blow, that push was never there: every part is given back the way it was going before the step, and the blows below take
                // from it what the crushed parts took, so that the craft does go on into the ground that much slower for the next part to
                // take. (As meant since 0.1.0, and not so where the physics had stopped it: a full Kerbal X that fell back on its pad at
                // 43 m/s lost the one engine it came down on, and stood there, 2026-12-28.))
                if (GoesOn && s3 > 0f && Crushed(w, b, frame, g * dt))
                {
                    foreach (Hits h in w.hits)
                    {
                        Rigidbody rb = h != null && h.part != null && h.lastKnown ? h.part.rb : null;
                        if (rb == null || rb.isKinematic) continue;
                        rb.velocity = h.lastVelocity + g * dt;
                        rb.angularVelocity = h.lastSpin;
                    }
                    b.Of(v);
                    V0 = b.V; W0 = b.W;
                    WentOn++;
                }
                foreach (Hits h in touching)
                {
                    Touch(h, (Vector3)v.upAxis, h.lastVelocity + frame, out Vector3 c, out Vector3 n, out bool _);
                    if (n.sqrMagnitude < 0.5f) continue;
                    if (h.ground)
                    {
                        // How fast that part was going into the ground before this step (the physics has stopped it since): its own speed then.
                        Vector3 before = h.lastKnown ? h.lastVelocity + Vector3.Cross(h.lastSpin, c - h.lastCentre) + g * dt : b.At(c);
                        float into = -Vector3.Dot(before + frame, n);
                        float still = -Vector3.Dot(b.At(c) + frame, n);
                        // (and how fast the part's own middle was coming down: a tumbling wreck's corners strike far faster than it falls)
                        float middle = h.lastKnown ? Mathf.Max(0f, -Vector3.Dot(h.lastVelocity + g * dt + frame, n)) : into;
                        if (into > Floor(h)) Blow(w, h, c, n, into, still, now, middle);
                        else if (w.wrecked && into > 1f) Hold(b, n, into);
                    }
                    else if (h.other != null)
                    {
                        Hits theirs = h.other.GetComponent<Hits>();
                        Vector3 mine = h.lastKnown ? h.lastVelocity : b.At(c);
                        Vector3 them = theirs != null && theirs.lastKnown ? theirs.lastVelocity : h.otherVelocity;
                        float into = -Vector3.Dot(mine - them, n);
                        if (into > Floor(h)) { Collide(w, h, c, n, into, now); jolted = true; }
                        // Dragged along the other craft (a graze): metal torn along metal. The work is the physics' own push
                        // between the two times how fast they slide, half of it this part's.
                        float t = h.Tolerance;
                        if (h.slide > 0.5f * t && h.pushed > 0f)
                        {
                            float work = 0.5f * GrazeFriction * h.pushed * h.slide * Mathf.Clamp01((h.slide - 0.5f * t) / t);
                            h.damage += work / Capacity(h);
#if DEV
                            h.spent += work;
#endif
                            Hull hull = HullFor(h);
                            if (hull != null) hull.Grind(c, n, work, SkinToughness(h));
                        }
                    }
                }

                Prof.Add(Prof.Blows, t0);

                // ---- the slide
                t0 = Prof.Now;
                Slide(w, dt, frame, g, now);

                Vector3 dV = b.V - V0, dW = b.W - W0;
                b.Commit(v, V0, W0);
                // The game's reading of the g the craft feels held only while this step jolts it: a part striking the ground or another
                // craft, or this mod changing how it moves by more than two g (a blow, a bounce held down), which the game would read as
                // many g and hurt crew and parts by. Through 0.5.0 it was held in every step anything touched, and the game keeps the reading
                // it had while it is held: a craft come down hard and then rolling to a stop and lying still kept the blow's until it was
                // let go (the owner, 2026-10-27: "the kerbal heads jitter a bunch when you teleport the rocketship to a spot and they sit
                // there". A Kerbal X set down at 2 m broke up under its pod, which came down at 42 m/s and lay still: the reading held at
                // 16 g for 6 s, Smooth Portraits' heads thrown to their straps by it, and the game's own shake of the portraits' cameras,
                // which goes with the craft's acceleration, at its most, swinging them up to 10 degrees, 5 from one frame to the next.)
                if (jolted || dV.magnitude > Jolt * dt || dW.magnitude * Size(v) > Jolt * dt) v.IgnoreGForces(4);
                Prof.Add(Prof.Slide, t0);

                // ---- what is now to become of each part that was touched
                t0 = Prof.Now;
                foreach (Hits h in touching) Decide(w, h, now);
                Prof.Add(Prof.Decide, t0);
            }
            finally
            {
                foreach (Hits h in touching) if (h != null) h.Clear();
            }
        }

        /// <summary>(0.10.2) Where a part touches and against what face: the mean of its contacts, or, where something stands in its way, the one it ran into hardest, its face turned against the way the part was going.</summary>
        static void Touch(Hits h, Vector3 up, Vector3 going, out Vector3 c, out Vector3 n, out bool rams)
        {
            rams = h.Rams(up);
            if (rams) { c = h.hardPoint; n = Vector3.Dot(h.hardNormal, going) > 0f ? -h.hardNormal : h.hardNormal; }
            else { c = h.point / h.touches; n = (h.normal / h.touches).normalized; }
        }

        /// <summary>(0.10.0) Whether every part that touches the ground in this step is crushed right through by its blow there (see Step): one that is not, or only rests there, holds the craft up.
        /// (0.10.2) A mast or a wall that crushes a part doesn't hold the craft back, whatever else touches: that part can't push harder than it takes to crush it. As the physics has it, one bent
        /// wing stopped a plane of 28 tonnes from 155 m/s within 15 m, with 39 of its 42 parts still on (a player, 2026-12-30).</summary>
        bool Crushed(Wreck w, Body b, Vector3 frame, Vector3 fall)
        {
            bool any = false, held = false, rammed = false;
            Vector3 up = w.vessel != null ? (Vector3)w.vessel.upAxis : Vector3.up;
            foreach (Hits h in touching)
            {
                if (!h.ground) continue;
                Touch(h, up, h.lastVelocity + frame, out Vector3 c, out Vector3 n, out bool rams);
                if (n.sqrMagnitude < 0.5f) continue;
                if (!h.lastKnown) { held = true; continue; }
                float into = -Vector3.Dot(h.lastVelocity + Vector3.Cross(h.lastSpin, c - h.lastCentre) + fall + frame, n), t = h.Tolerance;
                if (into <= t || energyScale * 0.5f * b.MassAlong(c, n) * (into * into - t * t) <= Capacity(h, n) * Mathf.Max(0f, 1f - h.crushed)) { held = true; continue; }
                any = true; rammed |= rams;
            }
            return rammed || any && !held;
        }

        /// <summary>
        /// The sea (since 0.3.0). Each part of a craft that could strike it, as it goes in under the water's surface (the waves', where the
        /// Natural Ocean mod is installed): the blow it takes there (see WaterBlow), and what then becomes of it. Water is not hard as the
        /// ground is, but at speed it hardly gives: going in, a part has to set going the water in front of it, which for something the
        /// water meets broadside is more than its own mass (the "added mass": about half a tonne a cubic metre of the cube of its width
        /// there). So a tank that strikes the sea lying down at fifty metres a second is crushed as it would be on soil, and one that goes
        /// in nose first slices in and is hurt far less. Once in, the water's drag and lift are the game's.
        /// </summary>
        void Water(Wreck w, float dt, float now)
        {
            Vessel v = w.vessel;
            if (v == null || v.mainBody == null || !v.mainBody.ocean || v.altitude > 5000.0) return;
            Body b = null;
            Vector3 V0 = Vector3.zero, W0 = Vector3.zero;
            Vector3 frame = (Vector3)Krakensbane.GetFrameVelocity();
            int struck = 0;
            foreach (Hits h in w.hits)
            {
                if (h == null || h.part == null || h.gone || h.doomed) continue;
                // (its lowest corner, by its colliders' box, against the water there)
                Collider c0 = h.part.collider;
                if (c0 == null) continue;
                Bounds box = c0.bounds;
                Vector3 up = (Vector3)(h.part.transform.position - (Vector3)v.mainBody.position).normalized;
                Vector3 low = box.center;
                float lowest = float.MaxValue;
                for (int k = 0; k < 8; k++)
                {
                    Vector3 corner = box.center + Vector3.Scale(box.extents, new Vector3((k & 1) == 0 ? -1f : 1f, (k & 2) == 0 ? -1f : 1f, (k & 4) == 0 ? -1f : 1f));
                    float along = Vector3.Dot(corner - box.center, up);
                    if (along < lowest) { lowest = along; low = corner; }
                }
                float deep = Fragmentation.Water.Depth((Vector3d)low);
                if (deep <= 0f) { if (deep < -0.5f) h.inWater = false; continue; }
                if (h.inWater) { w.touched = now; continue; }
                h.inWater = true;
                w.touched = now;
                if (b == null)
                {
                    if (!w.body.Of(v)) return;
                    b = w.body; V0 = b.V; W0 = b.W;
                }
                Vector3 point = low + up * Mathf.Min(deep, 0.5f);
                float into = -Vector3.Dot(b.At(point) + frame, up);
                if (into > Floor(h)) { WaterBlow(w, h, point, up, into, now); struck++; }
            }
            if (b == null) return;
            b.Commit(v, V0, W0);
            if (struck == 0) return;
            v.IgnoreGForces(4);
            foreach (Hits h in w.hits) if (h != null && h.struck) { Decide(w, h, now); h.struck = false; }
        }

        /// <summary>
        /// A part striking the water: what is beyond its tolerance of the energy the water takes from its going in (the water in front of
        /// it set going: its mass and the water's added mass together, see Water) crushes it as a blow on the ground does, at the end that
        /// struck; and the water takes that share of its going in at once. No marks, no grip along the surface, no burst of the ground's
        /// dust: the splash is the sea's (the Natural Ocean mod draws it, by the craft's own size and speed).
        /// </summary>
        void WaterBlow(Wreck w, Hits h, Vector3 c, Vector3 up, float into, float now)
        {
            Body b = w.body;
            float m = b.MassAlong(c, up);
            float face = FaceOn(h, up);
            float added = 0.48f * Fragmentation.Water.Density * face * Mathf.Sqrt(face);
            float meant = m * added / Mathf.Max(m + added, 1e-4f);
            float t = h.Tolerance;
            float energy = into > t ? 0.5f * meant * (into * into - t * t) : 0f;
            // (by the way it goes in: a tank coming down on its side flattens on the water as on the ground, see Capacity(h, way))
            float cap = Capacity(h, up);
            float share = cap > 0f ? energy / cap : 0f;
            h.damage += share;
#if DEV
            h.spent += energy;
            Faced(h, up, "the water");
#endif
            h.crushed = Mathf.Min(1.2f, h.crushed + share);
            h.hardest = Mathf.Max(h.hardest, into);
            w.hardest = Mathf.Max(w.hardest, into);
            h.why = "the water at " + into.ToString("F0") + " m/s";
            Hull hull = HullFor(h);
            if (hull != null && share > 0f)
            {
                float length = Mathf.Max(0.2f, LengthAlong(h, up));
                if (share > 0.02f) { hull.CrushAt(c, up, Mathf.Min(share, 1f) * length); h.sever = true; h.crushedOnGround = true; }
                else hull.DentAt(c, up, Mathf.Clamp(share * 6f * length, 0.02f, 0.25f * length), Mathf.Clamp(0.35f * length, 0.3f, 1.5f));
                if (!hull.shown) hull.Show();
            }
            b.Push(c, up * (meant * into));
            h.struck = true;
            if (energy > 0f) w.wrecked = true;
            Sounds.Splash(c, into, m, face);
            if (into > 6f) Note(Name(h) + " hit the water at " + into.ToString("F0") + " m/s, " + face.ToString("F1") + " m2 of it meeting it (" + (meant / Mathf.Max(m, 1e-4f) * 100f).ToString("F0") + "% of its blow on hard ground): hurt " + h.damage.ToString("F2"));
        }

        /// <summary>How much of a part meets a surface it comes at along this way (square metres): its box, seen from that way.</summary>
        static float FaceOn(Hits h, Vector3 worldWay)
        {
            Part p = h.part;
            Vector3 way = p.transform.InverseTransformDirection(worldWay);
            Vector3 s = h.plan != null && h.plan.ready ? h.plan.hi - h.plan.lo : p.prefabSize;
            s = new Vector3(Mathf.Max(0.1f, s.x), Mathf.Max(0.1f, s.y), Mathf.Max(0.1f, s.z));
            return Mathf.Abs(way.x) * s.y * s.z + Mathf.Abs(way.y) * s.x * s.z + Mathf.Abs(way.z) * s.x * s.y;
        }

        /// <summary>
        /// A part with no skin to tear: an engine (its bell, its pump and its mounting are whole meshes), or one whose skin could not be read or
        /// was not cut in time. Grinding takes no panels off such a part, so the ground wears it as a whole instead (see Slide and Hull.Wear).
        /// </summary>
        static bool Solid(Hits h) => h.plan == null || h.plan.failed || h.plan.engine || h.hullMissed;

        /// <summary>
        /// What strikes gives way rather than throwing the wreck up: a wreck does not bound along the ground like a ball. Whatever speed away
        /// from what it struck the wreck's middle has after the blow, beyond a share of the blow's own speed, is taken from it (it went into
        /// crushing what struck: thin structure folds and stays folded). Only a craft already hurt: one that comes down within what its parts
        /// take bounces as the game has it.
        /// </summary>
        static void Hold(Body b, Vector3 n, float into)
        {
            if (!HoldWrecks) return;
            float away = Vector3.Dot(b.V + (Vector3)Krakensbane.GetFrameVelocity(), n), most = Vault * into + 0.3f;
            if (away > most) b.V -= n * (away - most);
        }

        /// <summary>A change to how a craft moves, as an acceleration (m/s²), past which the game is kept from reading it as g felt (see Step): two g.</summary>
        const float Jolt = 2f * 9.81f;

        /// <summary>Below this speed into something, touching it is only touching it.</summary>
        static float Floor(Hits h) => Mathf.Max(2.5f, 0.45f * h.Tolerance);

        /// <summary>
        /// How much energy (kilojoules: tonnes and metres a second) a part takes, beyond what it takes unharmed, before it is crushed
        /// right through. Unharmed it takes a blow at its own crash tolerance, as in the game: whatever this mod does, a craft that
        /// touches down within its parts' tolerances is not hurt. Beyond that it takes as much again as a blow of a few times its
        /// tolerance would bring (the setting "how tough parts are" scales those few times).
        /// </summary>
        internal static float Capacity(Hits h)
        {
            float k = Toughness * Mathf.Max(0.1f, Frag.Tough), t = h.Tolerance;
            // (its structure takes the blow, so its own mass without what is in it: what is in it adds to the blow and nothing to the strength.
            // So a full tank, heavy and no stronger, bursts sooner than an empty one, as real ones do: see the Research page)
            // (and its mass as built, not as the skin torn away has left it: how much it has been hurt is kept as a share of this, in
            // h.crushed, and what is left of it is that share taken off. See FullMass)
            float m = Mathf.Max(0.005f, FullMass(h));
            return m * 0.5f * Mathf.Max(0.5f, k * k - 1f) * t * t;
        }

        /// <summary>
        /// What a part takes (as Capacity) from a blow that comes at it along this way (the world's, a unit length). A thin-walled round
        /// tank is much stronger end-on than side-on. Struck end-on its wall folds up in rings, one after another, and the force it takes to
        /// fold it is high: some 245 kN for a 1.25 m drum of 3 mm aluminium, by Abramowicz and Jones's rule for the progressive folding of
        /// thin tubes. Struck side-on it is flattened instead, by four hinges running along it, and the force that takes is twenty to forty
        /// times smaller. What is in it stiffens it side-on beside an empty one: a liquid (or a solid fuel's cast grain) does not squash, so a
        /// full tank holds its round until its wall bursts, where an empty one lies down flat (though even full it is weaker side-on than
        /// end-on: an FL-T800 full, 0.23 of it). So the mean force it is crushed by side-on is reckoned as a share of
        /// the end-on one, LatEmpty when empty and LatFull when full; and as the crushing goes over its diameter side-on and its length
        /// end-on, what it takes side-on is that share times its diameter over its length (an FL-T800, 1.25 m across and 3.75 m long, empty:
        /// a tenth of what it takes end-on; never less than SideLeast). In between, by the square of how nearly end-on the blow comes. Never more than end-on: a squat
        /// round part is no stronger side-on for being short. A part that holds nothing a tank holds, or is not round (or an engine, whose bell and pump are whole metal,
        /// or one whose skin has not been read) takes the same whichever way it is struck.
        /// </summary>
        internal static float Capacity(Hits h, Vector3 worldWay)
        {
            float cap = Capacity(h);
            float side = SideOn(h, out _, out _);
            if (side >= 1f) return cap;
            // (the game's tanks stand along their own second axis, their up: as GoUp and Frames.Round read them)
            float c = Mathf.Abs(Vector3.Dot(worldWay, h.part.transform.up));
            float cc = Mathf.Min(1f, c * c);
            return cap * (cc + (1f - cc) * side);
        }

        /// <summary>
        /// What a round part takes side-on, as a share of what it takes end-on (1 for a part that is not round: see Capacity(h, way)); how full
        /// it is, 0 to 1, by the mass of what is in it that does not squash; and the share of the end-on force it is flattened by.
        /// </summary>
        internal static float SideOn(Hits h, out float fill, out float lat)
        {
            fill = 0f;
            lat = 1f;
            if (h.part == null || h.plan == null || !h.plan.ready || h.plan.failed || h.plan.engine) return 1f;
            if (!Frames.Round(h.plan, out float radius, out float length) || length <= 0f) return 1f;
            // (only a tank, a thin wall about what it holds: a girder, a hub, a battery or a box that happens to be as wide as it is
            // deep, which the plan's bounds alone take for round, is no weaker side-on)
            float f = Fill(h.part, out bool holds);
            if (!holds) return 1f;
            fill = f;
            lat = Mathf.Lerp(LatEmpty, LatFull, fill);
            return Mathf.Clamp(lat * 2f * radius / length, Mathf.Min(1f, SideLeast), 1f);
        }

        /// <summary>
        /// How full a part is of what does not squash, 0 to 1, by mass: its liquids, the cryogenic ones too while they are in it, and a
        /// solid fuel's grain (cast into its case, it stiffens it as a liquid does). Not a gas (xenon, the air an intake takes), nor what has
        /// no mass (electric charge). Whether it holds any such thing at all, full or empty: a tank, and not a girder.
        /// </summary>
        static float Fill(Part p, out bool any)
        {
            any = false;
            if (p.Resources == null) return 0f;
            double has = 0, holds = 0;
            for (int i = 0; i < p.Resources.Count; i++)
            {
                PartResource r = p.Resources[i];
                if (r == null || r.info == null || r.info.density <= 0f || r.maxAmount <= 0) continue;
                string name = r.resourceName;
                if (name.IndexOf("Gas", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("Air", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                has += r.amount * r.info.density;
                holds += r.maxAmount * r.info.density;
            }
            any = holds > 0;
            return holds > 0 ? Mathf.Clamp01((float)(has / holds)) : 0f;
        }

        /// <summary>
        /// A part's own mass as it was built, in tonnes, without what is in it and without what this mod has taken off for the skin
        /// torn away: the one figure its strength, the toughness of its skin and the weight of its pieces are all reckoned by, so that
        /// the three agree. Its base mass as built its skin keeps once torn (Hull.FullMass); before that it is the part's own figure,
        /// which only the skin lowers. To that is added the dry mass its modules give it as built (TweakScale's larger tank, a B9 or
        /// procedural part's, a stock variant's), worked out from that base: a tank scaled up twice holds eight times the propellant and
        /// weighs some eight times as much, and reckoned by the base mass alone it burst at 240 m/s where the design means 89, and was
        /// as weak as a tank an eighth of its size. Not what a part carries in its inventory, which is what is in it, as its propellant
        /// is. Worked out once a frame for each part.
        /// </summary>
        internal static float FullMass(Hits h)
        {
            Part p = h.part;
            if (p == null) return h.hull != null ? h.hull.FullMass : 0f;
            int frame = Time.frameCount;
            if (h.fullMassFrame == frame) return h.fullMass;
            float built = h.hull != null ? h.hull.FullMass : p.prefabMass;
            float mods = 0f;
            for (int i = 0; i < p.Modules.Count; i++)
            {
                PartModule m = p.Modules[i];
                if (!(m is IPartMassModifier mm) || m is ModuleInventoryPart) continue;
                try { mods += mm.GetModuleMass(built, ModifierStagingSituation.CURRENT); } catch (Exception) { }
            }
            float full = built + mods;
            // (a part with no mass of its own nor any its modules give it, as the game reckons it now, less what is in it)
            if (full <= 0f) full = Mathf.Max(0f, p.mass - p.resourceMass);
            h.fullMass = full;
            h.fullMassFrame = frame;
            return full;
        }

        /// <summary>Kilojoules a square metre: what tearing a part's skin away along the ground takes.</summary>
        internal static float SkinToughness(Hits h)
        {
            // (by how heavy the structure is for its area, not by how hard a blow it takes: a capsule built to take a hard landing
            // is no harder to grind than a tank of the same weight of metal a square metre. At 0.38 kJ for each kilogram, a full-size
            // tank's skin, some 30 kg a square metre in the game, takes 11 kJ a square metre to tear away)
            float area = h.plan != null && h.plan.ready ? h.plan.area : 4f;
            float full = Mathf.Max(0.005f, FullMass(h));
            return 0.38f * SkinShare / 0.6f * Mathf.Max(0.1f, Frag.Tough) * (full * 1000f) / Mathf.Max(0.05f, area);
        }

        void Blow(Wreck w, Hits h, Vector3 c, Vector3 n, float into, float still, float now, float middle)
        {
            Body b = w.body;
            float m = b.MassAlong(c, n);
            // Only what is beyond the part's own tolerance hurts it (see Capacity); and of that, this blow's share of what the craft has
            // to spend on all the blows of this step (see energyScale: one for a strike alone).
            float t = h.Tolerance;
            float energy = into > t ? energyScale * 0.5f * m * (into * into - t * t) : 0f;
            // (what it takes by the way it is struck: a round tank far more end-on than side-on, see Capacity(h, way). And what is left of
            // it is the share of that not crushed yet: a blow one way after a blow the other is reckoned on the same share)
            float cap = Capacity(h, n), left = cap * Mathf.Max(0f, 1f - h.crushed);
            float J, stopped;          // (stopped: the speed into the ground that the ground took out of the craft there, the physics' share and this mod's)
            string what;
            if (energy <= left)
            {
                // its going into the ground is stopped there, with a little bounce
                J = Mathf.Max(0f, m * (still + Restitution * into));
                stopped = into * (1f + Restitution);
                what = energy > 0.01f * cap ? "crushed in" : "dented";
            }
            else
            {
                // crushed through: it takes what it can, and the craft goes on into the ground that much slower (the part's share of
                // the energy scaled as above, so what it takes is as much more of its own speed into the ground)
                float after = Mathf.Sqrt(Mathf.Max(0f, into * into - t * t - 2f * left / (m * energyScale)));
                J = Mathf.Max(0f, m * (still - after));
                stopped = Mathf.Max(0f, into - after);
                what = "crushed through";
            }
            float share = cap > 0f ? energy / cap : 0f;
            h.damage += share;
#if DEV
            h.spent += energy;
            Faced(h, n, h.paved ? "paving" : "the ground");
#endif
            h.crushed = Mathf.Min(1.2f, h.crushed + share);
            h.hardest = Mathf.Max(h.hardest, into);
            w.hardest = Mathf.Max(w.hardest, into);
            h.why = "the ground at " + into.ToString("F0") + " m/s";
            // What the blow does to the part itself: that share of its length crushed, at the end that hit; a small one only dents it.
            Hull hull = HullFor(h);
            if (hull != null && share > 0f)
            {
                float length = Mathf.Max(0.2f, LengthAlong(h, n));
                long tc = Prof.Now;
                if (share > 0.02f) { hull.CrushAt(c, n, share * length); h.sever = true; h.crushedOnGround = true; }
                else hull.DentAt(c, n, Mathf.Clamp(share * 6f * length, 0.02f, 0.25f * length), Mathf.Clamp(0.35f * length, 0.3f, 1.5f));
                Prof.Add(Prof.Crush, tc);
                tc = Prof.Now;
                if (!hull.shown) hull.Show();
                Prof.Add(Prof.Show, tc);
            }
            Vector3 impulse = n * J;
            // The ground bites into what hits it: some of the speed along the ground goes too.
            Vector3 u = b.At(c) + (Vector3)Krakensbane.GetFrameVelocity();
            Vector3 ut = u - n * Vector3.Dot(u, n);
            float st = ut.magnitude;
            if (st > 0.1f)
            {
                Vector3 along = ut / st;
                bool solid = Solid(h);
                float slide = Mathf.Max(0.2f, Frag.Slide);
                // On soil, a share of what this mod stops there. On paving, the paving's friction on the whole of what the ground pushed back
                // with in the blow, what the physics had stopped already as well: a wreck that bounds and tumbles along is held back at every
                // strike as one that slides is all the way. (Before, with the bite reckoned on this mod's share alone, a tumbling engine lost
                // next to nothing at each strike and went on for three hundred metres, most of them in the air.)
                // (since 0.3.0 by what the ground is: bare rock and ice are hard, as paving is; snow and sand grip less, see Ground.Feel)
                Ground.Feel feel = h.paved ? Ground.Soft : FeelFor(w, c, now);
                bool hard = h.paved || feel.Hard;
                float jt = (hard ? BitePaved : Bite) * feel.Bite * J;
                if (GripStrikes && hard)
                {
                    float torn = h.hull != null ? 1f - h.hull.Left : Mathf.Clamp01(h.damage);
                    if (solid) torn = Mathf.Max(torn, Mathf.Clamp01(h.damage));
                    float grip = solid ? Mathf.Lerp(FrictionSteel * feel.Steel, GougeSteel * feel.Steel, Mathf.Clamp01(torn * 1.5f)) : Mathf.Lerp(FrictionPaved * feel.Grip, Gouge * feel.Gouge, Mathf.Clamp01(torn * 2.5f));
                    // (each part that strikes in the same step is reckoned to stop its share of the craft: the push is the craft's, once.
                    // And no more than stopping the wreck's own fall takes: reckoned on how fast the corner that struck was going, a
                    // tumbling engine was spun up like a top by its first two strikes and smashed by the third, 26 m from its first touch)
                    jt = Mathf.Max(BitePaved * feel.Bite * J, grip * Mathf.Min(m * stopped, b.M * middle * (1f + Restitution)) / (slide * Mathf.Max(1, strikes)));
                }
                else if (GripStrikes && solid) jt = Mathf.Max(jt, Friction * feel.Friction * Mathf.Min(m * stopped, b.M * middle * (1f + Restitution)) / (slide * Mathf.Max(1, strikes)));
                jt = Mathf.Min(jt, b.MassAlong(c, along) * st * 0.9f);
                impulse -= along * jt;
                // (and that grip's work wears a part with no skin to tear, as the drag's does: see Slide. Not by the way it was struck:
                // the ground wears it along, not across)
                float whole = Capacity(h);
                if (solid && whole > 0f)
                {
                    h.damage += (hard ? WearPaved : WearSoil) * jt * st / whole;
#if DEV
                    h.spent += (hard ? WearPaved : WearSoil) * jt * st;
#endif
                }
            }
            b.Push(c, impulse);
            h.struck = true;
            if (energy > 0f) w.wrecked = true;
            if (w.wrecked)
            {
                Hold(b, n, into);
                // (and where the ground gripped it, some of its turning goes into what gave way: a wreck tumbles, it does not spin up
                // like a wheel. Not a skinned wreck on soil, which is not gripped so: a long craft that digs an end in still cartwheels)
                if (HoldWrecks && GripStrikes && (h.paved || Solid(h))) b.W *= 1f - SpinLost / Mathf.Max(1, strikes);
            }
            // (and the ground: a crater where it hit soft ground hard, clods thrown out of it; and the dust and sparks of the blow)
            long tf = Prof.Now;
            Ground.Feel struck = h.paved ? Ground.Soft : FeelFor(w, c, now);
            Prof.Add(Prof.Feel, tf);
            tf = Prof.Now;
            if (!h.paved && struck.Kind != Ground.Kind.Rock && into > 8f && Vector3.Dot(n, w.vessel != null ? (Vector3)w.vessel.upAxis : n) > 0.3f) Marks.Crater(c, n, energy, u, h);
            Prof.Add(Prof.Crater, tf);
            tf = Prof.Now;
            if (into > 9f && energy > 0.05f * cap) Thud(w, h, c, into, now);
            Prof.Add(Prof.Thud, tf);
            tf = Prof.Now;
            // (heard by the blow's own energy: the mass it stopped, MassAlong's, with the propellant behind the place struck, not the part's
            // dry mass, which made a full tank's blow, five to ten times the energy, sound like an empty one's; and that share of the craft's
            // energy the blow was given, see energyScale)
            if (into > 3f && h.part != null) Sounds.Hit(c, into, energyScale * m, h.paved || struck.Hard, Solid(h));
            Prof.Add(Prof.HitSound, tf);
            if (into > 6f) Note(Name(h) + " hit " + (h.paved ? "paving" : "the ground") + " at " + into.ToString("F0") + " m/s (" + u.magnitude.ToString("F0") + " m/s in all): " + what + ", hurt " + h.damage.ToString("F2"));
        }

        float thudAt = -10f;
        int strikes = 1;                     // how many parts of the craft being stepped strike the ground in this step
        float energyScale = 1f;              // and the share of its own energy each of their blows is given, so that all of them spend no more than the craft has (see Step)
        public static bool GoesOn = true;         // ((0.10.0) development build: off, a craft whose lowest part is crushed through is left as the physics stopped it)
        public static int WentOn;                 // (in how many steps one went on)
        public static bool EnergyBudget = true;   // (development build: off, each blow has the whole of its own energy, as it had before the budget, to compare)
#if DEV
        // (development build: the last step whose blows were scaled, what they asked and what the craft had, kilojoules; the least scale
        // since they were last cleared, and how many steps were scaled below 0.95. See Tests.Budget)
        internal static float BudgetLast = 1f, BudgetAsked, BudgetHad, BudgetLeast = 1f;
        internal static int BudgetSteps;
        // (development build: the last part struck, the way it was struck and by what, to read what it took that way: see Tests.Facing)
        internal static Hits FacedLast;
        internal static Vector3 FacedWay;
        internal static string FacedBy = "";
        internal static int FacedSide, FacedEnd;
        static void Faced(Hits h, Vector3 way, string by)
        {
            FacedLast = h;
            FacedWay = way;
            FacedBy = by;
            if (SideOn(h, out _, out _) < 1f)
            {
                float c = Mathf.Abs(Vector3.Dot(way, h.part.transform.up));
                if (c > 0.866f) FacedEnd++;
                else if (c < 0.5f) FacedSide++;
            }
        }
#endif

        /// <summary>
        /// A hard blow throws up dust and sparks, as the explosions mod makes them for a crash at that speed with the craft's weight behind it (and
        /// nothing going up); the patch of air it begins is where the smoke of the pieces of the blow goes. Not twice within a few tenths of a
        /// second, nor near a blast of the last few seconds.
        /// </summary>
        void Thud(Wreck w, Hits h, Vector3 c, float into, float now)
        {
            if (!hooked || noBurst || now - thudAt < 0.4f || h.part == null) return;
            foreach (Blown b in bursts)
                if (Time.time - b.at < 3f && b.body == FlightGlobals.currentMainBody && (b.body.GetWorldSurfacePosition(b.lat, b.lon, b.alt) - (Vector3d)c).sqrMagnitude < 25.0 * 25.0) return;
            thudAt = now;
            try { Feed.Thud(h.part, c, into); }
            catch (Exception) { noBurst = true; return; }
            FXMonger.Explode(h.part, c, 0.0);
            Blasted(c, 25f);
        }

        /// <summary>How long a part is along a way (metres): its skin's box, or the game's own measure of it.</summary>
        static float LengthAlong(Hits h, Vector3 worldWay)
        {
            Part p = h.part;
            Vector3 way = p.transform.InverseTransformDirection(worldWay);
            Vector3 s = h.plan != null && h.plan.ready ? h.plan.hi - h.plan.lo : p.prefabSize;
            return Mathf.Abs(way.x) * s.x + Mathf.Abs(way.y) * s.y + Mathf.Abs(way.z) * s.z;
        }

        void Collide(Wreck w, Hits h, Vector3 c, Vector3 n, float into, float now)
        {
            Body b = w.body;
            float m1 = b.MassAlong(c, n), m2 = m1;
            if (h.other != null && h.other.vessel != null && wrecks.TryGetValue(h.other.vessel, out Wreck them) && them.body.M > 0f) m2 = them.body.MassAlong(c, n);
            else if (h.other != null && h.other.vessel != null) m2 = (float)h.other.vessel.totalMass;
            float mu = m1 * m2 / Mathf.Max(1e-4f, m1 + m2);
            // what the two take between them beyond what the part takes unharmed, halved: the other part takes its half when its own craft is stepped
            float t = h.Tolerance;
            if (into <= t)
            {
                if (into > 2f) Note(Name(h) + " ran into " + (h.other != null && h.other.partInfo != null ? h.other.partInfo.title : "another craft") + " at " + into.ToString("F1") + " m/s: within what it takes (" + t.ToString("F0") + " m/s)");
                return;
            }
            // The softer of the two takes more of it; and a tank, a thin wall full of liquid, is pierced rather than crushed by a part driven
            // into it (a supply ship at a few metres a second holed Mir's Spektr module; a gear leg driven into a full tank leaked it: see the
            // Research page).
            float theirs = h.other != null ? Mathf.Max(0.5f, Structure(h.other, h.other.GetComponent<Hits>() is Hits o && o.armed ? o.original : h.other.crashTolerance)) : t;
            float share = theirs / (t + theirs);
            float energy = 0.5f * mu * (into * into - t * t) * (1f - Restitution * Restitution) * share;
            if (Propellant(h.part) > 20.0) energy *= 1.8f;
            // (by the way it is struck, as on the ground: see Capacity(h, way))
            float cap = Capacity(h, n);
            float hurt = energy / cap;
            h.damage += hurt;
#if DEV
            h.spent += energy;
            Faced(h, n, "another craft");
#endif
            h.crushed = Mathf.Min(1.2f, h.crushed + hurt);
            h.hardest = Mathf.Max(h.hardest, into);
            w.hardest = Mathf.Max(w.hardest, into);
            h.why = (h.other != null && h.other.partInfo != null ? h.other.partInfo.title : "another craft") + " at " + into.ToString("F0") + " m/s";
            Hull hull = HullFor(h);
            if (hull != null)
            {
                float length = Mathf.Max(0.2f, LengthAlong(h, n));
                if (hurt > 0.02f) { hull.CrushAt(c, n, hurt * length); h.sever = true; h.crushedOnGround = false; }
                else hull.DentAt(c, n, Mathf.Clamp(hurt * 6f * length, 0.02f, 0.25f * length), Mathf.Clamp(0.3f * length, 0.25f, 1.2f));
                if (!hull.shown) hull.Show();
            }
            if (into > 2f) Note(Name(h) + " ran into " + h.why + ": hurt " + h.damage.ToString("F2"));
        }

        void Slide(Wreck w, float dt, Vector3 frame, Vector3 g, float now)
        {
            Body b = w.body;
            Vector3 c = Vector3.zero, n = Vector3.zero;
            int count = 0, paved = 0;
            Vector3 above = w.vessel != null ? (Vector3)w.vessel.upAxis : Vector3.up;
            foreach (Hits h in touching)
            {
                // (0.10.2: what it runs into isn't what it slides on)
                if (!h.ground || h.Rams(above)) continue;
                c += h.point / h.touches;
                n += (h.normal / h.touches).normalized;
                count++;
                if (h.paved) paved++;
            }
            if (count == 0) { w.dustSpeed = 0f; return; }
            // (a wreck that left the ground for a moment and is down again: how long it was off it, see the catching on paving below)
            float gap = now - w.lastGround, lapse = BridgeHops && w.wrecked && gap > dt && gap <= 0.3f ? gap : dt;
            w.lastGround = now;
            c /= count;
            n = n.normalized;
            Vector3 u = b.At(c) + frame;
            Vector3 ut = u - n * Vector3.Dot(u, n);
            float s = ut.magnitude;
            // (what the ground is that is not paving: since 0.3.0, see Ground.Feel)
            Ground.Feel feel = FeelFor(w, c, now);
            w.dustAt = c; w.dustNormal = n; w.dustGoing = u; w.dustSpeed = s; w.dustPaved = paved * 2 > count || (feel.Hard && feel.Dust < 0.5f);
            w.dustSize = Mathf.Clamp(Size(w.vessel) * 0.25f, 0.5f, 3f);
            // ---- a round part rolling over soil is held back, as a wheel in mud is (the more, the deeper it has sunk in)
            Vector3 centre = b.V + frame;
            Vector3 centreAlong = centre - n * Vector3.Dot(centre, n);
            float vc = centreAlong.magnitude;
            // (a craft that is whole: a wreck is held back harder, below)
            if (vc > 0.3f && s < 0.6f * vc && paved * 2 <= count && !feel.Hard && !(w.wrecked && BrakeRolling))
            {
                float sink = 0f;
                foreach (Hits h in touching) if (h.ground) sink = Mathf.Max(sink, h.bite);
                float a = (Rolling + 1.5f * sink) * Mathf.Max(0f, -Vector3.Dot(g, n)) / Mathf.Max(0.2f, Frag.Slide);
                float k = Mathf.Min(0.9f, a * dt / vc);
                Vector3 axis = Vector3.Cross(n, centreAlong / vc);
                b.V -= centreAlong / vc * (vc * k);
                b.W -= axis * (Vector3.Dot(b.W, axis) * k);
            }
            // (a wreck whose middle is going along the ground is held back whether the place that touches slides, rolls or bounds: see below)
            bool tumbles = BrakeRolling && w.wrecked && vc > 1f;
            if (s < 0.5f && !tumbles) return;
            float slide = Mathf.Max(0.2f, Frag.Slide);
            float pressed = Mathf.Max(0f, -Vector3.Dot(g, n));
            float share = b.M / count;
            w.slid += (tumbles ? Mathf.Max(s, vc) : s) * dt;
            // (what touches, measured across the way the wreck goes: the scar it leaves is as wide as all of it. The way its middle goes, not
            // the way of the place that touches, which swings about as a wreck tumbles and made a scrape that ran in zigzags)
            Vector3 going = vc > 1f ? centreAlong / vc : ut / Mathf.Max(s, 1e-3f);
            Vector3 across = Vector3.Cross(n, going).normalized;
            float markLo = float.MaxValue, markHi = float.MinValue, markDeep = 0f;
            int marked = 0, markedPaved = 0;
            float heard = 0f, heardSteel = 0f;      // (the work the ground's holding it back does this step, joules: for the sound of it, see Sounds)
            // Each place that touches drags by its share of the craft's weight, the way that place is going: so a craft that slews
            // round as it slides is slowed in its turning as well, and one end dragging harder than the other turns it.
            foreach (Hits h in touching)
            {
                if (!h.ground || h.Rams(above)) continue;
                Vector3 at = h.point / h.touches, normal = (h.normal / h.touches).normalized;
                Vector3 there = b.At(at) + frame;
                Vector3 along = there - normal * Vector3.Dot(there, normal);
                float sh = along.magnitude;
                // Nothing of a wreck is a wheel. Where the place that touches is going slower than the wreck's middle (the wreck rolls over it,
                // or tumbles), the wreck is held back by its middle's speed all the same, and its turning with it: it comes down on its corners
                // and edges at every turn, and each one catches (in soil, digs in). (Until 0.2.2 a loose engine rolled and bounded three hundred
                // metres along the runway on its mounting ring, unmarked, and a pod as far over grass.)
                bool rolls = tumbles && sh < 0.8f * vc;
                if (rolls) { along = centreAlong; sh = vc; }
                if (sh < 0.3f) continue;
                // (a part's skin is taken only when something is done to it: each costs its own copy of its corners)
                Hull hull = h.hull;
                float torn = hull != null ? 1f - hull.Left : Mathf.Clamp01(h.damage);
                // (a part with no skin to tear, an engine: what stands for its tearing is how far it is worn and broken)
                bool solid = Solid(h);
                if (solid) torn = Mathf.Max(torn, Mathf.Clamp01(h.damage));
                float a, J, caught = 0f;      // (caught: the part of the drag that is an engine's catching, which holds the wreck's middle back and does not turn it over)
                // On paving a smooth skin slides (a third of its weight), a torn one gouges. An engine is steel, and all corners: it grips harder
                // from the first, harder still as it is broken, and catches on the paving as it goes, the more the faster (as set: see the wiki's
                // Limits page for what plain friction would do).
                Ground.Feel f = h.paved ? Ground.Soft : feel;
                bool hard = h.paved || f.Hard;
                if (hard)
                {
                    float grip = solid ? Mathf.Lerp(FrictionSteel * f.Steel, GougeSteel * f.Steel, Mathf.Clamp01(torn * 1.5f)) : Mathf.Lerp(FrictionPaved * f.Grip, Gouge * f.Gouge, Mathf.Clamp01(torn * 2.5f));
                    float more = (solid ? CatchPaved * f.Catch : PloughPaved * f.Grip) * sh;
                    a = (grip * pressed + more) / slide;
                    // (what bears on the paving there: its share of the craft's weight. A blow's own grip is reckoned in Blow. What the
                    // physics says the paving pushed back with in a touch was tried in its place: with it an engine doing 65 m/s stopped
                    // in 34 m, over 6 g. It was taken out without being tried by itself: a wreck held to the ground is pushed back at
                    // every step, and the pushes add up to far more than its weight)
                    // (its weight bears for as long as it was off the ground as well, if that was a moment: a wreck that skips along comes
                    // down each time as hard as the time it was up, and the paving's friction is owed on all of it. With friction only in the
                    // steps in which it touched, a pod was 180 m from where it first touched having touched for 13 m of them.)
                    float load = share * pressed * lapse;
                    // (and an engine's catching for as long likewise: what is meant to act all the way along must not act only in the
                    // steps in which something happens to touch)
                    float rub = (grip * load + (solid ? 0f : share * more * dt)) / slide;
                    caught = solid ? share * more * lapse / slide : 0f;
                    J = Mathf.Min(rub + caught, share * sh * 0.5f);
                    caught *= J / Mathf.Max(1e-6f, rub + caught);
                }
                else
                {
                    // On soil it digs in as it goes, deeper the further it slides (most of the way in within a dozen metres), down to a share
                    // of its own width; dug in, it ploughs harder. (A rocket is heavy for its width, and its skin does not ride over the
                    // ground as an aeroplane's belly does: see the Research page.)
                    // (sand lets it sink deeper, snow deeper still, packing down under it: see Ground.Feel)
                    float deepest = Mathf.Clamp(0.25f * Width(h) * f.Deep, 0.08f, 0.55f * f.Deep);
                    h.bite += (deepest - h.bite) * (1f - Mathf.Exp(-sh * dt / 12f));
                    h.onSoil = now;
                    if (hull != null) hull.Bite(-normal, h.bite);
                    // (and a torn skin scoops the earth up as it goes, which a smooth one rides over: the AAIB, of a belly torn open, "ploughing and
                    // scooping of soil into the airframe resulting in high deceleration levels"; a smooth aeroplane's belly on soft grass, about 0.4 g.
                    // Torn open and dug in, its jagged edges hold in the earth as well: a wreck that has torn its underside away does not slide far)
                    float open = Mathf.Clamp01(torn * 2.5f);
                    // (an engine's pipes, its mounting and the lip of its bell catch in the earth from the first: it is no smooth skin)
                    if (solid) open = Mathf.Max(open, 0.4f);
                    float grip = Friction * f.Friction * (1f + Anchor * f.Anchor * open * Mathf.Clamp01(h.bite / 0.15f));
                    // (a wreck that rolls or tumbles over the earth digs in at every turn and rolls out again: it ploughs, but not as
                    // one dragged through it does. Ploughing in full, the pieces of a rocket that had gone up at 70 m/s lay 25 m from where
                    // it first touched: stopped dead, at some 10 g)
                    float plough = Plough * f.Plough * sh * (1f + h.bite / (Dig * f.Deep)) * (0.4f + Scoop * f.Scoop * open) * (rolls ? RollPlough : 1f);
                    a = (grip * pressed + plough) / slide;
                    // (the friction owed for a moment off the ground, as on paving; the ploughing only while it is in the earth)
                    J = Mathf.Min(share * (a * dt + grip * pressed * (lapse - dt) / slide), share * sh * 0.5f);
                }
                if (rolls)
                {
                    // (its middle held back, and its turning by as much)
                    float k = Mathf.Min(0.9f, J / Mathf.Max(1e-6f, b.M * vc));
                    b.V -= centreAlong * k;
                    b.W *= 1f - k;
                }
                else
                {
                    // (friction where it touches, which turns the wreck over that place; the catching on its middle. The catching was
                    // first applied where the engine touched: thrown lying level, it was then off the ground again within a few tens of
                    // metres and bounded on for three hundred, see the wiki's What was tested)
                    b.Push(at, -along / sh * (J - caught));
                    if (caught > 0f) b.V -= along / sh * (caught / b.M);
                }
                heard += J * sh;
                if (solid) heardSteel += J * sh;
                // The work the drag does is done on the part that touches: it is ground away by it, from below. (Dragged along slower than
                // it could take a blow, it is only scuffed.)
                float t = h.Tolerance;
                float work = J * sh * Mathf.Clamp01((sh - 0.5f * t) / t);
                float grind = work * (hard ? GrindPaved : GrindSoil);
                // (a part with no skin to tear is worn as a whole, whichever way up it is as it tumbles: a good share of the drag's work
                // goes into breaking it, and its meshes come away one after another, see Hull.Wear; it goes altogether when it is worn through)
                float wear = solid ? work * (hard ? WearPaved : WearSoil) : 0f;
                if (work > 0f) w.wrecked = true;
                h.damage += solid ? wear / Capacity(h) : grind / Capacity(h) * 0.5f;
#if DEV
                h.spent += solid ? wear : grind * 0.5f;
#endif
                h.slidOn += sh * dt;
                h.groundWork += solid ? wear : grind;
                if (work > 0f && (hull = hull ?? HullFor(h)) != null)
                {
                    if (hull.Grind(at, normal, grind, SkinToughness(h)) > 0) h.sever = true;
                    if (solid && hull.Wear(at, normal, h.damage) > 0) h.sever = true;
                    if (!hard) hull.Bite(-normal, h.bite);
                }
                if (h.lastTouch < 0f || now - h.lastTouch > 0.5f) h.firstTouch = now;
                h.lastTouch = now;
                // the ground it marks, across the way the wreck goes: one scar for the whole wreck, as wide as all that touches (see below)
                float wide = Width(h);
                float mark = hard ? Mathf.Clamp(wide * 0.35f, 0.15f, 1.2f) : Mathf.Clamp(wide * (0.45f + 0.9f * Mathf.Sqrt(Mathf.Max(0f, h.bite) / Mathf.Max(0.1f, wide))), 0.25f, 3f);
                float off = Vector3.Dot(at - c, across);
                markLo = Mathf.Min(markLo, off - 0.5f * mark); markHi = Mathf.Max(markHi, off + 0.5f * mark);
                if (!hard) markDeep = Mathf.Max(markDeep, h.bite);
                marked++;
                // (a scrape on bare rock, as on paving; ice is scored white, drawn as a shallow scar of its own colour)
                if (h.paved || f.Kind == Ground.Kind.Rock) markedPaved++;
                // what it raises and throws: clods of earth and torn turf from soil; from paving grit, and sparks where steel drags (an engine, a heavy fitting)
                // (clods of earth, and of packed snow; not of sand, dust or ice, which go up as dust: see CrashesSmoke)
                if (!hard && f.Clods && sh > 6f && Random.value < Mathf.Clamp01(sh * dt * (0.6f + 3f * h.bite)))
                {
                    Vector3 from = at - along / sh * 0.3f + normal * 0.2f, thrown = along * Random.Range(0.25f, 0.6f) + normal * Random.Range(1f, 5f);
                    Bits.Emit(from, thrown, 2f + sh * 0.06f, Random.Range(1, 4), 0.02f, 0.12f, Bits.Kind.Clod, 0f, 0f);
                    // (the turf is torn off in slabs at the edges of the scar, and thrown aside: where there is turf)
                    if (f.Turf && Random.value < 0.6f) Bits.Emit(from + across * Random.Range(-0.5f, 0.5f) * mark, thrown + across * Random.Range(-3f, 3f), 1.5f + sh * 0.04f, Random.Range(1, 3), 0.05f, 0.2f, Bits.Kind.Turf, 0f, 0f);
                }
                if ((h.paved || f.Sparks) && sh > 8f)
                {
                    // (steel dragged fast along paving throws a stream of sparks, the more the faster and the harder it is held back; a tank's
                    // aluminium hardly any)
                    float steel = h.plan != null && h.plan.engine ? 3f : 0.12f;
                    float due = sh * dt * 0.5f * steel;
                    int sparks = (int)due + (Random.value < due - (int)due ? 1 : 0);
                    if (sparks > 0) Sparks.Emit(at + normal * 0.05f, along, normal, Mathf.Min(sparks, 8));
                    // (and bits of it: chips of metal, bolts, as it is worn)
                    if (solid && Random.value < sh * dt * 0.12f)
                        Bits.Emit(at + normal * 0.1f, along * Random.Range(0.3f, 0.7f) + normal * Random.Range(1f, 4f), 3f, Random.Range(1, 3), 0.015f, 0.07f, Random.value < 0.3f ? Bits.Kind.Bolt : Bits.Kind.Metal, 0f, 0.05f, 0f, Bits.Grip(f, h.paved));
                }
            }
            // the sound of it: as loud as the power the dragging takes
            if (dt > 0f) Sounds.Slide(w, c, Mathf.Max(s, vc), heard / dt, paved * 2 > count || feel.Hard, heardSteel / dt);
            // the ground marked by the wreck: a scar of torn earth on soil, a scrape on paving, as wide as what touches it
            if (marked > 0) Marks.Track(w, c + across * (0.5f * (markLo + markHi)), n, going, Mathf.Max(s, vc), markDeep, markHi - markLo, markedPaved * 2 > marked);
        }

        /// <summary>How wide a part is across the way it lies on the ground (metres): the narrower of its sides.</summary>
        static float Width(Hits h)
        {
            Vector3 s = h.plan != null && h.plan.ready ? h.plan.hi - h.plan.lo : h.part.prefabSize;
            float a = Mathf.Max(0.1f, s.x), b = Mathf.Max(0.1f, s.y), c = Mathf.Max(0.1f, s.z);
            // (the middle one of the three: a tank lying down is as wide as it is round)
            return Mathf.Max(Mathf.Min(a, b), Mathf.Min(Mathf.Max(a, b), c));
        }

        // ================================================================== what becomes of a part

        void Decide(Wreck w, Hits h, float now)
        {
            if (h.gone || h.part == null) return;
            Part p = h.part;
            Hull hull = h.hull;
            if (hull != null)
            {
                // what has been torn off becomes pieces; whatever is no longer joined to the rest of the skin comes away as one
                if (h.sever) foreach (List<int> loose in hull.CutLoose()) Note(Name(h) + " was torn right through");
                if (hull.removed.Count > 0)
                {
                    // (in a busy step, the pieces of what was torn off are made in the next ones: the panels are gone from the part at once,
                    // their pieces come a step or two later, where the part has got to by then)
                    // (and since 2026-11-10 behind any already waiting, and counted as the frame's one at least: made here, they did not
                    // count, and the waiting ones then had one more part's pieces made in the same frame whatever the frame had spent. A
                    // part's pieces are up to 45 ms of a crash's frame; the worst frames of a whole rocket coming down at 380 m/s by the pad
                    // were 150 to 500 ms)
                    if (Spent() || spawnLater.Count > 0) { if (!spawnLater.Contains(h)) { spawnLater.Add(h); spawnLaterWreck.Add(w); } }
                    else { SpawnTorn(w, h, hull); didSpawn = true; }
                }
                // (a part about to go altogether takes its small parts with it: they are not let go first)
                // (and an engine, whose meshes come away whole, once it is worn or crushed right through; (0.10.0) and any part crushed
                // right through, which holds nothing up any more)
                if (hull.Left < 0.15f || (hull.plan.engine && h.damage >= 1f) || (GoesOn && h.crushed >= 1f)) { h.sever = false; Break(w, h, true); return; }
                // (since 0.5.0: a crewed cabin broken open goes to pieces, and its crew with it)
                if (Crewed(p) && CabinBroken(h, hull)) { h.sever = false; h.why = (h.crushed >= CabinCrush ? "its cabin crushed in (" : "its cabin torn open (") + h.why + ")"; Break(w, h, true); return; }
                if (h.sever) { h.sever = false; if (!severing.Contains(h)) { severing.Add(h); severingWreck.Add(w); } }
            }
            else if (h.damage >= 1f || (Crewed(p) && CabinBroken(h, null))) { Break(w, h, true); return; }
            if (h.damage >= 0.3f || (hull != null && hull.Left < 0.85f)) Weaken(h);
            if (h.leaking) return;
            // A tank whose wall is breached leaks: crushed in, or holed.
            bool breached = hull != null ? (hull.Left < 0.985f || h.crushed > 0.06f) : h.damage >= 0.5f;
            if (Frag.Fires && breached && Propellant(p) > 20.0) StartLeak(w, h, now);
        }

        readonly List<Hits> spawnLater = new List<Hits>();
        readonly List<Wreck> spawnLaterWreck = new List<Wreck>();
        long stepBegan;

        /// <summary>What has been torn off a part becomes pieces and bits (torn off a burning wreck near its fire: hot, smoking, some of it alight).</summary>
        void SpawnTorn(Wreck w, Hits h, Hull hull)
        {
            Part p = h.part;
            bool fire = w != null && w.fireUntil > Time.time && w.firePart != null && w.firePart.transform != null && (w.firePart.transform.position - p.transform.position).sqrMagnitude < 36f;
            spawnHeat = fire ? 0.5f : 0f; spawnBurning = fire ? 0.15f : 0f; spawnFrom = p.transform.position;
            // (as loud as how much skin goes, by its area: see Sounds.Tear)
            float area = 0f;
            for (int k = 0; k < hull.removed.Count; k++)
            {
                int ci = hull.removed[k].Key;
                if (hull.plan != null && ci >= 0 && ci < hull.plan.cells.Length) area += hull.plan.cells[ci].area;
            }
            Sounds.Tear(p.transform.position, area);
            Spawn(w, h, hull);
            spawnHeat = 0f; spawnBurning = 0f;
        }

        /// <summary>The pieces left over from busy steps: as many as there is time for in this one (at least one part's).</summary>
        void SpawnSome()
        {
            int done = 0;
            while (spawnLater.Count > 0 && (!didSpawn || !Spent()))
            {
                Hits h = spawnLater[0];
                Wreck w = spawnLaterWreck[0];
                spawnLater.RemoveAt(0); spawnLaterWreck.RemoveAt(0);
                if (h == null || h.gone || h.part == null || h.hull == null || h.hull.removed.Count == 0) continue;
                try { SpawnTorn(w, h, h.hull); } catch (Exception ex) { Note("could not make " + Name(h) + "'s pieces: " + ex.Message); }
                didSpawn = true;
            }
        }

        readonly List<Hits> severing = new List<Hits>();
        readonly List<Wreck> severingWreck = new List<Wreck>();

        /// <summary>The parts whose skin was torn through where they are joined, let go: as many as the frame's budget leaves time for (at least one a frame).</summary>
        void SeverSome()
        {
            while (severing.Count > 0 && (!(didBreak || didSever) || !Spent()))
            {
                Hits h = severing[0];
                Wreck w = severingWreck[0];
                severing.RemoveAt(0); severingWreck.RemoveAt(0);
                // (gone meanwhile, or going: a part going takes its small parts with it, and is not let go first)
                if (h == null || h.gone || h.doomed || h.part == null || h.part.State == PartStates.DEAD || h.hull == null) continue;
                Sever(w, h, h.hull);
                didSever = true;
            }
        }

        /// <summary>
        /// Whatever held this part to the parts beside it and is gone lets go of them: its parent, if the skin round where it is joined to
        /// it is torn away; any part joined to it, likewise. (A tank torn right through has its far end come away with what hangs from it.)
        /// </summary>
        void Sever(Wreck w, Hits h, Hull hull)
        {
            long began = Prof.Now;
            try { SeverNow(w, h, hull); }
            finally { Prof.Add(Prof.Sever, began); }
        }

        void SeverNow(Wreck w, Hits h, Hull hull)
        {
            Part p = h.part;
            // (judged against what was there: the skin round where they are joined, out to most of the part's width, all but gone. A ring or an
            // open end has no skin at the very middle to begin with, and is not let go for that)
            float reach = Mathf.Max(0.4f, 0.45f * Width(h));
            if (p.parent != null)
            {
                Vector3 at = JoinedAt(p, p.parent);
                if (hull.HeldAt(at, reach) < 0.25f)
                {
                    TornAway++; Did("a part torn away");
                    Note(Name(h) + " is torn away from " + (p.parent.partInfo != null ? p.parent.partInfo.title : "the part it hung from"));
                    // (the skin round the join torn through: a quarter of the part's skin, at most 3 m², about eight panels of a
                    // full-size tank, as loud as a tear gets nearly; a small part's less)
                    Sounds.Tear(p.transform.position, hull.plan != null ? Mathf.Min(3f, 0.25f * hull.plan.area) : 3f);
                    long td = Prof.Now;
                    Parting(p);
                    try { p.decouple(); } catch (Exception ex) { Note("could not part " + Name(h) + ": " + ex.Message); }
                    Prof.Add(Prof.Dies, td);
                }
            }
            for (int k = p.children.Count - 1; k >= 0; k--)
            {
                Part child = p.children[k];
                if (child == null) continue;
                Vector3 at = JoinedAt(p, child);
                if (hull.HeldAt(at, reach) >= 0.25f) continue;
                TornAway++; Did("a part torn away");
                Note((child.partInfo != null ? child.partInfo.title : "a part") + " is torn away from " + Name(h));
                long td = Prof.Now;
                Parting(child);
                try { child.decouple(); } catch (Exception ex) { Note("could not part them: " + ex.Message); }
                Prof.Add(Prof.Dies, td);
            }
        }

        // ---- a part torn away is not flung. When a part is let go from the one it was joined to, the two may still overlap where
        // they met (a duct, a strut or a small part tucked into a tank), and the physics pushes them apart at once, as hard as it
        // takes to clear the overlap in a step: seen 2026-11-03, a 50 kg fuel duct torn from a tank in a slide at 50 m/s going
        // 230 m/s the next step, before anything had struck it. Nothing in a crash throws a part so; the skin's own tearing gives
        // it a few metres a second. So for a few steps after it is let go, a part's speed (over the ground, the game's moving frame
        // put back) is held within PartedMost of what it had as it went, and its turning within PartedSpin; what a blast or a blow
        // gives it in those steps up to that is kept.
        public static float PartedMost = 25f, PartedSpin = 25f;
        const int PartedSteps = 4;
        static readonly Part[] parted = new Part[32];
        static readonly Vector3[] partedWas = new Vector3[32];
        static readonly int[] partedLeft = new int[32];
        static int partedCount;
#if DEV
        internal static int PartedHeld;
        internal static float PartedWorst;
#endif

        static void Parting(Part p)
        {
            if (p == null || p.rb == null || partedCount >= parted.Length) return;
            parted[partedCount] = p;
            partedWas[partedCount] = p.rb.velocity + (Vector3)Krakensbane.GetFrameVelocity();
            partedLeft[partedCount] = PartedSteps;
            partedCount++;
        }

        /// <summary>(every step) the parts let go of lately held to the speed they went with, give or take PartedMost.</summary>
        static void HoldParted()
        {
            if (partedCount == 0) return;
            Vector3 frame = (Vector3)Krakensbane.GetFrameVelocity();
            for (int k = partedCount - 1; k >= 0; k--)
            {
                Part p = parted[k];
                if (p != null && p.rb != null && !p.packed)
                {
                    Vector3 now = p.rb.velocity + frame, gained = now - partedWas[k];
                    if (gained.sqrMagnitude > PartedMost * PartedMost)
                    {
                        p.rb.velocity = partedWas[k] + gained.normalized * PartedMost - frame;
#if DEV
                        PartedHeld++;
                        PartedWorst = Mathf.Max(PartedWorst, gained.magnitude);
                        Note((p.partInfo != null ? p.partInfo.title : "a part") + " let go would have been flung " + gained.magnitude.ToString("F0") + " m/s: held to " + PartedMost.ToString("F0"));
#endif
                    }
                    if (p.rb.angularVelocity.sqrMagnitude > PartedSpin * PartedSpin) p.rb.angularVelocity = p.rb.angularVelocity.normalized * PartedSpin;
                    if (--partedLeft[k] > 0) continue;
                }
                partedCount--;
                parted[k] = parted[partedCount]; partedWas[k] = partedWas[partedCount]; partedLeft[k] = partedLeft[partedCount];
                parted[partedCount] = null;
            }
        }

        /// <summary>Where, in a part's own axes, another part beside it is joined to it.</summary>
        static Vector3 JoinedAt(Part p, Part other)
        {
            AttachNode node = p.FindAttachNodeByPart(other);
            if (node != null) return node.position;
            // (fixed to its side: where the other's own point of attachment is)
            if (other.srfAttachNode != null && other.parent == p) return p.transform.InverseTransformPoint(other.transform.TransformPoint(other.srfAttachNode.position));
            if (p.srfAttachNode != null && p.parent == other) return p.srfAttachNode.position;
            return p.transform.InverseTransformPoint(other.transform.position);
        }

        /// <summary>
        /// A hurt part bends before it breaks: what holds it to the part it hangs from is softened as it is hurt (and as the skin there is torn),
        /// down to a twelfth of its stiffness, so that a booster droops and a tank folds at a tear before either comes away. (THE FINALS
        /// has a state between whole and loose for the same reason: see the Research page.) Parts held rigidly by the game are left as they are.
        /// </summary>
        internal static void Weaken(Hits h)
        {
            Part p = h.part;
            PartJoint joint = p.attachJoint;
            if (joint == null || joint.joints == null) return;
            float keep = Keep(h);
            if (keep > h.stiffness - 0.05f) return;
            h.stiffness = keep;
            Drive(h, joint, keep, false);
        }

        /// <summary>What is left of the stiffness of what holds a part to its parent, as hurt as it is and as torn as its skin is there.</summary>
        static float Keep(Hits h)
        {
            Part p = h.part;
            float hurt = Mathf.Clamp01((h.damage - 0.3f) / 0.45f);
            if (h.hull != null && h.hull.plan != null && p.parent != null)
                hurt = Mathf.Max(hurt, 1f - h.hull.HeldAt(JoinedAt(p, p.parent), Mathf.Max(0.3f, 0.8f * h.hull.plan.edge)));
            return 1f - 0.92f * Mathf.Clamp01(hurt);
        }

        /// <summary>The joints that hold a part to its parent set to so much of their stiffness; all of it (since 0.9.0, mended): each
        /// as it was before it was first softened (see Hits.drives), those the game has made afresh since left as the game made them.
        /// Made stiffer (mended in part), only those this has softened.</summary>
        static void Drive(Hits h, PartJoint joint, float keep, bool stiffer)
        {
            float spring = joint.stiffness * keep;
            foreach (ConfigurableJoint j in joint.joints)
            {
                if (j == null) continue;
                JointDrive x = j.angularXDrive, yz = j.angularYZDrive;
                if (keep >= 0.999f)
                {
                    if (h.drives.TryGetValue(j, out JointDrive[] was)) { j.angularXDrive = was[0]; j.angularYZDrive = was[1]; }
                    continue;
                }
                if (float.IsInfinity(x.positionSpring) || x.positionSpring <= 0f) continue;
                if (stiffer && !h.drives.ContainsKey(j)) continue;
                if (!h.drives.ContainsKey(j))
                {
                    if (h.drives.Count >= 8) { var dead = new List<ConfigurableJoint>(); foreach (ConfigurableJoint k in h.drives.Keys) if (k == null) dead.Add(k); foreach (ConfigurableJoint k in dead) h.drives.Remove(k); }
                    h.drives[j] = new[] { x, yz };
                }
                // (a little damping as well, so that it does not wobble about on a soft spring)
                x.positionSpring = spring; x.positionDamper = spring * 0.04f;
                yz.positionSpring = spring; yz.positionDamper = spring * 0.04f;
                j.angularXDrive = x; j.angularYZDrive = yz;
            }
        }

        /// <summary>
        /// (Since 0.9.0) What holds a mended part to its parent given back as much as mending gave back (see Mending): as stiff as it is
        /// now hurt, and wholly, as it was first, once nothing is left of its hurt.
        /// </summary>
        internal static void Stiffen(Hits h)
        {
            if (h == null || h.part == null || h.stiffness >= 0.999f) return;
            float keep = Keep(h);
            if (keep < 0.999f && keep <= h.stiffness + 0.01f) return;
            if (keep >= 0.999f) keep = 1f;
            h.stiffness = keep;
            PartJoint joint = h.part.attachJoint;
            if (joint != null && joint.joints != null) Drive(h, joint, keep, true);
        }

        /// <summary>(Since 0.9.0) A mended part's leaks stopped, and it may split again (see Mending).</summary>
        internal static void Seal(Hits h)
        {
            if (h == null) return;
            h.leaking = false;
            if (Instance != null) Instance.leaks.RemoveAll(l => l.h == h);
        }

        // ---- what is in a tank decides how it goes up (see GoUp, BreakNow and StartLeak)
        //
        // The pieces of a burst tank leave at about the square root of twice the energy that goes into their motion over the casing's mass,
        // and that energy goes with what was in it, a kilogram of it at a time. Fuel and oxidiser sprayed together and lit go off: the Project
        // PYRO tests of the 1960s, rocket stages dropped and burst on purpose, found a few per cent of TNT's 4.6 MJ a kilogram, some hundred
        // kilojoules a kilogram of propellant, of which about half a per cent drives the casing (500 J a kilogram), so that a full tank,
        // some eight times its dry mass in propellant, throws its petals out at about 90 m/s, within the 20 to 150 m/s fragments of burst
        // vessels and stages are found at. Monopropellant decomposing all at once does about half that; solid propellant broken up burns
        // more than it goes off, a fifth; and fuel with no oxidiser of its own, an aeroplane's kerosene, does not go off at all: it burns as a
        // ball of fire whose push is little more than the gas it heats, a tenth (the wing tanks of airliners that burn after a crash leave
        // the skin about them and their wreckage lying close by).
        public static float BurstBiprop = 500f, BurstMono = 250f, BurstSolid = 100f, BurstFuel = 50f;
        // (and the speed held between these, metres a second: a few kilograms in a big tank still blow its torn skin off, and nothing a
        // burst throws goes faster than the fastest fragments found of burst vessels)
        public static float BurstLeast = 12f, BurstMost = 150f;
        // Fuel alone going up leaves at least this share of the skin it had, and its blast pushes the pieces about it by this share of a
        // propellant burst's and the craft by this share: a fireball, not an explosion.
        public static float FuelLeave = 0.85f, FuelBlast = 0.2f, FuelShove = 0.3f;
        // Whether a split tank in air catches: less often in a slow crash than a fast one. Fires after aeroplane crashes come in some 15 to 30
        // per cent of those that are survivable, at the speeds of a landing gone wrong, and in nearly all of those at the speed of flight, when
        // the fuel is thrown out as a mist (the FAA's and the NTSB's surveys of post-crash fire). So: this share at CatchSlow m/s and below,
        // rising smoothly by CatchRise more to CatchFast m/s and above, and never more than CatchMost.
        public static float CatchBase = 0.3f, CatchRise = 0.8f, CatchSlow = 12f, CatchFast = 50f, CatchMost = 0.97f;
        // (off: every tank goes up as it used to, whatever is in it, and catches three times in four, for comparing)
        public static bool BurstByPropellant = true;
        // (what is in a tank, for how it goes up)
        const int FuelOnly = 0, Biprop = 1, Monoprop = 2, SolidProp = 3;
        internal static readonly string[] ContentsSaid = { "fuel alone", "fuel and oxidiser", "monopropellant", "solid propellant" };
#if DEV
        // (development build, see Tests.Burst: the last burst, and the leaks since last cleared, by how hard their tank was struck: under 20,
        // 20 to 50 and over 50 m/s, how many began in air and how many of those caught, and how many were hypergolic)
        internal static string BurstPart = "";
        internal static int BurstContents = -1, BurstFirstId, BurstLastId;
        internal static float BurstFuelKg, BurstDryKg, BurstEnergy, BurstSpeed, BurstLeaveShare, BurstPush, BurstShove, BurstFrameKick, BurstWhen;
        internal static CelestialBody BurstBody;
        internal static double BurstLat, BurstLon, BurstAlt;
        internal static readonly int[] LeaksInAir = new int[3], LeaksLit = new int[3];
        internal static int LeaksHypergolic, LeaksCrushed, LeaksNoAir, LeaksNoAirLit;
#endif

        /// <summary>What is in a tank, for how it goes up: fuel and oxidiser, monopropellant, solid propellant, or fuel alone.</summary>
        static int Contents(Part p, double fuel)
        {
            if (Oxidiser(p) > 1.0) return Biprop;
            if (Propellant(p, true) > fuel * 0.5) return SolidProp;
            if (Mono(p) > Math.Max(1.0, fuel) * 0.5) return Monoprop;
            return FuelOnly;
        }

        /// <summary>The energy a kilogram of what is in a tank gives its pieces' motion as it goes up (joules; see BurstBiprop).</summary>
        static float BurstEnergyOf(int contents) => contents == Biprop ? BurstBiprop : contents == Monoprop ? BurstMono : contents == SolidProp ? BurstSolid : BurstFuel;

        /// <summary>
        /// How fast a tank going up throws its pieces out: the square root of twice the energy its propellant gives their motion over its own
        /// dry mass as built (kilograms both), held between BurstLeast and BurstMost.
        /// </summary>
        static float BurstSpeedOf(Hits h, int contents, double fuelKg)
        {
            float dry = Mathf.Max(1f, FullMass(h) * 1000f);
            return Mathf.Clamp(Mathf.Sqrt(2f * BurstEnergyOf(contents) * (float)fuelKg / dry), BurstLeast, Mathf.Max(BurstLeast, BurstMost));
        }

        /// <summary>
        /// Whether a tank's fuel and oxidiser light each other as they meet: nitrogen tetroxide with any of the hydrazines (MMH, UDMH,
        /// Aerozine 50, hydrazine itself) catches within milliseconds, without a spark or any air. By the resources' names, so that a mod
        /// that adds them needs nothing of this one.
        /// </summary>
        static bool Hypergolic(Part p)
        {
            if (p == null || p.Resources == null) return false;
            bool nto = false, hydrazine = false;
            for (int i = 0; i < p.Resources.Count; i++)
            {
                PartResource r = p.Resources[i];
                if (r == null || r.amount <= 0) continue;
                string name = r.resourceName;
                if (name == "NTO") nto = true;
                else if (name == "MMH" || name == "UDMH" || name == "Aerozine50" || name.IndexOf("Hydrazine", StringComparison.OrdinalIgnoreCase) >= 0) hydrazine = true;
            }
            return nto && hydrazine;
        }

        /// <summary>The chance a split tank in air catches, by how hard it was struck (see CatchBase): the smooth step of the speed between CatchSlow and CatchFast.</summary>
        internal static float Catch(float hardest)
        {
            float x = Mathf.Clamp01((hardest - CatchSlow) / Mathf.Max(0.1f, CatchFast - CatchSlow));
            return Mathf.Min(CatchMost, CatchBase + CatchRise * x * x * (3f - 2f * x));
        }

        static double Oxidiser(Part p)
        {
            double kg = 0;
            if (p != null && p.Resources != null)
                foreach (PartResource r in p.Resources)
                    if (r != null && r.info != null && r.amount > 0 && Keystone.Propellants.IsOxidiser(Keystone.Propellants.What(r.resourceName)))
                        kg += r.amount * r.info.density * 1000.0;
            return kg;
        }

        /// <summary>
        /// (Since 2026-11-30, not released yet: ksp-volumetric-explosions issue 6.) Whether there is air about a part for things to burn
        /// in: with oxygen in it, and above 5 kPa (as a leak has always been told). Where there is none (Duna, Eve, the Mun, high up),
        /// only what has its own oxidiser in it burns: solid propellant, wherever its pieces come down, and fuel for as long as
        /// its oxidiser is there with it (see BurnsOn). Until then only the leak itself was told so: the pool under it, the
        /// wreck, its pieces and their shreds all burned there as they do on Kerbin, the wreck for a quarter of a minute and more.
        /// </summary>
        static bool Breathes(Part p)
        {
            CelestialBody body = p != null && p.vessel != null ? p.vessel.mainBody : null;
            return body != null && body.atmosphere && body.atmosphereContainsOxygen && p.vessel.staticPressurekPa > 5.0;
        }

        /// <summary>How long a wreck burns on where a part of it went up (seconds): as given where there is air to burn in, or if it was
        /// solid propellant; a second and a half to four where what was in it had to burn with its own oxidiser; not at all where it had none.</summary>
        static float BurnsOn(bool breathes, bool solid, bool oxidiser, float least, float most)
            => breathes || solid ? Random.Range(least, most) : oxidiser ? Random.Range(1.5f, 4f) : 0f;

        static double Mono(Part p)
        {
            double kg = 0;
            if (p != null && p.Resources != null)
                foreach (PartResource r in p.Resources)
                    if (r != null && r.info != null && r.amount > 0 && MonoLike(Keystone.Propellants.What(r.resourceName))) kg += r.amount * r.info.density * 1000.0;
            return kg;
        }

        /// <summary>(Since 0.3.0.) Whether a resource lies on the ground as a liquid when it runs out: not one kept frozen (liquid hydrogen,
        /// oxygen and methane boil away at once), nor a solid or a gas. (Names read as Keystone reads them since 2026-12-23: "CooledLOX"
        /// lay in pools until then, and hydrogen peroxide, a liquid, boiled away for the hydrogen in its name.)</summary>
        static bool Pools(PartResource r)
        {
            string name = r.resourceName;
            Keystone.Stuff s = Keystone.Propellants.What(name);
            return !(s == Keystone.Stuff.Solid || Keystone.Propellants.IsCold(s) || s == Keystone.Stuff.Inert || s == Keystone.Stuff.Electric
                     || name.IndexOf("Gas", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        /// <summary>Whether a resource feeds a fire: anything but charge, air, ore, water, the gases that do not burn and a reactor's
        /// fuel (a name not known is taken as one that does, as it always was).</summary>
        static bool Burns(PartResource r)
        {
            if (r == null || r.info == null) return false;
            return Keystone.Propellants.CanBurn(Keystone.Propellants.What(r.resourceName));
        }

        /// <summary>What goes off by itself, as a monopropellant does: the game's own, hydrazine, hydrogen peroxide.</summary>
        static bool MonoLike(Keystone.Stuff s) => s == Keystone.Stuff.Mono || s == Keystone.Stuff.Hydrazine || s == Keystone.Stuff.Peroxide;

        /// <summary>Kilograms of whatever in the part burns.</summary>
        public static double Propellant(Part p, bool solidOnly = false)
        {
            double kg = 0;
            if (p == null || p.Resources == null) return 0;
            foreach (PartResource r in p.Resources)
            {
                if (r == null || r.info == null || r.amount <= 0) continue;
                string name = r.resourceName;
                bool solid = Keystone.Propellants.What(name) == Keystone.Stuff.Solid;
                if (solidOnly && !solid) continue;
                if (!Burns(r)) continue;
                kg += r.amount * r.info.density * 1000.0;
            }
            return kg;
        }

        void StartLeak(Wreck w, Hits h, float now)
        {
            Part p = h.part;
            h.leaking = true;
            Split++; Did("a tank split");
            Vector3 c = h.touches > 0 ? h.point / h.touches : p.transform.position;
            Vector3 out_ = c - p.transform.position;
            if (out_.sqrMagnitude < 1e-4f) out_ = Random.onUnitSphere;
            var leak = new Leak
            {
                h = h, wreck = w, local = p.transform.InverseTransformPoint(c), dir = p.transform.InverseTransformDirection(out_.normalized),
                began = now, had = Propellant(p),
            };
            // The worse the split, the sooner what is left goes up: a moment to a second and a half. (In the 1984 crash of a Boeing 720
            // flown into the ground for the purpose, fuel from a torn tank caught a tenth of a second after the engine beside it was
            // smashed: see the Research page.)
            float worst = h.hull != null ? Mathf.Clamp01((1f - h.hull.Left) * 3f + h.crushed) : Mathf.Clamp01((h.damage - 0.5f) * 2f);
            leak.until = now + Mathf.Lerp(1.6f, 0.4f, worst) * Random.Range(0.8f, 1.2f);
            bool oxygen = Breathes(p);
            bool oxidiser = Oxidiser(p) > 1.0;
            // Whether it catches. In air there is everything it needs, and a crash makes sparks and hot metal enough, more often the harder
            // it was: a slow crash spills its fuel as a pool that a spark may or may not find (a Boeing 777 that came down short at Heathrow
            // in 2008 tore a tank open and nothing caught), a fast one throws it out as a mist through hot, torn metal, and that nearly always
            // catches (see CatchBase). Where there is no oxygen to burn in, only a tank with its own oxidiser burns, and then it does: fuel and
            // oxidiser sprayed together off torn metal.
            // ((0.11.0) how often is the player's, too: "Fire chance")
            float often = Frag.Times(Frag.Burning);
            leak.lit = oxygen ? Random.value < (BurstByPropellant ? Catch(h.hardest) : 0.75f) * often : oxidiser && Random.value < often;
            // Crushed right through, a full tank does not leak for a moment: it bursts, and what comes out catches at once, as at the Boeing 720's
            // tenth of a second (a rocket driven straight into the ground goes up as it hits).
            if (h.crushed >= 1f && (oxygen || oxidiser)) { leak.lit = Random.value < (oxygen ? 0.95f : 1f) * often; leak.until = now + Random.Range(0.03f, 0.12f); }
            // Fuel and oxidiser that light each other (see Hypergolic) catch the moment they meet, in air or not, a hundredth of a second or
            // so after the tank splits: there is no leaking first.
            bool hypergolic = BurstByPropellant && Hypergolic(p);
            if (hypergolic) { leak.lit = true; leak.until = now + Random.Range(0.01f, 0.05f); }
            // (a pool on the ground is fed by the air over it: with no oxygen in that, it goes out, unless what is spilt lights itself)
            leak.pools = oxygen || hypergolic;
            // What is in it decides how it looks: solid propellant does not run out, it burns through the split, white; monopropellant burns pale and clean.
            double solid = Propellant(p, true), all = Math.Max(1.0, leak.had);
            if (solid > all * 0.5) { leak.lit = true; leak.tint = 1; leak.shade = 0.8f; leak.warm = 0.05f; }
            else if (Mono(p) > all * 0.5) { leak.tint = 2; leak.shade = 0.75f; leak.warm = 0f; }
            // One that does not catch runs out for longer and does not go up: what is left in the tank is still there when it stops.
            if (!leak.lit) leak.until = now + Random.Range(5f, 9f);
            leaks.Add(leak);
#if DEV
            int fast = h.hardest < 20f ? 0 : h.hardest < 50f ? 1 : 2;
            if (oxygen) { LeaksInAir[fast]++; if (leak.lit) LeaksLit[fast]++; }
            else { LeaksNoAir++; if (leak.lit) LeaksNoAirLit++; }
            if (hypergolic) LeaksHypergolic++;
            if (h.crushed >= 1f) LeaksCrushed++;
#endif
            Note(Name(h) + " split and is leaking (" + leak.had.ToString("F0") + " kg in it" + (leak.lit ? (hypergolic ? ", alight at once (hypergolic)" : ", alight") : "") + ", struck at " + h.hardest.ToString("F0") + " m/s)");
        }

        /// <summary>
        /// (Since 0.3.0.) Fuel spilt and alight burns where it lies, as a pool fire: a flame as wide as the pool and as tall as the lore of
        /// pool fires has it (Heskestad's mean flame height, L = 0.235 Q^0.4 - 1.02 D, Q the fire's heat in kilowatts: kerosene burning
        /// 0.055 kg a square metre a second, 43 MJ a kilogram, seven tenths of it in a sooty flame), some 31 m for a pool 28 m across and
        /// 5 m for one 2 m across, under thick black smoke that goes on up as a column; burning until the fuel is gone (see
        /// Marks.Burning). Through the explosions mod: without it, nothing burns.
        /// </summary>
        // (2026-12-05, p129: the fuel burns away here, every physics step; the flame is said once a frame, in Asked (SayPools).
        // Said every step, a pool's fire was laid as many times over as the frame had steps, its heat and soot summed where the
        // simulated air lays them: five times in a film of ten frames a second, and not at all in a frame with no step, its
        // flame blinking out. ksp/build/run_s201, the pad crashes: each pool's flame handed to the picture five times.)
        void Pools(float dt)
        {
            if (!hooked) return;
            for (int k = 0; k < 6; k++)
                if (!Marks.Burning(k, dt, out Vector3 _, out Vector3 _, out float _, out int _, out float _, out Transform _)) break;
        }

        /// <summary>Once a frame (Asked): each pool alight, said to the explosions mod as its flame and smoke (Marks.Burning with no time burns nothing).</summary>
        void SayPools()
        {
            if (!hooked) return;
            for (int k = 0; k < 6; k++)
            {
                if (!Marks.Burning(k, 0f, out Vector3 at, out Vector3 up, out float radius, out int id, out float left, out Transform lies)) break;
                float heat = 0.055f * Mathf.PI * radius * radius * 43000f * 0.7f;
                float tall = Mathf.Clamp(0.235f * Mathf.Pow(heat, 0.4f) - 2.04f * radius, 1.5f, 40f);
                // (the flame is worked out in a patch of air held to the ground under it: given nothing to go along with, the explosions
                // mod draws a fire's smoke alone, and the first pool fires were a low ball of smoke with no flame. Their smoke hung three
                // seconds, and never made a column)
                try { Feed.Burn(id, at + up * 0.1f, up, Vector3d.zero, Mathf.Max(0.3f, 0.85f * radius), tall, 1f, Mathf.Clamp01(left / 50f + 0.3f), 0.04f, 0.3f, 12f + 2f * Mathf.Min(radius, 14f), 0, 1f, lies, Feed.Burning); }
                catch (Exception) { hooked = false; return; }
            }
        }

        void Leaks(float dt, float now)
        {
            PuddlesCatch(now);
            int wentUp = 0;
            for (int n = pourings.Count - 1; n >= 0; n--)
            {
                Pouring pour = pourings[n];
                if (pour.on == null || pour.on.State == PartStates.DEAD || pour.left < 1f) { pourings.RemoveAt(n); continue; }
                float out_ = pour.left * (1f - Mathf.Exp(-dt / pour.empties));
                pour.left -= out_;
                pour.flow = out_ / Mathf.Max(dt, 1e-4f);
            }
            for (int n = leaks.Count - 1; n >= 0; n--)
            {
                Leak leak = leaks[n];
                Hits h = leak.h;
                if (h == null || h.part == null || h.gone || h.part.State == PartStates.DEAD) { leaks.RemoveAt(n); continue; }
                Part p = h.part;
                // What runs out: a third or so of it a second, the rest still in it when it goes.
                double lost = 0, liquid = 0;
                float share = 1f - Mathf.Exp(-dt / leak.empties);
                if (p.Resources != null)
                    foreach (PartResource r in p.Resources)
                    {
                        if (!Burns(r) || r.amount <= 0) continue;
                        double out_ = r.amount * share;
                        r.amount -= out_;
                        lost += out_ * r.info.density;           // tonnes
                        if (Pools(r)) liquid += out_ * r.info.density;
                    }
                leak.flow = (float)(lost / Math.Max(dt, 1e-4f));
                CatchAlong(leak, p, now);
                // ((0.10.0) what streams out of a tank torn open in flight catches from another that goes up beside it, if it can burn there)
                if (leak.aloft && !leak.lit && bursts.Count > 0 && now - leak.began > 0.04f && (Breathes(p) || Oxidiser(p) > 1.0) && Propellant(p) > 5.0
                    && Beside(p.transform.TransformPoint(leak.local), now))
                {
                    leak.lit = true;
                    leak.until = Mathf.Min(leak.until, now + Random.Range(0.05f, 0.3f));
                    Note(Name(h) + ": what streams out of it catches from the one beside it");
                }
                // (since 0.3.0: what runs out falls to the ground under the hole, if it is within forty metres, and stains it;
                // and alight, it burns there as a pool: see Marks.Spill)
                if (liquid > 0 && !leak.aloft && (Frag.Spills == null || Frag.Spills.Value))
                {
                    Vector3 hole = p.transform.TransformPoint(leak.local), up = FlightGlobals.getUpAxis(p.vessel != null ? p.vessel.mainBody : FlightGlobals.currentMainBody, hole);
                    if (Physics.Raycast(hole + up * 0.3f, -up, out RaycastHit below, 40f, 1 << 15, QueryTriggerInteraction.Ignore))
                        Marks.Spill(leak, below.point, up, (float)(liquid * 1000.0), leak.lit && leak.pools, Paved(below.collider));
                }
                // and it pushes the craft the other way, as anything let out under pressure does
                Rigidbody rb = BodyOf(p);
                if (rb != null && leak.flow > 0f)
                {
                    Vector3 at = p.transform.TransformPoint(leak.local), way = p.transform.TransformDirection(leak.dir);
                    rb.AddForceAtPosition(-way * leak.flow * 25f, at, ForceMode.Force);
                }
                if (now >= leak.until)
                {
                    // (one tank goes up a step at most: crushed together, a craft's tanks went up in the same step, each with its
                    // explosion, its skin blown off and its pieces, and the step took 10 to 30 ms on the PC, 2026-10-24. One a step
                    // they go up 20 ms apart, as close as their own times had them; the one held back leaks a step longer)
                    // (and since one budget a frame for what can wait, one a frame where the frame's budget is spent: two steps in a
                    // frame each sent a tank up)
                    if (leak.lit && (wentUp > 0 || (didGoUp && Spent()))) continue;
                    leaks.RemoveAt(n);
                    // (alight, the rest goes up; not, it has simply run out, and the split tank is left as it is)
                    if (leak.lit) { GoUp(leak.wreck, h, leak); wentUp++; didGoUp = true; }
                    else Note(Name(h) + " has stopped leaking: nothing caught");
                }
            }
        }

        /// <summary>
        /// A split tank's propellant goes up: the game's own explosion where the tear is (made, with the explosions mod, from what was in it), the
        /// skin round the tear blown away, the rest left blackened and bent back, and the wreck burning. A tank with almost nothing left of its
        /// skin, or one this mod cannot tear, goes altogether.
        /// </summary>
        void GoUp(Wreck w, Hits h, Leak leak)
        {
            Part p = h.part;
            Hull hull = HullFor(h);
            if (hull == null || p == null) { Break(w, h, false); return; }
            double fuel = Propellant(p);
            Vector3 at = p.transform.TransformPoint(leak.local);
            float impact = Mathf.Max(h.hardest, w != null ? w.body.V.magnitude : 0f);
            // What was in it, and so how fast it throws its pieces out (see BurstBiprop): worked out before what is in it is gone. A full
            // tank of fuel and oxidiser, eight times its dry mass, throws them at some 90 m/s; the same of kerosene alone at under 30.
            int contents = Contents(p, fuel);
            // (and, while it is all still there, whether it can burn on: see Breathes)
            bool breathes = Breathes(p), oxidiser = Oxidiser(p) > 1.0;
            bool fuelOnly = BurstByPropellant && contents == FuelOnly;
            float burstSpeed = BurstByPropellant ? BurstSpeedOf(h, contents, fuel) : 0f;
            Burst++; Did("a tank gone up");
            long t = Prof.Now;
            try
            {
                string title = p.partInfo != null ? p.partInfo.title : p.name;
                GameEvents.onCrash.Fire(new EventReport(FlightEvents.CRASH, p, title, Localizer.Format("#autoLOC_438839"), 0, "", impact));
            }
            catch (Exception) { }
            Prof.Add(Prof.Events, t);
            t = Prof.Now;
            if (hooked && !noBurst)
            {
                try { Feed.Burst(p, at, impact, false); }
                catch (Exception) { noBurst = true; }
            }
            FXMonger.Explode(p, at, Mathf.Max(0.3f, p.explosionPotential));
            Prof.Add(Prof.Explode, t);
            // What was in it is gone: burned, or thrown out burning. (Solid propellant broken up burns on with its pieces.)
            bool solid = Propellant(p, true) > fuel * 0.5;
            if (p.Resources != null)
                foreach (PartResource r in p.Resources)
                    if (Burns(r)) r.amount = 0;
            Vector3 up = p.vessel != null ? (Vector3)FlightGlobals.getUpAxis(p.vessel.mainBody, at) : Vector3.up;
            // The more there was, the more of the skin goes: from two thirds left for a few kilograms to a fifth for tonnes.
            float leave = Mathf.Clamp(0.62f - 0.11f * Mathf.Log10(1f + (float)fuel / 20f), 0.2f, 0.62f);
            // (and the harder it was crushed first, the less: a tank driven straight into the ground leaves next to nothing)
            leave *= 1f - 0.8f * Mathf.Clamp01((h.crushed - 0.4f) / 0.8f);
            // (fuel alone burns, it does not go off: the skin about the split is scorched and bent, and most of it stays on)
            if (fuelOnly) leave = Mathf.Max(leave, FuelLeave);
            leave = Mathf.Min(leave, hull.Left);
            t = Prof.Now;
            hull.BlowOff(at, leave, up);
            // (half the time a torn tank's far end comes away as one: its first crack runs along it and then round it, and the end, a dome and a
            // length of shell, is driven off along the tank's axis by what escapes, as burst pressure vessels' end caps are: see the Research page)
            // (not by fuel alone burning: there is no pressure behind the end to drive it off)
            Vector3 axisWorld = Vector3.zero;
            if (!fuelOnly && Random.value < 0.5f && Frames.Round(hull.plan, out float tankRadius, out float tankLength))
            {
                Vector3 axis = p.transform.up;
                float side = Vector3.Dot(at - p.transform.TransformPoint(hull.plan.mid), axis) >= 0f ? -1f : 1f;      // the end away from the tear
                if (hull.CutRing(p.transform.TransformPoint(hull.plan.mid) + axis * (side * tankLength * Random.Range(0.18f, 0.32f)), axis) > 0) axisWorld = axis * side;
            }
            hull.CutLoose();
            Prof.Add(Prof.BlowOff, t);
            // (the end cap goes off along the axis at a third to three fifths of the petals' speed: it is heavier, and driven by the gas
            // behind it rather than torn off in it)
            spawnCutKick = axisWorld * (BurstByPropellant ? burstSpeed * Random.Range(0.35f, 0.6f) : Random.Range(6f, 16f));
            spawnHeat = 1f; spawnBurning = solid ? 0.85f : breathes ? 0.55f : 0f; spawnFrom = at; spawnBurstSpeed = burstSpeed;
            // (the pieces made from here on are this burst's: already thrown by it, they are not pushed by its blast again, below)
            int before = Piece.LastId;
            Spawn(w, h, hull);
            spawnHeat = 0f; spawnBurning = 0f; spawnCutKick = Vector3.zero; spawnBurstSpeed = 0f;
            float fire = (float)fuel * 0.9f;
            float R = 1.75f * Mathf.Pow(Mathf.Max(1f, fire), 0.29f);
            float push = Mathf.Min(30f, 5f + 3f * Mathf.Sqrt(fire / 100f)) * (fuelOnly ? FuelBlast : 1f);
            float shove = Mathf.Min(2f, 0.4f + 0.2f * Mathf.Sqrt(fire / 200f)) * (fuelOnly ? FuelShove : 1f);
            Piece.Blast(at, R * 2.2f, push, BurstByPropellant ? before : int.MaxValue);
            ShoveCraft(at, R * 1.5f, shove, p.vessel);
            Blasted(at, Mathf.Max(25f, R * 2.2f));
            // The wreck burns on where it went up, and goes on burning as it slides: what spilled is alight in the torn structure.
            float burnsOn = BurnsOn(breathes, solid, oxidiser, 14f, 26f);
            if (w != null && burnsOn > 0f)
            {
                float now = Time.time;
                if (w.fireUntil < now || R > w.fireBig * 0.8f) { w.firePart = p; w.fireLocal = leak.local; w.fireBegan = now; }
                w.fireUntil = Mathf.Max(w.fireUntil, now + burnsOn);
                w.fireBig = Mathf.Max(w.fireBig, R);
            }
            hull.Scorch(at, 0.6f * hull.plan.size);
            // (and the bones of it: arcs of its rings and bent stringers)
            // (a step or two later: the burst and its panels in this one, the frame's other work and the craft parting in the next ones, so that
            // no one frame has it all to do)
            HullPlan plan = hull.plan;
            Vector3 local = p.transform.InverseTransformPoint(at);
            // (thrown out with the petals, a little slower: torn out of the skin they held, they are let go of last)
            float kick = BurstByPropellant ? burstSpeed * 0.65f : Mathf.Min(18f, 6f + 2f * Mathf.Sqrt((float)fuel / 100f));
#if DEV
            BurstPart = Name(h); BurstContents = contents; BurstFuelKg = (float)fuel; BurstDryKg = FullMass(h) * 1000f; BurstEnergy = BurstEnergyOf(contents);
            BurstSpeed = burstSpeed; BurstLeaveShare = leave; BurstPush = push; BurstShove = shove; BurstFrameKick = kick; BurstWhen = Time.time;
            BurstFirstId = before; BurstLastId = Piece.LastId;
            if (p.vessel != null && p.vessel.mainBody != null)
            {
                BurstBody = p.vessel.mainBody;
                BurstLat = BurstBody.GetLatitude(at); BurstLon = BurstBody.GetLongitude(at); BurstAlt = BurstBody.GetAltitude(at);
            }
            else BurstBody = null;
#endif
            Later(() =>
            {
                if (p == null || p.State == PartStates.DEAD) return;
                Rigidbody prb = BodyOf(p);
                long t2 = Prof.Now;
                Frames.Throw(plan, p.transform.TransformPoint(local), p.transform.rotation, prb != null ? prb.velocity : Vector3.zero, kick, Random.Range(1, 3), Random.Range(2, 4), 0.6f, p);
                Prof.Add(Prof.Frames, t2);
            });
            h.sever = true;
            Note(Name(h) + " went up (" + fuel.ToString("F0") + " kg), " + (hull.Left * 100f).ToString("F0") + "% of its skin left" +
                 (BurstByPropellant ? "; " + ContentsSaid[contents] + ", its pieces thrown at " + burstSpeed.ToString("F0") + " m/s" : ""));
            // (since 0.5.0: a crewed cabin whose own propellant has gone up in it goes to pieces, and its crew with it)
            if (Crewed(p)) { h.why = "its own propellant going up in it"; h.burst = true; Break(w, h, false); }
            else if (hull.Left < 0.15f) Break(w, h, false);
            else Later(() => { if (!h.gone && !h.doomed && h.part != null && h.part.State != PartStates.DEAD) { h.sever = false; Sever(w, h, hull); } });
        }

        // ---- what is left to do of a blow, a burst or a part going, a step or two later (one thing a step, or more while there is time)
        readonly Queue<Action> later = new Queue<Action>();

        void Later(Action a) => later.Enqueue(a);

        void RunLater()
        {
            while (later.Count > 0 && (!didLater || !Spent()))
            {
                Action a = later.Dequeue();
                try { a(); } catch (Exception ex) { Note("could not finish: " + ex.Message); }
                didLater = true;
            }
        }

        struct Doomed { public Wreck w; public Hits h; public bool blown, burns; public Part other; public CelestialBody body; public double lat, lon, alt; public Quaternion turned; }
        readonly List<Doomed> doomed = new List<Doomed>();

        /// <summary>A part is to go altogether. It does at the end of this step, or (when many go at once, as when a craft comes straight down) in one of the next few.</summary>
        void Break(Wreck w, Hits h, bool blown)
        {
            if (h.gone || h.doomed) return;
            h.doomed = true;
            // ((0.10.0) and while it waits its turn it holds nothing up)
            if (GoesOn && h.part != null) try { foreach (Collider c in h.part.GetPartColliders()) if (c != null) c.enabled = false; if (h.hull != null) h.hull.HoldNothing(); if (h.part.collisionEnhancer != null) h.part.collisionEnhancer.enabled = false; } catch (Exception) { }
            // ((0.10.2) and it breaks up where it was struck, however far it has gone on by the time its turn comes: see BreakThere)
            var d = new Doomed { w = w, h = h, blown = blown, other = h.other };
            Part p = h.part;
            if (p != null && p.vessel != null && p.vessel.mainBody != null)
            {
                d.body = p.vessel.mainBody;
                Vector3d at = p.transform.position;
                d.lat = d.body.GetLatitude(at); d.lon = d.body.GetLongitude(at); d.alt = d.body.GetAltitude(at);
                d.turned = p.transform.rotation;
                d.burns = Propellant(p) > 20.0;
            }
            doomed.Add(d);
        }

        void BreakSome()
        {
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            for (int burst = 0; doomed.Count > 0;)
            {
                // (0.10.2: what is full of propellant goes first, and two of those a frame at the least)
                int k = doomed.FindIndex(x => x.burns);
                bool burns = k >= 0;
                if ((didBreak || didSever) && Spent() && !(burns && burst < 2)) break;
                Doomed d = doomed[Mathf.Max(0, k)];
                doomed.RemoveAt(Mathf.Max(0, k));
                if (burns) burst++;
                try { BreakThere(d); }
                catch (Exception ex) { Note("could not break a part up: " + ex.Message); }
                didBreak = true;
            }
            BreakTicks += System.Diagnostics.Stopwatch.GetTimestamp() - began;
        }

        /// <summary>
        /// (0.10.2) A part whose turn has come breaks up where it was struck. While it waits it holds nothing up, so it goes on through the ground as fast as the craft came down: a rocket that hit at
        /// 168 m/s in a game at 17 frames a second blew up as much as a hundred meters further along, some of it 16 m under the ground ("it made the actual impact itself happen many yards away",
        /// a player, 2026-12-30). It is put back for as long as its breaking up takes and no longer, so that what still holds on to it isn't pulled along.
        /// </summary>
        void BreakThere(Doomed d)
        {
            Part p = d.h != null ? d.h.part : null;
            if (d.body == null || p == null || p.State == PartStates.DEAD) { BreakNow(d.w, d.h, d.blown, d.other); return; }
            Transform t = p.transform;
            Rigidbody rb = p.rb;
            Vector3 was = t.position, there = d.body.GetWorldSurfacePosition(d.lat, d.lon, d.alt);
            Quaternion turned = t.rotation;
            // (it doesn't turn meanwhile: what the game lets go of as the part goes gets its speed from the part's turning and how far it is from it, and that far it was thrown at over 600 m/s)
            Vector3 spin = rb != null ? rb.angularVelocity : Vector3.zero;
            float off = (there - was).magnitude;
            if (!(off > 0.3f && off < 2000f)) { BreakNow(d.w, d.h, d.blown, d.other); return; }
            Note(Name(d.h) + " breaks up where it was struck, " + off.ToString("F0") + " m back from where it has got to");
            try
            {
                t.position = there; t.rotation = d.turned;
                if (rb != null) { rb.position = there; rb.rotation = d.turned; rb.angularVelocity = Vector3.zero; }
                BreakNow(d.w, d.h, d.blown, d.other);
            }
            finally
            {
                if (t != null) { t.position = was; t.rotation = turned; }
                if (rb != null) { rb.position = was; rb.rotation = turned; rb.angularVelocity = spin; }
            }
        }

        /// <summary>A part goes altogether: what is left of its skin in pieces, and its explosion if it carried something that burns.</summary>
        void BreakNow(Wreck w, Hits h, bool blown, Part other)
        {
            if (h == null || h.gone) return;
            h.gone = true;
            Part p = h.part;
            if (p == null || p.State == PartStates.DEAD) return;
            Broken++; Did("a part broken up");
            double fuel = Propellant(p);
            bool burns = fuel > 20.0;
            float violence = Mathf.Clamp(h.damage - 1f, 0f, 4f);
            // Solid propellant broken up burns, it does not go off: the boosters of Challenger flew on out of the fireball (see the
            // Research page). So most of it is not in the blast; it goes with the pieces, burning.
            bool solid = burns && Propellant(p, true) > fuel * 0.5;
            // (what can go on burning where there is no oxygen in the air: see Breathes)
            bool breathes = Breathes(p), oxidiser = Oxidiser(p) > 1.0;
            // (and fuel with no oxidiser of its own burns as a ball of fire, without the blast of fuel and oxidiser going off together: see FuelBlast)
            bool fuelOnly = BurstByPropellant && burns && Contents(p, fuel) == FuelOnly;
            if (solid && p.Resources != null)
            {
                foreach (PartResource r in p.Resources)
                    if (r != null && r.info != null && Keystone.Propellants.What(r.resourceName) == Keystone.Stuff.Solid) r.amount *= 0.25;
                fuel = Propellant(p);
            }
            // The game's word for what happened, before the part goes: its log has it, and the explosions mod reads it to make
            // a crash's blast (thrown on ahead, a burn mark drawn out) and not a blast in the air.
            long t = Prof.Now;
            try
            {
                string title = p.partInfo != null ? p.partInfo.title : p.name;
                if (other != null) GameEvents.onCollision.Fire(new EventReport(FlightEvents.COLLISION, p, title, other.partInfo != null ? other.partInfo.title : "", 0, "", h.hardest));
                else GameEvents.onCrash.Fire(new EventReport(FlightEvents.CRASH, p, title, Localizer.Format("#autoLOC_438839"), 0, "", Mathf.Max(h.hardest, w != null ? w.body.V.magnitude : 0f)));
            }
            catch (Exception) { }
            Prof.Add(Prof.Events, t);
            int made = 0;
            Hull hull = HullFor(h);
            try
            {
                if (hull != null)
                {
                    // (an engine worn through as it was dragged along the ground is strewn behind it, as what the ground tears off a skin is:
                    // its last pieces are left on the ground, not sent on at the speed it was going)
                    bool dragged = !burns && Solid(h) && h.slidOn > 2f && Time.fixedTime - h.lastTouch < 0.3f;
                    hull.TearAll(dragged ? Torn.Ground : Torn.Broken);
                    // (a cabin whose own propellant has just gone up in it goes as hot as one that burns: the burst was its, a moment ago, in GoUp)
                    bool hot = burns || h.burst;
                    spawnHeat = hot ? 0.8f : 0f; spawnBurning = hot ? (solid ? 0.85f : breathes ? 0.4f : 0f) : 0f; spawnFrom = p.transform.position; spawnViolence = h.burst ? Mathf.Max(violence, 1.5f) : violence;
                    made = Spawn(w, h, hull, true);
                    spawnHeat = 0f; spawnBurning = 0f; spawnViolence = 0f;
                    Rigidbody prb = BodyOf(p);
                    // (the part itself is gone by then: where it was, and how it was going)
                    HullPlan plan = hull.plan;
                    Vector3 where = p.transform.position, going = prb != null ? prb.velocity : Vector3.zero;
                    if (dragged) going *= 0.4f;
                    Quaternion turn = p.transform.rotation;
                    float kick = 3f + 3f * violence + (hot ? 6f : 0f), soot = hot ? 0.5f : 0f;
                    int rings = Random.Range(0, 2), bars = Random.Range(1, 3);
                    Later(() => { long t2 = Prof.Now; Frames.Throw(plan, where, turn, going, kick, rings, bars, soot, null); Prof.Add(Prof.Frames, t2); });
                }
                else made = Fragments(w, h, violence, burns, solid);
            }
            catch (Exception ex) { Note("could not break " + Name(h) + " up: " + ex.Message); }
            // (the small parts fixed to it go to pieces with it, rather than each flying off as a craft of its own: a fin or a decoupler on a tank
            // that is blown apart is torn apart with it; and every craft the game has to keep costs it something every frame)
            for (int k = p.children.Count - 1; k >= 0; k--)
            {
                Part child = p.children[k];
                if (child == null || child.State == PartStates.DEAD || child.children.Count > 0) continue;
                Hits ch = child.GetComponent<Hits>();
                if (ch == null || ch.gone || ch.doomed || !ch.armed) continue;
                float area = ch.plan != null && ch.plan.ready ? ch.plan.area : 99f;
                if (child.mass > 0.2f || area > 2.5f || Propellant(child) > 20.0) continue;
                ch.doomed = true;
                ch.why = "the part it was fixed to going";
                try { BreakNow(w, ch, false, null); } catch (Exception ex) { Note("could not break " + Name(ch) + " up: " + ex.Message); }
            }
            // ((0.10.0) the torn end of a tank it carried: a piece of its own)
            try { Stump.Loose(p); } catch (Exception ex) { Note("could not let a torn end go: " + ex.Message); }
            // (once it is in pieces, it is not drawn whole as well; and the explosions mod, which makes pieces of its own from what a
            // destroyed part draws, makes none of this one)
            long th = Prof.Now;
            Hide(p);
            Prof.Add(Prof.Hide, th);
            // (its crew are killed with it, by the game itself, as it goes: see Part.Die)
            string crew = Crewed(p) ? Crew(p) : "";
            if (crew.Length > 0) CrewKilled += p.protoModuleCrew.Count;
            Note(Name(h) + " broke up into " + made + " pieces" + (burns ? " and went up (" + fuel.ToString("F0") + " kg)" : "") + " after " + h.why + (crew.Length > 0 ? "; killed with it: " + crew : ""));
            Vector3 at = p.transform.position;
            if (burns)
            {
                float fire = (float)fuel * 0.9f;
                float R = 1.75f * Mathf.Pow(Mathf.Max(1f, fire), 0.29f);
                Piece.Blast(at, R * 2.2f, Mathf.Min(30f, 5f + 3f * Mathf.Sqrt(fire / 100f)) * (fuelOnly ? FuelBlast : 1f));
                ShoveCraft(at, R * 1.5f, Mathf.Min(2f, 0.4f + 0.2f * Mathf.Sqrt(fire / 200f)) * (fuelOnly ? FuelShove : 1f), p.vessel);
                Blasted(at, Mathf.Max(25f, R * 2.2f));
                float burnsOn = BurnsOn(breathes, solid, oxidiser, 8f, 16f);
                if (w != null && burnsOn > 0f)
                {
                    float now = Time.time;
                    w.fireUntil = Mathf.Max(w.fireUntil, now + burnsOn);
                    w.fireBig = Mathf.Max(w.fireBig, R);
                    if (w.firePart == null || w.firePart == p) { w.firePart = p.parent; w.fireLocal = Vector3.zero; w.fireBegan = now; }
                }
                long td = Prof.Now;
                p.explode();
                Prof.Add(Prof.Dies, td);
            }
            else
            {
                // A part with nothing in it that burns is crushed, not blown up: dust and sparks, and no fireball (the weakest of the game's blasts).
                long td = Prof.Now;
                if (blown) FXMonger.Explode(p, at, 0.0);
                p.Die();
                Prof.Add(Prof.Dies, td);
            }
        }

        /// <summary>
        /// (0.9.0) A part the game is about to destroy by anything but a crash, as the explosions mod asks (its Sources.Breaking): a
        /// weapon's (BD Armory's shells and missiles: cause 0), heat (3), pressure (4) or too many g (5). Broken into pieces as a part
        /// that breaks in a crash is: its skin torn into its panels where it has been cut into them (its old way where not), flung as
        /// violently as it went (a weapon's blast hardest, heat gently), its frames left; then hidden, so that the explosions mod makes
        /// none of its own wreckage of it. Its blast and its fire are that mod's, and the game destroys it as it was doing. The struck
        /// craft's other parts are cut into panels in the next frames (PlanAhead), so that the next part of it to go breaks by them.
        /// </summary>
        bool Struck(Part p, int cause)
        {
            if (Frag.On == null || !Frag.On || TestStruck == 0f || (TestStruck < 0f && (Frag.Struck == null || !Frag.Struck))) return false;
            if (p == null || p.vessel == null || p.State == PartStates.DEAD || p.vessel.isEVA || p.FindModuleImplementing<KerbalEVA>() != null) return false;
            Hits h = p.GetComponent<Hits>();
            if (h != null && (h.gone || h.doomed)) return false;
            // (one hidden already is not drawn: nothing to break)
            bool drawn = false;
            foreach (MeshRenderer r in p.FindModelComponents<MeshRenderer>()) if (r != null && r.enabled) { drawn = true; break; }
            if (!drawn) return false;
            long t = Prof.Now;
            // (the time it takes, this part's and all the parts' broken in this frame: a missile into a craft's middle can destroy
            // thirty parts in one frame, and broken all the same way they added 100 ms to it, session 439's bda1. Past StruckFrameMs
            // in a frame, the rest come apart in two pieces at most and their bits, with no frames thrown; past twice it, bits alone)
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            if (struckFrame != Time.frameCount) { struckFrame = Time.frameCount; struckTicks = 0; }
            bool tight = struckTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency > StruckFrameMs;
            // (far past it, shredded: bits alone, no pieces. Session 440's 2 kg and 20 kg warheads destroyed 13 and 35 parts in one
            // frame, at 1.4 to 8 ms each for pieces and 4 to 18 for the old way's: frames of 137 and 173 ms against 36 and 95)
            bool shred = struckTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency > 2f * StruckFrameMs;
            if (h == null) h = p.gameObject.AddComponent<Hits>();
            h.Arm(p);
            h.gone = true;
            h.why = cause == 3 ? "heat" : cause == 4 ? "pressure" : cause == 5 ? "too many g" : "a weapon";
            if (!h.planAsked) { h.planAsked = true; try { h.plan = HullPlan.For(p); } catch (Exception) { h.plan = null; } }
            Warm(p.vessel);
            Broken++; Did("a part broken up");
            wrecks.TryGetValue(p.vessel, out Wreck w);
            double fuel = Propellant(p);
            bool burns = fuel > 20.0, solid = burns && Propellant(p, true) > fuel * 0.5;
            // (a weapon's blast throws its pieces hardest; heat lets a part go, its pieces falling more than flung)
            float violence = cause == 0 ? 3f : cause == 3 ? 0.4f : 1.5f;
            // (and breaks it as a blow at so many metres a second would, BreakQ: a warhead's blast and fragments shred a thin skin into
            // many small pieces, as a blow at 110 m/s (0.86 of the way to the finest); too much pressure or too many g fold it into a
            // few big ones (45 m/s, 0.48); heat lets go where it is weakest, a big piece and a few small (20 m/s, 0.12). Unhit, as
            // such a part is, it counted as struck at nothing, and came away in one piece: session 439's kil1)
            h.hardest = Mathf.Max(h.hardest, cause == 0 ? StruckWeapon : cause == 3 ? StruckHeat : StruckForce);
            bool hot = burns || cause == 3;
            int made = 0;
            Hull hull = shred ? null : HullFor(h);
            try
            {
                if (shred) made = -Shred(p, h, violence, hot, burns);
                else if (hull != null)
                {
                    hull.TearAll(Torn.Broken);
                    spawnHeat = hot ? 0.8f : 0f; spawnBurning = burns ? (solid ? 0.85f : Breathes(p) ? 0.4f : 0f) : 0f; spawnFrom = p.transform.position; spawnViolence = violence;
                    spawnMost = tight ? 2 : -1;
                    try { made = Spawn(w, h, hull, true); }
                    finally { spawnHeat = 0f; spawnBurning = 0f; spawnViolence = 0f; spawnMost = 0; }
                    Rigidbody prb = BodyOf(p);
                    HullPlan plan = hull.plan;
                    Vector3 where = p.transform.position, going = prb != null ? prb.velocity : Vector3.zero;
                    Quaternion turn = p.transform.rotation;
                    float kick = 3f + 3f * violence + (hot ? 6f : 0f), soot = hot ? 0.5f : 0f;
                    int rings = Random.Range(0, 2), bars = Random.Range(1, 3);
                    if (!tight) Later(() => { long t2 = Prof.Now; Frames.Throw(plan, where, turn, going, kick, rings, bars, soot, null); Prof.Add(Prof.Frames, t2); });
                }
                else if (tight) made = -Shred(p, h, violence, hot, burns);
                else made = Fragments(w, h, violence, burns, solid);
            }
            catch (Exception ex) { Note("could not break " + Name(h) + " up: " + ex.Message); }
            Hide(p);
            long spent = System.Diagnostics.Stopwatch.GetTimestamp() - began;
            struckTicks += spent;
            Note(Name(h) + (made < 0 ? " shredded into " + (-made) + " bits" : " broke up into " + made + " pieces") + ", destroyed by " + h.why
                + (hull != null || made < 0 ? "" : " (its old way: its skin not cut yet)")
                + " (" + (spent * 1000.0 / System.Diagnostics.Stopwatch.Frequency).ToString("F1") + " ms" + (tight ? ", quickly: " + (struckTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency).ToString("F0") + " ms in this frame" : "") + ")");
            Prof.Add(Prof.Dies, t);
            return true;
        }

        /// <summary>(For tests: the harness's FRAGTUNE) -1 the setting (Frag.Struck), 0 off, 1 on.</summary>
        public static float TestStruck = -1f;
        /// <summary>(0.9.0) 1: a part's skin cut into panels within the bays its joins make (HullPlan.Bays: a tank's rings and gores
        /// and the petals of its ends, a fin's ribs and spars), and its pieces grown within a bay before across a join; 0: panels
        /// anywhere, as before. 1 since session 446: a tank torn by a weapon came apart in curved panels with straight edges along
        /// its joins and its domes whole, where without them in jagged leaves and ribbons; its biggest piece came to 2.0 and 2.1
        /// m2 of the 2.2 asked, against 0.5 and 1.5, its pieces to 52 % of its skin against 28 to 46 %.</summary>
        public static float Seams = 1f;
        /// <summary>(See Struck) the blow, in m/s, that a weapon's, heat's and too much pressure's or g's breaking counts as.</summary>
        public static float StruckWeapon = 110f, StruckHeat = 20f, StruckForce = 45f;
        /// <summary>(See Struck) the time in a frame past which the parts destroyed in it come apart quickly, ms (twice it, shredded).
        /// 12 in session 441: the frames with 13 and 35 parts destroyed 73 and 125 ms against 32 and 87, its own 26 to 28 ms of
        /// that and the rest the new pieces' first physics step. 6 since session 442; in 445, over the second the 2 kg warhead
        /// went off in, frames of 11.3 ms on average against 8.6 with none broken (worst 41 against 27), and the 20 kg one's
        /// 13.5 against 15.1 (its worst 123 against 76: its 18 parts destroyed in one frame, not two), its own 13 to 15 ms of it.</summary>
        public static float StruckFrameMs = 6f;
        int struckFrame = -1;
        long struckTicks;

        // ---- (0.9.0) the parts of a craft struck by a weapon or heat, cut into panels a frame at a time (see Struck)
        readonly Queue<Part> toPlan = new Queue<Part>();
        readonly HashSet<uint> planned = new HashSet<uint>();

        void Warm(Vessel v)
        {
            if (v == null || !planned.Add(v.persistentId)) return;
            if (planned.Count > 500) planned.Clear();
            foreach (Part q in v.parts) if (q != null) toPlan.Enqueue(q);
        }

        void PlanAhead()
        {
            if (Time.unscaledDeltaTime > 1f / 40f) return;
            // (as many as half a millisecond allows: a kind already cut is found at once, and the first of a kind read, which is the
            // work, ends the frame's turn)
            long until = System.Diagnostics.Stopwatch.GetTimestamp() + System.Diagnostics.Stopwatch.Frequency / 2000;
            while (toPlan.Count > 0 && System.Diagnostics.Stopwatch.GetTimestamp() < until)
            {
                Part q = toPlan.Dequeue();
                if (q == null || q.State == PartStates.DEAD) continue;
                Hits h = q.GetComponent<Hits>();
                if (h != null && h.planAsked) continue;
                long t = Prof.Now;
                // (kept by the kind of part: each kind is read once, on this thread, and cut on another)
                int before = HullPlan.Begun;
                HullPlan.For(q);
                Prof.Add(Prof.Prepared, t);
                if (HullPlan.Begun != before) return;
            }
        }

        /// <summary>
        /// (0.9.0, Struck) Every craft near enough to be flown has its parts cut into panels ahead, a kind of part at a time, and some
        /// pieces made ready: a weapon or heat may destroy any part of any of them at any time, and one not cut by then broke up the old
        /// way, slower and whole (session 440: all of BD Armory's kills but the first flight's craft's, looked at once a second).
        /// </summary>
        void WarmLoaded()
        {
            if (Time.unscaledTime < warmAt) return;
            warmAt = Time.unscaledTime + 1f;
            if (TestStruck == 0f || (TestStruck < 0f && (Frag.Struck == null || !Frag.Struck))) return;
            if (!FlightGlobals.ready || FlightGlobals.VesselsLoaded == null) return;
            foreach (Vessel v in FlightGlobals.VesselsLoaded) if (v != null && !v.isEVA && !v.packed) Warm(v);
            warmPool = FlightGlobals.VesselsLoaded.Count > 0;
        }

        float warmAt;
        bool warmPool;

        /// <summary>
        /// (0.9.0, Struck) A part a weapon or heat destroyed, shredded: thrown out as bits alone (shreds of its skin, paint and bolts), no
        /// pieces. For the parts destroyed past Struck's time in a frame, the time a piece takes (a mesh of its own and a body) being
        /// the dear part of breaking (returns how many bits).
        /// </summary>
        int Shred(Part p, Hits h, float violence, bool hot, bool burns)
        {
            Rigidbody prb = BodyOf(p);
            Vector3 at = p.transform.position, v = prb != null ? prb.velocity : Vector3.zero;
            Vector3 up = p.vessel != null ? (Vector3)FlightGlobals.getUpAxis(p.vessel.mainBody, at) : Vector3.up;
            // (as many as its size gives, from a square metre of skin a handful; a weapon's thrown hardest)
            Bounds b = new Bounds(at, Vector3.zero);
            bool any = false;
            foreach (MeshRenderer r in p.FindModelComponents<MeshRenderer>()) if (r != null && r.enabled) { if (any) b.Encapsulate(r.bounds); else { b = r.bounds; any = true; } }
            float size = any ? b.size.magnitude : 1f;
            float scale = Mathf.Clamp(size * 0.06f, 0.05f, 0.25f);
            int n = Mathf.Clamp(Mathf.RoundToInt(size * size * 3f), 4, 40);
            float spread = 3f + 4f * violence, burning = burns ? 0.35f : 0f, smoke = hot ? 0.4f : 0.07f;
            Vector3 c = any ? b.center : at;
            Bits.Emit(c, v + up * 2f, spread, n, scale * 0.15f, scale, Bits.Kind.Metal, burning, smoke, 3f);
            Bits.Emit(c, v + up * 2f, spread, Mathf.Max(1, n / 2), scale * 0.15f, scale, hot ? Bits.Kind.Burnt : Bits.Kind.Paint, burning, smoke, 3f);
            Bits.Emit(c, v + up * 2f, spread, Mathf.Max(1, n / 4), 0.012f, 0.04f, Bits.Kind.Bolt, 0f, 0f, 0f);
            return n + Mathf.Max(1, n / 2) + Mathf.Max(1, n / 4);
        }

        static void Hide(Part p)
        {
            foreach (MeshRenderer r in p.FindModelComponents<MeshRenderer>()) if (r != null) r.enabled = false;
            Hull hull = p.GetComponent<Hull>();
            if (hull != null) { hull.Hide(); Destroy(hull); }
        }

        /// <summary>A blast shoves the craft near it (as one body each: see Body).</summary>
        void ShoveCraft(Vector3 at, float reach, float speed, Vessel source)
        {
            foreach (Wreck w in wrecks.Values)
            {
                Vessel v = w.vessel;
                if (v == null || v.packed || !w.body.Of(v)) continue;
                Vector3 away = w.body.C - at;
                float d = away.magnitude;
                if (d > reach + Size(v)) continue;
                float falls = Mathf.Clamp01(1f - d / (reach + Size(v)));
                Vector3 V0 = w.body.V, W0 = w.body.W;
                Vector3 way = d > 0.1f ? away / d : Vector3.up;
                // (pushed where it is nearest the blast, so that it turns as well)
                Vector3 near = w.body.C - way * Mathf.Min(d, Size(v) * 0.5f);
                w.body.Push(near, way * (w.body.M * speed * falls));
                w.body.Commit(v, V0, W0);
                v.IgnoreGForces(6);
            }
        }

        // ================================================================== the record

        static string Name(Hits h) => h.part != null && h.part.partInfo != null ? h.part.partInfo.title : "a part";

        static readonly List<string> notes = new List<string>();
        static readonly System.Text.StringBuilder unwritten = new System.Text.StringBuilder();

        /// <summary>
        /// What has been noted since, written to the game's log in one: each line written alone cost the game's thread 25 to 40 us
        /// (Unity takes the stack each time), and one step of a crash notes up to sixty (seen on the PC, 2026-10-24). At the end of
        /// every physics step and every frame, so that what was noted before the game itself fails is still written.
        /// </summary>
        static void Written()
        {
            if (unwritten.Length == 0) return;
            Frag.Log(unwritten.ToString());
            unwritten.Length = 0;
        }

        /// <summary>A line for the log (and, in the development build, for the list of what happened lately).</summary>
        public static void Note(string text)
        {
            string line = Time.time.ToString("F2") + " " + text;
            notes.Add(line);
            if (notes.Count > 120) notes.RemoveRange(0, notes.Count - 120);
            // (written to the log a step's worth at a time: see Written)
            if (unwritten.Length > 0) unwritten.Append("\n[Fragmentation] ");
            unwritten.Append(text);
#if DEV
            Clock.NotesThisFrame++;
#endif
        }

        public static string Notes(int last)
        {
            int from = Mathf.Max(0, notes.Count - last);
            return string.Join("\n", notes.GetRange(from, notes.Count - from).ToArray());
        }

        public IEnumerable<Wreck> Wrecks => wrecks.Values;

        // (what each part of the work costs on the game's thread, for the development build's Stats; and switches for finding out)
        public static long FixedTicks, AskedTicks, BreakTicks;
    }
}
