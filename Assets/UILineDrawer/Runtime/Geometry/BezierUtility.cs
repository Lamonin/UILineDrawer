using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Unity.Mathematics;

namespace Maro.UILineDrawer
{
    /// <summary>Samples cubic splines into reusable point buffers.</summary>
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

                if (i == 0) buffer.Add(curve.P0);
                Flatten(buffer, curve.P0, curve.P1, curve.P2, curve.P3, toleranceSq, 0, maxDepth);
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
            double step = 1d / segmentsPerCurve;
            for (int curveIndex = 0; curveIndex < curveCount; curveIndex++)
            {
                BezierCurve2D curve = spline.GetCurve(curveIndex);
                if (curveIndex == 0) buffer.Add(curve.P0);
                for (int i = 1; i < segmentsPerCurve; i++)
                {
                    buffer.Add(curve.EvaluateAt(i * step));
                }

                buffer.Add(curve.P3);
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
                if (curveIndex == 0) buffer.Add(curve.P0);
                if (segmentsPerCurve == 1)
                {
                    buffer.Add(curve.P3);
                    continue;
                }

                arcLengthLookup.Clear();
                arcLengthLookup.Add(0f);

                double cumulativeLength = 0d;
                float2 previous = curve.P0;
                double step = 1d / lookupSegments;
                for (int lookupIndex = 1; lookupIndex <= lookupSegments; lookupIndex++)
                {
                    float2 current = curve.EvaluateAt(lookupIndex * step);
                    double dx = (double)current.x - previous.x;
                    double dy = (double)current.y - previous.y;
                    cumulativeLength += Math.Sqrt(dx * dx + dy * dy);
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

                    buffer.Add(curve.EvaluateAt(sampleT));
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
        private static float2 Midpoint(float2 a, float2 b)
        {
            return new float2((a.x + b.x) * 0.5f, (a.y + b.y) * 0.5f);
        }

        private static void Flatten(
            List<float2> points, float2 p0, float2 p1, float2 p2, float2 p3,
            float toleranceSq, int depth, int maxDepth)
        {
            if (depth >= maxDepth)
            {
                points.Add(p3);
                return;
            }

            float dx = p3.x - p0.x;
            float dy = p3.y - p0.y;
            float lenSq = dx * dx + dy * dy;
            bool isFlat;
            if (lenSq < MinChordLengthSq)
            {
                // A loop may also cross its start at t = 0.5. Sample both halves before collapsing it.
                bool coincident = lenSq == 0f && (!p1.Equals(p0) || !p2.Equals(p0));
                isFlat = (!coincident || depth >= 2)
                         && math.distancesq(p1, p0) <= toleranceSq
                         && math.distancesq(p2, p0) <= toleranceSq;
            }
            else
            {
                float d1Cross = (p1.x - p0.x) * dy - (p1.y - p0.y) * dx;
                float d2Cross = (p2.x - p0.x) * dy - (p2.y - p0.y) * dx;
                float maxCrossSq = toleranceSq * lenSq;
                isFlat = d1Cross * d1Cross <= maxCrossSq
                         && d2Cross * d2Cross <= maxCrossSq
                         && ControlsAreMonotonicAlongDominantAxis(p0, p1, p2, p3, dx, dy);
            }

            if (isFlat)
            {
                points.Add(p3);
                return;
            }

            float2 p01 = Midpoint(p0, p1);
            float2 p12 = Midpoint(p1, p2);
            float2 p23 = Midpoint(p2, p3);
            float2 p012 = Midpoint(p01, p12);
            float2 p123 = Midpoint(p12, p23);
            float2 midpoint = Midpoint(p012, p123);

            Flatten(points, p0, p01, p012, midpoint, toleranceSq, depth + 1, maxDepth);
            Flatten(points, midpoint, p123, p23, p3, toleranceSq, depth + 1, maxDepth);
        }

        private static int CalculateBudgetedMaxDepth(int curveCount)
        {
            // A depth of d can emit 2^d segments per curve. Reserve one point for the start.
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
        private static bool ControlsAreMonotonicAlongDominantAxis(
            float2 p0, float2 p1, float2 p2, float2 p3, float dx, float dy)
        {
            if (math.abs(dx) >= math.abs(dy))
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
