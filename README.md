# UILineDrawer (WIP)

**UILineDrawer** is a Unity UI component for rendering smooth, high-quality lines directly inside the **Canvas** system.
It is designed for precise visual output and accurate interaction, using optimized mesh generation and spline-based curves.

The component is built on top of the custom Bezier spline implementation and supports adjustable thickness, configurable curve resolution, and robust raycasting directly along the rendered line.

UILineDrawer was developed and production-tested in the
[Д.И.В.О.](https://games.kruzhok.org/games_library/338) project (more in [Showcase](#showcase) section).

<details open>
    <summary>Line Example</summary>

4 point spline with subdivision level 3 (gizmos enabled)

![Line Example](images/example_1.png)

</details>

<details>
    <summary>Mesh Generation</summary>

![Line Mesh Example](images/mesh_example.gif)

</details>

---

## Motivation

Unity provides the built-in `LineRenderer` component, but integrating it into a **Canvas-based UI** requires non-trivial camera setup and workarounds.

When development of this component began (05.2025), existing solutions did not support **precise interaction with the line geometry**. Input events were handled for the entire bounding rectangle instead of the actual rendered line, making accurate UI interaction impossible.

UILineDrawer was created to solve this limitation.

---

## Features

- **Made for Canvas**: the component is designed for simple and effective operation within the Unity Canvas environment.

  - **Mask Support**: full support for Rect2D and Mask masks.

    ![Masks Example](images/mask_example.gif)

  - **Raycast Support**: full raycast support.

    ![Raycast Example](images/raycast_example.gif)

- **Runtime API**: full C# API to add, remove, and modify spline points and visual properties at runtime.

- **Sprite Support**: optional sprite-based rendering with configurable UV tiling.

- **Gradient Support**: per-line gradient mode in addition to solid color.

- **Two Sampling Modes**: adaptive geometry for efficient static lines, or fixed-topology uniform sampling for animated lines with gradients and textures.

- **[Experimental] Material Support**: this is not necessary for my use cases, so this functionality has not been tested.

---

## Dependencies

This package depends on the following Unity packages:

- **Mathematics** (`com.unity.mathematics`)

Make sure it installed via the Package Manager if they not installed automatically.

---

## Installation

```
https://github.com/Lamonin/UILineDrawer.git?path=/Assets/UILineDrawer#0.5.0
```

1. Open **Window** → **Package Manager**.
2. Press the + button, choose "**Add package from git URL...**"
3. Enter url above and press **Add**.

---

## Usage

### Editor Setup

1. Create a **Canvas** in your scene.
2. Add an empty **GameObject** as a child of the Canvas.
3. Attach the `UILineDrawer` component.
4. Adjust **Thickness**, **Color**, and spline points in the Inspector.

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
        lineDrawer.AddPoint(new BezierKnot2D(new float2(-50, 0)));

        lineDrawer.AddPoint(
            new BezierKnot2D(
                new float2(0, 50),
                new float2(-25, 0),
                new float2(25, 0),
                0
            )
        );

        lineDrawer.AddPoint(new BezierKnot2D(new float2(50, 0)));

        lineDrawer.Thickness = 10f;
        lineDrawer.color = Color.red;
    }
}
```

---

## Configuration

| Property                       | Description                                                                          |
| ------------------------------ | ------------------------------------------------------------------------------------ |
| **Points**                     | Control points defining the spline curve.                                            |
| **Closed**                     | Connects the final point back to the first point.                                     |
| **Thickness**                  | Visual width of the line.                                                            |
| **Sampling Mode**              | `Adaptive` minimizes geometry; `Uniform` keeps a stable, fixed sample topology.       |
| **Adaptive Quality**           | Curve accuracy used by `Adaptive` sampling.                                          |
| **Uniform Segments Per Curve** | Fixed segment count per Bezier curve in `Uniform` mode. Defaults to 8.                |
| **Uniform Distribution**       | `Parametric` favors animation speed; `Arc Length` favors equal spatial intervals.     |
| **Sprite**                     | Optional sprite texture used for the line.                                           |
| **Tiling**                     | Controls texture repetition along the line path.                                     |
| **Use Gradient / Gradient**    | Enables gradient coloring along the full line length.                                |
| **Raycast Extra Thickness**    | Adds invisible padding to improve clickability of thin lines.                        |
| **Raycast Start / End Offset** | Excludes interaction near the start or end of the line (useful for fades).           |

---

## Known Limitations

- **Work in Progress**: this package is actively developed. APIs and internal logic may change.

- **2D UI Space Only**: the component is designed specifically for the Canvas (XY plane).

- **Performance Trade-off**: `Adaptive` uses fewer vertices and suits mostly static or solid-color lines. `Uniform` uses a predictable vertex count. Its default `Parametric` distribution favors animated textures and gradients; `Arc Length` adds sampling work to produce more even spatial intervals.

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
