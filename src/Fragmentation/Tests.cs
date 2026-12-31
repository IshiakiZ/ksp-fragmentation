#if DEV
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Fragmentation
{
    /// <summary>
    /// For the development build: setting up crashes and reading what they did, from the shell
    /// (tools/rpc dev_call '{"type":"Fragmentation.Tests","method":"Throw","arg":"speed=100 descent=12"}').
    /// </summary>
    public static class Tests
    {
        static string asked;
        static float askedAt;

        /// <summary>
        /// Throw the craft being flown at the ground: words such as "speed=100 descent=12 heading=90 pitch=-12 height=30
        /// back=0 spin=0". The craft is put so high above the ground where it is, moved back along its heading by "back"
        /// metres, turned so that its long axis points along "pitch" degrees above the horizon (nose first; "pitch=90" is
        /// standing up, "side=1" lays it on its side across its way), and set going at "speed" along a path "descent"
        /// degrees below the horizon. Done at the next step of the physics in which the craft is off the rails.
        /// </summary>
        public static string Throw(string words)
        {
            asked = words ?? "";
            askedAt = Time.time;
            touchKnown = false;
            touchWayKnown = false;
            return "will throw at the next step: " + asked;
        }

        internal static void Pending()
        {
            Tracking();
            KeepMark();
            FirstTouch();
            PendingGraze();
            WatchGraze();
            if (asked == null) return;
            if (Time.time - askedAt > 30f) { asked = null; return; }
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null || v.packed || !v.loaded || v.rootPart == null || v.rootPart.rb == null) return;
            string words = asked;
            asked = null;
            float speed = Num(words, "speed", 80f), descent = Num(words, "descent", 12f) * Mathf.Deg2Rad, heading = Num(words, "heading", 90f) * Mathf.Deg2Rad;
            float pitch = Num(words, "pitch", -Num(words, "descent", 12f)) * Mathf.Deg2Rad, height = Num(words, "height", -1f), back = Num(words, "back", 0f), spin = Num(words, "spin", 0f);
            bool side = Num(words, "side", 0f) > 0.5f;
            CelestialBody body = v.mainBody;
            Vector3d at = v.transform.position;
            Vector3 up = (Vector3)FlightGlobals.getUpAxis(body, at);
            Vector3 east = Vector3.Cross(up, (Vector3)body.transform.up).normalized;        // (Unity's axes are left-handed: this is east)
            if (Vector3.Dot(east, (Vector3)(body.GetWorldSurfacePosition(body.GetLatitude(at), body.GetLongitude(at) + 0.01, 0) - body.GetWorldSurfacePosition(body.GetLatitude(at), body.GetLongitude(at), 0))) < 0f) east = -east;
            Vector3 north = Vector3.Cross(east, up).normalized;
            if (Vector3.Dot(north, (Vector3)body.transform.up) < 0f) north = -north;
            Vector3 level = north * Mathf.Cos(heading) + east * Mathf.Sin(heading);
            Vector3 way = level * Mathf.Cos(descent) - up * Mathf.Sin(descent);
            Vector3 axis = side ? Vector3.Cross(level, up).normalized : (level * Mathf.Cos(pitch) + up * Mathf.Sin(pitch)).normalized;
            Vector3 face = Vector3.ProjectOnPlane(up, axis);
            if (face.sqrMagnitude < 1e-4f) face = Vector3.ProjectOnPlane(level, axis);
            // ("roll=180": a plane the right way up. Its belly is what is turned upward here: thrown so, every plane landed on its fin, 2026-12-28)
            face = Quaternion.AngleAxis(Num(words, "roll", 0f), axis) * face;
            Quaternion turn = Quaternion.LookRotation(face.normalized, axis);
            v.SetRotation(turn);
            Vector3d moved = v.transform.position;
            if (back != 0f) moved -= (Vector3d)(level * back);
            if (height >= 0f)
            {
                double ground = body.TerrainAltitude(body.GetLatitude(moved), body.GetLongitude(moved), true);
                // (over the sea, so high over the water)
                if (body.ocean && ground < 0.0) ground = Water.Height(moved);
                double alt = body.GetAltitude(moved);
                moved += (Vector3d)up * (ground + height - alt);
            }
            v.SetPosition(moved, true);
            Vector3 frame = (Vector3)Krakensbane.GetFrameVelocity();
            foreach (Part p in v.parts)
            {
                if (p == null || p.rb == null) continue;
                p.rb.velocity = way * speed - frame;
                p.rb.angularVelocity = spin != 0f ? level * spin : Vector3.zero;
            }
            v.IgnoreGForces(20);
            // ("fuel=0.1": tanks a tenth full, for crashes whose pieces are not hidden by their own fire)
            float fuel = Num(words, "fuel", -1f);
            if (fuel >= 0f)
                foreach (Part p in v.parts)
                    if (p != null && p.Resources != null)
                        foreach (PartResource r in p.Resources) if (r != null && r.resourceName != "ElectricCharge") r.amount = r.maxAmount * Mathf.Clamp01(fuel);
            // (the height asked for where it was put: the craft's own height above the ground is still where it was until the next step,
            // and read here said "1 m up" of every throw from the pad, 2026-11-10)
            Crashes.Note("thrown: " + speed.ToString("F0") + " m/s, " + (descent * Mathf.Rad2Deg).ToString("F0") + " degrees down, heading " + (heading * Mathf.Rad2Deg).ToString("F0") + ", "
                         + (height >= 0f ? height : (float)v.radarAltitude).ToString("F0") + " m up" + (back != 0f ? ", put " + Mathf.Abs(back).ToString("F0") + " m " + (back < 0f ? "on" : "back") + " along its heading" : ""));
        }

        /// <summary>(The properties of shaders by name, "|" between names: for choosing what a mark is drawn with.)</summary>
        public static string ShaderSays(string names)
        {
            var say = new StringBuilder();
            foreach (string name in (names ?? "").Split('|'))
            {
                Shader sh = Shader.Find(name.Trim());
                say.Append(name.Trim()).Append(": ");
                if (sh == null) { say.Append("none\n"); continue; }
                say.Append("queue ").Append(sh.renderQueue).Append(sh.isSupported ? "" : " (unsupported)").Append("; ");
                for (int i = 0; i < sh.GetPropertyCount(); i++) say.Append(sh.GetPropertyName(i)).Append(" ").Append(sh.GetPropertyType(i)).Append(", ");
                say.Append("\n");
            }
            return say.ToString();
        }

        static string grazing;
        static float grazingAt;

        /// <summary>
        /// Set the craft being flown drifting into the nearest other craft: "speed=6 miss=2 from=40" (metres a second
        /// towards it, metres to one side of its middle that it is aimed at, metres away it starts, both must be loaded).
        /// </summary>
        public static string Graze(string words)
        {
            grazing = words ?? "";
            grazingAt = Time.time;
            return "will set it going at the next step: " + grazing;
        }

        static void PendingGraze()
        {
            if (grazing == null) return;
            if (Time.time - grazingAt > 30f) { grazing = null; return; }
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null || v.packed || v.rootPart == null || v.rootPart.rb == null) return;
            Vessel target = null;
            double best = double.MaxValue;
            foreach (Vessel o in FlightGlobals.VesselsLoaded)
            {
                if (o == null || o == v || o.vesselType == VesselType.SpaceObject || o.vesselType == VesselType.Flag || o.rootPart == null) continue;
                double d = (o.CoMD - v.CoMD).sqrMagnitude;
                if (d < best) { best = d; target = o; }
            }
            if (target == null || target.packed || target.rootPart.rb == null) return;
            string words = grazing;
            grazing = null;
            float speed = Num(words, "speed", 6f), miss = Num(words, "miss", 2f), from = Num(words, "from", 40f);
            Vector3 there = target.CoM, here = v.CoM;
            Vector3 way = (here - there).sqrMagnitude > 1f ? (here - there).normalized : Vector3.up;
            Vector3 side = Vector3.Cross(way, Mathf.Abs(Vector3.Dot(way, Vector3.up)) < 0.9f ? Vector3.up : Vector3.right).normalized;
            Vector3 start = there + way * from;
            v.SetPosition((Vector3d)v.transform.position + (Vector3d)(start - here), false);
            Vector3 aim = there + side * miss;
            Vector3 towards = (aim - start).normalized;
            Vector3 theirs = target.rootPart.rb.velocity;
            foreach (Part p in v.parts)
            {
                if (p == null || p.rb == null) continue;
                p.rb.velocity = theirs + towards * speed;
                p.rb.angularVelocity = Vector3.zero;
            }
            Crashes.Note("set " + v.GetDisplayName() + " going at " + target.GetDisplayName() + ": " + speed.ToString("F1") + " m/s from " + from.ToString("F0") + " m, aimed " + miss.ToString("F1") + " m to one side of its middle");
            grazer = v; grazed = target; grazeUntil = Time.time + 12f; closest = float.MaxValue; closestAt = 0f; grazeFrom = Time.time;
        }

        static Vessel grazer, grazed;
        static float grazeUntil, closest = float.MaxValue, closestAt, grazeFrom;

        /// <summary>(how near the two craft's nearest parts came, while a graze is being watched)</summary>
        static void WatchGraze()
        {
            if (grazer == null || grazed == null || Time.time > grazeUntil) return;
            foreach (Part a in grazer.parts)
                foreach (Part b in grazed.parts)
                {
                    if (a == null || b == null) continue;
                    float d = (a.transform.position - b.transform.position).magnitude;
                    if (d < closest) { closest = d; closestAt = Time.time - grazeFrom; }
                }
        }

        public static string Graze() => grazer == null ? "no graze" : "the nearest parts of the two came within " + closest.ToString("F2") + " m of each other's middles, " + closestAt.ToString("F2") + " s after it was set going";

        static float Num(string words, string key, float otherwise)
        {
            foreach (string word in words.Split(new[] { ' ', ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = word.IndexOf('=');
                if (eq > 0 && word.Substring(0, eq).Equals(key, StringComparison.OrdinalIgnoreCase) && float.TryParse(word.Substring(eq + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out float value)) return value;
            }
            return otherwise;
        }

        static string asBuilt;

        static string F(float v) => v.ToString("R", CultureInfo.InvariantCulture);

        /// <summary>Every figure Set changes, as it is now, in the words Set takes.</summary>
        static string Words() =>
            "readcolours=" + (Marks.ReadColours ? 1 : 0) + " seengain=" + F(Ground.SeenGain) + " seensat=" + F(Ground.SeenSaturation) + " dustlight=" + F(Ground.DustLight) +
            " earthlight=" + F(Ground.EarthLight) + " earthsat=" + F(Ground.EarthSaturation) + " moist=" + F(Marks.MoistTimes) + " crumbled=" + F(Marks.CrumbledTimes) +
            " restitution=" + F(Crashes.Restitution) + " toughness=" + F(Crashes.Toughness) + " bite=" + F(Crashes.Bite) + " bitepaved=" + F(Crashes.BitePaved) + " friction=" + F(Crashes.Friction) +
            " frictionpaved=" + F(Crashes.FrictionPaved) + " plough=" + F(Crashes.Plough) + " ploughpaved=" + F(Crashes.PloughPaved) + " graze=" + F(Crashes.GrazeFriction) +
            " dust=" + (Crashes.FeedDust ? 1 : 0) + " leaks=" + (Crashes.FeedLeaks ? 1 : 0) + " movers=" + (Crashes.FeedMovers ? 1 : 0) + " trails=" + (Crashes.FeedTrails ? 1 : 0) + " fire=" + (Crashes.FeedFire ? 1 : 0) +
            " ride=" + (Crashes.RideFires ? 1 : 0) + " gouge=" + F(Crashes.Gouge) + " dig=" + F(Crashes.Dig) + " scoop=" + F(Crashes.Scoop) + " anchor=" + F(Crashes.Anchor) + " rolling=" + F(Crashes.Rolling) +
            " grindsoil=" + F(Crashes.GrindSoil) + " grindpaved=" + F(Crashes.GrindPaved) + " skin=" + F(Crashes.SkinShare) + " steel=" + F(Crashes.FrictionSteel) + " gougesteel=" + F(Crashes.GougeSteel) +
            " catch=" + F(Crashes.CatchPaved) + " wearpaved=" + F(Crashes.WearPaved) + " wearsoil=" + F(Crashes.WearSoil) + " vault=" + F(Crashes.Vault) + " hold=" + (Crashes.HoldWrecks ? 1 : 0) + " rolls=" + (Crashes.BrakeRolling ? 1 : 0) + " strikes=" + (Crashes.GripStrikes ? 1 : 0) +
            " hops=" + (Crashes.BridgeHops ? 1 : 0) + " spinlost=" + F(Crashes.SpinLost) + " rollplough=" + F(Crashes.RollPlough) + " lawn=" + (Crashes.TellLawn ? 1 : 0) + " ground=" + Crashes.TestGround +
            " shadows=" + F(Piece.ShadowsFrom) + " bits=" + (Fragmentation.Bits.TestNone ? 0 : 1) + " bitpaint=" + F(Fragmentation.Bits.TestPaint) + " modules=" + (Crashes.TestQuiet ? 0 : 1) + " most=" + Piece.MostOverride + " singular=" + F(Mat3.Singular) + " partedmost=" + F(Crashes.PartedMost) + " partedspin=" + F(Crashes.PartedSpin) +
            " budget=" + (Crashes.EnergyBudget ? 1 : 0) + " goeson=" + (Crashes.GoesOn ? 1 : 0) + "/" + Crashes.WentOn + " latempty=" + F(Crashes.LatEmpty) + " latfull=" + F(Crashes.LatFull) + " sideleast=" + F(Crashes.SideLeast) +
            " louder=" + F(Sounds.LouderBy) + " inwindow=" + Sounds.InWindow + " hitcurve=" + F(Sounds.HitCurve) +
            " breakup=" + (Crashes.BreakUp ? 1 : 0) + " breakslow=" + F(Crashes.BreakSlow) + " breakfast=" + F(Crashes.BreakFast) + " burstbreak=" + F(Crashes.BurstBreak) +
            " biggest0=" + F(Crashes.BreakBiggest0) + " biggest1=" + F(Crashes.BreakBiggest1) + " breakpower=" + F(Crashes.BreakPower) + " breakkept=" + F(Crashes.BreakKept) +
            " stringy=" + F(Crashes.Stringy) + " leastmean=" + F(Crashes.BreakLeastMean) + " breakskip=" + F(Crashes.BreakSkip) + " bitsmost=" + F(Crashes.BitsMost) + " breakspan=" + F(Crashes.BreakSpan) + " breakround=" + F(Crashes.BreakRound) + " bitsbiggest=" + F(Crashes.BitsBiggest) + " groupfrom=" + Crashes.ClusterFrom + " breakq=" + F(Crashes.TestBreakQ) +
            " keepmass=" + (Crashes.KeepMass ? 1 : 0) + " fine=" + F(Crashes.FineShare) + " fineground=" + F(Crashes.FineGround) + " finesolid=" + F(Crashes.FineSolid) +
            " densemost=" + F(Crashes.DenseMost) + " keepfrom=" + F(Crashes.KeepFrom) + " carryowed=" + (Crashes.CarryOwed ? 1 : 0) + " densesettle=" + F(Crashes.DenseSettle) +
            " thrown=" + (Crashes.ThrownByMass ? 1 : 0) + " kickpower=" + F(Crashes.KickPower) + " kickleast=" + F(Crashes.KickLeast) + " kickmost=" + F(Crashes.KickMost) +
            " crushkick=" + F(Crashes.CrushKick) + " crushup=" + F(Crashes.CrushUp) + " crushfan=" + F(Crashes.CrushFan) + " skidfan=" + F(Crashes.SkidFan) +
            " spinkept=" + F(Crashes.SpinKept) + " tearspin0=" + F(Crashes.TearSpinLeast) + " tearspin1=" + F(Crashes.TearSpinMost) +
            " bursts=" + (Crashes.BurstByPropellant ? 1 : 0) + " burstbiprop=" + F(Crashes.BurstBiprop) + " burstmono=" + F(Crashes.BurstMono) + " burstsolid=" + F(Crashes.BurstSolid) +
            " burstfuel=" + F(Crashes.BurstFuel) + " burstleast=" + F(Crashes.BurstLeast) + " burstmost=" + F(Crashes.BurstMost) + " fuelleave=" + F(Crashes.FuelLeave) +
            " fuelblast=" + F(Crashes.FuelBlast) + " fuelshove=" + F(Crashes.FuelShove) + " catchbase=" + F(Crashes.CatchBase) + " catchrise=" + F(Crashes.CatchRise) +
            " catchslow=" + F(Crashes.CatchSlow) + " catchfast=" + F(Crashes.CatchFast) + " catchmost=" + F(Crashes.CatchMost) + " ringkg=" + F(Frames.RingKg) + " barkg=" + F(Frames.BarKg) +
            " bitslide=" + (Fragmentation.Bits.Coulomb ? 1 : 0) + " bitair=" + (Fragmentation.Bits.Drag ? 1 : 0) + " bitpaved=" + F(Fragmentation.Bits.GripPaved) + " bitsoil=" + F(Fragmentation.Bits.GripSoil) +
            " bitearth=" + F(Fragmentation.Bits.GripEarth) + " bitmetal=" + F(Fragmentation.Bits.GripMetal) + " bitbolt=" + F(Fragmentation.Bits.GripBolt) + " bitfoil=" + F(Fragmentation.Bits.GripFoil) +
            " bitgrip=" + F(Fragmentation.Bits.GripTimes) + " bitbounce=" + F(Fragmentation.Bits.BounceMetal) + " boltbounce=" + F(Fragmentation.Bits.BounceBolt) + " softbounce=" + F(Fragmentation.Bits.BounceSoft) +
            " bitrest=" + F(Fragmentation.Bits.RestSpeed) + " bitsettle=" + F(Fragmentation.Bits.Settle) + " bittouch=" + F(Fragmentation.Bits.Touch) + " bitspin=" + F(Fragmentation.Bits.SpinDamp) +
            " bitlie=" + F(Fragmentation.Bits.LieRate) + " bitrays=" + Fragmentation.Bits.RaysPerFrame + " bitrefind=" + F(Fragmentation.Bits.Refind) +
            " bitrayslope=" + F(Fragmentation.Bits.RaySlope) + " bitflightrays=" + Fragmentation.Bits.FlightRays + " bitflightfrom=" + F(Fragmentation.Bits.FlightFrom) +
            " bitfirst=" + (Fragmentation.Bits.FirstTouch ? 1 : 0) + " bitfirstrays=" + Fragmentation.Bits.FirstRays + " bitraysfor=" + F(Fragmentation.Bits.RaysFor) +
            " bitrefindslope=" + F(Fragmentation.Bits.RefindSloped) + " bitahead=" + F(Fragmentation.Bits.FirstAhead) + " bitaheadnear=" + F(Fragmentation.Bits.AheadNear);

        /// <summary>
        /// Change the figures crashes are worked out by: "restitution=0.1 toughness=2 bite=0.4 friction=0.5 plough=0.2 catch=0.2 wearpaved=0.5".
        /// "reset": every one as this build has it (whatever was tried since it was swapped in, not settings: nothing is written).
        /// </summary>
        public static string Set(string words)
        {
            if (asBuilt == null) asBuilt = Words();
            if ((words ?? "").Trim().ToLowerInvariant() == "reset") words = asBuilt;
            Crashes.HoldStiff = Num(words, "stiff", Crashes.HoldStiff ? 1 : 0) > 0.5f;
            Crashes.LetSnap = Num(words, "snap", Crashes.LetSnap ? 1 : 0) > 0.5f;
            Strain.Settles = Num(words, "settles", Strain.Settles);
            Crashes.HoledShare = Num(words, "holedshare", Crashes.HoledShare);
            Strain.WindFrom = Num(words, "windfrom", Strain.WindFrom);
            Strain.WindFull = Num(words, "windfull", Strain.WindFull);
            Strain.StrutTakes = Num(words, "struttakes", Strain.StrutTakes);
            Strain.GoesAfter = Num(words, "goesafter", Strain.GoesAfter);
            Strain.BendStack = Num(words, "bendstack", Strain.BendStack);
            Strain.PullStack = Num(words, "pullstack", Strain.PullStack);
            Strain.LeastG = Num(words, "leastg", Strain.LeastG);
            Strain.PullG = Num(words, "pullg", Strain.PullG);
            Strain.WingTakes = Num(words, "wingtakes", Strain.WingTakes);
            Strain.PlaneG = Num(words, "planeg", Strain.PlaneG);
            Strain.SideG = Num(words, "sideg", Strain.SideG);
            Strain.SideQ = Num(words, "sideq", Strain.SideQ);
            Marks.ReadColours = Num(words, "readcolours", Marks.ReadColours ? 1 : 0) > 0.5f;
            Ground.SeenGain = Num(words, "seengain", Ground.SeenGain);
            Ground.SeenSaturation = Num(words, "seensat", Ground.SeenSaturation);
            Ground.DustLight = Num(words, "dustlight", Ground.DustLight);
            Ground.EarthLight = Num(words, "earthlight", Ground.EarthLight);
            Ground.EarthSaturation = Num(words, "earthsat", Ground.EarthSaturation);
            Marks.MoistTimes = Num(words, "moist", Marks.MoistTimes);
            Marks.CrumbledTimes = Num(words, "crumbled", Marks.CrumbledTimes);
            Crashes.Restitution = Num(words, "restitution", Crashes.Restitution);
            Crashes.Toughness = Num(words, "toughness", Crashes.Toughness);
            Crashes.Bite = Num(words, "bite", Crashes.Bite);
            Crashes.BitePaved = Num(words, "bitepaved", Crashes.BitePaved);
            Crashes.Friction = Num(words, "friction", Crashes.Friction);
            Crashes.FrictionPaved = Num(words, "frictionpaved", Crashes.FrictionPaved);
            Crashes.Plough = Num(words, "plough", Crashes.Plough);
            Crashes.PloughPaved = Num(words, "ploughpaved", Crashes.PloughPaved);
            Crashes.GrazeFriction = Num(words, "graze", Crashes.GrazeFriction);
            Crashes.FeedDust = Num(words, "dust", Crashes.FeedDust ? 1 : 0) > 0.5f;
            Crashes.FeedLeaks = Num(words, "leaks", Crashes.FeedLeaks ? 1 : 0) > 0.5f;
            Crashes.FeedMovers = Num(words, "movers", Crashes.FeedMovers ? 1 : 0) > 0.5f;
            Crashes.FeedTrails = Num(words, "trails", Crashes.FeedTrails ? 1 : 0) > 0.5f;
            Crashes.FeedFire = Num(words, "fire", Crashes.FeedFire ? 1 : 0) > 0.5f;
            Crashes.RideFires = Num(words, "ride", Crashes.RideFires ? 1 : 0) > 0.5f;
            Crashes.Gouge = Num(words, "gouge", Crashes.Gouge);
            Crashes.Dig = Num(words, "dig", Crashes.Dig);
            Crashes.Scoop = Num(words, "scoop", Crashes.Scoop);
            Crashes.Anchor = Num(words, "anchor", Crashes.Anchor);
            Crashes.Rolling = Num(words, "rolling", Crashes.Rolling);
            Crashes.GrindSoil = Num(words, "grindsoil", Crashes.GrindSoil);
            Crashes.GrindPaved = Num(words, "grindpaved", Crashes.GrindPaved);
            Crashes.SkinShare = Num(words, "skin", Crashes.SkinShare);
            Crashes.FrictionSteel = Num(words, "steel", Crashes.FrictionSteel);
            Crashes.GougeSteel = Num(words, "gougesteel", Crashes.GougeSteel);
            Crashes.CatchPaved = Num(words, "catch", Crashes.CatchPaved);
            Crashes.WearPaved = Num(words, "wearpaved", Crashes.WearPaved);
            Crashes.WearSoil = Num(words, "wearsoil", Crashes.WearSoil);
            Crashes.Vault = Num(words, "vault", Crashes.Vault);
            Crashes.HoldWrecks = Num(words, "hold", Crashes.HoldWrecks ? 1 : 0) > 0.5f;
            Crashes.BrakeRolling = Num(words, "rolls", Crashes.BrakeRolling ? 1 : 0) > 0.5f;
            Crashes.GripStrikes = Num(words, "strikes", Crashes.GripStrikes ? 1 : 0) > 0.5f;
            Crashes.BridgeHops = Num(words, "hops", Crashes.BridgeHops ? 1 : 0) > 0.5f;
            Crashes.SpinLost = Num(words, "spinlost", Crashes.SpinLost);
            Crashes.RollPlough = Num(words, "rollplough", Crashes.RollPlough);
            Crashes.TellLawn = Num(words, "lawn", Crashes.TellLawn ? 1 : 0) > 0.5f;
            Crashes.TestGround = (int)Num(words, "ground", Crashes.TestGround);
            Piece.ShadowsFrom = Num(words, "shadows", Piece.ShadowsFrom);
            Fragmentation.Bits.TestNone = Num(words, "bits", Fragmentation.Bits.TestNone ? 0 : 1) < 0.5f;
            Fragmentation.Bits.TestPaint = Num(words, "bitpaint", Fragmentation.Bits.TestPaint);
            Crashes.TestQuiet = Num(words, "modules", Crashes.TestQuiet ? 0 : 1) < 0.5f;
            Piece.MostOverride = (int)Num(words, "most", Piece.MostOverride);
            Mat3.Singular = Num(words, "singular", Mat3.Singular);
            Crashes.PartedMost = Num(words, "partedmost", Crashes.PartedMost);
            Crashes.PartedSpin = Num(words, "partedspin", Crashes.PartedSpin);
            Crashes.EnergyBudget = Num(words, "budget", Crashes.EnergyBudget ? 1 : 0) > 0.5f;
            Crashes.GoesOn = Num(words, "goeson", Crashes.GoesOn ? 1 : 0) > 0.5f;
            Crashes.LatEmpty = Num(words, "latempty", Crashes.LatEmpty);
            Crashes.LatFull = Num(words, "latfull", Crashes.LatFull);
            Crashes.SideLeast = Num(words, "sideleast", Crashes.SideLeast);
            Sounds.LouderBy = Num(words, "louder", Sounds.LouderBy);
            Sounds.InWindow = (int)Num(words, "inwindow", Sounds.InWindow);
            Sounds.HitCurve = Num(words, "hitcurve", Sounds.HitCurve);
            Crashes.BreakUp = Num(words, "breakup", Crashes.BreakUp ? 1 : 0) > 0.5f;
            Crashes.BreakSlow = Num(words, "breakslow", Crashes.BreakSlow);
            Crashes.BreakFast = Num(words, "breakfast", Crashes.BreakFast);
            Crashes.BurstBreak = Num(words, "burstbreak", Crashes.BurstBreak);
            Crashes.StruckWeapon = Num(words, "struckweapon", Crashes.StruckWeapon);
            Crashes.StruckHeat = Num(words, "struckheat", Crashes.StruckHeat);
            Crashes.StruckForce = Num(words, "struckforce", Crashes.StruckForce);
            Crashes.BreakBiggest0 = Num(words, "biggest0", Crashes.BreakBiggest0);
            Crashes.BreakBiggest1 = Num(words, "biggest1", Crashes.BreakBiggest1);
            Crashes.BreakPower = Num(words, "breakpower", Crashes.BreakPower);
            Crashes.BreakKept = Num(words, "breakkept", Crashes.BreakKept);
            Crashes.Stringy = Num(words, "stringy", Crashes.Stringy);
            Crashes.BreakLeastMean = Num(words, "leastmean", Crashes.BreakLeastMean);
            Crashes.BreakSkip = Num(words, "breakskip", Crashes.BreakSkip);
            Crashes.BitsMost = Num(words, "bitsmost", Crashes.BitsMost);
            Crashes.BreakSpan = Num(words, "breakspan", Crashes.BreakSpan);
            Crashes.BreakRound = Num(words, "breakround", Crashes.BreakRound);
            Crashes.BitsBiggest = Num(words, "bitsbiggest", Crashes.BitsBiggest);
            Crashes.ClusterFrom = (int)Num(words, "groupfrom", Crashes.ClusterFrom);
            Crashes.TestBreakQ = Num(words, "breakq", Crashes.TestBreakQ);
            Crashes.KeepMass = Num(words, "keepmass", Crashes.KeepMass ? 1 : 0) > 0.5f;
            Crashes.FineShare = Num(words, "fine", Crashes.FineShare);
            Crashes.FineGround = Num(words, "fineground", Crashes.FineGround);
            Crashes.FineSolid = Num(words, "finesolid", Crashes.FineSolid);
            Crashes.DenseMost = Num(words, "densemost", Crashes.DenseMost);
            Crashes.KeepFrom = Num(words, "keepfrom", Crashes.KeepFrom);
            Crashes.CarryOwed = Num(words, "carryowed", Crashes.CarryOwed ? 1 : 0) > 0.5f;
            Crashes.DenseSettle = Num(words, "densesettle", Crashes.DenseSettle);
            Crashes.ThrownByMass = Num(words, "thrown", Crashes.ThrownByMass ? 1 : 0) > 0.5f;
            Crashes.KickPower = Num(words, "kickpower", Crashes.KickPower);
            Crashes.KickLeast = Num(words, "kickleast", Crashes.KickLeast);
            Crashes.KickMost = Num(words, "kickmost", Crashes.KickMost);
            Crashes.CrushKick = Num(words, "crushkick", Crashes.CrushKick);
            Crashes.CrushUp = Num(words, "crushup", Crashes.CrushUp);
            Crashes.CrushFan = Num(words, "crushfan", Crashes.CrushFan);
            Crashes.SkidFan = Num(words, "skidfan", Crashes.SkidFan);
            Crashes.SpinKept = Num(words, "spinkept", Crashes.SpinKept);
            Crashes.TearSpinLeast = Num(words, "tearspin0", Crashes.TearSpinLeast);
            Crashes.TearSpinMost = Num(words, "tearspin1", Crashes.TearSpinMost);
            Crashes.BurstByPropellant = Num(words, "bursts", Crashes.BurstByPropellant ? 1 : 0) > 0.5f;
            Crashes.BurstBiprop = Num(words, "burstbiprop", Crashes.BurstBiprop);
            Crashes.BurstMono = Num(words, "burstmono", Crashes.BurstMono);
            Crashes.BurstSolid = Num(words, "burstsolid", Crashes.BurstSolid);
            Crashes.BurstFuel = Num(words, "burstfuel", Crashes.BurstFuel);
            Crashes.BurstLeast = Num(words, "burstleast", Crashes.BurstLeast);
            Crashes.BurstMost = Num(words, "burstmost", Crashes.BurstMost);
            Crashes.FuelLeave = Num(words, "fuelleave", Crashes.FuelLeave);
            Crashes.FuelBlast = Num(words, "fuelblast", Crashes.FuelBlast);
            Crashes.FuelShove = Num(words, "fuelshove", Crashes.FuelShove);
            Crashes.CatchBase = Num(words, "catchbase", Crashes.CatchBase);
            Crashes.CatchRise = Num(words, "catchrise", Crashes.CatchRise);
            Crashes.CatchSlow = Num(words, "catchslow", Crashes.CatchSlow);
            Crashes.CatchFast = Num(words, "catchfast", Crashes.CatchFast);
            Crashes.CatchMost = Num(words, "catchmost", Crashes.CatchMost);
            Frames.RingKg = Num(words, "ringkg", Frames.RingKg);
            Frames.BarKg = Num(words, "barkg", Frames.BarKg);
            Fragmentation.Bits.Coulomb = Num(words, "bitslide", Fragmentation.Bits.Coulomb ? 1 : 0) > 0.5f;
            Fragmentation.Bits.Drag = Num(words, "bitair", Fragmentation.Bits.Drag ? 1 : 0) > 0.5f;
            Fragmentation.Bits.GripPaved = Num(words, "bitpaved", Fragmentation.Bits.GripPaved);
            Fragmentation.Bits.GripSoil = Num(words, "bitsoil", Fragmentation.Bits.GripSoil);
            Fragmentation.Bits.GripEarth = Num(words, "bitearth", Fragmentation.Bits.GripEarth);
            Fragmentation.Bits.GripMetal = Num(words, "bitmetal", Fragmentation.Bits.GripMetal);
            Fragmentation.Bits.GripBolt = Num(words, "bitbolt", Fragmentation.Bits.GripBolt);
            Fragmentation.Bits.GripFoil = Num(words, "bitfoil", Fragmentation.Bits.GripFoil);
            Fragmentation.Bits.GripTimes = Num(words, "bitgrip", Fragmentation.Bits.GripTimes);
            Fragmentation.Bits.BounceMetal = Num(words, "bitbounce", Fragmentation.Bits.BounceMetal);
            Fragmentation.Bits.BounceBolt = Num(words, "boltbounce", Fragmentation.Bits.BounceBolt);
            Fragmentation.Bits.BounceSoft = Num(words, "softbounce", Fragmentation.Bits.BounceSoft);
            Fragmentation.Bits.RestSpeed = Num(words, "bitrest", Fragmentation.Bits.RestSpeed);
            Fragmentation.Bits.Settle = Num(words, "bitsettle", Fragmentation.Bits.Settle);
            Fragmentation.Bits.Touch = Num(words, "bittouch", Fragmentation.Bits.Touch);
            Fragmentation.Bits.SpinDamp = Num(words, "bitspin", Fragmentation.Bits.SpinDamp);
            Fragmentation.Bits.LieRate = Num(words, "bitlie", Fragmentation.Bits.LieRate);
            Fragmentation.Bits.RaysPerFrame = (int)Num(words, "bitrays", Fragmentation.Bits.RaysPerFrame);
            Fragmentation.Bits.Refind = Num(words, "bitrefind", Fragmentation.Bits.Refind);
            Fragmentation.Bits.RaySlope = Num(words, "bitrayslope", Fragmentation.Bits.RaySlope);
            Fragmentation.Bits.FlightRays = (int)Num(words, "bitflightrays", Fragmentation.Bits.FlightRays);
            Fragmentation.Bits.FlightFrom = Num(words, "bitflightfrom", Fragmentation.Bits.FlightFrom);
            Fragmentation.Bits.FirstTouch = Num(words, "bitfirst", Fragmentation.Bits.FirstTouch ? 1 : 0) > 0.5f;
            Fragmentation.Bits.FirstRays = (int)Num(words, "bitfirstrays", Fragmentation.Bits.FirstRays);
            Fragmentation.Bits.RaysFor = Num(words, "bitraysfor", Fragmentation.Bits.RaysFor);
            Fragmentation.Bits.RefindSloped = Num(words, "bitrefindslope", Fragmentation.Bits.RefindSloped);
            Fragmentation.Bits.FirstAhead = Num(words, "bitahead", Fragmentation.Bits.FirstAhead);
            Fragmentation.Bits.AheadNear = Num(words, "bitaheadnear", Fragmentation.Bits.AheadNear);
            return Figures();
        }

        public static string Figures() =>
            "restitution " + Crashes.Restitution + ", toughness " + Crashes.Toughness + ", bite " + Crashes.Bite + "/" + Crashes.BitePaved + ", friction " + Crashes.Friction + "/" + Crashes.FrictionPaved +
            ", plough " + Crashes.Plough + "/" + Crashes.PloughPaved + ", dig " + Crashes.Dig + ", scoop " + Crashes.Scoop + ", anchor " + Crashes.Anchor + ", rolling " + Crashes.Rolling + ", gouge " + Crashes.Gouge + ", grind " + Crashes.GrindSoil + "/" + Crashes.GrindPaved + ", skin " + Crashes.SkinShare + ", graze " + Crashes.GrazeFriction +
            ", steel " + Crashes.FrictionSteel + "/" + Crashes.GougeSteel + ", catch " + Crashes.CatchPaved + ", wear " + Crashes.WearPaved + "/" + Crashes.WearSoil + ", vault " + Crashes.Vault +
            (Crashes.HoldWrecks ? "" : ", wrecks not held") + (Crashes.BrakeRolling ? "" : ", rolling not braked") + (Crashes.GripStrikes ? "" : ", strikes not gripped") + (Crashes.BridgeHops ? "" : ", hops not bridged") + ", spin lost " + Crashes.SpinLost + ", rolling ploughs " + Crashes.RollPlough + (Crashes.TellLawn ? "" : ", lawns as paving") + (Crashes.TestGround >= 0 ? ", every ground " + (Ground.Kind)Crashes.TestGround : "") +
            "; feeding dust " + Crashes.FeedDust + ", leaks " + Crashes.FeedLeaks + ", movers " + Crashes.FeedMovers + ", trails " + Crashes.FeedTrails + ", fire " + Crashes.FeedFire +
            "; shadows from " + Piece.ShadowsFrom + " m, most " + Piece.Most + "; bits " + !Fragmentation.Bits.TestNone + ", wrecks' modules " + !Crashes.TestQuiet + "; singular below " + Mat3.Singular + "; parts let go held within " + Crashes.PartedMost + " m/s and " + Crashes.PartedSpin + " rad/s of how they went" +
            (Crashes.EnergyBudget ? "" : "; blows not held to the craft's energy") + "; round tanks side-on " + Crashes.LatEmpty + " empty, " + Crashes.LatFull + " full, never below " + Crashes.SideLeast + " of end-on" +
            "; a blow heard within its window " + Sounds.LouderBy + " times as loud, " + Sounds.InWindow + " at most, loudness by energy to the power " + Sounds.HitCurve +
            (Crashes.BreakUp ? "; skins broken up from " + Crashes.BreakSlow + " to " + Crashes.BreakFast + " m/s (a burst at least " + Crashes.BurstBreak + "), the largest piece " + Crashes.BreakBiggest0 + " to " + Crashes.BreakBiggest1 +
                " of what comes off, the rest by size to the power -" + Crashes.BreakPower + ", " + Crashes.BreakKept + " at most in pieces, none stringier than " + Crashes.Stringy + ", grouped from " + Crashes.ClusterFrom + " panels" +
                (Crashes.TestBreakQ >= 0f ? ", every break-up taken as " + Crashes.TestBreakQ : "") : "; skins not broken up by the blow, each panel its own piece or not") +
            (Crashes.KeepMass ? "; the metal of panels in no piece folded into the pieces, " + Crashes.FineShare + " of it lost as fine debris (" + Crashes.FineGround + " ground away, " +
                Crashes.FineSolid + " of a solid part), no piece past " + Crashes.DenseMost + " times its own area's metal, a piece made of them if none was and more than " + Crashes.KeepFrom +
                " times the least piece's would be lost" + (Crashes.CarryOwed ? ", what none takes owed by the part, folded into its later pieces and given to those about, up to " +
                Crashes.DenseSettle + " times as it goes" : ", what none takes lost at once") : "; pieces weighing their own panels only, the rest lost") +
            (Crashes.ThrownByMass ? "; pieces thrown by their mass to the power -" + Crashes.KickPower + " (" + Crashes.KickLeast + " to " + Crashes.KickMost + " of a panel's kick), crushed ones out " + Crashes.CrushKick +
                " m/s and up " + Crashes.CrushUp + " m/s at most, fanned " + Crashes.CrushFan + " degrees, skipping within " + Crashes.SkidFan + " degrees, turning with " + Crashes.SpinKept + " of their part's turning and by their tearing, " +
                Crashes.TearSpinLeast + " to " + Crashes.TearSpinMost + " rad/s" : "; pieces thrown as they used to be, whatever their mass") +
            (Crashes.BurstByPropellant ? "; bursts by what is in the tank, " + Crashes.BurstBiprop + "/" + Crashes.BurstMono + "/" + Crashes.BurstSolid + "/" + Crashes.BurstFuel +
                " J a kg of fuel and oxidiser, monopropellant, solid and fuel alone, thrown at " + Crashes.BurstLeast + " to " + Crashes.BurstMost + " m/s; fuel alone leaving " + Crashes.FuelLeave +
                " of the skin, its blast " + Crashes.FuelBlast + " and shove " + Crashes.FuelShove + "; catching " + Crashes.CatchBase + " at " + Crashes.CatchSlow + " m/s, " +
                Crashes.CatchRise + " more by " + Crashes.CatchFast + " m/s, " + Crashes.CatchMost + " at most; rings " + Frames.RingKg + " and stringers " + Frames.BarKg + " kg a metre"
                : "; tanks going up as they used to, whatever is in them") +
            (Fragmentation.Bits.Coulomb ? "; bits sliding by friction " + Fragmentation.Bits.GripPaved + " on paving, " + Fragmentation.Bits.GripSoil + " on soil, " + Fragmentation.Bits.GripEarth + " earth (" +
                Fragmentation.Bits.GripMetal + "/" + Fragmentation.Bits.GripBolt + "/" + Fragmentation.Bits.GripFoil + " shreds, bolts, foil where the ground is not known), times " + Fragmentation.Bits.GripTimes +
                ", bouncing " + Fragmentation.Bits.BounceMetal + "/" + Fragmentation.Bits.BounceBolt + "/" + Fragmentation.Bits.BounceSoft + ", at rest below " + Fragmentation.Bits.RestSpeed + " m/s, lying on the ground below " +
                Fragmentation.Bits.Settle + " m/s into it and within " + Fragmentation.Bits.Touch + " m, spin damped " + Fragmentation.Bits.SpinDamp + " and laid flat " + Fragmentation.Bits.LieRate + " a second, " +
                Fragmentation.Bits.RaysPerFrame + " rays a frame for the ground" + (Fragmentation.Bits.FirstTouch ? " (as many a " + Fragmentation.Bits.RaysFor + "th of a second, up to four times that, and " +
                Fragmentation.Bits.FirstRays + " more for first touches only, each looked for where it will come down, within " + Fragmentation.Bits.FirstAhead + " s, and again as it touches if more than " + Fragmentation.Bits.AheadNear + " m from there)" : "") +
                ", again every " + Fragmentation.Bits.Refind + " m" + (Fragmentation.Bits.FirstTouch ? " (" + Fragmentation.Bits.RefindSloped + " m on sloping ground)" : "") + ", reaching " + Fragmentation.Bits.RaySlope +
                " m farther each way for each metre gone; " + Fragmentation.Bits.FlightRays + " looks a frame along the flight of those more than " + Fragmentation.Bits.FlightFrom + " m from their ground"
                : "; bits stopping as they used to, a share of their speed a frame") + (Fragmentation.Bits.Drag ? "" : "; bits not slowed by the air");

        static int costFrame;
        static float costTime;

        /// <summary>What the mod's own work on the game's thread has cost since this was last asked, a frame; and the frame rate.</summary>
        public static string Cost()
        {
            int frames = Mathf.Max(1, Time.frameCount - costFrame);
            float seconds = Time.realtimeSinceStartup - costTime;
            double ms = 1000.0 / System.Diagnostics.Stopwatch.Frequency / frames;
            string say = frames + " frames in " + seconds.ToString("F2") + " s (" + (frames / Mathf.Max(0.01f, seconds)).ToString("F1") + " a second): each step's work " + (Crashes.FixedTicks * ms).ToString("F2") +
                         " ms a frame (of which breaking up " + (Crashes.BreakTicks * ms).ToString("F2") + "), telling the explosions mod " + (Crashes.AskedTicks * ms).ToString("F2") + "; " + Piece.Count + " pieces";
            Crashes.FixedTicks = Crashes.AskedTicks = Crashes.BreakTicks = 0;
            costFrame = Time.frameCount; costTime = Time.realtimeSinceStartup;
            return say;
        }

        public static string Surfaces() => string.Join(" | ", Crashes.Surfaces.ToArray());

        /// <summary>(Since 0.4.0, the development build: each loaded craft, how far from the craft flown, its situation, whether it is
        /// on rails, and the distance on the ground it is put on rails at (350 m as the game has it; more for a watched wreck).)</summary>
        public static string Ranges()
        {
            Vessel me = FlightGlobals.ActiveVessel;
            var o = new System.Text.StringBuilder();
            foreach (Vessel v in FlightGlobals.VesselsLoaded)
            {
                if (v == null) continue;
                float d = me != null ? (float)(v.CoMD - me.CoMD).magnitude : 0f;
                o.Append(v.vesselName + ": " + d.ToString("F0") + " m off, " + v.situation + (v.packed ? ", ON RAILS" : "") + ", on the ground on rails from " + (v.vesselRanges != null ? v.vesselRanges.landed.pack.ToString("F0") : "?") + " m, " + v.srfSpeed.ToString("F1") + " m/s\n");
            }
            return o.Length > 0 ? o.ToString() : "nothing loaded";
        }

        public static string Layers() => Fragmentation.Layers.Table();

        /// <summary>"off": the mod stands aside (crashes as the game has them, for comparing); "on": back (not a setting: nothing is written).</summary>
        public static string Switch(string words)
        {
            Crashes.TestOff = (words ?? "").Trim().ToLowerInvariant() == "off";
            return Crashes.TestOff ? "standing aside" : "on";
        }

        /// <summary>What is going on: the craft being watched, the parts that are hurt, the pieces, and what happened lately.</summary>
        public static string Stats()
        {
            var say = new StringBuilder(Crashes.Report).Append('\n');
            Crashes c = Crashes.Instance;
            if (c != null)
                foreach (Wreck w in c.Wrecks)
                {
                    Vessel v = w.vessel;
                    if (v == null) continue;
                    say.Append(w.name).Append(": ").Append(v.parts.Count).Append(" parts, ").Append(v.srf_velocity.magnitude.ToString("F1")).Append(" m/s, ").Append(v.radarAltitude.ToString("F1")).Append(" m up, slid ")
                       .Append(w.slid.ToString("F0")).Append(" m, hardest ").Append(w.hardest.ToString("F0")).Append(" m/s").Append(w.inContact ? ", on the ground" : "").Append('\n');
                    // (and what the hurt came to, kilojoules: each part's hurt times what it takes to crush it through, summed over the
                    // craft, beside half the craft's mass times the square of the hardest blow's speed, to check the blows' energy budget)
                    float spent = 0f;
                    foreach (Hits h in w.hits)
                        if (h != null && h.damage > 0.01f && h.part != null)
                        {
                            // (the energy that went into it, as each blow was reckoned: no longer its hurt times one strength, since what
                            // it takes now goes by the way it was struck, see Crashes.Capacity(h, way))
                            float kj = h.spent;
                            spent += kj;
                            say.Append("  ").Append(h.part.partInfo != null ? h.part.partInfo.title : h.part.name).Append(": hurt ").Append(h.damage.ToString("F2")).Append(" (").Append(kj.ToString("F1")).Append(" kJ), crushed ").Append(h.crushed.ToString("F2"))
                               .Append(h.leaking ? ", leaking" : "").Append(h.gone ? ", gone" : "").Append('\n');
                        }
                    float mass = v.GetTotalMass();
                    say.Append("  hurt in all ").Append(spent.ToString("F1")).Append(" kJ; its ").Append(mass.ToString("F2")).Append(" t now, at its hardest blow's speed, has ")
                       .Append((0.5f * mass * w.hardest * w.hardest).ToString("F1")).Append(" kJ\n");
                }
            say.Append(Budget("")).Append('\n');
            say.Append(Heard("")).Append('\n');
            say.Append(Breakup("")).Append('\n');
            say.Append(Thrown("")).Append('\n');
            say.Append(Burst("")).Append('\n');
            say.Append(Bits("")).Append('\n');
            int moving = 0, resting = 0, burning = 0;
            foreach (Piece p in Piece.All) { if (p == null) continue; if (p.resting) resting++; else moving++; if (p.burns > 0f) burning++; }
            say.Append("pieces: ").Append(moving).Append(" moving, ").Append(resting).Append(" at rest, ").Append(burning).Append(" burning\n");
            say.Append(Figures()).Append('\n');
            say.Append("heard: ground ").Append(Hits.HeardGround).Append(", craft ").Append(Hits.HeardCraft).Append(", its own craft ").Append(Hits.HeardSameCraft).Append(", other things ").Append(Hits.HeardOther)
               .Append(", pieces ").Append(Hits.HeardPieces).Append(", while not armed ").Append(Hits.HeardUnarmed).Append("; last not ground: ").Append(Hits.LastOther).Append('\n');
            // (how often a craft's turning could not be turned back and a stand-in was taken: about never, for any craft the game makes)
            say.Append("turnings inverted ").Append(Mat3.Inverted).Append(", taken as singular ").Append(Mat3.Fallbacks).Append('\n');
            say.Append("parts let go and held from being flung: ").Append(Crashes.PartedHeld).Append(", the worst would have been ").Append(Crashes.PartedWorst.ToString("F0")).Append(" m/s\n");
            say.Append(Crashes.Notes(25));
            return say.ToString();
        }

        public static string Notes() => Crashes.Notes(60);

        /// <summary>(0.10.0) The game's physics warp at a place in its list, as the player's Alt and full stop set it ("3": four times; "0": none).</summary>
        public static string PhysicsWarp(string rate)
        {
            if (TimeWarp.fetch == null || !int.TryParse(rate, out int at)) return "no warp to set";
            TimeWarp.fetch.Mode = TimeWarp.Modes.LOW;
            TimeWarp.SetRate(at, true, false);
            return "physics warp " + TimeWarp.CurrentRate.ToString("F1", CultureInfo.InvariantCulture) + ", a step " + Time.fixedDeltaTime.ToString("F3", CultureInfo.InvariantCulture) + " s";
        }

        /// <summary>
        /// (0.10.0) What the craft flown carries at its joints and in its tanks' walls (see Strain): "now", the hardest loaded this moment; "peaks",
        /// the hardest each has been loaded since "clear" (or since it began to fly); with how many to say ("peaks 20").
        /// </summary>
        public static string Strained(string words)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            Strain s = Crashes.Instance != null ? Crashes.Instance.StrainOf(v) : null;
            if (s == null) return "nothing worked out for " + (v != null ? v.GetDisplayName() : "no craft") + (v != null ? " (" + v.situation + ")" : "");
            if (words != null && words.StartsWith("clear")) { s.Forget(); Crashes.StrainTicks = Crashes.StrainSteps = 0; return "cleared"; }
            if (words != null && words.StartsWith("all"))
                return string.Format(CultureInfo.InvariantCulture, "{0}|{1:F3}|{2:F2}|{3:F2}|{4:F3}|{5:F2}|{6}|{7:F3}|{8:F3}|{9:F3}|{10:F2}\n", v.GetDisplayName(), s.mass, v.altitude, v.srfSpeed, v.dynamicPressurekPa,
                                     Vector3.Angle(v.srf_velocity, v.ReferenceTransform.up), s.known ? 1 : 0, s.gains.magnitude, s.measured.magnitude, s.badly, s.wind) + s.All();
            bool peaks = words != null && words.StartsWith("peaks");
            int most = 12;
            foreach (string one in (words ?? "").Split(' ')) if (int.TryParse(one, out int k)) most = k;
            var o = new StringBuilder();
            CultureInfo inv = CultureInfo.InvariantCulture;
            o.Append(v.GetDisplayName() + ": " + s.links.Count + " bodies of " + v.parts.Count + " parts, " + s.mass.ToString("F2", inv) + " t; at " + v.altitude.ToString("F0", inv) + " m, " + v.srfSpeed.ToString("F0", inv) + " m/s, q "
                     + v.dynamicPressurekPa.ToString("F1", inv) + " kPa, " + Vector3.Angle(v.srf_velocity, v.ReferenceTransform.up).ToString("F0", inv) + " deg off its way; speeds up " + s.gains.magnitude.ToString("F1", inv) + " m/s2, measured "
                     + s.measured.magnitude.ToString("F1", inv) + " (the last step reckoned " + s.expected.magnitude.ToString("F1", inv) + ", apart " + (s.measured - s.expected).magnitude.ToString("F2", inv) + ")" + "; flown badly " + s.badly.ToString("F2", inv) + " (wind across it " + s.wind.ToString("F1", inv) + " kPa); snapped " + Crashes.Snapped + ", ripped " + Crashes.Ripped + (s.known ? "" : " NOT KNOWN")
                     + ", turning " + (s.turning.magnitude * Mathf.Rad2Deg).ToString("F1", inv) + " deg/s2; " + (Crashes.StrainTicks * 1e6 / System.Diagnostics.Stopwatch.Frequency / Math.Max(1, Crashes.StrainSteps)).ToString("F0", inv) + " us a step\n");
            var list = new List<Strain.Link>(s.links);
            list.Sort((a, b) => peaks ? Mathf.Max(b.peak, b.wallPeak).CompareTo(Mathf.Max(a.peak, a.wallPeak)) : Mathf.Max(b.load, b.wall).CompareTo(Mathf.Max(a.load, a.wall)));
            for (int k = 0; k < list.Count && k < most; k++)
            {
                Strain.Link l = list[k];
                Part p = l.part;
                if (p == null) continue;
                PartJoint j = p.attachJoint;
                string stock = j != null && j.joints != null && j.joints.Count > 0 && j.joints[0] != null
                    ? j.joints.Count + "x" + j.joints[0].breakForce.ToString("F0", inv) + "/" + j.joints[0].breakTorque.ToString("F0", inv) + (j.joints[0].angularXMotion == ConfigurableJointMotion.Locked ? " locked" : " spring " + j.stiffness.ToString("F0", inv)) : "no joint";
                o.Append((p.partInfo != null ? p.partInfo.title : p.name) + (p.parent != null ? " on " + (p.parent.partInfo != null ? p.parent.partInfo.title : p.parent.name) : " (root)") + (l.up < 0 ? "" : l.stack ? ", stack " : ", side ") + l.wide.ToString("F2", inv) + " m, game's " + stock + ": ");
                if (peaks) o.Append("joint " + l.peak.ToString("F2", inv) + " (bend " + l.peakBend.ToString("F0", inv) + " kNm, pull " + l.peakPull.ToString("F0", inv) + ", shear " + l.peakShear.ToString("F0", inv) + " kN, twist " + l.peakTwist.ToString("F0", inv) + "; takes " + l.takesBend.ToString("F0", inv) + ", " + l.takesPull.ToString("F0", inv) + ", q " + l.peakQ.ToString("F1", inv) + ")"
                                    + (l.tube ? "; wall " + l.wallPeak.ToString("F2", inv) + " (" + l.bore.ToString("F2", inv) + " x " + l.length.ToString("F1", inv) + " m, bend " + l.wallPeakBend.ToString("F0", inv) + " at " + l.wallPeakPlace.ToString("F1", inv) + ")" : ""));
                else o.Append("joint " + l.load.ToString("F2", inv) + " (bend " + l.bend.ToString("F0", inv) + " kNm, pull " + l.pull.ToString("F0", inv) + ", shear " + l.shear.ToString("F0", inv) + " kN, twist " + l.twist.ToString("F0", inv) + "; takes " + l.takesBend.ToString("F0", inv) + ", " + l.takesPull.ToString("F0", inv) + ")"
                              + (l.tube ? "; wall " + l.wall.ToString("F2", inv) + " (" + l.bore.ToString("F2", inv) + " x " + l.length.ToString("F1", inv) + " m, bend " + l.wallBend.ToString("F0", inv) + ", pull " + l.wallPull.ToString("F0", inv) + " at " + l.wallAt.ToString("F1", inv) + ")" : ""));
                o.Append("\n");
            }
            return o.ToString();
        }

        /// <summary>
        /// The blows' energy budget (see Crashes.energyScale): the last step with strikes beyond their tolerance, the share of its own energy
        /// each blow of it was given, what they asked between them and what the craft had, kilojoules; the least share since last cleared and
        /// how many steps were scaled below 0.95. "reset": cleared, before a test.
        /// </summary>
        public static string Budget(string words)
        {
            if ((words ?? "").Trim().ToLowerInvariant() == "reset")
            {
                Crashes.BudgetLast = Crashes.BudgetLeast = 1f;
                Crashes.BudgetAsked = Crashes.BudgetHad = 0f;
                Crashes.BudgetSteps = 0;
            }
            return "blows' budget " + (Crashes.EnergyBudget ? "on" : "off") + ": last step scaled by " + Crashes.BudgetLast.ToString("F2") + " (asked " + Crashes.BudgetAsked.ToString("F1") + " kJ, had " +
                Crashes.BudgetHad.ToString("F1") + " kJ), least " + Crashes.BudgetLeast.ToString("F2") + ", steps scaled below 0.95: " + Crashes.BudgetSteps;
        }

        /// <summary>
        /// How parts' skins broke up (see Crashes.Cluster): the last group of panels made into pieces, of which part, by what, how hard (q, 0
        /// to 1), its panels and area, how many pieces it was to be and how many were made, their areas largest first, how many groups were
        /// stopped short of a ribbon or had nowhere to grow, and how many panels went to bits for none taking them; then, for each part torn
        /// since last cleared, how hard it last broke up, its pieces' masses largest first (with the metal folded into them, see
        /// Crashes.Fold), the largest one's share of them, what they come to beside the part's mass as built, the metal lost as fine debris
        /// (and of it what the ground ground away) and any no piece could take, split by why (the pieces made were full at DenseMost; none
        /// was made, the pieces about being at their most; none was made for any other reason), the area of the panels that went to
        /// bits, and whether the part went altogether ("gone": broken up by us; "gone by the game": no longer there, as a part the game
        /// destroyed itself; else still on, and what it lost was only some of its skin), and (since 2026-11-04, see Crashes.CarryOwed) what it
        /// owed that was given later to its pieces still about (in what they come to) and what it still owes; and then all of that summed over those parts. Only
        /// the latest sixty-four parts have a line, but the sums are over every one kept (Crashes.BrokeUpsKept), and how many were left
        /// out of the lines, or let go altogether, is said.
        /// "reset": cleared, before a test.
        /// </summary>
        public static string Breakup(string words)
        {
            if ((words ?? "").Trim().ToLowerInvariant() == "reset")
            {
                Crashes.BrokeUps.Clear();
                Crashes.BrokeUpsLetGo = 0;
                Crashes.BreakGrouped = 0;
                Crashes.BreakLastPart = "";
            }
            var say = new StringBuilder();
            say.Append("panels grouped into pieces ").Append(Crashes.BreakGrouped).Append(" times");
            if (Crashes.BreakLastPart.Length > 0)
            {
                say.Append("; last ").Append(Crashes.BreakLastPart).Append(", ").Append(Crashes.BreakLastWhy).Append(" at q ").Append(Crashes.BreakLastQ.ToString("F2")).Append(": ")
                   .Append(Crashes.BreakLastPanels).Append(" panels, ").Append(Crashes.BreakLastArea.ToString("F2")).Append(" m2, to be ").Append(Crashes.BreakLastTargets).Append(" pieces, made ")
                   .Append(Crashes.BreakLastMade).Append(" (");
                for (int k = 0; k < Crashes.BreakLastTargets && k < Crashes.BreakLastAreas.Length; k++) say.Append(k > 0 ? ", " : "").Append(Crashes.BreakLastAreas[k].ToString("F2"));
                say.Append(" m2); stopped short of a ribbon ").Append(Crashes.BreakLastStringy).Append(", nowhere to grow ").Append(Crashes.BreakLastBlocked).Append(", panels none took ").Append(Crashes.BreakLastLeft);
            }
            // (the sums over the parts listed: pieces, built, fine, ground away, lost and its three causes, kilograms; how many parts and how many gone)
            float allKept = 0f, allBuilt = 0f, allFine = 0f, allGround = 0f, allLost = 0f, allNone = 0f, allFull = 0f, allCap = 0f, allSettled = 0f, allOwed = 0f;
            int parts = 0, partsGone = 0, allPieces = 0;
            // (every part kept is in the sums, but only the latest sixty-four have a line of their own: a big crash tears hundreds)
            const int listed = 64;
            int listFrom = Mathf.Max(0, Crashes.BrokeUps.Count - listed);
            for (int i = 0; i < Crashes.BrokeUps.Count; i++)
            {
                Crashes.BrokeUp r = Crashes.BrokeUps[i];
                float[] kg = r.kg.ToArray();
                Array.Sort(kg);
                Array.Reverse(kg);
                float sum = 0f;
                foreach (float m in kg) sum += m;
                // (and what it owed, given later to its pieces made before: in no piece's mass as made, see Crashes.Settle)
                float kept = sum + r.settledKg;
                // (a Hits is the part's own, and goes with it: one no longer there was destroyed, by us or by the game)
                bool goneByUs = r.gone, goneByGame = !r.gone && r.h == null;
                parts++;
                if (goneByUs || goneByGame) partsGone++;
                allPieces += kg.Length;
                allKept += kept; allBuilt += r.built; allFine += r.fineKg; allGround += r.groundKg;
                allLost += r.lostKg; allNone += r.lostNoneKg; allFull += r.lostFullKg; allCap += r.lostCapKg; allSettled += r.settledKg; allOwed += r.owedKg;
                if (i < listFrom) continue;
                say.Append('\n').Append("  ").Append(r.title).Append(goneByUs ? " (gone)" : goneByGame ? " (gone by the game)" : " (still on)").Append(": q ").Append(r.q.ToString("F2")).Append(", ").Append(kg.Length).Append(" pieces");
                if (kg.Length > 0)
                {
                    say.Append(" (");
                    for (int k = 0; k < kg.Length && k < 16; k++) say.Append(k > 0 ? ", " : "").Append(kg[k].ToString("F1"));
                    if (kg.Length > 16) say.Append(", ...");
                    say.Append(" kg), the largest ").Append((kg[0] / Mathf.Max(1e-6f, sum)).ToString("F2")).Append(" of them");
                }
                if (r.settledKg >= 0.05f) say.Append(", ").Append(r.settledKg.ToString("F1")).Append(" kg it owed given later to those about");
                if (r.owedKg >= 0.05f) say.Append(", still owed ").Append(r.owedKg.ToString("F1")).Append(" kg");
                say.Append("; in all ").Append(kept.ToString("F1")).Append(" kg of its ").Append(r.built.ToString("F1")).Append(" kg built (").Append((100f * kept / Mathf.Max(1e-6f, r.built)).ToString("F0"))
                   .Append("%), fine ").Append(r.fineKg.ToString("F1")).Append(" kg (ground away ").Append(r.groundKg.ToString("F1")).Append(" kg of it)");
                if (r.lostKg >= 0.05f)
                    say.Append(", ").Append(r.lostKg.ToString("F1")).Append(" kg more lost for no piece to take it (pieces full ").Append(r.lostFullKg.ToString("F1"))
                       .Append(", none made ").Append(r.lostNoneKg.ToString("F1")).Append(", none at the pieces' cap ").Append(r.lostCapKg.ToString("F1")).Append(')');
                say.Append("; panels to bits ").Append(r.bitsArea.ToString("F2")).Append(" m2");
            }
            if (parts > 0)
                say.Append('\n').Append("  in all, ").Append(parts).Append(" parts (").Append(partsGone).Append(" gone): ").Append(allPieces).Append(" pieces, ").Append(allKept.ToString("F1")).Append(" kg of ")
                   .Append(allBuilt.ToString("F1")).Append(" kg built (").Append((100f * allKept / Mathf.Max(1e-6f, allBuilt)).ToString("F0")).Append("%), fine ").Append(allFine.ToString("F1"))
                   .Append(" kg (ground away ").Append(allGround.ToString("F1")).Append(" kg of it), lost ").Append(allLost.ToString("F1")).Append(" kg (pieces full ").Append(allFull.ToString("F1"))
                   .Append(", none made ").Append(allNone.ToString("F1")).Append(", none at the pieces' cap ").Append(allCap.ToString("F1")).Append(')')
                   .Append("; of what was owed, given later to pieces about ").Append(allSettled.ToString("F1")).Append(" kg (in the pieces' sum), still owed ").Append(allOwed.ToString("F1")).Append(" kg");
            if (listFrom > 0) say.Append("; the latest ").Append(listed).Append(" listed above, ").Append(listFrom).Append(" earlier in the sums only");
            // (past BrokeUpsKept the oldest are let go, and are in neither: said, so that a sum short of them is never taken for the whole)
            if (Crashes.BrokeUpsLetGo > 0) say.Append('\n').Append("  ").Append(Crashes.BrokeUpsLetGo).Append(" parts earlier still let go, past the ").Append(Crashes.BrokeUpsKept).Append(" kept, in neither");
            return say.ToString();
        }

        /// <summary>
        /// How the pieces were thrown (see Crashes.MakePiece), since last cleared: how many; the share of a panel's kick they were given by
        /// their mass, least, mean and most; the speed the throwing gave them on average beside what they had as part of their part; how
        /// far the crushed were fanned about the way they were going, on average and at most; how many skipped on the ground as they were
        /// made, and how many of those went off a random way for going no way along it; and how fast they turned as made, on average, the
        /// small ones (under half a metre across, corner to corner), the middling and the large (over a metre), with what of that the
        /// small and the large had of their part's turning. "reset": cleared, before a test.
        /// </summary>
        public static string Thrown(string words)
        {
            if ((words ?? "").Trim().ToLowerInvariant() == "reset")
            {
                Crashes.ThrownMade = Crashes.ThrownFanned = Crashes.ThrownSkids = Crashes.ThrownSkidsRandom = Crashes.ThrownSmall = Crashes.ThrownMiddle = Crashes.ThrownLarge = 0;
                Crashes.ThrownKickLeast = float.MaxValue;
                Crashes.ThrownKickMost = Crashes.ThrownKickSum = Crashes.ThrownDvSum = Crashes.ThrownFanSum = Crashes.ThrownFanMost = 0f;
                Crashes.ThrownSpinSmall = Crashes.ThrownSpinMiddle = Crashes.ThrownSpinLarge = Crashes.ThrownKeptSmall = Crashes.ThrownKeptLarge = 0f;
            }
            int n = Crashes.ThrownMade;
            if (n == 0) return "pieces thrown " + (Crashes.ThrownByMass ? "by their mass" : "as they used to be") + ": none since last cleared";
            var say = new StringBuilder();
            say.Append("pieces thrown ").Append(Crashes.ThrownByMass ? "by their mass" : "as they used to be").Append(": ").Append(n).Append(", their kicks ").Append(Crashes.ThrownKickLeast.ToString("F2")).Append(" to ")
               .Append(Crashes.ThrownKickMost.ToString("F2")).Append(" of a panel's (on average ").Append((Crashes.ThrownKickSum / n).ToString("F2")).Append("), the throwing giving them ")
               .Append((Crashes.ThrownDvSum / n).ToString("F1")).Append(" m/s on average beside their part's speed");
            if (Crashes.ThrownFanned > 0)
                say.Append("; ").Append(Crashes.ThrownFanned).Append(" crushed fanned ").Append((Crashes.ThrownFanSum / Crashes.ThrownFanned).ToString("F1")).Append(" degrees on average, ").Append(Crashes.ThrownFanMost.ToString("F1")).Append(" at most");
            say.Append("; ").Append(Crashes.ThrownSkids).Append(" skipped on the ground, ").Append(Crashes.ThrownSkidsRandom).Append(" of them a random way");
            say.Append("; turning, under 0.5 m: ").Append(Crashes.ThrownSmall);
            if (Crashes.ThrownSmall > 0) say.Append(" at ").Append((Crashes.ThrownSpinSmall / Crashes.ThrownSmall).ToString("F1")).Append(" rad/s (").Append((Crashes.ThrownKeptSmall / Crashes.ThrownSmall).ToString("F1")).Append(" of it their part's)");
            say.Append(", 0.5 to 1 m: ").Append(Crashes.ThrownMiddle);
            if (Crashes.ThrownMiddle > 0) say.Append(" at ").Append((Crashes.ThrownSpinMiddle / Crashes.ThrownMiddle).ToString("F1")).Append(" rad/s");
            say.Append(", over 1 m: ").Append(Crashes.ThrownLarge);
            if (Crashes.ThrownLarge > 0) say.Append(" at ").Append((Crashes.ThrownSpinLarge / Crashes.ThrownLarge).ToString("F1")).Append(" rad/s (").Append((Crashes.ThrownKeptLarge / Crashes.ThrownLarge).ToString("F1")).Append(" of it their part's)");
            if (!Crashes.ThrownByMass) say.Append(" (turning not counted as they used to be thrown)");
            return say.ToString();
        }

        /// <summary>
        /// How tanks went up (see Crashes.GoUp and Crashes.BurstBiprop): the last one, what was in it, how much and its dry mass as built,
        /// the energy each kilogram of it gave its pieces and the speed that threw them at, the share of its skin it was to leave, its blast's
        /// push on the pieces about it and its shove on the craft, and the kick its rings and stringers were given; the pieces made since it
        /// went up (its own skin's first), how far they now lie from where it went up, along the ground, the middle one, on average and the
        /// farthest, and how many are still moving; the rings and stringers thrown since last cleared and what they weighed; and the leaks
        /// begun since last cleared, by how hard their tank was struck, under 20, 20 to 50 and over 50 m/s, how many began in air and how many
        /// of those caught, beside the chance of catching at a few speeds; the hypergolic, and those crushed through. "reset": cleared, before
        /// a test (call it before each throw or Leak).
        /// </summary>
        public static string Burst(string words)
        {
            if ((words ?? "").Trim().ToLowerInvariant() == "reset")
            {
                Crashes.BurstContents = -1; Crashes.BurstPart = ""; Crashes.BurstBody = null;
                for (int k = 0; k < 3; k++) Crashes.LeaksInAir[k] = Crashes.LeaksLit[k] = 0;
                Crashes.LeaksHypergolic = Crashes.LeaksCrushed = Crashes.LeaksNoAir = Crashes.LeaksNoAirLit = 0;
                Frames.RingsThrown = Frames.BarsThrown = 0;
                Frames.RingKgSum = Frames.RingKgMost = Frames.BarKgSum = Frames.BarKgMost = 0f;
            }
            var say = new StringBuilder();
            say.Append(Crashes.BurstByPropellant ? "bursts by what is in the tank: " : "bursts as they used to be: ");
            if (Crashes.BurstContents < 0) say.Append("nothing has gone up since last cleared");
            else
            {
                say.Append(Crashes.BurstPart).Append(" went up ").Append((Time.time - Crashes.BurstWhen).ToString("F1")).Append(" s ago, ").Append(Crashes.ContentsSaid[Crashes.BurstContents]).Append(", ")
                   .Append(Crashes.BurstFuelKg.ToString("F0")).Append(" kg in it, ").Append(Crashes.BurstDryKg.ToString("F0")).Append(" kg dry as built (").Append((Crashes.BurstFuelKg / Mathf.Max(1f, Crashes.BurstDryKg)).ToString("F1"))
                   .Append(" times)");
                if (Crashes.BurstByPropellant) say.Append(", ").Append(Crashes.BurstEnergy.ToString("F0")).Append(" J a kg into its pieces: thrown at ").Append(Crashes.BurstSpeed.ToString("F1")).Append(" m/s");
                say.Append("; its skin to leave ").Append(Crashes.BurstLeaveShare.ToString("F2")).Append(", its blast pushing ").Append(Crashes.BurstPush.ToString("F1")).Append(" m/s, its shove ")
                   .Append(Crashes.BurstShove.ToString("F2")).Append(" m/s, its frames kicked ").Append(Crashes.BurstFrameKick.ToString("F1")).Append(" m/s");
                // (the pieces since: how far they lie from where it went up, along the ground, as Where reckons distances)
                CelestialBody body = Crashes.BurstBody;
                if (body != null)
                {
                    var far = new List<float>();
                    int own = 0, moving = 0;
                    float sum = 0f;
                    foreach (Piece pc in Piece.All)
                    {
                        if (pc == null || pc.id <= Crashes.BurstFirstId) continue;
                        if (pc.id <= Crashes.BurstLastId) own++;
                        if (!pc.resting) moving++;
                        float d = (float)((Vector3d)pc.transform.position - body.GetWorldSurfacePosition(Crashes.BurstLat, Crashes.BurstLon, body.GetAltitude(pc.transform.position))).magnitude;
                        far.Add(d); sum += d;
                    }
                    far.Sort();
                    say.Append("\n  ").Append(far.Count).Append(" pieces made since (").Append(own).Append(" of its skin, of ").Append(Crashes.BurstLastId - Crashes.BurstFirstId).Append(" made)");
                    if (far.Count > 0)
                        say.Append(", lying from where it went up: the middle one ").Append(far[far.Count / 2].ToString("F0")).Append(" m, on average ").Append((sum / far.Count).ToString("F0"))
                           .Append(" m, the farthest ").Append(far[far.Count - 1].ToString("F0")).Append(" m; ").Append(moving).Append(" still moving");
                }
            }
            say.Append("\n  thrown since last cleared: ").Append(Frames.RingsThrown).Append(" rings");
            if (Frames.RingsThrown > 0) say.Append(" of ").Append((Frames.RingKgSum / Frames.RingsThrown).ToString("F1")).Append(" kg on average, ").Append(Frames.RingKgMost.ToString("F1")).Append(" at most");
            say.Append(", ").Append(Frames.BarsThrown).Append(" stringers");
            if (Frames.BarsThrown > 0) say.Append(" of ").Append((Frames.BarKgSum / Frames.BarsThrown).ToString("F1")).Append(" kg on average, ").Append(Frames.BarKgMost.ToString("F1")).Append(" at most");
            say.Append("\n  leaks since last cleared, in air, caught of begun: under 20 m/s ");
            for (int k = 0; k < 3; k++)
            {
                if (k == 1) say.Append(", 20 to 50 m/s ");
                if (k == 2) say.Append(", over 50 m/s ");
                say.Append(Crashes.LeaksLit[k]).Append(" of ").Append(Crashes.LeaksInAir[k]);
                if (Crashes.LeaksInAir[k] > 0) say.Append(" (").Append((100f * Crashes.LeaksLit[k] / Crashes.LeaksInAir[k]).ToString("F0")).Append("%)");
            }
            say.Append("; out of air ").Append(Crashes.LeaksNoAirLit).Append(" of ").Append(Crashes.LeaksNoAir).Append("; hypergolic ").Append(Crashes.LeaksHypergolic).Append(", crushed through ").Append(Crashes.LeaksCrushed);
            if (Crashes.BurstByPropellant)
                say.Append("; the chance of catching in air at 15, 25, 35, 50 and 70 m/s: ").Append(Crashes.Catch(15f).ToString("F2")).Append(", ").Append(Crashes.Catch(25f).ToString("F2")).Append(", ")
                   .Append(Crashes.Catch(35f).ToString("F2")).Append(", ").Append(Crashes.Catch(50f).ToString("F2")).Append(", ").Append(Crashes.Catch(70f).ToString("F2"));
            else say.Append("; catching in air three times in four");
            return say.ToString();
        }

        // (the last throw of bits made by Bits below: their numbers, where from and which way, when, how fast, on what ground and its friction)
        static int bitsFirst = 1, bitsLast;
        static Vector3 bitsFrom, bitsWay, bitsUp;
        static float bitsAt, bitsSpeed, bitsGrip = -1f, bitsG = 9.81f;
        static string bitsGround = "";
        static int fpsWas = int.MinValue;
        static Vector3[] bitsSeenAt, bitsSeenV;
        static bool[] bitsSeenDown;

        /// <summary>
        /// How far the bits slide (see Bits.Slide): "v=20 kind=metal n=50" throws so many bits of a kind ("metal", "paint", "burnt", "foil",
        /// "bolt", "clod", "turf") along the ground at so many metres a second, from "height=0.2" metres above the ground "ahead=15" metres
        /// before the craft being flown, along its heading (or "heading=90", degrees from north), "size=0.15" metres the biggest of them,
        /// with the friction of the ground found there as a crash's bits would have it; "fps=30" also holds the game to so many frames a
        /// second ("fps=0": as it was). Then "" (some six seconds on): how many of them are about, how many at rest, their distance along
        /// the ground from where they were thrown (mean, nine in ten within, farthest, and mean down the way they were thrown), the moving
        /// ones' mean speed, beside v squared over 2 mu g; the frame rate; and since last cleared, how many rays were cast for the ground
        /// under them, how often one waited for a ray, how many were found floating over the ground where they came to rest (and fell
        /// again) or sunk in it (and were set on it, by how much at most), how many came to rest, and how many went to make room (of
        /// them, still flying); the farthest a bit had gone from where its ground was found when it was looked for, and the longest
        /// ray that took (see Bits.RaySlope); and how many times bits thrown far were looked along in flight, and how many of those
        /// were caught in a hill they flew into. Then (since 2026-11-04) how many were lifted on to the real ground while sliding, as they
        /// first touched and as they were looked for again (and by how much at most); and of those found sunk more than half a metre where
        /// they came to rest, which ray found the ground, how many had waited for a ray and how many had had one before, how far they
        /// had gone from where their ground was last found and how far they had slid since their last ray (mean and most), their
        /// kinds, what they were found on (collider and layer), and the first eight of them one by one. And (since 2026-11-04, see
        /// Bits.FirstTouch) how many times where a bit would come down was looked for ahead, how often ground was found there, how often
        /// above the flat the bit had and above the bit itself (and by how much at most), how many first touches took a ray kept for them,
        /// and the most rays any frame cast. "reset": those cleared, before a test.
        /// </summary>
        public static string Bits(string words)
        {
            try { return BitsNow(words ?? ""); }
            catch (Exception ex) { return "failed: " + ex; }
        }

        static string BitsNow(string words)
        {
            if (words.Trim().ToLowerInvariant() == "reset")
            {
                Fragmentation.Bits.DevRays = Fragmentation.Bits.DevShort = Fragmentation.Bits.DevAfloat = Fragmentation.Bits.DevLifted = 0;
                Fragmentation.Bits.DevRested = Fragmentation.Bits.DevDropped = Fragmentation.Bits.DevDroppedFlying = 0;
                Fragmentation.Bits.DevLiftMost = Fragmentation.Bits.DevReachMost = Fragmentation.Bits.DevFarMost = 0f;
                Fragmentation.Bits.DevCaught = Fragmentation.Bits.DevFlightLooks = Fragmentation.Bits.DevMissed = 0;
                Fragmentation.Bits.DevClearLifts();
                return "cleared";
            }
            var say = new StringBuilder();
            float fps = Num(words, "fps", -1f);
            if (fps >= 0f)
            {
                if (fpsWas == int.MinValue) fpsWas = Application.targetFrameRate;
                Application.targetFrameRate = fps > 0f ? Mathf.RoundToInt(fps) : fpsWas;
                say.Append("frame rate held to ").Append(Application.targetFrameRate).Append(QualitySettings.vSyncCount > 0 ? " (but vertical sync is on, which overrides it)" : "").Append("; ");
            }
            string kindWord = Word(words, "kind");
            if (kindWord.Length > 0 || Num(words, "v", -1f) >= 0f || Num(words, "n", -1f) > 0f)
            {
                Vessel v = FlightGlobals.ActiveVessel;
                if (v == null) return "nothing is being flown";
                CelestialBody body = v.mainBody;
                Vector3 there = (Vector3)v.CoMD;
                Vector3 up = (Vector3)FlightGlobals.getUpAxis(body, there);
                Vector3 north = Vector3.ProjectOnPlane(body.transform.up, up).normalized;
                float heading = Num(words, "heading", float.NaN);
                Vector3 way = float.IsNaN(heading) ? Vector3.ProjectOnPlane(v.transform.up, up) : Quaternion.AngleAxis(heading, up) * north;
                if (way.sqrMagnitude < 0.01f) way = north;
                way.Normalize();
                Vector3 over = there + way * Num(words, "ahead", 15f);
                if (!Physics.Raycast(over + up * 50f, -up, out RaycastHit hit, 500f, 1 << 15, QueryTriggerInteraction.Ignore)) return say + "no ground found ahead of the craft";
                Fragmentation.Bits.Kind kind = Fragmentation.Bits.Kind.Metal;
                if (kindWord.Length > 0)
                {
                    try { kind = (Fragmentation.Bits.Kind)Enum.Parse(typeof(Fragmentation.Bits.Kind), kindWord, true); }
                    catch (Exception) { return say + "no kind of bit called '" + kindWord + "'"; }
                }
                // ("paint=R/G/B", or "paint=L" for a grey: shreds of skin in that paint, as a crash throws them off a part
                // whose texture has been read, see Hull.SkinAt and Bits.Skin)
                string paintWord = Word(words, "paint");
                if (paintWord.Length > 0)
                {
                    var ch = new float[3];
                    string[] said = paintWord.Split('/');
                    for (int c = 0; c < 3; c++)
                        if (!float.TryParse(said[said.Length > 2 ? c : 0], NumberStyles.Float, CultureInfo.InvariantCulture, out ch[c])) return say + "no paint '" + paintWord + "'";
                    kind = Fragmentation.Bits.Skin(new Color(ch[0], ch[1], ch[2], 1f));
                }
                bool earthen = kind == Fragmentation.Bits.Kind.Clod || kind == Fragmentation.Bits.Kind.Turf;
                // (the ground there as a crash's bits would find it: paving but not the space centre's lawns, else the ground of the place)
                bool paved = Crashes.Paved(hit.collider) && !(Crashes.TellLawn && Ground.Lawn(hit.point, up));
                Ground.Feel feel = paved ? null : Crashes.TestGround >= 0 && Crashes.TestGround <= (int)Ground.Kind.Regolith ? Ground.FeelOf((Ground.Kind)Crashes.TestGround)
                    : Ground.FeelOf(Ground.KindAt(body, body.GetLatitude((Vector3d)hit.point), body.GetLongitude((Vector3d)hit.point)));
                float grip = earthen ? -1f : Fragmentation.Bits.Grip(feel, paved);
                float biggest = Num(words, "size", kind == Fragmentation.Bits.Kind.Bolt ? 0.04f : 0.15f);
                bitsSpeed = Num(words, "v", 20f);
                bitsFrom = hit.point + up * Num(words, "height", 0.2f);
                bitsWay = way; bitsUp = up;
                bitsAt = Time.time;
                bitsG = ((Vector3)FlightGlobals.getGeeForceAtPosition(bitsFrom, body)).magnitude;
                bitsFirst = Fragmentation.Bits.LastId + 1;
                // ("spread=M": each bit's speed spread by so much every way, metres a second; none, all go alike and lie in a heap)
                Fragmentation.Bits.Emit(bitsFrom, way * bitsSpeed, Num(words, "spread", 0f), Mathf.Max(1, (int)Num(words, "n", 50f)), biggest * 0.15f, biggest, kind, 0f, 0f, 0f, grip);
                bitsLast = Fragmentation.Bits.LastId;
                bitsGrip = Fragmentation.Bits.DevLastGrip;
                bitsGround = (paved ? "paving" : feel != null ? feel.Kind.ToString().ToLowerInvariant() : "?") + (bitsGrip >= 0f ? ", friction " + bitsGrip.ToString("F2") : ", its kind's own friction");
                say.Append("threw ").Append(bitsLast - bitsFirst + 1).Append(' ').Append(kind).Append(" bits at ").Append(bitsSpeed.ToString("F1")).Append(" m/s from ").Append(Num(words, "height", 0.2f).ToString("F2"))
                   .Append(" m above ").Append(bitsGround).Append(" on ").Append(body.bodyName).Append(" (gravity ").Append(bitsG.ToString("F2")).Append(" m/s2): ask again in six seconds\n");
            }
            if (bitsLast >= bitsFirst)
            {
                if (bitsSeenAt == null) { bitsSeenAt = new Vector3[1000]; bitsSeenV = new Vector3[1000]; bitsSeenDown = new bool[1000]; }
                int n = Fragmentation.Bits.Find(bitsFirst, bitsLast, bitsSeenAt, bitsSeenV, bitsSeenDown);
                var far = new float[n];
                float sum = 0f, along = 0f, speeds = 0f;
                int resting = 0;
                for (int k = 0; k < n; k++)
                {
                    Vector3 off = Vector3.ProjectOnPlane(bitsSeenAt[k] - bitsFrom, bitsUp);
                    far[k] = off.magnitude;
                    sum += far[k];
                    along += Vector3.Dot(off, bitsWay);
                    if (bitsSeenDown[k]) resting++;
                    else speeds += bitsSeenV[k].magnitude;
                }
                Array.Sort(far);
                float mu = bitsGrip >= 0f ? bitsGrip * Fragmentation.Bits.GripTimes : -1f;
                say.Append("the last throw, ").Append((Time.time - bitsAt).ToString("F1")).Append(" s ago on ").Append(bitsGround).Append(": ").Append(n).Append(" of ").Append(bitsLast - bitsFirst + 1).Append(" about, ")
                   .Append(resting).Append(" at rest");
                if (n > resting) say.Append(", the rest at ").Append((speeds / (n - resting)).ToString("F1")).Append(" m/s on average");
                if (n > 0)
                    say.Append("; from where they were thrown ").Append((sum / n).ToString("F1")).Append(" m on average, nine in ten within ").Append(far[Mathf.Min(n - 1, Mathf.CeilToInt(0.9f * n) - 1)].ToString("F1"))
                       .Append(" m, the farthest ").Append(far[n - 1].ToString("F1")).Append(" m, ").Append((along / n).ToString("F1")).Append(" m on average down the way they were thrown");
                if (mu > 0f) say.Append("; v squared over 2 mu g: ").Append((bitsSpeed * bitsSpeed / (2f * mu * bitsG)).ToString("F1")).Append(" m").Append(Fragmentation.Bits.Drag ? " (less the air's drag: bitair=0 to leave it out)" : "");
                say.Append('\n');
            }
            say.Append("frame rate ").Append((1f / Mathf.Max(1e-4f, Time.smoothDeltaTime)).ToString("F0")).Append(" a second (held to ").Append(Application.targetFrameRate).Append(", vertical sync ").Append(QualitySettings.vSyncCount).Append("); bits ")
               .Append(Fragmentation.Bits.Count).Append(" about; rays for the ground ").Append(Fragmentation.Bits.DevRays).Append(", waited for one ").Append(Fragmentation.Bits.DevShort)
               .Append(", found floating where they rested ").Append(Fragmentation.Bits.DevAfloat).Append(", sunk ").Append(Fragmentation.Bits.DevLifted).Append(" (at most ").Append(Fragmentation.Bits.DevLiftMost.ToString("F2"))
               .Append(" m), no ground found under ").Append(Fragmentation.Bits.DevMissed).Append(" (left on the ground they were given), come to rest ").Append(Fragmentation.Bits.DevRested).Append(", gone to make room ").Append(Fragmentation.Bits.DevDropped).Append(" (still flying ").Append(Fragmentation.Bits.DevDroppedFlying).Append(')')
               .Append("; the farthest a bit had gone from its ground when looked for ").Append(Fragmentation.Bits.DevFarMost.ToString("F0")).Append(" m, the longest ray ").Append(Fragmentation.Bits.DevReachMost.ToString("F0"))
               .Append(" m; looked along in flight ").Append(Fragmentation.Bits.DevFlightLooks).Append(" times, caught in a hill ").Append(Fragmentation.Bits.DevCaught);
            // (why they were sunk: lifts while sliding, and the deep ones where they came to rest, see Bits.DevDeepOne)
            say.Append("\nlifted on to the ground while sliding: as they first touched ").Append(Fragmentation.Bits.DevSlideLiftedFirst).Append(" (at most ").Append(Fragmentation.Bits.DevSlideLiftFirstMost.ToString("F2"))
               .Append(" m), looked for again ").Append(Fragmentation.Bits.DevSlideLiftedAgain).Append(" (at most ").Append(Fragmentation.Bits.DevSlideLiftAgainMost.ToString("F2")).Append(" m)");
            // (since 2026-11-04, see Bits.FirstTouch: where they would come down looked for ahead, and the rays by time)
            say.Append("\nfirst touches ").Append(Fragmentation.Bits.FirstTouch ? "looked for ahead" : "as before (bitfirst=0)").Append(": where they would come down looked for ").Append(Fragmentation.Bits.DevAhead)
               .Append(" times, ground found ").Append(Fragmentation.Bits.DevAheadFound).Append(", above the flat they had ").Append(Fragmentation.Bits.DevAheadRose).Append(" (at most ").Append(Fragmentation.Bits.DevAheadRiseMost.ToString("F2"))
               .Append(" m), above the bit itself and not taken ").Append(Fragmentation.Bits.DevAheadUnder).Append(" (at most ").Append(Fragmentation.Bits.DevAheadUnderMost.ToString("F2"))
               .Append(" m); rays kept for first touches taken ").Append(Fragmentation.Bits.DevFirstKept).Append("; the most rays in a frame ").Append(Fragmentation.Bits.DevRaysMost);
            int deep = Fragmentation.Bits.DevDeep;
            say.Append("\nsunk over 0.5 m where they rested ").Append(deep);
            if (deep > 0)
            {
                say.Append(": found by the first ray ").Append(Fragmentation.Bits.DevDeepFirst).Append(", the second ").Append(Fragmentation.Bits.DevDeepSecond).Append("; had waited for a ray ").Append(Fragmentation.Bits.DevDeepWaited)
                   .Append(", had had a ray before ").Append(Fragmentation.Bits.DevDeepFelt).Append("; from where their ground was last found ").Append((Fragmentation.Bits.DevDeepFarSum / deep).ToString("F1"))
                   .Append(" m on average, the most ").Append(Fragmentation.Bits.DevDeepFarMost.ToString("F1")).Append(" m; slid since their last ray ").Append((Fragmentation.Bits.DevDeepSlidSum / deep).ToString("F1"))
                   .Append(" m on average, the most ").Append(Fragmentation.Bits.DevDeepSlidMost.ToString("F1")).Append(" m; of kinds");
                for (int k = 0; k < Fragmentation.Bits.DevDeepKinds.Length; k++)
                    if (Fragmentation.Bits.DevDeepKinds[k] > 0) say.Append(' ').Append((Fragmentation.Bits.Kind)k).Append(' ').Append(Fragmentation.Bits.DevDeepKinds[k]);
                say.Append("; on");
                bool firstOn = true;
                foreach (KeyValuePair<string, int> on in Fragmentation.Bits.DevDeepOn) { say.Append(firstOn ? " " : ", ").Append(on.Key).Append(' ').Append(on.Value); firstOn = false; }
                foreach (string one in Fragmentation.Bits.DevDeepFirstFew) say.Append("\n  ").Append(one);
            }
            // (and the parts' paint, read for the shreds of skin: see Paints, Bits.Skin)
            say.Append("\n").Append(Paints.Say()).Append("; ").Append(Fragmentation.Bits.SaySkins());
            return say.ToString();
        }

        /// <summary>
        /// The crash's sounds as they were let be heard (see Sounds.Let and Sounds.Play): of each kind, crunches with thuds, clangs and
        /// tears, how many were heard, how many held back by their window, how many heard in a window for being louder than its loudest,
        /// and the most heard in any one window (no more than inwindow); blows too faint to be heard; how many times a quieter sound
        /// gave way to a louder one with all ten sources playing, and how many sounds were not played because every one playing was
        /// louder; and the last blow's energy, the mass it stopped and how loud it was. "reset": cleared, before a test.
        /// </summary>
        public static string Heard(string words)
        {
            if ((words ?? "").Trim().ToLowerInvariant() == "reset")
            {
                for (int k = 0; k < 3; k++) Sounds.DevHeard[k] = Sounds.DevHeld[k] = Sounds.DevLouder[k] = Sounds.DevMost[k] = 0;
                Sounds.DevFaint = Sounds.DevTaken = Sounds.DevDropped = 0;
                Sounds.DevEnergy = Sounds.DevMass = Sounds.DevLoud = 0f;
            }
            var say = new StringBuilder();
            string[] kinds = { "crunches", "clangs", "tears" };
            for (int k = 0; k < 3; k++)
                say.Append(kinds[k]).Append(": heard ").Append(Sounds.DevHeard[k]).Append(", held back ").Append(Sounds.DevHeld[k]).Append(", heard for being louder ")
                   .Append(Sounds.DevLouder[k]).Append(", most in one window ").Append(Sounds.DevMost[k]).Append("; ");
            say.Append("too faint ").Append(Sounds.DevFaint).Append("; with all sources playing, a quieter one given way ").Append(Sounds.DevTaken).Append(", not played ").Append(Sounds.DevDropped)
               .Append("; last blow ").Append(Sounds.DevEnergy.ToString("F1")).Append(" kJ, ").Append(Sounds.DevMass.ToString("F2")).Append(" t stopped, loudness ").Append(Sounds.DevLoud.ToString("F2"));
            return say.ToString();
        }

        /// <summary>
        /// What the last part struck took by the way it was struck (see Crashes.Capacity(h, way)): what struck it, how far off its own axis
        /// the blow came, how full it is, what it takes that way and end-on, kilojoules, and how far it is crushed; and how many blows on round
        /// parts came within 30 degrees of end-on and how many within 30 degrees of side-on since last cleared. "reset": cleared, before a test.
        /// </summary>
        public static string Facing(string words)
        {
            if ((words ?? "").Trim().ToLowerInvariant() == "reset")
            {
                Crashes.FacedLast = null;
                Crashes.FacedSide = Crashes.FacedEnd = 0;
            }
            Hits h = Crashes.FacedLast;
            string counts = "blows on round parts: " + Crashes.FacedEnd + " end-on, " + Crashes.FacedSide + " side-on";
            if (h == null || h.part == null) return "no part struck since cleared; " + counts;
            float c = Mathf.Clamp01(Mathf.Abs(Vector3.Dot(Crashes.FacedWay, h.part.transform.up)));
            float side = Crashes.SideOn(h, out float fill, out float lat);
            float whole = Crashes.Capacity(h), way = Crashes.Capacity(h, Crashes.FacedWay);
            return (h.part.partInfo != null ? h.part.partInfo.title : h.part.name) + " struck by " + Crashes.FacedBy + " " + (Mathf.Acos(c) * Mathf.Rad2Deg).ToString("F0") + " degrees off its axis"
                + (side < 1f ? ": round, side-on " + side.ToString("F3") + " of end-on, full " + fill.ToString("F2") + ", flattened by " + lat.ToString("F2") + " of the end-on force" : ": not round, the same every way")
                + "; takes " + way.ToString("F2") + " kJ that way, " + whole.ToString("F2") + " end-on; crushed " + h.crushed.ToString("F2") + ", hurt " + h.damage.ToString("F2") + " (" + h.spent.ToString("F1") + " kJ in all); " + counts;
        }

        /// <summary>
        /// How long the explosions mod takes to begin a patch of air (its work on the game's thread), and to put it away: "count=3 height=40"
        /// patches begun in turn so high over the craft being flown, each timed, and each put away again at once.
        /// </summary>
        public static string SiteCost(string words)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null) return "nothing is being flown";
            int count = (int)Num(words ?? "", "count", 3f);
            float height = Num(words ?? "", "height", 40f);
            var say = new StringBuilder();
            double ms = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            Vector3 up = (Vector3)FlightGlobals.getUpAxis(v.mainBody, v.CoMD);
            for (int k = 0; k < count; k++)
            {
                Vector3d at = v.CoMD + (Vector3d)(up * height) + (Vector3d)(Vector3.Cross(up, Vector3.forward).normalized * (60f * k));
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                VolumetricExplosions.Plan plan = VolumetricExplosions.Plan.Where(at);
                long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
                var site = new VolumetricExplosions.Site(plan);
                long t2 = System.Diagnostics.Stopwatch.GetTimestamp();
                site.Dispose();
                long t3 = System.Diagnostics.Stopwatch.GetTimestamp();
                say.Append("patch ").Append(k).Append(": the plan ").Append(((t1 - t0) * ms).ToString("F1")).Append(" ms, begun in ").Append(((t2 - t1) * ms).ToString("F1")).Append(" ms, put away in ").Append(((t3 - t2) * ms).ToString("F1")).Append(" ms\n");
            }
            return say.ToString();
        }

        /// <summary>
        /// Tear a part of the craft being flown without a crash, to look at it: "part=FL-T800 grind=0.5 crush=0.3 dent=0.15 blow=0.4 side=1 pieces=1".
        /// The part is the first whose title has those letters in it. From one side of it (across its long axis, "side=1" or the other way
        /// with -1; "end=1" along it from the top, -1 from the bottom): grind so many metres away, crush it so many metres in, dent it so
        /// deep; blow it open leaving that share of its skin. With "pieces=1" what comes off becomes pieces and bits (otherwise it is only gone).
        /// </summary>
        public static string Tear(string words)
        {
            try { return TearNow(words); }
            catch (Exception ex) { return "failed: " + ex; }
        }

        static string TearNow(string words)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null) return "nothing is being flown";
            string want = Word(words ?? "", "part");
            Part p = null;
            foreach (Part q in v.parts) if (q != null && q.partInfo != null && (want.Length == 0 || q.partInfo.title.IndexOf(want, StringComparison.OrdinalIgnoreCase) >= 0)) { p = q; break; }
            // (since 0.9.0: with a kerbal on EVA flown, the nearest such part of another craft loaded)
            if (p == null && want.Length > 0) p = NearestLike(want);
            if (p == null) return "no part like '" + want + "'";
            v = p.vessel;
            // (its hull's plan, where it has a hull: see Holes.ShotNow)
            Hull had = p.GetComponent<Hull>();
            HullPlan plan = had != null && had.plan != null ? had.plan : HullPlan.For(p);
            if (plan == null) return "nothing of " + p.partInfo.title + " can be read";
            if (!plan.ready) return "its skin is still being cut (" + (plan.failed ? "failed: " + plan.problem : "try again in a moment") + ")";
            Hull hull = Hull.Of(p);
            if (hull == null) return "no hull";
            Hits h = p.GetComponent<Hits>() ?? p.gameObject.AddComponent<Hits>();
            h.part = p; h.plan = plan; h.hull = hull;
            float end = Num(words, "end", 0f), side = Num(words, "side", 1f);
            Vector3 axis = p.transform.up, across = p.transform.right;
            Vector3 way = end != 0f ? axis * -Mathf.Sign(end) : across * -Mathf.Sign(side);       // (into the part, from the side it is torn from)
            Vector3 mid = p.transform.TransformPoint(plan.mid);
            float half = 0.5f * Vector3.Dot(plan.hi - plan.lo, new Vector3(Mathf.Abs(p.transform.InverseTransformDirection(way).x), Mathf.Abs(p.transform.InverseTransformDirection(way).y), Mathf.Abs(p.transform.InverseTransformDirection(way).z)));
            Vector3 face = mid - way * half;                                                       // the face it is torn from
            float grind = Num(words, "grind", 0f), crush = Num(words, "crush", 0f), dent = Num(words, "dent", 0f), blow = Num(words, "blow", -1f);
            hull.Show();
            if (dent > 0f) hull.DentAt(face, way, dent, Mathf.Max(0.3f, half));
            if (crush > 0f) hull.CrushAt(face, way, crush);
            if (grind > 0f) { for (int k = 0; k < 200 && hull.Grind(face, way, 1e6f, 1f) >= 0; k++) { if (GrindDepth(hull) >= grind) break; } }
            if (blow >= 0f) hull.BlowOff(face + way * 0.2f, blow, (Vector3)FlightGlobals.getUpAxis(v.mainBody, mid));
            int removed = hull.removed.Count;
            if (Num(words, "pieces", 0f) > 0.5f && Crashes.Instance != null) Crashes.Instance.TestSpawn(h, hull);
            else hull.removed.Clear();
            // (and how high its middle stands over the craft's lowest point, for pointing a camera at it: Photo Studio's floor is there)
            Vector3 upNow = FlightGlobals.getUpAxis(v.mainBody, mid);
            float lowest = float.MaxValue;
            // (by the parts' solid shapes: what is drawn under them, an engine's flame say, reaches far lower)
            foreach (Part q in v.parts)
                if (q != null)
                    foreach (Collider c in q.GetComponentsInChildren<Collider>())
                        if (c != null && c.enabled && !c.isTrigger && c.gameObject.activeInHierarchy)
                        {
                            Bounds b = c.bounds;
                            lowest = Mathf.Min(lowest, Vector3.Dot(b.center, upNow) - (Mathf.Abs(b.extents.x * upNow.x) + Mathf.Abs(b.extents.y * upNow.y) + Mathf.Abs(b.extents.z * upNow.z)));
                        }
            return p.partInfo.title + ": " + removed + " panels torn off, " + (hull.Left * 100f).ToString("F0") + "% of its skin left; its middle " + (Vector3.Dot(mid, upNow) - lowest).ToString("F2") + " m over the craft's lowest point";
        }

        /// <summary>
        /// (0.9.0) Rounds fired at a part of the craft being flown as BD Armory's would strike it (Holes.Shot, with no BD Armory): "part=FL-T400
        /// cal=20 speed=880 mass=0.1 heading=90 pitch=0 at=0.5 count=1 spread=0.2 he=0 fire=0 dart=0 found=0 seed=0". They come from heading
        /// (degrees from north) and pitch (degrees up), aimed at the part's middle across, so far up it along its own long axis (at: 0 its
        /// bottom, 1 its top); count of them, spread m about that place across their path. found=1: as BD Armory's own round gone through the
        /// skin (its speed then the speed past the skin). seed: the holes' chance shapes the same each time (0: as they come). Answers with
        /// each round's fate and the speed it left the part at.
        /// </summary>
        public static string Shoot(string words)
        {
            try { return ShootNow(words ?? ""); }
            catch (Exception ex) { return "failed: " + ex; }
        }

        static string ShootNow(string words)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null) return "nothing is being flown";
            string want = Word(words, "part");
            float cal = Num(words, "cal", 20f), speed = Num(words, "speed", 880f), mass = Num(words, "mass", 0f);
            float heading = Num(words, "heading", 90f), pitch = Num(words, "pitch", 0f), along = Num(words, "at", 0.5f), spread = Num(words, "spread", 0f);
            int count = Mathf.Clamp(Mathf.RoundToInt(Num(words, "count", 1f)), 1, 50);
            int seed = Mathf.RoundToInt(Num(words, "seed", 0f));
            if (seed != 0) UnityEngine.Random.InitState(seed);
            int kind = (Num(words, "he", 0f) > 0.5f ? 1 : 0) | (Num(words, "fire", 0f) > 0.5f ? 2 : 0) | (Num(words, "dart", 0f) > 0.5f ? 4 : 0)
                       | (Num(words, "found", 0f) > 0.5f ? 8 | 16 : 0);
            Part p = null;
            Vector3 aim, from, side, side2;
            if (Num(words, "camera", 0f) > 0.5f)
            {
                // (camera=1: the part the camera looks at, struck where the middle of the picture is, or so far right and up of it (dx, dy,
                // metres); the rounds coming from the camera's side, or back=1 from beyond the part, going towards the camera)
                Camera cam = FlightCamera.fetch != null ? FlightCamera.fetch.mainCamera : Camera.main;
                if (cam == null) return "no camera";
                Transform ct = cam.transform;
                Vector3 eye = ct.position + ct.right * Num(words, "dx", 0f) + ct.up * Num(words, "dy", 0f);
                if (!Physics.Raycast(eye, ct.forward, out RaycastHit seen, 2000f, 1, QueryTriggerInteraction.Ignore)) return "the camera looks at nothing";
                p = seen.collider.GetComponentInParent<Part>();
                if (p == null) return "the camera looks at " + seen.collider.name + ", not a part";
                if (want.Length > 0 && p.partInfo.title.IndexOf(want, StringComparison.OrdinalIgnoreCase) < 0 && p.partInfo.name.IndexOf(want, StringComparison.OrdinalIgnoreCase) < 0)
                    return "the camera looks at " + p.partInfo.title + ", not " + want;
                aim = seen.point;
                from = Num(words, "back", 0f) > 0.5f ? ct.forward : -ct.forward;
                side = ct.right; side2 = ct.up;
            }
            else
            {
                foreach (Part q in v.parts)
                    if (q != null && q.partInfo != null && (want.Length == 0 || q.partInfo.title.IndexOf(want, StringComparison.OrdinalIgnoreCase) >= 0
                                                             || q.partInfo.name.IndexOf(want, StringComparison.OrdinalIgnoreCase) >= 0)) { p = q; break; }
                if (p == null) return "no part like '" + want + "'";
                Vector3 upA = FlightGlobals.getUpAxis(v.mainBody, p.transform.position);
                Vector3 north = Vector3.ProjectOnPlane(v.mainBody.transform.up, upA).normalized, east = Vector3.Cross(upA, north);
                float hr = heading * Mathf.Deg2Rad, pr = pitch * Mathf.Deg2Rad;
                from = ((north * Mathf.Cos(hr) + east * Mathf.Sin(hr)) * Mathf.Cos(pr) + upA * Mathf.Sin(pr)).normalized;
                Bounds box = PartBox(p);
                aim = p.transform.TransformPoint(box.center + Vector3.up * ((along - 0.5f) * box.size.y));
                side = Vector3.Cross(from, upA).sqrMagnitude > 1e-4f ? Vector3.Cross(from, upA).normalized : Vector3.Cross(from, Vector3.right).normalized;
                side2 = Vector3.Cross(from, side).normalized;
            }
            var cols = new List<Collider>();
            foreach (Collider c in p.FindModelComponents<Collider>()) if (c != null && c.enabled && !c.isTrigger) cols.Add(c);
            if (cols.Count == 0) return p.partInfo.title + " has no solid shape";
            Rigidbody rb = p.Rigidbody;
            Vector3 partGoing = (rb != null ? rb.velocity : Vector3.zero) + (Vector3)Krakensbane.GetFrameVelocity();
            Vector3 upW = FlightGlobals.getUpAxis(v.mainBody, aim);
            var said = new System.Text.StringBuilder();
            int hit = 0;
            for (int k = 0; k < count; k++)
            {
                Vector3 off = count > 1 && spread > 0f ? (side * UnityEngine.Random.Range(-1f, 1f) + side2 * UnityEngine.Random.Range(-1f, 1f)) * spread : Vector3.zero;
                var ray = new Ray(aim + off + from * 60f, -from);
                float nearest = float.MaxValue;
                RaycastHit best = default(RaycastHit);
                foreach (Collider c in cols)
                    if (c.Raycast(ray, out RaycastHit h, 120f) && h.distance < nearest) { nearest = h.distance; best = h; }
                if (nearest == float.MaxValue) { said.Append(" | missed"); continue; }
                hit++;
                LastShot = p;
                float on = Holes.Shot(p, best.point, best.normal, partGoing - from * speed, cal, mass, kind);
                float height = Vector3.Dot(best.point - v.mainBody.position, upW) - (float)v.mainBody.Radius;
                said.Append(" | ").Append(Holes.Last).Append(" -> ").Append(on < -1f ? "left as it was, on at " + (-1f - on).ToString("F0") + " m/s"
                                                                              : on < 0f ? "left as it was" : on.ToString("F0") + " m/s")
                    .Append(" (struck ").Append(height.ToString("F2")).Append(" m over the sea's level)");
            }
            return hit + " of " + count + " struck" + said + " || " + Holes.Readout(p);
        }

        static Part LastShot;

        /// <summary>(0.9.0) Holes cut into the part's own skin (on, the default) or drawn as marks on it (off): words "on" or "off".</summary>
        public static string HoleCut(string words)
        {
            string w = (words ?? "").Trim().ToLowerInvariant();
            if (w == "on" || w == "off") Holes.CutIn = w == "on";
            return "holes " + (Holes.CutIn ? "cut into the skin" : "drawn as marks");
        }

        /// <summary>(0.9.0) The holes on a part (part= a name, else the one last shot) and what Holes did since the game began.</summary>
        public static string HoleSay(string words)
        {
            string want = Word(words ?? "", "part");
            Part p = LastShot;
            Vessel v = FlightGlobals.ActiveVessel;
            if (want.Length > 0 && v != null)
                foreach (Part q in v.parts)
                    if (q != null && q.partInfo != null && q.partInfo.title.IndexOf(want, StringComparison.OrdinalIgnoreCase) >= 0) { p = q; break; }
            return Holes.Readout(p);
        }

        static Bounds PartBox(Part p)
        {
            bool any = false;
            var box = new Bounds(Vector3.zero, Vector3.one);
            foreach (Collider c in p.FindModelComponents<Collider>())
            {
                if (c == null || !c.enabled || c.isTrigger) continue;
                Bounds w = c.bounds;
                Vector3 e = w.extents;
                for (int k = 0; k < 8; k++)
                {
                    Vector3 l = p.transform.InverseTransformPoint(w.center + new Vector3((k & 1) != 0 ? e.x : -e.x, (k & 2) != 0 ? e.y : -e.y, (k & 4) != 0 ? e.z : -e.z));
                    if (!any) { box = new Bounds(l, Vector3.zero); any = true; } else box.Encapsulate(l);
                }
            }
            return box;
        }

        static float GrindDepth(Hull hull) => hull.GroundDepth;

        /// <summary>
        /// (Since 0.3.0.) A tank of the craft being flown split open as in a crash, without one: "part=FL-T400 side=1 lit=0". It leaks from the
        /// side given (its middle's height), alight or not, and never goes up: what runs out stains the ground under it (and burns there if
        /// alight). With "say" only: the stains there are.
        /// </summary>
        /// <summary>
        /// (Since 0.3.0.) The marks on the ground through a save and a load without one: "keep" writes them as a save would (a
        /// development build is never part of the game's own save); "clear" takes them away; "again" reads what was kept and lays it
        /// again (once the ground is there); "say" counts them.
        /// </summary>
        public static string Marked(string words)
        {
            string w = (words ?? "").Trim();
            if (w == "keep") { kept = new ConfigNode("SCENARIO"); Marks.Save(kept); Kept.SaveHulls(kept); return "kept: " + (kept.GetNode("MARKS") != null ? kept.GetNode("MARKS").CountNodes + " marks, " : "no marks, ") + kept.GetNodes("HULL").Length + " torn parts, " + kept.ToString().Length + " characters"; }
            if (w == "clear") { Marks.Clear(); return "cleared"; }
            if (w == "mend")
            {
                // (every craft loaded, since 0.9.0: with a kerbal on EVA flown the torn craft is another)
                int mended = 0;
                foreach (Vessel v in FlightGlobals.VesselsLoaded)
                    if (v != null) foreach (Part p in v.parts) { Hull h = Hull.Of(p, false); if (h != null) { h.Mend(); mended++; } }
                return mended + " parts mended";
            }
            if (w == "again") { if (kept == null) return "nothing kept"; Marks.Load(kept); Kept.LoadHulls(kept); return "to be laid again"; }
            return Marks.Count + " marks; " + Kept.Said;
        }

        static ConfigNode kept;

        // ---- (since 0.9.0) mending on EVA (see Mending)

        /// <summary>
        /// So many EVA repair kits ("n=4") put in the inventory of the kerbal on EVA being flown, in stacks of up to four in its empty
        /// slots; "n=0" takes all it carries away (says what it then carries).
        /// </summary>
        public static string Kits(string words)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null || !v.isEVA || v.evaController == null) return "no kerbal on EVA is being flown";
            ModuleInventoryPart inv = v.evaController.ModuleInventoryPartReference;
            if (inv == null) return "it has no inventory";
            int n = (int)Num(words, "n", 4f);
            if (n <= 0) { int had = inv.TotalAmountOfPartStored("evaRepairKit"); if (had > 0) inv.RemoveNPartsFromInventory("evaRepairKit", had, false); }
            // (a kerbal's two slots come holding its parachute and its jetpack, as in the game: to carry kits, as a player would, it leaves
            // the parachute behind, then the jetpack)
            foreach (string aside in new[] { "evaChute", "evaJetpack" })
            {
                int free = 0;
                for (int slot = 0; slot < inv.InventorySlots; slot++) if (inv.IsSlotEmpty(slot)) free++;
                if (free * 4 >= n) break;
                for (int slot = 0; slot < inv.InventorySlots; slot++)
                {
                    StoredPart sp;
                    if (inv.storedParts.TryGetValue(slot, out sp) && sp != null && sp.partName == aside) { inv.ClearPartAtSlot(slot); break; }
                }
            }
            for (int slot = 0; slot < inv.InventorySlots && n > 0; slot++)
            {
                if (!inv.IsSlotEmpty(slot)) continue;
                int stack = Math.Min(4, n);
                if (!inv.StoreCargoPartAtSlot("evaRepairKit", slot)) return "could not put a kit in slot " + slot;
                if (stack > 1) inv.UpdateStackAmountAtSlot(slot, stack);
                n -= stack;
            }
            var slots = new StringBuilder();
            for (int slot = 0; slot < inv.InventorySlots; slot++)
            {
                StoredPart sp;
                slots.Append(slot == 0 ? "" : ", ").Append(inv.storedParts.TryGetValue(slot, out sp) && sp != null ? sp.partName + " x" + sp.quantity : "empty");
            }
            return v.vesselName + " carries " + Math.Max(0, inv.TotalAmountOfPartStored("evaRepairKit")) + " repair kits" + (n > 0 ? " (" + n + " more had no room)" : "") +
                "; its Repair skill " + v.VesselValues.RepairSkill.value.ToString("F0") + "; its " + inv.InventorySlots + " slots: " + slots;
        }

        /// <summary>Every hurt part of the craft near the kerbal flown (within 100 m): what mending it takes, what its button says, how far it is.</summary>
        public static string Mends(string words)
        {
            Vessel a = FlightGlobals.ActiveVessel;
            if (a == null) return "nothing is being flown";
            var say = new StringBuilder();
            foreach (Vessel v in FlightGlobals.VesselsLoaded)
            {
                if (v == null) continue;
                foreach (Part p in v.parts)
                {
                    Hull h = Hull.Of(p, false);
                    if (h == null || !h.Hurt) continue;
                    float far = Vector3.Distance(p.transform.position, a.transform.position);
                    if (far > 100f) continue;
                    Mending.Need n = Mending.Reckon(p, h, p.GetComponent<Hits>());
                    BaseEvent e = null;
                    if (p.Events != null) for (int i = 0; i < p.Events.Count; i++) if (p.Events.GetByIndex(i).name == Mending.EventName) e = p.Events.GetByIndex(i);
                    say.Append(p.partInfo.title).Append(": ").Append(n.can ? n.stars + " stars, " + n.kits + " kits" : "beyond mending").Append(" (").Append(n.what)
                       .Append("); skin ").Append((h.Left * 100f).ToString("F1")).Append("% there, bent ").Append(h.Bent.ToString("F2")).Append(", ").Append(h.Damage())
                       .Append("; mass ").Append(p.mass.ToString("F3")).Append(" t; button ").Append(e == null ? "none" : "'" + e.guiName + "' within " + e.unfocusedRange.ToString("F1") + " m")
                       .Append("; ").Append(far.ToString("F1")).Append(" m off\n");
                }
            }
            return say.Length > 0 ? say.ToString() : "nothing hurt within 100 m";
        }

        /// <summary>
        /// The mending button pressed for the kerbal flown, as its menu would ("part=FL-T800"): the nearest hurt part not of the kerbal's
        /// own whose title has those letters. "stars=1": the stars asked for as in a career, the kerbal taken to have so many.
        /// </summary>
        public static string Press(string words)
        {
            Part p = NearestHurt(Word(words ?? "", "part"));
            if (p == null) return "no hurt part like that near";
            return Mending.Press(p, (int)Num(words, "stars", -1f));
        }

        /// <summary>The menu of the nearest hurt part with those letters in its title opened ("part=FL-T800"), to see its button; "close" closes it.</summary>
        public static string Menu(string words)
        {
            if (UIPartActionController.Instance == null) return "no menus here";
            if ((words ?? "").Trim() == "close") { UIPartActionController.Instance.Deselect(true); return "closed"; }
            Part p = NearestHurt(Word(words ?? "", "part"));
            if (p == null) return "no hurt part like that near";
            UIPartActionController.Instance.SpawnPartActionWindow(p);
            return "opened " + p.partInfo.title + "'s menu";
        }

        /// <summary>
        /// A part as it stands ("part=FL-T200", the nearest with those letters in its title, of any craft loaded): its mass and the mass
        /// it was built with, its colliders and renderers on, whether it has a skin of this mod's and the mending button, and the first
        /// joint to its parent's stiffness. For seeing a part mended whole come back as it was.
        /// </summary>
        public static string PartNow(string words)
        {
            Vessel a = FlightGlobals.ActiveVessel;
            string want = Word(words ?? "", "part");
            Part best = null;
            float bestFar = float.MaxValue;
            foreach (Vessel v in FlightGlobals.VesselsLoaded)
                if (v != null)
                    foreach (Part q in v.parts)
                    {
                        if (q == null || q.partInfo == null || q.partInfo.title.IndexOf(want, StringComparison.OrdinalIgnoreCase) < 0) continue;
                        float far = a != null ? Vector3.Distance(q.transform.position, a.transform.position) : 0f;
                        if (far < bestFar) { bestFar = far; best = q; }
                    }
            if (best == null) return "no part like '" + want + "'";
            Part p = best;
            int cOn = 0, cAll = 0, rOn = 0, rAll = 0;
            foreach (Collider c in p.GetComponentsInChildren<Collider>(true)) { if (c == null || c.isTrigger) continue; cAll++; if (c.enabled && c.gameObject.activeInHierarchy) cOn++; }
            var offNames = new StringBuilder();
            foreach (Renderer r in p.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                rAll++;
                if (r.enabled && r.gameObject.activeInHierarchy) rOn++;
                else if (offNames.Length < 300) offNames.Append(offNames.Length > 0 ? ", " : "").Append(r.gameObject.name);
            }
            Hull h = Hull.Of(p, false);
            Hits hits = p.GetComponent<Hits>();
            bool button = false;
            if (p.Events != null) for (int i = 0; i < p.Events.Count; i++) if (p.Events.GetByIndex(i).name == Mending.EventName) button = true;
            string joint = "no joint";
            if (p.attachJoint != null && p.attachJoint.joints != null && p.attachJoint.joints.Count > 0 && p.attachJoint.joints[0] != null)
            {
                ConfigurableJoint j = p.attachJoint.joints[0];
                joint = "joint spring " + j.angularXDrive.positionSpring.ToString("G4") + " damper " + j.angularXDrive.positionDamper.ToString("G4") + " (PartJoint stiffness " + p.attachJoint.stiffness.ToString("G4") + ")";
            }
            return p.partInfo.title + ": mass " + p.mass.ToString("F4") + " t, built " + p.partInfo.partPrefab.mass.ToString("F4") + ", prefabMass " + p.prefabMass.ToString("F4") +
                "; colliders on " + cOn + "/" + cAll + ", renderers on " + rOn + "/" + rAll + (offNames.Length > 0 ? " (off: " + offNames + ")" : "") + "; skin " + (h == null ? "none" : (h.Hurt ? "hurt, " : "whole, ") + (h.Left * 100f).ToString("F1") + "% there") +
                "; button " + (button ? "on" : "off") + "; hits " + (hits == null ? "none" : "damage " + hits.damage.ToString("F2") + " crushed " + hits.crushed.ToString("F2") + " stiffness " + hits.stiffness.ToString("F2") + (hits.leaking ? " leaking" : "")) +
                "; " + joint + "; " + bestFar.ToString("F1") + " m off";
        }

        /// <summary>
        /// (Since 0.9.0) What holds a part to its parent softened as a crash softens it ("part=Crew Cabin damage=0.6": hurt so much, the
        /// nearest such part of any craft loaded), so that mending it can be seen to stiffen it again. Says the joint's spring before and
        /// after.
        /// </summary>
        public static string Soften(string words)
        {
            string want = Word(words ?? "", "part");
            Part p = want.Length > 0 ? NearestLike(want) : null;
            if (p == null) return "no part like '" + want + "'";
            if (p.attachJoint == null || p.attachJoint.joints == null || p.attachJoint.joints.Count == 0 || p.attachJoint.joints[0] == null) return p.partInfo.title + " has no joint to its parent";
            Hits h = p.GetComponent<Hits>() ?? p.gameObject.AddComponent<Hits>();
            ConfigurableJoint j = p.attachJoint.joints[0];
            float before = j.angularXDrive.positionSpring;
            h.damage = Mathf.Max(h.damage, Num(words, "damage", 0.6f));
            Crashes.Weaken(h);
            return p.partInfo.title + ": damage " + h.damage.ToString("F2") + ", stiffness " + h.stiffness.ToString("F2") + "; joint spring " + before.ToString("G4") +
                " -> " + j.angularXDrive.positionSpring.ToString("G4") + " damper " + j.angularXDrive.positionDamper.ToString("G4");
        }

        /// <summary>
        /// (Since 0.9.0) A part's glow ("part=Crew Cabin"): each of its renderers (on or off, its materials, their own glow and the
        /// glow its property block gives), each colour changer (its property, its colour now, its renderers), and its torn drawing's.
        /// </summary>
        public static string Glows(string words)
        {
            string want = Word(words ?? "", "part");
            Part p = want.Length > 0 ? NearestLike(want) : null;
            if (p == null) return "no part like '" + want + "'";
            int id = Shader.PropertyToID("_EmissiveColor");
            var said = new StringBuilder(p.partInfo.title + ":");
            var b = new MaterialPropertyBlock();
            foreach (Renderer r in p.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                r.GetPropertyBlock(b);
                said.Append(" [").Append(r.gameObject.name).Append(r.enabled && r.gameObject.activeInHierarchy ? " on" : " off").Append(" block ").Append(b.GetColor(id));
                foreach (Material m in r.sharedMaterials)
                    if (m != null) said.Append(" | ").Append(m.name).Append(" (").Append(m.shader != null ? m.shader.name : "?").Append(")").Append(m.HasProperty(id) ? " own " + m.GetColor(id) : " no glow");
                said.Append("]");
            }
            var colour = typeof(ModuleColorChanger).GetField("color", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var lit = typeof(ModuleColorChanger).GetField("renderers", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            foreach (ModuleColorChanger c in p.FindModulesImplementing<ModuleColorChanger>())
            {
                said.Append(" {changer ").Append(c.shaderProperty).Append(" colour ").Append(colour != null ? colour.GetValue(c) : "?").Append(" renderers");
                if (lit != null && lit.GetValue(c) is List<Renderer> rs) foreach (Renderer r in rs) said.Append(" ").Append(r != null ? r.gameObject.name : "null");
                said.Append("}");
            }
            Hull h = Hull.Of(p, false);
            said.Append(" drawing:").Append(h != null ? h.GlowSaid() : " none");
            return said.ToString();
        }

        /// <summary>The flight camera turned about a part ("part=FL-T200", the nearest with those letters of any craft loaded), or about the
        /// craft flown again (no part).</summary>
        public static string Watch(string words)
        {
            if (FlightCamera.fetch == null) return "no flight camera";
            string want = Word(words ?? "", "part");
            if (want.Length == 0) { FlightCamera.fetch.TargetActiveVessel(); return "watching the craft flown"; }
            Part p = NearestLike(want);
            if (p == null) return "no part like '" + want + "'";
            FlightCamera.fetch.SetTargetPart(p);
            return "watching " + p.partInfo.title;
        }

        static Part NearestLike(string want)
        {
            Vessel a = FlightGlobals.ActiveVessel;
            Part best = null;
            float bestFar = float.MaxValue;
            foreach (Vessel v in FlightGlobals.VesselsLoaded)
                if (v != null)
                    foreach (Part q in v.parts)
                    {
                        if (q == null || q.partInfo == null || q.partInfo.title.IndexOf(want, StringComparison.OrdinalIgnoreCase) < 0) continue;
                        float far = a != null ? Vector3.Distance(q.transform.position, a.transform.position) : 0f;
                        if (far < bestFar) { bestFar = far; best = q; }
                    }
            return best;
        }

        static Part NearestHurt(string want)
        {
            Vessel a = FlightGlobals.ActiveVessel;
            if (a == null) return null;
            Part best = null;
            float bestFar = float.MaxValue;
            foreach (Vessel v in FlightGlobals.VesselsLoaded)
            {
                if (v == null || v == a) continue;
                foreach (Part p in v.parts)
                {
                    if (p == null || p.partInfo == null || (want.Length > 0 && p.partInfo.title.IndexOf(want, StringComparison.OrdinalIgnoreCase) < 0)) continue;
                    Hull h = Hull.Of(p, false);
                    if (h == null || !h.Hurt) continue;
                    float far = Vector3.Distance(p.transform.position, a.transform.position);
                    if (far < bestFar) { bestFar = far; best = p; }
                }
            }
            return best;
        }

        public static string Leak(string words)
        {
            try
            {
                if ((words ?? "").Trim() == "say") return Marks.StainsSaid();
                Vessel v = FlightGlobals.ActiveVessel;
                if (v == null || Crashes.Instance == null) return "nothing is being flown";
                string want = Word(words ?? "", "part");
                Part p = null;
                // ("low=1": of the parts like it, the one lowest on the craft, nearest the ground; else the first)
                bool low = Num(words, "low", 0f) > 0.5f;
                Vector3 up = FlightGlobals.getUpAxis(v.mainBody, v.CoM);
                foreach (Part q in v.parts)
                    if (q != null && q.partInfo != null && (want.Length == 0 || q.partInfo.title.IndexOf(want, StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        if (!low) { p = q; break; }
                        if (p == null || Vector3.Dot(q.transform.position - p.transform.position, up) < 0f) p = q;
                    }
                if (p == null) return "no part like '" + want + "'";
                Hits h = p.GetComponent<Hits>() ?? p.gameObject.AddComponent<Hits>();
                h.part = p;
                float side = Num(words, "side", 1f);
                Hull had = p.GetComponent<Hull>();
                HullPlan plan = had != null && had.plan != null ? had.plan : HullPlan.For(p);
                float half = plan != null && plan.ready ? 0.5f * (plan.hi.x - plan.lo.x) : 0.6f;
                Vector3 hole = p.transform.position + p.transform.right * (side * half);
                // ("empty=Oxidizer": that resource (any whose name has those letters, '_' for a space) let out of it first, to see the same
                // tank go up with fuel alone; "up=0.5": alight, and going up after so many seconds, see Burst)
                string empty = Word(words ?? "", "empty");
                string emptied = "";
                if (empty.Length > 0 && p.Resources != null)
                    for (int i = 0; i < p.Resources.Count; i++)
                        if (p.Resources[i] != null && p.Resources[i].resourceName.IndexOf(empty, StringComparison.OrdinalIgnoreCase) >= 0) { p.Resources[i].amount = 0; emptied += " " + p.Resources[i].resourceName; }
                if (empty.Length > 0) emptied = emptied.Length > 0 ? " (let out:" + emptied + ")" : " (nothing in it like '" + empty + "')";
                return p.partInfo.title + emptied + ": " + Crashes.Instance.TestLeak(h, hole, Num(words, "lit", 0f) > 0.5f, Num(words, "up", -1f));
            }
            catch (Exception ex) { return "failed: " + ex.Message; }
        }

        static string Word(string words, string key)
        {
            foreach (string word in words.Split(new[] { ' ', ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = word.IndexOf('=');
                if (eq > 0 && word.Substring(0, eq).Equals(key, StringComparison.OrdinalIgnoreCase)) return word.Substring(eq + 1).Replace('_', ' ');
            }
            return "";
        }

        /// <summary>The skins of the parts of the craft being flown: whether each is cut into panels yet, into how many, and how long that took.</summary>
        public static string Hulls() => Hulls("");

        /// <summary>The same, with "all": of every craft near, what is left of each part, how deep it was ground and crushed, how far it slid on what.</summary>
        /// <summary>
        /// (0.9.0) "part words": the panels the flown craft's first part whose title holds those words is cut into, written to
        /// panels_(title)_(seams).txt in the game's folder for ksp/build/panels_view.py to draw: a line for the part (its title,
        /// whether its joins were cut along, what it was taken to be, its panels and its size), then a line a triangle: its three
        /// corners in the part's axes, its panel, its panel's bay and mesh.
        /// </summary>
        public static string Panels(string words)
        {
            Vessel flown = FlightGlobals.ActiveVessel;
            if (flown == null) return "nothing is being flown";
            string want = (words ?? "").Trim();
            Part p = null;
            foreach (Part q in flown.parts) if (q != null && q.partInfo != null && q.partInfo.title.IndexOf(want, StringComparison.OrdinalIgnoreCase) >= 0) { p = q; break; }
            if (p == null) return "no part like '" + want + "'";
            Hits hits = p.GetComponent<Hits>();
            HullPlan plan = hits != null && hits.plan != null ? hits.plan : HullPlan.For(p);
            if (plan == null) return p.partInfo.title + ": nothing to read";
            if (!plan.ready) return p.partInfo.title + ": " + (plan.failed ? "failed (" + plan.problem + ")" : "being cut");
            var cellOfTri = new int[plan.p.Length / 3];
            for (int c = 0; c < plan.cells.Length; c++) foreach (int k in plan.cells[c].tris) cellOfTri[k] = c;
            var sb = new StringBuilder();
            sb.Append(p.partInfo.title).Append('\t').Append(Crashes.Seams > 0.5f ? 1 : 0).Append('\t').Append(plan.seams.Length > 0 ? plan.seams : "-").Append('\t').Append(plan.cells.Length)
              .Append('\t').Append((plan.hi - plan.lo).ToString("F3")).Append('\n');
            for (int k = 0; k < cellOfTri.Length; k++)
            {
                for (int c = 0; c < 3; c++) { Vector3 v = plan.p[k * 3 + c]; sb.Append(v.x.ToString("F4", CultureInfo.InvariantCulture)).Append(' ').Append(v.y.ToString("F4", CultureInfo.InvariantCulture)).Append(' ').Append(v.z.ToString("F4", CultureInfo.InvariantCulture)).Append(' '); }
                HullPlan.Cell cell = plan.cells[cellOfTri[k]];
                sb.Append(cellOfTri[k]).Append(' ').Append(cell.bay).Append(' ').Append(cell.comp).Append('\n');
            }
            string safe = System.Text.RegularExpressions.Regex.Replace(p.partInfo.title, "[^A-Za-z0-9]+", "_").Trim('_');
            string path = System.IO.Path.Combine(KSPUtil.ApplicationRootPath, "panels_" + safe + "_" + (Crashes.Seams > 0.5f ? 1 : 0) + ".txt");
            System.IO.File.WriteAllText(path, sb.ToString());
            return p.partInfo.title + ": " + plan.cells.Length + " panels" + (plan.seams.Length > 0 ? " (" + plan.seams + ")" : "") + ", written to " + path;
        }

        /// <summary>
        /// (0.9.0) "mark": the pieces made from now on are the ones written next; "write name": those pieces (Fragmentation's, not its
        /// bits), each a line a triangle in the game's axes about their middle, with the piece's number, to pieces_(name).txt in the
        /// game's folder, for ksp/build/pieces_view.py: how a part came apart, its pieces still about where they broke off.
        /// </summary>
        public static string Pieces(string words)
        {
            string w = (words ?? "").Trim();
            if (w.Equals("mark", StringComparison.OrdinalIgnoreCase)) { piecesMark = Piece.LastId; return "pieces after number " + piecesMark + " to be written"; }
            string name = w.StartsWith("write", StringComparison.OrdinalIgnoreCase) ? w.Substring(5).Trim() : w;
            if (name.Length == 0) name = "pieces";
            var mine = new List<Piece>();
            foreach (Piece pc in Piece.All) if (pc != null && pc.id > piecesMark && pc.mesh != null && pc.filter != null) mine.Add(pc);
            if (mine.Count == 0) return "no pieces made since number " + piecesMark;
            Vector3 mid = Vector3.zero;
            foreach (Piece pc in mine) mid += pc.filter.transform.position;
            mid /= mine.Count;
            var sb = new StringBuilder();
            sb.Append(name).Append('\t').Append(mine.Count).Append('\t').Append(Crashes.Seams > 0.5f ? 1 : 0).Append('\n');
            int tris = 0;
            foreach (Piece pc in mine)
            {
                Vector3[] v = pc.mesh.vertices;
                Transform t = pc.filter.transform;
                for (int sub = 0; sub < pc.mesh.subMeshCount; sub++)
                {
                    int[] ix = pc.mesh.GetTriangles(sub);
                    for (int k = 0; k + 2 < ix.Length; k += 3)
                    {
                        for (int c = 0; c < 3; c++)
                        {
                            Vector3 q = t.TransformPoint(v[ix[k + c]]) - mid;
                            sb.Append(q.x.ToString("F4", CultureInfo.InvariantCulture)).Append(' ').Append(q.y.ToString("F4", CultureInfo.InvariantCulture)).Append(' ').Append(q.z.ToString("F4", CultureInfo.InvariantCulture)).Append(' ');
                        }
                        sb.Append(pc.id).Append(' ').Append(sub).Append('\n');
                        tris++;
                    }
                }
            }
            string safe = System.Text.RegularExpressions.Regex.Replace(name, "[^A-Za-z0-9]+", "_").Trim('_');
            string path = System.IO.Path.Combine(KSPUtil.ApplicationRootPath, "pieces_" + safe + ".txt");
            System.IO.File.WriteAllText(path, sb.ToString());
            return mine.Count + " pieces, " + tris + " triangles, written to " + path;
        }

        static int piecesMark;

        public static string Hulls(string words)
        {
            Vessel flown = FlightGlobals.ActiveVessel;
            if (flown == null) return "nothing is being flown";
            var say = new StringBuilder();
            var craft = new List<Vessel>();
            if ((words ?? "").Contains("all"))
            {
                foreach (Vessel o in FlightGlobals.VesselsLoaded)
                    if (o != null && o.vesselType != VesselType.SpaceObject && o.vesselType != VesselType.Flag && !o.isEVA && (o.CoMD - flown.CoMD).magnitude < 3000) craft.Add(o);
            }
            else craft.Add(flown);
            foreach (Vessel v in craft)
            {
                if (craft.Count > 1) say.Append("== ").Append(v.GetDisplayName()).Append(v == flown ? " (flown)" : "").Append(": ").Append(v.parts.Count).Append(" parts, ").Append(v.totalMass.ToString("F2")).Append(" t, ").Append(v.srf_velocity.magnitude.ToString("F1")).Append(" m/s\n");
                foreach (Part p in v.parts) HullLine(say, p);
            }
            say.Append("plans cut so far ").Append(HullPlan.Built).Append(", failed ").Append(HullPlan.Failed).Append("; skins redrawn ").Append(Hull.Rebuilds).Append(" times, ")
               .Append((Hull.RebuildTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency / Mathf.Max(1, Hull.Rebuilds)).ToString("F2")).Append(" ms each (corners ").Append((Hull.ShapeTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency / Mathf.Max(1, Hull.Rebuilds)).ToString("F2"))
               .Append(", lists ").Append((Hull.ListTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency / Mathf.Max(1, Hull.Rebuilds)).ToString("F2"))
               .Append(", handing over ").Append((Hull.UploadTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency / Mathf.Max(1, Hull.Rebuilds)).ToString("F2")).Append(")")
               .Append("; bits ").Append(Fragmentation.Bits.Count).Append(", marks ").Append(Marks.Count).Append(", pieces ").Append(Piece.Count);
            return say.ToString();
        }

        static void HullLine(StringBuilder say, Part p)
        {
            {
                if (p == null) return;
                Hits hits = p.GetComponent<Hits>();
                // (the plan cut when the part was armed; read afresh only if there is none: once its skin is drawn by this mod its own meshes are hidden)
                HullPlan plan = hits != null && hits.plan != null ? hits.plan : HullPlan.For(p);
                say.Append("  ").Append(p.partInfo != null ? p.partInfo.title : p.name).Append(": ");
                if (plan == null) say.Append("nothing to read");
                else if (plan.failed) say.Append("failed (").Append(plan.problem).Append(")");
                else if (!plan.ready) say.Append("being cut");
                else say.Append(plan.cells.Length).Append(" panels of ").Append(plan.p.Length / 3).Append(" triangles, ").Append(plan.area.ToString("F1")).Append(" m2, panels ").Append(plan.edge.ToString("F2")).Append(" m, cut in ").Append(plan.tookMs.ToString("F0")).Append(" ms").Append(plan.engine ? " (an engine: its meshes whole)" : "");
                Hull hull = p.GetComponent<Hull>();
                if (hull != null) say.Append("; torn: ").Append((hull.Left * 100f).ToString("F0")).Append("% left").Append(hull.shown ? ", drawn" : "").Append(hull.boxed ? ", boxed" : "").Append("; ").Append(hull.Damage());
                if (hits != null) say.Append("; hurt ").Append(hits.damage.ToString("F2")).Append(hits.armed ? ", armed" : "").Append(", slid on it ").Append(hits.slidOn.ToString("F0")).Append(" m, grinding ").Append(hits.groundWork.ToString("F1")).Append(" kJ");
                // (what its strength is reckoned by: its mass as built, which should not fall as its skin is torn away, though the game's mass of it does)
                if (hits != null && hits.part != null)
                    say.Append("; strength ").Append(Crashes.Capacity(hits).ToString("F2")).Append(" kJ beyond its tolerance, crushed ").Append(hits.crushed.ToString("F2")).Append(", skin ").Append(Crashes.SkinToughness(hits).ToString("F1"))
                       .Append(" kJ/m2, built ").Append((Crashes.FullMass(hits) * 1000f).ToString("F1")).Append(" kg, now ").Append((p.prefabMass * 1000f).ToString("F1")).Append(" kg");
                // (and side-on, as a share of end-on, by how full it is: 1 for a part that is not round, see Crashes.Capacity(h, way))
                if (hits != null && hits.part != null)
                {
                    float side = Crashes.SideOn(hits, out float fill, out float lat);
                    if (side < 1f) say.Append("; side-on ").Append(side.ToString("F3")).Append(" of end-on (full ").Append(fill.ToString("F2")).Append(", flattened by ").Append(lat.ToString("F2")).Append(" of the end-on force)");
                    else say.Append("; the same every way");
                }
                say.Append('\n');
            }
        }

        /// <summary>"start": time every frame from now on (see Clock); "read": what was timed, frame by frame, and the worst frames; "stop".</summary>
        public static string Clock(string words)
        {
            string w = (words ?? "").Trim().ToLowerInvariant();
            if (w == "start") { Fragmentation.Clock.Start(); return "timing every frame"; }
            if (w == "stop") { Fragmentation.Clock.Stop(); return "stopped"; }
            return Fragmentation.Clock.Read(w.Contains("all"));
        }

        /// <summary>
        /// What the ground is at a place ("lat lon", or under the craft being flown): the collider a ray straight down meets, its
        /// tag, layer and object, and the material drawn there; and what this mod takes it for.
        /// </summary>
        public static string Under(string words)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            CelestialBody body = v != null ? v.mainBody : FlightGlobals.currentMainBody;
            if (body == null) return "no body";
            double lat = Num(words ?? "", "lat", float.NaN), lon = Num(words ?? "", "lon", float.NaN);
            if (double.IsNaN(lat) || double.IsNaN(lon)) { if (v == null) return "say lat= lon="; lat = body.GetLatitude(v.CoMD); lon = body.GetLongitude(v.CoMD); }
            double ground = body.TerrainAltitude(lat, lon, true);
            Vector3d top = body.GetWorldSurfacePosition(lat, lon, ground + 300.0);
            Vector3 up = (Vector3)FlightGlobals.getUpAxis(body, top);
            var say = new StringBuilder();
            RaycastHit[] hits = Physics.RaycastAll((Vector3)top, -up, 600f, (1 << 15) | (1 << 0), QueryTriggerInteraction.Ignore);
            Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            say.Append("at ").Append(lat.ToString("F5")).Append(", ").Append(lon.ToString("F5")).Append(" (terrain ").Append(ground.ToString("F1")).Append(" m): ").Append(hits.Length).Append(" hits\n");
            foreach (RaycastHit hit in hits)
            {
                Collider c = hit.collider;
                if (c == null) continue;
                say.Append("  ").Append((300.0 - hit.distance).ToString("F2")).Append(" m above the terrain height: ").Append(c.GetType().Name).Append(" '").Append(c.name).Append("' tag ").Append(c.tag).Append(" layer ").Append(c.gameObject.layer);
                Transform t = c.transform;
                string path = t.name;
                for (int k = 0; k < 4 && t.parent != null; k++) { t = t.parent; path = t.name + "/" + path; }
                say.Append(" (").Append(path).Append(")");
                say.Append(" -> ").Append(Crashes.Paved(c) ? "paving" : "soil").Append(", surface '").Append(Ground.Surface(hit)).Append("' ").Append(Ground.Corners(hit)).Append("\n");
            }
            return say.ToString();
        }

        /// <summary>
        /// (Since 2026-11-23.) The colour of the ground under the craft being flown (or at "lat= lon="), as the marks and the dust take
        /// it: the terrain's vertex colour there, as it looks drawn (Ground.Seen), the earth under it and the dust's shade and warm, beside
        /// those set by hand; and what the terrain there is drawn with, for setting Ground.Seen.
        /// </summary>
        public static string Colours(string words)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            CelestialBody body = v != null ? v.mainBody : FlightGlobals.currentMainBody;
            if (body == null) return "no body";
            words = words ?? "";
            double lat = Num(words, "lat", float.NaN), lon = Num(words, "lon", float.NaN);
            if (double.IsNaN(lat) || double.IsNaN(lon)) { if (v == null) return "say lat= lon="; lat = body.GetLatitude(v.CoMD); lon = body.GetLongitude(v.CoMD); }
            double height = body.TerrainAltitude(lat, lon, true);
            Vector3d top = body.GetWorldSurfacePosition(lat, lon, height + 300.0);
            Vector3 up = (Vector3)FlightGlobals.getUpAxis(body, top);
            RaycastHit[] hits = Physics.RaycastAll((Vector3)top, -up, 600f, 1 << 15, QueryTriggerInteraction.Ignore);
            Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            Ground.Kind kind = Ground.KindAt(body, lat, lon);
            string biome = "";
            try { biome = ScienceUtil.GetExperimentBiome(body, lat, lon) ?? ""; } catch (Exception) { }
            var say = new StringBuilder();
            say.Append(body.bodyName).Append(" ").Append(lat.ToString("F4", CultureInfo.InvariantCulture)).Append(", ").Append(lon.ToString("F4", CultureInfo.InvariantCulture))
               .Append(" (").Append(biome).Append(", ").Append(kind).Append("): ").Append(hits.Length).Append(" hits").Append("\n");
            foreach (RaycastHit hit in hits)
            {
                Collider c = hit.collider;
                if (c == null) continue;
                say.Append("  ").Append(c.GetType().Name).Append(" '").Append(c.name).Append("'");
                PQ quad = c.GetComponent<PQ>();
                if (quad != null)
                {
                    MeshRenderer r = quad.meshRenderer;
                    Material m = r != null ? r.sharedMaterial : null;
                    say.Append(", a terrain quad (subdivision ").Append(quad.subdivision).Append("), drawn: ").Append(r != null && r.enabled && r.gameObject.activeInHierarchy ? "yes" : "no")
                       .Append(", with ").Append(m != null ? m.name + " (" + (m.shader != null ? m.shader.name : "no shader") + ")" : "nothing");
                }
                if (Ground.TerrainColour(hit, out Color vertex))
                {
                    Vector2 gs = Ground.SeenOn(body, Ground.DrawnWith(hit));
                    Color seen = Ground.Seen(vertex, gs);
                    Color earth = Ground.EarthUnder(seen, kind, Marks.TableSoil(body, kind));
                    Ground.Dust(earth, out float shade, out float warm);
                    Ground.Feel feel = Ground.FeelOf(kind);
                    say.Append("\n    vertex colour ").Append(Rgb(vertex)).Append(", seen at gain ").Append(F(gs.x)).Append(" saturation ").Append(F(gs.y)).Append(": ").Append(Rgb(seen)).Append(Ground.Green(seen) ? " (green)" : "")
                       .Append(", the earth under it ").Append(Rgb(earth)).Append(", dust shade ").Append(shade.ToString("F2", CultureInfo.InvariantCulture)).Append(" warm ").Append(warm.ToString("F2", CultureInfo.InvariantCulture))
                       .Append("\n    set by hand: the top ").Append(Rgb(Marks.TableGrass(body, kind))).Append(", the earth ").Append(Rgb(Marks.TableSoil(body, kind)))
                       .Append(", dust shade ").Append(feel.Shade.ToString("F2", CultureInfo.InvariantCulture)).Append(" warm ").Append(feel.Warm.ToString("F2", CultureInfo.InvariantCulture));
                }
                say.Append("\n");
            }
            PQS pqs = body.pqsController;
            Material surface = pqs != null ? pqs.surfaceMaterial : null;
            say.Append("the world's terrain material: ").Append(surface != null ? surface.name + " (" + (surface.shader != null ? surface.shader.name : "no shader") + ")" : "none");
            return say.ToString();
        }

        static string Rgb(Color c) => c.r.ToString("F3", CultureInfo.InvariantCulture) + " " + c.g.ToString("F3", CultureInfo.InvariantCulture) + " " + c.b.ToString("F3", CultureInfo.InvariantCulture);

        /// <summary>
        /// (Since 2026-11-23.) Patches of one colour each laid flat on the ground east of the craft being flown (Marks.Swatch), drawn as the
        /// earth is, for setting how the terrain's colours look drawn: "east=6 size=3 gain= step=0.15 sat=" lays, west to east, the top as
        /// set by hand, then the terrain's own colour under each patch as seen at gain less step, gain, and gain and step (saturation sat;
        /// gain and saturation the world's own unless said: Ground.SeenOn). The patch that cannot be told from the ground round it is
        /// right. "clear": every patch taken up (Calibrate measures it on the screen).
        /// </summary>
        public static string Swatch(string words)
        {
            words = words ?? "";
            if (words.Trim().ToLowerInvariant() == "clear") return Marks.ClearSwatches() + " patches taken up";
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null) return "nothing is being flown";
            CelestialBody body = v.mainBody;
            Vector3 up = (Vector3)FlightGlobals.getUpAxis(body, v.CoMD);
            Vector3 east = Vector3.Cross(up, (Vector3)body.transform.up).normalized, north = Vector3.Cross(east, up).normalized;
            Vector2 own = Ground.SeenOn(body, null);
            float size = Num(words, "size", 3f), gain = Num(words, "gain", own.x), step = Num(words, "step", 0.15f), sat = Num(words, "sat", own.y);
            Vector3 from = v.CoM + east * Num(words, "east", 6f) + north * Num(words, "north", 0f);
            var say = new StringBuilder();
            for (int k = 0; k < 4; k++)
            {
                Vector3 at = from + east * (k * size * 1.25f);
                // (on the ground there, however high the craft is)
                if (!Physics.Raycast(at + up * 100f, -up, out RaycastHit hit, 3000f, 1 << 15, QueryTriggerInteraction.Ignore)) { say.Append(k).Append(": no ground; "); continue; }
                at = hit.point;
                Color colour;
                string what;
                if (k == 0)
                {
                    Ground.Kind kind = Ground.KindAt(body, body.GetLatitude((Vector3d)at), body.GetLongitude((Vector3d)at));
                    colour = Marks.TableGrass(body, kind);
                    what = "set by hand (" + kind + ")";
                }
                else
                {
                    if (!Ground.TerrainColour(hit, out Color vertex)) { say.Append(k).Append(": not the terrain's (").Append(hit.collider != null ? hit.collider.name : "?").Append("); "); continue; }
                    float g = gain + (k - 2) * step;
                    colour = Ground.Seen(vertex, new Vector2(g, sat));
                    what = "gain " + F(g) + " of " + Rgb(vertex);
                }
                bool laid = Marks.Swatch(at, hit.normal, size, colour);
                say.Append(k).Append(": ").Append(what).Append(" = ").Append(Rgb(colour)).Append(laid ? "" : " (not laid)").Append("; ");
            }
            return say.ToString();
        }

        // ---- how the terrain's colours look drawn, measured on the screen (since 2026-11-23)

        sealed class Patch { public Vector3 at, east, north, normal; public float size, gain; public Color vertex, laid, shown, ground; public int shownN, groundN; }
        static readonly List<Patch> patches = new List<Patch>();
        static string measured = "nothing measured yet", laidWhere = "";
        static float laidSaturation = 1f;

        /// <summary>
        /// (Since 2026-11-23.) How the terrain's colours look drawn, measured on the screen, for Ground.SeenOn. "lay east=-7 size=2.5
        /// gains=0.3/0.4/0.5/0.65/0.85 sat=1" lays patches in a row from south to north (east=-7: 7 m west of the craft being flown,
        /// between it and a camera looking east at it), each in the terrain's own colour under it at one gain (Marks.Swatch: drawn as the
        /// earth of a scar is). "measure": the next frame drawn is read, each patch and the ground east and west of it. "said": what was
        /// read, and the gain that cannot be told from the ground, between the patch darker and the patch lighter than the ground beside
        /// each, with the saturation that matches the ground there. (The camera should look down on the row from not far off, and nothing
        /// else lie on it: the craft's shadow, a cloud's.)
        /// </summary>
        public static string Calibrate(string words)
        {
            words = (words ?? "").Trim();
            string first = words.Split(' ')[0].ToLowerInvariant();
            if (first == "said") return measured;
            if (first == "measure")
            {
                if (patches.Count == 0) return "lay the patches first";
                readScar = false;
                measured = "(being read)";
                new GameObject("Fragmentation screen reader").AddComponent<ScreenReader>();
                return "read at the end of this frame: ask with said";
            }
            if (first == "scar")
            {
                if (!Marks.ScarRows(scarRows)) return "no scar on soil to read";
                readScar = true;
                measured = "(being read)";
                new GameObject("Fragmentation screen reader").AddComponent<ScreenReader>();
                return "the newest scar read at the end of this frame (" + scarRows.Count + " places along it): ask with said";
            }
            if (first != "lay") return "lay ..., measure, scar or said";
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null) return "nothing is being flown";
            CelestialBody body = v.mainBody;
            Marks.ClearSwatches();
            patches.Clear();
            var gains = new List<float>();
            foreach (string g in Word(words, "gains").Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries))
                if (float.TryParse(g, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) && value > 0f) gains.Add(value);
            if (gains.Count == 0) gains.AddRange(new[] { 0.3f, 0.4f, 0.5f, 0.65f, 0.85f });
            // (or patches of colours given, "colours=0.3:0.25:0.2/0.25:0.2:0.15", to see how each is drawn beside the ground: numbered in
            // place of the gains)
            var colours = new List<Color>();
            foreach (string c in Word(words, "colours").Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] rgb = c.Split(':');
                if (rgb.Length == 3 && float.TryParse(rgb[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float cr) && float.TryParse(rgb[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float cg)
                    && float.TryParse(rgb[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float cb)) colours.Add(new Color(cr, cg, cb, 1f));
            }
            if (colours.Count > 0) { gains.Clear(); for (int k = 0; k < colours.Count; k++) gains.Add(k + 1); }
            Vector3 up = (Vector3)FlightGlobals.getUpAxis(body, v.CoMD);
            Vector3 east = Vector3.Cross(up, (Vector3)body.transform.up).normalized, north = Vector3.Cross(east, up).normalized;
            float size = Num(words, "size", 2.5f), spacing = size * 1.5f;
            laidSaturation = Num(words, "sat", 1f);
            Vector3 from = v.CoM + east * Num(words, "east", -7f) + north * Num(words, "north", 0f);
            var say = new StringBuilder();
            Material drawn = null;
            for (int k = 0; k < gains.Count; k++)
            {
                Vector3 at = from + north * ((k - (gains.Count - 1) * 0.5f) * spacing);
                if (!Physics.Raycast(at + up * 100f, -up, out RaycastHit hit, 3000f, 1 << 15, QueryTriggerInteraction.Ignore)) { say.Append(k).Append(": no ground; "); continue; }
                if (!Ground.TerrainColour(hit, out Color vertex)) { say.Append(k).Append(": not the terrain's (").Append(hit.collider != null ? hit.collider.name : "?").Append("); "); continue; }
                if (drawn == null) drawn = Ground.DrawnWith(hit);
                Color colour = colours.Count > 0 ? colours[k] : Ground.Seen(vertex, new Vector2(gains[k], laidSaturation));
                if (!Marks.Swatch(hit.point, hit.normal, size, colour, east)) { say.Append(k).Append(": not laid; "); continue; }
                Vector3 e = Vector3.ProjectOnPlane(east, hit.normal).normalized;
                patches.Add(new Patch { at = hit.point, normal = hit.normal, east = e, north = Vector3.Cross(e, hit.normal).normalized, size = size, gain = gains[k], vertex = vertex, laid = colour });
                say.Append(k).Append(": gain ").Append(F(gains[k])).Append(" of ").Append(Rgb(vertex)).Append("; ");
            }
            double lat = body.GetLatitude(v.CoMD), lon = body.GetLongitude(v.CoMD);
            string biome = "";
            try { biome = ScienceUtil.GetExperimentBiome(body, lat, lon) ?? ""; } catch (Exception) { }
            Vector2 own = Ground.SeenOn(body, drawn);
            laidWhere = body.bodyName + " " + lat.ToString("F3", CultureInfo.InvariantCulture) + ", " + lon.ToString("F3", CultureInfo.InvariantCulture) + " (" + biome + ", " + Ground.KindAt(body, lat, lon)
                + "), drawn with " + (drawn != null ? drawn.name + " (" + (drawn.shader != null ? drawn.shader.name : "no shader") + ")" : "?") + "; the world's own now: gain " + F(own.x) + " saturation " + F(own.y);
            return say.Append(laidWhere).ToString();
        }

        /// <summary>Reads the screen at the end of the frame it was made in, for Calibrate, and goes.</summary>
        sealed class ScreenReader : MonoBehaviour
        {
            System.Collections.IEnumerator Start()
            {
                yield return new WaitForEndOfFrame();
                Texture2D shot = null;
                try
                {
                    shot = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
                    shot.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0, false);
                    measured = readScar ? MeasuredScar(shot) : Measured(shot);
                }
                catch (Exception e) { measured = "the screen could not be read: " + e.Message; }
                finally
                {
                    if (shot != null) Destroy(shot);
                    Destroy(gameObject);
                }
            }
        }

        static string Measured(Texture2D shot)
        {
            Camera cam = FlightCamera.fetch != null ? FlightCamera.fetch.mainCamera : Camera.main;
            if (cam == null) return "no camera";
            int w = shot.width, h = shot.height;
            Color32[] px = shot.GetPixels32();
            var say = new StringBuilder();
            say.Append(laidWhere).Append("\nthe screen ").Append(w).Append(" x ").Append(h).Append(", read through ").Append(cam.name).Append(" (").Append(cam.pixelWidth).Append(" x ").Append(cam.pixelHeight).Append(")\n");
            var seen = new List<Patch>();
            foreach (Patch p in patches)
            {
                p.shown = Mean(cam, px, w, h, p, true, out p.shownN);
                p.ground = Mean(cam, px, w, h, p, false, out p.groundN);
                say.Append("  gain ").Append(F(p.gain)).Append(": the patch ").Append(Rgb255(p.shown)).Append(" (").Append(p.shownN).Append(" points, laid ").Append(Rgb(p.laid)).Append("), the ground beside it ").Append(Rgb255(p.ground))
                   .Append(" (").Append(p.groundN).Append("), lighter by ").Append(((Ground.Luminance(p.shown) - Ground.Luminance(p.ground)) * 255f).ToString("F1", CultureInfo.InvariantCulture)).Append("\n");
                if (p.shownN >= 8 && p.groundN >= 8) seen.Add(p);
            }
            seen.Sort((a, b) => a.gain.CompareTo(b.gain));
            if (seen.Count < 2) return say.Append("too few patches seen: the camera should look down on the row").ToString();
            // (how much lighter each patch looks than the ground beside it: the gain where that is nothing, between the two either side)
            var lighter = new float[seen.Count];
            for (int k = 0; k < seen.Count; k++) lighter[k] = Ground.Luminance(seen[k].shown) - Ground.Luminance(seen[k].ground);
            int at = -1;
            for (int k = 0; k + 1 < seen.Count; k++) if (lighter[k] <= 0f && lighter[k + 1] >= 0f && lighter[k + 1] > lighter[k]) { at = k; break; }
            string how;
            if (at >= 0) how = "between the patches at " + F(seen[at].gain) + " and " + F(seen[at + 1].gain);
            else
            {
                // (every patch lighter, or every one darker: on along the nearest two, to lay them again round it)
                at = lighter[0] > 0f ? 0 : seen.Count - 2;
                how = "beyond the patches (" + (lighter[0] > 0f ? "every one lighter" : "every one darker") + " than the ground): lay them again round it";
            }
            float d = lighter[at + 1] - lighter[at];
            if (Mathf.Abs(d) < 1e-5f) return say.Append("the patches all look alike: nothing found").ToString();
            float t = -lighter[at] / d, gain = Mathf.LerpUnclamped(seen[at].gain, seen[at + 1].gain, t);
            Color patch = Color.LerpUnclamped(seen[at].shown, seen[at + 1].shown, t), ground = Color.LerpUnclamped(seen[at].ground, seen[at + 1].ground, t);
            // (its saturation: how much of the patch's own colour apart from its grey the ground's is, and how far apart their hues are)
            Vector3 cp = Chroma(patch), cg = Chroma(ground);
            float saturation = cp.sqrMagnitude > 1e-7f ? Vector3.Dot(cg, cp) / cp.sqrMagnitude : float.NaN;
            float off = !float.IsNaN(saturation) && cg.sqrMagnitude > 1e-7f ? (cg - cp * saturation).magnitude / cg.magnitude : 0f;
            say.Append("the gain that cannot be told from the ground: ").Append(gain.ToString("F3", CultureInfo.InvariantCulture)).Append(", ").Append(how)
               .Append("; the saturation that matches it there: ").Append(float.IsNaN(saturation) ? "(the patches grey)" : (saturation * laidSaturation).ToString("F2", CultureInfo.InvariantCulture))
               .Append(", the hue still apart by ").Append(Mathf.RoundToInt(off * 100f)).Append("% of the ground's colour");
            return say.ToString();
        }

        static bool readScar;
        static readonly List<Vector3[]> scarRows = new List<Vector3[]>();

        /// <summary>
        /// (Since 2026-11-23.) The newest scar as drawn on the screen: its floor (the middle half of the gouge), its lips' crests, and the
        /// ground either side beyond the earth thrown on it (three half-widths out), each the mean of the pixels about those places; and
        /// how light the floor and the lips are beside the ground.
        /// </summary>
        static string MeasuredScar(Texture2D shot)
        {
            Camera cam = FlightCamera.fetch != null ? FlightCamera.fetch.mainCamera : Camera.main;
            if (cam == null) return "no camera";
            int w = shot.width, h = shot.height;
            Color32[] px = shot.GetPixels32();
            float sx = w / (float)Mathf.Max(1, cam.pixelWidth), sy = h / (float)Mathf.Max(1, cam.pixelHeight);
            var floor = new float[4];
            var lips = new float[4];
            var ground = new float[4];
            foreach (Vector3[] row in scarRows)
            {
                // (Marks.across: columns 4 to 8 the floor, 2 and 10 the lips' crests, 0 and 12 the scattered earth's outer edge)
                Vector3 mid = row[6];
                for (int k = 5; k <= 7; k++) AddSeen(cam, px, w, h, sx, sy, row[k], floor);
                AddSeen(cam, px, w, h, sx, sy, row[2], lips); AddSeen(cam, px, w, h, sx, sy, row[3], lips);
                AddSeen(cam, px, w, h, sx, sy, row[9], lips); AddSeen(cam, px, w, h, sx, sy, row[10], lips);
                AddSeen(cam, px, w, h, sx, sy, mid + (row[0] - mid) * 1.5f, ground);
                AddSeen(cam, px, w, h, sx, sy, mid + (row[12] - mid) * 1.5f, ground);
            }
            if (floor[3] < 9f || ground[3] < 9f) return "the scar is not on the screen (" + floor[3] + " pixels of its floor seen, " + ground[3] + " of the ground)";
            Color f = MeanSeen(floor), l = MeanSeen(lips), g = MeanSeen(ground);
            float gl = Mathf.Max(1e-4f, Ground.Luminance(g));
            return "the scar's floor " + Rgb255(f) + " (" + floor[3] + " pixels), its lips " + Rgb255(l) + " (" + lips[3] + "), the ground beside it " + Rgb255(g) + " (" + ground[3] + "): the floor "
                + Mathf.RoundToInt(100f * Ground.Luminance(f) / gl) + "% as light as the ground, the lips " + Mathf.RoundToInt(100f * Ground.Luminance(l) / gl) + "%";
        }

        /// <summary>The pixels about a place in the world, where it is on the screen, added to a sum (red, green, blue, how many).</summary>
        static void AddSeen(Camera cam, Color32[] px, int w, int h, float sx, float sy, Vector3 at, float[] sum)
        {
            Vector3 s = cam.WorldToScreenPoint(at);
            if (s.z <= 0f) return;
            int x = Mathf.RoundToInt(s.x * sx), y = Mathf.RoundToInt(s.y * sy);
            if (x < 1 || y < 1 || x >= w - 1 || y >= h - 1) return;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    Color32 c = px[(y + dy) * w + x + dx];
                    // (the bars over and under a wider picture are black)
                    if (c.r + c.g + c.b == 0) continue;
                    sum[0] += c.r; sum[1] += c.g; sum[2] += c.b; sum[3]++;
                }
        }

        static Color MeanSeen(float[] sum) => sum[3] <= 0f ? Color.black : new Color(sum[0] / sum[3] / 255f, sum[1] / sum[3] / 255f, sum[2] / sum[3] / 255f, 1f);

        /// <summary>(Since 2026-11-23.) Every picture of earth painted again as it would be now, after Set: see Marks.Repaint.</summary>
        public static string Repaint(string words) => Marks.Repaint() + " pictures of earth painted again";

        static Vector3 Chroma(Color c)
        {
            float l = Ground.Luminance(c);
            return new Vector3(c.r - l, c.g - l, c.b - l);
        }

        static string Rgb255(Color c) => Mathf.RoundToInt(c.r * 255f) + " " + Mathf.RoundToInt(c.g * 255f) + " " + Mathf.RoundToInt(c.b * 255f);

        /// <summary>The mean colour on the screen of a patch (inside), or of the ground east and west of it, and at how many points it was seen.</summary>
        static Color Mean(Camera cam, Color32[] px, int w, int h, Patch p, bool inside, out int points)
        {
            points = 0;
            int pixels = 0;
            float r = 0f, g = 0f, b = 0f;
            float sx = w / (float)Mathf.Max(1, cam.pixelWidth), sy = h / (float)Mathf.Max(1, cam.pixelHeight);
            for (int i = 0; i < (inside ? 7 : 8); i++)
                for (int j = 0; j < 7; j++)
                {
                    Vector3 at = p.at + p.north * ((-0.3f + 0.1f * j) * p.size);
                    // (inside: across its middle; outside: from 0.8 to 1.1 of its width east and west of its middle, clear of its corners)
                    at += inside ? p.east * ((-0.3f + 0.1f * i) * p.size) : p.east * ((i < 4 ? -1f : 1f) * (0.8f + 0.1f * (i % 4)) * p.size);
                    Vector3 s = cam.WorldToScreenPoint(at + p.normal * 0.03f);
                    if (s.z <= 0f) continue;
                    int x = Mathf.RoundToInt(s.x * sx), y = Mathf.RoundToInt(s.y * sy);
                    if (x < 1 || y < 1 || x >= w - 1 || y >= h - 1) continue;
                    int before = pixels;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            Color32 c = px[(y + dy) * w + x + dx];
                            // (the bars over and under a wider picture are black)
                            if (c.r + c.g + c.b == 0) continue;
                            r += c.r; g += c.g; b += c.b; pixels++;
                        }
                    if (pixels > before) points++;
                }
            return pixels == 0 ? Color.black : new Color(r / pixels / 255f, g / pixels / 255f, b / pixels / 255f, 1f);
        }

        /// <summary>What the space centre's ground masks say under the craft being flown (see Ground.Masks).</summary>
        public static string Masks()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null) return "nothing is being flown";
            return Ground.Masks(v.CoM, (Vector3)FlightGlobals.getUpAxis(v.mainBody, v.CoMD));
        }

        /// <summary>
        /// A scar laid on the ground by the craft being flown, without a crash, to look at: "length=40 width=2.4 deep=0.25 east=20 north=0 heading=90"
        /// (it begins so far east and north of the craft and runs along that heading; "paved=1": a scrape).
        /// </summary>
        public static string Scar(string words)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null) return "nothing is being flown";
            words = words ?? "";
            CelestialBody body = v.mainBody;
            Vector3 up = (Vector3)FlightGlobals.getUpAxis(body, v.CoMD);
            Vector3 east = Vector3.Cross(up, (Vector3)body.transform.up).normalized, north = Vector3.Cross(east, up).normalized;
            float heading = Num(words, "heading", 90f) * Mathf.Deg2Rad;
            Vector3 way = north * Mathf.Cos(heading) + east * Mathf.Sin(heading);
            Vector3 from = v.CoM + east * Num(words, "east", 20f) + north * Num(words, "north", 0f);
            // (on the ground there, however high the craft is)
            if (Physics.Raycast(from + up * 100f, -up, out RaycastHit hit, 3000f, 1 << 15, QueryTriggerInteraction.Ignore)) from = hit.point + up * 0.5f;
            Material[] mats = Marks.Materials();
            return Marks.Lay(from, way, up, Num(words, "length", 40f), Num(words, "width", 2.4f), Num(words, "deep", 0.25f), Num(words, "paved", 0f) > 0.5f)
                   + "; the earth is drawn with " + (mats[0] != null && mats[0].shader != null ? mats[0].shader.name : "nothing");
        }

        static GameObject lookMark;

        /// <summary>
        /// Point the camera at what a crash left, for pictures from close by: "wreck" (the heaviest craft near, but the one flown), "flown"
        /// (the craft flown, at its middle), "piece" (the heaviest loose piece), "back" (as the game had it). The screenshot then sets how far and from where.
        /// </summary>
        public static string Look(string words)
        {
            string w = (words ?? "").Trim().ToLowerInvariant();
            Vessel flown = FlightGlobals.ActiveVessel;
            if (w == "" || w == "back")
            {
                // (the mark goes only once the camera is off it: the flight camera hangs on what it watches, and a flight whose camera's
                // mark was destroyed under it is broken until the game is started again)
                if (flown == null) return "nothing is being flown: the camera stays where it is";
                FlightCamera.SetTarget(flown);
                markBody = null;
                if (lookMark != null) UnityEngine.Object.Destroy(lookMark);
                return "the camera on the craft flown";
            }
            Transform on = null;
            Vector3 at = Vector3.zero;
            string what = "";
            lookWay = Vector3.zero; lookUp = Vector3.zero; markBody = null; aimKnown = false;
            if (w.StartsWith("scar") || w.StartsWith("scrape"))
            {
                // ("scar 0.4": so far along the longest scar on soil; "scrape 0.4": along the longest scrape on paving. The mark is an
                // object of its own, kept where it is on the planet: nothing it could be fixed to outlasts a reload)
                string[] bits = w.Split(' ');
                float share = bits.Length > 1 && float.TryParse(bits[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float f) ? f : 0.5f;
                if (!Marks.Along(w.StartsWith("scrape"), share, out at, out lookWay, out lookUp, out what)) return "no " + bits[0] + " to look at";
                if (lookMark == null) lookMark = new GameObject("Fragmentation camera mark");
                lookMark.transform.SetParent(null, false);
                lookMark.transform.position = at;
                markBody = FlightGlobals.currentMainBody;
                if (markBody != null) { markLat = markBody.GetLatitude(at); markLon = markBody.GetLongitude(at); markAlt = markBody.GetAltitude(at); }
                // (and the place itself, kept apart from the mark: the mark is moved about until the camera's pivot is on the place, see Eye)
                aimLat = markLat; aimLon = markLon; aimAlt = markAlt; aimKnown = markBody != null;
                FlightCamera.SetTarget(lookMark.transform);
                return "the camera on " + what;
            }
            if (w.StartsWith("piece"))
            {
                // (the biggest of those at rest; "piece2", "piece3": the next biggest)
                int rank = w.Length > 5 && char.IsDigit(w[5]) ? w[5] - '0' : 1;
                var order = new List<Piece>();
                foreach (Piece pc in Piece.All) if (pc != null && pc.rb != null && pc.gameObject.activeInHierarchy) order.Add(pc);
                order.Sort((x, y) => (y.resting ? 1 : 0).CompareTo(x.resting ? 1 : 0) != 0 ? (y.resting ? 1 : 0).CompareTo(x.resting ? 1 : 0) : y.area.CompareTo(x.area));
                if (order.Count == 0) return "no pieces";
                Piece best = order[Mathf.Clamp(rank - 1, 0, order.Count - 1)];
                on = best.transform; at = best.rb.worldCenterOfMass; what = "a piece of " + best.area.ToString("F2") + " m2, " + (best.rb.mass * 1000f).ToString("F0") + " kg" + (best.resting ? ", at rest" : "");
            }
            else
            {
                Vessel best = null;
                foreach (Vessel o in FlightGlobals.VesselsLoaded)
                {
                    if (o == null || o.vesselType == VesselType.SpaceObject || o.vesselType == VesselType.Flag || o.isEVA || o.rootPart == null) continue;
                    if (w.StartsWith("wreck") && o == flown && FlightGlobals.VesselsLoaded.Count > 1) continue;
                    if (w.StartsWith("flown") && o != flown) continue;
                    // ("engine": the heaviest craft near that has an engine among its parts and no tank)
                    if (w.StartsWith("engine") && !EngineOnly(o)) continue;
                    if (best == null || o.totalMass > best.totalMass) best = o;
                }
                if (best == null) return "nothing there";
                on = best.rootPart.transform; at = best.CoM; what = best.GetDisplayName() + " (" + best.parts.Count + " parts, " + best.totalMass.ToString("F1") + " t)";
            }
            if (lookMark == null) lookMark = new GameObject("Fragmentation camera mark");
            lookMark.transform.SetParent(on, false);
            lookMark.transform.position = at;
            FlightCamera.SetTarget(lookMark.transform);
            return "the camera on " + what;
        }

        static Vector3 lookWay, lookUp;
        static CelestialBody markBody;
        static double markLat, markLon, markAlt;
        static double aimLat, aimLon, aimAlt;
        static bool aimKnown;

        static bool EngineOnly(Vessel v)
        {
            bool engine = false;
            foreach (Part p in v.parts)
            {
                if (p == null) continue;
                if (Crashes.Propellant(p) > 100.0) return false;
                foreach (PartModule m in p.Modules) if (m is ModuleEngines) engine = true;
            }
            return engine;
        }

        /// <summary>(every step) a mark on a scar stays where it is on the planet as the scene is shifted about.</summary>
        static void KeepMark()
        {
            if (lookMark == null || markBody == null || lookMark.transform.parent != null) return;
            lookMark.transform.position = markBody.GetWorldSurfacePosition(markLat, markLon, markAlt);
        }

        /// <summary>
        /// Put the camera at a place given from what it was last pointed at (see Look): "along=-4 across=1 up=1.6" is so many metres along the
        /// way a scar runs there (or north, for anything else), across it (to the right, seen along it; or east), and up.
        /// </summary>
        public static string Eye(string words)
        {
            FlightCamera cam = FlightCamera.fetch;
            if (cam == null || lookMark == null) return "nothing is being looked at (see Look)";
            CelestialBody body = FlightGlobals.currentMainBody;
            if (body == null) return "no body";
            Vector3 mark = lookMark.transform.position;
            // (the place meant. With the craft flown in the air the camera's pivot settles some metres from what it is put on, 6.9 m
            // when this was written: the mark is moved, a part of the way at each asking, until the pivot is on the place; ask again
            // until the distance said is small)
            Vector3 aim = aimKnown && markBody != null ? (Vector3)markBody.GetWorldSurfacePosition(aimLat, aimLon, aimAlt) : mark;
            Vector3 off = cam.GetPivot().position - aim;
            if (aimKnown && markBody != null && off.magnitude > 0.2f && off.magnitude < 80f)
            {
                Vector3 moved = mark - off * 0.7f;
                markLat = markBody.GetLatitude(moved); markLon = markBody.GetLongitude(moved); markAlt = markBody.GetAltitude(moved);
                lookMark.transform.position = moved;
            }
            Vector3 up = lookUp.sqrMagnitude > 0.5f ? lookUp : (Vector3)FlightGlobals.getUpAxis(body, aim);
            Vector3 way = Vector3.ProjectOnPlane(lookWay.sqrMagnitude > 0.5f ? lookWay : (Vector3)body.transform.up, up).normalized;
            Vector3 right = Vector3.Cross(up, way).normalized;
            Vector3 eye = aim + way * Num(words ?? "", "along", 0f) + right * Num(words ?? "", "across", 0f) + up * Num(words ?? "", "up", 1.6f);
            cam.SetCamCoordsFromPosition(eye);
            return "the camera " + (eye - cam.GetPivot().position).magnitude.ToString("F1") + " m from what it looks at (its pivot is " + off.magnitude.ToString("F1") + " m from the mark)";
        }

        /// <summary>
        /// Cut a part of the craft being flown loose from it and fly that instead: "part=Swivel" (the first part whose title has those letters).
        /// For throwing one part by itself at the ground (an engine, say): Loose, then Throw.
        /// </summary>
        public static string Loose(string words)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null) return "nothing is being flown";
            string want = Word(words ?? "", "part");
            Part p = null;
            foreach (Part q in v.parts) if (q != null && q.partInfo != null && q.partInfo.title.IndexOf(want, StringComparison.OrdinalIgnoreCase) >= 0) { p = q; break; }
            if (p == null) return "no part like '" + want + "'";
            if (p.parent == null) return p.partInfo.title + " is the craft's first part: nothing to cut it from";
            try
            {
                p.decouple();
                if (p.vessel == null || p.vessel == v) return "it did not come away";
                FlightGlobals.ForceSetActiveVessel(p.vessel);
                // (and the rest of the craft taken away, with no explosion: it is the loose part that is being looked at)
                if (Num(words ?? "", "keep", 0f) < 0.5f) v.Die();
            }
            catch (Exception ex) { return "failed: " + ex.Message; }
            return p.partInfo.title + " is loose, a craft of " + p.vessel.parts.Count + " parts and " + p.vessel.totalMass.ToString("F2") + " t, and is the one flown";
        }

        /// <summary>
        /// (Since 0.5.0.) What a part of the craft being flown is drawn with: "part=Mk1_Command" (the first whose title has those letters; "all":
        /// every part with seats). Each mesh, whether its skin is torn by this mod (HullPlan.Drawn) and each material's shader and queue: what is
        /// not torn (glass) stays drawn as it is while the part is.
        /// </summary>
        public static string Looks(string words)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null) return "nothing is being flown";
            string want = Word(words ?? "", "part");
            bool all = (words ?? "").Contains("all");
            var say = new StringBuilder();
            foreach (Part p in v.parts)
            {
                if (p == null || p.partInfo == null) continue;
                if (all ? p.CrewCapacity <= 0 : (want.Length > 0 && p.partInfo.title.IndexOf(want, StringComparison.OrdinalIgnoreCase) < 0)) continue;
                List<MeshFilter> torn = HullPlan.Drawn(p);
                say.Append(p.partInfo.title).Append(" (").Append(p.partInfo.name).Append(", crew ").Append(p.protoModuleCrew.Count).Append('/').Append(p.CrewCapacity).Append(", tolerance ").Append(p.crashTolerance.ToString("F0")).Append("):\n");
                foreach (MeshRenderer r in p.FindModelComponents<MeshRenderer>())
                {
                    if (r == null) continue;
                    MeshFilter f = r.GetComponent<MeshFilter>();
                    say.Append("  ").Append(r.name).Append(r.enabled && r.gameObject.activeInHierarchy ? "" : " (off)").Append(f != null && torn.Contains(f) ? " torn" : " not torn").Append(": ");
                    foreach (Material m in r.sharedMaterials)
                        say.Append(m == null ? "none" : m.name + " [" + (m.shader != null ? m.shader.name : "?") + ", queue " + m.renderQueue + (HullPlan.Solid(m) ? "" : ", see-through") + "]").Append("; ");
                    say.Append('\n');
                }
                if (!all && want.Length > 0) break;
            }
            return say.Length > 0 ? say.ToString() : "no part like '" + want + "'";
        }

        /// <summary>Where everything is: each craft near, what it is, how far it lies from where the first of them touched after the last throw, and how fast it is going.</summary>
        public static string Where()
        {
            Vessel flown = FlightGlobals.ActiveVessel;
            var say = new StringBuilder();
            if (!touchKnown || touchBody == null) say.Append("(nothing has touched since the last throw: distances are from where the track began)\n");
            CelestialBody body = touchKnown ? touchBody : trackBody;
            if (body == null) return "no throw yet";
            double lat = touchKnown ? touchLat : trackLat, lon = touchKnown ? touchLon : trackLon;
            foreach (Vessel o in FlightGlobals.VesselsLoaded)
            {
                if (o == null || o.vesselType == VesselType.SpaceObject || o.vesselType == VesselType.Flag || o.isEVA || o.parts == null || o.parts.Count == 0) continue;
                double far = (o.CoMD - body.GetWorldSurfacePosition(lat, lon, o.altitude)).magnitude;
                if (far > 5000) continue;
                Part heaviest = null;
                foreach (Part p in o.parts) if (p != null && (heaviest == null || p.mass + p.GetResourceMass() > heaviest.mass + heaviest.GetResourceMass())) heaviest = p;
                say.Append(far.ToString("F0")).Append(" m: ").Append(o.GetDisplayName()).Append(o == flown ? " (flown)" : "").Append(", ").Append(heaviest != null && heaviest.partInfo != null ? heaviest.partInfo.title : "?")
                   .Append(o.parts.Count > 1 ? " and " + (o.parts.Count - 1) + " more" : "").Append(", ").Append(o.totalMass.ToString("F2")).Append(" t, ").Append(o.srf_velocity.magnitude.ToString("F1")).Append(" m/s, ")
                   .Append(o.radarAltitude.ToString("F1")).Append(" m up\n");
            }
            float farthest = 0f, nearest = float.MaxValue, speeds = 0f, fastest = 0f; int pieces = 0, moving = 0;
            // (their speeds over the ground: what their bodies have, with the game's floating frame added back, as it moves with the craft above some 750 m/s)
            Vector3 frame = (Vector3)Krakensbane.GetFrameVelocity();
            foreach (Piece pc in Piece.All)
            {
                if (pc == null) continue;
                pieces++;
                float d = (float)((Vector3d)pc.transform.position - body.GetWorldSurfacePosition(lat, lon, body.GetAltitude(pc.transform.position))).magnitude;
                farthest = Mathf.Max(farthest, d);
                nearest = Mathf.Min(nearest, d);
                if (pc.rb != null && !pc.resting)
                {
                    float speed = (pc.rb.velocity + frame).magnitude;
                    moving++; speeds += speed; fastest = Mathf.Max(fastest, speed);
                }
            }
            say.Append(pieces).Append(" pieces, the nearest ").Append(pieces > 0 ? nearest.ToString("F0") : "-").Append(" m, the farthest ").Append(farthest.ToString("F0")).Append(" m; ")
               .Append(moving).Append(" moving, at ").Append(moving > 0 ? (speeds / moving).ToString("F1") : "-").Append(" m/s on average, the fastest ").Append(fastest.ToString("F1")).Append(" m/s; ").Append(Fragmentation.Bits.Count).Append(" bits");
            say.Append('\n').Append(Field(body, lat, lon));
            return say.ToString();
        }

        /// <summary>
        /// The field the pieces at rest lie in, from where the first craft touched: how long it is along the way that craft was going as it
        /// touched and how wide across it (from the nearest to the farthest, and one standard deviation each way, which a stray piece moves
        /// less), how far down the track they lie on average, and on average by their mass (further down than the plain average when the
        /// heavy pieces carried furthest).
        /// </summary>
        static string Field(CelestialBody body, double lat, double lon)
        {
            if (!touchKnown || !touchWayKnown || body != touchBody) return "(no way known along the track: the field is not reckoned)";
            int n = 0;
            double sumA = 0, sumAA = 0, sumC = 0, sumCC = 0, sumM = 0, sumMA = 0, loA = double.MaxValue, hiA = double.MinValue, loC = double.MaxValue, hiC = double.MinValue;
            foreach (Piece pc in Piece.All)
            {
                if (pc == null || !pc.resting) continue;
                double alt = body.GetAltitude(pc.transform.position);
                Vector3d from = body.GetWorldSurfacePosition(lat, lon, alt);
                Vector3d up = (from - body.position).normalized;
                Vector3d way = body.GetWorldSurfacePosition(touchAheadLat, touchAheadLon, alt) - from;
                way = (way - up * Vector3d.Dot(way, up)).normalized;
                Vector3d across = Vector3d.Cross(up, way);
                Vector3d d = (Vector3d)pc.transform.position - from;
                double a = Vector3d.Dot(d, way), c = Vector3d.Dot(d, across);
                n++;
                sumA += a; sumAA += a * a; sumC += c; sumCC += c * c; sumM += pc.mass; sumMA += pc.mass * a;
                loA = Math.Min(loA, a); hiA = Math.Max(hiA, a); loC = Math.Min(loC, c); hiC = Math.Max(hiC, c);
            }
            if (n == 0) return "no pieces at rest: no field yet";
            double meanA = sumA / n, meanC = sumC / n;
            double sdA = Math.Sqrt(Math.Max(0, sumAA / n - meanA * meanA)), sdC = Math.Sqrt(Math.Max(0, sumCC / n - meanC * meanC));
            double length = hiA - loA, width = hiC - loC;
            return "field of the " + n + " pieces at rest: " + length.ToString("F0") + " m along the track by " + width.ToString("F0") + " m across (" + (length / Math.Max(0.1, width)).ToString("F2") +
                " to 1), one deviation " + sdA.ToString("F1") + " m along by " + sdC.ToString("F1") + " m across (" + (sdA / Math.Max(0.1, sdC)).ToString("F2") + " to 1); on average " + meanA.ToString("F0") +
                " m down the track, by their mass " + (sumM > 0 ? (sumMA / sumM).ToString("F0") : "-") + " m";
        }

        static CelestialBody touchBody;
        static double touchLat, touchLon;
        static bool touchKnown;
        // (and a point a hundred metres ahead of it along the ground, the way it was going as it touched: the way of the track, kept as a
        // place on the ground so that it holds however the game moves its frame)
        static double touchAheadLat, touchAheadLon;
        static bool touchWayKnown;

        /// <summary>(every step) where the first craft to touch anything after a throw touched it.</summary>
        static void FirstTouch()
        {
            if (touchKnown || Crashes.Instance == null) return;
            foreach (Wreck w in Crashes.Instance.Wrecks)
            {
                if (w == null || !w.inContact || w.vessel == null || w.vessel.mainBody == null) continue;
                touchBody = w.vessel.mainBody;
                touchLat = touchBody.GetLatitude(w.vessel.CoMD); touchLon = touchBody.GetLongitude(w.vessel.CoMD);
                touchKnown = true;
                // (the way it was going over the ground; if it was hardly going any way, the way from where the track began to here)
                Vector3d up = (w.vessel.CoMD - touchBody.position).normalized;
                Vector3d way = w.vessel.srf_velocity;
                way -= up * Vector3d.Dot(way, up);
                if (way.magnitude < 1 && trackBody == touchBody)
                {
                    way = w.vessel.CoMD - trackBody.GetWorldSurfacePosition(trackLat, trackLon, w.vessel.altitude);
                    way -= up * Vector3d.Dot(way, up);
                }
                touchWayKnown = way.magnitude > 0.5;
                if (touchWayKnown)
                {
                    Vector3d ahead = w.vessel.CoMD + way.normalized * 100.0;
                    touchAheadLat = touchBody.GetLatitude(ahead); touchAheadLon = touchBody.GetLongitude(ahead);
                }
                return;
            }
        }

        // ---- following the wreck: where the heaviest piece of the craft is, every tenth of a second
        static readonly StringBuilder track = new StringBuilder();
        static Vector3d trackFrom;
        static CelestialBody trackBody;
        static double trackLat, trackLon;
        static float trackAt, trackNext;
        static bool tracking;

        /// <summary>Start (or with "stop", end and read) a record of the heaviest craft near: seconds, metres from where it was when this began (along the ground), speed, height, how fast it turns, parts, pieces.</summary>
        public static string Track(string words)
        {
            if ((words ?? "").Trim() == "stop") { tracking = false; return track.ToString(); }
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null) return "nothing is being flown";
            track.Length = 0;
            trackBody = v.mainBody;
            trackLat = trackBody.GetLatitude(v.CoMD); trackLon = trackBody.GetLongitude(v.CoMD);
            trackAt = Time.fixedTime; trackNext = 0f;
            tracking = true;
            return "tracking";
        }

        internal static void Tracking()
        {
            if (!tracking || Time.fixedTime < trackNext) return;
            trackNext = Time.fixedTime + 0.1f;
            Vessel best = null;
            double mass = 0;
            foreach (Vessel o in FlightGlobals.VesselsLoaded)
            {
                if (o == null || o.packed || o.vesselType == VesselType.SpaceObject || o.vesselType == VesselType.Flag || o.isEVA) continue;
                if (o.totalMass > mass && (trackBody == null || (o.CoMD - trackBody.GetWorldSurfacePosition(trackLat, trackLon, o.altitude)).magnitude < 3000)) { mass = o.totalMass; best = o; }
            }
            if (best == null || trackBody == null) return;
            Vector3d start = trackBody.GetWorldSurfacePosition(trackLat, trackLon, best.altitude);
            double along = (best.CoMD - start).magnitude;
            track.Append((Time.fixedTime - trackAt).ToString("F1")).Append(' ').Append(along.ToString("F1")).Append(" m ").Append(best.srf_velocity.magnitude.ToString("F1")).Append(" m/s ")
                 .Append(best.radarAltitude.ToString("F1")).Append(" m up ").Append(best.angularVelocity.magnitude.ToString("F2")).Append(" rad/s ").Append(best.parts.Count).Append(" parts ").Append(Piece.Count).Append(" pieces ").Append(best.GetDisplayName()).Append('\n');
            if (track.Length > 60000) tracking = false;
        }
    }
}
#endif
