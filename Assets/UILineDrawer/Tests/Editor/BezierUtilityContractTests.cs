using System.Collections.Generic;
using NUnit.Framework;
using Unity.Mathematics;

namespace Maro.UILineDrawer.Tests
{
    [TestFixture]
    [Category("Contract")]
    public sealed class BezierUtilityContractTests
    {
        [Test]
        public void StraightCurve_ProducesOnlyItsEndpoints()
        {
            var spline = new Spline2D();
            spline.SetKnots(TestData.StraightLine());
            var points = new List<float2>();

            BezierUtility.GenerateOptimizedSplinePoints(spline, points, 9);

            Assert.That(points, Has.Count.EqualTo(2));
            Assert.That(points[0], Is.EqualTo(new float2(-10f, 0f)));
            Assert.That(points[1], Is.EqualTo(new float2(10f, 0f)));
        }

        [Test]
        public void CurvedSpline_PreservesEndpointsAndAddsAdaptiveSamples()
        {
            var knots = new List<BezierKnot2D>
            {
                new BezierKnot2D(new float2(0f, 0f), float2.zero, new float2(3f, 8f)),
                new BezierKnot2D(new float2(10f, 0f), new float2(-3f, 8f), float2.zero)
            };
            var spline = new Spline2D();
            spline.SetKnots(knots);
            var points = new List<float2>();

            BezierUtility.GenerateOptimizedSplinePoints(spline, points, 5);

            Assert.That(points.Count, Is.GreaterThan(2));
            Assert.That(points[0], Is.EqualTo(new float2(0f, 0f)));
            Assert.That(points[points.Count - 1], Is.EqualTo(new float2(10f, 0f)));
        }

        [Test]
        [Category("Regression")]
        public void CollinearReversal_IsNotCollapsedToTheEndpointChord()
        {
            var knots = new List<BezierKnot2D>
            {
                new BezierKnot2D(new float2(0f, 0f), float2.zero, new float2(10f, 0f)),
                new BezierKnot2D(new float2(1f, 0f), new float2(-11f, 0f), float2.zero)
            };
            var spline = new Spline2D();
            spline.SetKnots(knots);
            var points = new List<float2>();
            const int subdivisions = 9;

            BezierUtility.GenerateOptimizedSplinePoints(spline, points, subdivisions);

            Assert.That(points.Count, Is.GreaterThan(2), "A reversal needs interior samples.");

            BezierCurve2D curve = spline.GetCurve(0);
            float maximumError = 0f;
            for (int i = 0; i <= 256; i++)
            {
                float2 sample = curve.Evaluate(i / 256f);
                maximumError = math.max(maximumError, DistanceToPolyline(sample, points));
            }

            float expectedTolerance = 2f / subdivisions;
            Assert.That(maximumError, Is.LessThanOrEqualTo(expectedTolerance + 0.001f));
        }

        [Test]
        [Category("Regression")]
        public void DegenerateChordCusp_StaysWithinFlatteningTolerance()
        {
            var spline = new Spline2D();
            spline.SetKnots(
                new List<BezierKnot2D>
                {
                    new BezierKnot2D(new float2(0f, 0f), float2.zero, new float2(0f, 100f)),
                    new BezierKnot2D(new float2(0f, 0f), new float2(0f, -100f), float2.zero)
                }
            );
            var points = new List<float2>();
            const int subdivisions = 9;

            BezierUtility.GenerateOptimizedSplinePoints(spline, points, subdivisions);

            Assert.That(points.Count, Is.GreaterThan(2), "A cusp with coincident endpoints needs interior samples.");

            BezierCurve2D curve = spline.GetCurve(0);
            float maximumError = 0f;
            for (int i = 0; i <= 4096; i++)
            {
                float2 sample = curve.Evaluate(i / 4096f);
                maximumError = math.max(maximumError, DistanceToPolyline(sample, points));
            }

            float expectedTolerance = 2f / subdivisions;
            Assert.That(maximumError, Is.LessThanOrEqualTo(expectedTolerance + 0.001f));
        }

        [Test]
        [Category("Regression")]
        public void NearCollinearOvershoot_IsNotCollapsedToTheEndpointChord()
        {
            var spline = new Spline2D();
            spline.SetKnots(
                new List<BezierKnot2D>
                {
                    new BezierKnot2D(new float2(0f, 0f), float2.zero, new float2(1100f, 0.1f)),
                    new BezierKnot2D(new float2(1000f, 0f), new float2(-1000f, 0.1f), float2.zero)
                }
            );
            var points = new List<float2>();

            BezierUtility.GenerateOptimizedSplinePoints(spline, points, 9);

            Assert.That(points.Count, Is.GreaterThan(2));
            bool hasBacktrackingSample = false;
            for (int i = 1; i < points.Count; i++)
            {
                if (points[i].x < points[i - 1].x)
                {
                    hasBacktrackingSample = true;
                    break;
                }
            }

            Assert.That(hasBacktrackingSample, Is.True, "The near-collinear reversal must survive flattening.");
        }

        [Test]
        public void GeneratedPointBudget_IsRespectedAndEndpointIsPreserved()
        {
            var spline = new Spline2D();
            spline.SetKnots(
                new List<BezierKnot2D>
                {
                    new BezierKnot2D(new float2(0f, 0f), float2.zero, new float2(900000000f, 900000000f)),
                    new BezierKnot2D(new float2(1f, 0f), new float2(-900000000f, 900000000f), float2.zero)
                }
            );
            var points = new List<float2>();

            BezierUtility.GenerateOptimizedSplinePoints(spline, points, 9);

            Assert.That(points.Count, Is.LessThanOrEqualTo(32000));
            Assert.That(points[0], Is.EqualTo(new float2(0f, 0f)));
            Assert.That(points[points.Count - 1], Is.EqualTo(new float2(1f, 0f)));
            Assert.That(points.TrueForAll(point => math.all(math.isfinite(point))), Is.True);
        }

        [Test]
        public void UnsafeFiniteCoordinates_AreRejectedInsteadOfProducingNonFinitePoints()
        {
            var spline = new Spline2D();
            spline.SetKnots(
                new List<BezierKnot2D>
                {
                    new BezierKnot2D(new float2(float.MaxValue, 0f)),
                    new BezierKnot2D(new float2(float.MaxValue, 1f))
                }
            );
            var points = new List<float2>();

            BezierUtility.GenerateOptimizedSplinePoints(spline, points, 9);

            Assert.That(points, Is.Empty);
        }

        [Test]
        [Category("Regression")]
        public void AdaptiveCurve_StaysWithinToleranceAcrossSteepTurns()
        {
            var spline = new Spline2D();
            spline.SetKnots(new List<BezierKnot2D>
            {
                new BezierKnot2D(float2.zero, float2.zero, new float2(0f, 90f)),
                new BezierKnot2D(new float2(20f, 0f), new float2(-20f, -80f), float2.zero)
            });
            var points = new List<float2>();
            BezierCurve2D curve = spline.GetCurve(0);
            for (int quality = 1; quality <= 9; quality++)
            {
                BezierUtility.GenerateOptimizedSplinePoints(spline, points, quality);
                float error = 0f;
                for (int i = 0; i <= 256; i++)
                {
                    error = math.max(error, DistanceToPolyline(curve.Evaluate(i / 256f), points));
                }
                Assert.That(error, Is.LessThanOrEqualTo(2f / quality + 0.001f));
            }
        }

        private static float DistanceToPolyline(float2 point, IReadOnlyList<float2> polyline)
        {
            float minimumDistanceSq = float.MaxValue;

            for (int i = 0; i < polyline.Count - 1; i++)
            {
                float2 start = polyline[i];
                float2 segment = polyline[i + 1] - start;
                float segmentLengthSq = math.lengthsq(segment);
                float t = segmentLengthSq > 0f ? math.saturate(math.dot(point - start, segment) / segmentLengthSq) : 0f;
                minimumDistanceSq = math.min(minimumDistanceSq, math.distancesq(point, start + segment * t));
            }

            return math.sqrt(minimumDistanceSq);
        }
    }
}
