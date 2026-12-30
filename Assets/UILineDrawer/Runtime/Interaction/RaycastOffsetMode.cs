namespace Maro.UILineDrawer
{
    /// <summary>Units used to exclude hits at each end of the line.</summary>
    public enum RaycastOffsetMode
    {
        /// <summary>Fractions of the total sampled length.</summary>
        Normalized = 0,
        /// <summary>Distances in local Canvas units.</summary>
        Fixed = 1
    }
}