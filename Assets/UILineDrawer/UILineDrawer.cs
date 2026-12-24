using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Sprites;
using UnityEngine.UI;

namespace Maro.UILineDrawer
{
    [RequireComponent(typeof(CanvasRenderer))]
    [ExecuteAlways]
    public class UILineDrawer : MaskableGraphic
    {
        private const int MinSubdivisions = 1;
        private const int MaxSubdivisions = 9;
        private const int MinUniformSegmentsPerCurve = 1;
        private const int MaxUniformSegmentsPerCurve = 256;
        private const int DefaultUniformSegmentsPerCurve = 8;
        private const float MinThickness = 0.1f;
        private const float MiterLimit = 1.0f;
        private const float MinTiling = 0.01f;
        private const float TilingFactor = 0.2f;
        private const float MinSegmentLengthSq = 1e-6f;
        private const float MinMiterDot = 0.01f;
        private const float RectWriteEpsilon = 0.001f;

        private static readonly List<UILineDrawer> s_BoundsRefreshQueue = new List<UILineDrawer>();
        private static readonly Canvas.WillRenderCanvases s_FlushBoundsRefreshQueue = FlushBoundsRefreshQueue;
        private static bool s_IsBoundsRefreshScheduled;

        [SerializeField]
        private List<BezierKnot2D> m_Points = new List<BezierKnot2D>()
        {
            new BezierKnot2D(new float2(-50, 0)),
            new BezierKnot2D(new float2(50, 0))
        };

        [SerializeField]
        private bool m_Closed;

        [SerializeField]
        private Sprite m_Sprite;

        [SerializeField]
        private float m_Tiling = 1.0f;

        [SerializeField]
        private bool m_UseGradient = false;

        [SerializeField]
        private Gradient m_Gradient = new Gradient();

        [SerializeField]
        private float m_Thickness = 5;

        [SerializeField]
        private float m_RaycastExtraThickness = 1;

        [SerializeField]
        private RaycastOffsetMode m_RaycastOffsetMode = RaycastOffsetMode.Normalized;

        [SerializeField]
        private float m_RaycastStartOffset = 0.0f;

        [SerializeField]
        private float m_RaycastEndOffset = 0.0f;

        [SerializeField, HideInInspector]
        private int m_SerializedVersion;

        [SerializeField]
        private int m_Subdivisions = MinSubdivisions;

        [SerializeField]
        private LineSamplingMode m_SamplingMode = LineSamplingMode.Adaptive;

        [SerializeField]
        private int m_UniformSegmentsPerCurve = DefaultUniformSegmentsPerCurve;

        [SerializeField]
        private UniformDistribution m_UniformDistribution = UniformDistribution.Parametric;

        private readonly Spline2D _spline = new Spline2D();
        private readonly SplinePolylineCache _polyline = new SplinePolylineCache();
        private bool _isGeometryDirty = true;
        private bool _isBoundsDirty = true;
        private bool _isBoundsRefreshQueued;
        private bool _isSplineSubscribed;

#if UNITY_EDITOR
        private bool _isInsideOnValidate;
        private RaycastOffsetMode _previousRaycastOffsetMode = RaycastOffsetMode.Normalized;
        private bool _hasRaycastOffsetModeSnapshot;
#endif

        /// <summary>
        /// Gets the underlying spline used for drawing.
        /// </summary>
        public Spline2D Spline
        {
            get
            {
                EnsureSplineOwnership();
                return _spline;
            }
        }

        /// <summary>
        /// Gets or sets whether the last knot connects back to the first knot.
        /// </summary>
        public bool Closed
        {
            get => m_Closed;
            set
            {
                EnsureSplineOwnership();
                if (m_Closed == value) return;
                _spline.Closed = value;
            }
        }

        /// <summary>
        /// Gets the rendered polyline length after applying the selected sampling mode.
        /// </summary>
        public float Length
        {
            get
            {
                EnsureGeometry();
                return _polyline.TotalLength;
            }
        }

        protected int GeometryCacheRevision => _polyline.Revision;

        /// <summary>
        /// Gets or sets the thickness of the line.
        /// </summary>
        public float Thickness
        {
            get => m_Thickness;
            set
            {
                float sanitizedValue = SanitizeAtLeast(value, MinThickness);
                if (Mathf.Approximately(m_Thickness, sanitizedValue)) return;
                m_Thickness = sanitizedValue;
                InvalidateBounds();
                SetVerticesDirty();
            }
        }

        /// <summary>
        /// Gets or sets the adaptive sampling quality.
        /// </summary>
        public int Subdivisions
        {
            get => m_Subdivisions;
            set
            {
                int val = Mathf.Clamp(value, MinSubdivisions, MaxSubdivisions);
                if (m_Subdivisions == val) return;
                m_Subdivisions = val;
                if (m_SamplingMode == LineSamplingMode.Adaptive)
                {
                    InvalidateGeometry();
                }
            }
        }

        /// <summary>
        /// Gets or sets the tiling factor for the line texture.
        /// </summary>
        public float Tiling
        {
            get => m_Tiling;
            set
            {
                float sanitizedValue = SanitizeAtLeast(value, MinTiling);
                if (Mathf.Approximately(m_Tiling, sanitizedValue)) return;
                m_Tiling = sanitizedValue;
                SetVerticesDirty();
            }
        }

        /// <summary>
        /// Gets or sets whether a gradient is used for the line color.
        /// </summary>
        public bool UseGradient
        {
            get => m_UseGradient;
            set
            {
                if (m_UseGradient == value) return;
                m_UseGradient = value;
                SetVerticesDirty();
            }
        }

        /// <summary>
        /// Gets or sets the gradient used for the line color.
        /// </summary>
        public Gradient Gradient
        {
            get => m_Gradient;
            set
            {
                m_Gradient = value;
                SetVerticesDirty();
            }
        }

        public Sprite Sprite
        {
            get => m_Sprite;
            set
            {
                if (m_Sprite == value) return;
                m_Sprite = value;
                SetVerticesDirty();
                SetMaterialDirty();
            }
        }

        public float RaycastExtraThickness
        {
            get => m_RaycastExtraThickness;
            set
            {
                float sanitizedValue = SanitizeAtLeast(value, 0f);
                if (Mathf.Approximately(m_RaycastExtraThickness, sanitizedValue)) return;
                m_RaycastExtraThickness = sanitizedValue;
                InvalidateBounds();
            }
        }

        /// <summary>
        /// Gets or sets how the spline is sampled into the rendered centerline.
        /// </summary>
        public LineSamplingMode SamplingMode
        {
            get => m_SamplingMode;
            set
            {
                LineSamplingMode sanitizedValue = SanitizeSamplingMode(value);
                if (m_SamplingMode == sanitizedValue) return;
                m_SamplingMode = sanitizedValue;
                InvalidateGeometry();
            }
        }

        /// <summary>
        /// Gets or sets the fixed number of segments emitted per Bezier curve in Uniform mode.
        /// </summary>
        public int UniformSegmentsPerCurve
        {
            get => m_UniformSegmentsPerCurve;
            set
            {
                int sanitizedValue = Mathf.Clamp(
                    value,
                    MinUniformSegmentsPerCurve,
                    MaxUniformSegmentsPerCurve
                );
                if (m_UniformSegmentsPerCurve == sanitizedValue) return;
                m_UniformSegmentsPerCurve = sanitizedValue;
                if (m_SamplingMode == LineSamplingMode.Uniform)
                {
                    InvalidateGeometry();
                }
            }
        }

        /// <summary>
        /// Gets or sets how Uniform sampling distributes its fixed samples over each Bezier curve.
        /// </summary>
        public UniformDistribution UniformDistribution
        {
            get => m_UniformDistribution;
            set
            {
                UniformDistribution sanitizedValue = SanitizeUniformDistribution(value);
                if (m_UniformDistribution == sanitizedValue) return;
                m_UniformDistribution = sanitizedValue;
                if (m_SamplingMode == LineSamplingMode.Uniform)
                {
                    InvalidateGeometry();
                }
            }
        }

        public RaycastOffsetMode OffsetMode
        {
            get => m_RaycastOffsetMode;
            set
            {
                m_SerializedVersion = 1;
                if (m_RaycastOffsetMode == value) return;
                ConvertRaycastOffsets(m_RaycastOffsetMode, value);
                m_RaycastOffsetMode = value;
                SnapshotRaycastOffsetMode();
                SanitizeRaycastOffsets();
            }
        }

        public float RaycastStartOffset
        {
            get => m_RaycastStartOffset;
            set
            {
                m_SerializedVersion = 1;
                m_RaycastStartOffset = value;
                SanitizeRaycastOffsets();
            }
        }

        public float RaycastEndOffset
        {
            get => m_RaycastEndOffset;
            set
            {
                m_SerializedVersion = 1;
                m_RaycastEndOffset = value;
                SanitizeRaycastOffsets();
            }
        }

        public override Texture mainTexture
        {
            get
            {
                if (material != null && material.mainTexture != null)
                    return material.mainTexture;

                if (m_Sprite != null)
                    return m_Sprite.texture;

                return s_WhiteTexture;
            }
        }

        protected override void OnEnable()
        {
            MigrateSerializedData();
            base.OnEnable();
            SanitizeGeometryValues();
            SanitizeRaycastOffsets();
            EnsureSplineOwnership();
            SnapshotRaycastOffsetMode();
            InvalidateGeometry();
        }

        protected override void OnDisable()
        {
            CancelQueuedBoundsRefresh();
            base.OnDisable();
        }

        protected override void OnDestroy()
        {
            if (_isSplineSubscribed)
            {
                _spline.Changed -= OnSplineChanged;
                _isSplineSubscribed = false;
            }

            base.OnDestroy();
        }

#if UNITY_EDITOR
        protected override void OnValidate()
        {
            _isInsideOnValidate = true;
            try
            {
                base.OnValidate();
                MigrateSerializedData();
                SanitizeGeometryValues();
                EnsureSplineOwnership();
                InvalidateGeometry();

                if (_hasRaycastOffsetModeSnapshot
                    && _previousRaycastOffsetMode != m_RaycastOffsetMode)
                {
                    ConvertRaycastOffsets(_previousRaycastOffsetMode, m_RaycastOffsetMode);
                }

                SnapshotRaycastOffsetMode();
                SanitizeRaycastOffsets();
            }
            finally
            {
                _isInsideOnValidate = false;
            }
        }
#endif

        private void SnapshotRaycastOffsetMode()
        {
#if UNITY_EDITOR
            _previousRaycastOffsetMode = m_RaycastOffsetMode;
            _hasRaycastOffsetModeSnapshot = true;
#endif
        }

        private void MigrateSerializedData()
        {
            if (m_SerializedVersion != 0) return;

            // Version 0.4 serialized 1 as the default normalized end exclusion,
            // which consumes the entire raycastable interval.
            if (m_RaycastOffsetMode == RaycastOffsetMode.Normalized && m_RaycastEndOffset == 1f)
            {
                m_RaycastEndOffset = 0f;
            }

            m_SerializedVersion = 1;
        }

        private float GetOffsetConversionLength()
        {
            EnsureGeometry();
            return _polyline.TotalLength > 0f ? _polyline.TotalLength : 0f;
        }

        private void ConvertRaycastOffsets(RaycastOffsetMode fromMode, RaycastOffsetMode toMode)
        {
            float length = GetOffsetConversionLength();
            RaycastOffsetUtility.Convert(
                fromMode,
                toMode,
                length,
                ref m_RaycastStartOffset,
                ref m_RaycastEndOffset
            );
        }

        private void SanitizeRaycastOffsets()
        {
            float previousExtraThickness = m_RaycastExtraThickness;
            RaycastOffsetUtility.Sanitize(
                ref m_RaycastExtraThickness,
                m_RaycastOffsetMode,
                ref m_RaycastStartOffset,
                ref m_RaycastEndOffset
            );

            if (!Mathf.Approximately(previousExtraThickness, m_RaycastExtraThickness))
            {
                InvalidateBounds();
            }
        }

        private void SanitizeGeometryValues()
        {
            m_Thickness = SanitizeAtLeast(m_Thickness, MinThickness);
            m_Subdivisions = Mathf.Clamp(m_Subdivisions, MinSubdivisions, MaxSubdivisions);
            m_SamplingMode = SanitizeSamplingMode(m_SamplingMode);
            m_UniformSegmentsPerCurve = Mathf.Clamp(
                m_UniformSegmentsPerCurve,
                MinUniformSegmentsPerCurve,
                MaxUniformSegmentsPerCurve
            );
            m_UniformDistribution = SanitizeUniformDistribution(m_UniformDistribution);
            m_Tiling = SanitizeAtLeast(m_Tiling, MinTiling);
        }

        private static LineSamplingMode SanitizeSamplingMode(LineSamplingMode value)
        {
            return value == LineSamplingMode.Uniform
                ? LineSamplingMode.Uniform
                : LineSamplingMode.Adaptive;
        }

        private static UniformDistribution SanitizeUniformDistribution(UniformDistribution value)
        {
            return value == UniformDistribution.ArcLength
                ? UniformDistribution.ArcLength
                : UniformDistribution.Parametric;
        }

        private void EnsureSplineOwnership()
        {
            if (!_isSplineSubscribed)
            {
                _spline.Changed += OnSplineChanged;
                _isSplineSubscribed = true;
            }

            m_Points ??= new List<BezierKnot2D>();
            if (!ReferenceEquals(_spline.Knots, m_Points))
            {
                _spline.BindKnots(m_Points);
            }

            _spline.SetClosedWithoutNotification(m_Closed);
        }

        private void OnSplineChanged()
        {
            m_Closed = _spline.Closed;
            InvalidateGeometry(markSplineCacheDirty: false);
        }

        private void InvalidateGeometry(bool markSplineCacheDirty = true)
        {
            if (markSplineCacheDirty)
            {
                _spline.MarkDirtyWithoutNotification();
            }

            _isGeometryDirty = true;
            _isBoundsDirty = true;
            SetVerticesDirty();
            QueueBoundsRefresh();
        }

        private void InvalidateBounds()
        {
            _isBoundsDirty = true;
            QueueBoundsRefresh();
        }

        private void QueueBoundsRefresh()
        {
            if (!isActiveAndEnabled) return;

#if UNITY_EDITOR
            if (!_isInsideOnValidate)
#endif
            {
                ExpandBoundsForPendingGeometry();
            }

            if (_isBoundsRefreshQueued) return;

            _isBoundsRefreshQueued = true;
            s_BoundsRefreshQueue.Add(this);
            if (s_IsBoundsRefreshScheduled) return;

            s_IsBoundsRefreshScheduled = true;
            Canvas.preWillRenderCanvases += s_FlushBoundsRefreshQueue;
        }

        private void CancelQueuedBoundsRefresh()
        {
            if (!_isBoundsRefreshQueued) return;

            _isBoundsRefreshQueued = false;
            s_BoundsRefreshQueue.Remove(this);
            if (!s_IsBoundsRefreshScheduled || s_BoundsRefreshQueue.Count > 0) return;

            Canvas.preWillRenderCanvases -= s_FlushBoundsRefreshQueue;
            s_IsBoundsRefreshScheduled = false;
        }

        private static void FlushBoundsRefreshQueue()
        {
            Canvas.preWillRenderCanvases -= s_FlushBoundsRefreshQueue;
            s_IsBoundsRefreshScheduled = false;

            int queuedCount = s_BoundsRefreshQueue.Count;
            for (int i = 0; i < queuedCount; i++)
            {
                UILineDrawer line = s_BoundsRefreshQueue[i];
                if (line == null) continue;

                line._isBoundsRefreshQueued = false;
                line.RefreshBoundsBeforeCanvasRebuild();
            }

            s_BoundsRefreshQueue.RemoveRange(0, queuedCount);
        }

        private void RefreshBoundsBeforeCanvasRebuild()
        {
            if (!isActiveAndEnabled || (!_isGeometryDirty && !_isBoundsDirty)) return;
#if UNITY_EDITOR
            if (_isInsideOnValidate)
            {
                QueueBoundsRefresh();
                return;
            }
#endif
            EnsureBounds();
        }

        // GraphicRaycaster checks RectTransform.rect before it calls Raycast. Keep a
        // conservative rect through the next canvas rebuild without flattening the spline.
        private void ExpandBoundsForPendingGeometry()
        {
            if (m_Points == null || m_Points.Count < 2) return;

            double minX = double.PositiveInfinity;
            double minY = double.PositiveInfinity;
            double maxX = double.NegativeInfinity;
            double maxY = double.NegativeInfinity;

            for (int i = 0; i < m_Points.Count; i++)
            {
                BezierKnot2D knot = m_Points[i];
                if (!IsFinite(knot.Position)
                    || !IsFinite(knot.TangentIn)
                    || !IsFinite(knot.TangentOut)
                    || !float.IsFinite(knot.Rotation))
                {
                    return;
                }

                // Any rotated tangent component is bounded by |x| + |y|.
                double inRadius = System.Math.Abs((double)knot.TangentIn.x)
                                  + System.Math.Abs((double)knot.TangentIn.y);
                double outRadius = System.Math.Abs((double)knot.TangentOut.x)
                                   + System.Math.Abs((double)knot.TangentOut.y);
                double radius = System.Math.Max(inRadius, outRadius);
                minX = System.Math.Min(minX, knot.Position.x - radius);
                minY = System.Math.Min(minY, knot.Position.y - radius);
                maxX = System.Math.Max(maxX, knot.Position.x + radius);
                maxY = System.Math.Max(maxY, knot.Position.y + radius);
            }

            double padding = ((double)m_Thickness * MiterLimit)
                             + m_RaycastExtraThickness
                             + RectWriteEpsilon;
            if (!double.IsFinite(padding) || padding < 0d) return;

            minX -= padding;
            minY -= padding;
            maxX += padding;
            maxY += padding;

            Rect current = rectTransform.rect;
            if (!float.IsFinite(current.xMin) || !float.IsFinite(current.yMin)
                || !float.IsFinite(current.xMax) || !float.IsFinite(current.yMax))
            {
                return;
            }

            if (minX >= current.xMin && minY >= current.yMin
                && maxX <= current.xMax && maxY <= current.yMax)
            {
                return;
            }

            minX = System.Math.Min(minX, current.xMin);
            minY = System.Math.Min(minY, current.yMin);
            maxX = System.Math.Max(maxX, current.xMax);
            maxY = System.Math.Max(maxY, current.yMax);
            if (minX < -float.MaxValue || minY < -float.MaxValue
                || maxX > float.MaxValue || maxY > float.MaxValue
                || maxX - minX > float.MaxValue || maxY - minY > float.MaxValue)
            {
                return;
            }

            SetRectBounds(
                new float2((float)minX, (float)minY),
                new float2((float)maxX, (float)maxY)
            );
        }

        private void RecalculateBounds()
        {
            float padding = (m_Thickness * MiterLimit)
                            + m_RaycastExtraThickness
                            + RectWriteEpsilon;
            if (!PolylineUtility.TryCalculatePaddedBounds(
                    _polyline.Points,
                    padding,
                    MinThickness,
                    out var min,
                    out var max
                ))
            {
                var defaultSize = new Vector2(1f, 1f);
                var defaultPivot = new Vector2(0.5f, 0.5f);

                if (!Approximately(rectTransform.sizeDelta, defaultSize, RectWriteEpsilon))
                {
                    rectTransform.sizeDelta = defaultSize;
                }

                if (!Approximately(rectTransform.pivot, defaultPivot, RectWriteEpsilon))
                {
                    rectTransform.pivot = defaultPivot;
                }

                return;
            }

            SetRectBounds(min, max);
        }

        private void SetRectBounds(float2 min, float2 max)
        {
            var size = max - min;
            if (!IsFinite(size) || size.x <= 0f || size.y <= 0f) return;

            var newPivot = new Vector2(-min.x / size.x, -min.y / size.y);
            var newSize = new Vector2(size.x, size.y);

            if (!IsFinite(new float2(newPivot.x, newPivot.y)))
            {
                newPivot = new Vector2(0.5f, 0.5f);
            }

            if (!Approximately(rectTransform.rect.size, newSize, RectWriteEpsilon))
            {
                rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, newSize.x);
                rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, newSize.y);
            }

            if (!Approximately(rectTransform.pivot, newPivot, RectWriteEpsilon))
            {
                rectTransform.pivot = newPivot;
            }
        }

        private static bool Approximately(Vector2 a, Vector2 b, float epsilon)
        {
            return (a - b).sqrMagnitude <= epsilon * epsilon;
        }

        private static bool IsFinite(float2 p)
        {
            return math.all(math.isfinite(p));
        }

        private static bool IsFinite(Color value)
        {
            return float.IsFinite(value.r)
                   && float.IsFinite(value.g)
                   && float.IsFinite(value.b)
                   && float.IsFinite(value.a);
        }

        private static float SanitizeAtLeast(float value, float minimum)
        {
            return float.IsFinite(value) ? Mathf.Max(value, minimum) : minimum;
        }

        private static bool TryGetDirection(float2 from, float2 to, out float2 direction)
        {
            direction = to - from;
            float lengthSq = math.lengthsq(direction);
            if (lengthSq <= 0f || !math.isfinite(lengthSq))
            {
                direction = new float2(1, 0);
                return false;
            }

            direction *= math.rsqrt(lengthSq);
            return true;
        }

        private static void GetPerpendicular(float2 from, float2 to, float halfThickness, out float2 perpendicular)
        {
            if (!TryGetDirection(from, to, out var direction))
            {
                perpendicular = new float2(0, halfThickness);
                return;
            }

            perpendicular = new float2(-direction.y, direction.x) * halfThickness;
        }

        private void EnsureGeometry()
        {
            EnsureSplineOwnership();
            if (!_isGeometryDirty) return;

            _polyline.Rebuild(
                _spline,
                m_SamplingMode,
                m_Subdivisions,
                m_UniformSegmentsPerCurve,
                m_UniformDistribution,
                MinSegmentLengthSq
            );
            _isGeometryDirty = false;
            _isBoundsDirty = true;
        }

        private void EnsureBounds()
        {
            EnsureGeometry();
            if (!_isBoundsDirty) return;

            RecalculateBounds();
            _isBoundsDirty = false;
        }

        /// <summary>
        /// Adds a new control point to the spline.
        /// </summary>
        public void AddPoint(BezierKnot2D point)
        {
            EnsureSplineOwnership();
            m_Points.Add(point);
            InvalidateGeometry();
        }

        /// <summary>
        /// Removes the control point at the specified index.
        /// </summary>
        public void RemovePoint(int index)
        {
            EnsureSplineOwnership();
            if (index < 0 || index >= m_Points.Count) return;
            m_Points.RemoveAt(index);
            InvalidateGeometry();
        }

        /// <summary>
        /// Updates the control point at the specified index.
        /// </summary>
        public void UpdatePoint(int index, BezierKnot2D newPoint)
        {
            EnsureSplineOwnership();
            if (index < 0 || index >= m_Points.Count) return;
            m_Points[index] = newPoint;
            InvalidateGeometry();
        }

        /// <summary>
        /// Replaces all control points with the provided collection.
        /// </summary>
        private void ReplacePoints(IReadOnlyList<BezierKnot2D> points, int count)
        {
            if (m_Points.Capacity < count)
            {
                m_Points.Capacity = count;
            }

            int existingCount = m_Points.Count;

            if (existingCount > count)
            {
                m_Points.RemoveRange(count, existingCount - count);
            }
            else
            {
                while (m_Points.Count < count)
                {
                    m_Points.Add(default);
                }
            }

            for (int i = 0; i < count; i++)
            {
                m_Points[i] = points[i];
            }
        }

        public void UpdatePoints(IEnumerable<BezierKnot2D> points)
        {
            EnsureSplineOwnership();
            if (points == null)
            {
                m_Points.Clear();
                InvalidateGeometry();
                return;
            }

            if (points is IReadOnlyList<BezierKnot2D> readOnlyPoints)
            {
                ReplacePoints(readOnlyPoints, readOnlyPoints.Count);
            }
            else
            {
                m_Points.Clear();
                m_Points.AddRange(points);
            }

            InvalidateGeometry();
        }

        public float GetNormalizedPosition(Vector2 point, int resolution = 10, int iterations = 5)
        {
            EnsureBounds();
            if (!_polyline.IsValid || _spline.Count < 2)
            {
                return 0f;
            }

            resolution = Mathf.Max(1, resolution);
            iterations = Mathf.Max(0, iterations);
            _spline.GetClosestPoint(point, out float normalizedT, resolution, iterations);
            return normalizedT;
        }

        /// <summary>
        /// Evaluates the rendered polyline by physical arc length.
        /// </summary>
        public bool TryGetPointAtDistance(float distance, out Vector2 position, out Vector2 normal)
        {
            EnsureGeometry();
            bool success = PolylineUtility.TryEvaluateDistance(
                _polyline.Points,
                _polyline.CumulativeLengths,
                distance,
                out float2 cachedPosition,
                out float2 cachedNormal
            );

            position = cachedPosition;
            normal = cachedNormal;
            return success;
        }

        public override bool Raycast(Vector2 sp, Camera eventCamera)
        {
            EnsureBounds();
            if (!base.Raycast(sp, eventCamera))
            {
                return false;
            }

            if (!_polyline.IsValid)
            {
                return false;
            }

            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, sp, eventCamera, out Vector2 localPoint))
            {
                return false;
            }

            var point = new float2(localPoint.x, localPoint.y);
            if (!IsFinite(point))
            {
                return false;
            }

            if (!RaycastOffsetUtility.TryGetDistanceRange(
                    m_RaycastOffsetMode,
                    m_RaycastStartOffset,
                    m_RaycastEndOffset,
                    _polyline.TotalLength,
                    out float minDistance,
                    out float maxDistance
                ))
            {
                return false;
            }

            if (!PolylineUtility.TryGetClosestPointInDistanceRange(
                    _polyline.Points,
                    _polyline.CumulativeLengths,
                    point,
                    minDistance,
                    maxDistance,
                    out float distanceSq,
                    out _
                ))
            {
                return false;
            }

            double hitRadius = ((double)m_Thickness * 0.5d) + m_RaycastExtraThickness;
            return double.IsFinite(hitRadius)
                   && hitRadius >= 0d
                   && distanceSq <= hitRadius * hitRadius;
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            EnsureGeometry();
            CreateMesh(vh);
        }

        private void CreateMesh(VertexHelper vh)
        {
            if (!_polyline.IsValid || _polyline.Points.Count > BezierUtility.MaxPolylinePoints)
            {
                return;
            }

            UIVertex vertex = UIVertex.simpleVert;
            Color baseColor = color;
            Vector4 uvBounds = (m_Sprite != null)
                ? DataUtility.GetOuterUV(m_Sprite)
                : new Vector4(0, 0, 1, 1);
            bool useGradient = m_UseGradient && m_Gradient != null;
            double terminalU = uvBounds.x + ((double)_polyline.TotalLength * m_Tiling * TilingFactor);
            if (!IsFinite(baseColor)
                || !double.IsFinite(terminalU)
                || terminalU < -float.MaxValue
                || terminalU > float.MaxValue)
            {
                return;
            }

            float uvScale = m_Tiling * TilingFactor;
            int previousPairIndex = -1;
            int pointCount = _polyline.Points.Count;
            float halfThickness = m_Thickness * 0.5f;

            for (int i = 0; i < pointCount; i++)
            {
                float2 current = _polyline.Points[i];
                float2 offset;
                bool isClosedSeam = _polyline.IsClosed && (i == 0 || i == pointCount - 1);

                if (isClosedSeam)
                {
                    offset = CalculateJoinOffset(
                        _polyline.Points[pointCount - 2],
                        _polyline.Points[0],
                        _polyline.Points[1],
                        halfThickness
                    );
                }
                else if (i == 0)
                {
                    GetPerpendicular(_polyline.Points[0], _polyline.Points[1], halfThickness, out offset);
                }
                else if (i == pointCount - 1)
                {
                    GetPerpendicular(_polyline.Points[i - 1], _polyline.Points[i], halfThickness, out offset);
                }
                else
                {
                    offset = CalculateJoinOffset(
                        _polyline.Points[i - 1],
                        _polyline.Points[i],
                        _polyline.Points[i + 1],
                        halfThickness
                    );
                }

                float distance = _polyline.CumulativeLengths[i];
                float u = uvBounds.x + (distance * uvScale);
                float normalizedDistance = distance / _polyline.TotalLength;
                Color vertexColor = useGradient ? m_Gradient.Evaluate(normalizedDistance) : baseColor;
                float2 top = current + offset;
                float2 bottom = current - offset;
                if (useGradient && !IsFinite(vertexColor))
                {
                    vh.Clear();
                    return;
                }

                vertex.color = vertexColor;
                vertex.position = new float3(top, 0f);
                vertex.uv0 = new Vector2(u, uvBounds.w);
                vh.AddVert(vertex);

                vertex.position = new float3(bottom, 0f);
                vertex.uv0 = new Vector2(u, uvBounds.y);
                vh.AddVert(vertex);

                int currentPairIndex = vh.currentVertCount - 2;
                if (previousPairIndex >= 0)
                {
                    vh.AddTriangle(previousPairIndex, currentPairIndex, previousPairIndex + 1);
                    vh.AddTriangle(previousPairIndex + 1, currentPairIndex, currentPairIndex + 1);
                }

                previousPairIndex = currentPairIndex;
            }
        }

        private float2 CalculateJoinOffset(float2 previous, float2 current, float2 next, float halfThickness)
        {
            bool hasIncoming = TryGetDirection(previous, current, out float2 incoming);
            bool hasOutgoing = TryGetDirection(current, next, out float2 outgoing);
            if (!hasIncoming && !hasOutgoing)
            {
                return new float2(0f, halfThickness);
            }

            if (!hasIncoming) incoming = outgoing;
            if (!hasOutgoing) outgoing = incoming;

            float2 incomingNormal = new float2(-incoming.y, incoming.x);
            float2 miter = incomingNormal + new float2(-outgoing.y, outgoing.x);
            float miterLenSq = math.lengthsq(miter);
            if (!math.isfinite(miterLenSq) || miterLenSq <= MinSegmentLengthSq)
            {
                return incomingNormal * halfThickness;
            }

            miter *= math.rsqrt(miterLenSq);
            float dot = math.dot(miter, incomingNormal);
            if (!math.isfinite(dot) || dot <= MinMiterDot)
            {
                return incomingNormal * halfThickness;
            }

            float miterLength = math.min(halfThickness / dot, m_Thickness * MiterLimit);
            return math.isfinite(miterLength)
                ? miter * miterLength
                : incomingNormal * halfThickness;
        }

    }
}
