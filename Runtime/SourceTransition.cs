using System;
using UnityEngine;

namespace PolygonAmbience
{
    /// <summary>
    /// Smooths the emitter positions over time, so that a single voice (one game object with multiple positions)
    /// never jumps:
    /// <list type="bullet">
    /// <item><b>Source count changes</b> (entering / leaving a notch): <see cref="SecondaryWeight"/> moves linearly
    /// between 0 and 1 over the transition time, and the second position glides around the listener from the primary
    /// source's direction to its own (or back). At weight 0 both positions coincide and sound like one source.</item>
    /// <item><b>A source moves to another edge</b>: decided by edge index, not by distance. The same edge or an edge
    /// sharing a vertex with the previous one is continuous and is followed directly. Any other edge is a jump (e.g.
    /// from one notch's mouth to another's): the source glides around the listener from where it was heard to the new
    /// position over the transition time.</item>
    /// </list>
    /// Audio backends send <see cref="SecondaryWeight"/> to the middleware (e.g. a Wwise RTPC driving volume).
    /// </summary>
    public sealed class SourceTransition
    {
        struct Slot
        {
            public bool Valid;
            public int Edge;        // edge the target lies on
            public Vector3 Target;  // latest position from the query
            public Vector3 From;    // where the current glide started
            public float T;         // glide progress, 1 = settled on Target
            public Vector3 Display; // position sent this frame
        }

        Slot m_Primary;
        Slot m_Secondary;
        float m_Weight;
        bool m_Initialized;

        /// <summary>0 = one source, 1 = second source fully in place.</summary>
        public float SecondaryWeight => m_Weight;

        /// <summary>True while a source glides to a non-adjacent edge.</summary>
        public bool IsGliding => (m_Primary.Valid && m_Primary.T < 1f) ||
                                 (m_Secondary.Valid && m_Weight > 0f && m_Secondary.T < 1f);

        public void Reset()
        {
            m_Primary = default;
            m_Secondary = default;
            m_Weight = 0f;
            m_Initialized = false;
        }

        /// <summary>
        /// Applies the transitions to the sources returned by <see cref="PolygonAmbienceArea.Query"/>.
        /// The first call snaps to the current state (no transition when the emitter starts).
        /// </summary>
        /// <param name="listener">Listener world position.</param>
        /// <param name="sources">Source buffer from the query (length ≥ 2). Overwritten with the positions to use.</param>
        /// <param name="query">The query result: source count and the edge of each source.</param>
        /// <param name="polygon">The polygon the edge indices refer to (<see cref="PolygonAmbienceArea.WorldPolygonXZ"/>).</param>
        /// <param name="deltaTime">Frame time in seconds.</param>
        /// <param name="transitionTime">Seconds for a full transition; ≤ 0 switches instantly.</param>
        /// <returns>Number of positions to use (0, 1 or 2).</returns>
        public int Apply(Vector3 listener, Span<Vector3> sources, in PolygonAmbienceQuery query,
            ReadOnlySpan<Vector2> polygon, float deltaTime, float transitionTime)
        {
            int count = query.SourceCount;
            if (count <= 0 || sources.Length == 0)
                return 0;

            bool snap = !m_Initialized || transitionTime <= 0f;
            float step = transitionTime > 0f ? deltaTime / transitionTime : 1f;
            bool present = count >= 2 && sources.Length >= 2;
            Vector3 rawPrimary = sources[0];
            int primaryEdge = query.PrimaryEdge;
            Vector3 rawSecondary = present ? sources[1] : default;
            int secondaryEdge = present ? query.SecondaryEdge : -1;

            if (!snap && m_Secondary.Valid)
            {
                if (present)
                {
                    // Keep the roles: match each source to the slot whose edge it is on (or next to). On a notch
                    // bisector both are equidistant and the query's order can flip from frame to frame.
                    int keep = Touch(polygon, primaryEdge, m_Primary.Edge) + Touch(polygon, secondaryEdge, m_Secondary.Edge);
                    int swap = Touch(polygon, primaryEdge, m_Secondary.Edge) + Touch(polygon, secondaryEdge, m_Primary.Edge);
                    if (swap > keep || (swap == keep &&
                        (rawPrimary - m_Secondary.Target).sqrMagnitude + (rawSecondary - m_Primary.Target).sqrMagnitude <
                        (rawPrimary - m_Primary.Target).sqrMagnitude + (rawSecondary - m_Secondary.Target).sqrMagnitude))
                    {
                        (rawPrimary, rawSecondary) = (rawSecondary, rawPrimary);
                        (primaryEdge, secondaryEdge) = (secondaryEdge, primaryEdge);
                    }
                }
                else if (m_Weight > 0f)
                {
                    // One source left. If it is the one that was second, swap the slots so the other one fades out.
                    int onPrimary = Touch(polygon, primaryEdge, m_Primary.Edge);
                    int onSecondary = Touch(polygon, primaryEdge, m_Secondary.Edge);
                    if (onSecondary > onPrimary || (onSecondary == onPrimary &&
                        (rawPrimary - m_Secondary.Target).sqrMagnitude < (rawPrimary - m_Primary.Target).sqrMagnitude))
                    {
                        (m_Primary, m_Secondary) = (m_Secondary, m_Primary);
                    }
                }
            }

            Retarget(ref m_Primary, rawPrimary, primaryEdge, snap, polygon);
            if (present)
                Retarget(ref m_Secondary, rawSecondary, secondaryEdge, snap || m_Weight <= 0f, polygon); // appearing: the weight fade covers it

            float target = present ? 1f : 0f;
            m_Weight = snap ? target : Mathf.MoveTowards(m_Weight, target, step);
            m_Initialized = true;

            Advance(ref m_Primary, listener, snap ? 1f : step);
            if (m_Secondary.Valid)
                Advance(ref m_Secondary, listener, snap ? 1f : step);
            if (!present && m_Weight <= 0f)
                m_Secondary.Valid = false;

            sources[0] = m_Primary.Display;
            if (m_Weight <= 0f || !m_Secondary.Valid || sources.Length < 2)
                return 1;

            sources[1] = Glide(listener, m_Primary.Display, m_Secondary.Display, m_Weight);
            return 2;
        }

        static int Touch(ReadOnlySpan<Vector2> polygon, int a, int b) =>
            PolygonMath.EdgesTouch(polygon, a, b) ? 1 : 0;

        static void Retarget(ref Slot slot, Vector3 position, int edge, bool snap, ReadOnlySpan<Vector2> polygon)
        {
            if (snap || !slot.Valid)
            {
                slot = new Slot { Valid = true, Edge = edge, Target = position, From = position, T = 1f, Display = position };
                return;
            }
            if (!PolygonMath.EdgesTouch(polygon, slot.Edge, edge))
            {
                // Jumped to a non-adjacent edge: glide from what is heard now.
                slot.From = slot.Display;
                slot.T = 0f;
            }
            slot.Edge = edge;
            slot.Target = position;
        }

        static void Advance(ref Slot slot, Vector3 listener, float step)
        {
            slot.T = Mathf.Min(1f, slot.T + step);
            slot.Display = slot.T >= 1f ? slot.Target : Glide(listener, slot.From, slot.Target, slot.T);
        }

        /// <summary>
        /// Point at <paramref name="to"/>'s height whose horizontal direction and distance from the listener are
        /// interpolated from <paramref name="from"/> (t = 0) to <paramref name="to"/> (t = 1).
        /// </summary>
        public static Vector3 Glide(Vector3 listener, Vector3 from, Vector3 to, float t)
        {
            var a = new Vector2(from.x - listener.x, from.z - listener.z);
            var b = new Vector2(to.x - listener.x, to.z - listener.z);
            float angleA = Mathf.Atan2(a.y, a.x) * Mathf.Rad2Deg;
            float angleB = Mathf.Atan2(b.y, b.x) * Mathf.Rad2Deg;
            float angle = (angleA + Mathf.DeltaAngle(angleA, angleB) * t) * Mathf.Deg2Rad;
            float distance = Mathf.Lerp(a.magnitude, b.magnitude, t);
            return new Vector3(listener.x + Mathf.Cos(angle) * distance, to.y,
                listener.z + Mathf.Sin(angle) * distance);
        }
    }
}
