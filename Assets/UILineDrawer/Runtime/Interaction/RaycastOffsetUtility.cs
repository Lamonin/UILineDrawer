using UnityEngine;

namespace Maro.UILineDrawer
{
    internal static class RaycastOffsetUtility
    {
        /// <summary>Clamps hit padding and exclusions to the selected units.</summary>
        public static void Sanitize(
            ref float raycastExtraThickness,
            RaycastOffsetMode offsetMode,
            ref float startOffset,
            ref float endOffset
        )
        {
            raycastExtraThickness = SanitizeNonNegative(raycastExtraThickness);

            if (offsetMode == RaycastOffsetMode.Normalized)
            {
                startOffset = Mathf.Clamp01(SanitizeFinite(startOffset));
                endOffset = Mathf.Clamp01(SanitizeFinite(endOffset));
            }
            else
            {
                startOffset = SanitizeNonNegative(startOffset);
                endOffset = SanitizeNonNegative(endOffset);
            }
        }

        /// <summary>Converts exclusions using the sampled length when it is positive.</summary>
        public static void Convert(
            RaycastOffsetMode fromMode,
            RaycastOffsetMode toMode,
            float length,
            ref float startOffset,
            ref float endOffset
        )
        {
            if (fromMode == toMode || !float.IsFinite(length) || length <= 0f)
            {
                return;
            }

            if (fromMode == RaycastOffsetMode.Normalized
                && toMode == RaycastOffsetMode.Fixed)
            {
                startOffset *= length;
                endOffset *= length;
                return;
            }

            if (fromMode == RaycastOffsetMode.Fixed
                && toMode == RaycastOffsetMode.Normalized)
            {
                startOffset = Mathf.Min(startOffset, length) / length;
                endOffset = Mathf.Min(endOffset, length) / length;
            }
        }

        /// <summary>Returns the inclusive hit interval in local units, or false if fully excluded.</summary>
        public static bool TryGetDistanceRange(
            RaycastOffsetMode offsetMode,
            float startOffset,
            float endOffset,
            float totalLength,
            out float minDistance,
            out float maxDistance
        )
        {
            minDistance = 0f;
            maxDistance = 0f;

            if (!float.IsFinite(totalLength) || totalLength <= 0f)
            {
                return false;
            }

            if (offsetMode == RaycastOffsetMode.Normalized)
            {
                startOffset = Mathf.Clamp01(SanitizeFinite(startOffset));
                endOffset = Mathf.Clamp01(SanitizeFinite(endOffset));
                if (ConsumesLine(startOffset, endOffset, 1f))
                {
                    return false;
                }

                // Use the same rounded distances as an explicit switch to Fixed mode.
                Convert(offsetMode, RaycastOffsetMode.Fixed, totalLength, ref startOffset, ref endOffset);
            }
            else
            {
                startOffset = Mathf.Clamp(SanitizeNonNegative(startOffset), 0f, totalLength);
                endOffset = Mathf.Clamp(SanitizeNonNegative(endOffset), 0f, totalLength);
            }
            if (ConsumesLine(startOffset, endOffset, totalLength))
            {
                return false;
            }

            minDistance = startOffset;
            maxDistance = totalLength - endOffset;
            return true;
        }

        private static bool ConsumesLine(float start, float end, float length)
        {
            // Complementary decimal offsets can leave a one-ULP gap after conversion.
            return length - ((double)start + end) <= length * 1.1920929e-7;
        }

        private static float SanitizeNonNegative(float value)
        {
            return Mathf.Max(SanitizeFinite(value), 0f);
        }

        private static float SanitizeFinite(float value)
        {
            return float.IsFinite(value) ? value : 0f;
        }
    }
}
