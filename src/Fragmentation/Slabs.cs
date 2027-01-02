using System;
using System.Reflection;
using UnityEngine;

namespace Fragmentation
{
    /// <summary>
    /// (0.10.3) The runway and the floor of the launch pad stay whole, until this mod breaks the ground itself, where a craft digs into it. (0.11.1) So do the runways, launch pads and
    /// paving of Kerbal Konstructs, and whatever of them fell before is put back up: see Paving, which Volumetric Explosions has too.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.FlightAndKSC, false)]
    public sealed class Slabs : Paving
    {
        protected override bool Wanted()
        {
            // (switched off, the game is as it is without this mod)
            if (Frag.On != null && !Frag.On) return false;
            Blasts();
            return true;
        }
        protected override void Say(string text) => Frag.Log(text);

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
    }
}
