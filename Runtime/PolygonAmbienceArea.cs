using System;
using UnityEngine;

namespace PolygonAmbience
{
    /// <summary>
    /// Result of <see cref="PolygonAmbienceArea.Query"/>.
    /// </summary>
    public struct PolygonAmbienceQuery
    {
        /// <summary>Signed horizontal distance to the boundary in meters: negative inside, positive outside.</summary>
        public float SignedDistance;

        /// <summary>0 = fully 2D (inside / on the boundary), 1 = fully 3D (at least BlendDistance outside).</summary>
        public float SpatialBlend;

        /// <summary>Number of world positions written to the caller's buffer.</summary>
        public int SourceCount;

        /// <summary>Edge (i = vertex i → i+1 of <see cref="PolygonAmbienceArea.WorldPolygonXZ"/>) of source 0, or -1.</summary>
        public int PrimaryEdge;

        /// <summary>Edge of source 1, or -1.</summary>
        public int SecondaryEdge;

        public bool IsInside => SignedDistance < 0f;
    }

    /// <summary>
    /// A polygon ambience zone on the XZ plane of this transform, infinitely tall.
    /// Audio-middleware agnostic: it answers "where should the sound come from and how 3D should it be" for a
    /// listener position. Backend components (e.g. the Wwise emitter) call <see cref="Query"/> every frame.
    /// </summary>
    [AddComponentMenu("Audio/Polygon Ambience/Polygon Ambience Area")]
    [DisallowMultipleComponent]
    public sealed class PolygonAmbienceArea : MonoBehaviour
    {
        public enum ShapeSource
        {
            /// <summary>Upper half hexagon + lower half star, see <see cref="DefaultShapeGenerator"/>.</summary>
            BuiltIn,
            Asset,
        }

        /// <summary>One source, or two when the listener stands in a notch.</summary>
        public const int MaxSupportedSources = 2;
        public const float DefaultSize = 8f;

        [Header("Shape")]
        [SerializeField] ShapeSource m_ShapeSource = ShapeSource.BuiltIn;

        [Tooltip("Star half: inner / outer radius. 0.382 is a regular pentagram; smaller = deeper notches, 1 = no notches.")]
        [SerializeField, Range(0.05f, 1f)]
        float m_StarInnerRatio = 0.382f;

        [SerializeField] PolygonShape m_ShapeAsset;

        [Tooltip("Meters. Normalized shape X → local X, normalized shape Y → local Z. For the built-in shape this is the outer radius per axis.")]
        [SerializeField] Vector2 m_Size = new Vector2(DefaultSize, DefaultSize);

        [Header("Spatialization")]
        [Tooltip("Outside the boundary the sound crossfades from 2D to 3D over this distance (meters).")]
        [SerializeField, Min(0f)] float m_BlendDistance = 10f;

        [Tooltip("Seconds for source transitions: the second source fading in / out when the listener enters / leaves a notch, and a source gliding around the listener when it moves to another edge. Audio backends also send the second source's blend to the middleware (e.g. a Wwise RTPC).")]
        [SerializeField, Min(0f), UnityEngine.Serialization.FormerlySerializedAs("m_SecondaryTransitionTime")]
        float m_TransitionTime = 0.5f;

        [Header("Debug")]
        [SerializeField] Color m_GizmoColor = new Color(0.2f, 0.8f, 1f, 1f);

        [Tooltip("Listener used for gizmos and the visualizer. Empty = the rendering camera (Camera.main), i.e. the player's first-person camera.")]
        [SerializeField] Transform m_DebugListener;

        public static readonly Color PrimarySourceColor = new Color(0.3f, 1f, 0.3f);
        public static readonly Color SecondarySourceColor = new Color(1f, 0.85f, 0.2f);

        // ---- Cache (world space, rebuilt when shape / size / transform change) ----
        [NonSerialized] Vector2[] m_WorldXZ = Array.Empty<Vector2>();
        [NonSerialized] Vector3[] m_WorldGizmo = Array.Empty<Vector3>();
        [NonSerialized] bool[] m_IsNotch = Array.Empty<bool>();
        [NonSerialized] Notch[] m_Notches = Array.Empty<Notch>();
        [NonSerialized] int m_NotchCount;
        readonly SourceCandidate[] m_Results = new SourceCandidate[MaxSupportedSources];
        readonly Vector3[] m_GizmoSources = new Vector3[MaxSupportedSources];
        [NonSerialized] bool m_Dirty = true;
        [NonSerialized] Matrix4x4 m_CachedMatrix;
        [NonSerialized] PolygonShape m_CachedAsset;
        [NonSerialized] int m_CachedAssetVersion = -1;

        // ---- Properties ----
        public ShapeSource Source { get => m_ShapeSource; set { m_ShapeSource = value; m_Dirty = true; } }
        public float StarInnerRatio { get => m_StarInnerRatio; set { m_StarInnerRatio = Mathf.Clamp(value, 0.05f, 1f); m_Dirty = true; } }
        public PolygonShape ShapeAsset { get => m_ShapeAsset; set { m_ShapeAsset = value; m_Dirty = true; } }
        public Vector2 Size { get => m_Size; set { m_Size = ClampSize(value); m_Dirty = true; } }
        public float BlendDistance { get => m_BlendDistance; set => m_BlendDistance = Mathf.Max(0f, value); }
        public float TransitionTime { get => m_TransitionTime; set => m_TransitionTime = Mathf.Max(0f, value); }
        public Color GizmoColor => m_GizmoColor;
        public Transform DebugListener { get => m_DebugListener; set => m_DebugListener = value; }

        /// <summary>
        /// The listener used for debug display: <see cref="DebugListener"/> if assigned, otherwise the rendering
        /// camera (<see cref="Camera.main"/>, the camera tagged MainCamera — the player's first-person camera).
        /// Null when neither exists. Audio backends use their own listener; this is for visualization only.
        /// </summary>
        public Transform ResolveDebugListener()
        {
            if (m_DebugListener != null)
                return m_DebugListener;
            Camera main = Camera.main;
            return main != null ? main.transform : null;
        }

        /// <summary>World-space outline projected on the XZ plane. Valid until the next shape / transform change.</summary>
        public ReadOnlySpan<Vector2> WorldPolygonXZ
        {
            get
            {
                EnsureCache();
                return m_WorldXZ;
            }
        }

        /// <summary>Per-vertex notch flags of <see cref="WorldPolygonXZ"/> (precomputed with the shape).</summary>
        public ReadOnlySpan<bool> NotchVertices
        {
            get
            {
                EnsureCache();
                return m_IsNotch;
            }
        }

        /// <summary>
        /// Notches of <see cref="WorldPolygonXZ"/> (precomputed with the shape). Standing in a notch's mouth and
        /// seeing both of its side walls gives two sources.
        /// </summary>
        public ReadOnlySpan<Notch> Notches
        {
            get
            {
                EnsureCache();
                return m_Notches.AsSpan(0, m_NotchCount);
            }
        }

        /// <summary>Number of notches (concave pockets) in the shape.</summary>
        public int NotchCount
        {
            get
            {
                EnsureCache();
                return m_NotchCount;
            }
        }

        /// <summary>World-space outline at the transform's height, for drawing.</summary>
        public ReadOnlySpan<Vector3> WorldOutline
        {
            get
            {
                EnsureCache();
                return m_WorldGizmo;
            }
        }

        /// <summary>
        /// Evaluates the zone for a listener. Writes source positions (world space, at the listener's height, nearest
        /// first) into <paramref name="worldSources"/>.
        /// Outside, in the mouth of a notch with both side walls visible: the nearest point on each wall.
        /// Otherwise (and always inside): one source, the nearest boundary point, which keeps the 3D position
        /// continuous when the listener crosses the boundary.
        /// </summary>
        public PolygonAmbienceQuery Query(Vector3 listenerWorld, Span<Vector3> worldSources)
        {
            EnsureCache();
            var query = new PolygonAmbienceQuery
            {
                SignedDistance = float.PositiveInfinity,
                SpatialBlend = 1f,
                PrimaryEdge = -1,
                SecondaryEdge = -1,
            };
            if (m_WorldXZ.Length < PolygonShape.MinVertices)
                return query;

            var p = new Vector2(listenerWorld.x, listenerWorld.z);
            query.SignedDistance = PolygonMath.SignedDistance(m_WorldXZ, p);
            bool inside = query.SignedDistance < 0f;

            query.SpatialBlend = m_BlendDistance <= 0f
                ? (inside ? 0f : 1f)
                : Mathf.Clamp01(Mathf.Max(query.SignedDistance, 0f) / m_BlendDistance);

            Span<SourceCandidate> results = inside ? m_Results.AsSpan(0, 1) : m_Results;
            int count = PolygonMath.FindSources(m_WorldXZ, Notches, p, results);
            count = Mathf.Min(count, worldSources.Length);
            for (int i = 0; i < count; i++)
            {
                Vector2 s = m_Results[i].Point;
                worldSources[i] = new Vector3(s.x, listenerWorld.y, s.y);
            }
            query.SourceCount = count;
            if (count > 0)
                query.PrimaryEdge = m_Results[0].EdgeIndex;
            if (count > 1)
                query.SecondaryEdge = m_Results[1].EdgeIndex;
            return query;
        }

        /// <summary>Normalized shape currently in use (star or asset). Allocates; intended for editor tools.</summary>
        public Vector2[] GetNormalizedShape()
        {
            if (m_ShapeSource == ShapeSource.Asset)
                return m_ShapeAsset != null ? m_ShapeAsset.Points.ToArray() : Array.Empty<Vector2>();
            return DefaultShapeGenerator.Generate(m_StarInnerRatio);
        }

        /// <summary>Forces the world-space cache to rebuild on next use.</summary>
        public void MarkDirty() => m_Dirty = true;

        void EnsureCache()
        {
            Matrix4x4 matrix = transform.localToWorldMatrix;
            bool assetChanged = m_ShapeSource == ShapeSource.Asset &&
                                (m_CachedAsset != m_ShapeAsset ||
                                 (m_ShapeAsset != null && m_ShapeAsset.Version != m_CachedAssetVersion));

            if (!m_Dirty && !assetChanged && matrix == m_CachedMatrix)
                return;

            Vector2[] normalized = GetNormalizedShape();
            int n = normalized.Length;
            if (m_WorldXZ.Length != n)
            {
                m_WorldXZ = new Vector2[n];
                m_WorldGizmo = new Vector3[n];
                m_IsNotch = new bool[n];
                m_Notches = new Notch[n / 2 + 1];
            }

            for (int i = 0; i < n; i++)
            {
                Vector3 local = new Vector3(normalized[i].x * m_Size.x, 0f, normalized[i].y * m_Size.y);
                Vector3 world = matrix.MultiplyPoint3x4(local);
                m_WorldGizmo[i] = world;
                m_WorldXZ[i] = new Vector2(world.x, world.z);
            }

            // The shape is fixed during play, so the notches are found once here, not per query.
            PolygonMath.FindNotchVertices(m_WorldXZ, m_IsNotch);
            m_NotchCount = PolygonMath.FindNotches(m_WorldXZ, m_IsNotch, m_Notches);

            m_CachedMatrix = matrix;
            m_CachedAsset = m_ShapeAsset;
            m_CachedAssetVersion = m_ShapeAsset != null ? m_ShapeAsset.Version : -1;
            m_Dirty = false;
        }

        static Vector2 ClampSize(Vector2 size) => new Vector2(Mathf.Max(0.01f, size.x), Mathf.Max(0.01f, size.y));

        void Reset()
        {
            m_ShapeSource = ShapeSource.BuiltIn;
            m_StarInnerRatio = DefaultShapeGenerator.RegularPentagramInnerRatio;
            m_ShapeAsset = null;
            m_Size = new Vector2(DefaultSize, DefaultSize);
            m_BlendDistance = 10f;
            m_TransitionTime = 0.5f;
            m_Dirty = true;
        }

        void OnValidate()
        {
            m_Size = ClampSize(m_Size);
            m_Dirty = true;
        }

        void OnDrawGizmos()
        {
            DrawOutline(0.5f);
            DrawListenerLines();
        }

        void OnDrawGizmosSelected()
        {
            DrawOutline(1f);

            // Notch vertices, and each notch's mouth: the two side walls extended outward. Standing between the two
            // rays (and seeing both walls) gives two sources.
            ReadOnlySpan<Vector3> outline = WorldOutline;
            Gizmos.color = SecondarySourceColor;
            for (int i = 0; i < outline.Length && i < m_IsNotch.Length; i++)
            {
                if (m_IsNotch[i])
                    Gizmos.DrawWireCube(outline[i], Vector3.one * 0.3f);
            }

            int n = outline.Length;
            float rayLength = Mathf.Max(m_Size.x, m_Size.y);
            Color mouth = SecondarySourceColor;
            mouth.a = 0.5f;
            Gizmos.color = mouth;
            foreach (Notch notch in Notches)
            {
                // First wall a→b runs into the notch: extend backwards from a. Last wall a→b runs out: extend from b.
                Vector3 a0 = outline[notch.FirstWall], b0 = outline[(notch.FirstWall + 1) % n];
                Vector3 a1 = outline[notch.LastWall], b1 = outline[(notch.LastWall + 1) % n];
                Gizmos.DrawLine(a0, a0 + (a0 - b0).normalized * rayLength);
                Gizmos.DrawLine(b1, b1 + (b1 - a1).normalized * rayLength);
            }
        }

        void DrawListenerLines()
        {
            Transform listener = ResolveDebugListener();
            if (listener == null)
                return;

            Vector3 lp = listener.position;
            PolygonAmbienceQuery q = Query(lp, m_GizmoSources);
            for (int i = 0; i < q.SourceCount; i++)
            {
                Gizmos.color = i == 0 ? PrimarySourceColor : SecondarySourceColor;
                Gizmos.DrawLine(lp, m_GizmoSources[i]);
                Gizmos.DrawWireSphere(m_GizmoSources[i], 0.25f);
            }
        }

        void DrawOutline(float alpha)
        {
            ReadOnlySpan<Vector3> outline = WorldOutline;
            if (outline.Length < 2)
                return;

            Color c = m_GizmoColor;
            c.a *= alpha;
            Gizmos.color = c;
            for (int i = 0; i < outline.Length; i++)
                Gizmos.DrawLine(outline[i], outline[(i + 1) % outline.Length]);
        }
    }
}
