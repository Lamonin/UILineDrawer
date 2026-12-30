using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Maro.UILineDrawer.Tests
{
    [Category("Regression")]
    public sealed class LineRegressionTests
    {
        private UILineDrawerFixture _fixture;
        private TestableUILineDrawer Line => _fixture.Line;

        [SetUp]
        public void SetUp()
        {
            _fixture = new UILineDrawerFixture();
            Canvas.ForceUpdateCanvases();
        }

        [TearDown]
        public void TearDown() => _fixture.Dispose();

        [Test]
        public void Replacement_ReadsLiveSplineBeforeCommittingAndSurvivesFailure()
        {
            var spline = Line.Spline;
            Line.UpdatePoints(Enumerable.Range(0, Line.PointCount).Select(i => Line.GetPoint(1 - i)));
            Assert.AreEqual(50, spline[0].Position.x);
            Assert.AreEqual(100, Line.Length);
            Assert.Throws<InvalidOperationException>(() => Line.UpdatePoints(Faulty()));
            Assert.AreEqual(2, Line.PointCount);
            Assert.AreEqual(50, spline[0].Position.x);
            Assert.AreEqual(100, Line.Length);
            spline[1] = new BezierKnot2D(Vector2.zero);
            Assert.AreEqual(50, Line.Length);

            IEnumerable<BezierKnot2D> Faulty()
            {
                yield return default;
                throw new InvalidOperationException();
            }
        }

        [Test]
        public void ConsecutiveEdits_ExpandBothEndsBeforeCanvasRebuild()
        {
            Line.SetPointPosition(0, new Vector2(-150, 0));
            Line.Spline[1] = new BezierKnot2D(new Vector2(220, 0));
            Assert.IsTrue(Line.rectTransform.rect.Contains(new Vector2(-150, 0)));
            Assert.IsTrue(Line.rectTransform.rect.Contains(new Vector2(220, 0)));
            Line.SetPointPosition(1, new Vector2(1e25f, 0));
            Assert.Zero(Line.Length);
            Assert.Less(Line.rectTransform.rect.width, 1000f);
        }

        [TestCase(LineSamplingMode.Adaptive)]
        [TestCase(LineSamplingMode.Uniform)]
        public void Reversal_CoversBothSidesOfOutgoingSegment(LineSamplingMode mode)
        {
            Line.SamplingMode = mode;
            Line.UniformSegmentsPerCurve = 1;
            Line.SetPositions(new[] { Vector2.zero, Vector2.right * 10, Vector2.right * 10, Vector2.left * 10 });
            Line.Thickness = 2;
            using var helper = new VertexHelper();
            Line.Populate(helper);
            var triangles = new List<UIVertex>();
            helper.GetUIVertexStream(triangles);
            Assert.AreEqual(Line.SampleCount * 2, helper.currentVertCount);
            for (int i = 0; i < triangles.Count; i += 3)
            {
                var a = triangles[i].position;
                var b = triangles[i + 1].position;
                var c = triangles[i + 2].position;
                Assert.LessOrEqual(Vector3.Cross(b - a, c - a).z, 0);
            }
            Assert.IsTrue(Line.Raycast(_fixture.ScreenPoint(-5, 0.75f), null));
        }

        [Test]
        public void SubSprite_StaysInsideTextureRegion()
        {
            var texture = new Texture2D(128, 64);
            var sprite = Sprite.Create(texture, new Rect(0, 0, 64, 64), Vector2.one * 0.5f,
                100, 0, SpriteMeshType.FullRect);
            try
            {
                Line.Sprite = sprite;
                using var helper = new VertexHelper();
                Line.Populate(helper);
                Assert.AreSame(texture, Line.mainTexture);
                UIVertex v = default;
                for (int i = 0; i < helper.currentVertCount; i++)
                {
                    helper.PopulateUIVertex(ref v, i);
                    Assert.That(v.uv0.x, Is.InRange(0.5f / 128, 63.5f / 128));
                }
            }
            finally
            {
                Object.DestroyImmediate(sprite);
                Object.DestroyImmediate(texture);
            }
        }

        [Test]
        public void AdaptiveGradient_PreservesInteriorColorAndAlphaOnStraightLine()
        {
            var gradient = new Gradient();
            gradient.SetKeys(new[] { new GradientColorKey(Color.black, 0), new GradientColorKey(Color.green, 0.5f),
                    new GradientColorKey(Color.black, 1) },
                new[] { new GradientAlphaKey(1, 0), new GradientAlphaKey(0, 0.25f), new GradientAlphaKey(1, 1) });
            Line.Gradient = gradient;
            Line.UseGradient = true;
            using var helper = new VertexHelper();
            Line.Populate(helper);
            Assert.AreEqual(8, helper.currentVertCount);
            UIVertex v = default;
            helper.PopulateUIVertex(ref v, 2);
            Assert.Zero(v.color.a);
            helper.PopulateUIVertex(ref v, 4);
            Assert.AreEqual(255, v.color.g);
            Assert.AreEqual(2, Line.SampleCount);
        }

        [Test]
        public void SerializedAppearanceAndInactiveSettings_PreserveGeometry()
        {
            int revision = Line.GeometryRevision;
            using var serialized = new SerializedObject(Line);
            serialized.FindProperty("m_Color").colorValue = Color.cyan;
            serialized.FindProperty("m_UniformSegmentsPerCurve").intValue = 42;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            _ = Line.Length;
            Assert.AreEqual(revision, Line.GeometryRevision);
            Line.color = Color.green;
            Line.ApplyAnimationForTest();
            _ = Line.Length;
            Assert.AreEqual(revision, Line.GeometryRevision);
        }

        [Test]
        public void DecimalExclusions_CannotReopenAnEmptyRange()
        {
            Line.SetPositions(new[] { new Vector2(-0.3f, 0), new Vector2(2.7f, 0) });
            Line.RaycastStartOffset = 0.1f;
            Line.RaycastEndOffset = 0.9f;
            Assert.IsFalse(Line.TryGetRaycastRange(out _, out _));
            Line.OffsetMode = RaycastOffsetMode.Fixed;
            Assert.IsFalse(Line.Raycast(_fixture.ScreenPoint(0, 0), null));
            Line.RaycastEndOffset -= 0.00001f;
            Assert.IsTrue(Line.TryGetRaycastRange(out _, out _));
        }

        [Test]
        public void RecentHit_RechecksRadiusOffsetsAndNewPath()
        {
            Line.SetPositions(new[] { Vector2.zero, Vector2.right * 10, Vector2.right * 20 });
            Line.RaycastExtraThickness = 0;
            Vector2 point = _fixture.ScreenPoint(15, 2);
            Assert.IsTrue(Line.Raycast(point, null));
            Assert.IsTrue(Line.Raycast(_fixture.ScreenPoint(16, 2), null));
            Line.Thickness = 1;
            Assert.IsFalse(Line.Raycast(point, null));
            Line.Thickness = 6;
            Line.RaycastEndOffset = 0.4f;
            Assert.IsFalse(Line.Raycast(point, null));
            Assert.IsTrue(Line.Raycast(_fixture.ScreenPoint(5, 0), null));
            Line.TranslatePoints(Vector2.up * 10);
            Assert.IsFalse(Line.Raycast(point, null));
        }

        [Test]
        public void CachedGradient_RefreshesOnKeyAndDistanceChanges()
        {
            Line.SetPositions(new[] { Vector2.zero, Vector2.right * 5, Vector2.right * 10 });
            Line.UseGradient = true;
            var gradient = Line.Gradient;
            var alpha = new[] { new GradientAlphaKey(1, 0), new GradientAlphaKey(1, 1) };
            using var helper = new VertexHelper();
            SetEnd(Color.red);
            Assert.That(Middle().r, Is.InRange(126, 129));
            SetEnd(Color.green);
            Assert.That(Middle().g, Is.InRange(126, 129));
            Line.SetPointPosition(1, Vector2.right * 2);
            Assert.That(Middle().g, Is.InRange(49, 53));

            void SetEnd(Color color)
            {
                gradient.SetKeys(new[] { new GradientColorKey(Color.black, 0), new GradientColorKey(color, 1) }, alpha);
                Line.Gradient = gradient;
            }

            Color32 Middle()
            {
                Line.Populate(helper);
                UIVertex v = default;
                helper.PopulateUIVertex(ref v, 2);
                return v.color;
            }
        }

        [Test]
        public void DistanceEndpoint_PreservesLastPositionAndShortFinalNormal()
        {
            var start = new Vector2(1e8f, 0);
            Line.SetPositions(new[] { start, Vector2.right });
            Assert.IsTrue(Line.TryGetPointAtDistance(Line.Length, out var end, out _));
            Assert.AreEqual(Vector2.right, end);
            Line.SetPositions(new[] { start, Vector2.zero, Vector2.up * 2 });
            Assert.IsTrue(Line.TryGetPointAtNormalizedDistance(1, out end, out var normal));
            Assert.AreEqual(Vector2.up * 2, end);
            Assert.AreEqual(Vector2.left, normal);
        }

        [Test]
        public void CubicParameter_IsIndependentOfDisplayResolution()
        {
            Line.UpdatePoints(new[]
            {
                new BezierKnot2D(Vector2.zero, Vector2.zero, Vector2.right * 100),
                new BezierKnot2D(Vector2.zero, Vector2.right * 100, Vector2.zero)
            });
            Line.SamplingMode = LineSamplingMode.Uniform;
            Line.UniformSegmentsPerCurve = 1;
            Assert.Zero(Line.SampleCount);
            Assert.AreEqual(0.5f, Line.GetNormalizedPosition(Vector2.right * 75));
        }
    }
}
