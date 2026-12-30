namespace Maro.UILineDrawer
{
    /// <summary>
    /// Selects how the spline is converted into the rendered centerline polyline.
    /// </summary>
    public enum LineSamplingMode
    {
        /// <summary>
        /// Adapts point density to curve flatness to minimize generated geometry.
        /// </summary>
        Adaptive = 0,

        /// <summary>
        /// Emits a fixed number of segments per Bezier curve.
        /// </summary>
        Uniform = 1
    }

    /// <summary>
    /// Selects how Uniform sampling distributes its fixed samples over each Bezier curve.
    /// </summary>
    public enum UniformDistribution
    {
        /// <summary>
        /// Uses fixed parameter intervals for fast sampling and stable vertex identity during animation.
        /// </summary>
        Parametric = 0,

        /// <summary>
        /// Uses approximate arc-length intervals for more evenly spaced centerline points.
        /// </summary>
        ArcLength = 1
    }
}
