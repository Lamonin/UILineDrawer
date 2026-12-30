using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Unity.Mathematics;
using Unity.Profiling;
using Unity.Profiling.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.UI;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace Maro.UILineDrawer.RuntimePerformanceTests
{
    internal static class UILineDrawerStandaloneBaselineBootstrap
    {
        private const string OutputArgument = "-uilineBaselineOutput";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void TryStart()
        {
            string[] arguments = Environment.GetCommandLineArgs();
            int argumentIndex = Array.FindIndex(arguments, argument => argument == OutputArgument);

            if (argumentIndex < 0 || argumentIndex + 1 >= arguments.Length)
            {
                return;
            }

            var runnerObject = new GameObject("UILineDrawer Standalone Baseline Runner");
            Object.DontDestroyOnLoad(runnerObject);
            runnerObject.AddComponent<UILineDrawerStandaloneBaselineRunner>().OutputPath = arguments[argumentIndex + 1];
        }
    }

    internal sealed class UILineDrawerStandaloneBaselineRunner : MonoBehaviour
    {
        private const int KnotCount = 32;
        private const int Subdivisions = 5;
        private const int LineCount = 100;
        private const int WarmupFrames = 30;
        private const int MeasurementFrames = 120;

        public string OutputPath { private get; set; }

        private IEnumerator Start()
        {
            bool written = false;
            int previousVSync = QualitySettings.vSyncCount;
            int previousTargetFrameRate = Application.targetFrameRate;
            var report = new StandaloneBaselineReport
            {
                profile = "Standalone Development Player/Mono",
                unityVersion = Application.unityVersion,
                platform = Application.platform.ToString(),
                operatingSystem = SystemInfo.operatingSystem,
                processor = SystemInfo.processorType,
                processorCount = SystemInfo.processorCount,
                graphicsDevice = SystemInfo.graphicsDeviceName,
                graphicsApi = SystemInfo.graphicsDeviceType.ToString(),
                screenWidth = Screen.width,
                screenHeight = Screen.height,
                developmentBuild = Debug.isDebugBuild,
                measurements = new List<StandaloneBaselineMeasurement>()
            };

            try
            {
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = -1;
                yield return null;

                RunCpuMeasurements(report.measurements);
                yield return MeasureCanvasScenario(report.measurements, "Canvas.Static", false);
                yield return MeasureCanvasScenario(report.measurements, "Canvas.Dynamic", true);

                // A failed nested coroutine may return control without publishing any metrics.
                if (report.measurements.Count != 23)
                    throw new InvalidOperationException("Incomplete standalone benchmark.");

                string directory = Path.GetDirectoryName(OutputPath);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                File.WriteAllText(OutputPath, JsonUtility.ToJson(report, true));
                written = true;
                Debug.Log($"UILineDrawer standalone baseline written to {OutputPath}");
            }
            finally
            {
                QualitySettings.vSyncCount = previousVSync;
                Application.targetFrameRate = previousTargetFrameRate;
                Application.Quit(written ? 0 : 1);
            }
        }

        private static void RunCpuMeasurements(ICollection<StandaloneBaselineMeasurement> output)
        {
            MeasureFlatten(output);
            MeasureLengthCacheHit(output);
            MeasureLengthCacheRebuild(output);
            MeasureMesh(output);
            MeasureRaycast(output);
        }

        private static void MeasureFlatten(ICollection<StandaloneBaselineMeasurement> output)
        {
            Spline2D spline = RuntimePerformanceData.CreateSpline(KnotCount);
            var buffer = new List<float2>(KnotCount * Subdivisions * 16);
            BezierUtility.GenerateOptimizedSplinePoints(spline, buffer, Subdivisions);
            output.Add(MeasureCpu("Flatten", () => BezierUtility.GenerateOptimizedSplinePoints(spline, buffer, Subdivisions), 200));
        }

        private static void MeasureLengthCacheHit(ICollection<StandaloneBaselineMeasurement> output)
        {
            Spline2D spline = RuntimePerformanceData.CreateSpline(KnotCount);
            float sink = spline.GetLength(32);
            output.Add(MeasureCpu("Cache hit", () => sink = spline.GetLength(32), 1000));
            GC.KeepAlive(sink);
        }

        private static void MeasureLengthCacheRebuild(ICollection<StandaloneBaselineMeasurement> output)
        {
            Spline2D spline = RuntimePerformanceData.CreateSpline(KnotCount);
            int changedIndex = KnotCount / 2;
            BezierKnot2D changedKnot = spline[changedIndex];
            float baseY = changedKnot.Position.y;
            float sink = 0f;
            bool phase = false;

            output.Add(
                MeasureCpu(
                    "Cache rebuild",
                    () =>
                    {
                        phase = !phase;
                        changedKnot.Position.y = baseY + (phase ? 0.25f : -0.25f);
                        spline[changedIndex] = changedKnot;
                        sink = spline.GetLength(32);
                    },
                    100
                )
            );
            GC.KeepAlive(sink);
        }

        private static void MeasureMesh(ICollection<StandaloneBaselineMeasurement> output)
        {
            GameObject lineObject = CreateLine(RuntimePerformanceData.Wave(KnotCount), out RuntimePerformanceLine line);

            try
            {
                using (var vertexHelper = new VertexHelper())
                {
                    line.Populate(vertexHelper);
                    output.Add(MeasureCpu("Mesh", () => line.Populate(vertexHelper), 100));
                }
            }
            finally
            {
                Object.DestroyImmediate(lineObject);
            }
        }

        private static void MeasureRaycast(ICollection<StandaloneBaselineMeasurement> output)
        {
            List<BezierKnot2D> knots = RuntimePerformanceData.Wave(KnotCount);
            var canvasObject = new GameObject("UILineDrawer Raycast Baseline Canvas", typeof(RectTransform), typeof(Canvas));
            GameObject lineObject = CreateLine(knots, out RuntimePerformanceLine line);
            lineObject.transform.SetParent(canvasObject.transform, false);
            canvasObject.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            bool sink = false;

            try
            {
                using (var vertexHelper = new VertexHelper())
                {
                    line.Populate(vertexHelper);
                }

                float2 localQuery = knots[KnotCount / 2].Position + new float2(0f, 1f);
                Vector3 worldQuery = line.rectTransform.TransformPoint(new Vector3(localQuery.x, localQuery.y));
                Vector2 screenQuery = RectTransformUtility.WorldToScreenPoint(null, worldQuery);
                sink = line.Raycast(screenQuery, null);
                output.Add(MeasureCpu("Raycast", () => sink = line.Raycast(screenQuery, null), 100));
            }
            finally
            {
                Object.DestroyImmediate(canvasObject);
            }

            GC.KeepAlive(sink);
        }

        private static StandaloneBaselineMeasurement MeasureCpu(string scenario, Action action, int iterations)
        {
            const int warmupCount = 5;
            const int measurementCount = 20;
            var samples = new double[measurementCount];

            for (int warmup = 0; warmup < warmupCount; warmup++)
            {
                for (int iteration = 0; iteration < iterations; iteration++)
                {
                    action();
                }
            }

            for (int measurement = 0; measurement < measurementCount; measurement++)
            {
                long start = Stopwatch.GetTimestamp();
                for (int iteration = 0; iteration < iterations; iteration++)
                {
                    action();
                }

                long elapsed = Stopwatch.GetTimestamp() - start;
                samples[measurement] = elapsed * 1_000_000.0 / Stopwatch.Frequency / iterations;
            }

            return StandaloneBaselineMeasurement.Create(scenario, "Time", "us/op", samples);
        }

        private static IEnumerator MeasureCanvasScenario(
            ICollection<StandaloneBaselineMeasurement> output,
            string scenario,
            bool mutateEveryFrame
        )
        {
            GameObject root = CreateCanvasScenario(mutateEveryFrame, out int generatedVertexCount);
            Canvas.ForceUpdateCanvases();

            for (int frame = 0; frame < WarmupFrames; frame++)
            {
                yield return null;
            }

            using (var graphicRebuild = new LegacyProfilerMetric("UILineDrawer.Graphic.Rebuild"))
            using (var canvasBuildBatch = new LegacyProfilerMetric("Canvas.BuildBatch"))
            using (var gcAllocated = new CounterProfilerMetric("GC Allocated In Frame"))
            using (var batches = new CounterProfilerMetric("Batches Count"))
            using (var vertices = new CounterProfilerMetric("Vertices Count"))
            {
                var frameTimeMs = new double[MeasurementFrames];
                var fps = new double[MeasurementFrames];
                var graphicRebuildMs = new double[MeasurementFrames];
                var canvasBuildBatchMs = new double[MeasurementFrames];
                var gcAllocatedBytes = new double[MeasurementFrames];
                var batchCount = new double[MeasurementFrames];
                var vertexCount = new double[MeasurementFrames];

                // Exclude recorder and sample-buffer setup from the first GC/frame samples.
                yield return null;
                yield return null;

                for (int frame = 0; frame < MeasurementFrames; frame++)
                {
                    yield return null;

                    frameTimeMs[frame] = Time.unscaledDeltaTime * 1000.0;
                    fps[frame] = frameTimeMs[frame] > 0.0 ? 1000.0 / frameTimeMs[frame] : 0.0;
                    graphicRebuildMs[frame] = graphicRebuild.LastCount > 0
                        ? graphicRebuild.LastValue / 1_000_000.0
                        : 0.0;
                    canvasBuildBatchMs[frame] = canvasBuildBatch.LastCount > 0
                        ? canvasBuildBatch.LastValue / 1_000_000.0
                        : 0.0;
                    gcAllocatedBytes[frame] = gcAllocated.LastValue;
                    batchCount[frame] = batches.LastValue;
                    vertexCount[frame] = vertices.LastValue;
                }

                output.Add(StandaloneBaselineMeasurement.Create(scenario, "Frame time", "ms", frameTimeMs));
                output.Add(StandaloneBaselineMeasurement.Create(scenario, "FPS", "fps", fps));
                output.Add(
                    StandaloneBaselineMeasurement.Create(
                        scenario,
                        "Graphic rebuild (UILineDrawer.Graphic.Rebuild)",
                        "ms",
                        graphicRebuildMs,
                        graphicRebuild.IsValid
                    )
                );
                output.Add(StandaloneBaselineMeasurement.Create(scenario, "Canvas.BuildBatch", "ms", canvasBuildBatchMs, canvasBuildBatch.IsValid));
                output.Add(StandaloneBaselineMeasurement.Create(scenario, "GC allocated", "bytes/frame", gcAllocatedBytes, gcAllocated.IsValid));
                output.Add(StandaloneBaselineMeasurement.Create(scenario, "Batches", "count", batchCount, batches.IsValid));
                output.Add(StandaloneBaselineMeasurement.Create(scenario, "Rendered vertices", "count", vertexCount, vertices.IsValid));
                output.Add(StandaloneBaselineMeasurement.CreateSingle(scenario, "CanvasRenderer", "count", LineCount));
                output.Add(StandaloneBaselineMeasurement.CreateSingle(scenario, "Generated vertices", "count", generatedVertexCount));
            }

            Object.DestroyImmediate(root);
            yield return null;
        }

        private static GameObject CreateCanvasScenario(bool mutateEveryFrame, out int generatedVertexCount)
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
            var lines = new RuntimePerformanceLine[LineCount];
            generatedVertexCount = 0;

            using (var vertexHelper = new VertexHelper())
            {
                for (int i = 0; i < LineCount; i++)
                {
                    GameObject lineObject = CreateLine(knots, out RuntimePerformanceLine line);
                    lineObject.name = $"UILineDrawer {i:000}";
                    lineObject.transform.SetParent(root.transform, false);
                    line.rectTransform.anchoredPosition = new Vector2(-180f, (i % 40) * 4f - 80f);
                    lines[i] = line;

                    line.Populate(vertexHelper);
                    generatedVertexCount += vertexHelper.currentVertCount;
                }
            }

            if (mutateEveryFrame)
            {
                var driver = root.AddComponent<StandaloneLineMutationDriver>();
                driver.Initialize(lines, knots[KnotCount / 2], KnotCount / 2);
            }

            return root;
        }

        private static GameObject CreateLine(IEnumerable<BezierKnot2D> knots, out RuntimePerformanceLine line)
        {
            var lineObject = new GameObject("UILineDrawer Runtime Baseline", typeof(RectTransform), typeof(CanvasRenderer));
            line = lineObject.AddComponent<RuntimePerformanceLine>();
            line.Subdivisions = Subdivisions;
            line.RaycastStartOffset = 0f;
            line.RaycastEndOffset = 0f;
            line.UpdatePoints(knots);
            return lineObject;
        }

        [DefaultExecutionOrder(-1000)]
        private sealed class StandaloneLineMutationDriver : MonoBehaviour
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
                _movingKnots = Enumerable.Repeat(movingKnot, lines.Length).ToArray();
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

        private interface IStandaloneProfilerMetric : IDisposable
        {
            bool IsValid { get; }
            long LastValue { get; }
            int LastCount { get; }
        }

        private sealed class LegacyProfilerMetric : IStandaloneProfilerMetric
        {
            private readonly Recorder _recorder;

            public LegacyProfilerMetric(string name)
            {
                _recorder = Recorder.Get(name);
                if (_recorder.isValid)
                {
                    _recorder.enabled = true;
                }
            }

            public bool IsValid => _recorder.isValid;
            public long LastValue => IsValid ? _recorder.elapsedNanoseconds : 0L;
            public int LastCount => IsValid ? _recorder.sampleBlockCount : 0;

            public void Dispose()
            {
                if (IsValid)
                {
                    _recorder.enabled = false;
                }
            }
        }

        private sealed class CounterProfilerMetric : IStandaloneProfilerMetric
        {
            private readonly ProfilerRecorder _recorder;

            public CounterProfilerMetric(string name)
            {
                var handles = new List<ProfilerRecorderHandle>(256);
                ProfilerRecorderHandle.GetAvailable(handles);

                for (int i = 0; i < handles.Count; i++)
                {
                    ProfilerRecorderDescription description = ProfilerRecorderHandle.GetDescription(handles[i]);
                    if (description.Name == name)
                    {
                        _recorder = ProfilerRecorder.StartNew(description.Category, name);
                        break;
                    }
                }
            }

            public bool IsValid => _recorder.Valid;
            public long LastValue => IsValid ? _recorder.LastValue : 0L;
            public int LastCount => 0;

            public void Dispose()
            {
                _recorder.Dispose();
            }
        }
    }

    [Serializable]
    internal sealed class StandaloneBaselineReport
    {
        public string profile;
        public string unityVersion;
        public string platform;
        public string operatingSystem;
        public string processor;
        public int processorCount;
        public string graphicsDevice;
        public string graphicsApi;
        public int screenWidth;
        public int screenHeight;
        public bool developmentBuild;
        public List<StandaloneBaselineMeasurement> measurements;
    }

    [Serializable]
    internal sealed class StandaloneBaselineMeasurement
    {
        public string scenario;
        public string metric;
        public string unit;
        public bool available;
        public int sampleCount;
        public double minimum;
        public double median;
        public double average;
        public double maximum;
        public int nonZeroSampleCount;
        public double nonZeroMedian;

        public static StandaloneBaselineMeasurement Create(
            string scenario,
            string metric,
            string unit,
            IReadOnlyList<double> samples,
            bool available = true
        )
        {
            if (samples.Count == 0)
            {
                return CreateSingle(scenario, metric, unit, 0.0, available);
            }

            var sorted = new double[samples.Count];
            double sum = 0.0;

            for (int i = 0; i < samples.Count; i++)
            {
                sorted[i] = samples[i];
                sum += samples[i];
            }

            Array.Sort(sorted);
            int middle = sorted.Length / 2;
            double median = sorted.Length % 2 == 0 ? (sorted[middle - 1] + sorted[middle]) * 0.5 : sorted[middle];
            double[] nonZero = sorted.Where(value => value > 0.0).ToArray();
            int nonZeroMiddle = nonZero.Length / 2;
            double nonZeroMedian = nonZero.Length == 0
                ? 0.0
                : nonZero.Length % 2 == 0
                    ? (nonZero[nonZeroMiddle - 1] + nonZero[nonZeroMiddle]) * 0.5
                    : nonZero[nonZeroMiddle];

            return new StandaloneBaselineMeasurement
            {
                scenario = scenario,
                metric = metric,
                unit = unit,
                available = available,
                sampleCount = samples.Count,
                minimum = sorted[0],
                median = median,
                average = sum / samples.Count,
                maximum = sorted[sorted.Length - 1],
                nonZeroSampleCount = nonZero.Length,
                nonZeroMedian = nonZeroMedian
            };
        }

        public static StandaloneBaselineMeasurement CreateSingle(
            string scenario,
            string metric,
            string unit,
            double value,
            bool available = true
        )
        {
            return new StandaloneBaselineMeasurement
            {
                scenario = scenario,
                metric = metric,
                unit = unit,
                available = available,
                sampleCount = 1,
                minimum = value,
                median = value,
                average = value,
                maximum = value,
                nonZeroSampleCount = value > 0.0 ? 1 : 0,
                nonZeroMedian = value > 0.0 ? value : 0.0
            };
        }
    }
}
