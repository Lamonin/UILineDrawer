# UILineDrawer

**UILineDrawer** is a Unity UI component for rendering smooth, high-quality lines directly inside the **Canvas** system.
It is designed for precise visual output and accurate interaction, using optimized mesh generation and spline-based curves.

The component is built on top of the custom Bezier spline implementation and supports adjustable thickness, configurable curve resolution, and robust raycasting directly along the rendered line.

UILineDrawer was developed and production-tested in the
[Д.И.В.О.](https://games.kruzhok.org/games_library/338) project (more in [Showcase](#showcase) section).

![Three-point UILineDrawer curve with editable Scene view handles](images/spline_editor.png)

Edit spline points and tangents directly in Unity's Scene view.

---

## Motivation

Unity provides the built-in `LineRenderer` component, but integrating it into a **Canvas-based UI** requires non-trivial camera setup and workarounds.

When development of this component began (05.2025), existing solutions did not support **precise interaction with the line geometry**. Input events were handled for the entire bounding rectangle instead of the actual rendered line, making accurate UI interaction impossible.

UILineDrawer was created to solve this limitation.

---

## Features

- **Made for Canvas**: the component is designed for simple and effective operation within the Unity Canvas environment.

  - **Mask Support**: works with `RectMask2D` and UI `Mask`, including sprite-shaped masks.

    ![Animated, textured, and gradient lines inside UI masks](images/mask_example.gif)

  - **Raycast Support**: hit testing follows the sampled line and respects parent UI filters.

    ![The line changes color and reports position as the pointer moves over it](images/raycast_example.gif)

- **Runtime API**: full C# API to add, remove, and modify spline points and visual properties at runtime.

- **Sprite Support**: optional sprite-based rendering with configurable UV tiling.

- **Gradient Support**: per-line gradient mode in addition to solid color.

- **Two Sampling Modes**: adaptive geometry for efficient static lines, or fixed-topology uniform sampling for animated lines with gradients and textures.

  ![Uniform sampling and distribution settings in the Unity Inspector](images/uniform_sampling.png)

- **Custom materials** require a shader that supports stencil masking for `Mask` or rectangular clipping for `RectMask2D`.

---

## Dependencies

UILineDrawer requires Unity 2022.3 or later. Package Manager installs **Mathematics** (`com.unity.mathematics`) and **Unity UI** (`com.unity.ugui`) automatically.

---

## Installation

```
https://github.com/Lamonin/UILineDrawer.git?path=/Assets/UILineDrawer#1.0.0
```

1. Open **Window** → **Package Manager**.
2. Click **+** and choose **Add package from git URL...**.
3. Paste the URL above and press **Add**.

To try the examples, open the package's **Samples** tab and import **UILineDrawer Examples**.

- In **MasksExample**, the star uses a UI `Mask`. Its stencil clips the drawing. For clicks that follow the sprite silhouette, configure an alpha hit test on the mask Image with a readable texture or supply an `ICanvasRaycastFilter`.
- To try the optional **GradientScroll** shader, duplicate the sample's **New Material**, assign the copy to the textured line under **MaskSample** and set **Use Vertical** to 0. Change **Offset** to scroll the supplied `grd.png` gradient along the texture. This material supports the stencil mask. Use the default UI material under `RectMask2D`.
- In **RaycastExample**, move the pointer over the line to see the closest cubic parameter. The scene uses the legacy Standalone Input Module.

---

## Usage

### Editor Setup

1. Create a **Canvas** in your scene.
2. Add an empty **GameObject** as a child of the Canvas.
3. Attach the `UILineDrawer` component.
4. Choose a **Point index** or select a handle in the Scene view. Edit the position, tangents and rotation in **Path**.

**Append** extends the path. **Split** inserts a point at `t = 0.5` on the selected outgoing Bézier curve without changing the cubic shape. On a closed path, splitting the last curve adds a point on the seam. **Reverse** changes the drawing direction and preserves the starting point of a closed path.

Drag a point to move it. Drag the green or blue handle to edit a tangent, or the orange ring to rotate both tangents. Dotted handles indicate zero-length tangents. In **Path**, set **Tangents** to **Mirror** to keep opposing tangents equal and opposite. Select several lines to edit shared appearance, sampling and interaction settings together.

---

### Runtime Example

```csharp
using UnityEngine;
using Unity.Mathematics;
using Maro.UILineDrawer;

public class LineController : MonoBehaviour
{
    [SerializeField]
    private UILineDrawer lineDrawer;

    void Start()
    {
        lineDrawer.UpdatePoints(new[]
        {
            new BezierKnot2D(new float2(-50, 0)),
            new BezierKnot2D(
                new float2(0, 50),
                new float2(-25, 0),
                new float2(25, 0)
            ),
            new BezierKnot2D(new float2(50, 0))
        });

        lineDrawer.Thickness = 10f;
        lineDrawer.color = Color.red;
    }
}
```

---

### Editing paths from code

Points, widths and distances use the line's local Canvas units. `UpdatePoints` replaces the two default points. Reuse an array or list when animating a path. For a full replacement, call `SetPositions` or `UpdatePoints` once per frame. Use `SetPointPosition` for individual edits. A lazy source passed to `UpdatePoints` can read the existing knots. If it throws, the previous path stays intact.

The line manages its own RectTransform bounds. Stretch anchors are supported. Put a layout component that drives child sizes on a wrapper and keep the line inside that wrapper.

| Task | API |
| --- | --- |
| Draw straight segments | `SetPositions` accepts a `Vector2` array or list and resets all handles. |
| Read knots | `PointCount`, `GetPoint(index)`, `TryGetPoint` and `CopyPointsTo`. Knots are value types. |
| Edit knots | Write back a copy with `UpdatePoint`, or use `SetPointPosition`, `SetPointTangents` and `SetPointRotation`. |
| Change the sequence | `AddPoint`, `InsertPoint`, `ReorderPoint`, `RemovePoint` and `ClearPoints`. |
| Split a cubic | `TrySplitCurve(index, t)` takes a curve index and a parameter strictly between 0 and 1. |
| Move or reverse the path | `TranslatePoints` offsets every knot. `ReversePoints` reverses direction and swaps the handles. |
| Read rendered geometry | `CopySampledPointsTo` fills a reusable list with the `SampleCount` centerline positions used by the mesh. |

### Positions and interaction

- Use `lineDrawer.TryGetPointAtDistance(lineDrawer.Length * 0.5f, out var position, out var normal)` to find the midpoint by distance along the rendered path.
- `TryGetPointAtNormalizedDistance(0.5f, out var position, out var normal)` gives the same midpoint. `TryGetClosestPoint(localPoint, out var position, out var distance)` projects onto the rendered centerline and returns the distance from its start.
- `GetNormalizedPosition(localPoint)` returns the closest spline parameter for `Spline.Evaluate`. Each Bézier curve occupies the same parameter interval, even when their lengths differ.
- Hit testing uses half the line width plus `RaycastExtraThickness`. Start and end offsets exclude part of the path from interaction. Set `OffsetMode` to `Normalized` for fractions of total length or `Fixed` for local distances. `TryGetRaycastRange(out var start, out var end)` returns the eligible interval in local units before UI filters.

## Configuration

| Property                       | Description                                                                          |
| ------------------------------ | ------------------------------------------------------------------------------------ |
| **Point index**                | Selects the knot to edit in the Inspector and Scene view.                            |
| **Closed**                     | Connects the final point back to the first point.                                     |
| **Thickness**                  | Visual width of the line.                                                            |
| **Sampling / Mode**            | `Adaptive` adjusts density to curvature. `Uniform` uses a fixed segment count.       |
| **Adaptive quality**           | Curve accuracy from 1 to 9. Higher values allow less deviation.                       |
| **Segments**                   | Fixed segment count per Bézier curve in `Uniform` mode. Defaults to 8.                |
| **Distribution**               | `Parametric` spaces samples by parameter. `Arc Length` approximates equal distances. |
| **Sprite**                     | Optional sprite texture used for the line.                                           |
| **Tiling**                     | Controls texture repetition along the line path.                                     |
| **Use Gradient / Gradient**    | Enables gradient coloring along the full line length.                                |
| **Extra radius**               | Adds invisible padding to improve clickability of thin lines.                        |
| **Start offset / End offset**  | Excludes interaction near each end of the line.                                      |
| **Active range**               | Adjusts both normalized offsets by dragging the ends of the eligible interval.       |

---

## Known Limitations

- **2D UI Space Only**: the component is designed specifically for the Canvas (XY plane).

- **Textures**: use a standalone texture with Wrap Mode set to Repeat for tiling. Rectangular sub-sprites stay inside their UV region and display at most one tile. Use unrotated rectangular packing without tight packing.

- **Gradients**: after editing a gradient in place with `SetKeys`, assign it back to `lineDrawer.Gradient` to refresh cached colors. Adaptive inserts extra vertex pairs at interior color and alpha keys while the vertex budget allows. These pairs do not change the sampled centerline or its length. Uniform preserves its vertex count, so narrow color transitions may require more segments.

- **Geometry budget**: a single line can contain up to 32,000 sampled points (64,000 vertices). The component reduces sampling density to fit. A path with 32,000 or more curves cannot fit even at one segment per curve and produces an empty mesh. Leave extra room when using UI effects that duplicate vertices.

- **Sampling**: `Adaptive` uses fewer vertices on straight sections. `Uniform` keeps a predictable vertex count. Its default `Parametric` distribution keeps samples at fixed curve parameters. `Arc Length` does more work to produce more even spatial intervals.

---

## Showcase

### [Д.И.В.О.](https://games.kruzhok.org/games_library/338)

This package was originally developed and actively used to build a **visual node editor** for this project.

![Analyser](images/divo_analyser.png)

> UILineDrawer is used to render connection lines between nodes and to handle interaction (click detection) on those lines.

---

## License

UILineDrawer is distributed under the **MIT License**.
See the [LICENSE](LICENSE) file for full license text.

All contributions to this repository are assumed to be licensed under the MIT License.
