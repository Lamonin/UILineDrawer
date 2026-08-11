using UnityEngine;

namespace Maro.UILineDrawer
{
    internal static class RaycastOffsetUtility
    {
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
                float invLength = 1f / length;
                startOffset *= invLength;
                endOffset *= invLength;
            }
        }

        public static bool IsPointInsideRange(
            RaycastOffsetMode offsetMode,
            float startOffset,
            float endOffset,
            float normalizedT,
            float distanceAlongLine,
            float totalLength
        )
        {
            if (offsetMode == RaycastOffsetMode.Normalized)
            {
                if (startOffset + endOffset >= 1f)
                {
                    return false;
                }

                return normalizedT >= startOffset && normalizedT <= (1f - endOffset);
            }

            if (totalLength <= 0f)
            {
                return false;
            }

            float clampedStartOffset = Mathf.Clamp(startOffset, 0f, totalLength);
            float clampedEndOffset = Mathf.Clamp(endOffset, 0f, totalLength);
            if (clampedStartOffset + clampedEndOffset >= totalLength)
            {
                return false;
            }

            return distanceAlongLine >= clampedStartOffset
                   && distanceAlongLine <= (totalLength - clampedEndOffset);
        }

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
                if (startOffset + endOffset >= 1f)
                {
                    return false;
                }

                minDistance = startOffset * totalLength;
                maxDistance = (1f - endOffset) * totalLength;
                return true;
            }

            startOffset = Mathf.Clamp(SanitizeNonNegative(startOffset), 0f, totalLength);
            endOffset = Mathf.Clamp(SanitizeNonNegative(endOffset), 0f, totalLength);
            if (startOffset + endOffset >= totalLength)
            {
                return false;
            }

            minDistance = startOffset;
            maxDistance = totalLength - endOffset;
            return true;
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
