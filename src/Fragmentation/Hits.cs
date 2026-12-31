using UnityEngine;

namespace Fragmentation
{
    /// <summary>
    /// One part of a craft that may crash: the crash tolerance the game gave it (kept here while the game's is raised),
    /// how badly it has been hurt, and what touched it in the last step of the physics.
    ///
    /// The physics tells the object that carries a rigid body what it ran into. A small part that has no body of its own
    /// (the game hangs it on its parent) is told through its parent's; each point of contact is handed to the part whose
    /// collider it is (see Crashes.OwnerOf).
    /// </summary>
    public sealed class Hits : MonoBehaviour
    {
        public Part part;
        public float original = -1f;        // the part's own crash tolerance, metres a second
        public bool armed;                  // while it is, the game's tolerance is raised and this mod decides what a blow does
        public float damage;                // 0 whole; 1 broken up
        public float hardest;               // the hardest blow it has taken, m/s into whatever it hit
        public bool leaking, gone, tearing, doomed;
        public bool burst;                  // (since 0.5.0) what burns in it has gone up in it (see Crashes.GoUp): a cabin then goes to pieces as hot as a tank does
        public bool inWater;                // (since 0.3.0) under the water's surface, as last looked: a blow is reckoned as it goes in, see Crashes.Water
        public int shed;                    // pieces it has lost while scraping along
        public float stiffness = 1f;        // what is left of the stiffness of what holds it to its parent (see Crashes.Weaken)
        // (since 0.9.0) the drives of the joints that hold it to its parent as they were before it was first softened, each [x, yz], put
        // back when it is mended (see Crashes.Stiffen); joints the game has made afresh since are not in it (they are as the game made them)
        internal readonly System.Collections.Generic.Dictionary<ConfigurableJoint, JointDrive[]> drives = new System.Collections.Generic.Dictionary<ConfigurableJoint, JointDrive[]>();
        public float shedDue;
        public float lastTouch = -100f;     // when it last touched anything (Time.fixedTime)
        public float firstTouch = -100f;
        public string why = "";             // what last hurt it, for the log
        public HullPlan plan;               // its skin, cut into panels (asked for when it was armed; ready a moment later: see HullPlan)
        public bool planAsked;
        public Hull hull;                   // its skin as it is being torn (made the first time it is hurt)
        public float crushed;               // how much of its length blows have crushed, 0 to 1
        public float fullMass;              // its dry mass as built, modules' too, tonnes (see Crashes.FullMass), as worked out in frame fullMassFrame
        public int fullMassFrame = -1;
        public bool crushedOnGround;        // the last blow that crushed it was the ground's or the water's, not another craft's: what it crushed off is slowed about the ground (see Crashes.MakePiece)
        public float bite;                  // how deep it has dug into soft ground, metres
        public float onSoil;                // when it last slid on soil (Time.fixedTime)
        public bool sever;                  // something was torn off it: see whether what holds it to the parts beside it still does
        public bool hullMissed;             // (said in the log once: its skin could not be torn)
        public float slidOn, groundWork;    // (for the readouts) metres it slid along the ground touching it, and the work done grinding its skin there, kJ
        // (since 2026-11-04) the metal torn off its skin that no piece has taken yet, tonnes: owed by the part, folded into its next pieces
        // whatever tore them off, and given to its pieces still about when it goes (see Crashes.CarryOwed); and those pieces, the latest
        // PiecesKept of them, each with the number it was made with (a piece is put by and used again, numbered afresh: see Piece.Make)
        public float owed;
        internal const int PiecesKept = 24;
        internal Piece[] pieces;
        internal int[] pieceIds;
        internal int piecesKept;
#if DEV
        public float spent;                 // (development build) the energy that has gone into hurting it, kJ: its hurt is this over what it takes the way each blow came (see Crashes.Capacity(h, way))
#endif

        // ---- what touched it in the last step of the physics (summed; see Crashes.Step, which empties it)
        public int touches;
        public Vector3 point, normal;       // sums: divide by touches
        public float slide;                 // the fastest it slid along what it touched, m/s
        public float into;                  // the fastest it ran into it, m/s (from the physics' own figure)
        public float pushed;                // what the physics pushed back with, tonne metres a second
        public bool fresh;                  // a contact began in that step
        public bool ground, paved, punched; // on the ground or a building; on paving; through it (the game's own guard against going through the ground put it back)
        public bool struck;                 // a blow was worked out for it in this step (see Crashes.Blow: its grip is reckoned there, not again in the slide)
        public Part other;                  // a part of another craft it ran into
        // (0.10.2) the contact it ran into hardest: how fast, where and against what face. One that stands up (a mast, a wall) is reckoned by this one and not by the mean of them all: a wing with a lamp
        // post on both sides of its edge had a mean that said it went into it at 16 m/s when it did at 148
        public float hard;
        public Vector3 hardPoint, hardNormal;
        /// <summary>Whether what it ran into hardest stands in its way, and isn't the ground under it.</summary>
        public bool Rams(Vector3 up) => ground && hard > 3f && Vector3.Dot(hardNormal, up) < 0.5f;
        public Vector3 otherVelocity;

        // ---- how it was moving going into that step (set by Crashes at the end of each step)
        public Vector3 lastVelocity, lastSpin, lastCentre;
        public bool lastKnown;

        public void Arm(Part p)
        {
            part = p;
            if (armed) return;
            wheel = p.FindModuleImplementing<ModuleWheelBase>();
            tyre = wheel != null ? p.FindModuleImplementing<ModuleWheels.ModuleWheelDamage>() : null;
            folds = wheel != null ? p.FindModuleImplementing<ModuleWheels.ModuleWheelDeployment>() : null;
            original = p.crashTolerance;
            // (high enough that nothing the game measures reaches it: the game then leaves every blow to this mod)
            p.crashTolerance = Mathf.Max(p.crashTolerance, Raised);
            armed = true;
        }

        public void Disarm()
        {
            if (!armed) return;
            armed = false;
            if (part != null && original >= 0f) part.crashTolerance = original;
            Clear();
        }

        public const float Raised = 1e6f;

        /// <summary>The part's own tolerance whether or not it is raised just now (a cabin's no more than a capsule's: see Crashes.Structure).</summary>
        public float Tolerance => Crashes.Structure(part, armed || original >= 0f ? Mathf.Max(0.5f, original) : (part != null ? Mathf.Max(0.5f, part.crashTolerance) : 6f));

        public void Clear()
        {
            touches = 0; point = normal = Vector3.zero; slide = into = pushed = hard = 0f;
            fresh = ground = paved = punched = struck = false; other = null;
        }

        /// <summary>Whether the k-th of its pieces kept is still that piece and still about: not gone, not put by and used again, not fading away.</summary>
        internal bool Still(int k)
        {
            Piece p = pieces[k];
            return p != null && p.id == pieceIds[k] && p.rb != null && !p.Fading && p.gameObject.activeSelf;
        }

        /// <summary>A piece made of its skin kept, for what it owes to be given to (those no longer about let go first; if it still has as many as it keeps, the oldest).</summary>
        internal void Keep(Piece p)
        {
            if (p == null) return;
            if (pieces == null) { pieces = new Piece[PiecesKept]; pieceIds = new int[PiecesKept]; }
            int n = 0;
            for (int k = 0; k < piecesKept; k++)
                if (Still(k)) { pieces[n] = pieces[k]; pieceIds[n] = pieceIds[k]; n++; }
            for (int k = n; k < piecesKept; k++) pieces[k] = null;
            if (n >= PiecesKept)
            {
                for (int k = 1; k < n; k++) { pieces[k - 1] = pieces[k]; pieceIds[k - 1] = pieceIds[k]; }
                n--;
            }
            pieces[n] = p; pieceIds[n] = p.id;
            piecesKept = n + 1;
        }

        /// <summary>
        /// (since 0.10.1) A wheel or a landing leg on the ground with its own wheel or foot under it. Pressed down to its stops, as in a landing
        /// on a small nose wheel, the rest of it brushes the ground (and the game says its wheel is off the ground: it has sunk into it); that is
        /// not a craft sliding on its belly: the nose wheel of a stock Seahawk was ground through in a third of a second at 48 m/s, and the plane
        /// went over on its nose. Struck hard, or by what stands before it (a wall), folded away or with its wheel broken, it is hurt like any part.
        /// </summary>
        bool Stands(Vector3 up)
        {
            if (wheel == null || tyre != null && tyre.isDamaged) return false;
            if (folds != null && Mathf.Abs(folds.position - folds.deployedPosition) > 0.05f) return false;
            KSPWheelController w = wheel.Wheel;
            return w != null && Vector3.Dot(w.WheelDown, up) < -0.5f;
        }
        ModuleWheelBase wheel;
        ModuleWheels.ModuleWheelDamage tyre;
        ModuleWheels.ModuleWheelDeployment folds;
        const float StandsTill = 6f;        // m/s into the ground

        float lawnAt = -10f;                // when the ground under it was last looked at (see Ground.Lawn), and what it was
        bool lawn;

        void OnCollisionEnter(Collision c) => Take(c, true);
        void OnCollisionStay(Collision c) => Take(c, false);

#if DEV
        // (development build: what was heard, for finding out why something was not)
        public static int HeardGround, HeardCraft, HeardOther, HeardUnarmed, HeardPieces, HeardSameCraft;
        static Collider lastOther;
        static Part lastOtherPart;
        /// <summary>What was heard last that was not the ground (made into words only when asked: a crash hears hundreds a second).</summary>
        public static string LastOther => lastOther == null ? "" : lastOther.name + " on layer " + lastOther.gameObject.layer + (lastOtherPart != null ? " (" + (lastOtherPart.partInfo != null ? lastOtherPart.partInfo.name : lastOtherPart.name) + " of " + (lastOtherPart.vessel != null ? lastOtherPart.vessel.GetDisplayName() : "no craft") + ")" : " (not a part)");
#endif

        void Take(Collision c, bool enter)
        {
            if (c == null || part == null) return;
            if (!armed)
            {
#if DEV
                HeardUnarmed++;
#endif
                return;
            }
            Collider them = c.collider;
            if (them == null || them.isTrigger) return;
            if (Piece.Is(them))                                            // (our own wreckage hurts nothing: see Piece)
            {
#if DEV
                HeardPieces++;
#endif
                return;
            }
            int layer = them.gameObject.layer;
            bool ground = layer == 15;
            Part other = null;
            if (!ground)
            {
                other = FlightGlobals.GetPartUpwardsCached(them.gameObject);
#if DEV
                lastOther = them; lastOtherPart = other;
                if (other != null && other.vessel == part.vessel) HeardSameCraft++;
                else if (other != null) HeardCraft++;
                else HeardOther++;
#endif
                // (kerbals, flags and anything else that is not a part of a craft are left as the game has them)
                if (other == null || other.vessel == null || other.vessel == part.vessel || other.vessel.isEVA) return;
            }
#if DEV
            else HeardGround++;
#endif
            int n = Mathf.Min(c.contactCount, 6);
            if (n <= 0) return;
            Vector3 rel = c.relativeVelocity;
            Vector3 up = part.vessel != null ? (Vector3)part.vessel.upAxis : Vector3.up;
            bool stands = ground && Stands(up);
            float each = c.impulse.magnitude / n;
            // (0.10.2: something that stands on the ground, another mod's lights for one, is as hard as paving is)
            bool thing = ground && Crashes.Thing(them), paved = ground && (thing || Crashes.Paved(them));
            // (the space centre's lawns are tagged as its tarmac is: told apart by what is drawn there, looked up a dozen times a second)
            if (paved && !thing && Crashes.TellLawn)
            {
                if (Time.fixedTime - lawnAt > 0.08f)
                {
                    lawnAt = Time.fixedTime;
                    lawn = Ground.Lawn(c.GetContact(0).point, part.vessel != null ? (Vector3)part.vessel.upAxis : c.GetContact(0).normal);
                }
                if (lawn) paved = false;
            }
            for (int k = 0; k < n; k++)
            {
                ContactPoint cp = c.GetContact(k);
                Hits h = Crashes.OwnerOf(cp.thisCollider) ?? this;
                if (!h.armed) h = this;
                Vector3 normal = cp.normal;
                // (the normal is wanted pointing out of what was hit, towards the part)
                if (Vector3.Dot(normal, h.part.transform.position - cp.point) < 0f) normal = -normal;
                float along = Vector3.Dot(rel, normal);
                if (stands && h == this && Mathf.Abs(along) < StandsTill && Vector3.Dot(normal, up) > 0.7f) continue;
                h.touches++;
                h.point += cp.point;
                h.normal += normal;
                if (Mathf.Abs(along) > h.hard) { h.hard = Mathf.Abs(along); h.hardPoint = cp.point; h.hardNormal = normal; }
                h.into = Mathf.Max(h.into, Mathf.Abs(along));
                h.slide = Mathf.Max(h.slide, (rel - normal * along).magnitude);
                h.pushed += each;
                h.fresh |= enter;
                h.ground |= ground;
                h.paved |= paved;
                if (other != null) { h.other = other; h.otherVelocity = other.rb != null ? other.rb.velocity : Vector3.zero; }
            }
        }
    }
}
