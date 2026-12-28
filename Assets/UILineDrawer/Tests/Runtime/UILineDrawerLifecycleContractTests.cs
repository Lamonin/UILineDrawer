using System.Collections;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace Maro.UILineDrawer.Tests
{
    [TestFixture]
    [Category("Contract")]
    public sealed class UILineDrawerLifecycleContractTests
    {
        private GameObject _canvasObject;
        private LifecycleTestLine _line;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _canvasObject = new GameObject("UILineDrawer PlayMode Test Canvas", typeof(RectTransform), typeof(Canvas));
            _canvasObject.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;

            var lineObject = new GameObject("UILineDrawer PlayMode Test Line", typeof(RectTransform), typeof(CanvasRenderer));
            lineObject.transform.SetParent(_canvasObject.transform, false);
            _line = lineObject.AddComponent<LifecycleTestLine>();
            _line.RaycastStartOffset = 0f;
            _line.RaycastEndOffset = 0f;
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_canvasObject != null)
            {
                Object.Destroy(_canvasObject);
            }

            yield return null;
        }

        [UnityTest]
        [Category("Regression")]
        public IEnumerator PublicSplineMutation_InvalidatesBoundsOnNextFrame()
        {
            _line.UpdatePoints(
                new[]
                {
                    new BezierKnot2D(new float2(0f, 0f)),
                    new BezierKnot2D(new float2(10f, 0f))
                }
            );
            yield return null;
            Canvas.ForceUpdateCanvases();
            float initialWidth = _line.rectTransform.sizeDelta.x;

            _line.Spline.Add(new BezierKnot2D(new float2(100f, 0f)));
            yield return null;
            Canvas.ForceUpdateCanvases();

            Assert.That(_line.rectTransform.sizeDelta.x, Is.GreaterThan(initialWidth + 80f));
        }

        [UnityTest]
        [Category("Regression")]
        public IEnumerator RepeatedMutations_AreCoalescedBeforeCanvasRebuild()
        {
            _line.UpdatePoints(
                new[]
                {
                    new BezierKnot2D(new float2(0f, 0f)),
                    new BezierKnot2D(new float2(10f, 0f))
                }
            );
            Canvas.ForceUpdateCanvases();
            int initialRevision = _line.GeometryRevision;

            _line.UpdatePoint(1, new BezierKnot2D(new float2(20f, 0f)));
            _line.UpdatePoint(1, new BezierKnot2D(new float2(40f, 0f)));
            _line.UpdatePoint(1, new BezierKnot2D(new float2(100f, 0f)));

            Assert.That(_line.GeometryRevision, Is.EqualTo(initialRevision));

            Canvas.ForceUpdateCanvases();

            Assert.That(_line.GeometryRevision, Is.EqualTo(initialRevision + 1));
            Assert.That(_line.rectTransform.sizeDelta.x, Is.GreaterThan(100f));
            yield return null;
        }

        [UnityTest]
        [Category("Regression")]
        public IEnumerator RaycastExtraThickness_InvalidatesBoundsOnNextFrame()
        {
            _line.UpdatePoints(
                new[]
                {
                    new BezierKnot2D(new float2(0f, 0f)),
                    new BezierKnot2D(new float2(10f, 0f))
                }
            );
            _line.RaycastExtraThickness = 0f;
            yield return null;
            Canvas.ForceUpdateCanvases();
            float initialWidth = _line.rectTransform.sizeDelta.x;

            _line.RaycastExtraThickness = 10f;
            yield return null;
            Canvas.ForceUpdateCanvases();

            Assert.That(_line.rectTransform.sizeDelta.x, Is.EqualTo(initialWidth + 20f).Within(0.01f));
        }

        [UnityTest]
        [Category("Regression")]
        public IEnumerator MovingLine_RespectsRectMaskAndRebuildsAfterUnclipping()
        {
            var mask = new GameObject("Mask", typeof(RectTransform), typeof(RectMask2D));
            mask.transform.SetParent(_canvasObject.transform, false);
            ((RectTransform)mask.transform).sizeDelta = new Vector2(40, 40);
            _line.transform.SetParent(mask.transform, false);
            _line.UpdatePoints(new[] { new BezierKnot2D(new float2(-50, 0)), new BezierKnot2D(new float2(50, 0)) });
            yield return null;
            Canvas.ForceUpdateCanvases();

            Assert.IsTrue(Hit(0));
            Assert.IsFalse(Hit(35));
            _line.rectTransform.anchoredPosition = new Vector2(100, 0);
            Canvas.ForceUpdateCanvases();
            Assert.IsTrue(_line.canvasRenderer.cull);

            _line.UpdatePoints(new[] { new BezierKnot2D(new float2(-110, 0)), new BezierKnot2D(new float2(-90, 0)) });
            yield return null;
            Canvas.ForceUpdateCanvases();
            Assert.IsFalse(_line.canvasRenderer.cull);
            Assert.IsTrue(Hit(-100));

            bool Hit(float x)
            {
                var world = _line.rectTransform.TransformPoint(new Vector3(x, 0));
                return _line.Raycast(RectTransformUtility.WorldToScreenPoint(null, world), null);
            }
        }

        [UnityTest]
        [Category("Regression")]
        public IEnumerator SplineMutationWhileDisabled_IsAppliedAfterReenable()
        {
            _line.UpdatePoints(
                new[]
                {
                    new BezierKnot2D(new float2(0f, 0f)),
                    new BezierKnot2D(new float2(10f, 0f)),
                    new BezierKnot2D(new float2(10f, 10f))
                }
            );
            yield return null;
            Canvas.ForceUpdateCanvases();
            float initialLength = _line.Length;

            _line.enabled = false;
            _line.Spline[1] = new BezierKnot2D(new float2(100f, 0f));
            _line.Spline.Closed = true;
            _line.enabled = true;
            yield return null;
            Canvas.ForceUpdateCanvases();

            Assert.That(_line.Closed, Is.True);
            Assert.That(_line.Length, Is.GreaterThan(initialLength + 100f));
            Assert.That(_line.rectTransform.sizeDelta.x, Is.GreaterThan(100f));
        }
    }

    public sealed class LifecycleTestLine : UILineDrawer
    {
        public int GeometryRevision => GeometryCacheRevision;
    }
}
