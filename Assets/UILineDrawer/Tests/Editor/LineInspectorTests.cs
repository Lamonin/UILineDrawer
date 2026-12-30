using System.Collections;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Maro.UILineDrawer.Tests
{
    [TestFixture, Category("Regression")]
    public sealed class LineInspectorTests
    {
        private GameObject _object;
        private UILineDrawer _line;
        private Editor _editor;

        [SetUp]
        public void SetUp()
        {
            _object = new GameObject("Inspector test", typeof(RectTransform), typeof(UILineDrawer));
            _line = _object.GetComponent<UILineDrawer>();
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_editor);
            Object.DestroyImmediate(_object);
        }

        [Test]
        public void MixedSelection_ExposesSharedSettingsWithoutChangingEitherPath()
        {
            var other = new GameObject("Other line", typeof(RectTransform), typeof(UILineDrawer));
            try
            {
                var second = other.GetComponent<UILineDrawer>();
                second.ClearPoints();
                second.UseGradient = true;
                second.SamplingMode = LineSamplingMode.Uniform;
                second.RaycastStartOffset = 0.25f;
                _editor = Editor.CreateEditor(new Object[] { _line, second });
                var root = _editor.CreateInspectorGUI();
                Assert.IsInstanceOf<UILineDrawerEditor>(_editor);
                Assert.IsNull(root.Q("pointDetails"));
                Assert.IsNotNull(root.Q("m_Thickness"));
                Assert.IsFalse(root.Q("m_Color").ClassListContains("line-hidden"));
                Assert.IsFalse(root.Q("m_Gradient").ClassListContains("line-hidden"));
                Assert.IsFalse(root.Q("m_UniformDistribution").ClassListContains("line-hidden"));
                Assert.IsTrue(root.Q("activeRange").ClassListContains("line-hidden"));
                Assert.AreEqual(2, _line.PointCount);
                Assert.AreEqual(0, second.PointCount);
                Assert.IsTrue(second.UseGradient);
                Assert.IsFalse(_line.UseGradient);
            }
            finally
            {
                Object.DestroyImmediate(other);
            }
        }

        [UnityTest]
        public IEnumerator BoundInspector_UpdatesPointsAndTracksUndoAndSerializedSettings()
        {
            _editor = Editor.CreateEditor(_line);
            var root = _editor.CreateInspectorGUI();
            var host = ScriptableObject.CreateInstance<InspectorHost>();
            try
            {
                host.ShowUtility();
                host.rootVisualElement.Add(root);
                root.Bind(_editor.serializedObject);
                yield return null;
                Assert.AreEqual(DisplayStyle.None, root.Q("m_UniformDistribution").resolvedStyle.display);
                Assert.AreEqual(DisplayStyle.None, root.Q("m_Gradient").resolvedStyle.display);

                var selector = root.Q<SliderInt>("pointIndex");
                selector.value = 1;
                var otherEditor = Editor.CreateEditor(_line);
                try
                {
                    var other = otherEditor.CreateInspectorGUI();
                    Assert.AreEqual(1, other.Q<SliderInt>("pointIndex").value);
                    selector.value = 0;
                    Assert.AreEqual(0, other.Q<SliderInt>("pointIndex").value);
                    selector.value = 1;
                }
                finally
                {
                    Object.DestroyImmediate(otherEditor);
                }
                var position = root.Q("pointDetails").Q<Vector2Field>();
                Assert.AreEqual(new Vector2(50, 0), position.value);
                Undo.IncrementCurrentGroup();
                position.value = new Vector2(100, 10);
                Undo.FlushUndoRecordObjects();
                Assert.AreEqual(new Vector2(100, 10), (Vector2)_line.GetPoint(1).Position);
                Undo.PerformUndo();
                _editor.serializedObject.Update();
                Assert.AreEqual(new Vector2(50, 0), (Vector2)_line.GetPoint(1).Position);

                var serialized = _editor.serializedObject;
                serialized.FindProperty("m_UseGradient").boolValue = true;
                serialized.FindProperty("m_SamplingMode").intValue = (int)LineSamplingMode.Uniform;
                serialized.FindProperty("m_RaycastTarget").boolValue = false;
                serialized.ApplyModifiedProperties();
                double deadline = EditorApplication.timeSinceStartup + 3;
                while (root.Q("m_Gradient").resolvedStyle.display != DisplayStyle.Flex
                       && EditorApplication.timeSinceStartup < deadline)
                    yield return null;
                Assert.AreEqual(new Vector2(50, 0), position.value);
                Assert.AreEqual(DisplayStyle.Flex, root.Q("m_Gradient").resolvedStyle.display);
                Assert.AreEqual(DisplayStyle.Flex, root.Q("m_UniformDistribution").resolvedStyle.display);
                Assert.AreEqual(DisplayStyle.None, root.Q("raycastOptions").resolvedStyle.display);

                selector.value = 0;
                var split = root.Query<Button>().Where(b => b.text == "Split").First();
                using (var submit = NavigationSubmitEvent.GetPooled())
                {
                    submit.target = split;
                    split.SendEvent(submit);
                }
                Assert.AreEqual(3, _line.PointCount);
                Assert.AreEqual(1, selector.value);
                Assert.AreEqual(Vector2.zero, position.value);
            }
            finally
            {
                root.Unbind();
                host.Close();
            }
        }

        [UnityTest]
        public IEnumerator HiddenSceneHandles_KeepMirrorVisibleAndEditableOnPrefab()
        {
            const string modeKey = "Maro.UILineDrawer.TangentMode";
            const string visibleKey = "Maro.UILineDrawer.ShowGizmos";
            int previous = SessionState.GetInt(modeKey, 0);
            bool visible = SessionState.GetBool(visibleKey, true);
            string path = AssetDatabase.GenerateUniqueAssetPath("Assets/LineInspectorTest.prefab");
            var host = ScriptableObject.CreateInstance<InspectorHost>();
            GameObject instance = null;
            try
            {
                SessionState.SetInt(modeKey, 1);
                SessionState.SetBool(visibleKey, false);
                var prefab = PrefabUtility.SaveAsPrefabAsset(_object, path);
                instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                var line = instance.GetComponent<UILineDrawer>();
                _editor = Editor.CreateEditor(line);
                var root = _editor.CreateInspectorGUI();
                host.ShowUtility();
                host.rootVisualElement.Add(root);
                root.Bind(_editor.serializedObject);
                yield return null;
                var details = root.Q("pointDetails");
                var mode = details.Q<EnumField>();
                Assert.AreEqual(DisplayStyle.Flex, mode.resolvedStyle.display);
                var incoming = details.Query<Vector2Field>().Where(f => f.label == "Tangent in").First();
                incoming.value = Vector2.left * 4;
                Undo.FlushUndoRecordObjects();
                Assert.AreEqual(Vector2.right * 4, (Vector2)line.GetPoint(0).TangentOut);
                Assert.IsTrue(PrefabUtility.HasPrefabInstanceAnyOverrides(instance, false));
                mode.value = (System.Enum)System.Enum.ToObject(mode.value.GetType(), 0);
                incoming.value = Vector2.left;
                Assert.AreEqual(Vector2.right * 4, (Vector2)line.GetPoint(0).TangentOut);
                root.Unbind();
                PrefabUtility.RevertPrefabInstance(instance, InteractionMode.AutomatedAction);
                Assert.AreEqual(Vector2.zero, (Vector2)instance.GetComponent<UILineDrawer>().GetPoint(0).TangentOut);
            }
            finally
            {
                SessionState.SetInt(modeKey, previous);
                SessionState.SetBool(visibleKey, visible);
                host.Close();
                Object.DestroyImmediate(instance);
                AssetDatabase.DeleteAsset(path);
            }
        }

        private sealed class InspectorHost : EditorWindow { }
    }
}
