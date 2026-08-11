using System.Collections.Generic;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

namespace Maro.UILineDrawer.Tests
{
    [TestFixture]
    [Category("Contract")]
    public sealed class Spline2DTests
    {
        [Test]
        public void CurveCount_ReflectsOpenAndClosedTopology()
        {
            Spline2D spline = CreateSpline(0f, 10f, 20f);

            Assert.That(spline.GetCurveCount(), Is.EqualTo(2));

            spline.Closed = true;

            Assert.That(spline.GetCurveCount(), Is.EqualTo(3));
        }

        [Test]
        public void Evaluate_UsesEqualParameterRangePerCurve()
        {
            Spline2D spline = CreateSpline(0f, 10f, 30f);

            spline.Evaluate(0.5f, out float2 position, out _);

            Assert.That(position.x, Is.EqualTo(10f).Within(0.0001f));
            Assert.That(position.y, Is.EqualTo(0f).Within(0.0001f));
        }

        [Test]
        public void GetLength_ReturnsStraightLineLength()
        {
            Spline2D spline = CreateSpline(-10f, 10f);

            Assert.That(spline.GetLength(32), Is.EqualTo(20f).Within(0.001f));
        }

        [Test]
        public void GetClosestPoint_ReturnsPositionAndNormalizedParameter()
        {
            Spline2D spline = CreateSpline(0f, 10f);

            Vector2 point = spline.GetClosestPoint(new Vector2(5f, 4f), out float t, 32, 8);

            Assert.That(point.x, Is.EqualTo(5f).Within(0.05f));
            Assert.That(point.y, Is.EqualTo(0f).Within(0.001f));
            Assert.That(t, Is.EqualTo(0.5f).Within(0.01f));
        }

        [Test]
        public void KnotMutation_InvalidatesCurveAndLengthCaches()
        {
            Spline2D spline = CreateSpline(0f, 10f);
            Assert.That(spline.GetLength(16), Is.EqualTo(10f).Within(0.001f));

            spline[1] = new BezierKnot2D(new float2(25f, 0f));

            Assert.That(spline.GetCurve(0).P3.x, Is.EqualTo(25f));
            Assert.That(spline.GetLength(16), Is.EqualTo(25f).Within(0.001f));
        }

        [Test]
        [Category("Regression")]
        public void SetKnots_CopiesCallerListAndPreventsUnobservableMutation()
        {
            List<BezierKnot2D> source = TestData.StraightLine(0f, 10f);
            var spline = new Spline2D();
            spline.SetKnots(source);

            source[1] = new BezierKnot2D(new float2(100f, 0f));

            Assert.That(spline.GetCurve(0).P3.x, Is.EqualTo(10f));
            Assert.That(spline.GetLength(16), Is.EqualTo(10f).Within(0.001f));
        }

        [Test]
        public void EmptySpline_EvaluatesToStableDefaults()
        {
            var spline = new Spline2D();

            spline.Evaluate(0.5f, out float2 position, out float2 normal);
            Vector2 closest = spline.GetClosestPoint(new Vector2(2f, 3f), out float t);

            Assert.That(position, Is.EqualTo(float2.zero));
            Assert.That(normal, Is.EqualTo(new float2(0f, 1f)));
            Assert.That(closest, Is.EqualTo(Vector2.zero));
            Assert.That(t, Is.Zero);
        }

        private static Spline2D CreateSpline(params float[] xPositions)
        {
            var knots = new List<BezierKnot2D>(xPositions.Length);
            foreach (float x in xPositions)
            {
                knots.Add(new BezierKnot2D(new float2(x, 0f)));
            }

            var spline = new Spline2D();
            spline.SetKnots(knots);
            return spline;
        }
    }
}
