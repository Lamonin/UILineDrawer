using System.Collections.Generic;
using System;
using Unity.Mathematics;

namespace Maro.UILineDrawer
{
    internal static class PolylineUtility
    {
        public static void CollapseDegeneratePoints(List<float2> points, float minSegmentLengthSq)
        {
            if (points.Count == 0)
            {
                return;
            }

            int writeIndex = 0;
            float2 previousPoint = default;

            for (int i = 0; i < points.Count; i++)
            {
                float2 point = points[i];
                if (!IsFinite(point))
                {
                    points.Clear();
                    return;
                }

                if (writeIndex > 0 && math.distancesq(previousPoint, point) <= minSegmentLengthSq)
                {
                    continue;
                }

                points[writeIndex] = point;
                previousPoint = point;
                writeIndex++;
            }

            if (writeIndex < points.Count)
            {
                points.RemoveRange(writeIndex, points.Count - writeIndex);
            }
        }

        public static float RebuildLengthCache(List<float2> points, List<float> cumulativeLengths)
        {
            cumulativeLengths.Clear();

            int count = points.Count;
            if (count == 0)
            {
                return 0f;
            }

            if (cumulativeLengths.Capacity < count)
            {
                cumulativeLengths.Capacity = count;
            }

            cumulativeLengths.Add(0f);

            double totalLength = 0d;
            for (int i = 1; i < count; i++)
            {
                float2 a = points[i - 1];
                float2 b = points[i];
                double dx = (double)b.x - a.x;
                double dy = (double)b.y - a.y;
                double segmentLength = Math.Sqrt((dx * dx) + (dy * dy));
                totalLength += segmentLength;

                if (!double.IsFinite(segmentLength)
                    || !double.IsFinite(totalLength)
                    || totalLength > float.MaxValue)
                {
                    cumulativeLengths.Clear();
                    return 0f;
                }

                cumulativeLengths.Add((float)totalLength);
            }

            return (float)totalLength;
        }

        public static bool TryGetClosestPointInDistanceRange(
            List<float2> points,
            List<float> cumulativeLengths,
            float2 point,
            float minSegmentLengthSq,
            float minDistance,
            float maxDistance,
            out float squaredDistance,
            out float distance
        )
        {
            squaredDistance = 0f;
            distance = 0f;

            if (points.Count < 2
                || cumulativeLengths.Count != points.Count
                || !IsFinite(point)
                || !math.isfinite(minDistance)
                || !math.isfinite(maxDistance)
                || minDistance > maxDistance)
            {
                return false;
            }

            float bestSqDist = float.MaxValue;
            float bestDistance = 0f;

            for (int i = 0; i < points.Count - 1; i++)
            {
                float2 a = points[i];
                float2 b = points[i + 1];
                float2 ab = b - a;
                float abLenSq = math.lengthsq(ab);
                float segmentStart = cumulativeLengths[i];
                float segmentEnd = cumulativeLengths[i + 1];
                float segmentLength = segmentEnd - segmentStart;
                if (!math.isfinite(abLenSq)
                    || abLenSq <= minSegmentLengthSq
                    || !math.isfinite(segmentLength)
                    || segmentLength <= 0f
                    || segmentEnd < minDistance
                    || segmentStart > maxDistance)
                {
                    continue;
                }

                float segmentT = math.saturate(math.dot(point - a, ab) / abLenSq);
                float projectedDistance = segmentStart + (segmentLength * segmentT);
                if (projectedDistance < minDistance || projectedDistance > maxDistance)
                {
                    continue;
                }

                float2 projectedPoint = a + (ab * segmentT);
                float sqDist = math.distancesq(point, projectedPoint);
                if (!math.isfinite(sqDist) || sqDist >= bestSqDist)
                {
                    continue;
                }

                bestSqDist = sqDist;
                bestDistance = projectedDistance;
            }

            if (bestSqDist == float.MaxValue)
            {
                return false;
            }

            squaredDistance = bestSqDist;
            distance = bestDistance;
            return true;
        }

        public static bool TryEvaluateDistance(
            List<float2> points,
            List<float> cumulativeLengths,
            float distance,
            float minSegmentLengthSq,
            out float2 position,
            out float2 normal
        )
        {
            position = default;
            normal = new float2(0f, 1f);

            if (points.Count < 2
                || cumulativeLengths.Count != points.Count
                || !math.isfinite(distance))
            {
                return false;
            }

            float totalLength = cumulativeLengths[cumulativeLengths.Count - 1];
            distance = math.clamp(distance, 0f, totalLength);

            for (int i = 0; i < points.Count - 1; i++)
            {
                float segmentStart = cumulativeLengths[i];
                float segmentEnd = cumulativeLengths[i + 1];
                if (distance > segmentEnd && i < points.Count - 2)
                {
                    continue;
                }

                float2 delta = points[i + 1] - points[i];
                float lenSq = math.lengthsq(delta);
                float segmentLength = segmentEnd - segmentStart;
                if (!math.isfinite(lenSq) || lenSq <= minSegmentLengthSq || segmentLength <= 0f)
                {
                    continue;
                }

                float t = math.saturate((distance - segmentStart) / segmentLength);
                position = points[i] + (delta * t);
                normal = math.normalizesafe(new float2(-delta.y, delta.x), new float2(0f, 1f));
                return IsFinite(position) && IsFinite(normal);
            }

            return false;
        }

        public static bool TryCalculatePaddedBounds(
            List<float2> points,
            float padding,
            float minSize,
            out float2 min,
            out float2 max
        )
        {
            min = default;
            max = default;

            if (points.Count == 0)
            {
                return false;
            }

            if (!math.isfinite(padding) || padding < 0f || !math.isfinite(minSize) || minSize < 0f)
            {
                return false;
            }

            double minX = double.PositiveInfinity;
            double minY = double.PositiveInfinity;
            double maxX = double.NegativeInfinity;
            double maxY = double.NegativeInfinity;

            for (int i = 0; i < points.Count; i++)
            {
                float2 point = points[i];
                if (!IsFinite(point))
                {
                    return false;
                }

                minX = Math.Min(minX, point.x);
                minY = Math.Min(minY, point.y);
                maxX = Math.Max(maxX, point.x);
                maxY = Math.Max(maxY, point.y);
            }

            minX -= padding;
            minY -= padding;
            maxX += padding;
            maxY += padding;

            double sizeX = Math.Max(maxX - minX, minSize);
            double sizeY = Math.Max(maxY - minY, minSize);
            maxX = minX + sizeX;
            maxY = minY + sizeY;

            if (!IsFiniteFloat(minX)
                || !IsFiniteFloat(minY)
                || !IsFiniteFloat(maxX)
                || !IsFiniteFloat(maxY))
            {
                return false;
            }

            min = new float2((float)minX, (float)minY);
            max = new float2((float)maxX, (float)maxY);
            return true;
        }

        private static bool IsFinite(float2 point)
        {
            return math.all(math.isfinite(point));
        }

        private static bool IsFiniteFloat(double value)
        {
            return double.IsFinite(value) && value >= -float.MaxValue && value <= float.MaxValue;
        }
    }

    /// <summary>
    /// Reusable flattened geometry shared by mesh, bounds, arc-length queries, and raycasts.
    /// </summary>
    internal sealed class SplinePolylineCache
    {
        public readonly List<float2> Points = new List<float2>();
        public readonly List<float> CumulativeLengths = new List<float>();
        private readonly List<float> _uniformArcLengthLookup = new List<float>();

        public float TotalLength { get; private set; }
        public bool IsClosed { get; private set; }
        public int Revision { get; private set; }

        public bool IsValid => Points.Count >= 2
                               && CumulativeLengths.Count == Points.Count
                               && TotalLength > 0f;

        public void Rebuild(
            Spline2D spline,
            LineSamplingMode samplingMode,
            int subdivisions,
            int uniformSegmentsPerCurve,
            UniformDistribution uniformDistribution,
            float minSegmentLengthSq)
        {
            if (samplingMode == LineSamplingMode.Uniform)
            {
                BezierUtility.GenerateUniformSplinePoints(
                    spline,
                    Points,
                    _uniformArcLengthLookup,
                    uniformSegmentsPerCurve,
                    uniformDistribution
                );
            }
            else
            {
                BezierUtility.GenerateOptimizedSplinePoints(spline, Points, subdivisions);
                PolylineUtility.CollapseDegeneratePoints(Points, minSegmentLengthSq);
            }

            TotalLength = PolylineUtility.RebuildLengthCache(Points, CumulativeLengths);
            IsClosed = spline.Closed
                       && Points.Count >= 3
                       && math.distancesq(Points[0], Points[Points.Count - 1]) <= minSegmentLengthSq;

            if (!IsValid)
            {
                Points.Clear();
                CumulativeLengths.Clear();
                TotalLength = 0f;
                IsClosed = false;
            }

            Revision++;
        }
    }
}
