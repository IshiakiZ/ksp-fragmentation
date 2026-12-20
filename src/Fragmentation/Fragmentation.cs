using System;
using Keystone;
using UnityEngine;

#if !DEV
[assembly: KSPAssembly("Fragmentation", 0, 2)]
[assembly: KSPAssemblyDependency("Keystone", 0, 11)]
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
        public const string Version = "0.9.0";

        public static Mod Page;
        public static Toggle On, Fires, Heard, Spills, FarWrecks, Cabins, Struck, Holes, Stops, Mends;
        public static Slider Slide, Tough, Most, Lasts;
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
            Page = Kit.Register("Fragmentation", Version, "Crashes as they are: a craft that hits the ground breaks up from the parts that hit, slides on and comes apart as it goes, and leaves real pieces of itself.");
            On = Page.Toggle("on", "Fragmentation", true, "Off: crashes as the game has them (a part that is hit too hard is gone at once).");
            Slide = Page.Slider("slide", "How far a wreck slides", 1f, 0.3f, 3f, "", 2, "1: as far as a real wreck of that speed would, by the friction and the ploughing of the ground. More: further.");
            Tough = Page.Slider("tough", "How tough parts are", 1f, 0.3f, 3f, "", 2, "How hard a blow or how long a scrape a part takes before it breaks up. More: craft hold together longer.");
            Most = Page.Slider("most", "Pieces at most", 150f, 20f, 400f, "", 0, "Pieces of wreckage lying about at once. The oldest go first when there are more.");
            Lasts = Page.Slider("lasts", "How long pieces stay", 120f, 15f, 600f, " s", 0, "Seconds before a piece of wreckage is taken away.");
            Fine(true);
            BitCount = Page.Slider("bits", "Small bits of wreckage", 1f, 0f, 3f, "x", 2, "How many small bits of metal, bolts and foil a part throws as it breaks up, against as installed: 0, none (the pieces of its skin are left).");
            EarthCount = Page.Slider("earth", "Earth thrown up", 1f, 0f, 3f, "x", 2, "How many clods and tufts of turf a blow and a slide throw up out of the ground: 0, none (the marks in the ground are left).");
            SparkCount = Page.Slider("sparks", "Sparks", 1f, 0f, 3f, "x", 2, "How many sparks steel dragged along paving throws (an engine's bell, a heavy part's fittings): 0, none.");
            Fine(false);
            Fires = Page.Toggle("fires", "Leaks, fires and dust", true, "Split tanks leak before they go up, pieces burn and the slide raises dust (in the air of the Volumetric Explosions mod, where it is installed).");
            Spills = Page.Toggle("stains", "Fuel on the ground", true, "(0.3.0) Fuel run out of a split tank lies on the ground under it as a dark stain, spreading as more comes (on paving wider, on soil soaking in), and burns there as a pool if it is alight.");
            FarWrecks = Page.Toggle("farwrecks", "Wrecks moving further off", true, "(0.4.0) The game stops a craft on the ground dead, on rails, once it is 350 m from the craft you fly: a wreck still sliding there, or its pieces still tumbling, froze. While a crash is going on its wrecks are kept moving as far off as a craft in the air is (2.25 km), and given back to the game's ranges when they are left as they lie (and while you fly faster than 250 m/s).");
            Cabins = Page.Toggle("cabins", "Cabins break up too", true, "(0.5.0) A cockpit or pod is as strong as a capsule of its weight (the game gives an aeroplane's cockpit three times a capsule's crash tolerance, so that a hard landing does not lose its crew). Crushed in, torn open or burst by its own propellant, it goes to pieces and its crew with it, as the game kills a crew. Off: as before, a cabin holds and its crew live for as long as any of it is left.");
            Struck = Page.Toggle("struck", "Parts destroyed by weapons and heat", true, "(0.9.0) A part a weapon destroys (BD Armory's shells and missiles), or heat, pressure or too many g, breaks into pieces as a crashed part does: its skin torn into its panels and flung as violently as it went (a weapon's hardest, heat's gently), its frames left. Off: the explosions mod's few torn patches, as before. Needs the Volumetric Explosions in this mod's download.");
            Holes = Page.Toggle("holes", "Bullet holes", true, "(0.9.0) A round that strikes a part (BD Armory's) holes it: a clean hole going in with the paint knocked off round it, and going out a rougher one, its petals bent the way the round went. Holes are drawn only near, where they can be seen.");
            Stops = Page.Toggle("holetanks", "Rounds through tanks", true, "(0.9.0) What a tank holds slows a round or stops it (BD Armory reckons only the skin): fuel stops a rifle round within a metre, and a cannon shell comes out of a small tank much slowed. The shock in the fuel tears the far side of the tank open, and a tear long enough bursts a tank under pressure. Off: rounds go through tanks as BD Armory has them, and only their holes are drawn.");
            Mends = Page.Toggle("mends", "Mending on EVA", true, "An engineer outside with EVA repair kits can mend a torn part, from its menu, which says what it takes: more kits (and, where the game counts experience, more stars) the worse it is, a share of it mended with fewer kits than it takes, and past 60% of its skin gone it is beyond mending. Off: torn parts stay torn.");
            Heard = Page.Toggle("sounds", "Sounds", true, "The crash heard: a wreck grinding along paving or ploughing through earth, the crunch of each blow, metal tearing as it comes away. Made by the mod as it goes, from where it happens.");
            Fine(true);
            Loudness = Page.Slider("loud", "How loud", 1f, 0f, 2f, "x", 2, "How loud the crash's sounds are, against the game's own volume for craft: past 1 the quiet ones gain most (none is louder than the game lets a sound be).");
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
