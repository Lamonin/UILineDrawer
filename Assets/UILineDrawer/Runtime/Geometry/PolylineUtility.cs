using System.Collections.Generic;
using Unity.Mathematics;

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
            float minDistance, float maxDistance, float radius, ref int lastHit)
        {
            int first = minDistance > 0f ? FindSegment(lengths, minDistance) : 0;
            int last = points.Count - 1;
            if (maxDistance < lengths[last]) last = FindSegment(lengths, maxDistance) + 1;

            float left = point.x - radius;
            float right = point.x + radius;
            float bottom = point.y - radius;
            float top = point.y + radius;
            // A pointer often stays on the same segment. Recheck it against the current
            // radius and exclusions, then fall back to the full eligible range.
            if (lastHit > first && lastHit < last && Hits(lastHit, points[lastHit], points[lastHit + 1]))
                return true;

            float2 end = points[first];
            for (int i = first; i < last; i++)
            {
                float2 start = end;
                end = points[i + 1];
                if ((start.x < left && end.x < left) || (start.x > right && end.x > right)
                    || (start.y < bottom && end.y < bottom) || (start.y > top && end.y > top))
                    continue;

                if (!Hits(i, start, end)) continue;
                lastHit = i;
                return true;
            }
            return false;

            bool Hits(int i, float2 start, float2 endPoint)
            {
                float dx = endPoint.x - start.x;
                float dy = endPoint.y - start.y;
                float lengthSq = dx * dx + dy * dy;
                if (lengthSq <= 0f) return false;

                float x = point.x - start.x;
                float y = point.y - start.y;
                float t = (x * dx + y * dy) / lengthSq;
                // Clamping every projection creates a round hit cap at every sample.
                // Keep caps only at real endpoints and on the outside of corners.
                if (t < 0f && minDistance > 0f && i > 0)
                {
                    int previous = i - 1;
                    while (previous > 0 && points[previous].Equals(start)) previous--;
                    if (math.dot(point - start, start - points[previous]) < 0f) return false;
                }
                if (t > 1f && maxDistance < lengths[points.Count - 1] && i + 2 < points.Count)
                {
                    int next = i + 2;
                    while (next < points.Count && points[next].Equals(endPoint)) next++;
                    if (next < points.Count && math.dot(point - endPoint, points[next] - endPoint) > 0f) return false;
                }

                t = math.saturate(t);
                float distance = math.lerp(lengths[i], lengths[i + 1], t);
                if (distance < minDistance || distance > maxDistance) return false;

                x -= dx * t;
                y -= dy * t;
                return x * x + y * y <= radius * radius;
            }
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

            // The final few lengths can round to the same float on a long path.
            if (distance == totalLength)
            {
                position = points[points.Count - 1];
                for (int i = points.Count - 2; i >= 0; i--)
                {
                    float2 tangent = position - points[i];
                    float squared = math.lengthsq(tangent);
                    if (squared <= 0f) continue;
                    normal = new float2(-tangent.y, tangent.x) * math.rsqrt(squared);
                    return true;
                }
                return false;
            }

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
                position = t == 1f ? points[i + 1] : points[i] + delta * t;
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
}
