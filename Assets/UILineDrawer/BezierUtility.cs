using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Unity.Mathematics;

namespace Maro.UILineDrawer
{
    public static class BezierUtility
    {
        private const int MaxRecursionDepth = 16;
        private const float BaseTolerance = 2f;
        private const float MinChordLengthSq = 1e-6f;
        internal const int MaxPolylinePoints = 32000;

        /// <summary>
        /// Populates the provided buffer with points representing the flattened spline.
        /// </summary>
        public static void GenerateOptimizedSplinePoints(Spline2D spline, List<float2> buffer, int subdivisions = 1)
        {
            buffer.Clear();

            int curveCount = spline.GetCurveCount();
            if (curveCount == 0 || curveCount >= MaxPolylinePoints) return;

            int quality = math.max(1, subdivisions);
            long estimatedPointCount = (long)curveCount * quality * 8L;
            int estimatedPoints = (int)Math.Min(MaxPolylinePoints, Math.Max(2L, estimatedPointCount));
            if (buffer.Capacity < estimatedPoints)
            {
                buffer.Capacity = estimatedPoints;
            }

            float tolerance = BaseTolerance / quality;
            float toleranceSq = tolerance * tolerance;
            int maxDepth = CalculateBudgetedMaxDepth(curveCount);

            for (int i = 0; i < curveCount && buffer.Count < MaxPolylinePoints; i++)
            {
                var curve = spline.GetCurve(i);

                // Add the very first point of the spline
                if (i == 0) buffer.Add(curve.P0);

                if (CanUseMonotonicFastPath(curve.P0, curve.P1, curve.P2, curve.P3))
                {
                    RecursiveBezierFlatnessCheck(
                        buffer, curve.P0, curve.P1, curve.P2, curve.P3, toleranceSq, 0, maxDepth
                    );
                }
                else
                {
                    RecursiveBezierFlatnessCheckWithSegmentCheck(
                        buffer, curve.P0, curve.P1, curve.P2, curve.P3, toleranceSq, 0, maxDepth
                    );
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void RecursiveBezierFlatnessCheck(
            List<float2> points,
            float2 p0, float2 p1, float2 p2, float2 p3,
            float toleranceSq, int depth, int maxDepth)
        {
            if (depth >= maxDepth)
            {
                points.Add(p3);
                return;
            }

            // Flatness Test (Distance of Control Points from Chord)
            float2 v03 = p3 - p0;

            // 2D Cross product magnitude (Area of triangle * 2)
            // (p1 - p0) cross (p3 - p0)
            float d1Cross = math.abs((p1.x - p0.x) * v03.y - (p1.y - p0.y) * v03.x);
            float d2Cross = math.abs((p2.x - p0.x) * v03.y - (p2.y - p0.y) * v03.x);

            float lenSq03 = math.lengthsq(v03);

            if (lenSq03 < MinChordLengthSq)
            {
                if (math.distancesq(p1, p0) <= toleranceSq && math.distancesq(p2, p0) <= toleranceSq)
                {
                    points.Add(p3);
                    return;
                }
            }
            else
            {
                float d1CrossSq = d1Cross * d1Cross;
                float d2CrossSq = d2Cross * d2Cross;
                float maxCrossSq = toleranceSq * lenSq03;

                if (d1CrossSq <= maxCrossSq && d2CrossSq <= maxCrossSq)
                {
                    points.Add(p3);
                    return;
                }
            }

            // De Casteljau subdivision
            float2 p01 = (p0 + p1) * 0.5f;
            float2 p12 = (p1 + p2) * 0.5f;
            float2 p23 = (p2 + p3) * 0.5f;
            float2 p012 = (p01 + p12) * 0.5f;
            float2 p123 = (p12 + p23) * 0.5f;
            float2 p0123 = (p012 + p123) * 0.5f;

            RecursiveBezierFlatnessCheck(points, p0, p01, p012, p0123, toleranceSq, depth + 1, maxDepth);
            RecursiveBezierFlatnessCheck(points, p0123, p123, p23, p3, toleranceSq, depth + 1, maxDepth);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void RecursiveBezierFlatnessCheckWithSegmentCheck(
            List<float2> points,
            float2 p0, float2 p1, float2 p2, float2 p3,
            float toleranceSq, int depth, int maxDepth)
        {
            if (depth >= maxDepth)
            {
                points.Add(p3);
                return;
            }

            float2 chord = p3 - p0;
            float lenSq = math.lengthsq(chord);
            bool isFlat;

            if (lenSq < MinChordLengthSq)
            {
                isFlat = math.distancesq(p1, p0) <= toleranceSq
                         && math.distancesq(p2, p0) <= toleranceSq;
            }
            else
            {
                float d1Cross = math.abs((p1.x - p0.x) * chord.y - (p1.y - p0.y) * chord.x);
                float d2Cross = math.abs((p2.x - p0.x) * chord.y - (p2.y - p0.y) * chord.x);
                float maxCrossSq = toleranceSq * lenSq;
                isFlat = d1Cross * d1Cross <= maxCrossSq
                         && d2Cross * d2Cross <= maxCrossSq
                         && ControlsAreMonotonicAlongDominantAxis(p0, p1, p2, p3, chord);
            }

            if (isFlat)
            {
                points.Add(p3);
                return;
            }

            float2 p01 = (p0 + p1) * 0.5f;
            float2 p12 = (p1 + p2) * 0.5f;
            float2 p23 = (p2 + p3) * 0.5f;
            float2 p012 = (p01 + p12) * 0.5f;
            float2 p123 = (p12 + p23) * 0.5f;
            float2 midpoint = (p012 + p123) * 0.5f;

            RecursiveBezierFlatnessCheckWithSegmentCheck(
                points, p0, p01, p012, midpoint, toleranceSq, depth + 1, maxDepth
            );
            RecursiveBezierFlatnessCheckWithSegmentCheck(
                points, midpoint, p123, p23, p3, toleranceSq, depth + 1, maxDepth
            );
        }

        private static int CalculateBudgetedMaxDepth(int curveCount)
        {
            int maxLeavesPerCurve = math.max(1, (MaxPolylinePoints - 1) / curveCount);
            int maxDepth = 0;

            if (maxLeavesPerCurve >= 1 << 8)
            {
                maxLeavesPerCurve >>= 8;
                maxDepth += 8;
            }

            if (maxLeavesPerCurve >= 1 << 4)
            {
                maxLeavesPerCurve >>= 4;
                maxDepth += 4;
            }

            if (maxLeavesPerCurve >= 1 << 2)
            {
                maxLeavesPerCurve >>= 2;
                maxDepth += 2;
            }

            if (maxLeavesPerCurve >= 1 << 1)
            {
                maxDepth++;
            }

            return math.min(maxDepth, MaxRecursionDepth);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool CanUseMonotonicFastPath(float2 p0, float2 p1, float2 p2, float2 p3)
        {
            float2 chord = p3 - p0;
            return (chord.x != 0f || chord.y != 0f)
                   && ControlsAreMonotonicAlongDominantAxis(p0, p1, p2, p3, chord);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool ControlsAreMonotonicAlongDominantAxis(
            float2 p0, float2 p1, float2 p2, float2 p3, float2 chord)
        {
            if (math.abs(chord.x) >= math.abs(chord.y))
            {
                return p0.x <= p3.x
                    ? p0.x <= p1.x && p1.x <= p2.x && p2.x <= p3.x
                    : p0.x >= p1.x && p1.x >= p2.x && p2.x >= p3.x;
            }

            return p0.y <= p3.y
                ? p0.y <= p1.y && p1.y <= p2.y && p2.y <= p3.y
                : p0.y >= p1.y && p1.y >= p2.y && p2.y >= p3.y;
        }
    }
}
