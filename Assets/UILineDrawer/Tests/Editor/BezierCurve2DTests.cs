using NUnit.Framework;
using Unity.Mathematics;

namespace Maro.UILineDrawer.Tests
{
    [TestFixture]
    [Category("Contract")]
    public sealed class BezierCurve2DTests
    {
        private static readonly BezierCurve2D Curve = new BezierCurve2D(
            new float2(0f, 0f),
            new float2(1f, 2f),
            new float2(3f, 2f),
            new float2(4f, 0f)
        );

        [Test]
        public void Evaluate_ClampsToEndpoints()
        {
            AssertFloat2(Curve.P0, Curve.Evaluate(-1f));
            AssertFloat2(Curve.P3, Curve.Evaluate(2f));
        }

        [Test]
        public void EvaluateDerivative_ReturnsEndpointTangents()
        {
            AssertFloat2(3f * (Curve.P1 - Curve.P0), Curve.EvaluateDerivative(0f));
            AssertFloat2(3f * (Curve.P3 - Curve.P2), Curve.EvaluateDerivative(1f));
        }

        [Test]
        public void Evaluate_AtHalf_ReturnsCubicBezierPosition()
        {
            AssertFloat2(new float2(2f, 1.5f), Curve.Evaluate(0.5f));
        }

        private static void AssertFloat2(float2 expected, float2 actual, float tolerance = 0.0001f)
        {
            Assert.That(actual.x, Is.EqualTo(expected.x).Within(tolerance));
            Assert.That(actual.y, Is.EqualTo(expected.y).Within(tolerance));
        }
    }
}