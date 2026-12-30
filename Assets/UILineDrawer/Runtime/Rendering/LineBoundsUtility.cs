using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace Maro.UILineDrawer
{
    internal sealed class LineBoundsUtility
    {
        private const float Epsilon = 0.001f;
        private bool _hasEnvelope;
        private float2 _min;
        private float2 _max;

        internal bool IsWriting { get; private set; }

        internal void ResetEnvelope() => _hasEnvelope = false;

        // GraphicRaycaster filters by rect before calling Raycast. Between Canvas updates
        // keep the union of control hulls, then shrink to the exact sampled bounds once.
        internal void Expand(RectTransform rect, List<BezierKnot2D> knots, int changedIndex, float padding)
        {
            if (IsWriting || knots.Count < 2)
            {
                ResetEnvelope();
                return;
            }

            bool single = _hasEnvelope && changedIndex >= 0;
            float2 min = single ? _min : new float2(float.PositiveInfinity);
            float2 max = single ? _max : new float2(float.NegativeInfinity);
            int end = single ? changedIndex + 1 : knots.Count;
            for (int i = single ? changedIndex : 0; i < end; i++)
            {
                var knot = knots[i];
                float x = knot.Position.x;
                float y = knot.Position.y;
                // The L1 norm bounds either component after rotation.
                float incoming = math.abs(knot.TangentIn.x) + math.abs(knot.TangentIn.y);
                float outgoing = math.abs(knot.TangentOut.x) + math.abs(knot.TangentOut.y);
                float radius = math.max(incoming, outgoing);
                // Each legal handle spans at most the diagonal of the control-point domain.
                const float maxRadius = 3f * Spline2D.MaxSafeCoordinate;
                if (!float.IsFinite(knot.Rotation) || !float.IsFinite(incoming + outgoing)
                    || !(math.abs(x) <= Spline2D.MaxSafeCoordinate && math.abs(y) <= Spline2D.MaxSafeCoordinate)
                    || radius > maxRadius)
                {
                    ResetEnvelope();
                    return;
                }
                if (x - radius < min.x) min.x = x - radius;
                if (y - radius < min.y) min.y = y - radius;
                if (x + radius > max.x) max.x = x + radius;
                if (y + radius > max.y) max.y = y + radius;
            }

            if (single && min.Equals(_min) && max.Equals(_max)) return;
            _min = min;
            _max = max;
            _hasEnvelope = true;
            Pad(ref min, ref max, padding);
            Rect current = rect.rect;
            if (current.width > 0f && current.height > 0f)
            {
                if (min.x >= current.xMin && min.y >= current.yMin
                    && max.x <= current.xMax && max.y <= current.yMax) return;
                min = math.min(min, (float2)current.min);
                max = math.max(max, (float2)current.max);
            }
            Apply(rect, min, max);
        }

        internal void Refresh(RectTransform rect, SplinePolylineCache path, float padding)
        {
            ResetEnvelope();
            float2 min = path.IsValid ? path.Min : new float2(-0.5f);
            float2 max = path.IsValid ? path.Max : new float2(0.5f);
            if (path.IsValid) Pad(ref min, ref max, padding);
            Apply(rect, min, max);
        }

        private static void Pad(ref float2 min, ref float2 max, float padding)
        {
            float extent = math.cmax(math.max(-min, max));
            padding = math.max(padding + Epsilon, extent * 5e-7f);
            min -= padding;
            max += padding;
        }

        private void Apply(RectTransform rect, float2 min, float2 max)
        {
            if (IsWriting) return;
            // Keep the pivot stable on stretched axes. It determines the anchor reference
            // point on the parent and changing it would move the entire local path.
            Vector2 stretch = rect.anchorMax - rect.anchorMin;
            if (stretch.x != 0f)
            {
                max.x = math.max(-min.x, max.x);
                min.x = -max.x;
            }
            if (stretch.y != 0f)
            {
                max.y = math.max(-min.y, max.y);
                min.y = -max.y;
            }

            Vector2 size = max - min;
            if (!(size.x > 0f && size.y > 0f && float.IsFinite(size.x) && float.IsFinite(size.y))) return;
            Vector2 pivot = new Vector2(-min.x / size.x, -min.y / size.y);
            IsWriting = true;
            try
            {
                if ((size - rect.rect.size).sqrMagnitude > Epsilon * Epsilon)
                {
                    if (stretch == Vector2.zero)
                        rect.sizeDelta = size;
                    else
                    {
                        rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, size.x);
                        rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, size.y);
                    }
                }
                if (Vector2.Scale(rect.pivot - pivot, size).sqrMagnitude > Epsilon * Epsilon)
                {
                    Vector3 origin = rect.localPosition;
                    rect.pivot = pivot;
                    if (stretch != Vector2.zero) rect.localPosition = origin;
                }
            }
            finally
            {
                IsWriting = false;
            }
        }
    }
}
