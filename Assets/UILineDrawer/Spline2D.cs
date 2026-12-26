using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace Maro.UILineDrawer
{
    /// <summary>
    /// A high-performance 2D Spline container using Unity.Mathematics.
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

        internal event Action Changed;
        internal List<BezierKnot2D> Knots => m_Knots;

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

        public Spline2D()
        {
            m_Knots = new List<BezierKnot2D>();
            m_CachedCurves = new List<BezierCurve2D>();
            m_IsDirty = true;
        }

        public int Count => m_Knots.Count;

        public BezierKnot2D this[int index]
        {
            get => m_Knots[index];
            set
            {
                m_Knots[index] = value;
                SetDirty();
            }
        }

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

        public void Add(BezierKnot2D knot)
        {
            m_Knots.Add(knot);
            SetDirty();
        }

        public void Update(int index, BezierKnot2D newKnot)
        {
            m_Knots[index] = newKnot;
            SetDirty();
        }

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

        private void SetDirty()
        {
            MarkCachesDirty();
            Changed?.Invoke();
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
            if (math.lengthsq(tangent) <= 1e-12f) return tangent;

            float angle = NormalizeAngleDeg(rotationDeg);
            if (math.abs(angle) <= 1e-5f) return tangent;

            float radians = math.radians(angle);
            math.sincos(radians, out float sin, out float cos);
            return new float2(
                (cos * tangent.x) - (sin * tangent.y),
                (sin * tangent.x) + (cos * tangent.y)
            );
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
                int nextIndex = (i + 1) % knotCount;

                var startKnot = m_Knots[i];
                var endKnot = m_Knots[nextIndex];

                if (!float.IsFinite(startKnot.Rotation) || !float.IsFinite(endKnot.Rotation))
                {
                    m_CachedCurves.Clear();
                    m_IsDirty = false;
                    return;
                }

                float2 tOut = RotateTangent(startKnot.TangentOut, startKnot.Rotation);
                float2 tIn = RotateTangent(endKnot.TangentIn, endKnot.Rotation);

                var curve = new BezierCurve2D(
                    startKnot.Position,
                    startKnot.Position + tOut,
                    endKnot.Position + tIn,
                    endKnot.Position
                );

                if (!IsFinite(curve))
                {
                    m_CachedCurves.Clear();
                    m_IsDirty = false;
                    return;
                }

                m_CachedCurves.Add(curve);
            }

            m_IsDirty = false;
        }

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
        /// Evaluates the spline at a normalized position t (0.0 to 1.0).
        /// Returns both the position and the 2D normal vector at that point.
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

            // Map global t to curve index and local t
            t = math.saturate(t);
            float totalT = t * curveCount;
            int index = (int)totalT;
            float localT = totalT - index;

            // Handle end of spline edge case
            if (index >= curveCount)
            {
                index = curveCount - 1;
                localT = 1f;
            }

            var curve = m_CachedCurves[index];
            position = curve.Evaluate(localT);

            // Calculate tangent, then rotate 90 degrees for normal (-y, x)
            float2 tangent = curve.EvaluateDerivative(localT);
            float2 perp = new float2(-tangent.y, tangent.x);

            // NormalizeSafe handles zero-length tangents gracefully
            normal = math.normalizesafe(perp);
        }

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
        /// Finds the closest point on the spline to the specified target position.
        /// </summary>
        public Vector2 GetClosestPoint(Vector2 point, int resolution = 10, int iterations = 5)
        {
            return GetClosestPoint(point, out _, resolution, iterations);
        }

        /// <summary>
        /// Finds the closest point on the spline to the specified target position and returns the position and normalized global t value via out parameters.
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
            return math.all(math.isfinite(point))
                   && math.cmax(math.abs(point)) <= MaxSafeCoordinate;
        }
    }
}
