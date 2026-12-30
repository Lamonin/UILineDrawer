using System.Collections.Generic;
using NUnit.Framework;
using Unity.PerformanceTesting;
using UnityEngine;
using UnityEngine.UI;

namespace Maro.UILineDrawer.PerformanceTests
{
    [TestFixture]
    [Category("Performance")]
    public sealed class UILineDrawerDensePerformanceTests
    {
        private GameObject _canvas;
        private PerformanceTestLine _line;
        private List<BezierKnot2D> _knots;
        private Vector2 _position;
        private bool _hit;

        [SetUp]
        public void SetUp()
        {
            _canvas = new GameObject("Dense line", typeof(RectTransform), typeof(Canvas));
            _canvas.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            var child = new GameObject("Wave", typeof(RectTransform), typeof(CanvasRenderer));
            child.transform.SetParent(_canvas.transform, false);
            _line = child.AddComponent<PerformanceTestLine>();
            _line.SamplingMode = LineSamplingMode.Uniform;
            _line.UniformSegmentsPerCurve = 32;
            _knots = PerformanceData.Wave(256);
            _line.UpdatePoints(_knots);
            Canvas.ForceUpdateCanvases();
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_canvas);
        }

        [Test, Performance]
        [TestCase(0.01f)]
        [TestCase(0.95f)]
        public void PointAtDistance(float fraction)
        {
            float distance = _line.Length * fraction;
            Assert.IsTrue(_line.TryGetPointAtDistance(distance, out _, out _));
            Measure.Method(() => _line.TryGetPointAtDistance(distance, out _position, out _))
                .WarmupCount(5).MeasurementCount(20).IterationsPerMeasurement(100).GC().Run();
        }

        [Test, Performance]
        [TestCase(0.01f, 0f, true)]
        [TestCase(0.95f, 0f, true)]
        [TestCase(0.95f, 0.94f, true)]
        [TestCase(0.5f, 0f, false)]
        public void Raycast(float fraction, float start, bool expectHit)
        {
            _line.RaycastStartOffset = start;
            Assert.IsTrue(_line.TryGetPointAtDistance(_line.Length * fraction, out Vector2 local, out _));
            if (!expectHit) local.y = local.y > 0f ? -8f : 8f;
            Vector2 screen = RectTransformUtility.WorldToScreenPoint(null, _line.rectTransform.TransformPoint(local));
            Assert.AreEqual(expectHit, _line.Raycast(screen, null));
            Measure.Method(() => _hit = _line.Raycast(screen, null))
                .WarmupCount(5).MeasurementCount(20).IterationsPerMeasurement(10).GC().Run();
        }

        [Test, Performance]
        [TestCase(false)]
        [TestCase(true)]
        public void CachedMesh(bool gradient)
        {
            _line.UseGradient = gradient;
            using (var helper = new VertexHelper())
            {
                _line.Populate(helper);
                Assert.AreEqual(16322, helper.currentVertCount);
                Measure.Method(() => _line.Populate(helper))
                    .WarmupCount(5).MeasurementCount(20).IterationsPerMeasurement(5).GC().Run();
            }
        }

        [Test, Performance]
        [TestCase(UniformDistribution.Parametric)]
        [TestCase(UniformDistribution.ArcLength)]
        public void ReplacePointsAndRebuildLength(UniformDistribution distribution)
        {
            _line.UniformDistribution = distribution;
            BezierKnot2D knot = _knots[128];
            float baseY = knot.Position.y;
            bool phase = false;
            Measure.Method(() =>
                {
                    phase = !phase;
                    knot.Position.y = baseY + (phase ? 0.25f : -0.25f);
                    _knots[128] = knot;
                    _line.UpdatePoints(_knots);
                    _position.x = _line.Length;
                })
                .WarmupCount(5).MeasurementCount(20).IterationsPerMeasurement(5).GC().Run();
        }
    }
}
