using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Sprites;
using UnityEngine.UI;

namespace Maro.UILineDrawer
{
    /// <summary>Renders an editable Bezier path in local Canvas space.</summary>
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
        private const float MinMiterDot = 0.01f;
        private const float RectWriteEpsilon = 0.001f;

        private static readonly List<UILineDrawer> s_BoundsRefreshQueue = new List<UILineDrawer>();
        private static readonly Canvas.WillRenderCanvases s_FlushBoundsRefreshQueue = FlushBoundsRefreshQueue;
        private static bool s_IsBoundsRefreshScheduled;
        private static bool s_IsFlushingBounds;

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
        private readonly List<float2> _joinOffsets = new List<float2>();
        private bool _isGeometryDirty = true;
        private bool _isBoundsDirty = true;
        private bool _isBoundsRefreshQueued;
        private bool _isSplineSubscribed;

#if UNITY_EDITOR
        private bool _isInsideOnValidate;
        private RaycastOffsetMode _previousRaycastOffsetMode = RaycastOffsetMode.Normalized;
        private bool _hasRaycastOffsetModeSnapshot;
        private float _previousStartOffset;
        private float _previousEndOffset;
#endif

        /// <summary>
        /// Edits to this live spline invalidate the rendered line automatically.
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

        /// <summary>Number of editable knots, excluding the implicit closing point.</summary>
        public int PointCount => Spline.Count;

        /// <summary>Number of sampled centerline positions, including the seam of a closed path.</summary>
        public int SampleCount
        {
            get
            {
                EnsureGeometry();
                return _polyline.Points.Count;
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
        /// Adaptive sampling quality from 1 to 9. Higher values allow less deviation.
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
                    InvalidateGeometry(markSplineCacheDirty: false);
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
        /// Gradient evaluated along the sampled path. Reassign it after editing its keys in place.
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

        /// <summary>Optional sprite sampled along the line.</summary>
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

        /// <summary>Extra hit radius on either side of the visible line, in local units.</summary>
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
                InvalidateGeometry(markSplineCacheDirty: false);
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
                    InvalidateGeometry(markSplineCacheDirty: false);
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
                    InvalidateGeometry(markSplineCacheDirty: false);
                }
            }
        }

        /// <summary>Changes offset units, keeping the hit interval when the path has length.</summary>
        public RaycastOffsetMode OffsetMode
        {
            get => m_RaycastOffsetMode;
            set
            {
                MigrateSerializedData();
                if (value != RaycastOffsetMode.Fixed) value = RaycastOffsetMode.Normalized;
                if (m_RaycastOffsetMode == value) return;
                ConvertRaycastOffsets(m_RaycastOffsetMode, value);
                m_RaycastOffsetMode = value;
                SanitizeRaycastOffsets();
            }
        }

        /// <summary>Distance excluded from the start in the current offset mode.</summary>
        public float RaycastStartOffset
        {
            get => m_RaycastStartOffset;
            set
            {
                MigrateSerializedData();
                m_RaycastStartOffset = value;
                SanitizeRaycastOffsets();
            }
        }

        /// <summary>Distance excluded from the end in the current offset mode.</summary>
        public float RaycastEndOffset
        {
            get => m_RaycastEndOffset;
            set
            {
                MigrateSerializedData();
                m_RaycastEndOffset = value;
                SanitizeRaycastOffsets();
            }
        }

        /// <summary>Uses the material texture, the sprite texture, or a white fallback.</summary>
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
            InvalidateGeometry();
        }

        protected override void OnDidApplyAnimationProperties()
        {
            base.OnDidApplyAnimationProperties();
            SanitizeGeometryValues();
            SanitizeRaycastOffsets();
            EnsureSplineOwnership();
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

                // Undo and prefab reverts can restore the mode and its already-converted values together.
                if (_hasRaycastOffsetModeSnapshot
                    && _previousRaycastOffsetMode != m_RaycastOffsetMode
                    && _previousStartOffset == m_RaycastStartOffset
                    && _previousEndOffset == m_RaycastEndOffset)
                {
                    ConvertRaycastOffsets(_previousRaycastOffsetMode, m_RaycastOffsetMode);
                }

                SanitizeRaycastOffsets();
            }
            finally
            {
                _isInsideOnValidate = false;
            }
        }
#endif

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

#if UNITY_EDITOR
            _previousRaycastOffsetMode = m_RaycastOffsetMode;
            _previousStartOffset = m_RaycastStartOffset;
            _previousEndOffset = m_RaycastEndOffset;
            _hasRaycastOffsetModeSnapshot = true;
#endif
            if (!Mathf.Approximately(previousExtraThickness, m_RaycastExtraThickness))
            {
                InvalidateBounds();
            }
        }

        private void SanitizeGeometryValues()
        {
            if (m_RaycastOffsetMode != RaycastOffsetMode.Fixed) m_RaycastOffsetMode = RaycastOffsetMode.Normalized;
            m_RaycastExtraThickness = SanitizeAtLeast(m_RaycastExtraThickness, 0f);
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
            // Deserialization can replace the list while callers still hold the live spline.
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
            if (s_IsFlushingBounds) return;
            s_BoundsRefreshQueue.Remove(this);
            if (!s_IsBoundsRefreshScheduled || s_BoundsRefreshQueue.Count > 0) return;

            Canvas.preWillRenderCanvases -= s_FlushBoundsRefreshQueue;
            s_IsBoundsRefreshScheduled = false;
        }

        private static void FlushBoundsRefreshQueue()
        {
            if (s_IsFlushingBounds) return;
            s_IsFlushingBounds = true;
            int queuedCount = s_BoundsRefreshQueue.Count;
            try
            {
                // RectTransform callbacks can disable other queued lines or enqueue new work.
                for (int i = 0; i < queuedCount; i++)
                {
                    UILineDrawer line = s_BoundsRefreshQueue[i];
                    if (line == null || !line._isBoundsRefreshQueued) continue;

                    line._isBoundsRefreshQueued = false;
                    line.RefreshBoundsBeforeCanvasRebuild();
                }
            }
            finally
            {
                s_BoundsRefreshQueue.RemoveRange(0, queuedCount);
                s_IsFlushingBounds = false;
                if (s_BoundsRefreshQueue.Count == 0)
                {
                    Canvas.preWillRenderCanvases -= s_FlushBoundsRefreshQueue;
                    s_IsBoundsRefreshScheduled = false;
                }
            }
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
            double extent = System.Math.Max(System.Math.Max(-minX, maxX), System.Math.Max(-minY, maxY));
            padding = System.Math.Max(padding, extent * 5e-7d);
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
            if (!_polyline.IsValid)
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

            // Preserve a representable width even when the path is far from the local origin.
            float extent = math.cmax(math.max(-_polyline.Min, _polyline.Max));
            padding = math.max(padding, extent * 5e-7f);
            SetRectBounds(_polyline.Min - padding, _polyline.Max + padding);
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

            // Pivot is normalized. Compare the displacement in local units.
            if (!Approximately(Vector2.Scale(rectTransform.pivot - newPivot, newSize), Vector2.zero, RectWriteEpsilon))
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
            return float.IsFinite(p.x) && float.IsFinite(p.y);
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
            return float.IsFinite(value) ? Mathf.Clamp(value, minimum, Spline2D.MaxSafeCoordinate) : minimum;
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
                m_UniformDistribution
            );
            _joinOffsets.Clear();
            _isGeometryDirty = false;
            _isBoundsDirty = true;
        }

        private void EnsureBounds()
        {
            EnsureGeometry();
            if (!_isBoundsDirty) return;

            _isBoundsDirty = false;
            RecalculateBounds();
        }

        /// <summary>Returns a copy of a knot by zero-based index. Use UpdatePoint to write it back.</summary>
        /// <exception cref="System.ArgumentOutOfRangeException">The index is outside the knot list.</exception>
        public BezierKnot2D GetPoint(int index) => Spline[index];

        /// <summary>Returns false if the index is outside the editable knot list.</summary>
        public bool TryGetPoint(int index, out BezierKnot2D point)
        {
            bool valid = (uint)index < (uint)PointCount;
            point = valid ? m_Points[index] : default;
            return valid;
        }

        /// <summary>Replaces the destination contents with a copy of the editable knots.</summary>
        public void CopyPointsTo(List<BezierKnot2D> destination)
        {
            if (destination == null) throw new System.ArgumentNullException(nameof(destination));
            EnsureSplineOwnership();
            destination.Clear();
            destination.AddRange(m_Points);
        }

        /// <summary>Appends a knot to the path.</summary>
        public void AddPoint(BezierKnot2D point)
        {
            EnsureSplineOwnership();
            m_Points.Add(point);
            InvalidateGeometry();
        }

        /// <summary>Inserts a knot before the given index. PointCount appends it. Invalid indices return false.</summary>
        public bool InsertPoint(int index, BezierKnot2D point)
        {
            if ((uint)index > (uint)PointCount) return false;
            m_Points.Insert(index, point);
            InvalidateGeometry();
            return true;
        }

        /// <summary>Moves a knot and its handles to another index. Invalid indices return false.</summary>
        public bool ReorderPoint(int fromIndex, int toIndex)
        {
            int count = PointCount;
            if ((uint)fromIndex >= (uint)count || (uint)toIndex >= (uint)count) return false;
            if (fromIndex == toIndex) return true;
            var knot = m_Points[fromIndex];
            m_Points.RemoveAt(fromIndex);
            m_Points.Insert(toIndex, knot);
            InvalidateGeometry();
            return true;
        }

        /// <summary>Removes the knot at the given index. Invalid indices are ignored.</summary>
        public void RemovePoint(int index)
        {
            EnsureSplineOwnership();
            if (index < 0 || index >= m_Points.Count) return;
            m_Points.RemoveAt(index);
            InvalidateGeometry();
        }

        /// <summary>Clears the path while retaining its buffers, appearance and closed setting.</summary>
        public void ClearPoints()
        {
            if (PointCount == 0) return;
            m_Points.Clear();
            InvalidateGeometry();
        }

        /// <summary>Replaces a knot and its handles. Invalid indices are ignored.</summary>
        public void UpdatePoint(int index, BezierKnot2D newPoint)
        {
            EnsureSplineOwnership();
            if (index < 0 || index >= m_Points.Count) return;
            m_Points[index] = newPoint;
            InvalidateGeometry();
        }

        /// <summary>Moves one knot in local space, preserving its tangents and rotation.</summary>
        public bool SetPointPosition(int index, Vector2 position)
        {
            if (!TryGetPoint(index, out var point)) return false;
            point.Position = position;
            UpdatePoint(index, point);
            return true;
        }

        /// <summary>Sets the incoming and outgoing offsets before knot rotation. Invalid indices return false.</summary>
        public bool SetPointTangents(int index, Vector2 tangentIn, Vector2 tangentOut)
        {
            if (!TryGetPoint(index, out var point)) return false;
            point.TangentIn = tangentIn;
            point.TangentOut = tangentOut;
            UpdatePoint(index, point);
            return true;
        }

        /// <summary>Sets the rotation of both handles in degrees. Invalid indices return false.</summary>
        public bool SetPointRotation(int index, float degrees)
        {
            if (!TryGetPoint(index, out var point)) return false;
            point.Rotation = degrees;
            UpdatePoint(index, point);
            return true;
        }

        /// <summary>Inserts a knot on a cubic segment without changing its shape. Requires 0 &lt; t &lt; 1.</summary>
        public bool TrySplitCurve(int curveIndex, float t = 0.5f) => Spline.TrySplitCurve(curveIndex, t);

        /// <summary>Reverses the drawing direction. Closed paths retain their starting knot.</summary>
        public void ReversePoints() => Spline.Reverse();

        /// <summary>Offsets all knots in local space without moving the RectTransform origin.</summary>
        public void TranslatePoints(Vector2 offset)
        {
            int count = PointCount;
            if (count == 0 || !IsFinite(offset) || offset.Equals(Vector2.zero)) return;
            for (int i = 0; i < count; i++)
            {
                var knot = m_Points[i];
                knot.Position += (float2)offset;
                m_Points[i] = knot;
            }
            InvalidateGeometry();
        }

        /// <summary>Replaces the path with straight segments through local positions. Null clears the line.</summary>
        public void SetPositions(IReadOnlyList<Vector2> positions)
        {
            EnsureSplineOwnership();
            int count = positions?.Count ?? 0;
            ResizePoints(count);
            for (int i = 0; i < count; i++) m_Points[i] = new BezierKnot2D(positions[i]);
            InvalidateGeometry();
        }

        private void ResizePoints(int count)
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
        }

        /// <summary>Copies the supplied knots or clears the line for null. Reuse an array or list for animation.</summary>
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
                int count = readOnlyPoints.Count;
                ResizePoints(count);
                for (int i = 0; i < count; i++) m_Points[i] = readOnlyPoints[i];
            }
            else
            {
                m_Points.Clear();
                m_Points.AddRange(points);
            }

            InvalidateGeometry();
        }

        /// <summary>Returns the nearest cubic spline parameter for a local point. Each curve spans an equal interval.</summary>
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
        /// Returns the local position and left normal at a clamped distance along the sampled path.
        /// Returns false for empty paths or non-finite distances.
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

        /// <summary>Replaces the destination contents with the rendered centerline in local space.</summary>
        public void CopySampledPointsTo(List<Vector2> destination)
        {
            if (destination == null) throw new System.ArgumentNullException(nameof(destination));
            int count = SampleCount;
            destination.Clear();
            if (destination.Capacity < count) destination.Capacity = count;
            for (int i = 0; i < count; i++) destination.Add(_polyline.Points[i]);
        }

        /// <summary>Samples the rendered line at a clamped fraction of its length. Empty paths return false.</summary>
        public bool TryGetPointAtNormalizedDistance(float fraction, out Vector2 position, out Vector2 normal)
        {
            float distance = float.IsFinite(fraction) ? Mathf.Clamp01(fraction) * Length : float.NaN;
            return TryGetPointAtDistance(distance, out position, out normal);
        }

        /// <summary>
        /// Projects a local point onto the sampled centerline. Distance is measured from the start.
        /// Returns false for empty paths or non-finite inputs.
        /// </summary>
        public bool TryGetClosestPoint(Vector2 localPoint, out Vector2 position, out float distance)
        {
            EnsureGeometry();
            return _polyline.TryGetClosestPoint(localPoint, out position, out distance);
        }

        /// <summary>Returns the active hit interval in local units before UI filtering, or false if empty.</summary>
        public bool TryGetRaycastRange(out float start, out float end)
        {
            return RaycastOffsetUtility.TryGetDistanceRange(
                m_RaycastOffsetMode, m_RaycastStartOffset, m_RaycastEndOffset, Length, out start, out end
            );
        }

        /// <summary>Tests a screen point against the UI filters, hit radius and active distance range.</summary>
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

            if (!TryGetRaycastRange(out float minDistance, out float maxDistance))
            {
                return false;
            }

            return PolylineUtility.HitTest(
                _polyline.Points, _polyline.CumulativeLengths, point,
                minDistance, maxDistance, m_Thickness * 0.5f + m_RaycastExtraThickness
            );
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
            if (_joinOffsets.Count == 0) RebuildJoinOffsets();
            float halfThickness = m_Thickness * 0.5f;
            vertex.color = baseColor;

            for (int i = 0; i < _polyline.Points.Count; i++)
            {
                float2 current = _polyline.Points[i];
                float2 offset = _joinOffsets[i] * halfThickness;
                float distance = _polyline.CumulativeLengths[i];
                float u = uvBounds.x + (distance * uvScale);
                if (useGradient)
                {
                    Color vertexColor = m_Gradient.Evaluate(distance / _polyline.TotalLength);
                    if (!IsFinite(vertexColor))
                    {
                        vh.Clear();
                        return;
                    }

                    vertex.color = vertexColor;
                }

                vertex.position = new Vector3(current.x + offset.x, current.y + offset.y);
                vertex.uv0 = new Vector4(u, uvBounds.w);
                vh.AddVert(vertex);

                vertex.position = new Vector3(current.x - offset.x, current.y - offset.y);
                vertex.uv0 = new Vector4(u, uvBounds.y);
                vh.AddVert(vertex);

                int pair = i * 2;
                if (pair > 0)
                {
                    vh.AddTriangle(pair - 2, pair, pair - 1);
                    vh.AddTriangle(pair - 1, pair, pair + 1);
                }
            }
        }

        // Store offsets in half-width units so color, texture and width changes reuse them.
        private void RebuildJoinOffsets()
        {
            List<float2> points = _polyline.Points;
            if (_joinOffsets.Capacity < points.Count) _joinOffsets.Capacity = points.Count;
            float2 incoming = default;
            if (_polyline.IsClosed)
            {
                for (int i = points.Count - 2; i >= 0; i--)
                {
                    if (TryGetNormal(points[i], points[0], out incoming)) break;
                }
            }

            for (int i = 0; i < points.Count - 1; i++)
            {
                if (!TryGetNormal(points[i], points[i + 1], out float2 outgoing)) continue;

                float2 offset = _joinOffsets.Count == 0 && !_polyline.IsClosed
                    ? outgoing
                    : CalculateJoinOffset(incoming, outgoing);
                // Preserve topology across repeated uniform samples without a zero-length tangent.
                while (_joinOffsets.Count <= i) _joinOffsets.Add(offset);
                incoming = outgoing;
            }

            float2 end = _polyline.IsClosed && _joinOffsets.Count > 0 ? _joinOffsets[0] : incoming;
            while (_joinOffsets.Count < points.Count) _joinOffsets.Add(end);
        }

        private static bool TryGetNormal(float2 from, float2 to, out float2 normal)
        {
            float dx = to.x - from.x;
            float dy = to.y - from.y;
            float lengthSq = dx * dx + dy * dy;
            if (lengthSq <= 0f)
            {
                normal = default;
                return false;
            }

            float inverse = math.rsqrt(lengthSq);
            normal = new float2(-dy * inverse, dx * inverse);
            return true;
        }

        private static float2 CalculateJoinOffset(float2 incoming, float2 outgoing)
        {
            float2 miter = incoming + outgoing;
            float lengthSq = math.lengthsq(miter);
            if (lengthSq <= 1e-6f) return incoming;

            float inverse = math.rsqrt(lengthSq);
            float dot = math.dot(miter, incoming) * inverse;
            if (dot <= MinMiterDot) return incoming;
            return miter * (inverse * math.min(1f / dot, 2f * MiterLimit));
        }
    }
}
