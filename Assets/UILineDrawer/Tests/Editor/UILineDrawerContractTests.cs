using System;
using System.Collections.Generic;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.UI;

namespace Maro.UILineDrawer.Tests
{
    [TestFixture]
    [Category("Contract")]
    public sealed class UILineDrawerContractTests
    {
        [Test]
        public void NumericProperties_ClampToSupportedRanges()
        {
            using (var fixture = new UILineDrawerFixture())
            {
                fixture.Line.Thickness = -10f;
                fixture.Line.Subdivisions = -1;
                fixture.Line.SamplingMode = (LineSamplingMode)999;
                fixture.Line.UniformSegmentsPerCurve = -1;
                fixture.Line.UniformDistribution = (UniformDistribution)999;
                fixture.Line.Tiling = 0f;
                fixture.Line.RaycastExtraThickness = -5f;
                fixture.Line.RaycastStartOffset = -1f;
                fixture.Line.RaycastEndOffset = 2f;

                Assert.That(fixture.Line.Thickness, Is.EqualTo(0.1f));
                Assert.That(fixture.Line.Subdivisions, Is.EqualTo(1));
                Assert.That(fixture.Line.SamplingMode, Is.EqualTo(LineSamplingMode.Adaptive));
                Assert.That(fixture.Line.UniformSegmentsPerCurve, Is.EqualTo(1));
                Assert.That(fixture.Line.UniformDistribution, Is.EqualTo(UniformDistribution.Parametric));
                Assert.That(fixture.Line.Tiling, Is.EqualTo(0.01f));
                Assert.That(fixture.Line.RaycastExtraThickness, Is.Zero);
                Assert.That(fixture.Line.RaycastStartOffset, Is.Zero);
                Assert.That(fixture.Line.RaycastEndOffset, Is.EqualTo(1f));

                fixture.Line.Subdivisions = 100;
                fixture.Line.UniformSegmentsPerCurve = 1000;
                Assert.That(fixture.Line.Subdivisions, Is.EqualTo(9));
                Assert.That(fixture.Line.UniformSegmentsPerCurve, Is.EqualTo(256));
            }
        }

        [Test]
        public void DefaultSamplingSettings_UseAdaptiveAndFastUniformDefaults()
        {
            using (var fixture = new UILineDrawerFixture())
            {
                Assert.That(fixture.Line.SamplingMode, Is.EqualTo(LineSamplingMode.Adaptive));
                Assert.That(fixture.Line.UniformSegmentsPerCurve, Is.EqualTo(8));
                Assert.That(fixture.Line.UniformDistribution, Is.EqualTo(UniformDistribution.Parametric));
            }
        }

        [Test]
        [Category("Regression")]
        public void LegacyNormalizedEndOffset_IsMigratedWhenEnabled()
        {
            using (var fixture = new UILineDrawerFixture())
            {
                fixture.Line.UpdatePoints(TestData.StraightLine());
                fixture.Line.enabled = false;

                var versionField = typeof(UILineDrawer).GetField(
                    "m_SerializedVersion",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic
                );
                var endOffsetField = typeof(UILineDrawer).GetField(
                    "m_RaycastEndOffset",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic
                );
                Assert.That(versionField, Is.Not.Null);
                Assert.That(endOffsetField, Is.Not.Null);
                versionField.SetValue(fixture.Line, 0);
                endOffsetField.SetValue(fixture.Line, 1f);

                fixture.Line.enabled = true;

                Assert.That(fixture.Line.RaycastEndOffset, Is.Zero);
                Assert.That(fixture.Line.Raycast(fixture.ScreenPoint(0f, 0f), null), Is.True);

                fixture.Line.RaycastEndOffset = 1f;
                Assert.That(fixture.Line.Raycast(fixture.ScreenPoint(0f, 0f), null), Is.False);
            }
        }

        [Test]
        [Category("Regression")]
        public void ExplicitEndOffset_OnInactiveNewComponent_IsPreserved()
        {
            var lineObject = new GameObject("Inactive line", typeof(RectTransform), typeof(CanvasRenderer));
            try
            {
                lineObject.SetActive(false);
                var line = lineObject.AddComponent<TestableUILineDrawer>();
                var versionField = typeof(UILineDrawer).GetField(
                    "m_SerializedVersion",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic
                );
                Assert.That(versionField, Is.Not.Null);
                versionField.SetValue(line, 0);
                line.RaycastEndOffset = 1f;

                lineObject.SetActive(true);

                Assert.That(line.RaycastEndOffset, Is.EqualTo(1f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(lineObject);
            }
        }

        [Test]
        [Category("Regression")]
        public void OnValidate_DefersRectTransformWritesUntilARegularRefresh()
        {
            using (var fixture = new UILineDrawerFixture())
            {
                fixture.Line.UpdatePoints(TestData.StraightLine());
                fixture.Line.Thickness = 2f;
                fixture.BuildGeometry();
                Vector2 initialSize = fixture.Line.rectTransform.sizeDelta;

                var thicknessField = typeof(UILineDrawer).GetField(
                    "m_Thickness",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic
                );
                Assert.That(thicknessField, Is.Not.Null);
                thicknessField.SetValue(fixture.Line, 20f);

                fixture.Line.ValidateForTest();

                Assert.That(fixture.Line.rectTransform.sizeDelta, Is.EqualTo(initialSize));

                fixture.BuildGeometry();
                Assert.That(fixture.Line.rectTransform.sizeDelta.x, Is.GreaterThan(initialSize.x));
            }
        }

        [Test]
        public void StraightLineMesh_HasExpectedTopologyAndFullThickness()
        {
            using (var fixture = new UILineDrawerFixture())
            using (var vertexHelper = new VertexHelper())
            {
                fixture.Line.Thickness = 4f;
                fixture.Line.UpdatePoints(TestData.StraightLine());

                fixture.Line.Populate(vertexHelper);

                Assert.That(vertexHelper.currentVertCount, Is.EqualTo(4));
                Assert.That(vertexHelper.currentIndexCount, Is.EqualTo(6));

                UIVertex top = default;
                UIVertex bottom = default;
                vertexHelper.PopulateUIVertex(ref top, 0);
                vertexHelper.PopulateUIVertex(ref bottom, 1);

                Assert.That(top.position.y, Is.EqualTo(2f).Within(0.001f));
                Assert.That(bottom.position.y, Is.EqualTo(-2f).Within(0.001f));
                Assert.That(top.position.y - bottom.position.y, Is.EqualTo(4f).Within(0.001f));
            }
        }

        [Test]
        [Category("Regression")]
        public void ShortVerticalUniformLine_RetainsWidthAndDistanceNormal()
        {
            using (var fixture = new UILineDrawerFixture())
            using (var vertices = new VertexHelper())
            {
                fixture.Line.UpdatePoints(new[]
                {
                    new BezierKnot2D(new float2(0f, 0f)),
                    new BezierKnot2D(new float2(0f, 0.1f))
                });
                fixture.Line.SamplingMode = LineSamplingMode.Uniform;
                fixture.Line.UniformSegmentsPerCurve = 256;
                fixture.Line.Thickness = 0.1f;
                fixture.Line.Populate(vertices);

                float maxAbsX = 0f;
                var vertex = new UIVertex();
                for (int i = 0; i < vertices.currentVertCount; i++)
                {
                    vertices.PopulateUIVertex(ref vertex, i);
                    maxAbsX = Mathf.Max(maxAbsX, Mathf.Abs(vertex.position.x));
                }

                Assert.That(maxAbsX, Is.GreaterThan(0.04f));
                Assert.That(fixture.Line.TryGetPointAtDistance(0.05f, out Vector2 position, out Vector2 normal), Is.True);
                Assert.That(position.y, Is.EqualTo(0.05f).Within(0.001f));
                Assert.That(normal.x, Is.EqualTo(-1f).Within(0.001f));
            }
        }

        [Test]
        [Category("Regression")]
        public void ShortUniformLine_IsRaycastableAtItsCenter()
        {
            using (var fixture = new UILineDrawerFixture())
            {
                fixture.Line.UpdatePoints(TestData.StraightLine(0f, 0.1f));
                fixture.Line.SamplingMode = LineSamplingMode.Uniform;
                fixture.Line.UniformSegmentsPerCurve = 256;
                fixture.Line.Thickness = 0.1f;
                fixture.Line.RaycastExtraThickness = 0f;

                Assert.That(fixture.Line.Length, Is.GreaterThan(0f));
                Assert.That(fixture.Line.Raycast(fixture.ScreenPoint(0.05f, 0f), null), Is.True);
            }
        }

        [Test]
        [Category("Regression")]
        public void MovedLine_EntersGraphicRaycasterRectBeforeCanvasRebuild()
        {
            using (var fixture = new UILineDrawerFixture())
            {
                fixture.Line.UpdatePoints(TestData.StraightLine(0f, 10f));
                fixture.Line.Thickness = 2f;
                fixture.Line.RaycastExtraThickness = 0f;
                fixture.BuildGeometry();
                Canvas.ForceUpdateCanvases();

                fixture.Line.UpdatePoints(TestData.StraightLine(100f, 110f));

                Assert.That(
                    RectTransformUtility.RectangleContainsScreenPoint(
                        fixture.Line.rectTransform, fixture.ScreenPoint(105f, 0f), null
                    ),
                    Is.True,
                    "GraphicRaycaster checks the RectTransform before invoking UILineDrawer.Raycast."
                );
            }
        }

        [Test]
        [Category("Regression")]
        public void CurvedLine_EntersGraphicRaycasterRectBeforeCanvasRebuild()
        {
            using (var fixture = new UILineDrawerFixture())
            {
                fixture.Line.UpdatePoints(TestData.StraightLine(0f, 10f));
                fixture.BuildGeometry();
                Canvas.ForceUpdateCanvases();

                fixture.Line.UpdatePoints(new[]
                {
                    new BezierKnot2D(new float2(0f, 0f), float2.zero, new float2(0f, 100f)),
                    new BezierKnot2D(new float2(10f, 0f), new float2(0f, 100f), float2.zero)
                });

                Assert.That(
                    RectTransformUtility.RectangleContainsScreenPoint(
                        fixture.Line.rectTransform, fixture.ScreenPoint(5f, 75f), null
                    ),
                    Is.True
                );
            }
        }

        [Test]
        public void UniformSampling_StraightCurveUsesConfiguredEvenSegments()
        {
            using (var fixture = new UILineDrawerFixture())
            using (var vertexHelper = new VertexHelper())
            {
                fixture.Line.UpdatePoints(TestData.StraightLine(0f, 100f));
                fixture.Line.SamplingMode = LineSamplingMode.Uniform;
                fixture.Line.UniformSegmentsPerCurve = 4;
                fixture.Line.UniformDistribution = UniformDistribution.ArcLength;
                fixture.Line.Thickness = 2f;

                fixture.Line.Populate(vertexHelper);

                Assert.That(vertexHelper.currentVertCount, Is.EqualTo(10));
                Assert.That(vertexHelper.currentIndexCount, Is.EqualTo(24));

                for (int sampleIndex = 0; sampleIndex <= 4; sampleIndex++)
                {
                    UIVertex top = default;
                    UIVertex bottom = default;
                    vertexHelper.PopulateUIVertex(ref top, sampleIndex * 2);
                    vertexHelper.PopulateUIVertex(ref bottom, sampleIndex * 2 + 1);
                    Vector2 center = (top.position + bottom.position) * 0.5f;

                    Assert.That(center.x, Is.EqualTo(sampleIndex * 25f).Within(0.1f));
                    Assert.That(center.y, Is.Zero.Within(0.001f));
                }
            }
        }

        [TestCase(1)]
        [TestCase(8)]
        [TestCase(256)]
        public void UniformParametricSampling_UsesFixedBezierParameterIntervals(int segmentsPerCurve)
        {
            using (var fixture = new UILineDrawerFixture())
            using (var vertexHelper = new VertexHelper())
            {
                var knots = new[]
                {
                    new BezierKnot2D(new float2(0f, 0f), float2.zero, new float2(0f, 100f)),
                    new BezierKnot2D(new float2(100f, 0f), new float2(0f, 100f), float2.zero)
                };
                var curve = new BezierCurve2D(
                    new float2(0f, 0f),
                    new float2(0f, 100f),
                    new float2(100f, 100f),
                    new float2(100f, 0f)
                );
                fixture.Line.UpdatePoints(knots);
                fixture.Line.SamplingMode = LineSamplingMode.Uniform;
                fixture.Line.UniformSegmentsPerCurve = segmentsPerCurve;

                fixture.Line.Populate(vertexHelper);

                for (int sampleIndex = 0; sampleIndex <= segmentsPerCurve; sampleIndex++)
                {
                    UIVertex top = default;
                    UIVertex bottom = default;
                    vertexHelper.PopulateUIVertex(ref top, sampleIndex * 2);
                    vertexHelper.PopulateUIVertex(ref bottom, sampleIndex * 2 + 1);
                    Vector2 center = (top.position + bottom.position) * 0.5f;
                    float2 expected = curve.Evaluate(sampleIndex / (float)segmentsPerCurve);

                    Assert.That(center.x, Is.EqualTo(expected.x).Within(0.01f));
                    Assert.That(center.y, Is.EqualTo(expected.y).Within(0.01f));
                }
            }
        }

        [Test]
        public void UniformSampling_CurvedSamplesAreApproximatelyEvenByArcLength()
        {
            using (var fixture = new UILineDrawerFixture())
            using (var vertexHelper = new VertexHelper())
            {
                fixture.Line.UpdatePoints(
                    new[]
                    {
                        new BezierKnot2D(new float2(0f, 0f), float2.zero, new float2(0f, 100f)),
                        new BezierKnot2D(new float2(100f, 0f), new float2(0f, 100f), float2.zero)
                    }
                );
                fixture.Line.SamplingMode = LineSamplingMode.Uniform;
                fixture.Line.UniformSegmentsPerCurve = 8;
                fixture.Line.UniformDistribution = UniformDistribution.ArcLength;
                fixture.Line.Populate(vertexHelper);

                float shortestSegment = float.PositiveInfinity;
                float longestSegment = 0f;
                Vector2 previousCenter = GetCenter(vertexHelper, 0);
                for (int sampleIndex = 1; sampleIndex <= 8; sampleIndex++)
                {
                    Vector2 center = GetCenter(vertexHelper, sampleIndex);
                    float segmentLength = Vector2.Distance(previousCenter, center);
                    shortestSegment = Mathf.Min(shortestSegment, segmentLength);
                    longestSegment = Mathf.Max(longestSegment, segmentLength);
                    previousCenter = center;
                }

                Assert.That(shortestSegment, Is.GreaterThan(0f));
                Assert.That(longestSegment / shortestSegment, Is.LessThan(1.1f));
            }

            static Vector2 GetCenter(VertexHelper vertexHelper, int sampleIndex)
            {
                UIVertex top = default;
                UIVertex bottom = default;
                vertexHelper.PopulateUIVertex(ref top, sampleIndex * 2);
                vertexHelper.PopulateUIVertex(ref bottom, sampleIndex * 2 + 1);
                return (top.position + bottom.position) * 0.5f;
            }
        }

        [TestCase(UniformDistribution.Parametric)]
        [TestCase(UniformDistribution.ArcLength)]
        [Category("Regression")]
        public void UniformSampling_PointAnimationPreservesTopologyAndCurveJunction(
            UniformDistribution distribution)
        {
            using (var fixture = new UILineDrawerFixture())
            using (var vertexHelper = new VertexHelper())
            {
                var knots = new List<BezierKnot2D>
                {
                    new BezierKnot2D(new float2(0f, 0f), float2.zero, new float2(30f, 0f)),
                    new BezierKnot2D(new float2(100f, 0f), new float2(-30f, 0f), new float2(30f, 0f)),
                    new BezierKnot2D(new float2(200f, 0f), new float2(-30f, 0f), float2.zero)
                };
                fixture.Line.UpdatePoints(knots);
                fixture.Line.SamplingMode = LineSamplingMode.Uniform;
                fixture.Line.UniformSegmentsPerCurve = 8;
                fixture.Line.UniformDistribution = distribution;
                fixture.Line.Populate(vertexHelper);
                int initialRevision = fixture.Line.GeometryRevision;

                Assert.That(vertexHelper.currentVertCount, Is.EqualTo(34));
                Assert.That(vertexHelper.currentIndexCount, Is.EqualTo(96));

                BezierKnot2D changedKnot = knots[1];
                changedKnot.Position.y = 50f;
                fixture.Line.UpdatePoint(1, changedKnot);
                fixture.Line.Populate(vertexHelper);

                Assert.That(vertexHelper.currentVertCount, Is.EqualTo(34));
                Assert.That(vertexHelper.currentIndexCount, Is.EqualTo(96));
                Assert.That(fixture.Line.GeometryRevision, Is.EqualTo(initialRevision + 1));

                UIVertex junctionTop = default;
                UIVertex junctionBottom = default;
                vertexHelper.PopulateUIVertex(ref junctionTop, 16);
                vertexHelper.PopulateUIVertex(ref junctionBottom, 17);
                Vector2 junctionCenter = (junctionTop.position + junctionBottom.position) * 0.5f;
                Assert.That(junctionCenter.x, Is.EqualTo(100f).Within(0.001f));
                Assert.That(junctionCenter.y, Is.EqualTo(50f).Within(0.001f));
            }
        }

        [Test]
        [Category("Regression")]
        public void UniformSampling_GradientIsEvaluatedAtEveryEvenSample()
        {
            using (var fixture = new UILineDrawerFixture())
            using (var vertexHelper = new VertexHelper())
            {
                var gradient = new Gradient();
                gradient.SetKeys(
                    new[]
                    {
                        new GradientColorKey(Color.red, 0f),
                        new GradientColorKey(Color.green, 0.5f),
                        new GradientColorKey(Color.blue, 1f)
                    },
                    new[]
                    {
                        new GradientAlphaKey(1f, 0f),
                        new GradientAlphaKey(1f, 1f)
                    }
                );
                fixture.Line.UpdatePoints(TestData.StraightLine(0f, 100f));
                fixture.Line.SamplingMode = LineSamplingMode.Uniform;
                fixture.Line.UniformSegmentsPerCurve = 4;
                fixture.Line.UseGradient = true;
                fixture.Line.Gradient = gradient;

                fixture.Line.Populate(vertexHelper);

                for (int sampleIndex = 0; sampleIndex <= 4; sampleIndex++)
                {
                    UIVertex top = default;
                    UIVertex bottom = default;
                    vertexHelper.PopulateUIVertex(ref top, sampleIndex * 2);
                    vertexHelper.PopulateUIVertex(ref bottom, sampleIndex * 2 + 1);
                    Vector2 center = (top.position + bottom.position) * 0.5f;
                    Color32 expected = gradient.Evaluate(center.x / 100f);
                    Assert.That(top.color, Is.EqualTo(expected));
                }
            }
        }

        [Test]
        [Category("Regression")]
        public void UniformSampling_EnforcesUiVertexBudget()
        {
            using (var fixture = new UILineDrawerFixture())
            using (var vertexHelper = new VertexHelper())
            {
                fixture.Line.UpdatePoints(TestData.Wave(130));
                fixture.Line.SamplingMode = LineSamplingMode.Uniform;
                fixture.Line.UniformSegmentsPerCurve = 256;

                fixture.Line.Populate(vertexHelper);

                Assert.That(vertexHelper.currentVertCount, Is.EqualTo(63986));
                Assert.That(vertexHelper.currentVertCount, Is.LessThan(65535));
            }
        }

        [Test]
        public void FewerThanTwoPoints_ProducesEmptyMesh()
        {
            using (var fixture = new UILineDrawerFixture())
            using (var vertexHelper = new VertexHelper())
            {
                fixture.Line.UpdatePoints(new[] { new BezierKnot2D(float2.zero) });

                fixture.Line.Populate(vertexHelper);

                Assert.That(vertexHelper.currentVertCount, Is.Zero);
                Assert.That(vertexHelper.currentIndexCount, Is.Zero);
            }
        }

        [Test]
        [Category("Regression")]
        public void DefaultSettings_CenterOfLineIsRaycastable()
        {
            using (var fixture = new UILineDrawerFixture())
            {
                var lineObject = new GameObject("Default UILineDrawer", typeof(RectTransform), typeof(CanvasRenderer));
                lineObject.transform.SetParent(fixture.CanvasObject.transform, false);
                var line = lineObject.AddComponent<TestableUILineDrawer>();
                line.UpdatePoints(TestData.StraightLine());
                line.GetNormalizedPosition(Vector2.zero);
                Vector2 screenPoint = RectTransformUtility.WorldToScreenPoint(null, line.rectTransform.TransformPoint(Vector3.zero));

                Assert.That(line.Raycast(screenPoint, null), Is.True);
            }
        }

        [Test]
        [Category("Regression")]
        public void Raycast_UsesHalfVisualWidthPlusExtraThickness()
        {
            using (var fixture = new UILineDrawerFixture())
            {
                fixture.Line.UpdatePoints(TestData.StraightLine());
                fixture.Line.Thickness = 10f;
                fixture.Line.RaycastExtraThickness = 0f;
                fixture.BuildGeometry();

                Assert.That(fixture.Line.Raycast(fixture.ScreenPoint(0f, 4.9f), null), Is.True);
                Assert.That(fixture.Line.Raycast(fixture.ScreenPoint(0f, 7f), null), Is.False);
            }
        }

        [Test]
        [Category("Regression")]
        public void NormalizedOffsets_AreMeasuredAlongTotalArcLength()
        {
            using (var fixture = new UILineDrawerFixture())
            {
                fixture.Line.UpdatePoints(
                    new List<BezierKnot2D>
                    {
                        new BezierKnot2D(new float2(0f, 0f)),
                        new BezierKnot2D(new float2(100f, 0f)),
                        new BezierKnot2D(new float2(101f, 0f))
                    }
                );
                fixture.Line.Thickness = 1f;
                fixture.Line.RaycastExtraThickness = 0f;
                fixture.Line.OffsetMode = RaycastOffsetMode.Normalized;
                fixture.Line.RaycastStartOffset = 0.5f;
                fixture.Line.RaycastEndOffset = 0f;
                fixture.BuildGeometry();

                Assert.That(
                    fixture.Line.Raycast(fixture.ScreenPoint(75f, 0f), null),
                    Is.True,
                    "75/101 of the arc lies beyond a 50% start exclusion."
                );
            }
        }

        [Test]
        [Category("Regression")]
        public void Raycast_RejectsDisabledGraphic()
        {
            using (var fixture = new UILineDrawerFixture())
            {
                fixture.Line.UpdatePoints(TestData.StraightLine());
                fixture.BuildGeometry();
                fixture.Line.enabled = false;

                Assert.That(fixture.Line.Raycast(fixture.ScreenPoint(0f, 0f), null), Is.False);
            }
        }

        [Test]
        [Category("Regression")]
        public void Raycast_RespectsParentCanvasGroupFilter()
        {
            using (var fixture = new UILineDrawerFixture())
            {
                CanvasGroup group = fixture.CanvasObject.AddComponent<CanvasGroup>();
                group.blocksRaycasts = false;
                fixture.Line.UpdatePoints(TestData.StraightLine());
                fixture.BuildGeometry();

                Assert.That(fixture.Line.Raycast(fixture.ScreenPoint(0f, 0f), null), Is.False);
            }
        }

        [Test]
        [Category("Regression")]
        public void AppearanceAndThicknessChanges_ReuseFlattenedGeometry()
        {
            using (var fixture = new UILineDrawerFixture())
            using (var vertexHelper = new VertexHelper())
            {
                fixture.Line.UpdatePoints(TestData.Wave(12));
                fixture.Line.Populate(vertexHelper);
                int initialRevision = fixture.Line.GeometryRevision;

                fixture.Line.Thickness = 9f;
                fixture.Line.Tiling = 2f;
                fixture.Line.UseGradient = true;
                fixture.Line.UniformSegmentsPerCurve++;
                fixture.Line.UniformDistribution = UniformDistribution.ArcLength;
                fixture.Line.Populate(vertexHelper);

                Assert.That(fixture.Line.GeometryRevision, Is.EqualTo(initialRevision));

                fixture.Line.Subdivisions++;
                fixture.Line.Populate(vertexHelper);
                Assert.That(fixture.Line.GeometryRevision, Is.GreaterThan(initialRevision));

                fixture.Line.SamplingMode = LineSamplingMode.Uniform;
                fixture.Line.Populate(vertexHelper);
                int uniformRevision = fixture.Line.GeometryRevision;

                fixture.Line.Subdivisions++;
                fixture.Line.Populate(vertexHelper);
                Assert.That(fixture.Line.GeometryRevision, Is.EqualTo(uniformRevision));

                fixture.Line.UniformDistribution = UniformDistribution.Parametric;
                fixture.Line.Populate(vertexHelper);
                Assert.That(fixture.Line.GeometryRevision, Is.EqualTo(uniformRevision + 1));

                fixture.Line.UniformSegmentsPerCurve++;
                fixture.Line.Populate(vertexHelper);
                Assert.That(fixture.Line.GeometryRevision, Is.EqualTo(uniformRevision + 2));
            }
        }

        [Test]
        [Category("Regression")]
        public void RepeatedMutations_AreCoalescedUntilGeometryIsConsumed()
        {
            using (var fixture = new UILineDrawerFixture())
            {
                List<BezierKnot2D> knots = TestData.Wave(8);
                fixture.Line.UpdatePoints(knots);
                fixture.BuildGeometry();
                int initialRevision = fixture.Line.GeometryRevision;
                BezierKnot2D changedKnot = knots[4];

                for (int i = 0; i < 3; i++)
                {
                    changedKnot.Position.y += 1f;
                    fixture.Line.UpdatePoint(4, changedKnot);
                }

                Assert.That(fixture.Line.GeometryRevision, Is.EqualTo(initialRevision));

                fixture.BuildGeometry();

                Assert.That(fixture.Line.GeometryRevision, Is.EqualTo(initialRevision + 1));
            }
        }

        [Test]
        [Category("Regression")]
        public void ClosedLine_EmitsJoinedSeamAndRaycastsClosingSegment()
        {
            using (var fixture = new UILineDrawerFixture())
            using (var vertexHelper = new VertexHelper())
            {
                fixture.Line.UpdatePoints(
                    new[]
                    {
                        new BezierKnot2D(new float2(0f, 0f)),
                        new BezierKnot2D(new float2(10f, 0f)),
                        new BezierKnot2D(new float2(0f, 10f))
                    }
                );
                fixture.Line.Thickness = 1f;
                fixture.Line.RaycastExtraThickness = 0f;
                fixture.Line.Closed = true;
                fixture.Line.Populate(vertexHelper);

                Assert.That(vertexHelper.currentVertCount, Is.EqualTo(8));
                Assert.That(vertexHelper.currentIndexCount, Is.EqualTo(18));

                UIVertex firstTop = default;
                UIVertex firstBottom = default;
                UIVertex lastTop = default;
                UIVertex lastBottom = default;
                vertexHelper.PopulateUIVertex(ref firstTop, 0);
                vertexHelper.PopulateUIVertex(ref firstBottom, 1);
                vertexHelper.PopulateUIVertex(ref lastTop, vertexHelper.currentVertCount - 2);
                vertexHelper.PopulateUIVertex(ref lastBottom, vertexHelper.currentVertCount - 1);

                Assert.That(lastTop.position, Is.EqualTo(firstTop.position));
                Assert.That(lastBottom.position, Is.EqualTo(firstBottom.position));
                Assert.That(fixture.Line.Raycast(fixture.ScreenPoint(0f, 5f), null), Is.True);
            }
        }

        [Test]
        [Category("Regression")]
        public void UniformSampling_ClosedLinePreservesFixedTopologyAndJoinedSeam()
        {
            using (var fixture = new UILineDrawerFixture())
            using (var vertexHelper = new VertexHelper())
            {
                fixture.Line.UpdatePoints(
                    new[]
                    {
                        new BezierKnot2D(new float2(0f, 0f)),
                        new BezierKnot2D(new float2(10f, 0f)),
                        new BezierKnot2D(new float2(0f, 10f))
                    }
                );
                fixture.Line.Closed = true;
                fixture.Line.SamplingMode = LineSamplingMode.Uniform;
                fixture.Line.UniformSegmentsPerCurve = 4;
                fixture.Line.Populate(vertexHelper);

                Assert.That(vertexHelper.currentVertCount, Is.EqualTo(26));
                Assert.That(vertexHelper.currentIndexCount, Is.EqualTo(72));

                UIVertex firstTop = default;
                UIVertex firstBottom = default;
                UIVertex lastTop = default;
                UIVertex lastBottom = default;
                vertexHelper.PopulateUIVertex(ref firstTop, 0);
                vertexHelper.PopulateUIVertex(ref firstBottom, 1);
                vertexHelper.PopulateUIVertex(ref lastTop, vertexHelper.currentVertCount - 2);
                vertexHelper.PopulateUIVertex(ref lastBottom, vertexHelper.currentVertCount - 1);

                Assert.That(lastTop.position, Is.EqualTo(firstTop.position));
                Assert.That(lastBottom.position, Is.EqualTo(firstBottom.position));
            }
        }

        [Test]
        [Category("Regression")]
        public void MeshVertices_StayInsideCalculatedBoundsAtSharpMiter()
        {
            using (var fixture = new UILineDrawerFixture())
            using (var vertexHelper = new VertexHelper())
            {
                fixture.Line.UpdatePoints(
                    new[]
                    {
                        new BezierKnot2D(new float2(0f, 0f)),
                        new BezierKnot2D(new float2(10f, 0f)),
                        new BezierKnot2D(new float2(0.1f, 0.1f))
                    }
                );
                fixture.Line.Thickness = 10f;
                fixture.Line.RaycastExtraThickness = 0f;
                fixture.Line.Populate(vertexHelper);
                fixture.BuildGeometry();

                Rect rect = fixture.Line.rectTransform.rect;
                for (int i = 0; i < vertexHelper.currentVertCount; i++)
                {
                    UIVertex vertex = default;
                    vertexHelper.PopulateUIVertex(ref vertex, i);
                    Assert.That(rect.Contains(vertex.position), Is.True, $"Vertex {i} lies outside {rect}.");
                }
            }
        }

        [Test]
        [Category("Regression")]
        public void CurvedJoint_PreservesFullWidthAcrossBothSegments()
        {
            using (var fixture = new UILineDrawerFixture())
            using (var vertexHelper = new VertexHelper())
            {
                fixture.Line.UpdatePoints(
                    new[]
                    {
                        new BezierKnot2D(new float2(0f, 0f)),
                        new BezierKnot2D(new float2(10f, 0f)),
                        new BezierKnot2D(new float2(20f, 5f))
                    }
                );
                fixture.Line.Thickness = 10f;
                fixture.Line.Populate(vertexHelper);

                UIVertex joinTop = default;
                vertexHelper.PopulateUIVertex(ref joinTop, 2);
                Vector2 joinOffset = (Vector2)joinTop.position - new Vector2(10f, 0f);
                Vector2 incomingNormal = Vector2.up;
                Vector2 outgoing = new Vector2(10f, 5f).normalized;
                Vector2 outgoingNormal = new Vector2(-outgoing.y, outgoing.x);

                Assert.That(Vector2.Dot(joinOffset, incomingNormal), Is.EqualTo(5f).Within(0.001f));
                Assert.That(Vector2.Dot(joinOffset, outgoingNormal), Is.EqualTo(5f).Within(0.001f));
            }
        }

        [TestCase(LineSamplingMode.Adaptive)]
        [TestCase(LineSamplingMode.Uniform)]
        [Category("Regression")]
        public void Raycast_UsesTheSameSampledGeometryAsTheMesh(LineSamplingMode samplingMode)
        {
            using (var fixture = new UILineDrawerFixture())
            using (var vertexHelper = new VertexHelper())
            {
                fixture.Line.UpdatePoints(
                    new[]
                    {
                        new BezierKnot2D(new float2(0f, 0f), float2.zero, new float2(0f, 100f)),
                        new BezierKnot2D(new float2(100f, 0f), new float2(0f, 100f), float2.zero)
                    }
                );
                fixture.Line.SamplingMode = samplingMode;
                fixture.Line.Subdivisions = 1;
                fixture.Line.UniformSegmentsPerCurve = 2;
                fixture.Line.Thickness = 0.2f;
                fixture.Line.RaycastExtraThickness = 0f;
                fixture.Line.Populate(vertexHelper);

                Vector2 bestMidpoint = default;
                float largestExactDistance = 0f;
                for (int i = 0; i < vertexHelper.currentVertCount - 2; i += 2)
                {
                    UIVertex topA = default;
                    UIVertex bottomA = default;
                    UIVertex topB = default;
                    UIVertex bottomB = default;
                    vertexHelper.PopulateUIVertex(ref topA, i);
                    vertexHelper.PopulateUIVertex(ref bottomA, i + 1);
                    vertexHelper.PopulateUIVertex(ref topB, i + 2);
                    vertexHelper.PopulateUIVertex(ref bottomB, i + 3);
                    Vector2 centerA = (topA.position + bottomA.position) * 0.5f;
                    Vector2 centerB = (topB.position + bottomB.position) * 0.5f;
                    Vector2 midpoint = (centerA + centerB) * 0.5f;
                    Vector2 exact = fixture.Line.Spline.GetClosestPoint(midpoint, 128, 10);
                    float distance = Vector2.Distance(midpoint, exact);
                    if (distance > largestExactDistance)
                    {
                        largestExactDistance = distance;
                        bestMidpoint = midpoint;
                    }
                }

                Assert.That(largestExactDistance, Is.GreaterThan(fixture.Line.Thickness * 0.5f));
                Assert.That(fixture.Line.Raycast(fixture.ScreenPoint(bestMidpoint.x, bestMidpoint.y), null), Is.True);
            }
        }

        [Test]
        public void RaycastOffsets_AreInclusiveAtBoundariesAndEmptyWhenTheyMeet()
        {
            using (var fixture = new UILineDrawerFixture())
            {
                fixture.Line.UpdatePoints(TestData.StraightLine(0f, 10f));
                fixture.Line.Thickness = 1f;
                fixture.Line.RaycastExtraThickness = 0f;
                fixture.Line.OffsetMode = RaycastOffsetMode.Normalized;
                fixture.Line.RaycastStartOffset = 0.25f;
                fixture.Line.RaycastEndOffset = 0.25f;

                Assert.That(fixture.Line.Raycast(fixture.ScreenPoint(2.5f, 0f), null), Is.True);
                Assert.That(fixture.Line.Raycast(fixture.ScreenPoint(7.5f, 0f), null), Is.True);
                Assert.That(fixture.Line.Raycast(fixture.ScreenPoint(2.49f, 0f), null), Is.False);

                fixture.Line.RaycastStartOffset = 0.5f;
                fixture.Line.RaycastEndOffset = 0.5f;
                Assert.That(fixture.Line.Raycast(fixture.ScreenPoint(5f, 0f), null), Is.False);
            }
        }

        [TestCase(LineSamplingMode.Adaptive)]
        [TestCase(LineSamplingMode.Uniform)]
        [Category("Performance")]
        public void CachedMeshAndQueries_DoNotAllocateManagedMemoryAfterWarmup(LineSamplingMode samplingMode)
        {
            using (var fixture = new UILineDrawerFixture())
            using (var vertexHelper = new VertexHelper())
            {
                fixture.Line.UpdatePoints(TestData.Wave(32));
                fixture.Line.SamplingMode = samplingMode;
                fixture.Line.Subdivisions = 5;
                fixture.Line.UniformSegmentsPerCurve = 16;
                Vector2 screenPoint = fixture.ScreenPoint(120f, 0f);

                for (int i = 0; i < 16; i++)
                {
                    fixture.Line.Populate(vertexHelper);
                    fixture.Line.GetNormalizedPosition(Vector2.zero);
                    fixture.Line.Raycast(screenPoint, null);
                }

                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 100; i++)
                {
                    fixture.Line.Populate(vertexHelper);
                    fixture.Line.GetNormalizedPosition(Vector2.zero);
                    fixture.Line.Raycast(screenPoint, null);
                }

                long allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - before;
                Assert.That(allocatedBytes, Is.Zero);
            }
        }

        [TestCase(UniformDistribution.Parametric)]
        [TestCase(UniformDistribution.ArcLength)]
        [Category("Performance")]
        public void UniformPointAnimation_DoesNotAllocateManagedMemoryAfterWarmup(
            UniformDistribution distribution)
        {
            using (var fixture = new UILineDrawerFixture())
            using (var vertexHelper = new VertexHelper())
            {
                List<BezierKnot2D> knots = TestData.Wave(32);
                fixture.Line.UpdatePoints(knots);
                fixture.Line.SamplingMode = LineSamplingMode.Uniform;
                fixture.Line.UniformSegmentsPerCurve = 16;
                fixture.Line.UniformDistribution = distribution;
                int changedIndex = knots.Count / 2;
                BezierKnot2D changedKnot = knots[changedIndex];
                float baseY = changedKnot.Position.y;

                for (int i = 0; i < 16; i++)
                {
                    changedKnot.Position.y = baseY + ((i & 1) == 0 ? 0.25f : -0.25f);
                    fixture.Line.UpdatePoint(changedIndex, changedKnot);
                    fixture.Line.Populate(vertexHelper);
                }

                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 100; i++)
                {
                    changedKnot.Position.y = baseY + ((i & 1) == 0 ? 0.25f : -0.25f);
                    fixture.Line.UpdatePoint(changedIndex, changedKnot);
                    fixture.Line.Populate(vertexHelper);
                }

                long allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - before;
                Assert.That(allocatedBytes, Is.Zero);
            }
        }
    }
}
