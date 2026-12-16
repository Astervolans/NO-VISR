using System.Collections.Generic;
using UnityEngine;

namespace NOVISR.Rendering
{
    /// <summary>
    /// Uniform XZ spatial grid over static targets. Items are bucketed by a cached
    /// scan-space centre; a frustum query returns only cells whose padded bounds can
    /// intersect the camera frustum / distance budget. All plane and distance math is
    /// pure managed code: no GeometryUtility native call is issued per cell.
    /// </summary>
    internal sealed class SpatialGrid<T> where T : class
    {
        internal sealed class Cell
        {
            internal readonly List<T> Items = new List<T>(8);
            internal Vector3 Min;
            internal Vector3 Max;
            internal Vector3 Center;
            internal Vector3 Extents;
            internal bool HasBounds;
        }

        internal struct CellHit
        {
            internal Cell Cell;
            internal bool FullyInsideFrustum;
            internal bool FullyWithinDistance;
        }

        private readonly float _invCellSize;
        private readonly Dictionary<long, Cell> _cellsByCoord = new Dictionary<long, Cell>(256);
        private readonly List<Cell> _cells = new List<Cell>(256);
        private int _minCx = int.MaxValue;
        private int _maxCx = int.MinValue;
        private int _minCz = int.MaxValue;
        private int _maxCz = int.MinValue;
#if NOVISR_DEV
        internal int LastCellsTested;
        internal int LastCellsHit;
        internal int LastItemsVisited;
#endif

        internal SpatialGrid(float cellSize)
        {
            _invCellSize = 1f / Mathf.Max(1f, cellSize);
        }

        internal void Clear()
        {
            _cellsByCoord.Clear();
            _cells.Clear();
            _minCx = int.MaxValue;
            _maxCx = int.MinValue;
            _minCz = int.MaxValue;
            _maxCz = int.MinValue;
        }

        internal void Add(Vector3 position, float radius, T item)
        {
            if (item == null)
                return;

            int cx = CellCoord(position.x);
            int cz = CellCoord(position.z);
            long key = CellKey(cx, cz);
            if (!_cellsByCoord.TryGetValue(key, out Cell cell))
            {
                cell = new Cell();
                _cellsByCoord.Add(key, cell);
                _cells.Add(cell);
                if (cx < _minCx) _minCx = cx;
                if (cx > _maxCx) _maxCx = cx;
                if (cz < _minCz) _minCz = cz;
                if (cz > _maxCz) _maxCz = cz;
            }

            cell.Items.Add(item);

            float r = radius > 0f ? radius : 0f;
            Vector3 min = new Vector3(position.x - r, position.y - r, position.z - r);
            Vector3 max = new Vector3(position.x + r, position.y + r, position.z + r);
            if (!cell.HasBounds)
            {
                cell.Min = min;
                cell.Max = max;
                cell.Center = position;
                cell.Extents = new Vector3(r, r, r);
                cell.HasBounds = true;
            }
            else
            {
                cell.Min = Vector3.Min(cell.Min, min);
                cell.Max = Vector3.Max(cell.Max, max);
                cell.Center = (cell.Min + cell.Max) * 0.5f;
                cell.Extents = (cell.Max - cell.Min) * 0.5f;
            }
        }

        /// <summary>
        /// Collects cells whose padded bounds can intersect the camera frustum and
        /// (optionally) lie within maxDistance of the camera. Each hit exposes whether
        /// the whole cell is inside the frustum / distance budget so the caller can
        /// skip per-item plane and distance tests for those cells. All math is managed.
        /// </summary>
        internal void QueryFrustum(
            Plane[] planes,
            Vector3 cameraPosition,
            float maxDistance,
            List<CellHit> results)
        {
            results.Clear();
#if NOVISR_DEV
            LastCellsTested = 0;
            LastCellsHit = 0;
            LastItemsVisited = 0;
#endif
            if (_cells.Count == 0)
                return;

            float maxDistSq = 0f;
            int cxMin = _minCx;
            int cxMax = _maxCx;
            int czMin = _minCz;
            int czMax = _maxCz;
            int rangeCxMin = _minCx;
            int rangeCxMax = _maxCx;
            int rangeCzMin = _minCz;
            int rangeCzMax = _maxCz;
            bool useRange = false;

            if (maxDistance > 0f && !float.IsInfinity(maxDistance) && !float.IsNaN(maxDistance))
            {
                maxDistSq = maxDistance * maxDistance;
                rangeCxMin = Mathf.Max(_minCx, CellCoord(cameraPosition.x - maxDistance));
                rangeCxMax = Mathf.Min(_maxCx, CellCoord(cameraPosition.x + maxDistance));
                rangeCzMin = Mathf.Max(_minCz, CellCoord(cameraPosition.z - maxDistance));
                rangeCzMax = Mathf.Min(_maxCz, CellCoord(cameraPosition.z + maxDistance));

                if (rangeCxMax < rangeCxMin || rangeCzMax < rangeCzMin)
                    return;

                long rangeCells = (long)(rangeCxMax - rangeCxMin + 1) * (rangeCzMax - rangeCzMin + 1);
                useRange = rangeCells < _cellsByCoord.Count;
            }

            if (useRange)
            {
                for (int cx = rangeCxMin; cx <= rangeCxMax; cx++)
                {
                    for (int cz = rangeCzMin; cz <= rangeCzMax; cz++)
                    {
                        if (_cellsByCoord.TryGetValue(CellKey(cx, cz), out Cell cell))
                        {
#if NOVISR_DEV
                            LastCellsTested++;
#endif
                            TestCell(cell, planes, cameraPosition, maxDistSq, results);
                        }
                    }
                }
            }
            else
            {
                for (int i = 0; i < _cells.Count; i++)
                {
#if NOVISR_DEV
                    LastCellsTested++;
#endif
                    TestCell(_cells[i], planes, cameraPosition, maxDistSq, results);
                }
            }

#if NOVISR_DEV
            LastCellsHit = results.Count;
            int itemsVisited = 0;
            for (int i = 0; i < results.Count; i++)
                itemsVisited += results[i].Cell.Items.Count;
            LastItemsVisited = itemsVisited;
#endif
        }

        private static void TestCell(
            Cell cell,
            Plane[] planes,
            Vector3 cameraPosition,
            float maxDistSq,
            List<CellHit> results)
        {
            if (!cell.HasBounds)
                return;

            Vector3 center = cell.Center;
            Vector3 extents = cell.Extents;
            bool fullyInside = true;
            int planeCount = planes.Length;
            for (int i = 0; i < planeCount; i++)
            {
                Plane plane = planes[i];
                Vector3 n = plane.normal;
                float nd = n.x * center.x + n.y * center.y + n.z * center.z + plane.distance;
                float proj = Mathf.Abs(n.x) * extents.x + Mathf.Abs(n.y) * extents.y + Mathf.Abs(n.z) * extents.z;
                if (nd < -proj)
                    return;
                if (nd < proj)
                    fullyInside = false;
            }

            bool fullyWithinDistance = false;
            if (maxDistSq > 0f)
            {
                Vector3 min = cell.Min;
                Vector3 max = cell.Max;
                float nx = Mathf.Clamp(cameraPosition.x, min.x, max.x);
                float ny = Mathf.Clamp(cameraPosition.y, min.y, max.y);
                float nz = Mathf.Clamp(cameraPosition.z, min.z, max.z);
                float dx = nx - cameraPosition.x;
                float dy = ny - cameraPosition.y;
                float dz = nz - cameraPosition.z;
                if (dx * dx + dy * dy + dz * dz > maxDistSq)
                    return;

                float fx = Mathf.Max(Mathf.Abs(min.x - cameraPosition.x), Mathf.Abs(max.x - cameraPosition.x));
                float fy = Mathf.Max(Mathf.Abs(min.y - cameraPosition.y), Mathf.Abs(max.y - cameraPosition.y));
                float fz = Mathf.Max(Mathf.Abs(min.z - cameraPosition.z), Mathf.Abs(max.z - cameraPosition.z));
                fullyWithinDistance = fx * fx + fy * fy + fz * fz <= maxDistSq;
            }

            results.Add(new CellHit
            {
                Cell = cell,
                FullyInsideFrustum = fullyInside,
                FullyWithinDistance = fullyWithinDistance,
            });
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
