using System;
using UnityEngine;

namespace Fragmentation
{
    /// <summary>
    /// Everything that names the Volumetric Explosions mod. Kept apart, and in the bodies of methods only, so that this
    /// mod loads and works where that one is missing: nothing here is looked at until it is called. (Its explosions need
    /// no word from here: a part this mod destroys goes up through the game's own explosion, which that mod replaces.)
    /// </summary>
    static class Feed
    {
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static void Hook(Action asked) { VolumetricExplosions.Sources.Asked += asked; }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static void Unhook(Action asked) { VolumetricExplosions.Sources.Asked -= asked; }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static bool Ready() => VolumetricExplosions.Sources.Ready;

        // (what a source of smoke is, as the explosions mod's ExhaustKind has it: written here as numbers, so that nothing outside this class names that mod)
        public const int Jet = 1, Burning = 2, Dust = 3, Spray = 4;

        /// <summary>
        /// Something burning, leaking or raising dust at a place this frame (see the explosions mod's Exhaust for what each figure is), and what it is
        /// (the explosions mod's ExhaustKind: 1 a jet, as a burning leak is; 2 something burning with no jet, a wreck on fire; 3 dust; 4 a spray).
        /// </summary>
        public static bool Burn(int id, Vector3 rim, Vector3 along, Vector3d going, float nozzle, float flame, float running, float amount, float shade, float warm, float lasts, int tint, float fire, Transform rides, int kind)
        {
            var exhaust = new VolumetricExplosions.Exhaust
            {
                id = id, rim = (Vector3d)rim, along = (Vector3d)along, going = going, nozzle = nozzle, flame = flame, running = running,
                amount = amount, shade = shade, warm = warm, lasts = lasts, tint = tint, fire = fire, rides = rides, kind = kind,
            };
            return VolumetricExplosions.Sources.Burning(exhaust);
        }

        /// <summary>A piece of wreckage moving through the air, which the air goes round and is pushed aside by (the explosions mod's Movers, added to it with this mod: an older copy has none, and this throws).</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static void Moving(Vector3 at, Vector3d going, float radius) => VolumetricExplosions.Movers.Moving((Vector3d)at, going, radius);

        /// <summary>The smoke (or flame and smoke) a small thing leaves as it goes, laid into the patch of air it is in, if any (the explosions mod's Trails, added to it with this mod: an older copy has none, and this throws, true if last frame's was taken).</summary>
        public static bool Trail(int id, Vector3 at, Vector3d going, float size, float smoke, float fire, float shade, float warm, int tint, float lasts)
        {
            var trail = new VolumetricExplosions.Trail { id = id, at = (Vector3d)at, going = going, size = size, smoke = smoke, fire = fire, shade = shade, warm = warm, tint = tint, lasts = lasts };
            return VolumetricExplosions.Trails.Smoking(trail);
        }

        /// <summary>(0.10.0) Fuel pouring out of a torn tank in flight, not alight, this frame: kilograms a second, half the width of the stream where it leaves
        /// (metres), and how much of the air the craft holds up (square metres). The explosions mod's Trails.Leaking, its way in's Level 11: an older copy
        /// has none, and this throws.</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static bool Leaking(int id, Vector3 at, Vector3d going, float kilograms, float wide, float drag) => VolumetricExplosions.Trails.Leaking(id, (Vector3d)at, going, kilograms, wide, drag);

        /// <summary>What is in a part goes up, the part itself left standing (the explosions mod's Records.Burst: older throws). The game's explosion is set off by the caller.</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static void Burst(Part p, Vector3 at, float impact, bool collision) => VolumetricExplosions.Records.Burst(p, (Vector3d)at, impact, collision);

        /// <summary>A hard blow with nothing going up: the explosions mod's dust and sparks of a crash at that speed (its Records.Burst without contents).</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static void Thud(Part p, Vector3 at, float impact) => VolumetricExplosions.Records.Burst(p, (Vector3d)at, impact, false, false);

        /// <summary>(0.9.0) This mod answers the explosions mod's question for a part the game is about to destroy by anything but a
        /// crash (its Sources.Breaking, its way in's Level 9: an older copy has none, and this throws).</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static void HookBreaking(Func<Part, int, bool> breaks) { VolumetricExplosions.Sources.Breaking = breaks; }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static void UnhookBreaking(Func<Part, int, bool> breaks) { if (VolumetricExplosions.Sources.Breaking == breaks) VolumetricExplosions.Sources.Breaking = null; }

        /// <summary>(0.9.0) This mod told of each of BD Armory's rounds that strikes a part, by the explosions mod (its Sources.Holed,
        /// its way in's Level 10: an older copy has none, and this throws), answering with the speed the round leaves the part at.</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static void HookHoled(Func<Part, Vector3, Vector3, Vector3, float, float, int, float> holed) { VolumetricExplosions.Sources.Holed = holed; }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static void UnhookHoled(Func<Part, Vector3, Vector3, Vector3, float, float, int, float> holed) { if (VolumetricExplosions.Sources.Holed == holed) VolumetricExplosions.Sources.Holed = null; }

        /// <summary>The explosions mod's first patch of air of the scene begun and put away out of sight, so that the first explosion of a crash does not stop the game (its Trails.Warm).</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static void Warm(Vector3 at) => VolumetricExplosions.Trails.Warm((Vector3d)at);
    }
}
