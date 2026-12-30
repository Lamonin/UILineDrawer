using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace Maro.UILineDrawer
{
    internal static class PolylineUtility
    {
        // Find the first segment ending at or beyond this distance, including the incoming
        // segment at a shared knot. Uniform sampling may have several equal lengths.
        private static int FindSegment(List<float> lengths, float distance)
        {
            int low = 1;
            int high = lengths.Count - 1;
            while (low < high)
            {
                int middle = (low + high) >> 1;
                if (lengths[middle] < distance) low = middle + 1;
                else high = middle;
            }

            return low - 1;
        }

        /// <summary>Tests the eligible segments of a valid sampled path against a local hit radius.</summary>
        public static bool HitTest(
            List<float2> points, List<float> lengths, float2 point,
            float minDistance, float maxDistance, float radius)
        {
            int first = minDistance > 0f ? FindSegment(lengths, minDistance) : 0;
            int last = points.Count - 1;
            if (maxDistance < lengths[last]) last = FindSegment(lengths, maxDistance) + 1;

            float left = point.x - radius;
            float right = point.x + radius;
            float bottom = point.y - radius;
            float top = point.y + radius;
            float2 end = points[first];

            for (int i = first; i < last; i++)
            {
                float2 start = end;
                end = points[i + 1];
                if ((start.x < left && end.x < left) || (start.x > right && end.x > right)
                    || (start.y < bottom && end.y < bottom) || (start.y > top && end.y > top))
                {
                    continue;
                }

                float dx = end.x - start.x;
                float dy = end.y - start.y;
                float lengthSq = dx * dx + dy * dy;
                if (lengthSq <= 0f) continue;

                float x = point.x - start.x;
                float y = point.y - start.y;
                float t = (x * dx + y * dy) / lengthSq;
                // Clamping every projection creates a round hit cap at every sample.
                // Keep caps only at real endpoints and on the outside of corners.
                if (t < 0f && minDistance > 0f && i > 0)
                {
                    int previous = i - 1;
                    while (previous > 0 && points[previous].Equals(start)) previous--;
                    if (math.dot(point - start, start - points[previous]) < 0f) continue;
                }
                if (t > 1f && maxDistance < lengths[points.Count - 1] && i + 2 < points.Count)
                {
                    int next = i + 2;
                    while (next < points.Count && points[next].Equals(end)) next++;
                    if (next < points.Count && math.dot(point - end, points[next] - end) > 0f) continue;
                }

                t = math.saturate(t);
                float distance = math.lerp(lengths[i], lengths[i + 1], t);
                if (distance < minDistance || distance > maxDistance) continue;

                x -= dx * t;
                y -= dy * t;
                if (x * x + y * y <= radius * radius) return true;
            }

            return false;
        }

        /// <summary>Samples a position and left normal at a clamped distance along a polyline.</summary>
        public static bool TryEvaluateDistance(
            List<float2> points,
            List<float> cumulativeLengths,
            float distance,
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

            int first = FindSegment(cumulativeLengths, distance);
            for (int i = first; i < points.Count - 1; i++)
            {
                float segmentStart = cumulativeLengths[i];
                float segmentEnd = cumulativeLengths[i + 1];

                float2 delta = points[i + 1] - points[i];
                float lenSq = math.lengthsq(delta);
                float segmentLength = segmentEnd - segmentStart;
                if (!math.isfinite(lenSq) || lenSq <= 0f || segmentLength <= 0f)
                {
                    continue;
                }

                float t = math.saturate((distance - segmentStart) / segmentLength);
                position = points[i] + (delta * t);
                normal = new float2(-delta.y, delta.x) * math.rsqrt(lenSq);
                return IsFinite(position) && IsFinite(normal);
            }

            return false;
        }

        private static bool IsFinite(float2 point)
        {
            return math.all(math.isfinite(point));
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

        public float2 Min { get; private set; }
        public float2 Max { get; private set; }
        public float TotalLength { get; private set; }
        public bool IsClosed { get; private set; }
        public int Revision { get; private set; }

        public bool IsValid => Points.Count >= 2
                               && CumulativeLengths.Count == Points.Count
                               && TotalLength > 0f;

        /// <summary>Projects onto the closest nonzero segment. Ties keep the earliest distance.</summary>
        public bool TryGetClosestPoint(Vector2 point, out Vector2 position, out float distance)
        {
            position = default;
            distance = 0f;
            if (!float.IsFinite(point.x) || !float.IsFinite(point.y)) return false;

            double best = double.PositiveInfinity;
            for (int i = 1; i < Points.Count; i++)
            {
                float2 a = Points[i - 1];
                float2 b = Points[i];
                double dx = (double)b.x - a.x;
                double dy = (double)b.y - a.y;
                double lengthSq = dx * dx + dy * dy;
                if (lengthSq == 0d) continue;

                double x = (double)point.x - a.x;
                double y = (double)point.y - a.y;
                double t = math.saturate((x * dx + y * dy) / lengthSq);
                x -= dx * t;
                y -= dy * t;
                double squared = x * x + y * y;
                if (squared >= best) continue;

                best = squared;
                position = new Vector2((float)(a.x + dx * t), (float)(a.y + dy * t));
                distance = math.lerp(CumulativeLengths[i - 1], CumulativeLengths[i], (float)t);
                if (best == 0d) break;
            }
            return double.IsFinite(best);
        }

        /// <summary>Refreshes samples, lengths and bounds as a single cache revision.</summary>
        public void Rebuild(
            Spline2D spline,
            LineSamplingMode samplingMode,
            int subdivisions,
            int uniformSegmentsPerCurve,
            UniformDistribution uniformDistribution)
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
            }

            TotalLength = RebuildLengthsAndBounds(samplingMode == LineSamplingMode.Adaptive);
            IsClosed = spline.Closed && Points.Count >= 3 && Points[0].Equals(Points[Points.Count - 1]);

            if (!IsValid)
            {
                Points.Clear();
                CumulativeLengths.Clear();
                TotalLength = 0f;
                IsClosed = false;
            }

            Revision++;
        }

        private float RebuildLengthsAndBounds(bool collapseDuplicates)
        {
            CumulativeLengths.Clear();
            if (Points.Count < 2) return 0f;
            if (CumulativeLengths.Capacity < Points.Count) CumulativeLengths.Capacity = Points.Count;

            float2 previous = Points[0];
            float2 min = previous;
            float2 max = previous;
            CumulativeLengths.Add(0f);
            double length = 0d;

            // Spline2D has already checked the control points against its coordinate limit.
            for (int i = 1; i < Points.Count; i++)
            {
                float2 point = Points[i];
                if (collapseDuplicates && point.Equals(previous)) continue;

                double dx = (double)point.x - previous.x;
                double dy = (double)point.y - previous.y;
                length += Math.Sqrt(dx * dx + dy * dy);
                if (i != CumulativeLengths.Count) Points[CumulativeLengths.Count] = point;
                CumulativeLengths.Add((float)length);
                if (point.x < min.x) min.x = point.x;
                if (point.y < min.y) min.y = point.y;
                if (point.x > max.x) max.x = point.x;
                if (point.y > max.y) max.y = point.y;
                previous = point;
            }

            if (Points.Count > CumulativeLengths.Count)
            {
                Points.RemoveRange(CumulativeLengths.Count, Points.Count - CumulativeLengths.Count);
            }

            Min = min;
            Max = max;
            return (float)length;
        }
    }
}
