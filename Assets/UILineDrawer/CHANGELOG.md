# Changelog

## 1.0.0

### Upgrading from 0.4.0

- The old default normalized end offset of 1 excluded the whole line from hit testing. On first load, the component changes a legacy normalized value of 1 to 0. If you used that value deliberately, disable **Raycast Target** or set the end offset to 1 after migration. Fixed offsets are unaffected.
- The hit radius is half the visible width plus **Raycast Extra Thickness**. Normalized offsets use the sampled length of the entire path. Check pointer targets on paths with unequal curve lengths.
- `Spline2D.SetKnots` copies the input list. Apply subsequent edits through the spline or call `UpdatePoints` again.

### Added

- Closed paths and fixed-count Uniform sampling with Parametric and Arc Length distributions. Existing paths use Adaptive sampling by default.
- `UILineDrawer.Length` and `TryGetPointAtDistance` for queries along the rendered path.
- Masking, animation and pointer interaction examples in Package Manager.
- Point selection, curve splitting, reordering and reversal in the UI Toolkit inspector. Scene handles follow the sampled path, including closed seams. Shared settings support multi-object editing.
- Runtime methods for editing knots, replacing positions, copying samples, projecting onto the rendered line and querying the active hit interval.

### Fixed

- Preserved line bounds and pointer targets when a stretched parent changes size. Kept the local origin stable while editing points.
- Corrected triangle order at reversals, kept sprite UVs inside rectangular sub-sprites and preserved intermediate gradient keys on straight Adaptive segments.
- Kept the previous path when an input iterator fails and allowed replacement from a lazy sequence of the same line's knots.
- Fixed distance queries at large endpoint coordinates, fully excluded decimal raycast ranges and cubic projection on undersampled loops.
- Kept the tangent mode visible when Scene handles are hidden.

- Mesh, bounds and hit testing now share sampled geometry. Editing the public spline invalidates the dependent caches.
- Preserved short segments, loops, reversals, closed seams and line width across repeated samples. Improved precision for curves far from the local origin.
- Fixed hit testing near offset boundaries and parent UI filters. Updated bounds before the Canvas rebuild when a path moves.
- Limited generated geometry to the UI vertex budget and guarded against invalid numeric inputs.
- Declared the Unity UI dependency and isolated optional test dependencies.

### Performance

- Expanded pending bounds incrementally during consecutive knot edits. Reused sampled geometry across appearance-only Inspector and animation updates.

- Reused join offsets across mesh updates, combined bounds and length calculation, and reduced the cost of distance queries, raycasts and spline evaluation.
