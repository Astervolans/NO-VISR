using System.Collections.Generic;
using UnityEngine;

namespace NOVISR.Rendering
{
    /// <summary>
    /// Uniform XZ spatial grid over static targets. Items are bucketed by a cached
    /// scan-space centre; a query returns only buckets intersecting the requested
    /// circle's bounding square. Distance-based performance settings therefore
    /// reduce CPU traversal (and native interop) as well as GPU draw submission,
    /// instead of walking the entire map on every frame.
    /// </summary>
    internal sealed class SpatialGrid<T> where T : class
    {
        private sealed class Cell
        {
            internal readonly List<T> Items = new List<T>(8);
            internal Bounds Bounds;
            internal bool HasBounds;
        }

        private readonly float _invCellSize;
        private readonly Dictionary<long, Cell> _cells = new Dictionary<long, Cell>();
        private readonly List<T> _all = new List<T>(2048);
        private float _minX;
        private float _minZ;
        private float _maxX;
        private float _maxZ;
        private bool _hasBounds;

        internal SpatialGrid(float cellSize)
        {
            _invCellSize = 1f / Mathf.Max(1f, cellSize);
        }

        internal int Count => _all.Count;

        internal void Clear()
        {
            _cells.Clear();
            _all.Clear();
            _hasBounds = false;
        }

        internal void Add(Vector3 position, T item)
        {
            Add(position, 0f, item);
        }

        internal void Add(Vector3 position, float radius, T item)
        {
            if (item == null)
                return;

            _all.Add(item);
            if (!_hasBounds)
            {
                _minX = _maxX = position.x;
                _minZ = _maxZ = position.z;
                _hasBounds = true;
            }
            else
            {
                if (position.x < _minX) _minX = position.x;
                if (position.x > _maxX) _maxX = position.x;
                if (position.z < _minZ) _minZ = position.z;
                if (position.z > _maxZ) _maxZ = position.z;
            }

            int cx = CellCoord(position.x);
            int cz = CellCoord(position.z);
            long key = CellKey(cx, cz);
            if (!_cells.TryGetValue(key, out Cell cell))
            {
                cell = new Cell();
                _cells.Add(key, cell);
            }

            cell.Items.Add(item);

            float r = radius > 0f ? radius : 0f;
            Bounds itemBounds = new Bounds(position, new Vector3(r, r, r) * 2f);
            if (!cell.HasBounds)
            {
                cell.Bounds = itemBounds;
                cell.HasBounds = true;
            }
            else
            {
                cell.Bounds.Encapsulate(itemBounds);
            }
        }

        /// <summary>
        /// Collects every item whose bucket intersects the bounding square of the
        /// circle. Caller still applies the exact per-category distance test.
        /// </summary>
        internal void Query(Vector3 center, float radius, List<T> results)
        {
            results.Clear();
            if (!_hasBounds || radius <= 0f)
                return;

            if (float.IsInfinity(radius) || float.IsNaN(radius) || radius >= 1e7f ||
                (center.x - radius <= _minX && center.x + radius >= _maxX &&
                 center.z - radius <= _minZ && center.z + radius >= _maxZ))
            {
                results.AddRange(_all);
                return;
            }

            int cxMin = CellCoord(center.x - radius);
            int cxMax = CellCoord(center.x + radius);
            int czMin = CellCoord(center.z - radius);
            int czMax = CellCoord(center.z + radius);
            for (int cx = cxMin; cx <= cxMax; cx++)
            {
                for (int cz = czMin; cz <= czMax; cz++)
                {
                    if (_cells.TryGetValue(CellKey(cx, cz), out Cell cell))
                        results.AddRange(cell.Items);
                }
            }
        }

        /// <summary>
        /// Collects items in cells whose bounds intersect the camera frustum. Each
        /// cell's bounds are the union of the items' bounding spheres, so this is a
        /// conservative pre-cull: the caller still applies the exact per-item tests.
        /// A positive <paramref name="maxDistance"/> additionally skips cells whose
        /// nearest point is beyond that distance from the camera.
        /// </summary>
        internal void QueryFrustum(Plane[] planes, Vector3 cameraPosition, float maxDistance, List<T> results)
        {
            results.Clear();
            if (!_hasBounds)
                return;

            float maxDistSq = maxDistance > 0f ? maxDistance * maxDistance : 0f;
            foreach (KeyValuePair<long, Cell> pair in _cells)
            {
                Cell cell = pair.Value;
                if (!cell.HasBounds || !GeometryUtility.TestPlanesAABB(planes, cell.Bounds))
                    continue;

                if (maxDistSq > 0f)
                {
                    Bounds b = cell.Bounds;
                    Vector3 nearest = new Vector3(
                        Mathf.Clamp(cameraPosition.x, b.min.x, b.max.x),
                        Mathf.Clamp(cameraPosition.y, b.min.y, b.max.y),
                        Mathf.Clamp(cameraPosition.z, b.min.z, b.max.z));
                    if ((nearest - cameraPosition).sqrMagnitude > maxDistSq)
                        continue;
                }

                results.AddRange(cell.Items);
            }
        }

        private int CellCoord(float coordinate)
        {
            float scaled = coordinate * _invCellSize;
            if (scaled >= 2147000000f)
                return 2147000000;
            if (scaled <= -2147000000f)
                return -2147000000;
            return Mathf.FloorToInt(scaled);
        }

        private static long CellKey(int cx, int cz)
        {
            return ((long)cx << 32) ^ (uint)cz;
        }
    }
}
