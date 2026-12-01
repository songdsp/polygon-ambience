using System;
using UnityEngine;

namespace PolygonAmbience
{
    /// <summary>
    /// Play-mode visualization of a <see cref="PolygonAmbienceArea"/> in the rendered game view: the outline drawn on
    /// the ground, a light beam at each active source, and an optional HUD readout. Uses the Area's debug listener
    /// (the rendering camera by default), so walking around in first person shows where the sound comes from.
    /// Debug aid only — not needed for audio.
    /// </summary>
    [AddComponentMenu("Audio/Polygon Ambience/Polygon Ambience Visualizer")]
    [RequireComponent(typeof(PolygonAmbienceArea))]
    [DisallowMultipleComponent]
    public sealed class PolygonAmbienceVisualizer : MonoBehaviour
    {
        [SerializeField] bool m_ShowOutline = true;
        [SerializeField] bool m_ShowSources = true;
        [SerializeField] bool m_ShowHud = true;

        [SerializeField, Min(0.005f)] float m_OutlineWidth = 0.08f;
        [Tooltip("Lift above the area's plane to avoid z-fighting with the ground.")]
        [SerializeField] float m_OutlineHeightOffset = 0.03f;
        [SerializeField, Min(0.1f)] float m_BeamHeight = 4f;
        [SerializeField, Min(0.005f)] float m_BeamWidth = 0.15f;

        PolygonAmbienceArea m_Area;
        Material m_Material;
        LineRenderer m_Outline;
        readonly LineRenderer[] m_Beams = new LineRenderer[PolygonAmbienceArea.MaxSupportedSources];
        readonly Vector3[] m_Sources = new Vector3[PolygonAmbienceArea.MaxSupportedSources];
        Vector3[] m_OutlinePositions = Array.Empty<Vector3>();
        PolygonAmbienceQuery m_LastQuery;
        int m_VisibleSources;
        readonly SecondarySourceBlend m_SecondaryBlend = new SecondarySourceBlend();
        bool m_HasListener;
        string m_ListenerName;
        GUIStyle m_HudStyle;

        void OnEnable()
        {
            m_Area = GetComponent<PolygonAmbienceArea>();

            Shader shader = Shader.Find("Sprites/Default");
            if (shader == null)
                shader = Shader.Find("Hidden/Internal-Colored");
            if (shader == null)
            {
                Debug.LogWarning("[PolygonAmbience] No unlit shader found for the visualizer; outline and beams disabled.", this);
                return;
            }
            m_Material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };

            m_Outline = CreateLine("Outline", m_Area.GizmoColor, m_OutlineWidth);
            m_Outline.loop = true;
            for (int i = 0; i < m_Beams.Length; i++)
            {
                Color c = i == 0 ? PolygonAmbienceArea.PrimarySourceColor : PolygonAmbienceArea.SecondarySourceColor;
                m_Beams[i] = CreateLine("Source " + i, c, m_BeamWidth);
                m_Beams[i].positionCount = 2;
            }
        }

        void OnDisable()
        {
            if (m_Outline != null)
                Destroy(m_Outline.gameObject);
            for (int i = 0; i < m_Beams.Length; i++)
            {
                if (m_Beams[i] != null)
                    Destroy(m_Beams[i].gameObject);
                m_Beams[i] = null;
            }
            if (m_Material != null)
                Destroy(m_Material);
        }

        LineRenderer CreateLine(string name, Color color, float width)
        {
            var go = new GameObject("[PolygonAmbience] " + name) { hideFlags = HideFlags.DontSave };
            go.transform.SetParent(transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.sharedMaterial = m_Material;
            lr.useWorldSpace = true;
            lr.startColor = lr.endColor = color;
            lr.startWidth = lr.endWidth = width;
            lr.numCornerVertices = 2;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            lr.enabled = false;
            return lr;
        }

        void LateUpdate()
        {
            if (m_Area == null || m_Material == null)
                return;

            UpdateOutline();

            Transform listener = m_Area.ResolveDebugListener();
            m_HasListener = listener != null;
            m_LastQuery = default;
            m_VisibleSources = 0;
            if (m_HasListener)
            {
                m_ListenerName = listener.name;
                m_LastQuery = m_Area.Query(listener.position, m_Sources);
                // Same fade as the audio backends: the second beam glides in / out.
                m_VisibleSources = m_SecondaryBlend.Apply(listener.position, m_Sources, m_LastQuery.SourceCount,
                    Time.deltaTime, m_Area.SecondaryTransitionTime);
            }

            for (int i = 0; i < m_Beams.Length; i++)
            {
                bool visible = m_ShowSources && m_HasListener && i < m_VisibleSources;
                m_Beams[i].enabled = visible;
                if (!visible)
                    continue;

                // Beam stands on the area's plane, not at listener height, so it reads as a post on the boundary.
                Vector3 baseP = m_Sources[i];
                baseP.y = transform.position.y;
                m_Beams[i].SetPosition(0, baseP);
                m_Beams[i].SetPosition(1, baseP + Vector3.up * m_BeamHeight);
            }
        }

        void UpdateOutline()
        {
            m_Outline.enabled = m_ShowOutline;
            if (!m_ShowOutline)
                return;

            ReadOnlySpan<Vector3> outline = m_Area.WorldOutline;
            if (m_OutlinePositions.Length != outline.Length)
                m_OutlinePositions = new Vector3[outline.Length];
            for (int i = 0; i < outline.Length; i++)
                m_OutlinePositions[i] = outline[i] + Vector3.up * m_OutlineHeightOffset;

            m_Outline.positionCount = m_OutlinePositions.Length;
            m_Outline.SetPositions(m_OutlinePositions);
            m_Outline.startColor = m_Outline.endColor = m_Area.GizmoColor;
        }

        void OnGUI()
        {
            if (!m_ShowHud)
                return;

            m_HudStyle ??= new GUIStyle(GUI.skin.box)
            {
                alignment = TextAnchor.UpperLeft,
                fontSize = 14,
                richText = true,
                padding = new RectOffset(10, 10, 8, 8),
            };

            string text;
            if (!m_HasListener)
            {
                text = $"<b>{name}</b>\nNo listener (tag the player camera MainCamera)";
            }
            else if (m_LastQuery.IsInside)
            {
                text = $"<b>{name}</b>  ·  {m_ListenerName}\n<color=#7fd4ff>INSIDE</color>  ·  2D\n" +
                       $"{-m_LastQuery.SignedDistance:F2} m to edge";
            }
            else
            {
                text = $"<b>{name}</b>  ·  {m_ListenerName}\n<color=#ffd24d>OUTSIDE</color>  ·  3D {m_LastQuery.SpatialBlend * 100f:F0}%\n" +
                       $"{m_LastQuery.SignedDistance:F2} m  ·  {m_LastQuery.SourceCount} source(s)" +
                       (m_SecondaryBlend.Weight > 0f ? $"  ·  2nd {m_SecondaryBlend.Weight * 100f:F0}%" : "");
            }

            var content = new GUIContent(text);
            Vector2 size = m_HudStyle.CalcSize(content);
            GUI.Box(new Rect(12f, 12f, size.x, size.y), content, m_HudStyle);
        }
    }
}
