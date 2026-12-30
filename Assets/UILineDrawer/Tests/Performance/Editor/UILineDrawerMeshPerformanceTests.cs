using System.Collections.Generic;
using NUnit.Framework;
using Unity.Mathematics;
using Unity.PerformanceTesting;
using UnityEngine;
using UnityEngine.UI;

namespace Maro.UILineDrawer.PerformanceTests
{
    [TestFixture]
    [Category("Performance")]
    public sealed class UILineDrawerMeshPerformanceTests
    {
        [Test, Performance]
        [TestCase(2)]
        [TestCase(8)]
        [TestCase(32)]
        public void PopulateMesh_CachedPolyline(int knotCount)
        {
            GameObject lineObject = CreateLine(knotCount, out PerformanceTestLine line);
            try
            {
                using (var vertexHelper = new VertexHelper())
                {
                    line.Populate(vertexHelper);

                    Measure.Method(() => line.Populate(vertexHelper)).WarmupCount(5).MeasurementCount(20).IterationsPerMeasurement(100).GC().Run();
                }
            }
            finally
            {
                Object.DestroyImmediate(lineObject);
            }
        }

        [Test, Performance]
        [TestCase(2, UniformDistribution.Parametric)]
        [TestCase(2, UniformDistribution.ArcLength)]
        [TestCase(8, UniformDistribution.Parametric)]
        [TestCase(8, UniformDistribution.ArcLength)]
        [TestCase(32, UniformDistribution.Parametric)]
        [TestCase(32, UniformDistribution.ArcLength)]
        public void PopulateMesh_UniformCachedPolyline(
            int knotCount,
            UniformDistribution distribution)
        {
            GameObject lineObject = CreateLine(
                knotCount,
                LineSamplingMode.Uniform,
                distribution,
                out PerformanceTestLine line
            );
            try
            {
                using (var vertexHelper = new VertexHelper())
                {
                    line.Populate(vertexHelper);

                    Measure.Method(() => line.Populate(vertexHelper)).WarmupCount(5).MeasurementCount(20).IterationsPerMeasurement(100).GC().Run();
                }
            }
            finally
            {
                Object.DestroyImmediate(lineObject);
            }
        }

        [Test, Performance]
        [TestCase(2)]
        [TestCase(8)]
        [TestCase(32)]
        public void UpdatePointAndPopulateMesh_EndToEnd(int knotCount)
        {
            List<BezierKnot2D> knots = PerformanceData.Wave(knotCount);
            GameObject lineObject = CreateLine(knots, out PerformanceTestLine line);
            int changedIndex = knotCount / 2;
            BezierKnot2D changedKnot = knots[changedIndex];
            bool phase = false;

            try
            {
                using (var vertexHelper = new VertexHelper())
                {
                    line.Populate(vertexHelper);

                    Measure.Method(() =>
                        {
                            phase = !phase;
                            changedKnot.Position.y += phase ? 0.25f : -0.25f;
                            line.UpdatePoint(changedIndex, changedKnot);
                            line.Populate(vertexHelper);
                        }
                    ).WarmupCount(5).MeasurementCount(20).IterationsPerMeasurement(100).GC().Run();
                }
            }
            finally
            {
                Object.DestroyImmediate(lineObject);
            }
        }

        [Test, Performance]
        [TestCase(2, UniformDistribution.Parametric)]
        [TestCase(2, UniformDistribution.ArcLength)]
        [TestCase(8, UniformDistribution.Parametric)]
        [TestCase(8, UniformDistribution.ArcLength)]
        [TestCase(32, UniformDistribution.Parametric)]
        [TestCase(32, UniformDistribution.ArcLength)]
        public void UpdatePointAndPopulateMesh_UniformEndToEnd(
            int knotCount,
            UniformDistribution distribution)
        {
            List<BezierKnot2D> knots = PerformanceData.Wave(knotCount);
            GameObject lineObject = CreateLine(
                knots,
                LineSamplingMode.Uniform,
                distribution,
                out PerformanceTestLine line
            );
            int changedIndex = knotCount / 2;
            BezierKnot2D changedKnot = knots[changedIndex];
            bool phase = false;

            try
            {
                using (var vertexHelper = new VertexHelper())
                {
                    line.Populate(vertexHelper);

                    Measure.Method(() =>
                        {
                            phase = !phase;
                            changedKnot.Position.y += phase ? 0.25f : -0.25f;
                            line.UpdatePoint(changedIndex, changedKnot);
                            line.Populate(vertexHelper);
                        }
                    ).WarmupCount(5).MeasurementCount(20).IterationsPerMeasurement(100).GC().Run();
                }
            }
            finally
            {
                Object.DestroyImmediate(lineObject);
            }
        }

        [Test, Performance]
        [TestCase(8)]
        [TestCase(32)]
        public void RepeatedUpdatePointsAndPopulateMesh_Coalesced(int knotCount)
        {
            const int mutationsPerRebuild = 4;
            List<BezierKnot2D> knots = PerformanceData.Wave(knotCount);
            GameObject lineObject = CreateLine(knots, out PerformanceTestLine line);
            int changedIndex = knotCount / 2;
            BezierKnot2D changedKnot = knots[changedIndex];
            float baseY = changedKnot.Position.y;
            bool phase = false;

            try
            {
                using (var vertexHelper = new VertexHelper())
                {
                    line.Populate(vertexHelper);

                    Measure.Method(() =>
                        {
                            phase = !phase;
                            float direction = phase ? 1f : -1f;
                            for (int mutation = 0; mutation < mutationsPerRebuild; mutation++)
                            {
                                changedKnot.Position.y = baseY + direction * (mutation + 1) * 0.25f;
                                line.UpdatePoint(changedIndex, changedKnot);
                            }

                            line.Populate(vertexHelper);
                        }
                    ).WarmupCount(5).MeasurementCount(20).IterationsPerMeasurement(100).GC().Run();
                }
            }
            finally
            {
                Object.DestroyImmediate(lineObject);
            }
        }

        private static GameObject CreateLine(int knotCount, out PerformanceTestLine line)
        {
            return CreateLine(PerformanceData.Wave(knotCount), out line);
        }

        private static GameObject CreateLine(int knotCount, LineSamplingMode samplingMode, out PerformanceTestLine line)
        {
            return CreateLine(PerformanceData.Wave(knotCount), samplingMode, out line);
        }

        private static GameObject CreateLine(
            int knotCount,
            LineSamplingMode samplingMode,
            UniformDistribution distribution,
            out PerformanceTestLine line)
        {
            return CreateLine(PerformanceData.Wave(knotCount), samplingMode, distribution, out line);
        }

        private static GameObject CreateLine(IEnumerable<BezierKnot2D> knots, out PerformanceTestLine line)
        {
            return CreateLine(knots, LineSamplingMode.Adaptive, out line);
        }

        private static GameObject CreateLine(
            IEnumerable<BezierKnot2D> knots,
            LineSamplingMode samplingMode,
            out PerformanceTestLine line)
        {
            return CreateLine(knots, samplingMode, UniformDistribution.Parametric, out line);
        }

        private static GameObject CreateLine(
            IEnumerable<BezierKnot2D> knots,
            LineSamplingMode samplingMode,
            UniformDistribution distribution,
            out PerformanceTestLine line)
        {
            var lineObject = new GameObject("UILineDrawer Performance Test", typeof(RectTransform), typeof(CanvasRenderer));
            line = lineObject.AddComponent<PerformanceTestLine>();
            line.SamplingMode = samplingMode;
            line.UniformDistribution = distribution;
            line.Subdivisions = 5;
            line.UniformSegmentsPerCurve = 8;
            line.UpdatePoints(knots);
            return lineObject;
        }
    }
}
