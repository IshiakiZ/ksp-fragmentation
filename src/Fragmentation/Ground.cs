using System;
using System.Collections.Generic;
using UnityEngine;

namespace Fragmentation
{
    /// <summary>
    /// The ground a wreck slides on: what it is (paving or soil), and what the wreck does to it.
    /// </summary>
    public static class Ground
    {
        /// <summary>
        /// What is drawn where a ray met a collider: the name of the material of the triangle it met, where the collider is a mesh that
        /// is also drawn (the space centre's runway, aprons and lawns are such meshes), or of the material drawn by the collider's own
        /// object (empty where nothing could be read).
        /// </summary>
        public static string Surface(RaycastHit hit)
        {
            Collider c = hit.collider;
            if (c == null) return "";
            try
            {
                MeshCollider mc = c as MeshCollider;
                MeshFilter f = c.GetComponent<MeshFilter>();
                MeshRenderer r = c.GetComponent<MeshRenderer>();
                if (mc != null && f != null && r != null && mc.sharedMesh != null && mc.sharedMesh == f.sharedMesh && hit.triangleIndex >= 0 && mc.sharedMesh.isReadable)
                {
                    Mesh m = mc.sharedMesh;
                    int first = hit.triangleIndex * 3;
                    for (int s = 0; s < m.subMeshCount; s++)
                    {
                        int start = (int)m.GetIndexStart(s), length = (int)m.GetIndexCount(s);
                        if (first >= start && first < start + length)
                        {
                            Material[] mats = r.sharedMaterials;
                            Material mat = mats != null && mats.Length > 0 ? mats[Mathf.Min(s, mats.Length - 1)] : null;
                            return Describe(mat, "triangle's");
                        }
                    }
                }
                if (r != null) return Describe(r.sharedMaterial, "object's");
                return "no drawing of its own" + (mc != null && mc.sharedMesh != null ? " (mesh '" + mc.sharedMesh.name + "'" + (mc.sharedMesh.isReadable ? "" : ", unreadable") + ")" : "");
            }
            catch (Exception ex) { return "(" + ex.Message + ")"; }
        }

        // ---- what the ground is where it is not paving (since 0.3.0)
        //
        // Until 0.3.0 all ground that was not paving was soil: a wreck slid into Kerbin's ice caps, its deserts and the Mun's dust as it
        // did into the grass by the space centre, and threw up turf in all of them. What the ground is, is read from the world's own
        // map of its biomes where the wreck is, as the game's science does (which kinds each world's are: KindAt).

        /// <summary>What a wreck slides on, where it is not paving.</summary>
        public enum Kind { Soil, Sand, Snow, Ice, Rock, Regolith }

        /// <summary>
        /// How a kind of ground holds a wreck, against soil's (or, where it is Hard, against paving's). From what is measured of each
        /// (see the wiki's Research page): metal sliding on dry sand some 0.45 to 0.6 of its weight, much as on soil, but sand flows
        /// round what ploughs it and a wreck sinks deeper; aluminium on snow about 0.35 at 0 C (less as a fast wreck melts what it
        /// slides on: a quarter here), and a heavy wreck sinks a metre and more into it, packing it down rather than throwing it;
        /// aluminium on ice about a tenth (sea ice, measured), a smooth blade on melting ice a twenty-fifth; on bare rock more than on
        /// concrete, rough and catching; the Moon's dust is fine, packed, grains that interlock (a friction angle near fifty degrees),
        /// which a wreck ploughs harder than soil.
        /// </summary>
        public sealed class Feel
        {
            public Kind Kind;
            public bool Hard;                                                   // ploughed by nothing: slid on as paving is
            public float Friction = 1f, Plough = 1f, Deep = 1f, Scoop = 1f, Anchor = 1f, Bite = 1f;   // against soil's
            public float Grip = 1f, Gouge = 1f, Catch = 1f, Steel = 1f;        // a Hard one's, against paving's
            public bool Turf, Sparks, Clods = true;                             // what it throws: slabs of turf; sparks off steel; clods
            public float Shade = 0.3f, Warm = 0.85f, Dust = 1f;                 // the dust it throws up (Volumetric Explosions): how light, how brown, how much
        }

        public static readonly Feel Soft = new Feel { Kind = Kind.Soil, Turf = true };
        static readonly Feel[] feels =
        {
            Soft,
            new Feel { Kind = Kind.Sand, Friction = 0.95f, Plough = 1.35f, Deep = 1.5f, Scoop = 0.8f, Anchor = 0.6f, Bite = 0.9f, Clods = false, Shade = 0.55f, Warm = 0.7f, Dust = 1.4f },
            new Feel { Kind = Kind.Snow, Friction = 0.5f, Plough = 0.6f, Deep = 2.4f, Scoop = 0.7f, Anchor = 0.4f, Bite = 0.5f, Shade = 0.95f, Warm = 0f, Dust = 1.2f },
            new Feel { Kind = Kind.Ice, Hard = true, Grip = 0.3f, Gouge = 0.25f, Catch = 0.3f, Steel = 0.25f, Bite = 0.3f, Clods = false, Shade = 0.92f, Warm = 0f, Dust = 0.3f },
            new Feel { Kind = Kind.Rock, Hard = true, Grip = 1.3f, Gouge = 1.15f, Catch = 1.6f, Steel = 1.1f, Bite = 1f, Clods = false, Sparks = true, Shade = 0.4f, Warm = 0.3f, Dust = 0.4f },
            new Feel { Kind = Kind.Regolith, Friction = 1.1f, Plough = 1.2f, Deep = 1.2f, Bite = 1f, Clods = false, Shade = 0.35f, Warm = 0.1f, Dust = 1.3f },
        };
        public static Feel FeelOf(Kind k) => feels[(int)k];

        /// <summary>
        /// What the ground of a world is at a place, from its biome there: on Kerbin its ice caps and tundra snow, its deserts, badlands
        /// and shores sand, its mountains rock, the rest soil; the airless moons' dust (the Mun, Ike, Bop, Pol, Tylo, Dres); Minmus's
        /// flats ice and its slopes dust; Duna's sand and its poles ice; Laythe's dunes and shores sand; Vall and Eeloo ice; Moho and
        /// Gilly rock. A world not named (a planet pack's, Real Solar System's), by its air and its seas, since 2026-12-27: with no air
        /// dust, as the Moon (ice where its biome is called so); with air but no sea sand, as Mars; with both as Kerbin. Until then soil
        /// everywhere, turf thrown up on airless moons.
        /// </summary>
        public static Kind KindAt(CelestialBody b, double lat, double lon)
        {
            if (b == null) return Kind.Soil;
            string biome = "";
            try { biome = ScienceUtil.GetExperimentBiome(b, lat, lon) ?? ""; } catch (Exception) { }
            biome = biome.ToLowerInvariant();
            bool icy = biome.Contains("ice") || biome.Contains("snow") || biome.Contains("polar") || biome.Contains("pole") || biome.Contains("glacier");
            switch (b.bodyName)
            {
                case "Kerbin": return Living(biome, icy);
                case "Mun": case "Ike": case "Bop": case "Pol": case "Tylo": case "Dres": return Kind.Regolith;
                case "Minmus": return biome.Contains("flat") ? Kind.Ice : Kind.Regolith;
                case "Duna": return icy ? Kind.Ice : Kind.Sand;
                case "Laythe": return icy ? Kind.Snow : biome.Contains("dune") || biome.Contains("shore") || biome.Contains("beach") ? Kind.Sand : Kind.Soil;
                case "Vall": case "Eeloo": return Kind.Ice;
                case "Moho": case "Gilly": return Kind.Rock;
            }
            if (!b.atmosphere) return icy ? Kind.Ice : Kind.Regolith;
            if (!b.ocean) return icy ? Kind.Ice : biome.Contains("mountain") || biome.Contains("volcan") || biome.Contains("rock") ? Kind.Rock : Kind.Sand;
            return Living(biome, icy);
        }

        /// <summary>The ground of a world with air and seas, by the name of the place's biome: Kerbin's, and one like it.</summary>
        static Kind Living(string biome, bool icy)
        {
            if (icy || biome.Contains("tundra")) return Kind.Snow;
            if (biome.Contains("desert") || biome.Contains("badlands") || biome.Contains("dune") || biome.Contains("shore") || biome.Contains("beach") || biome.Contains("coast")) return Kind.Sand;
            if (biome.Contains("mountain")) return Kind.Rock;
            return Kind.Soil;
        }

        // ---- the colour of the ground (since 2026-11-23, not yet released)
        //
        // The owner passed on their brother's word: "The colors of the trails from parts dragged in soils from the fragmentation mod
        // don't always match the actual terrain color". Until then the earth of a scar, the clods it threw and the dust it raised were
        // each kind of ground's own colour on each world, set by hand (Marks.Soil, Feel.Shade and Feel.Warm): one brown wherever
        // Kerbin has soil, one tan for all its deserts, one grey for all the Mun. The world's terrain is drawn in the colours the game
        // gives each corner of its meshes (PQS's vertex colours: the world's own colour maps, its noise and its land classes), under
        // the terrain shader's detail textures. Those are read where the wreck is, and its earth, clods and dust coloured from them.

        static readonly List<Color> cornerColours = new List<Color>(1200);
        static readonly List<int> cornerIndices = new List<int>(7200);

        /// <summary>
        /// The colour the game gave the world's terrain where a ray met it: its mesh's vertex colours, blended over the triangle met.
        /// False where the ray met something else (the space centre's paving and lawns, a building, a part) or the colours could not
        /// be read.
        /// </summary>
        public static bool TerrainColour(RaycastHit hit, out Color colour)
        {
            colour = Color.grey;
            try
            {
                MeshCollider mc = hit.collider as MeshCollider;
                if (mc == null || hit.triangleIndex < 0 || mc.GetComponent<PQ>() == null) return false;
                Mesh m = mc.sharedMesh;
                if (m == null || !m.isReadable) return false;
                m.GetColors(cornerColours);
                int n = cornerColours.Count;
                if (n == 0) return false;
                m.GetTriangles(cornerIndices, 0);
                int t = hit.triangleIndex * 3;
                if (t + 2 >= cornerIndices.Count) return false;
                int a = cornerIndices[t], b = cornerIndices[t + 1], c = cornerIndices[t + 2];
                if (a >= n || b >= n || c >= n) return false;
                Vector3 w = hit.barycentricCoordinate;
                colour = cornerColours[a] * w.x + cornerColours[b] * w.y + cornerColours[c] * w.z;
                colour.a = 1f;
                // (a quad not yet coloured is black)
                return colour.r + colour.g + colour.b > 0.01f;
            }
            catch (Exception) { return false; }
        }

        /// <summary>
        /// The terrain's colour under a place as it looks drawn: a look straight down at the terrain's layer (TerrainColour), the colour
        /// read there as the world's terrain is drawn (SeenOn). False where it is not the terrain's (the space centre's ground, a building).
        /// </summary>
        public static bool SeenUnder(Vector3 at, Vector3 up, CelestialBody body, out Color seen)
        {
            seen = Color.grey;
            if (!Physics.Raycast(at + up * 3f, -up, out RaycastHit hit, 12f, 1 << 15, QueryTriggerInteraction.Ignore) || !TerrainColour(hit, out Color vertex)) return false;
            Material with = DrawnWith(hit);
            // ((0.10), since 2026-12-27) On a world whose drawing was not measured (a planet pack's, or any that Parallax paints), as
            // Volumetric Explosions saw it drawn when the craft came near: its GroundLook, which the versions before 0.14.4 have not.)
            if (!lookless && !Measured(body, with))
            {
                try { if (Looked(body, at, out seen)) return true; }
                catch (Exception) { lookless = true; }
            }
            seen = Seen(vertex, SeenOn(body, with));
            return true;
        }

        static bool lookless;
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static bool Looked(CelestialBody body, Vector3 at, out Color seen) => VolumetricExplosions.GroundLook.At(body, (Vector3d)at, out seen);

        /// <summary>Whether how the terrain's colours look drawn was measured on this world as it is drawn here (seenOn).</summary>
        static bool Measured(CelestialBody body, Material drawnWith)
        {
            bool parallax = drawnWith != null && drawnWith.shader != null && drawnWith.shader.name.IndexOf("Parallax", StringComparison.OrdinalIgnoreCase) >= 0;
            return body != null && seenOn.ContainsKey(parallax ? body.bodyName + " Parallax" : body.bodyName);
        }

        /// <summary>What the terrain is drawn with where a ray met it: its quad's material (null where it met something else).</summary>
        public static Material DrawnWith(RaycastHit hit)
        {
            PQ quad = hit.collider != null ? hit.collider.GetComponent<PQ>() : null;
            MeshRenderer r = quad != null ? quad.meshRenderer : null;
            return r != null ? r.sharedMaterial : null;
        }

        // (How the terrain's vertex colour looks once drawn, beside the game's own shader that the scars are drawn with: so much
        // lighter or darker, so much more or less saturated. The terrain's shader takes the vertex colour times its own pictures of
        // the ground's grain, each world's own, so it is measured on each world: patches laid on the ground in its own colour at
        // several gains, read on the screen beside the ground round them, and the gain that cannot be told from the ground found
        // between the patch darker and the patch lighter than it (Tests.Calibrate). A world not measured takes the middle of those
        // measured. Parallax draws the terrain of the worlds it knows with pictures of its own, so a world it draws is measured apart.)
        // (Measured on the PC, 2026-11-23, the sun 45 degrees up, the weather held off: Kerbin's grassland 1.12 and its saturation
        // 1.27, its desert 1.16 and 1.34, its mountains' rock 0.94 and 1.14 (the steep ground's own picture is darker); the Mun's
        // lowlands 0.63; Minmus's flats 0.84; Duna's midlands 0.85, its colour as it is. Snow at Kerbin's pole could not be told:
        // the patches lay under the ice's surface as it is drawn. Before these, every world but the Mun took 0.45, and the scars
        // and the dust on Kerbin came out at under half the ground's brightness.)
        static readonly Dictionary<string, Vector2> seenOn = new Dictionary<string, Vector2>
        {
            // (gain, saturation)
            { "Kerbin", new Vector2(1.10f, 1.27f) },
            { "Mun", new Vector2(0.63f, 1f) },
            { "Minmus", new Vector2(0.84f, 1f) },
            { "Duna", new Vector2(0.85f, 1f) },
        };
        static readonly Vector2 seenElsewhere = new Vector2(0.85f, 1f);

        /// <summary>(For the development build: the gain and the saturation on every world in place of its own; NaN: its own.)</summary>
        public static float SeenGain = float.NaN, SeenSaturation = float.NaN;

        /// <summary>How the terrain's colours look drawn on a world, drawn with a material (Parallax's or the game's): gain and saturation.</summary>
        public static Vector2 SeenOn(CelestialBody body, Material drawnWith)
        {
            bool parallax = drawnWith != null && drawnWith.shader != null && drawnWith.shader.name.IndexOf("Parallax", StringComparison.OrdinalIgnoreCase) >= 0;
            string name = body != null ? body.bodyName : "";
            if (!seenOn.TryGetValue(parallax ? name + " Parallax" : name, out Vector2 gs) && !(parallax && seenOn.TryGetValue("Parallax", out gs))) gs = seenElsewhere;
            if (!float.IsNaN(SeenGain)) gs.x = SeenGain;
            if (!float.IsNaN(SeenSaturation)) gs.y = SeenSaturation;
            return gs;
        }

        /// <summary>The terrain's colour as it looks once drawn, from its vertex colour: so much more or less saturated, times a gain (SeenOn).</summary>
        public static Color Seen(Color vertex, Vector2 gainAndSaturation)
        {
            float l = Luminance(vertex);
            Color c = Color.Lerp(new Color(l, l, l), vertex, gainAndSaturation.y) * gainAndSaturation.x;
            return new Color(Mathf.Clamp01(c.r), Mathf.Clamp01(c.g), Mathf.Clamp01(c.b), 1f);
        }

        public static float Luminance(Color c) => 0.299f * c.r + 0.587f * c.g + 0.114f * c.b;

        /// <summary>Whether a colour of the ground is growing things: green more than red, and much more than blue.</summary>
        public static bool Green(Color c) => c.g > c.r * 1.04f && c.g > c.b * 1.2f;

        /// <summary>
        /// The earth under a ground's top as it is seen, dry: where the top is grass, the world's own soil (the colour of each world's
        /// earth, as the scars had it until now: Kerbin's brown, Eve's purple), a little greyer, and lighter than the grass (EarthLight);
        /// anywhere else, the top itself (snow, sand and dust are themselves to the bottom). A scar's floor is moist earth, darker than
        /// this (Marks.Paint).
        /// </summary>
        public static Color EarthUnder(Color top, Kind kind, Color soilOfTheWorld)
        {
            switch (kind)
            {
                case Kind.Snow: case Kind.Ice: case Kind.Sand: case Kind.Regolith: return top;
            }
            if (!Green(top)) return top;
            float l = Luminance(soilOfTheWorld);
            Color hue = Color.Lerp(new Color(l, l, l), soilOfTheWorld, EarthSaturation);
            float want = Luminance(top) * EarthLight, has = Mathf.Max(0.02f, Luminance(hue));
            Color c = hue * (want / has);
            return new Color(Mathf.Clamp01(c.r), Mathf.Clamp01(c.g), Mathf.Clamp01(c.b), 1f);
        }

        // (Bare soil beside grass is as light as the grass in photographs, or lighter: a field's tractor ruts 113 103 74 beside its
        // grass's 76 94 38 (geograph 8297189), churned mud in sun 115 94 67 (geograph 5560588), read 2026-11-23. Until then the earth
        // under grass was taken at nine tenths of the grass, and a scar's floor at a little over half of that: on the screen, Kerbin's
        // grassland with the sun 40 degrees up, the floor came out at 37 22 5 beside the grass's 71 92 30, a third as light. With these
        // the floor is 97 78 57 to 99 80 58 beside 86 110 39, 86 to 88 percent as light (at 1.3 and 1.4, 85 and 93), the mud's own
        // colour; with the world's brown as it was set by hand (saturation 0.85), 96 68 39, orange beside the grass.)
        public static float EarthLight = 1.35f, EarthSaturation = 0.4f;

        /// <summary>
        /// The dust a wreck raises off this ground, as the explosions mod's trails take it: how light (shade: as light as the earth,
        /// DustLight), and how brown (warm: from how much less blue than red it is; that mod draws a trail from grey to a light brown,
        /// and no other hue: Duna's red earth raises a light brown dust, Eve's purple and Minmus's green a grey one).
        /// </summary>
        public static void Dust(Color earth, out float shade, out float warm)
        {
            float r = Mathf.Max(0.02f, earth.r);
            warm = Mathf.Clamp01((1f - earth.b / r) / 0.28f);
            // (the trail's tone is its red; its green and blue a little less the browner it is: the tone that gives it the earth's lightness)
            float lit = 0.299f + 0.587f * (1f - 0.12f * warm) + 0.114f * (1f - 0.28f * warm);
            shade = Mathf.Clamp(Luminance(earth) * DustLight / lit, 0.03f, 0.9f);
        }

        // (how much lighter the dust is drawn than the earth it is raised from: as the shades set by hand had it, on average, against
        // the earth's colours set by hand for each kind of ground, 0.83 for soil to 1.14 for snow)
        public static float DustLight = 1f;

        // ---- the space centre's lawns
        //
        // The space centre's ground is a few big meshes (one for each section of the runway, one round each building), each drawn with
        // grass and tarmac blended by a mask texture (the shader "KSP/Scenery/Diffuse Ground KSC": _BlendMaskTexture). Their colliders are
        // all tagged as the space centre's, lawns and aprons alike; what the ground is at a place is read from the mask there.

        sealed class Mask { public Color32[] px; public int w, h; public Vector2 scale, offset; }
        static readonly Dictionary<Material, Mask> masks = new Dictionary<Material, Mask>();
        static readonly RaycastHit[] under = new RaycastHit[8];
        static readonly int MaskId = Shader.PropertyToID("_BlendMaskTexture");

        /// <summary>The mask a material blends its grass and tarmac by, read once into memory (null: it has none, or it cannot be read).</summary>
        static Mask MaskOf(Material m)
        {
            if (m == null) return null;
            if (masks.TryGetValue(m, out Mask mask)) return mask;
            mask = null;
            try
            {
                Texture t = m.HasProperty(MaskId) ? m.GetTexture(MaskId) : null;
                if (t != null && t.width > 0 && t.height > 0)
                {
                    // (drawn into a small picture and read back: the game's own copy of a texture is not kept where a mod can read it)
                    int w = Mathf.Min(256, t.width), h = Mathf.Min(256, t.height);
                    RenderTexture rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
                    RenderTexture was = RenderTexture.active;
                    Graphics.Blit(t, rt);
                    RenderTexture.active = rt;
                    var copy = new Texture2D(w, h, TextureFormat.RGBA32, false, true);
                    copy.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                    copy.Apply(false);
                    RenderTexture.active = was;
                    RenderTexture.ReleaseTemporary(rt);
                    mask = new Mask { px = copy.GetPixels32(), w = w, h = h, scale = m.GetTextureScale(MaskId), offset = m.GetTextureOffset(MaskId) };
                    UnityEngine.Object.Destroy(copy);
                }
            }
            catch (Exception) { mask = null; }
            if (masks.Count > 64) masks.Clear();
            masks[m] = mask;
            return mask;
        }

        static Color32 At(Mask mask, Vector2 uv)
        {
            float u = uv.x * mask.scale.x + mask.offset.x, v = uv.y * mask.scale.y + mask.offset.y;
            u -= Mathf.Floor(u); v -= Mathf.Floor(v);
            int x = Mathf.Clamp((int)(u * mask.w), 0, mask.w - 1), y = Mathf.Clamp((int)(v * mask.h), 0, mask.h - 1);
            return mask.px[y * mask.w + x];
        }

        // (a collider that is also drawn: its materials and where each one's triangles begin, looked up once)
        sealed class Face { public Material[] mats; public int[] start, length; }
        static readonly Dictionary<Collider, Face> faces = new Dictionary<Collider, Face>();

        /// <summary>The material drawn where a ray met a mesh collider that is also drawn (null where it is not, or cannot be read).</summary>
        static Material Drawn(RaycastHit hit)
        {
            Collider c = hit.collider;
            if (c == null || hit.triangleIndex < 0) return null;
            if (!faces.TryGetValue(c, out Face face))
            {
                face = null;
                MeshCollider mc = c as MeshCollider;
                MeshFilter f = mc != null ? mc.GetComponent<MeshFilter>() : null;
                MeshRenderer r = mc != null ? mc.GetComponent<MeshRenderer>() : null;
                if (mc != null && mc.sharedMesh != null && f != null && r != null && mc.sharedMesh == f.sharedMesh && mc.sharedMesh.isReadable)
                {
                    Mesh m = mc.sharedMesh;
                    Material[] mats = r.sharedMaterials;
                    if (mats != null && mats.Length > 0)
                    {
                        face = new Face { mats = mats, start = new int[m.subMeshCount], length = new int[m.subMeshCount] };
                        for (int s = 0; s < m.subMeshCount; s++) { face.start[s] = (int)m.GetIndexStart(s); face.length[s] = (int)m.GetIndexCount(s); }
                    }
                }
                if (faces.Count > 400) faces.Clear();
                faces[c] = face;
            }
            if (face == null) return null;
            int first = hit.triangleIndex * 3;
            for (int s = 0; s < face.start.Length; s++)
                if (first >= face.start[s] && first < face.start[s] + face.length[s]) return face.mats[Mathf.Min(s, face.mats.Length - 1)];
            return face.mats[0];
        }

        /// <summary>
        /// Whether the space centre's ground at a place is lawn: what is drawn on top there is one of its ground meshes, and its mask says
        /// grass (the mask is laid by the mesh's second set of texture places: white where the tarmac is, black where the grass is; found out
        /// on 2026-10-10 on the runway, its painted lines, its shoulders and the lawn beyond). False for tarmac, and for whatever cannot be
        /// told (ground round a building whose drawn mesh is not its collider): that stays paving.
        /// </summary>
        public static bool Lawn(Vector3 at, Vector3 up)
        {
            int n = Physics.RaycastNonAlloc(at + up * 1.5f, -up, under, 4f, 1 << 15, QueryTriggerInteraction.Ignore);
            float top = float.MaxValue;
            for (int k = 0; k < n; k++) if (under[k].distance < top) top = under[k].distance;
            for (int k = 0; k < n; k++)
            {
                // (what is drawn on top: a ground mesh lying under another collider is not what is seen there)
                if (under[k].distance > top + 0.3f) continue;
                Material m = Drawn(under[k]);
                if (m == null) continue;
                Mask mask = MaskOf(m);
                if (mask == null) continue;
                return At(mask, under[k].textureCoord2).r < 100;
            }
            return false;
        }

        /// <summary>
        /// The space centre's ground masks read ahead of any crash near it (each is drawn small and read back from the graphics card once,
        /// a millisecond or two: better at a flight's start than in the step in which a wreck first touches that ground).
        /// </summary>
        public static void Prepare(Vector3 near)
        {
            SpaceCenter centre = SpaceCenter.Instance;
            Transform t = centre != null ? centre.SpaceCenterTransform : null;
            if (t == null || (t.position - near).sqrMagnitude > 15000f * 15000f) return;
            int read = 0;
            foreach (MeshCollider mc in t.GetComponentsInChildren<MeshCollider>(false))
            {
                MeshRenderer r = mc != null ? mc.GetComponent<MeshRenderer>() : null;
                if (r == null) continue;
                foreach (Material m in r.sharedMaterials)
                    if (m != null && read < 24 && !masks.ContainsKey(m) && m.HasProperty(MaskId)) { MaskOf(m); read++; }
            }
        }

#if DEV
        /// <summary>(development build) What the masks of the space centre's ground say under a place: for finding out which way round they are.</summary>
        public static string Masks(Vector3 at, Vector3 up)
        {
            var say = new System.Text.StringBuilder();
            int n = Physics.RaycastNonAlloc(at, -up, under, 2000f, 1 << 15, QueryTriggerInteraction.Ignore);
            say.Append(n).Append(" things under there. ");
            for (int k = 0; k < n; k++)
            {
                RaycastHit hit = under[k];
                Material m = Drawn(hit);
                if (m == null) continue;
                Mask mask = MaskOf(m);
                say.Append(hit.collider.name).Append(" (").Append(m.name).Append("): ");
                if (mask == null) { say.Append("no mask\n"); continue; }
                Texture t = m.GetTexture(MaskId);
                say.Append("mask ").Append(t.name).Append(' ').Append(t.width).Append('x').Append(t.height).Append(", scale ").Append(mask.scale.ToString("F2")).Append(" offset ").Append(mask.offset.ToString("F2"))
                   .Append("; uv ").Append(hit.textureCoord.ToString("F3")).Append(" -> ").Append(At(mask, hit.textureCoord)).Append("; uv2 ").Append(hit.textureCoord2.ToString("F3")).Append(" -> ").Append(At(mask, hit.textureCoord2)).Append('\n');
            }
            return say.Length > 0 ? say.ToString() : "nothing drawn with a mask under there";
        }
#endif

        static string Describe(Material m, string whose)
        {
            if (m == null) return whose + " material: none";
            Texture t = m.HasProperty("_MainTex") ? m.mainTexture : null;
            var say = new System.Text.StringBuilder(whose + " material '" + m.name + "', shader '" + (m.shader != null ? m.shader.name : "?") + "', texture '" + (t != null ? t.name : "-") + "'");
#if DEV
            // (what the shader is given: for telling the space centre's lawns from its concrete)
            try
            {
                Shader s = m.shader;
                for (int k = 0; s != null && k < s.GetPropertyCount(); k++)
                {
                    string name = s.GetPropertyName(k);
                    if (s.GetPropertyType(k) == UnityEngine.Rendering.ShaderPropertyType.Texture) { Texture tx = m.GetTexture(name); say.Append(' ').Append(name).Append('=').Append(tx != null ? tx.name : "-"); }
                }
            }
            catch (Exception) { }
#endif
            return say.ToString();
        }

        /// <summary>(development build) The colour the mesh a ray met gives its corners there (the space centre's ground blends its grass and its concrete by it, it may be), as the ray met it between them.</summary>
        public static string Corners(RaycastHit hit)
        {
            MeshCollider mc = hit.collider as MeshCollider;
            if (mc == null || mc.sharedMesh == null || hit.triangleIndex < 0) return "";
            try
            {
                Mesh m = mc.sharedMesh;
                if (!m.isReadable) return "unreadable";
                Color[] c = m.colors;
                if (c == null || c.Length == 0) return "no corner colours";
                int[] tris = m.triangles;
                int i = hit.triangleIndex * 3;
                Vector3 b = hit.barycentricCoordinate;
                Color mix = c[tris[i]] * b.x + c[tris[i + 1]] * b.y + c[tris[i + 2]] * b.z;
                return "corner colour " + mix.ToString("F2");
            }
            catch (Exception ex) { return "(" + ex.Message + ")"; }
        }
    }
}
