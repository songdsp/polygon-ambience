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

        [Tooltip("Debug panel: distance from the listener to every edge, the two nearest edges and whether they form a notch. Also labels the edges and highlights the nearest two in the scene.")]
        [SerializeField] bool m_ShowEdgeDebug = true;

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
        GUIStyle m_EdgeLabelStyle;

        // Edge debug
        readonly LineRenderer[] m_EdgeHighlights = new LineRenderer[2];
        float[] m_EdgeDistances = Array.Empty<float>();
        int[] m_EdgeClosestVertex = Array.Empty<int>(); // -1 = interior point, else the vertex it clamps to
        bool[] m_EdgeFacesListener = Array.Empty<bool>(); // listener on the outer side of the edge
        int m_NearestEdge = -1;
        int m_SecondEdge = -1;
        int m_PartnerEdge = -1;
        int m_DebugSourceCount;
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

            UpdateEdgeDebug(listener);
        }

        /// <summary>Same nearest-two-edges search as <see cref="PolygonMath.FindSources"/>, kept for display.</summary>
        void UpdateEdgeDebug(Transform listener)
        {
            ReadOnlySpan<Vector2> poly = m_Area.WorldPolygonXZ;
            int n = poly.Length;
            if (m_EdgeDistances.Length != n)
            {
                m_EdgeDistances = new float[n];
                m_EdgeClosestVertex = new int[n];
                m_EdgeFacesListener = new bool[n];
            }
            m_NearestEdge = m_SecondEdge = m_PartnerEdge = -1;
            m_DebugSourceCount = 0;

            bool active = m_ShowEdgeDebug && listener != null && n >= 3;
            if (active)
            {
                var p = new Vector2(listener.position.x, listener.position.z);
                float orientation = Mathf.Sign(PolygonMath.SignedArea(poly));
                for (int i = 0; i < n; i++)
                {
                    Vector2 a = poly[i], b = poly[(i + 1) % n];
                    float t = PolygonMath.ClosestPointOnSegment(a, b, p, out Vector2 q);
                    m_EdgeDistances[i] = (q - p).magnitude;
                    m_EdgeClosestVertex[i] = t <= 1e-4f ? i : t >= 1f - 1e-4f ? (i + 1) % n : -1;
                    m_EdgeFacesListener[i] = PolygonMath.FacesPoint(a, b, p, orientation);
                }

                // The real decision, so the panel always matches what the audio gets.
                Span<SourceCandidate> results = stackalloc SourceCandidate[2];
                m_DebugSourceCount = PolygonMath.FindSources(poly, m_Area.EdgeChains, p, results,
                    out m_SecondEdge, out m_PartnerEdge);
                m_NearestEdge = m_DebugSourceCount > 0 ? results[0].EdgeIndex : -1;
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
                       (m_SecondaryBlend.Weight > 0f ? $"  ·  2nd {m_SecondaryBlend.Weight * 100f:F0}%" : "");
            }

            var content = new GUIContent(text);
            Vector2 size = m_HudStyle.CalcSize(content);
            GUI.Box(new Rect(12f, 12f, size.x, size.y), content, m_HudStyle);

            if (m_ShowEdgeDebug && m_HasListener)
                DrawEdgeDebug(12f + size.y + 8f);
        }

        void DrawEdgeDebug(float top)
        {
            ReadOnlySpan<int> chains = m_Area.EdgeChains;
            ReadOnlySpan<Vector3> outline = m_Area.WorldOutline;
            int n = Mathf.Min(m_EdgeDistances.Length, chains.Length);
            if (n < 3 || m_NearestEdge < 0)
                return;

            // Name the notches A, B, C … (chains that contain more than one edge).
            const string primary = "#4dff4d", secondary = "#ffd933";
            m_Panel.Clear();
            m_Panel.Append("<b>Edges</b>  (distance from listener; 2nd is chosen among front-facing edges)\n");
            for (int i = 0; i < n; i++)
            {
                string color = i == m_NearestEdge ? primary : i == m_SecondEdge ? secondary : null;
                string mark = i == m_NearestEdge ? "1st" : i == m_SecondEdge ? "2nd" : "   ";
                // Back-facing edges are skipped for the 2nd place: dim them.
                if (color == null && !m_EdgeFacesListener[i] && i != m_NearestEdge)
                    color = "#9a9a9a";
                string facing = m_EdgeFacesListener[i] ? "front" : "back ";
                string line = $"{mark}  E{i}  v{i}→v{(i + 1) % n}   {m_EdgeDistances[i],6:F2} m   {facing}   {NotchName(chains, i)}";
                if (m_EdgeClosestVertex[i] >= 0)
                    line += $"   (at v{m_EdgeClosestVertex[i]})";
                m_Panel.Append(color != null ? $"<color={color}>{line}</color>" : line).Append('\n');
            }

            string first = m_PartnerEdge >= 0 ? $"E{m_NearestEdge}/E{m_PartnerEdge} (shared vertex)" : $"E{m_NearestEdge}";
            m_Panel.Append(m_SecondEdge < 0
                ? $"Nearest: {first}, no other front-facing edge  ⇒  1 source"
                : $"Nearest: {first}  ·  2nd: E{m_SecondEdge}  →  " +
                  (m_DebugSourceCount == 2 ? "same notch  ⇒  2 sources" : "not one notch  ⇒  1 source"));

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
                string color = i == m_NearestEdge ? primary : i == m_SecondEdge ? secondary : "#ffffff";
                GUI.Label(new Rect(sp.x - 30f, Screen.height - sp.y - 12f, 60f, 24f),
                    $"<color={color}>E{i}</color>", m_EdgeLabelStyle);
            }
        }

        /// <summary>"notch A" … for edges that belong to a multi-edge chain, otherwise empty.</summary>
        static string NotchName(ReadOnlySpan<int> chains, int edge)
        {
            int id = chains[edge];
            int members = 0;
            for (int i = 0; i < chains.Length; i++)
                if (chains[i] == id)
                    members++;
            if (members < 2)
                return "";

            // Letter = rank of this chain among multi-edge chains, in edge order.
            int rank = 0;
            int lastCounted = int.MinValue;
            for (int i = 0; i < chains.Length; i++)
            {
                int c = chains[i];
                if (c == id)
                    break;
                if (c == lastCounted)
                    continue;
                int m = 0;
                for (int j = 0; j < chains.Length; j++)
                    if (chains[j] == c)
                        m++;
                if (m >= 2)
                {
                    rank++;
                    lastCounted = c;
                }
            }
            return "notch " + (char)('A' + rank);
        }
    }
}
