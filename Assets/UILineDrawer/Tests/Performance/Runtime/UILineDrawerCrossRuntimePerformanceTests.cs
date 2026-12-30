using System.Collections.Generic;
using NUnit.Framework;
using Unity.Mathematics;
using Unity.PerformanceTesting;
using UnityEngine;
using UnityEngine.UI;

namespace Maro.UILineDrawer.RuntimePerformanceTests
{
    [TestFixture]
    [Category("Performance")]
    [Category("Baseline")]
    public sealed class UILineDrawerCrossRuntimePerformanceTests
    {
        private const int KnotCount = 32;
        private const int Subdivisions = 5;
        private float _floatSink;
        private bool _boolSink;

        [Test, Performance]
        public void Flatten_Wave32_Subdivisions5_ReusedBuffer()
        {
            Spline2D spline = RuntimePerformanceData.CreateSpline(KnotCount);
            var buffer = new List<float2>(KnotCount * Subdivisions * 16);
            BezierUtility.GenerateOptimizedSplinePoints(spline, buffer, Subdivisions);

            Measure.Method(() => BezierUtility.GenerateOptimizedSplinePoints(spline, buffer, Subdivisions))
                .SampleGroup("Baseline.Flatten.Time")
                .WarmupCount(5)
                .MeasurementCount(20)
                .IterationsPerMeasurement(200)
                .GC()
                .Run();
        }

        [Test, Performance]
        public void LengthCache_Wave32_CacheHit()
        {
            Spline2D spline = RuntimePerformanceData.CreateSpline(KnotCount);
            spline.GetLength(32);

            Measure.Method(() => _floatSink = spline.GetLength(32))
                .SampleGroup("Baseline.CacheHit.Time")
                .WarmupCount(5)
                .MeasurementCount(20)
                .IterationsPerMeasurement(1000)
                .GC()
                .Run();
        }

        [Test, Performance]
        public void LengthCache_Wave32_AfterInvalidation()
        {
            Spline2D spline = RuntimePerformanceData.CreateSpline(KnotCount);
            int changedIndex = KnotCount / 2;
            BezierKnot2D changedKnot = spline[changedIndex];
            float baseY = changedKnot.Position.y;
            bool phase = false;

            Measure.Method(
                    () =>
                    {
                        phase = !phase;
                        changedKnot.Position.y = baseY + (phase ? 0.25f : -0.25f);
                        spline[changedIndex] = changedKnot;
                        _floatSink = spline.GetLength(32);
                    }
                )
                .SampleGroup("Baseline.CacheRebuild.Time")
                .WarmupCount(5)
                .MeasurementCount(20)
                .IterationsPerMeasurement(100)
                .GC()
                .Run();
        }

        [Test, Performance]
        public void Mesh_Wave32_CachedPolyline()
        {
            GameObject lineObject = CreateLine(RuntimePerformanceData.Wave(KnotCount), out RuntimePerformanceLine line);

            try
            {
                using (var vertexHelper = new VertexHelper())
                {
                    line.Populate(vertexHelper);

                    Measure.Method(() => line.Populate(vertexHelper))
                        .SampleGroup("Baseline.Mesh.Time")
                        .WarmupCount(5)
                        .MeasurementCount(20)
                        .IterationsPerMeasurement(100)
                        .GC()
                        .Run();
                }
            }
            finally
            {
                Object.DestroyImmediate(lineObject);
            }
        }

        [Test, Performance]
        public void Raycast_Wave32_CachedPolyline()
        {
            List<BezierKnot2D> knots = RuntimePerformanceData.Wave(KnotCount);
            GameObject canvasObject = new GameObject("UILineDrawer Raycast Baseline Canvas", typeof(RectTransform), typeof(Canvas));
            GameObject lineObject = CreateLine(knots, out RuntimePerformanceLine line);
            lineObject.transform.SetParent(canvasObject.transform, false);
            canvasObject.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;

            try
            {
                using (var vertexHelper = new VertexHelper())
                {
                    line.Populate(vertexHelper);
                }

                line.Raycast(Vector2.zero, null);
                float2 localQuery = knots[KnotCount / 2].Position + new float2(0f, 1f);
                Vector3 worldQuery = line.rectTransform.TransformPoint(new Vector3(localQuery.x, localQuery.y));
                Vector2 screenQuery = RectTransformUtility.WorldToScreenPoint(null, worldQuery);
                _boolSink = line.Raycast(screenQuery, null);

                Measure.Method(() => _boolSink = line.Raycast(screenQuery, null))
                    .SampleGroup("Baseline.Raycast.Time")
                    .WarmupCount(5)
                    .MeasurementCount(20)
                    .IterationsPerMeasurement(100)
                    .GC()
                    .Run();
            }
            finally
            {
                Object.DestroyImmediate(canvasObject);
            }
        }

        private static GameObject CreateLine(IEnumerable<BezierKnot2D> knots, out RuntimePerformanceLine line)
        {
            var lineObject = new GameObject("UILineDrawer Runtime Baseline", typeof(RectTransform), typeof(CanvasRenderer));
            line = lineObject.AddComponent<RuntimePerformanceLine>();
            line.Subdivisions = Subdivisions;
            line.RaycastStartOffset = 0f;
            line.RaycastEndOffset = 0f;
            line.UpdatePoints(knots);
            return lineObject;
        }
    }
}
