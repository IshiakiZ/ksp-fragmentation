using System.Collections.Generic;
using UnityEngine;

namespace Fragmentation
{
    /// <summary>
    /// (0.10.0) The torn end of a tank that went with the part next to it. A tank torn across leaves an end on each half of the craft, but the
    /// game knows it as one part, which can go with one of them only: the other end is drawn on the part it is still joined to (its own
    /// skin, inside and torn edge, as Hull has them), and is in the way of things as that part is. It goes when that part goes: as a
    /// piece of wreckage where this mod breaks the part up, with the part where the game destroys it.
    /// </summary>
    sealed class Stump : MonoBehaviour
    {
        Part host;
        Mesh mesh;
        Material[] painted;
        Color[] tints;
        float mass, area, solidAt;
        bool solid;

        static readonly int ColorId = Shader.PropertyToID("_Color");

        /// <summary>A torn end put on a part: its mesh, laid out about its own middle, where that is in the scene and how it is turned.</summary>
        public static Stump On(Part host, Mesh mesh, Vector3 at, Quaternion turn, Material[] painted, Color[] tints, float mass, float area)
        {
            var g = new GameObject("Fragmentation torn end") { layer = host.gameObject.layer };
            g.transform.SetPositionAndRotation(at, turn);
            g.transform.SetParent(host.transform, true);
            g.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer r = g.AddComponent<MeshRenderer>();
            r.sharedMaterials = painted;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            r.receiveShadows = true;
            var block = new MaterialPropertyBlock();
            for (int k = 0; k < tints.Length && k < painted.Length; k++)
            {
                r.GetPropertyBlock(block, k);
                block.SetColor(ColorId, tints[k]);
                r.SetPropertyBlock(block, k);
            }
            Stump s = g.AddComponent<Stump>();
            s.host = host; s.mesh = mesh; s.painted = painted; s.tints = tints; s.mass = mass; s.area = area;
            // (in the way of things only once the other half is clear of it: for a frame or two that still has the whole tank's collider, and
            // the two, one inside the other, would be thrown apart)
            s.solidAt = Time.time + 0.5f;
            return s;
        }

        void Update()
        {
            if (solid || Time.time < solidAt || host == null) return;
            solid = true;
            try
            {
                // (the hull round some of its corners: a torn end is a cup, and stands on its rim or its dome much as a filled one would)
                Vector3[] v = mesh.vertices;
                int step = Mathf.Max(1, v.Length / 160);
                var points = new List<Vector3>();
                for (int i = 0; i < v.Length; i += step) points.Add(v[i]);
                if (points.Count < 6) return;
                var tris = new List<int>();
                for (int k = 0; k + 2 < points.Count; k += 3) { tris.Add(k); tris.Add(k + 1); tris.Add(k + 2); }
                var shape = new Mesh { name = "Fragmentation torn end shape" };
                shape.SetVertices(points);
                shape.SetTriangles(tris, 0);
                MeshCollider c = gameObject.AddComponent<MeshCollider>();
                c.convex = true;
                c.sharedMesh = shape;
                Crashes.Own(c, host.GetComponent<Hits>());
                if (host.vessel != null) CollisionManager.IgnoreCollidersOnVessel(host.vessel, c);
            }
            catch (System.Exception ex) { Frag.Log("a torn end has no collider: " + ex.Message); }
        }

        /// <summary>The torn ends on a part that is breaking up, let go as pieces of wreckage moving as it does.</summary>
        public static void Loose(Part host)
        {
            if (host == null) return;
            foreach (Stump s in host.GetComponentsInChildren<Stump>(true))
            {
                if (s.host != host || s.mesh == null) continue;
                Rigidbody rb = Crashes.BodyOf(host);
                Vector3 at = s.transform.position;
                Mesh mesh = s.mesh;
                s.mesh = null;                          // (the piece's from now on)
                Piece.Make(mesh, s.painted, s.tints, at, s.transform.rotation, rb != null ? rb.GetPointVelocity(at) : Vector3.zero, (rb != null ? rb.angularVelocity : Vector3.zero) + Random.insideUnitSphere,
                           s.mass, s.area, 0f, 0f, 0, false, null);
                Destroy(s.gameObject);
            }
        }

        void OnDestroy()
        {
            if (mesh != null) Destroy(mesh);
        }
    }
}
