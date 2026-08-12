using NUnit.Framework;
using Unity.Mathematics;
using Unity.PerformanceTesting;
using UnityEngine;

namespace Maro.UILineDrawer.PerformanceTests
{
    [TestFixture]
    [Category("Performance")]
    public sealed class Spline2DPerformanceTests
    {
        private Vector2 _pointSink;
        private float _parameterSink;
        private float _lengthSink;

        [Test, Performance]
        [TestCase(2)]
        [TestCase(8)]
        [TestCase(32)]
        public void GetClosestPoint_SteadyState(int knotCount)
        {
            Spline2D spline = PerformanceData.CreateSpline(knotCount);
            var query = new Vector2(knotCount * 4f, 3f);
            spline.GetClosestPoint(query, out _, 16, 5);

            Measure.Method(() => _pointSink = spline.GetClosestPoint(query, out _parameterSink, 16, 5)).WarmupCount(5).MeasurementCount(20)
                .IterationsPerMeasurement(100).GC().Run();
        }

        [Test, Performance]
        [TestCase(2)]
        [TestCase(8)]
        [TestCase(32)]
        public void GetLength_CacheHit(int knotCount)
        {
            Spline2D spline = PerformanceData.CreateSpline(knotCount);
            spline.GetLength(32);

            Measure.Method(() => _lengthSink = spline.GetLength(32)).WarmupCount(5).MeasurementCount(20).IterationsPerMeasurement(1000).GC().Run();
        }

        [Test, Performance]
        [TestCase(2)]
        [TestCase(8)]
        [TestCase(32)]
        public void GetLength_AfterKnotInvalidation(int knotCount)
        {
            Spline2D spline = PerformanceData.CreateSpline(knotCount);
            BezierKnot2D first = spline[0];
            bool phase = false;

            Measure.Method(() =>
                {
                    phase = !phase;
                    first.Position.y = phase ? 0.25f : -0.25f;
                    spline[0] = first;
                    _lengthSink = spline.GetLength(32);
                }
            ).WarmupCount(5).MeasurementCount(20).IterationsPerMeasurement(100).GC().Run();
        }
    }
}