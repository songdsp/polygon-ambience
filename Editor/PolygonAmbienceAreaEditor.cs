using UnityEditor;
using UnityEngine;

namespace PolygonAmbience.Editor
{
    [CustomEditor(typeof(PolygonAmbienceArea))]
    [CanEditMultipleObjects]
    public sealed class PolygonAmbienceAreaEditor : UnityEditor.Editor
    {
        static readonly Color k_PrimarySourceColor = new Color(0.3f, 1f, 0.3f);
        static readonly Color k_SecondarySourceColor = new Color(1f, 0.85f, 0.2f);
        static readonly Color k_HandleColor = new Color(1f, 0.6f, 0.1f);

        const string k_PreviewPrefKey = "PolygonAmbience.PreviewListener";

        SerializedProperty m_ShapeSource;
        SerializedProperty m_StarPoints;
        SerializedProperty m_StarInnerRatio;
        SerializedProperty m_ShapeAsset;
        SerializedProperty m_Size;
        SerializedProperty m_BlendDistance;
        SerializedProperty m_MaxSources;
        SerializedProperty m_SecondaryDistanceRatio;
        SerializedProperty m_RequireLineOfSight;
        SerializedProperty m_GizmoColor;

        // Preview listener position is shared across selections so it stays put while you tweak.
        static Vector3? s_PreviewListener;
        readonly Vector3[] m_PreviewSources = new Vector3[PolygonAmbienceArea.MaxSupportedSources];

        static bool PreviewEnabled
        {
            get => EditorPrefs.GetBool(k_PreviewPrefKey, true);
            set => EditorPrefs.SetBool(k_PreviewPrefKey, value);
        }

        void OnEnable()
        {
            m_ShapeSource = serializedObject.FindProperty("m_ShapeSource");
            m_StarPoints = serializedObject.FindProperty("m_StarPoints");
            m_StarInnerRatio = serializedObject.FindProperty("m_StarInnerRatio");
            m_ShapeAsset = serializedObject.FindProperty("m_ShapeAsset");
            m_Size = serializedObject.FindProperty("m_Size");
            m_BlendDistance = serializedObject.FindProperty("m_BlendDistance");
            m_MaxSources = serializedObject.FindProperty("m_MaxSources");
            m_SecondaryDistanceRatio = serializedObject.FindProperty("m_SecondaryDistanceRatio");
            m_RequireLineOfSight = serializedObject.FindProperty("m_RequireLineOfSight");
            m_GizmoColor = serializedObject.FindProperty("m_GizmoColor");
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            EditorGUILayout.LabelField("Shape", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(m_ShapeSource);
            if (m_ShapeSource.hasMultipleDifferentValues ||
                m_ShapeSource.enumValueIndex == (int)PolygonAmbienceArea.ShapeSource.BuiltInStar)
            {
                EditorGUILayout.PropertyField(m_StarPoints);
                EditorGUILayout.PropertyField(m_StarInnerRatio);
            }
            if (m_ShapeSource.hasMultipleDifferentValues ||
                m_ShapeSource.enumValueIndex == (int)PolygonAmbienceArea.ShapeSource.Asset)
            {
                EditorGUILayout.PropertyField(m_ShapeAsset);
                if (!m_ShapeAsset.hasMultipleDifferentValues && m_ShapeAsset.objectReferenceValue == null)
                    EditorGUILayout.HelpBox("Assign a Polygon Shape asset.", MessageType.Warning);
            }
            EditorGUILayout.PropertyField(m_Size, new GUIContent("Size (X, Z) m"));

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Spatialization", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(m_BlendDistance);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Sources (outside)", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(m_MaxSources);
            EditorGUILayout.PropertyField(m_SecondaryDistanceRatio);
            EditorGUILayout.PropertyField(m_RequireLineOfSight);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Debug", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(m_GizmoColor);

            bool changed = serializedObject.ApplyModifiedProperties();
            if (changed)
            {
                foreach (Object t in targets)
                    ((PolygonAmbienceArea)t).MarkDirty();
                SceneView.RepaintAll();
            }

            EditorGUI.BeginChangeCheck();
            bool preview = EditorGUILayout.Toggle(
                new GUIContent("Preview Listener", "Drag the preview point in the Scene view to see which boundary points become sources."),
                PreviewEnabled);
            if (EditorGUI.EndChangeCheck())
            {
                PreviewEnabled = preview;
                SceneView.RepaintAll();
            }
        }

        void OnSceneGUI()
        {
            var area = (PolygonAmbienceArea)target;
            DrawSizeHandles(area);
            if (PreviewEnabled && !Application.isPlaying)
                DrawPreviewListener(area);
        }

        // ---------- Size handles ----------

        void DrawSizeHandles(PolygonAmbienceArea area)
        {
            Vector2[] shape = area.GetNormalizedShape();
            if (shape.Length < PolygonShape.MinVertices)
                return;

            // Normalized extents along each axis (the star is not symmetric in Y).
            float maxX = 0f, maxY = 0f, minY = 0f;
            foreach (Vector2 p in shape)
            {
                maxX = Mathf.Max(maxX, Mathf.Abs(p.x));
                maxY = Mathf.Max(maxY, p.y);
                minY = Mathf.Min(minY, p.y);
            }

            Transform t = area.transform;
            Vector2 size = area.Size;
            Handles.color = k_HandleColor;

            Vector2 newSize = size;
            newSize.x = AxisHandle(t, Vector3.right, size.x, maxX, newSize.x);
            newSize.x = AxisHandle(t, Vector3.left, size.x, maxX, newSize.x);
            newSize.y = AxisHandle(t, Vector3.forward, size.y, maxY, newSize.y);
            newSize.y = AxisHandle(t, Vector3.back, size.y, -minY, newSize.y);

            if (newSize != size)
            {
                Undo.RecordObject(area, "Resize Polygon Ambience Area");
                area.Size = newSize;
                EditorUtility.SetDirty(area);
            }
        }

        /// <summary>One slider on the bounding box edge along a local axis; returns the (possibly) updated size.</summary>
        static float AxisHandle(Transform t, Vector3 localAxis, float size, float normalizedExtent, float current)
        {
            if (normalizedExtent < 1e-4f)
                return current;

            Vector3 worldPos = t.TransformPoint(localAxis * (size * normalizedExtent));
            Vector3 worldDir = t.TransformDirection(localAxis).normalized;
            float handleSize = HandleUtility.GetHandleSize(worldPos) * 0.08f;

            EditorGUI.BeginChangeCheck();
            Vector3 moved = Handles.Slider(worldPos, worldDir, handleSize, Handles.CubeHandleCap, 0f);
            if (!EditorGUI.EndChangeCheck())
                return current;

            // Distance along the axis in local units (handles non-uniform transform scale).
            float localDistance = Vector3.Dot(t.InverseTransformPoint(moved), localAxis);
            return Mathf.Max(0.01f, localDistance / normalizedExtent);
        }

        // ---------- Preview listener ----------

        void DrawPreviewListener(PolygonAmbienceArea area)
        {
            if (s_PreviewListener == null)
            {
                Transform t = area.transform;
                s_PreviewListener = t.position + t.right * (area.Size.x * 1.5f);
            }

            Vector3 listener = s_PreviewListener.Value;
            EditorGUI.BeginChangeCheck();
            listener = Handles.PositionHandle(listener, Quaternion.identity);
            if (EditorGUI.EndChangeCheck())
                s_PreviewListener = listener;

            PolygonAmbienceQuery q = area.Query(listener, m_PreviewSources);

            for (int i = 0; i < q.SourceCount; i++)
            {
                Handles.color = i == 0 ? k_PrimarySourceColor : k_SecondarySourceColor;
                Handles.DrawAAPolyLine(3f, listener, m_PreviewSources[i]);
                Handles.SphereHandleCap(0, m_PreviewSources[i],
                    Quaternion.identity, HandleUtility.GetHandleSize(m_PreviewSources[i]) * 0.12f, EventType.Repaint);
            }

            string label = q.IsInside
                ? $"Inside  ·  2D  ·  {-q.SignedDistance:F2} m to edge"
                : $"Outside  ·  3D {q.SpatialBlend * 100f:F0}%  ·  {q.SignedDistance:F2} m  ·  {q.SourceCount} source(s)";
            Handles.Label(listener + Vector3.up * HandleUtility.GetHandleSize(listener) * 0.4f, label, EditorStyles.whiteBoldLabel);
        }
    }
}
