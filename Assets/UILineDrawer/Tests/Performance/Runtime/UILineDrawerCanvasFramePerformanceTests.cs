using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Unity.Mathematics;
using Unity.PerformanceTesting;
using Unity.Profiling;
using Unity.Profiling.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Maro.UILineDrawer.RuntimePerformanceTests
{
    [TestFixture]
    [Category("Performance")]
    [Category("Baseline")]
    public sealed class UILineDrawerCanvasFramePerformanceTests
    {
        private const int LineCount = 100;
        private const int KnotCount = 32;
        private const int Subdivisions = 5;
        private const int WarmupFrames = 30;
        private const int MeasurementFrames = 120;

        [UnityTest, Performance]
        public IEnumerator Canvas100Lines_SteadyState_FrameMetrics()
        {
            yield return RunScenario("Canvas.Static", false);
        }

        [UnityTest, Performance]
        public IEnumerator Canvas100Lines_Dynamic_FrameMetrics()
        {
            yield return RunScenario("Canvas.Dynamic", true);
        }

        private static IEnumerator RunScenario(string samplePrefix, bool mutateEveryFrame)
        {
            int previousVSync = QualitySettings.vSyncCount;
            int previousTargetFrameRate = Application.targetFrameRate;
            GameObject root = null;

            try
            {
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = -1;

                root = CreateScenario(mutateEveryFrame, out RuntimePerformanceLine[] lines, out int generatedVertexCount);
                Canvas.ForceUpdateCanvases();

                for (int i = 0; i < WarmupFrames; i++)
                {
                    yield return null;
                }

                using (var metrics = new FrameMetricsCapture(MeasurementFrames))
                {
                    Assert.That(metrics.AllRecordersValid, Is.True, metrics.MissingRecordersMessage);

                    // Exclude recorder and sample-buffer setup from the first GC/frame samples.
                    yield return null;
                    yield return null;

                    for (int i = 0; i < MeasurementFrames; i++)
                    {
                        yield return null;
                        metrics.Record(i);
                    }

                    metrics.Publish(samplePrefix, lines.Length, generatedVertexCount);
                }
            }
            finally
            {
                QualitySettings.vSyncCount = previousVSync;
                Application.targetFrameRate = previousTargetFrameRate;

                if (root != null)
                {
                    Object.DestroyImmediate(root);
                }
            }
        }

        private static GameObject CreateScenario(
            bool mutateEveryFrame,
            out RuntimePerformanceLine[] lines,
            out int generatedVertexCount
        )
        {
            var root = new GameObject("UILineDrawer Canvas Baseline", typeof(RectTransform), typeof(Canvas));
            Canvas canvas = root.GetComponent<Canvas>();
            var cameraObject = new GameObject("UILineDrawer Baseline Camera", typeof(Camera));
            cameraObject.transform.SetParent(root.transform, false);
            Camera camera = cameraObject.GetComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = camera;
            canvas.planeDistance = 1f;
            canvas.pixelPerfect = false;

            List<BezierKnot2D> knots = RuntimePerformanceData.Wave(KnotCount);
            lines = new RuntimePerformanceLine[LineCount];
            generatedVertexCount = 0;

            using (var vertexHelper = new VertexHelper())
            {
                for (int i = 0; i < LineCount; i++)
                {
                    var lineObject = new GameObject($"UILineDrawer {i:000}", typeof(RectTransform), typeof(CanvasRenderer));
                    lineObject.transform.SetParent(root.transform, false);

                    RuntimePerformanceLine line = lineObject.AddComponent<RuntimePerformanceLine>();
                    line.Subdivisions = Subdivisions;
                    line.RaycastStartOffset = 0f;
                    line.RaycastEndOffset = 0f;
                    line.UpdatePoints(knots);
                    line.rectTransform.anchoredPosition = new Vector2(-180f, (i % 40) * 4f - 80f);
                    lines[i] = line;

                    line.Populate(vertexHelper);
                    generatedVertexCount += vertexHelper.currentVertCount;
                }
            }

            if (mutateEveryFrame)
            {
                var driver = root.AddComponent<LineMutationDriver>();
                driver.Initialize(lines, knots[KnotCount / 2], KnotCount / 2);
            }

            return root;
        }

        [DefaultExecutionOrder(-1000)]
        private sealed class LineMutationDriver : MonoBehaviour
        {
            private RuntimePerformanceLine[] _lines;
            private BezierKnot2D[] _movingKnots;
            private int _knotIndex;
            private float _baseY;
            private bool _phase;

            public void Initialize(RuntimePerformanceLine[] lines, BezierKnot2D movingKnot, int knotIndex)
            {
                _lines = lines;
                _knotIndex = knotIndex;
                _baseY = movingKnot.Position.y;
                _movingKnots = new BezierKnot2D[lines.Length];

                for (int i = 0; i < _movingKnots.Length; i++)
                {
                    _movingKnots[i] = movingKnot;
                }
            }

            private void Update()
            {
                _phase = !_phase;
                float offset = _phase ? 0.25f : -0.25f;

                for (int i = 0; i < _lines.Length; i++)
                {
                    BezierKnot2D knot = _movingKnots[i];
                    knot.Position.y = _baseY + offset;
                    _movingKnots[i] = knot;
                    _lines[i].UpdatePoint(_knotIndex, knot);
                }
            }
        }

        private sealed class FrameMetricsCapture : IDisposable
        {
            private const double NanosecondsToMilliseconds = 1.0 / 1_000_000.0;

            private readonly ProfilerMarkerMetric _graphicRebuild = new ProfilerMarkerMetric("UILineDrawer.Graphic.Rebuild");
            private readonly ProfilerMarkerMetric _canvasBuildBatch = new ProfilerMarkerMetric("Canvas.BuildBatch");
            private readonly ProfilerMetric _gcAllocated = new ProfilerMetric("GC Allocated In Frame");
            private readonly ProfilerMetric _batches = new ProfilerMetric("Batches Count");
            private readonly ProfilerMetric _vertices = new ProfilerMetric("Vertices Count");
            private readonly double[] _frameTimeMs;
            private readonly double[] _fps;
            private readonly double[] _graphicRebuildMs;
            private readonly double[] _canvasBuildBatchMs;
            private readonly double[] _gcAllocatedBytes;
            private readonly double[] _batchCount;
            private readonly double[] _vertexCount;

            public FrameMetricsCapture(int sampleCount)
            {
                _frameTimeMs = new double[sampleCount];
                _fps = new double[sampleCount];
                _graphicRebuildMs = new double[sampleCount];
                _canvasBuildBatchMs = new double[sampleCount];
                _gcAllocatedBytes = new double[sampleCount];
                _batchCount = new double[sampleCount];
                _vertexCount = new double[sampleCount];
            }

            public bool AllRecordersValid =>
                _graphicRebuild.IsValid
                && _canvasBuildBatch.IsValid
                && _gcAllocated.IsValid
                && _batches.IsValid
                && _vertices.IsValid;

            public string MissingRecordersMessage
            {
                get
                {
                    var missing = new List<string>(5);
                    AddIfMissing(missing, _graphicRebuild);
                    AddIfMissing(missing, _canvasBuildBatch);
                    AddIfMissing(missing, _gcAllocated);
                    AddIfMissing(missing, _batches);
                    AddIfMissing(missing, _vertices);
                    return "ProfilerRecorder metrics unavailable: " + string.Join(", ", missing);
                }
            }

            public void Record(int index)
            {
                double frameTimeMs = Time.unscaledDeltaTime * 1000.0;
                _frameTimeMs[index] = frameTimeMs;
                _fps[index] = frameTimeMs > 0.0 ? 1000.0 / frameTimeMs : 0.0;
                _graphicRebuildMs[index] = _graphicRebuild.LastCount > 0
                    ? _graphicRebuild.LastValue * NanosecondsToMilliseconds
                    : 0.0;
                _canvasBuildBatchMs[index] = _canvasBuildBatch.LastCount > 0
                    ? _canvasBuildBatch.LastValue * NanosecondsToMilliseconds
                    : 0.0;
                _gcAllocatedBytes[index] = _gcAllocated.LastValue;
                _batchCount[index] = _batches.LastValue;
                _vertexCount[index] = _vertices.LastValue;
            }

            public void Publish(string prefix, int canvasRendererCount, int generatedVertexCount)
            {
                PublishSamples(new SampleGroup(prefix + ".FrameTime", SampleUnit.Millisecond), _frameTimeMs);
                PublishSamples(new SampleGroup(prefix + ".FPS", SampleUnit.Undefined, true), _fps);
                PublishSamples(new SampleGroup(prefix + ".Graphic.Rebuild", SampleUnit.Millisecond), _graphicRebuildMs);
                PublishSamples(new SampleGroup(prefix + ".Canvas.BuildBatch", SampleUnit.Millisecond), _canvasBuildBatchMs);
                PublishSamples(new SampleGroup(prefix + ".GC.Allocated", SampleUnit.Byte), _gcAllocatedBytes);
                PublishSamples(new SampleGroup(prefix + ".Render.Batches", SampleUnit.Undefined), _batchCount);
                PublishSamples(new SampleGroup(prefix + ".Render.Vertices", SampleUnit.Undefined), _vertexCount);
                Measure.Custom(new SampleGroup(prefix + ".CanvasRenderers", SampleUnit.Undefined), canvasRendererCount);
                Measure.Custom(new SampleGroup(prefix + ".GeneratedVertices", SampleUnit.Undefined), generatedVertexCount);
            }

            public void Dispose()
            {
                _graphicRebuild.Dispose();
                _canvasBuildBatch.Dispose();
                _gcAllocated.Dispose();
                _batches.Dispose();
                _vertices.Dispose();
            }

            private static void PublishSamples(SampleGroup group, IReadOnlyList<double> samples)
            {
                for (int i = 0; i < samples.Count; i++)
                {
                    Measure.Custom(group, samples[i]);
                }
            }

            private static void AddIfMissing(ICollection<string> missing, IProfilerMetric metric)
            {
                if (!metric.IsValid)
                {
                    missing.Add(metric.Name);
                }
            }
        }

        private interface IProfilerMetric : IDisposable
        {
            string Name { get; }
            bool IsValid { get; }
            long LastValue { get; }
            int LastCount { get; }
        }

        private sealed class ProfilerMarkerMetric : IProfilerMetric
        {
            private readonly Recorder _recorder;

            public ProfilerMarkerMetric(string name)
            {
                Name = name;
                _recorder = Recorder.Get(name);

                if (_recorder.isValid)
                {
                    _recorder.enabled = true;
                }
            }

            public string Name { get; }
            public bool IsValid => _recorder.isValid;
            public long LastValue => _recorder.isValid ? _recorder.elapsedNanoseconds : 0L;
            public int LastCount => _recorder.isValid ? _recorder.sampleBlockCount : 0;

            public void Dispose()
            {
                if (_recorder.isValid)
                {
                    _recorder.enabled = false;
                }
            }
        }

        private sealed class ProfilerMetric : IProfilerMetric
        {
            private readonly ProfilerRecorder _recorder;

            public ProfilerMetric(string name)
            {
                Name = name;
                _recorder = StartRecorder(name);
            }

            public string Name { get; }
            public bool IsValid => _recorder.Valid;
            public long LastValue => _recorder.Valid ? _recorder.LastValue : 0L;
            public int LastCount => 0;

            public void Dispose()
            {
                _recorder.Dispose();
            }

            private static ProfilerRecorder StartRecorder(string name)
            {
                var handles = new List<ProfilerRecorderHandle>(256);
                ProfilerRecorderHandle.GetAvailable(handles);

                for (int i = 0; i < handles.Count; i++)
                {
                    ProfilerRecorderDescription description = ProfilerRecorderHandle.GetDescription(handles[i]);
                    if (string.Equals(description.Name, name, StringComparison.Ordinal))
                    {
                        return ProfilerRecorder.StartNew(description.Category, name);
                    }
                }

                return default;
            }
        }
    }
}
