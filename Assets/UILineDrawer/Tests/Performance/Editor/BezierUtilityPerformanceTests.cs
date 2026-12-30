using System.Collections.Generic;
using NUnit.Framework;
using Unity.Mathematics;
using Unity.PerformanceTesting;

namespace Maro.UILineDrawer.PerformanceTests
{
    [TestFixture]
    [Category("Performance")]
    public sealed class BezierUtilityPerformanceTests
    {
        [Test, Performance]
        [TestCase(2, 1)]
        [TestCase(2, 5)]
        [TestCase(2, 9)]
        [TestCase(8, 1)]
        [TestCase(8, 5)]
        [TestCase(8, 9)]
        [TestCase(32, 1)]
        [TestCase(32, 5)]
        [TestCase(32, 9)]
        public void GenerateOptimizedSplinePoints_ReusedBuffer(int knotCount, int subdivisions)
        {
            Spline2D spline = PerformanceData.CreateSpline(knotCount);
            var buffer = new List<float2>(knotCount * subdivisions * 16);
            BezierUtility.GenerateOptimizedSplinePoints(spline, buffer, subdivisions);

            Measure.Method(() => BezierUtility.GenerateOptimizedSplinePoints(spline, buffer, subdivisions)).WarmupCount(5).MeasurementCount(20)
                .IterationsPerMeasurement(200).GC().Run();
        }
    }
}