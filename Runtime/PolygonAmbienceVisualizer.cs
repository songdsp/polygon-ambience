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
        [SerializeField] bool m_ShowHud = false;

        [Tooltip("Debug panel: distance from the listener to every edge, the two nearest edges and whether they form a notch. Also labels the edges and highlights the nearest two in the scene.")]
        [SerializeField] bool m_ShowEdgeDebug = true;

        [SerializeField, Min(0.005f)] float m_OutlineWidth = 0.06f;
        [Tooltip("Lift above the area's plane to avoid z-fighting with the ground.")]
        [SerializeField] float m_OutlineHeightOffset = 0.03f;
        [SerializeField, Min(0.1f)] float m_BeamHeight = 4f;
        [SerializeField, Min(0.005f)] float m_BeamWidth = 0.05f;

        PolygonAmbienceArea m_Area;
        Material m_Material;
        LineRenderer m_Outline;
        readonly LineRenderer[] m_Beams = new LineRenderer[PolygonAmbienceArea.MaxSupportedSources];
        readonly Vector3[] m_Sources = new Vector3[PolygonAmbienceArea.MaxSupportedSources];
        Vector3[] m_OutlinePositions = Array.Empty<Vector3>();
        PolygonAmbienceQuery m_LastQuery;
        int m_VisibleSources;
        readonly SourceTransition m_Transition = new SourceTransition();
        bool m_HasListener;
        string m_ListenerName;
        GUIStyle m_HudStyle;
        GUIStyle m_EdgeLabelStyle;

        // Edge debug
        readonly LineRenderer[] m_EdgeHighlights = new LineRenderer[2];
        float[] m_EdgeDistances = Array.Empty<float>();
        Vector2[] m_EdgeClosest = Array.Empty<Vector2>();
        int[] m_EdgeClosestVertex = Array.Empty<int>(); // -1 = interior point, else the vertex it clamps to
        bool[] m_EdgeFacesListener = Array.Empty<bool>(); // listener on the outer side of the edge
        int m_NearestEdge = -1;
        int m_SecondEdge = -1;
        int m_ChosenNotch = -1;
        int m_DebugSourceCount;
        // Per notch: listener in the mouth, first / last wall visible, summed wall distance.
        bool[] m_NotchInMouth = Array.Empty<bool>();
        bool[] m_NotchFirstVisible = Array.Empty<bool>();
        bool[] m_NotchLastVisible = Array.Empty<bool>();
        float[] m_NotchScore = Array.Empty<float>();
        readonly System.Text.StringBuilder m_Panel = new System.Text.StringBuilder();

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
            for (int i = 0; i < m_EdgeHighlights.Length; i++)
            {
                Color c = i == 0 ? PolygonAmbienceArea.PrimarySourceColor : PolygonAmbienceArea.SecondarySourceColor;
                m_EdgeHighlights[i] = CreateLine("Nearest Edge " + i, c, m_OutlineWidth * 2.5f);
                m_EdgeHighlights[i].positionCount = 2;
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
            for (int i = 0; i < m_EdgeHighlights.Length; i++)
            {
                if (m_EdgeHighlights[i] != null)
                    Destroy(m_EdgeHighlights[i].gameObject);
                m_EdgeHighlights[i] = null;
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
                // Same transitions as the audio backends: beams glide instead of jumping.
                m_VisibleSources = m_Transition.Apply(listener.position, m_Sources, m_LastQuery, m_Area.WorldPolygonXZ,
                    Time.deltaTime, m_Area.TransitionTime);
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

            UpdateEdgeDebug(listener);
        }

        /// <summary>Collects what <see cref="PolygonMath.FindSources"/> looks at, plus its real decision, for display.</summary>
        void UpdateEdgeDebug(Transform listener)
        {
            ReadOnlySpan<Vector2> poly = m_Area.WorldPolygonXZ;
            ReadOnlySpan<Notch> notches = m_Area.Notches;
            int n = poly.Length;
            if (m_EdgeDistances.Length != n)
            {
                m_EdgeDistances = new float[n];
                m_EdgeClosestVertex = new int[n];
                m_EdgeFacesListener = new bool[n];
            }
            if (m_NotchInMouth.Length != notches.Length)
            {
                m_NotchInMouth = new bool[notches.Length];
                m_NotchFirstVisible = new bool[notches.Length];
                m_NotchLastVisible = new bool[notches.Length];
                m_NotchScore = new float[notches.Length];
            }
            m_NearestEdge = m_SecondEdge = m_ChosenNotch = -1;
            m_DebugSourceCount = 0;

            bool active = m_ShowEdgeDebug && listener != null && n >= 3;
            if (active)
            {
                var p = new Vector2(listener.position.x, listener.position.z);
                float orientation = Mathf.Sign(PolygonMath.SignedArea(poly));
                if (m_EdgeClosest.Length != n)
                    m_EdgeClosest = new Vector2[n];
                Vector2[] closest = m_EdgeClosest;
                for (int i = 0; i < n; i++)
                {
                    Vector2 a = poly[i], b = poly[(i + 1) % n];
                    float t = PolygonMath.ClosestPointOnSegment(a, b, p, out closest[i]);
                    m_EdgeDistances[i] = (closest[i] - p).magnitude;
                    m_EdgeClosestVertex[i] = t <= 1e-4f ? i : t >= 1f - 1e-4f ? (i + 1) % n : -1;
                    m_EdgeFacesListener[i] = PolygonMath.FacesPoint(a, b, p, orientation);
                }

                for (int k = 0; k < notches.Length; k++)
                {
                    Notch notch = notches[k];
                    m_NotchInMouth[k] = PolygonMath.InMouth(poly, notch, p, orientation);
                    m_NotchFirstVisible[k] = PolygonMath.IsVisible(poly, p, closest[notch.FirstWall], notch.FirstWall);
                    m_NotchLastVisible[k] = PolygonMath.IsVisible(poly, p, closest[notch.LastWall], notch.LastWall);
                    m_NotchScore[k] = m_EdgeDistances[notch.FirstWall] + m_EdgeDistances[notch.LastWall];
                }

                // The real decision (inside the polygon the Area only asks for one source).
                Span<SourceCandidate> results = stackalloc SourceCandidate[2];
                bool inside = PolygonMath.ContainsPoint(poly, p);
                m_DebugSourceCount = PolygonMath.FindSources(poly, notches, p, inside ? results.Slice(0, 1) : results,
                    out m_ChosenNotch);
                m_NearestEdge = m_DebugSourceCount > 0 ? results[0].EdgeIndex : -1;
                m_SecondEdge = m_DebugSourceCount > 1 ? results[1].EdgeIndex : -1;
            }

            ReadOnlySpan<Vector3> outline = m_Area.WorldOutline;
            for (int k = 0; k < m_EdgeHighlights.Length; k++)
            {
                int edge = k == 0 ? m_NearestEdge : m_SecondEdge;
                bool visible = active && edge >= 0;
                m_EdgeHighlights[k].enabled = visible;
                if (!visible)
                    continue;
                Vector3 lift = Vector3.up * (m_OutlineHeightOffset * 2f);
                m_EdgeHighlights[k].SetPosition(0, outline[edge] + lift);
                m_EdgeHighlights[k].SetPosition(1, outline[(edge + 1) % n] + lift);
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
                       (m_Transition.SecondaryWeight > 0f ? $"  ·  2nd {m_Transition.SecondaryWeight * 100f:F0}%" : "") +
                       (m_Transition.IsGliding ? "  ·  gliding to another edge" : "");
            }

            var content = new GUIContent(text);
            Vector2 size = m_HudStyle.CalcSize(content);
            GUI.Box(new Rect(12f, 12f, size.x, size.y), content, m_HudStyle);

            if (m_ShowEdgeDebug && m_HasListener)
                DrawEdgeDebug(12f + size.y + 8f);
        }

        void DrawEdgeDebug(float top)
        {
            ReadOnlySpan<Notch> notches = m_Area.Notches;
            ReadOnlySpan<Vector3> outline = m_Area.WorldOutline;
            int n = Mathf.Min(m_EdgeDistances.Length, outline.Length);
            if (n < 3 || m_NearestEdge < 0)
                return;

            const string primary = "#4dff4d", secondary = "#ffd933", dim = "#9a9a9a";
            m_Panel.Clear();
            m_Panel.Append("<b>Edges</b>  (distance from listener)\n");
            for (int i = 0; i < n; i++)
            {
                string color = i == m_NearestEdge ? primary : i == m_SecondEdge ? secondary : null;
                string mark = i == m_NearestEdge ? "src1" : i == m_SecondEdge ? "src2" : "    ";
                string facing = m_EdgeFacesListener[i] ? "front" : "back ";
                string line = $"{mark}  E{i}  v{i}→v{(i + 1) % n}   {m_EdgeDistances[i],6:F2} m   {facing}   {WallOf(notches, i)}";
                if (m_EdgeClosestVertex[i] >= 0)
                    line += $"   (at v{m_EdgeClosestVertex[i]})";
                m_Panel.Append(color != null ? $"<color={color}>{line}</color>" : line).Append('\n');
            }

            m_Panel.Append("\n<b>Notches</b>  (2 sources when in the mouth and both walls visible)\n");
            for (int k = 0; k < notches.Length && k < m_NotchInMouth.Length; k++)
            {
                Notch notch = notches[k];
                string walls = $"E{notch.FirstWall}+E{notch.LastWall}";
                string line = $"{(k == m_ChosenNotch ? "► " : "   ")}notch {(char)('A' + k)}  {walls}   mouth {YesNo(m_NotchInMouth[k])}" +
                              $"   visible E{notch.FirstWall} {YesNo(m_NotchFirstVisible[k])} / E{notch.LastWall} {YesNo(m_NotchLastVisible[k])}" +
                              $"   Σ {m_NotchScore[k]:F2} m";
                string color = k == m_ChosenNotch ? secondary : m_NotchInMouth[k] ? null : dim;
                m_Panel.Append(color != null ? $"<color={color}>{line}</color>" : line).Append('\n');
            }

            m_Panel.Append(m_ChosenNotch >= 0
                ? $"⇒ 2 sources on notch {(char)('A' + m_ChosenNotch)}: E{m_NearestEdge} + E{m_SecondEdge}"
                : $"⇒ 1 source on the nearest edge E{m_NearestEdge}");

            var content = new GUIContent(m_Panel.ToString());
            Vector2 size = m_HudStyle.CalcSize(content);
            GUI.Box(new Rect(12f, top, size.x, size.y), content, m_HudStyle);

            // Edge labels at the edge midpoints.
            Camera cam = Camera.main;
            if (cam == null)
                return;
            m_EdgeLabelStyle ??= new GUIStyle(GUI.skin.label)
            {
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                richText = true,
            };
            for (int i = 0; i < n; i++)
            {
                Vector3 mid = (outline[i] + outline[(i + 1) % n]) * 0.5f + Vector3.up * 0.4f;
                Vector3 sp = cam.WorldToScreenPoint(mid);
                if (sp.z <= 0f)
                    continue;
                string labelColor = i == m_NearestEdge ? primary : i == m_SecondEdge ? secondary : "#ffffff";
                GUI.Label(new Rect(sp.x - 30f, Screen.height - sp.y - 12f, 60f, 24f),
                    $"<color={labelColor}>E{i}</color>", m_EdgeLabelStyle);
            }
        }

        static string YesNo(bool value) => value ? "yes" : "no ";

        /// <summary>"notch A wall" when the edge is a side wall of a notch, otherwise empty.</summary>
        static string WallOf(ReadOnlySpan<Notch> notches, int edge)
        {
            for (int k = 0; k < notches.Length; k++)
            {
                if (notches[k].FirstWall == edge || notches[k].LastWall == edge)
                    return $"notch {(char)('A' + k)} wall";
            }
            return "";
        }
    }
}
