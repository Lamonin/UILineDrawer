using System;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.UI;

namespace Maro.UILineDrawer.Tests
{
    [TestFixture]
    [Category("Contract")]
    [Category("Regression")]
    public sealed class GeometryRegressionTests
    {
        private UILineDrawerFixture _fixture;
        private TestableUILineDrawer Line => _fixture.Line;

        [SetUp]
        public void SetUp() => _fixture = new UILineDrawerFixture();

        [TearDown]
        public void TearDown() => _fixture.Dispose();

        [TestCase(RaycastOffsetMode.Normalized)]
        [TestCase(RaycastOffsetMode.Fixed)]
        public void Raycast_DenseSegmentsDoNotLeakAcrossOffsetBoundaries(RaycastOffsetMode mode)
        {
            Line.UpdatePoints(TestData.StraightLine(0f, 100f));
            Line.SamplingMode = LineSamplingMode.Uniform;
            Line.UniformSegmentsPerCurve = 128;
            Line.Thickness = 10f;
            Line.RaycastStartOffset = 0.25f;
            Line.RaycastEndOffset = 0.25f;
            Line.OffsetMode = mode;

            Assert.IsFalse(Hit(24.9f, 0f));
            Assert.IsTrue(Hit(25f, 0f));
            Assert.IsTrue(Hit(75f, 0f));
            Assert.IsFalse(Hit(75.1f, 0f));
        }

        [Test]
        public void Raycast_ExcludedBranchDoesNotHideAnotherHitAtCrossing()
        {
            Line.UpdatePoints(new[] { Knot(-10, -10), Knot(10, 10), Knot(-10, 10), Knot(10, -10) });
            Line.RaycastStartOffset = 0.6f;
            Assert.IsTrue(Hit(0, 0));
            Assert.IsFalse(Hit(-8, -8));
        }

        [Test]
        public void DistanceLookup_UsesIncomingNormalAtKnotAndSkipsRepeatedSamples()
        {
            Line.UpdatePoints(new[] { Knot(0, 0), Knot(0, 0), Knot(10, 0), Knot(10, 0), Knot(10, 10) });
            Line.SamplingMode = LineSamplingMode.Uniform;
            Line.UniformSegmentsPerCurve = 32;
            Assert.IsTrue(Line.TryGetPointAtDistance(-1f, out Vector2 start, out Vector2 normal));
            Assert.AreEqual(Vector2.zero, start);
            Assert.That(Vector2.Distance(Vector2.up, normal), Is.LessThan(1e-5f));
            Assert.IsTrue(Line.TryGetPointAtDistance(10f, out Vector2 corner, out normal));
            Assert.AreEqual(new Vector2(10, 0), corner);
            Assert.That(Vector2.Distance(Vector2.up, normal), Is.LessThan(1e-5f));
            Assert.IsTrue(Line.TryGetPointAtDistance(100f, out Vector2 end, out normal));
            Assert.AreEqual(new Vector2(10, 10), end);
            Assert.That(Vector2.Distance(Vector2.left, normal), Is.LessThan(1e-5f));
            Assert.IsFalse(Line.TryGetPointAtDistance(float.NaN, out _, out _));
        }

        [TestCase(UniformDistribution.Parametric)]
        [TestCase(UniformDistribution.ArcLength)]
        public void UniformSampling_RetainsShortCurveFarFromOrigin(UniformDistribution distribution)
        {
            const float origin = 1000000f;
            Line.UpdatePoints(TestData.StraightLine(origin, origin + 2f));
            Line.SamplingMode = LineSamplingMode.Uniform;
            Line.UniformDistribution = distribution;
            Line.UniformSegmentsPerCurve = 256;
            using var helper = new VertexHelper();
            Line.Populate(helper);
            Assert.AreEqual(514, helper.currentVertCount);
            UIVertex vertex = default;
            helper.PopulateUIVertex(ref vertex, 256);
            Assert.That(vertex.position.x, Is.EqualTo(origin + 1f).Within(0.0625f));
            Assert.That(Line.Length, Is.EqualTo(2f).Within(0.001f));
        }

        [Test]
        public void AdaptiveSampling_PreservesDistinctSubMillimeterEndpoints()
        {
            Line.UpdatePoints(TestData.StraightLine(0f, 0.0005f));
            Assert.That(Line.Length, Is.EqualTo(0.0005f).Within(1e-8f));
            Assert.IsTrue(Hit(0f, 0f));
        }

        [Test]
        public void AdaptiveSampling_PreservesSmallLoopWithCoincidentEndpoints()
        {
            Line.UpdatePoints(new[]
            {
                new BezierKnot2D(float2.zero, float2.zero, new float2(1f, 1f)),
                new BezierKnot2D(float2.zero, new float2(-1f, 1f), float2.zero)
            });
            Assert.That(Line.Length, Is.GreaterThan(1f));
        }

        [Test]
        public void PendingBounds_IncludeSmallTranslationOfLongLine()
        {
            Line.Thickness = 0.1f;
            Line.RaycastExtraThickness = 0f;
            Line.UpdatePoints(TestData.StraightLine(0f, 10000f));
            Canvas.ForceUpdateCanvases();
            Line.UpdatePoints(TestData.StraightLine(1f, 10001f));
            Assert.IsTrue(Line.rectTransform.rect.Contains(new Vector2(10001f, 0)));
            Canvas.ForceUpdateCanvases();
            Assert.IsTrue(Line.rectTransform.rect.Contains(new Vector2(10001f, 0)));
        }

        [Test]
        public void UniformMesh_RepeatedVerticalSamplesKeepPerpendicularWidth()
        {
            Line.UpdatePoints(new[] { Knot(0, 0), Knot(0, 0), Knot(0, 10) });
            Line.SamplingMode = LineSamplingMode.Uniform;
            Line.UniformSegmentsPerCurve = 4;
            using var helper = new VertexHelper();
            Line.Populate(helper);
            Assert.AreEqual(18, helper.currentVertCount);
            UIVertex vertex = default;
            for (int i = 0; i < helper.currentVertCount; i += 2)
            {
                helper.PopulateUIVertex(ref vertex, i);
                Assert.That(vertex.position.x, Is.EqualTo(-Line.Thickness * 0.5f).Within(0.001f));
            }
        }

        [Test]
        public void CachedJoins_ResizeWithThicknessAndFollowSplineEdits()
        {
            Line.UpdatePoints(new[] { Knot(0, 0), Knot(10, 0), Knot(10, 10) });
            using var helper = new VertexHelper();
            Line.Populate(helper);
            Line.Thickness = 6f;
            Line.Populate(helper);
            UIVertex vertex = default;
            helper.PopulateUIVertex(ref vertex, 2);
            Assert.That(Vector2.Distance(vertex.position, new Vector2(7, 3)), Is.LessThan(0.001f));
            Line.Spline[2] = Knot(20, 0);
            Line.Populate(helper);
            helper.PopulateUIVertex(ref vertex, 2);
            Assert.That(Vector2.Distance(vertex.position, new Vector2(10, 3)), Is.LessThan(0.001f));
        }

        [Test]
        public void DenseQueries_DoNotAllocateAfterWarmup()
        {
            Line.UpdatePoints(TestData.Wave(32));
            Line.SamplingMode = LineSamplingMode.Uniform;
            Line.UniformSegmentsPerCurve = 128;
            Line.RaycastStartOffset = 0.5f;
            float distance = Line.Length * 0.9f;
            Vector2 point = _fixture.ScreenPoint(220, 0);
            Query();
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++) Query();
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.AreEqual(0, allocated);

            void Query()
            {
                Line.TryGetPointAtDistance(distance, out _, out _);
                Line.Raycast(point, null);
            }
        }

        [Test]
        public void AnimatedFields_InvalidateGeometryAndBounds()
        {
            Line.UpdatePoints(TestData.StraightLine());
            Line.SamplingMode = LineSamplingMode.Uniform;
            Line.UniformSegmentsPerCurve = 4;
            using var helper = new VertexHelper();
            Line.Populate(helper);
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.NonPublic
                                                         | System.Reflection.BindingFlags.Instance;
            typeof(UILineDrawer).GetField("m_UniformSegmentsPerCurve", flags).SetValue(Line, 12);
            typeof(UILineDrawer).GetField("m_Thickness", flags).SetValue(Line, 20f);
            Line.ApplyAnimationForTest();
            Line.Populate(helper);
            Assert.AreEqual(26, helper.currentVertCount);
            Canvas.ForceUpdateCanvases();
            Assert.That(Line.rectTransform.rect.height, Is.GreaterThanOrEqualTo(40f));
        }

        [Test]
        public void ExtremeAppearanceInputs_KeepMeshAndRectFinite()
        {
            Line.Thickness = float.MaxValue;
            Line.RaycastExtraThickness = float.MaxValue;
            Line.Tiling = float.MaxValue;
            Line.OffsetMode = (RaycastOffsetMode)99;
            using var helper = new VertexHelper();
            Line.Populate(helper);
            Canvas.ForceUpdateCanvases();
            Assert.AreEqual(RaycastOffsetMode.Normalized, Line.OffsetMode);
            Assert.AreEqual(4, helper.currentVertCount);
            UIVertex vertex = default;
            helper.PopulateUIVertex(ref vertex, 2);
            Assert.IsTrue(float.IsFinite(vertex.uv0.x));
            Assert.IsTrue(float.IsFinite(Line.rectTransform.rect.height));
            Assert.IsTrue(Line.rectTransform.rect.Contains(vertex.position));
        }

        [Test]
        public void FixedOffsetConversion_OverflowCannotReopenExcludedLine()
        {
            Line.UpdatePoints(TestData.StraightLine(0f, 0.1f));
            Line.OffsetMode = RaycastOffsetMode.Fixed;
            Line.RaycastStartOffset = float.MaxValue;
            Line.OffsetMode = RaycastOffsetMode.Normalized;
            Assert.AreEqual(1f, Line.RaycastStartOffset);
            Assert.IsFalse(Hit(0f, 0f));
        }

        [Test]
        public void FarFromOrigin_ThinVerticalLineHasRepresentableBounds()
        {
            Line.Thickness = 0.1f;
            Line.RaycastExtraThickness = 0f;
            Line.UpdatePoints(new[] { Knot(100000000f, 0), Knot(100000000f, 50) });
            Canvas.ForceUpdateCanvases();
            Rect rect = Line.rectTransform.rect;
            Assert.IsTrue(rect.Contains(new Vector2(100000000f, 25f)));
            Assert.That(rect.width, Is.LessThan(200f));
        }

        [Test]
        public void NonFiniteRotation_EvenWithZeroTangentsRejectsGeometry()
        {
            BezierKnot2D knot = Knot(0, 0);
            knot.Rotation = float.NaN;
            Line.UpdatePoints(new[] { knot, Knot(10, 0) });
            Assert.AreEqual(0f, Line.Length);
            Assert.IsFalse(Hit(1, 0));
        }

        [Test]
        public void BoundsFlush_AllowsDisablingAnotherQueuedLine()
        {
            using var other = new UILineDrawerFixture();
            Canvas.ForceUpdateCanvases();
            Line.UpdatePoints(TestData.StraightLine(0f, 5f));
            other.Line.UpdatePoints(TestData.StraightLine(0f, 10f));
            Line.RegisterDirtyVerticesCallback(DisableOther);
            Canvas.ForceUpdateCanvases();
            Line.UnregisterDirtyVerticesCallback(DisableOther);
            Assert.IsFalse(other.Line.enabled);
            other.Line.enabled = true;
            Canvas.ForceUpdateCanvases();
            Assert.That(other.Line.rectTransform.rect.width, Is.InRange(21f, 23f));

            void DisableOther() => other.Line.enabled = false;
        }

        [Test]
        public void RestoredSerializedOffsets_AreNotConvertedTwice()
        {
            Line.UpdatePoints(TestData.StraightLine(0, 100));
            Line.RaycastStartOffset = 0.25f;
            Line.RaycastEndOffset = 0.1f;
            using var serialized = new UnityEditor.SerializedObject(Line);
            serialized.FindProperty("m_RaycastOffsetMode").intValue = (int)RaycastOffsetMode.Fixed;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            Assert.AreEqual(25f, Line.RaycastStartOffset);
            Assert.AreEqual(10f, Line.RaycastEndOffset);

            serialized.Update();
            serialized.FindProperty("m_RaycastOffsetMode").intValue = (int)RaycastOffsetMode.Normalized;
            serialized.FindProperty("m_RaycastStartOffset").floatValue = 0.25f;
            serialized.FindProperty("m_RaycastEndOffset").floatValue = 0.1f;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            Assert.AreEqual(0.25f, Line.RaycastStartOffset);
            Assert.AreEqual(0.1f, Line.RaycastEndOffset);
        }

        [Test]
        public void NormalizedEndOffset_IncludesExactDecimalBoundary()
        {
            Line.UpdatePoints(TestData.StraightLine(0, 100));
            Line.RaycastEndOffset = 0.8f;
            Assert.IsTrue(Hit(20f, 0f));
            Assert.IsFalse(Hit(20.1f, 0f));
        }

        private bool Hit(float x, float y) => Line.Raycast(_fixture.ScreenPoint(x, y), null);
        private static BezierKnot2D Knot(float x, float y) => new BezierKnot2D(new float2(x, y));
    }
}
