using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Sprites;
using UnityEngine.UI;

namespace Maro.UILineDrawer
{
    internal sealed class LineMeshBuilder
    {
        internal const float MiterLimit = 1f;
        private const float MinMiterDot = 0.01f;
        private const float TilingFactor = 0.2f;
        private readonly List<float2> _joinOffsets = new List<float2>();
        private readonly List<int> _reversals = new List<int>();
        private readonly List<float> _gradientStops = new List<float>();
        private Gradient _cachedGradient;
        private readonly List<Color32> _colors = new List<Color32>();

        internal void InvalidateGeometry()
        {
            _joinOffsets.Clear();
            _reversals.Clear();
            _colors.Clear();
        }

        internal void InvalidateGradient()
        {
            _cachedGradient = null;
            _colors.Clear();
        }

        private void CacheStops(Gradient gradient)
        {
            if (ReferenceEquals(_cachedGradient, gradient)) return;
            _cachedGradient = gradient;
            _gradientStops.Clear();
            foreach (var key in gradient.colorKeys) AddStop(key.time);
            foreach (var key in gradient.alphaKeys) AddStop(key.time);
            _gradientStops.Sort();

            void AddStop(float time)
            {
                if (time > 0f && time < 1f && !_gradientStops.Contains(time))
                    _gradientStops.Add(time);
            }
        }

        internal void Populate(VertexHelper vh, SplinePolylineCache path, Color color,
            Sprite sprite, float tiling, float thickness, Gradient gradient, LineSamplingMode mode)
        {
            if (!path.IsValid || !IsFinite(color)) return;
            if (_joinOffsets.Count == 0) RebuildJoinOffsets(path);
            Vector4 uv = sprite != null ? DataUtility.GetOuterUV(sprite) : new Vector4(0, 0, 1, 1);
            float scale = tiling * TilingFactor;
            if (sprite != null && (uv.x > 0f || uv.z < 1f || uv.y > 0f || uv.w < 1f))
            {
                // Texture wrapping repeats the entire atlas. Keep a sub-sprite inside
                // its texel centers even with bilinear filtering.
                var texture = sprite.texture;
                if (texture == null) return;
                float insetX = math.min((uv.z - uv.x) * 0.5f, 0.5f / texture.width);
                float insetY = math.min((uv.w - uv.y) * 0.5f, 0.5f / texture.height);
                uv += new Vector4(insetX, insetY, -insetX, -insetY);
                scale = math.min(scale, 1f / path.TotalLength) * (uv.z - uv.x);
            }

            // Straight adaptive segments can span an entire gradient. Insert color
            // and alpha stops in the strip without resampling the spline.
            int stops = 0;
            if (gradient != null && mode == LineSamplingMode.Adaptive)
            {
                CacheStops(gradient);
                stops = math.min(_gradientStops.Count, BezierUtility.MaxPolylinePoints - path.Points.Count);
            }

            // Color keys and arc lengths are independent of width, sprite and tiling.
            if (gradient != null && _colors.Count == 0)
            {
                if (_colors.Capacity < path.Points.Count) _colors.Capacity = path.Points.Count;
                for (int i = 0; i < path.Points.Count; i++)
                {
                    Color tint = gradient.Evaluate(path.CumulativeLengths[i] / path.TotalLength);
                    if (!IsFinite(tint))
                    {
                        _colors.Clear();
                        return;
                    }
                    _colors.Add(tint);
                }
            }

            var vertex = UIVertex.simpleVert;
            vertex.color = color;
            float halfWidth = thickness * 0.5f;
            int stop = 0;
            int reversal = 0;
            int nextFlip = _reversals.Count == 0 ? -1 : _reversals[0] + 1;
            int pair = 0;
            var points = path.Points;
            var lengths = path.CumulativeLengths;
            for (int i = 0; i < points.Count; i++)
            {
                float distance = lengths[i];
                float2 center = points[i];
                float2 offset = _joinOffsets[i] * halfWidth;
                bool flip = i == nextFlip;
                if (flip)
                {
                    reversal++;
                    nextFlip = reversal < _reversals.Count ? _reversals[reversal] + 1 : -1;
                }

                float sign = flip ? -halfWidth : halfWidth;
                while (stop < stops && _gradientStops[stop] * path.TotalLength <= distance)
                {
                    float d = _gradientStops[stop++] * path.TotalLength;
                    if (i == 0 || d >= distance) continue;
                    float start = lengths[i - 1];
                    if (d <= start) continue;
                    float fraction = (d - start) / (distance - start);
                    Color tint = gradient.Evaluate(d / path.TotalLength);
                    if (!IsFinite(tint))
                    {
                        vh.Clear();
                        return;
                    }
                    vertex.color = tint;
                    EmitPair(vh, ref vertex, math.lerp(points[i - 1], center, fraction),
                        math.lerp(_joinOffsets[i - 1] * sign, offset, fraction),
                        uv.x + d * scale, uv.y, uv.w, pair, flip);
                    pair += 2;
                    flip = false;
                }

                if (gradient != null) vertex.color = _colors[i];
                EmitPair(vh, ref vertex, center, offset, uv.x + distance * scale, uv.y, uv.w, pair, flip);
                pair += 2;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void EmitPair(VertexHelper vh, ref UIVertex vertex, float2 center,
            float2 offset, float u, float bottom, float top, int pair, bool flip)
        {
            vertex.position.x = center.x + offset.x;
            vertex.position.y = center.y + offset.y;
            vertex.uv0.x = u;
            vertex.uv0.y = top;
            vh.AddVert(vertex);
            vertex.position.x = center.x - offset.x;
            vertex.position.y = center.y - offset.y;
            vertex.uv0.y = bottom;
            vh.AddVert(vertex);
            if (pair == 0) return;
            int left = flip ? pair - 1 : pair - 2;
            int right = flip ? pair - 2 : pair - 1;
            vh.AddTriangle(left, pair, right);
            vh.AddTriangle(right, pair, pair + 1);
        }

        private static bool IsFinite(Color value)
        {
            return float.IsFinite(value.r)
                   && float.IsFinite(value.g)
                   && float.IsFinite(value.b)
                   && float.IsFinite(value.a);
        }

        // Store offsets in half-width units so color, texture and width changes reuse them.
        private void RebuildJoinOffsets(SplinePolylineCache path)
        {
            List<float2> points = path.Points;
            if (_joinOffsets.Capacity < points.Count) _joinOffsets.Capacity = points.Count;
            float2 incoming = default;
            if (path.IsClosed)
            {
                for (int i = points.Count - 2; i >= 0; i--)
                {
                    if (TryGetNormal(points[i], points[0], out incoming)) break;
                }
            }

            for (int i = 0; i < points.Count - 1; i++)
            {
                if (!TryGetNormal(points[i], points[i + 1], out float2 outgoing)) continue;

                float2 offset = _joinOffsets.Count == 0 && !path.IsClosed
                    ? outgoing
                    : CalculateJoinOffset(incoming, outgoing);
                // At a cusp the shared pair faces the incoming segment. Swap its indices
                // for the outgoing triangles to prevent a self-intersecting quad.
                if (math.dot(offset, outgoing) < 0f) _reversals.Add(i);
                // Preserve topology across repeated uniform samples without a zero-length tangent.
                while (_joinOffsets.Count <= i) _joinOffsets.Add(offset);
                incoming = outgoing;
            }

            float2 end = path.IsClosed && _joinOffsets.Count > 0 ? _joinOffsets[0] : incoming;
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
