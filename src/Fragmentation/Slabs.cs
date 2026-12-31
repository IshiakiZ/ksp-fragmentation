using System;
using System.Reflection;
using UnityEngine;

namespace Fragmentation
{
    /// <summary>
    /// (0.10.3) The runway and the floor of the launch pad stay whole. The game keeps the runway as six long pieces, and a hard enough crash swaps the whole piece it lands on for a ready-made broken one, a
    /// field of slabs a hundred meters long wherever on it the craft came down. Until this mod breaks the ground itself, where a craft
    /// digs into it, they take any blow. The runway's lights, the pad's tower and tanks, and every building break as before.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public sealed class Slabs : MonoBehaviour
    {
        // (the blow a piece takes is counted against this many times what it stands in the game, 500: no craft comes near it)
        const float Never = 1e15f;
        static readonly float[] looks = { 0f, 1f, 4f, 12f };        // (seconds into the scene: the space center's pieces come with it, those of far launch sites a little after)
        int look;
        float began;

        void Start() { began = Time.realtimeSinceStartup; DestructibleBuilding.OnLoaded.Add(Loaded); }
        void OnDestroy() { DestructibleBuilding.OnLoaded.Remove(Loaded); }
        // (the game's events want a method of an object: with a static one 0.10.3 wrote an error to the log at the start of every flight)
        void Loaded(DestructibleBuilding b) { One(b); }
        void Update()
        {
            if (look >= looks.Length || Time.realtimeSinceStartup - began < looks[look]) return;
            look++;
            foreach (DestructibleBuilding b in FindObjectsOfType<DestructibleBuilding>()) One(b);
            if (look == 1) Blasts();
        }

        static void One(DestructibleBuilding b)
        {
            if (b != null && Ground(b) && b.impactMomentumThreshold < Never) b.impactMomentumThreshold = Never;
        }

        /// <summary>Whether a piece of the space center is ground that is driven or stood on: a length of the runway, or the launch pad's floor.</summary>
        internal static bool Ground(DestructibleBuilding b)
        {
            string id = b.id ?? "", name = b.name ?? "";
            bool Has(string s, string word) => s.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0;
            if (Has(id, "/Runway/")) return !Has(id, "light");
            return Has(id, "/LaunchPad/") && !Has(name, "tank") && !Has(name, "tower") && !Has(name, "flag") && !Has(name, "light") && !Has(name, "pipe");
        }

        /// <summary>Volumetric Explosions up to 0.15.2 breaks a length of runway by the blast's own crater, from a meter and a half up: told that none is wide enough.</summary>
        static void Blasts()
        {
            try
            {
                foreach (AssemblyLoader.LoadedAssembly a in AssemblyLoader.loadedAssemblies)
                    if (a.name == "VolumetricExplosions") a.assembly.GetType("SmokeLab.Tune")?.GetField("SlabCrater", BindingFlags.Public | BindingFlags.Static)?.SetValue(null, 1e9f);
            }
            catch (Exception e) { Frag.Log("Volumetric Explosions could not be told to leave the runway whole: " + e.Message); }
        }

#if DEV
        /// <summary>(Development.) The ground as the game has it again, for a crash beside one with this in.</summary>
        public static string Let()
        {
            foreach (DestructibleBuilding b in FindObjectsOfType<DestructibleBuilding>()) if (Ground(b)) b.impactMomentumThreshold = 500f;
            foreach (AssemblyLoader.LoadedAssembly a in AssemblyLoader.loadedAssemblies) if (a.name == "VolumetricExplosions") a.assembly.GetType("SmokeLab.Tune")?.GetField("SlabCrater", BindingFlags.Public | BindingFlags.Static)?.SetValue(null, 1.5f);
            return Said();
        }
        /// <summary>(Development.) The pieces of ground and how each stands.</summary>
        public static string Said()
        {
            string s = "";
            foreach (DestructibleBuilding b in FindObjectsOfType<DestructibleBuilding>()) if (Ground(b)) s += (s.Length > 0 ? ", " : "") + b.name + (b.IsDestroyed || !b.IsIntact ? " BROKEN" : " whole") + (b.impactMomentumThreshold >= Never ? "" : " (can break)");
            return s;
        }
#endif
    }
}
