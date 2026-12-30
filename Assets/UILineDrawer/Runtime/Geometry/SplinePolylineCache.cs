using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace Maro.UILineDrawer
{
    /// <summary>
    /// Reusable flattened geometry shared by mesh, bounds, arc-length queries, and raycasts.
    /// </summary>
    internal sealed class SplinePolylineCache
    {
        public readonly List<float2> Points = new List<float2>();
        public readonly List<float> CumulativeLengths = new List<float>();
        private readonly List<float> _uniformArcLengthLookup = new List<float>();

        private LineSamplingMode _mode;
        private int _quality;
        private UniformDistribution _distribution;

        internal bool MatchesSampling(LineSamplingMode mode, int subdivisions, int segments, UniformDistribution distribution)
        {
            return mode == _mode && (mode == LineSamplingMode.Adaptive
                ? subdivisions == _quality
                : segments == _quality && distribution == _distribution);
        }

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
            _mode = samplingMode;
            _quality = samplingMode == LineSamplingMode.Adaptive ? subdivisions : uniformSegmentsPerCurve;
            _distribution = uniformDistribution;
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
