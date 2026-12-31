using System;
using Keystone;
using UnityEngine;

#if !DEV
[assembly: KSPAssembly("Fragmentation", 0, 2)]
[assembly: KSPAssemblyDependency("Keystone", 0, 14)]
#endif

namespace Fragmentation
{
    /// <summary>
    /// Fragmentation: whatever crashes breaks up into real pieces of itself.
    ///
    /// Asked for as: "whatever crashes breaks up into many real pieces, parts from other mods included; with the
    /// explosions mod installed the pieces and the smoke act on one another, and hot or burning pieces trail smoke;
    /// and a crash carries on along the ground for a couple of hundred feet, as an aeroplane's does, wreck, pieces
    /// and smoke with it"; and later: "I want the fragmentation to actually come from the ship, so depending what
    /// gets hit, what hits the ground first, if it clips a space station in space then fuel would leak for a second
    /// then explode, and the main thing is having that realisticness where if the rocket crashes at an angle it
    /// travels for a couple hundred feet like an airplane would and it sort of dissolve into fragments as it slides
    /// and explodes."
    ///
    /// The game destroys a part the moment anything touches it faster than its crash tolerance. While a craft is
    /// near enough to the ground (or to another craft) to hit it, this mod raises those tolerances and decides for
    /// itself, from where and how hard each part is really touched (see Crashes and Hits): a hard blow crushes the
    /// part that takes it and stops the craft going into the ground, but not along it; what touches the ground as
    /// the craft slides is ground away; parts tear off, tanks split and leak and then go up, and every part that is
    /// destroyed falls apart into pieces of its own skin that are solid and come to rest (see Shatter and Piece).
    /// With the Volumetric Explosions mod installed, leaks, burning pieces and the dust of the slide go into its air
    /// (see Feed), and each tank that goes up is its explosion.
    /// </summary>
    public static class Frag
    {
        public const string Version = "0.11.0";

        public static Mod Page;
        public static Toggle On, Fires, Heard, Spills, FarWrecks, Cabins, Struck, Holes, Stops, Mends, Stiff, Snaps;
        public static Slider Slide, Tough, Joints, Burning, Most, Lasts;
        // (the fine details, on the page in Keystone's Advanced view; each as installed does what the mod did before them)
        public static Slider BitCount, EarthCount, SparkCount, Loudness;

        /// <summary>A fine detail's figure: 1, as installed, before the page is made.</summary>
        public static float Times(Slider slider) => slider != null ? (float)slider : 1f;

        /// <summary>So many things, n times the figure: the part of one left over is one more by chance, so that a few still come
        /// out as many as asked on the whole.</summary>
        public static int Times(int n, float times)
        {
            if (times == 1f) return n;
            float many = n * times;
            return (int)many + (UnityEngine.Random.value < many - (int)many ? 1 : 0);
        }

        /// <summary>The settings added after Fine(true) are fine details: on the page only in Keystone's Advanced view, until Fine(false).
        /// (Keystone 0.11.0 has the two views; an older one has neither call, and shows the fine details with the rest.)</summary>
        static void Fine(bool fine) { try { if (fine) Advanced(Page); else Simple(Page); } catch (Exception) { } }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)] static void Advanced(Mod page) => page.Advanced();
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)] static void Simple(Mod page) => page.Simple();

        public static void Setup()
        {
            if (Page != null && Kit.Find("Fragmentation") == Page) return;
            Page = Kit.Register("Fragmentation", Version, "Craft break apart when they crash.");
            On = Page.Toggle("on", "Fragmentation", true);
            Slide = Page.Slider("slide", "Slide distance", 1f, 0.3f, 3f, "", 2);
            Tough = Page.Slider("tough", "Part strength", 1f, 0.2f, 5f, "x", 2);
            Joints = Page.Slider("joints", "Joint strength", 1f, 0.2f, 5f, "x", 2);
            Burning = Page.Slider("burning", "Fire chance", 1f, 0f, 3f, "x", 2);
            Most = Page.Slider("most", "Max pieces", 150f, 20f, 400f, "", 0);
            Lasts = Page.Slider("lasts", "Pieces last", 120f, 15f, 600f, " s", 0);
            Fine(true);
            BitCount = Page.Slider("bits", "Small debris", 1f, 0f, 3f, "x", 2);
            EarthCount = Page.Slider("earth", "Dirt", 1f, 0f, 3f, "x", 2);
            SparkCount = Page.Slider("sparks", "Sparks", 1f, 0f, 3f, "x", 2);
            Fine(false);
            Fires = Page.Toggle("fires", "Leaks, fires and dust", true);
            Spills = Page.Toggle("stains", "Fuel puddles", true);
            Stiff = Page.Toggle("stiff", "Stiff joints", true);
            Snaps = Page.Toggle("snaps", "Break under stress", true);
            FarWrecks = Page.Toggle("farwrecks", "Keep far wrecks moving", true);
            Cabins = Page.Toggle("cabins", "Cockpits can break", true);
            Mends = Page.Toggle("mends", "EVA repairs", true, "By an engineer with repair kits");
            Struck = Page.Toggle("struck", "Break from weapons and heat", true);
            Holes = Page.Toggle("holes", "Bullet holes", true);
            Stops = Page.Toggle("holetanks", "Fuel slows bullets", true);
            Heard = Page.Toggle("sounds", "Sounds", true);
            Fine(true);
            Loudness = Page.Slider("loud", "Volume", 1f, 0f, 2f, "x", 2);
            Fine(false);
        }

        public static void Log(string text) => Kit.Log("Fragmentation", text);
    }

    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class FragAtStart : MonoBehaviour
    {
        void Awake() { Frag.Setup(); Destroy(gameObject); }
    }
}
