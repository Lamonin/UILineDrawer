using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.UI;

namespace Maro.UILineDrawer.Tests
{
    internal static class TestData
    {
        public static List<BezierKnot2D> StraightLine(float start = -10f, float end = 10f)
        {
            return new List<BezierKnot2D>
            {
                new BezierKnot2D(new float2(start, 0f)),
                new BezierKnot2D(new float2(end, 0f))
            };
        }

        public static List<BezierKnot2D> Wave(int knotCount, float spacing = 12f)
        {
            var knots = new List<BezierKnot2D>(knotCount);
            float tangentLength = spacing / 3f;

            for (int i = 0; i < knotCount; i++)
            {
                float y = math.sin(i * 0.8f) * 8f;
                knots.Add(new BezierKnot2D(new float2(i * spacing, y), new float2(-tangentLength, -2f), new float2(tangentLength, 2f)));
            }

            return knots;
        }
    }

    public sealed class TestableUILineDrawer : UILineDrawer
    {
        public int GeometryRevision => GeometryCacheRevision;

        public void Populate(VertexHelper vertexHelper)
        {
            base.OnPopulateMesh(vertexHelper);
        }

        public void ApplyAnimationForTest()
        {
            base.OnDidApplyAnimationProperties();
        }

        public void ValidateForTest()
        {
            base.OnValidate();
        }
    }

    internal sealed class UILineDrawerFixture : IDisposable
    {
        public GameObject CanvasObject { get; }
        public TestableUILineDrawer Line { get; }

        public UILineDrawerFixture()
        {
            CanvasObject = new GameObject("UILineDrawer Test Canvas", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));

            Canvas canvas = CanvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;

            var lineObject = new GameObject("UILineDrawer Test Line", typeof(RectTransform), typeof(CanvasRenderer));
            lineObject.transform.SetParent(CanvasObject.transform, false);
            Line = lineObject.AddComponent<TestableUILineDrawer>();
            Line.RaycastStartOffset = 0f;
            Line.RaycastEndOffset = 0f;
        }

        public Vector2 ScreenPoint(float x, float y)
        {
            Vector3 worldPoint = Line.rectTransform.TransformPoint(new Vector3(x, y, 0f));
            return RectTransformUtility.WorldToScreenPoint(null, worldPoint);
        }

        public void BuildGeometry()
        {
            Line.GetNormalizedPosition(Vector2.zero);
        }

        public void Dispose()
        {
            if (CanvasObject != null)
            {
                UnityEngine.Object.DestroyImmediate(CanvasObject);
            }
        }
    }
}
