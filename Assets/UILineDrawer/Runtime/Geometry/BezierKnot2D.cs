using System;
using Unity.Mathematics;

namespace Maro.UILineDrawer
{
    /// <summary>
    /// Represents a single control point in the 2D spline.
    /// Tangents are relative to the Position.
    /// </summary>
    [Serializable]
    public struct BezierKnot2D
    {
        /// <summary>Knot position in local space.</summary>
        public float2 Position;
        /// <summary>Offset to the incoming control point before rotation.</summary>
        public float2 TangentIn;
        /// <summary>Offset to the outgoing control point before rotation.</summary>
        public float2 TangentOut;
        /// <summary>Counterclockwise rotation of both tangents in degrees.</summary>
        public float Rotation;

        /// <summary>Creates a knot with zero tangents.</summary>
        public BezierKnot2D(float2 position)
        {
            Position = position;
            TangentIn = float2.zero;
            TangentOut = float2.zero;
            Rotation = 0;
        }

        /// <summary>Creates a knot with relative tangents and an optional rotation in degrees.</summary>
        public BezierKnot2D(float2 position, float2 tangentIn, float2 tangentOut, float rotation = 0)
        {
            Position = position;
            TangentIn = tangentIn;
            TangentOut = tangentOut;
            Rotation = rotation;
        }
    }
}