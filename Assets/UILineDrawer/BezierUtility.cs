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
        private const int MinUniformLookupSegments = 16;
        private const int MaxUniformLookupSegments = 1024;
        private const int UniformLookupMultiplier = 4;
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

        /// <summary>
        /// Populates the provided buffer with a fixed number of segments for every Bezier curve.
        /// </summary>
        internal static void GenerateUniformSplinePoints(
            Spline2D spline,
            List<float2> buffer,
            List<float> arcLengthLookup,
            int segmentsPerCurve,
            UniformDistribution distribution)
        {
            buffer.Clear();
            arcLengthLookup.Clear();

            int curveCount = spline.GetCurveCount();
            if (curveCount == 0 || curveCount >= MaxPolylinePoints) return;

            segmentsPerCurve = math.max(1, segmentsPerCurve);
            int budgetedSegmentsPerCurve = math.max(1, (MaxPolylinePoints - 1) / curveCount);
            int effectiveSegmentsPerCurve = math.min(segmentsPerCurve, budgetedSegmentsPerCurve);
            int outputPointCount = (curveCount * effectiveSegmentsPerCurve) + 1;
            if (buffer.Capacity < outputPointCount)
            {
                buffer.Capacity = outputPointCount;
            }

            if (distribution == UniformDistribution.ArcLength)
            {
                GenerateArcLengthUniformSplinePoints(
                    spline,
                    buffer,
                    arcLengthLookup,
                    curveCount,
                    effectiveSegmentsPerCurve
                );
                return;
            }

            GenerateParametricUniformSplinePoints(
                spline,
                buffer,
                curveCount,
                effectiveSegmentsPerCurve
            );
        }

        private static void GenerateParametricUniformSplinePoints(
            Spline2D spline,
            List<float2> buffer,
            int curveCount,
            int segmentsPerCurve)
        {
            for (int curveIndex = 0; curveIndex < curveCount; curveIndex++)
            {
                BezierCurve2D curve = spline.GetCurve(curveIndex);
                if (curveIndex == 0)
                {
                    if (!IsFinite(curve.P0))
                    {
                        buffer.Clear();
                        return;
                    }

                    buffer.Add(curve.P0);
                }

                var sampler = new CubicForwardDifference(curve, segmentsPerCurve);
                for (int segmentIndex = 1; segmentIndex <= segmentsPerCurve; segmentIndex++)
                {
                    float2 sample = sampler.Advance();
                    if (segmentIndex == segmentsPerCurve)
                    {
                        sample = curve.P3;
                    }

                    if (!IsFinite(sample))
                    {
                        buffer.Clear();
                        return;
                    }

                    buffer.Add(sample);
                }
            }
        }

        private static void GenerateArcLengthUniformSplinePoints(
            Spline2D spline,
            List<float2> buffer,
            List<float> arcLengthLookup,
            int curveCount,
            int segmentsPerCurve)
        {
            int lookupSegments = CalculateUniformLookupSegments(segmentsPerCurve);
            int lookupPointCount = lookupSegments + 1;
            if (arcLengthLookup.Capacity < lookupPointCount)
            {
                arcLengthLookup.Capacity = lookupPointCount;
            }

            for (int curveIndex = 0; curveIndex < curveCount; curveIndex++)
            {
                BezierCurve2D curve = spline.GetCurve(curveIndex);
                if (curveIndex == 0)
                {
                    if (!IsFinite(curve.P0))
                    {
                        buffer.Clear();
                        return;
                    }

                    buffer.Add(curve.P0);
                }

                arcLengthLookup.Clear();
                arcLengthLookup.Add(0f);

                double cumulativeLength = 0d;
                float2 previous = curve.P0;
                var sampler = new CubicForwardDifference(curve, lookupSegments);
                for (int lookupIndex = 1; lookupIndex <= lookupSegments; lookupIndex++)
                {
                    float2 current = sampler.Advance();
                    if (lookupIndex == lookupSegments)
                    {
                        current = curve.P3;
                    }

                    double segmentLength = math.distance(previous, current);
                    cumulativeLength += segmentLength;
                    if (!double.IsFinite(cumulativeLength) || cumulativeLength > float.MaxValue)
                    {
                        buffer.Clear();
                        arcLengthLookup.Clear();
                        return;
                    }

                    arcLengthLookup.Add((float)cumulativeLength);
                    previous = current;
                }

                float curveLength = arcLengthLookup[lookupSegments];
                int upperLookupIndex = 1;
                for (int segmentIndex = 1; segmentIndex <= segmentsPerCurve; segmentIndex++)
                {
                    if (segmentIndex == segmentsPerCurve)
                    {
                        buffer.Add(curve.P3);
                        continue;
                    }

                    float uniformT = segmentIndex / (float)segmentsPerCurve;
                    float sampleT = uniformT;
                    if (curveLength > 0f)
                    {
                        float targetLength = curveLength * uniformT;
                        while (upperLookupIndex < lookupSegments
                               && arcLengthLookup[upperLookupIndex] < targetLength)
                        {
                            upperLookupIndex++;
                        }

                        int lowerLookupIndex = upperLookupIndex - 1;
                        float lowerLength = arcLengthLookup[lowerLookupIndex];
                        float upperLength = arcLengthLookup[upperLookupIndex];
                        float intervalLength = upperLength - lowerLength;
                        float intervalT = intervalLength > 0f
                            ? math.saturate((targetLength - lowerLength) / intervalLength)
                            : 0f;
                        sampleT = (lowerLookupIndex + intervalT) / lookupSegments;
                    }

                    float2 sample = sampler.Evaluate(sampleT);
                    if (!IsFinite(sample))
                    {
                        buffer.Clear();
                        arcLengthLookup.Clear();
                        return;
                    }

                    buffer.Add(sample);
                }
            }
        }

        private static int CalculateUniformLookupSegments(int segmentsPerCurve)
        {
            long scaledSegments = (long)segmentsPerCurve * UniformLookupMultiplier;
            return (int)Math.Min(
                MaxUniformLookupSegments,
                Math.Max(MinUniformLookupSegments, scaledSegments)
            );
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool IsFinite(float2 point)
        {
            return math.all(math.isfinite(point));
        }

        private struct CubicForwardDifference
        {
            private readonly float2 _origin;
            private readonly float2 _coefficientA;
            private readonly float2 _coefficientB;
            private readonly float2 _coefficientC;
            private float2 _current;
            private float2 _firstDifference;
            private float2 _secondDifference;
            private readonly float2 _thirdDifference;

            public CubicForwardDifference(BezierCurve2D curve, int segments)
            {
                _origin = curve.P0;
                _coefficientA = -curve.P0 + (3f * curve.P1) - (3f * curve.P2) + curve.P3;
                _coefficientB = (3f * curve.P0) - (6f * curve.P1) + (3f * curve.P2);
                _coefficientC = 3f * (curve.P1 - curve.P0);

                float step = 1f / segments;
                float stepSquared = step * step;
                float stepCubed = stepSquared * step;
                _current = curve.P0;
                _firstDifference = (_coefficientA * stepCubed)
                                   + (_coefficientB * stepSquared)
                                   + (_coefficientC * step);
                _secondDifference = (6f * _coefficientA * stepCubed)
                                    + (2f * _coefficientB * stepSquared);
                _thirdDifference = 6f * _coefficientA * stepCubed;
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public float2 Advance()
            {
                _current += _firstDifference;
                _firstDifference += _secondDifference;
                _secondDifference += _thirdDifference;
                return _current;
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public float2 Evaluate(float t)
            {
                t = math.saturate(t);
                return (((_coefficientA * t) + _coefficientB) * t + _coefficientC) * t + _origin;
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
