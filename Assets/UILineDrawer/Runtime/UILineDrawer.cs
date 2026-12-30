using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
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
        private const float MinTiling = 0.01f;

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
        private readonly LineBoundsUtility _bounds = new LineBoundsUtility();
        private readonly LineMeshBuilder _mesh = new LineMeshBuilder();
        private List<BezierKnot2D> _replacement;
        private int _lastHitSegment;
        private float _lastBoundsPadding;
        private float BoundsPadding => m_Thickness * LineMeshBuilder.MiterLimit + m_RaycastExtraThickness;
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
                _mesh.InvalidateGradient();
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
                _mesh.InvalidateGradient();
                SetVerticesDirty();
            }
        }

        /// <summary>Optional sprite. Sub-sprites are limited to one tile to avoid sampling neighbors.</summary>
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
            _mesh.InvalidateGradient();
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
            RefreshSerializedGeometry();
        }

        private void RefreshSerializedGeometry()
        {
            EnsureSplineOwnership();
            if (!_spline.MatchesCachedCurves())
                InvalidateGeometry();
            else if (!_polyline.MatchesSampling(m_SamplingMode, m_Subdivisions,
                         m_UniformSegmentsPerCurve, m_UniformDistribution))
                InvalidateGeometry(markSplineCacheDirty: false);
            else if (_lastBoundsPadding != BoundsPadding)
                InvalidateBounds();
        }

        protected override void OnRectTransformDimensionsChange()
        {
            base.OnRectTransformDimensionsChange();
            if (_bounds == null || _bounds.IsWriting || !isActiveAndEnabled) return;
            _bounds.ResetEnvelope();
            _isBoundsDirty = true;
            ScheduleBoundsRefresh();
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
                _mesh.InvalidateGradient();
                MigrateSerializedData();
                SanitizeGeometryValues();
                RefreshSerializedGeometry();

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

        private void OnSplineChanged(int changedIndex)
        {
            m_Closed = _spline.Closed;
            InvalidateGeometry(false, changedIndex);
        }

        private void InvalidateGeometry(bool markSplineCacheDirty = true, int changedIndex = -1)
        {
            if (markSplineCacheDirty)
            {
                _spline.MarkDirtyWithoutNotification();
            }

            _isGeometryDirty = true;
            _isBoundsDirty = true;
            SetVerticesDirty();
            QueueBoundsRefresh(changedIndex);
        }

        private void InvalidateBounds()
        {
            _isBoundsDirty = true;
            QueueBoundsRefresh();
        }

        private void QueueBoundsRefresh(int changedIndex = -1)
        {
            if (!isActiveAndEnabled) return;
#if UNITY_EDITOR
            if (_isInsideOnValidate)
                _bounds.ResetEnvelope();
            else
#endif
                _bounds.Expand(rectTransform, m_Points, changedIndex, BoundsPadding);

            ScheduleBoundsRefresh();
        }

        private void ScheduleBoundsRefresh()
        {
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

        private static bool IsFinite(float2 p)
        {
            return float.IsFinite(p.x) && float.IsFinite(p.y);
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
            _mesh.InvalidateGeometry();
            _lastHitSegment = 0;
            _isGeometryDirty = false;
            _isBoundsDirty = true;
        }

        private void EnsureBounds()
        {
            EnsureGeometry();
            if (!_isBoundsDirty) return;

            _isBoundsDirty = false;
            _lastBoundsPadding = BoundsPadding;
            _bounds.Refresh(rectTransform, _polyline, _lastBoundsPadding);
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
            Spline.Add(point);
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
            _spline[index] = newPoint;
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
            if (positions == null || positions is Vector2[] || positions.GetType() == typeof(List<Vector2>))
            {
                ResizePoints(count);
                for (int i = 0; i < count; i++) m_Points[i] = new BezierKnot2D(positions[i]);
            }
            else
            {
                var buffer = ReplacementBuffer();
                for (int i = 0; i < count; i++) buffer.Add(new BezierKnot2D(positions[i]));
                ReplaceFromBuffer(buffer);
            }
            InvalidateGeometry();
        }

        // Custom indexers and iterators may read this line or throw during enumeration.
        private List<BezierKnot2D> ReplacementBuffer()
        {
            _replacement ??= new List<BezierKnot2D>();
            _replacement.Clear();
            return _replacement;
        }

        private void ReplaceFromBuffer(List<BezierKnot2D> buffer)
        {
            (m_Points, _replacement) = (buffer, m_Points);
            _spline.BindKnots(m_Points);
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
            if (points == null || points is BezierKnot2D[] || points.GetType() == typeof(List<BezierKnot2D>))
            {
                m_Points.Clear();
                if (points != null) m_Points.AddRange(points);
            }
            else
            {
                var buffer = ReplacementBuffer();
                buffer.AddRange(points);
                ReplaceFromBuffer(buffer);
            }
            InvalidateGeometry();
        }

        /// <summary>Returns the nearest cubic spline parameter for a local point. Each curve spans an equal interval.</summary>
        public float GetNormalizedPosition(Vector2 point, int resolution = 10, int iterations = 5)
        {
            EnsureBounds();
            if (_spline.Count < 2)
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

            float minDistance = 0f;
            float maxDistance = _polyline.TotalLength;
            if ((m_RaycastStartOffset != 0f || m_RaycastEndOffset != 0f)
                && !RaycastOffsetUtility.TryGetDistanceRange(m_RaycastOffsetMode, m_RaycastStartOffset,
                    m_RaycastEndOffset, _polyline.TotalLength, out minDistance, out maxDistance))
            {
                return false;
            }

            return PolylineUtility.HitTest(
                _polyline.Points, _polyline.CumulativeLengths, point,
                minDistance, maxDistance, m_Thickness * 0.5f + m_RaycastExtraThickness, ref _lastHitSegment
            );
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            EnsureGeometry();
            _mesh.Populate(vh, _polyline, color, m_Sprite, m_Tiling, m_Thickness,
                m_UseGradient ? m_Gradient : null, m_SamplingMode);
        }
    }
}
