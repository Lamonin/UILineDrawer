using NUnit.Framework;
using Unity.PerformanceTesting;
using UnityEngine;

namespace Maro.UILineDrawer.PerformanceTests
{
    [Category("Performance")]
    public sealed class LineEditingPerformanceTests
    {
        [Test, Performance]
        [TestCase(32, true)]
        [TestCase(32, false)]
        [TestCase(1024, true)]
        [TestCase(1024, false)]
        public void MoveAllPoints(int count, bool batch)
        {
            var obj = new GameObject("Line edits", typeof(RectTransform), typeof(UILineDrawer));
            try
            {
                var line = obj.GetComponent<UILineDrawer>();
                var positions = new Vector2[count];
                for (int i = 0; i < count; i++) positions[i] = new Vector2(i, 0);
                line.SetPositions(positions);
                Canvas.ForceUpdateCanvases();

                Measure.Method(() =>
                {
                    for (int i = 0; i < count; i++)
                    {
                        positions[i].y = 1f - positions[i].y;
                        if (!batch) line.SetPointPosition(i, positions[i]);
                    }
                    if (batch) line.SetPositions(positions);
                    _ = line.Length;
                }).WarmupCount(5).MeasurementCount(20).IterationsPerMeasurement(5).GC().Run();
            }
            finally
            {
                Object.DestroyImmediate(obj);
            }
        }
    }
}
