using System;
using System.Collections.Generic;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

namespace Maro.UILineDrawer.Tests
{
    [TestFixture, Category("Regression")]
    public sealed class LineEditingTests
    {
        private UILineDrawerFixture _fixture;
        private TestableUILineDrawer Line => _fixture.Line;

        [SetUp]
        public void SetUp() => _fixture = new UILineDrawerFixture();

        [TearDown]
        public void TearDown() => _fixture.Dispose();

        [Test]
        public void PointEdits_PreserveHandlesAndRefreshGeometry()
        {
            Line.ClearPoints();
            Assert.AreEqual(0, Line.SampleCount);
            Assert.IsFalse(Line.TryGetPoint(0, out _));
            Assert.IsFalse(Line.InsertPoint(-1, default));
            Assert.IsFalse(Line.InsertPoint(1, default));
            Assert.IsTrue(Line.InsertPoint(0, new BezierKnot2D(float2.zero)));
            Assert.IsTrue(Line.InsertPoint(1, new BezierKnot2D(new float2(10, 0))));
            Assert.AreEqual(10f, Line.Length);
            Assert.IsTrue(Line.SetPointTangents(0, Vector2.left, Vector2.right * 5));
            Assert.IsTrue(Line.SetPointRotation(0, 90f));
            Assert.IsTrue(Line.SetPointPosition(0, new Vector2(-5, 0)));
            Assert.IsTrue(Line.TryGetPoint(0, out var first));
            Assert.AreEqual(new float2(-5, 0), first.Position);
            Assert.AreEqual(new float2(-1, 0), first.TangentIn);
            Assert.AreEqual(new float2(5, 0), first.TangentOut);
            Assert.AreEqual(90f, first.Rotation);
            Assert.Greater(Line.Length, 15f);
            Assert.IsTrue(Line.ReorderPoint(0, 1));
            Assert.AreEqual(first, Line.GetPoint(1));
            Assert.AreEqual(10f, Line.GetPoint(0).Position.x);
            Assert.IsFalse(Line.ReorderPoint(1, 2));
            Assert.IsFalse(Line.SetPointPosition(-1, Vector2.zero));
            Assert.IsFalse(Line.SetPointTangents(3, Vector2.zero, Vector2.zero));
            Assert.IsFalse(Line.SetPointRotation(2, 0f));
            Line.RemovePoint(0);
            Assert.AreEqual(0, Line.Length);
        }

        [TestCase(false, 0)]
        [TestCase(true, 2)]
        public void Split_PreservesRotatedCubicsAndClosedSeam(bool closed, int index)
        {
            Line.UpdatePoints(new[]
            {
                new BezierKnot2D(new float2(-10, 3), new float2(-2, 4), new float2(5, 2), 42),
                new BezierKnot2D(new float2(2, 16), new float2(1, 2), new float2(7, 4), -30),
                new BezierKnot2D(new float2(5, -4), new float2(-4, 8), new float2(8, 3), 115)
            });
            Line.Closed = closed;
            var curve = Line.Spline.GetCurve(index);
            var unchanged = Line.Spline.GetCurve(1);
            Assert.Greater(Line.Length, 0f);
            int revision = Line.GeometryRevision;
            Assert.IsFalse(Line.TrySplitCurve(index, float.NaN));
            Assert.IsFalse(Line.TrySplitCurve(index, 1f));
            Assert.IsFalse(Line.TrySplitCurve(index, 0f));
            Assert.IsFalse(Line.TrySplitCurve(3));
            Assert.AreEqual(3, Line.PointCount);
            const float split = 0.3f;
            Assert.IsTrue(Line.TrySplitCurve(index, split));
            Assert.AreEqual(4, Line.PointCount);
            Assert.Greater(Line.Length, 0f);
            Assert.AreEqual(revision + 1, Line.GeometryRevision);
            Assert.AreEqual(unchanged, Line.Spline.GetCurve(closed ? 1 : 2));
            for (int i = 0; i <= 40; i++)
            {
                float t = i / 40f;
                var actual = t < split ? Line.Spline.GetCurve(index).Evaluate(t / split)
                    : Line.Spline.GetCurve(index + 1).Evaluate((t - split) / (1f - split));
                Assert.Less(math.distance(actual, curve.Evaluate(t)), 0.0001f);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Reverse_KeepsShapeAndRestoresOriginalKnotsOnSecondCall(bool closed)
        {
            var knots = TestData.Wave(4);
            var first = knots[0];
            first.Rotation = 47;
            knots[0] = first;
            Line.UpdatePoints(knots);
            Line.Closed = closed;
            float length = Line.Length;
            var before = new float2[21];
            for (int i = 0; i < before.Length; i++)
                Line.Spline.Evaluate(i / 20f, out before[i], out _);

            Line.ReversePoints();
            Assert.That(Line.Length, Is.EqualTo(length).Within(0.001f));
            for (int i = 0; i < before.Length; i++)
            {
                Line.Spline.Evaluate(1f - i / 20f, out var actual, out _);
                Assert.Less(math.distance(before[i], actual), 0.0001f);
            }

            Line.ReversePoints();
            var copy = new List<BezierKnot2D>();
            Line.CopyPointsTo(copy);
            CollectionAssert.AreEqual(knots, copy);
            copy.Clear();
            Assert.AreEqual(4, Line.PointCount);
        }

        [Test]
        public void Copy_WithMissingBuffer_IdentifiesTheInvalidArgument()
        {
            Assert.Throws<ArgumentNullException>(() => Line.CopyPointsTo(null));
            Assert.Throws<ArgumentNullException>(() => Line.CopySampledPointsTo(null));
        }

        [Test]
        public void PolylineQueries_UseRenderedDistancesAndIndependentBuffers()
        {
            var points = new[] { Vector2.zero, new Vector2(30, 0), new Vector2(30, 10) };
            Line.SetPositions(points);
            points[0] = Vector2.one;
            Line.TranslatePoints(new Vector2(2, 4));
            Line.TranslatePoints(new Vector2(float.NaN, 0));
            Assert.IsTrue(Line.TryGetPointAtNormalizedDistance(0.5f, out var middle, out var normal));
            Assert.AreEqual(new Vector2(22, 4), middle);
            Assert.AreEqual(Vector2.up, normal);
            Assert.IsTrue(Line.TryGetPointAtNormalizedDistance(2, out var end, out _));
            Assert.AreEqual(new Vector2(32, 14), end);
            Assert.IsTrue(Line.TryGetClosestPoint(new Vector2(34, 9), out var closest, out float distance));
            Assert.AreEqual(new Vector2(32, 9), closest);
            Assert.AreEqual(35f, distance);
            Assert.IsFalse(Line.TryGetClosestPoint(new Vector2(float.NaN, 0), out _, out _));
            Assert.IsFalse(Line.TryGetPointAtNormalizedDistance(float.PositiveInfinity, out _, out _));
            var copy = new List<Vector2> { Vector2.one };
            Line.CopySampledPointsTo(copy);
            Assert.AreEqual(3, copy.Count);
            Assert.AreEqual(Line.SampleCount, copy.Count);
            Assert.AreEqual(new Vector2(2, 4), copy[0]);
            Line.RaycastStartOffset = 0.25f;
            Line.RaycastEndOffset = 0.5f;
            Assert.IsTrue(Line.TryGetRaycastRange(out float start, out float finish));
            Assert.AreEqual(10, start);
            Assert.AreEqual(20, finish);
            Line.RaycastStartOffset = 0.5f;
            Assert.IsFalse(Line.TryGetRaycastRange(out _, out _));
            Line.SetPositions(null);
            Assert.AreEqual(0, Line.PointCount);
            Assert.IsFalse(Line.TryGetClosestPoint(Vector2.zero, out _, out _));
            Assert.IsFalse(Line.TryGetPointAtNormalizedDistance(0, out _, out _));
            Line.CopySampledPointsTo(copy);
            Assert.IsEmpty(copy);
        }

        [Test]
        public void ClosestPoint_FollowsSampledSeamAndSkipsDuplicatePositions()
        {
            Line.SamplingMode = LineSamplingMode.Uniform;
            Line.UniformSegmentsPerCurve = 1;
            Line.SetPositions(new[] { Vector2.zero, Vector2.zero, new Vector2(10, 0), new Vector2(10, 10) });
            Line.Closed = true;
            Assert.IsTrue(Line.TryGetClosestPoint(new Vector2(5, 5), out var position, out float distance));
            Assert.AreEqual(new Vector2(5, 5), position);
            Assert.That(distance, Is.EqualTo(20f + Mathf.Sqrt(50)).Within(0.0001f));
            Assert.AreEqual(5, Line.SampleCount);
        }

        [Test]
        public void BulkEditingAndQueries_ReuseStorageAfterWarmup()
        {
            var points = new[] { Vector2.zero, Vector2.one, Vector2.right };
            var copy = new List<BezierKnot2D>();
            var samples = new List<Vector2>();
            Line.SetPositions(points);
            Canvas.ForceUpdateCanvases();
            Run();
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 50; i++) Run();
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.AreEqual(0, allocated);

            void Run()
            {
                Line.SetPositions(points);
                Line.CopyPointsTo(copy);
                Line.CopySampledPointsTo(samples);
                Line.TryGetClosestPoint(Vector2.one, out _, out _);
                Line.TryGetPointAtNormalizedDistance(0.5f, out _, out _);
            }
        }
    }
}
