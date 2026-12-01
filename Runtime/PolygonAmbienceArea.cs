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
            BuiltInStar,
            Asset,
        }

        public const int MaxSupportedSources = 4;
        public const float DefaultSize = 8f;

        [Header("Shape")]
        [SerializeField] ShapeSource m_ShapeSource = ShapeSource.BuiltInStar;

        [Tooltip("Number of star tips.")]
        [SerializeField, Range(StarShapeGenerator.MinPoints, StarShapeGenerator.MaxPoints)]
        int m_StarPoints = 5;

        [Tooltip("Inner / outer radius. 0.382 is a regular pentagram.")]
        [SerializeField, Range(0.05f, 1f)]
        float m_StarInnerRatio = 0.382f;

        [SerializeField] PolygonShape m_ShapeAsset;

        [Tooltip("Meters. Normalized shape X → local X, normalized shape Y → local Z. For the star this is the outer radius per axis.")]
        [SerializeField] Vector2 m_Size = new Vector2(DefaultSize, DefaultSize);

        [Header("Spatialization")]
        [Tooltip("Outside the boundary the sound crossfades from 2D to 3D over this distance (meters).")]
        [SerializeField, Min(0f)] float m_BlendDistance = 2f;

        [Header("Sources (outside)")]
        [SerializeField, Range(1, MaxSupportedSources)] int m_MaxSources = 2;

        [Tooltip("A secondary source is kept only if its distance ≤ nearest distance × this ratio.")]
        [SerializeField, Min(1f)] float m_SecondaryDistanceRatio = 2f;

        [Tooltip("Drop sources whose line from the listener crosses another edge of the polygon.")]
        [SerializeField] bool m_RequireLineOfSight = true;

        [Header("Debug")]
        [SerializeField] Color m_GizmoColor = new Color(0.2f, 0.8f, 1f, 1f);

        [Tooltip("Listener used for gizmos and the visualizer. Empty = the rendering camera (Camera.main), i.e. the player's first-person camera.")]
        [SerializeField] Transform m_DebugListener;

        public static readonly Color PrimarySourceColor = new Color(0.3f, 1f, 0.3f);
        public static readonly Color SecondarySourceColor = new Color(1f, 0.85f, 0.2f);

        // ---- Cache (world space, rebuilt when shape / size / transform change) ----
        [NonSerialized] Vector2[] m_WorldXZ = Array.Empty<Vector2>();
        [NonSerialized] Vector3[] m_WorldGizmo = Array.Empty<Vector3>();
        [NonSerialized] SourceCandidate[] m_Scratch = Array.Empty<SourceCandidate>();
        readonly SourceCandidate[] m_Results = new SourceCandidate[MaxSupportedSources];
        readonly Vector3[] m_GizmoSources = new Vector3[MaxSupportedSources];
        [NonSerialized] bool m_Dirty = true;
        [NonSerialized] Matrix4x4 m_CachedMatrix;
        [NonSerialized] PolygonShape m_CachedAsset;
        [NonSerialized] int m_CachedAssetVersion = -1;

        // ---- Properties ----
        public ShapeSource Source { get => m_ShapeSource; set { m_ShapeSource = value; m_Dirty = true; } }
        public int StarPoints { get => m_StarPoints; set { m_StarPoints = Mathf.Clamp(value, StarShapeGenerator.MinPoints, StarShapeGenerator.MaxPoints); m_Dirty = true; } }
        public float StarInnerRatio { get => m_StarInnerRatio; set { m_StarInnerRatio = Mathf.Clamp(value, 0.05f, 1f); m_Dirty = true; } }
        public PolygonShape ShapeAsset { get => m_ShapeAsset; set { m_ShapeAsset = value; m_Dirty = true; } }
        public Vector2 Size { get => m_Size; set { m_Size = ClampSize(value); m_Dirty = true; } }
        public float BlendDistance { get => m_BlendDistance; set => m_BlendDistance = Mathf.Max(0f, value); }
        public int MaxSources { get => m_MaxSources; set => m_MaxSources = Mathf.Clamp(value, 1, MaxSupportedSources); }
        public float SecondaryDistanceRatio { get => m_SecondaryDistanceRatio; set => m_SecondaryDistanceRatio = Mathf.Max(1f, value); }
        public bool RequireLineOfSight { get => m_RequireLineOfSight; set => m_RequireLineOfSight = value; }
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
        /// first) into <paramref name="worldSources"/>. Inside the polygon exactly one source (the nearest boundary
        /// point) is returned; it keeps the 3D position continuous when the listener crosses the boundary.
        /// </summary>
        public PolygonAmbienceQuery Query(Vector3 listenerWorld, Span<Vector3> worldSources)
        {
            EnsureCache();
            var query = new PolygonAmbienceQuery { SignedDistance = float.PositiveInfinity, SpatialBlend = 1f };
            if (m_WorldXZ.Length < PolygonShape.MinVertices)
                return query;

            var p = new Vector2(listenerWorld.x, listenerWorld.z);
            query.SignedDistance = PolygonMath.SignedDistance(m_WorldXZ, p);
            bool inside = query.SignedDistance < 0f;

            query.SpatialBlend = m_BlendDistance <= 0f
                ? (inside ? 0f : 1f)
                : Mathf.Clamp01(Mathf.Max(query.SignedDistance, 0f) / m_BlendDistance);

            var settings = new SourceSelectionSettings
            {
                MaxSources = inside ? 1 : m_MaxSources,
                SecondaryDistanceRatio = m_SecondaryDistanceRatio,
                RequireLineOfSight = !inside && m_RequireLineOfSight,
                MergeDistance = 0.05f,
            };

            int count = PolygonMath.FindSources(m_WorldXZ, p, settings, m_Scratch, m_Results);
            count = Mathf.Min(count, worldSources.Length);
            for (int i = 0; i < count; i++)
            {
                Vector2 s = m_Results[i].Point;
                worldSources[i] = new Vector3(s.x, listenerWorld.y, s.y);
            }
            query.SourceCount = count;
            return query;
        }

        /// <summary>Normalized shape currently in use (star or asset). Allocates; intended for editor tools.</summary>
        public Vector2[] GetNormalizedShape()
        {
            if (m_ShapeSource == ShapeSource.Asset)
                return m_ShapeAsset != null ? m_ShapeAsset.Points.ToArray() : Array.Empty<Vector2>();
            return StarShapeGenerator.Generate(m_StarPoints, m_StarInnerRatio);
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
                m_Scratch = new SourceCandidate[n];
            }

            for (int i = 0; i < n; i++)
            {
                Vector3 local = new Vector3(normalized[i].x * m_Size.x, 0f, normalized[i].y * m_Size.y);
                Vector3 world = matrix.MultiplyPoint3x4(local);
                m_WorldGizmo[i] = world;
                m_WorldXZ[i] = new Vector2(world.x, world.z);
            }

            m_CachedMatrix = matrix;
            m_CachedAsset = m_ShapeAsset;
            m_CachedAssetVersion = m_ShapeAsset != null ? m_ShapeAsset.Version : -1;
            m_Dirty = false;
        }

        static Vector2 ClampSize(Vector2 size) => new Vector2(Mathf.Max(0.01f, size.x), Mathf.Max(0.01f, size.y));

        void Reset()
        {
            m_ShapeSource = ShapeSource.BuiltInStar;
            m_StarPoints = 5;
            m_StarInnerRatio = StarShapeGenerator.RegularPentagramInnerRatio;
            m_ShapeAsset = null;
            m_Size = new Vector2(DefaultSize, DefaultSize);
            m_BlendDistance = 2f;
            m_MaxSources = 2;
            m_SecondaryDistanceRatio = 2f;
            m_RequireLineOfSight = true;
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

        void OnDrawGizmosSelected() => DrawOutline(1f);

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
