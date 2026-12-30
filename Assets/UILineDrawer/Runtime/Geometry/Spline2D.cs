using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace Maro.UILineDrawer
{
    /// <summary>
    /// An editable sequence of cubic Bezier curves with cached control points and length.
    /// </summary>
    public class Spline2D
    {
        private const int MaxResolution = 65536;
        internal const float MaxSafeCoordinate = 1e9f;
        private List<BezierKnot2D> m_Knots;

        private readonly List<BezierCurve2D> m_CachedCurves;
        private float m_CachedLength;
        private int m_CachedLengthResolution;

        private bool m_IsDirty;
        private bool m_IsLengthDirty;
        private bool m_Closed = false;

        internal event Action<int> Changed;
        internal List<BezierKnot2D> Knots => m_Knots;

        /// <summary>Connects the last knot back to the first.</summary>
        public bool Closed
        {
            get => m_Closed;
            set
            {
                if (m_Closed != value)
                {
                    m_Closed = value;
                    SetDirty();
                }
            }
        }

        /// <summary>Creates an empty, open spline.</summary>
        public Spline2D()
        {
            m_Knots = new List<BezierKnot2D>();
            m_CachedCurves = new List<BezierCurve2D>();
            m_IsDirty = true;
        }

        /// <summary>Number of knots, excluding any implicit closing segment.</summary>
        public int Count => m_Knots.Count;

        /// <summary>Gets or replaces a knot by zero-based index. Write changes back to update the spline.</summary>
        public BezierKnot2D this[int index]
        {
            get => m_Knots[index];
            set
            {
                m_Knots[index] = value;
                SetDirty(index);
            }
        }

        /// <summary>Copies the supplied knots, or clears the spline for null.</summary>
        public void SetKnots(List<BezierKnot2D> knots)
        {
            if (!ReferenceEquals(knots, m_Knots))
            {
                m_Knots.Clear();
                if (knots != null)
                {
                    m_Knots.AddRange(knots);
                }
            }

            SetDirty();
        }

        internal void BindKnots(List<BezierKnot2D> knots)
        {
            m_Knots = knots ?? new List<BezierKnot2D>();
            MarkCachesDirty();
        }

        internal void SetClosedWithoutNotification(bool closed)
        {
            if (m_Closed == closed) return;
            m_Closed = closed;
            MarkCachesDirty();
        }

        internal void MarkDirtyWithoutNotification()
        {
            MarkCachesDirty();
        }

        /// <summary>Appends a knot.</summary>
        public void Add(BezierKnot2D knot)
        {
            m_Knots.Add(knot);
            SetDirty(Count - 1);
        }

        /// <summary>Replaces the knot at the given zero-based index.</summary>
        public void Update(int index, BezierKnot2D newKnot)
        {
            this[index] = newKnot;
        }

        /// <summary>Truncates the spline or appends default knots. Negative sizes clear it.</summary>
        public void Resize(int newSize)
        {
            newSize = math.max(0, newSize);
            if (m_Knots.Count == newSize) return;

            if (m_Knots.Count > newSize)
            {
                m_Knots.RemoveRange(newSize, m_Knots.Count - newSize);
            }
            else
            {
                while (m_Knots.Count < newSize)
                    m_Knots.Add(new BezierKnot2D());
            }

            SetDirty();
        }

        /// <summary>Reverses the path and its tangents, keeping the first knot fixed on closed paths.</summary>
        public void Reverse()
        {
            if (Count < 2) return;
            int first = Closed ? 1 : 0;
            m_Knots.Reverse(first, Count - first);
            for (int i = 0; i < Count; i++)
            {
                var knot = m_Knots[i];
                (knot.TangentIn, knot.TangentOut) = (knot.TangentOut, knot.TangentIn);
                m_Knots[i] = knot;
            }
            SetDirty();
        }

        /// <summary>
        /// Inserts a knot after the given curve's start without changing the cubic shape.
        /// Returns false for an invalid curve or a parameter outside the open interval (0, 1).
        /// </summary>
        public bool TrySplitCurve(int curveIndex, float t = 0.5f)
        {
            if (!(t > 0f && t < 1f) || curveIndex < 0 || curveIndex >= GetCurveCount()) return false;

            var curve = m_CachedCurves[curveIndex];
            int next = (curveIndex + 1) % Count;
            var start = m_Knots[curveIndex];
            var end = m_Knots[next];

            // De Casteljau gives the new handles in path space. The old handles
            // only change length, so their knot-local rotations stay intact.
            float2 middle = math.lerp(curve.P1, curve.P2, t);
            float2 left = math.lerp(math.lerp(curve.P0, curve.P1, t), middle, t);
            float2 right = math.lerp(middle, math.lerp(curve.P2, curve.P3, t), t);
            float2 point = math.lerp(left, right, t);
            start.TangentOut *= t;
            end.TangentIn *= 1f - t;
            m_Knots[curveIndex] = start;
            m_Knots[next] = end;
            m_Knots.Insert(curveIndex + 1, new BezierKnot2D(point, left - point, right - point));
            SetDirty();
            return true;
        }

        private void SetDirty(int changedIndex = -1)
        {
            MarkCachesDirty();
            Changed?.Invoke(changedIndex);
        }

        private void MarkCachesDirty()
        {
            m_IsDirty = true;
            m_IsLengthDirty = true;
        }

        private static float NormalizeAngleDeg(float angle)
        {
            if (angle >= -180f && angle <= 180f) return angle;
            angle = math.fmod(angle, 360f);
            if (angle > 180f) angle -= 360f;
            if (angle < -180f) angle += 360f;
            return angle;
        }

        private static float2 RotateTangent(float2 tangent, float rotationDeg)
        {
            if (rotationDeg == 0f || math.lengthsq(tangent) <= 1e-12f) return tangent;

            float angle = NormalizeAngleDeg(rotationDeg);
            if (math.abs(angle) <= 1e-5f) return tangent;

            float radians = math.radians(angle);
            math.sincos(radians, out float sin, out float cos);
            return new float2(
                (cos * tangent.x) - (sin * tangent.y),
                (sin * tangent.x) + (cos * tangent.y)
            );
        }

        private bool TryBuildCurve(int index, out BezierCurve2D curve)
        {
            var start = m_Knots[index];
            var end = m_Knots[(index + 1) % Count];
            curve = new BezierCurve2D(
                start.Position,
                start.Position + RotateTangent(start.TangentOut, start.Rotation),
                end.Position + RotateTangent(end.TangentIn, end.Rotation),
                end.Position
            );
            return float.IsFinite(start.Rotation) && float.IsFinite(end.Rotation) && IsFinite(curve);
        }

        // Serialized edits bypass the indexer. Compare only on validation or animation callbacks.
        internal bool MatchesCachedCurves()
        {
            int count = Count < 2 ? 0 : Closed ? Count : Count - 1;
            if (m_IsDirty || count != m_CachedCurves.Count) return false;
            for (int i = 0; i < count; i++)
            {
                if (!TryBuildCurve(i, out var curve)) return false;
                var cached = m_CachedCurves[i];
                if (!curve.P0.Equals(cached.P0) || !curve.P1.Equals(cached.P1)
                    || !curve.P2.Equals(cached.P2) || !curve.P3.Equals(cached.P3)) return false;
            }
            return true;
        }

        private void EnsureCurveCache()
        {
            if (!m_IsDirty) return;

            m_CachedCurves.Clear();
            int knotCount = m_Knots.Count;

            if (knotCount < 2)
            {
                m_IsDirty = false;
                return;
            }

            int curveCount = m_Closed ? knotCount : knotCount - 1;

            for (int i = 0; i < curveCount; i++)
            {
                if (!TryBuildCurve(i, out var curve))
                {
                    m_CachedCurves.Clear();
                    break;
                }

                m_CachedCurves.Add(curve);
            }

            m_IsDirty = false;
        }

        /// <summary>Returns the number of valid cubic segments, including the closing segment.</summary>
        public int GetCurveCount()
        {
            EnsureCurveCache();
            return m_CachedCurves.Count;
        }

        /// <summary>
        /// Returns a cached BezierCurve2D. O(1) access after first build.
        /// </summary>
        public BezierCurve2D GetCurve(int index)
        {
            EnsureCurveCache();
            if (index < 0 || index >= m_CachedCurves.Count) return default;
            return m_CachedCurves[index];
        }

        /// <summary>
        /// Evaluates the position and left normal with equal parameter spans per curve.
        /// The normal is zero where the derivative vanishes.
        /// </summary>
        public void Evaluate(float t, out float2 position, out float2 normal)
        {
            EnsureCurveCache();

            int curveCount = m_CachedCurves.Count;
            if (curveCount == 0)
            {
                position = float2.zero;
                normal = new float2(0, 1);
                return;
            }

            t = math.saturate(t);
            float totalT = t * curveCount;
            int index = (int)totalT;
            float localT = totalT - index;

            if (index >= curveCount)
            {
                index = curveCount - 1;
                localT = 1f;
            }

            var curve = m_CachedCurves[index];
            position = curve.Evaluate(localT);

            float2 tangent = curve.EvaluateDerivative(localT);
            float2 perp = new float2(-tangent.y, tangent.x);

            normal = math.normalizesafe(perp);
        }

        /// <summary>Estimates length using equal parameter steps per curve. The last resolution is cached.</summary>
        public float GetLength(int resolutionPerCurve = 10)
        {
            if (resolutionPerCurve < 1) resolutionPerCurve = 1;
            if (resolutionPerCurve > MaxResolution) resolutionPerCurve = MaxResolution;
            if (!m_IsLengthDirty && resolutionPerCurve == m_CachedLengthResolution) return m_CachedLength;

            EnsureCurveCache();
            double length = 0d;
            int count = m_CachedCurves.Count;
            double step = 1d / resolutionPerCurve;
            for (int i = 0; i < count; i++)
            {
                var curve = m_CachedCurves[i];
                float2 prevPos = curve.P0;
                for (int j = 1; j <= resolutionPerCurve; j++)
                {
                    float2 currentPos = curve.EvaluateAt(j * step);
                    double dx = (double)currentPos.x - prevPos.x;
                    double dy = (double)currentPos.y - prevPos.y;
                    length += Math.Sqrt(dx * dx + dy * dy);
                    prevPos = currentPos;
                }
            }
            m_CachedLength = (float)length;
            m_CachedLengthResolution = resolutionPerCurve;
            m_IsLengthDirty = false;

            return m_CachedLength;
        }

        /// <summary>
        /// Approximates the closest position on the cubic spline in local space.
        /// </summary>
        public Vector2 GetClosestPoint(Vector2 point, int resolution = 10, int iterations = 5)
        {
            return GetClosestPoint(point, out _, resolution, iterations);
        }

        /// <summary>
        /// Approximates the closest position and its parameter for Evaluate. Each curve spans an equal interval.
        /// </summary>
        public Vector2 GetClosestPoint(Vector2 point, out float normalizedT, int resolution = 10, int iterations = 5)
        {
            EnsureCurveCache();
            normalizedT = 0f;
            int curveCount = m_CachedCurves.Count;
            if (curveCount == 0 || !float.IsFinite(point.x) || !float.IsFinite(point.y)) return default;

            resolution = math.clamp(resolution, 1, MaxResolution);
            iterations = math.clamp(iterations, 0, 32);
            double bestDistanceSq = double.PositiveInfinity;
            float2 bestPosition = default;
            double step = 1d / resolution;

            for (int i = 0; i < curveCount; i++)
            {
                var curve = m_CachedCurves[i];
                if (i > 0 && BoundsDistanceSq(curve, point) >= bestDistanceSq) continue;

                // Refine each candidate independently. A shared endpoint can win the coarse
                // pass even when the nearest point lies just inside the following curve.
                double curveDistanceSq = double.PositiveInfinity;
                double t = 0d;
                float2 position = default;
                for (int s = 0; s <= resolution; s++)
                {
                    Consider(s * step);
                }

                double delta = step;
                for (int j = 0; j < iterations && curveDistanceSq > 0d; j++)
                {
                    delta *= 0.5d;
                    double center = t;
                    if (center >= delta) Consider(center - delta);
                    if (center + delta <= 1d) Consider(center + delta);
                }

                if (curveDistanceSq < bestDistanceSq)
                {
                    bestDistanceSq = curveDistanceSq;
                    bestPosition = position;
                    normalizedT = (float)((i + t) / curveCount);
                    if (bestDistanceSq == 0d) break;
                }

                void Consider(double parameter)
                {
                    float2 sample = curve.EvaluateAt(parameter);
                    double dx = (double)sample.x - point.x;
                    double dy = (double)sample.y - point.y;
                    double distanceSq = dx * dx + dy * dy;
                    if (distanceSq >= curveDistanceSq) return;
                    curveDistanceSq = distanceSq;
                    position = sample;
                    t = parameter;
                }
            }

            return bestPosition;
        }

        private static double BoundsDistanceSq(BezierCurve2D curve, Vector2 point)
        {
            float2 min = math.min(math.min(curve.P0, curve.P1), math.min(curve.P2, curve.P3));
            float2 max = math.max(math.max(curve.P0, curve.P1), math.max(curve.P2, curve.P3));
            double dx = (double)point.x - math.clamp(point.x, min.x, max.x);
            double dy = (double)point.y - math.clamp(point.y, min.y, max.y);
            return dx * dx + dy * dy;
        }

        private static bool IsFinite(BezierCurve2D curve)
        {
            return IsSafe(curve.P0)
                   && IsSafe(curve.P1)
                   && IsSafe(curve.P2)
                   && IsSafe(curve.P3);
        }

        private static bool IsSafe(float2 point)
        {
            return point.x >= -MaxSafeCoordinate && point.x <= MaxSafeCoordinate
                   && point.y >= -MaxSafeCoordinate && point.y <= MaxSafeCoordinate;
        }
    }
}
