using System;
using System.Reflection;
using UnityEngine;
using NOVISR.Core;

namespace NOVISR.Targets
{
    /// <summary>
    /// Locates the game's visible water plane and supplies a mesh + matrix for the
    /// VISR mask's water channel. Water is used exclusively for coastal detection;
    /// it is never filled or outlined.
    ///
    /// Preferred source: LevelInfo.waterPlane (private serialized transform).
    /// Fallbacks: LevelInfo.ocean children / any water-shader renderer under
    /// LevelInfo. Last resort: a camera-following quad at Datum.LocalSeaY.
    /// </summary>
    internal sealed class WaterSource
    {
        private static readonly FieldInfo WaterPlaneField =
            typeof(LevelInfo).GetField("waterPlane", BindingFlags.Instance | BindingFlags.NonPublic);

        private Mesh _mesh;
        private Transform _transform;
        private int _subMeshCount = 1;
        private Mesh _proxyMesh;
        private bool _resolved;
        private bool _usingProxy;
        private string _sourceName;

        internal bool Available => _mesh != null || _proxyMesh != null;
        internal int SubMeshCount => _proxyMesh == null && _mesh != null ? _subMeshCount : 1;

        internal string SourceName => _sourceName ?? "unresolved";

        internal void Reset()
        {
            _resolved = false;
            _mesh = null;
            _transform = null;
            _subMeshCount = 1;
            _sourceName = null;
        }

        internal void Resolve(LevelInfo level)
        {
            if (_resolved || level == null)
                return;

            _resolved = true;

            try
            {
                Transform plane = WaterPlaneField != null ? WaterPlaneField.GetValue(level) as Transform : null;
                if (TryUseTransform(plane))
                    return;

                if (level.ocean != null && TryUseHierarchy(level.ocean.transform, "ocean"))
                    return;

                if (TryUseHierarchy(level.transform, "level-water-shader"))
                    return;
            }
            catch (Exception e)
            {
                Log.Warn("Water resolution failed: " + e.Message);
            }

            _usingProxy = true;
            _sourceName = "proxy quad";
            _proxyMesh = CreateQuad();
            Log.Always("VISR water source: proxy quad at sea level (no water renderer found).");
        }

        private void LogResolved()
        {
            Log.Always("VISR water source: " + _sourceName + ".");
        }

        private bool TryUseTransform(Transform transform)
        {
            if (transform == null)
                return false;

            MeshRenderer renderer = transform.GetComponent<MeshRenderer>();
            if (renderer == null)
                renderer = transform.GetComponentInChildren<MeshRenderer>(true);
            if (!TryUseRenderer(renderer))
                return false;

            _sourceName = "LevelInfo.waterPlane";
            _usingProxy = false;
            LogResolved();
            return true;
        }

        private bool TryUseHierarchy(Transform root, string label)
        {
            if (root == null)
                return false;

            MeshRenderer[] renderers = root.GetComponentsInChildren<MeshRenderer>(true);
            MeshRenderer best = null;
            float bestScore = float.MinValue;

            for (int i = 0; i < renderers.Length; i++)
            {
                MeshRenderer renderer = renderers[i];
                if (renderer == null)
                    continue;

                float score = 0f;
                if (renderer.gameObject.layer == PhysicsLayers.Water)
                    score += 6f;

                Material[] materials = renderer.sharedMaterials;
                for (int m = 0; m < materials.Length; m++)
                {
                    Material material = materials[m];
                    if (material == null || material.shader == null)
                        continue;
                    string name = material.shader.name.ToLowerInvariant();
                    if (name.Contains("water") || name.Contains("ocean"))
                    {
                        score += 5f;
                        break;
                    }
                }

                // Require explicit water evidence. Large flat renderers near sea
                // level are common (terrain tiles), and must not be mistaken for
                // the ocean.
                if (score <= 0f)
                    continue;

                if (Mathf.Abs(renderer.bounds.center.y - Datum.LocalSeaY) < 5f)
                    score += 2f;

                if (renderer.bounds.extents.magnitude > 5000f)
                    score += 2f;

                if (score > bestScore)
                {
                    bestScore = score;
                    best = renderer;
                }
            }

            if (best == null || bestScore <= 0f)
                return false;

            if (!TryUseRenderer(best))
                return false;

            _sourceName = label + ":" + best.name;
            _usingProxy = false;
            LogResolved();
            return true;
        }

        private bool TryUseRenderer(MeshRenderer renderer)
        {
            if (renderer == null)
                return false;

            MeshFilter filter = renderer.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null)
                return false;

            _mesh = filter.sharedMesh;
            _transform = renderer.transform;
            _subMeshCount = Mathf.Max(1, _mesh.subMeshCount);
            _usingProxy = false;
            return true;
        }

        /// <summary>
        /// Returns the mesh and matrix to draw for the current frame. The camera is
        /// needed for the proxy fallback, which follows the camera in XZ.
        /// </summary>
        internal bool TryGetDraw(Camera camera, Vector2 mapSize, out Mesh mesh, out Matrix4x4 matrix)
        {
            if (!_usingProxy && _mesh != null && _transform != null)
            {
                mesh = _mesh;
                matrix = _transform.localToWorldMatrix;
                return true;
            }

            if (_proxyMesh == null)
                _proxyMesh = CreateQuad();

            float size = Mathf.Max(Mathf.Max(mapSize.x, mapSize.y) * 8f, 60000f);
            Vector3 position = new Vector3(camera.transform.position.x, Datum.LocalSeaY, camera.transform.position.z);
            mesh = _proxyMesh;
            matrix = Matrix4x4.TRS(position, Quaternion.identity, new Vector3(size, 1f, size));
            return true;
        }

        private static Mesh CreateQuad()
        {
            Mesh mesh = new Mesh { name = "NOVISR Water Proxy", hideFlags = HideFlags.DontSave };
            mesh.vertices = new[]
            {
                new Vector3(-0.5f, 0f, -0.5f),
                new Vector3(0.5f, 0f, -0.5f),
                new Vector3(0.5f, 0f, 0.5f),
                new Vector3(-0.5f, 0f, 0.5f),
            };
            mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
