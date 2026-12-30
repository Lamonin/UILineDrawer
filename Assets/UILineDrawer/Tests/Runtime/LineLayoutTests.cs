using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace Maro.UILineDrawer.Tests
{
    [Category("Regression")]
    public sealed class LineLayoutTests
    {
        [UnityTest]
        public IEnumerator StretchedLine_PreservesOriginMeshAndPointerTarget()
        {
            var root = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
            var events = EventSystem.current;
            bool ownsEvents = events == null;
            if (ownsEvents) events = new GameObject("Events", typeof(EventSystem)).GetComponent<EventSystem>();
            try
            {
                root.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
                var caster = root.GetComponent<GraphicRaycaster>();
                var parent = new GameObject("Parent", typeof(RectTransform)).GetComponent<RectTransform>();
                parent.SetParent(root.transform, false);
                parent.sizeDelta = new Vector2(400, 200);
                var rect = new GameObject("Line", typeof(RectTransform)).GetComponent<RectTransform>();
                rect.SetParent(parent, false);
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                var line = rect.gameObject.AddComponent<UILineDrawer>();
                yield return null;
                Vector3 origin = rect.localPosition;
                line.TranslatePoints(new Vector2(25, 0));
                var results = new List<RaycastResult>();
                foreach (float width in new[] { 400f, 320f, 200f, 400f })
                {
                    parent.sizeDelta = new Vector2(width, 200);
                    yield return null;
                    Canvas.ForceUpdateCanvases();
                    Assert.AreEqual(origin, rect.localPosition);
                    Assert.IsTrue(rect.rect.Contains(new Vector2(70, 0)));
                    Assert.AreEqual(4, line.canvasRenderer.GetMesh().vertexCount);
                    var screen = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(new Vector3(70, 0)));
                    results.Clear();
                    caster.Raycast(new PointerEventData(events) { position = screen }, results);
                    Assert.IsTrue(results.Exists(r => r.gameObject == line.gameObject));
                }
            }
            finally
            {
                Object.Destroy(root);
                if (ownsEvents) Object.Destroy(events.gameObject);
            }
        }
    }
}
