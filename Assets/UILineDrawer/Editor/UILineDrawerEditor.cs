using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Maro.UILineDrawer
{
    /// <summary>Edits line geometry, rendering and pointer interaction in the Inspector and Scene view.</summary>
    [CustomEditor(typeof(UILineDrawer)), CanEditMultipleObjects]
    public class UILineDrawerEditor : Editor
    {
        private const string ShowGizmosKey = "Maro.UILineDrawer.ShowGizmos";
        private const string TangentModeKey = "Maro.UILineDrawer.TangentMode";
        private enum TangentMode { Free, Mirror }

        private static event Action<UILineDrawer, int> PointSelected;
        private UILineDrawer _line;
        private string _selectionKey;
        private int _selected;
        private TangentMode _tangentMode;
        private Action _refreshPoint;
        private readonly List<Vector2> _samples = new List<Vector2>();
        private Vector3[] _preview = Array.Empty<Vector3>();

        private void OnEnable()
        {
            _line = targets.Length == 1 ? (UILineDrawer)target : null;
            if (_line == null) return;

            // Undo can recreate the editor. Locked inspectors can also have their own editor instance.
            _selectionKey = "Maro.UILineDrawer.SelectedPoint." + _line.GetInstanceID();
            _selected = SessionState.GetInt(_selectionKey, 0);
            _tangentMode = (TangentMode)SessionState.GetInt(TangentModeKey, 0);
            PointSelected += OnPointSelected;
        }

        private void OnDisable()
        {
            PointSelected -= OnPointSelected;
            _refreshPoint = null;
        }

        /// <summary>Builds the serialized UI Toolkit inspector for one or more lines.</summary>
        public override VisualElement CreateInspectorGUI()
        {
            var root = new VisualElement();
            root.AddToClassList("line-inspector");
            string script = AssetDatabase.GetAssetPath(MonoScript.FromScriptableObject(this));
            var styles = AssetDatabase.LoadAssetAtPath<StyleSheet>(Path.ChangeExtension(script, ".uss"));
            if (styles != null) root.styleSheets.Add(styles);

            var path = Section(root, "Path");
            Field(path, "m_Closed", "Closed", "Connect the final point to the first.");
            Field(path, "m_Thickness", "Thickness", "Full width in local Canvas units.");
            if (_line != null) BuildPointEditor(path);
            else Note(path, "Select a single line to edit its points and Scene handles.");

            BuildSampling(Section(root, "Sampling"));
            BuildAppearance(Section(root, "Appearance"));
            BuildInteraction(Section(root, "Interaction"));
            if (_line != null) BuildSceneOptions(Section(root, "Scene handles", false));
            return root;
        }

        private static Foldout Section(VisualElement parent, string title, bool open = true)
        {
            var section = new Foldout { text = title, value = open, viewDataKey = "UILineDrawer." + title };
            section.AddToClassList("line-section");
            parent.Add(section);
            return section;
        }

        private PropertyField Field(VisualElement parent, string path, string label, string hint = null)
        {
            var field = new PropertyField(serializedObject.FindProperty(path), label) { name = path, tooltip = hint };
            parent.Add(field);
            return field;
        }

        private static Label Note(VisualElement parent, string text)
        {
            var label = new Label(text);
            label.AddToClassList("line-note");
            parent.Add(label);
            return label;
        }

        private static void Show(VisualElement element, bool visible)
        {
            element.EnableInClassList("line-hidden", !visible);
        }

        private static Button Command(VisualElement parent, string label, string hint, Action action)
        {
            var button = new Button(action) { text = label, tooltip = hint };
            parent.Add(button);
            return button;
        }

        private void BuildPointEditor(VisualElement parent)
        {
            var summary = Note(parent, "");
            summary.name = "pathSummary";
            var selector = new SliderInt("Point index", 0, 1) { name = "pointIndex", showInputField = true };
            selector.AddToClassList(SliderInt.alignedFieldUssClassName);
            selector.RegisterValueChangedCallback(e => SelectPoint(e.newValue));
            parent.Add(selector);

            var details = new VisualElement { name = "pointDetails" };
            parent.Add(details);
            var position = VectorField("Position");
            var mode = new EnumField("Tangents", _tangentMode);
            mode.AddToClassList(EnumField.alignedFieldUssClassName);
            details.Add(mode);
            mode.RegisterValueChangedCallback(e =>
            {
                _tangentMode = (TangentMode)e.newValue;
                SessionState.SetInt(TangentModeKey, (int)_tangentMode);
            });
            var incoming = VectorField("Tangent in");
            var outgoing = VectorField("Tangent out");
            var rotation = new FloatField("Rotation") { tooltip = "Rotate both handles in degrees." };
            rotation.AddToClassList(FloatField.alignedFieldUssClassName);
            details.Add(rotation);

            position.RegisterValueChangedCallback(e => Edit("Move line point", () => _line.SetPointPosition(_selected, e.newValue)));
            incoming.RegisterValueChangedCallback(e => SetTangent(true, e.newValue));
            outgoing.RegisterValueChangedCallback(e => SetTangent(false, e.newValue));
            rotation.RegisterValueChangedCallback(e => Edit("Rotate line point", () => _line.SetPointRotation(_selected, e.newValue)));

            var order = new VisualElement();
            order.AddToClassList("line-row");
            details.Add(order);
            var earlier = Command(order, "Move earlier", "Move this point before its neighbor.", () => Reorder(-1));
            var later = Command(order, "Move later", "Move this point after its neighbor.", () => Reorder(1));
            Command(order, "Straighten", "Reset both handles on this point.", () =>
                Edit("Straighten line point", () => _line.SetPointTangents(_selected, Vector2.zero, Vector2.zero)));

            var actions = new VisualElement();
            actions.AddToClassList("line-row");
            parent.Add(actions);
            Command(actions, "Append", "Extend the path past its last point.", Append);
            var split = Command(actions, "Split", "Bisect the outgoing curve, keeping its shape.", () =>
                Edit("Split line curve", () => { if (_line.TrySplitCurve(_selected)) _selected++; }));
            var remove = Command(actions, "Remove", "Remove the selected point.", () =>
                Edit("Remove line point", () => _line.RemovePoint(_selected)));
            var reverse = Command(actions, "Reverse", "Reverse direction and keep the selected point.", () =>
                Edit("Reverse line", () =>
                {
                    _line.ReversePoints();
                    if (!_line.Closed) _selected = _line.PointCount - 1 - _selected;
                    else if (_selected != 0) _selected = _line.PointCount - _selected;
                }));

            _refreshPoint = Refresh;
            Refresh();
            parent.TrackSerializedObjectValue(serializedObject, _ => Refresh());

            Vector2Field VectorField(string label)
            {
                var field = new Vector2Field(label);
                field.AddToClassList(Vector2Field.alignedFieldUssClassName);
                details.Add(field);
                return field;
            }

            void Refresh()
            {
                if (_line == null) return;
                int count = _line.PointCount;
                _selected = Mathf.Clamp(_selected, 0, Mathf.Max(0, count - 1));
                selector.highValue = Mathf.Max(1, count - 1);
                selector.SetValueWithoutNotify(_selected);
                Show(selector, count > 1);
                Show(details, count > 0);
                earlier.SetEnabled(_selected > 0);
                later.SetEnabled(_selected + 1 < count);
                remove.SetEnabled(count > 0);
                reverse.SetEnabled(count > 1);
                split.SetEnabled(_selected < _line.Spline.GetCurveCount());

                int samples = _line.SampleCount;
                summary.text = count < 2 ? "Add at least two points to draw a line."
                    : samples == 0 ? "No geometry. Check point positions, tangents and curve count."
                    : $"{count} points, {_line.Length:0.##} units, {samples} samples";
                if (!_line.TryGetPoint(_selected, out var knot)) return;
                position.SetValueWithoutNotify(knot.Position);
                incoming.SetValueWithoutNotify(knot.TangentIn);
                outgoing.SetValueWithoutNotify(knot.TangentOut);
                rotation.SetValueWithoutNotify(knot.Rotation);
            }
        }

        private void BuildSampling(VisualElement parent)
        {
            Field(parent, "m_SamplingMode", "Mode", "Adapt to curve shape or keep a fixed number of segments.");
            var quality = new SliderInt("Adaptive quality", 1, 9) { bindingPath = "m_Subdivisions", showInputField = true };
            quality.AddToClassList(SliderInt.alignedFieldUssClassName);
            parent.Add(quality);
            var segments = Field(parent, "m_UniformSegmentsPerCurve", "Segments", "Request 1 to 256 segments per curve, within the vertex budget.");
            var distribution = Field(parent, "m_UniformDistribution", "Distribution", "Parametric keeps fixed parameters. Arc Length evens out spacing.");
            var mode = serializedObject.FindProperty("m_SamplingMode");
            Refresh(mode);
            parent.TrackPropertyValue(mode, Refresh);

            void Refresh(SerializedProperty property)
            {
                bool uniform = property.intValue == (int)LineSamplingMode.Uniform;
                bool mixed = property.hasMultipleDifferentValues;
                Show(quality, mixed || !uniform);
                Show(segments, mixed || uniform);
                Show(distribution, mixed || uniform);
            }
        }

        private void BuildAppearance(VisualElement parent)
        {
            Field(parent, "m_UseGradient", "Use gradient");
            var color = Field(parent, "m_Color", "Color");
            var gradient = Field(parent, "m_Gradient", "Gradient", "Evaluated by distance along the entire path.");
            Field(parent, "m_Sprite", "Sprite");
            Field(parent, "m_Tiling", "Tiling", "Texture repetition per five local units.");
            var textureNote = Note(parent, "Sub-sprites use at most one tile. For repeats, use a standalone texture with Wrap Mode set to Repeat.");
            var sprite = serializedObject.FindProperty("m_Sprite");
            RefreshSprite(sprite);
            parent.TrackPropertyValue(sprite, RefreshSprite);
            Field(parent, "m_Material", "Material");
            Field(parent, "m_Maskable", "Maskable");
            void RefreshSprite(SerializedProperty property)
            {
                var value = property.objectReferenceValue as Sprite;
                Vector4 uv = value != null ? UnityEngine.Sprites.DataUtility.GetOuterUV(value) : default;
                Show(textureNote, !property.hasMultipleDifferentValues && value != null
                    && (uv.x > 0f || uv.y > 0f || uv.z < 1f || uv.w < 1f));
            }

            var useGradient = serializedObject.FindProperty("m_UseGradient");
            Refresh(useGradient);
            parent.TrackPropertyValue(useGradient, Refresh);

            void Refresh(SerializedProperty property)
            {
                Show(color, property.hasMultipleDifferentValues || !property.boolValue);
                Show(gradient, property.hasMultipleDifferentValues || property.boolValue);
            }
        }

        private void BuildInteraction(VisualElement parent)
        {
            Field(parent, "m_RaycastTarget", "Raycast target");
            var options = new VisualElement { name = "raycastOptions" };
            parent.Add(options);
            Field(options, "m_RaycastExtraThickness", "Extra radius", "Additional hit area on each side in local units.");
            Field(options, "m_RaycastOffsetMode", "Offset mode", "Normalized uses fractions of the line. Fixed uses local units.");
            Field(options, "m_RaycastStartOffset", "Start offset", "Exclude this distance from the start.");
            Field(options, "m_RaycastEndOffset", "End offset", "Exclude this distance from the end.");
            var range = new MinMaxSlider("Active range", 0f, 1f, 0f, 1f) { name = "activeRange" };
            range.AddToClassList(MinMaxSlider.alignedFieldUssClassName);
            options.Add(range);
            var warning = Note(options, "The offsets exclude the entire line.");
            var enabled = serializedObject.FindProperty("m_RaycastTarget");
            var mode = serializedObject.FindProperty("m_RaycastOffsetMode");
            var start = serializedObject.FindProperty("m_RaycastStartOffset");
            var end = serializedObject.FindProperty("m_RaycastEndOffset");
            range.RegisterValueChangedCallback(e =>
            {
                start.floatValue = e.newValue.x;
                end.floatValue = 1f - e.newValue.y;
                serializedObject.ApplyModifiedProperties();
            });
            Refresh();
            parent.TrackSerializedObjectValue(serializedObject, _ => Refresh());

            void Refresh()
            {
                Show(options, enabled.boolValue || enabled.hasMultipleDifferentValues);
                bool normalized = !mode.hasMultipleDifferentValues && mode.intValue == (int)RaycastOffsetMode.Normalized;
                Show(range, normalized && !start.hasMultipleDifferentValues && !end.hasMultipleDifferentValues);
                if (normalized)
                    range.SetValueWithoutNotify(new Vector2(start.floatValue, Mathf.Max(start.floatValue, 1f - end.floatValue)));
                Show(warning, _line != null && _line.Length > 0f && !_line.TryGetRaycastRange(out _, out _));
            }
        }

        private static void BuildSceneOptions(VisualElement parent)
        {
            var toggle = new Toggle("Show handles") { value = SessionState.GetBool(ShowGizmosKey, true) };
            toggle.AddToClassList(Toggle.alignedFieldUssClassName);
            parent.Add(toggle);
            var help = Note(parent, "Drag a point to move it, its green or blue handles to bend the curve, or the ring to rotate both handles.");
            toggle.RegisterValueChangedCallback(e =>
            {
                SessionState.SetBool(ShowGizmosKey, e.newValue);
                Refresh();
                SceneView.RepaintAll();
            });
            Refresh();

            void Refresh()
            {
                Show(help, toggle.value);
            }
        }

        private void SelectPoint(int index)
        {
            index = Mathf.Clamp(index, 0, Mathf.Max(0, _line.PointCount - 1));
            SessionState.SetInt(_selectionKey, index);
            PointSelected?.Invoke(_line, index);
            SceneView.RepaintAll();
        }

        private void OnPointSelected(UILineDrawer line, int index)
        {
            if (_line != line) return;
            _selected = index;
            _refreshPoint?.Invoke();
        }

        private void Reorder(int delta)
        {
            Edit("Reorder line points", () =>
            {
                if (_line.ReorderPoint(_selected, _selected + delta)) _selected += delta;
            });
        }

        private void Append()
        {
            int count = _line.PointCount;
            Vector2 position = count == 0 ? Vector2.zero : (Vector2)_line.GetPoint(count - 1).Position;
            Vector2 step = count < 2 ? Vector2.zero : position - (Vector2)_line.GetPoint(count - 2).Position;
            if (count > 0) position += step == Vector2.zero ? Vector2.right * 50f : step;
            Edit("Append line point", () =>
            {
                _line.AddPoint(new BezierKnot2D(position));
                _selected = count;
            });
        }

        private void SetTangent(bool incoming, Vector2 value)
        {
            var knot = _line.GetPoint(_selected);
            bool mirror = _tangentMode == TangentMode.Mirror;
            if (incoming) knot.TangentIn = value;
            else knot.TangentOut = value;
            if (mirror)
            {
                if (incoming) knot.TangentOut = -value;
                else knot.TangentIn = -value;
            }
            Edit("Edit line tangent", () => _line.UpdatePoint(_selected, knot));
        }

        private void Edit(string label, Action change)
        {
            // Scene handles share these actions. Unity only allows direct target edits in OnSceneGUI.
            Undo.RecordObject(_line, label);
            change();
            PrefabUtility.RecordPrefabInstancePropertyModifications(_line);
            SelectPoint(_selected);
        }

        private void OnSceneGUI()
        {
            if (_line == null || !SessionState.GetBool(ShowGizmosKey, true)) return;
            int count = _line.PointCount;
            if (count == 0) return;
            _selected = Mathf.Clamp(_selected, 0, count - 1);

            using (new Handles.DrawingScope(Color.cyan))
            {
                if (Event.current.type == EventType.Repaint) DrawPreview();
                Transform tr = _line.transform;
                for (int i = 0; i < count; i++)
                {
                    Vector2 position = _line.GetPoint(i).Position;
                    if (!float.IsFinite(position.x) || !float.IsFinite(position.y)) continue;
                    Vector3 world = tr.TransformPoint(position);
                    float size = HandleUtility.GetHandleSize(world);
                    Handles.color = i == _selected ? Color.yellow : Color.white;
                    int id = GUIUtility.GetControlID(FocusType.Passive);
                    EditorGUI.BeginChangeCheck();
                    Vector3 moved = DragHandle(id, world, size * (i == _selected ? 0.1f : 0.075f));
                    if (GUIUtility.hotControl == id && _selected != i) SelectPoint(i);
                    if (EditorGUI.EndChangeCheck())
                    {
                        _selected = i;
                        Edit("Move line point", () => _line.SetPointPosition(_selected, tr.InverseTransformPoint(moved)));
                    }
                }
                DrawSelectedPoint();
            }
        }

        private Vector3 DragHandle(int id, Vector3 world, float size)
        {
            Transform tr = _line.transform;
            return Handles.Slider2D(id, world, tr.forward, tr.right, tr.up, size, Handles.DotHandleCap, Vector2.zero);
        }

        private void DrawPreview()
        {
            _line.CopySampledPointsTo(_samples);
            if (_samples.Count < 2) return;
            if (_preview.Length < _samples.Count) _preview = new Vector3[_samples.Count];
            Transform tr = _line.transform;
            for (int i = 0; i < _samples.Count; i++) _preview[i] = tr.TransformPoint(_samples[i]);
            Handles.DrawAAPolyLine(2f, _samples.Count, _preview);

            if (!_line.raycastTarget || !_line.TryGetRaycastRange(out float start, out float end)) return;
            Handles.color = Color.red;
            if (start > 0f) DrawBoundary(start);
            if (end < _line.Length) DrawBoundary(end);

            void DrawBoundary(float distance)
            {
                if (!_line.TryGetPointAtDistance(distance, out Vector2 position, out Vector2 normal)) return;
                Vector3 world = tr.TransformPoint(position);
                Vector3 offset = tr.TransformVector(normal * (_line.Thickness * 0.5f + _line.RaycastExtraThickness));
                Handles.DrawLine(world - offset, world + offset, 2f);
            }
        }

        private void DrawSelectedPoint()
        {
            var knot = _line.GetPoint(_selected);
            Vector2 position = knot.Position;
            if (!float.IsFinite(position.x) || !float.IsFinite(position.y) || !float.IsFinite(knot.Rotation)) return;

            Transform tr = _line.transform;
            Vector3 world = tr.TransformPoint(position);
            float size = HandleUtility.GetHandleSize(world);
            Quaternion rotation = Quaternion.Euler(0, 0, knot.Rotation);
            Handles.Label(world + Vector3.up * (size * 0.35f), $"P{_selected}");
            Handles.color = new Color(1f, 0.55f, 0.1f);
            EditorGUI.BeginChangeCheck();
            Quaternion updated = Handles.Disc(tr.rotation * rotation, world, tr.forward, size * 0.45f, false, 0f);
            if (EditorGUI.EndChangeCheck())
            {
                float angle = (Quaternion.Inverse(tr.rotation) * updated).eulerAngles.z;
                Edit("Rotate line point", () => _line.SetPointRotation(_selected, angle));
            }

            DrawTangent(knot.TangentIn, true);
            DrawTangent(knot.TangentOut, false);

            void DrawTangent(Vector2 tangent, bool incoming)
            {
                if (!float.IsFinite(tangent.x) || !float.IsFinite(tangent.y)) return;
                int id = GUIUtility.GetControlID(FocusType.Passive);
                bool zero = tangent == Vector2.zero;
                // Give a collapsed tangent a pickable handle without changing its stored value.
                Vector3 tip = zero
                    ? world + tr.TransformVector(rotation * Vector3.right).normalized * (incoming ? -0.25f : 0.25f) * size
                    : world + tr.TransformVector(rotation * (Vector3)tangent);
                Handles.color = incoming ? Color.green : new Color(0.35f, 0.65f, 1f);
                if (zero) Handles.DrawDottedLine(world, tip, 3f);
                else Handles.DrawLine(world, tip);
                EditorGUI.BeginChangeCheck();
                Vector3 moved = DragHandle(id, tip, size * 0.065f);
                if (!EditorGUI.EndChangeCheck()) return;
                Vector3 local = tr.InverseTransformVector(moved - world);
                SetTangent(incoming, Quaternion.Inverse(rotation) * local);
            }
        }
    }
}
