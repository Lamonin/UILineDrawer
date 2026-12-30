using System.Collections.Generic;
using Unity.Mathematics;
using Unity.Profiling;
using UnityEngine.UI;

namespace Maro.UILineDrawer.RuntimePerformanceTests
{
    internal static class RuntimePerformanceData
    {
        public static List<BezierKnot2D> Wave(int knotCount, float spacing = 12f)
        {
            var knots = new List<BezierKnot2D>(knotCount);
            float tangentLength = spacing / 3f;

            for (int i = 0; i < knotCount; i++)
            {
                float y = math.sin(i * 0.8f) * 8f;
                knots.Add(
                    new BezierKnot2D(
                        new float2(i * spacing, y),
                        new float2(-tangentLength, -2f),
                        new float2(tangentLength, 2f)
                    )
                );
            }

            return knots;
        }

        public static Spline2D CreateSpline(int knotCount)
        {
            var spline = new Spline2D();
            spline.SetKnots(Wave(knotCount));
            return spline;
        }
    }

    public sealed class RuntimePerformanceLine : UILineDrawer
    {
        private static readonly ProfilerMarker GraphicRebuildMarker = new ProfilerMarker("UILineDrawer.Graphic.Rebuild");

        public void Populate(VertexHelper vertexHelper)
        {
            base.OnPopulateMesh(vertexHelper);
        }

        public override void Rebuild(CanvasUpdate update)
        {
            using (GraphicRebuildMarker.Auto())
            {
                base.Rebuild(update);
            }
        }
    }
}
