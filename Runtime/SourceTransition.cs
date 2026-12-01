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
    /// <item><b>A source moves to another edge</b> (its position jumps, e.g. to another notch wall or across the
    /// shape's medial axis): it glides around the listener from where it was to the new position over the same time.
    /// Sliding along an edge or around a convex corner is continuous and is followed directly.</item>
    /// </list>
    /// Audio backends send <see cref="SecondaryWeight"/> to the middleware (e.g. a Wwise RTPC driving volume).
    /// </summary>
    public sealed class SourceTransition
    {
        /// <summary>A source moving more than this in one frame is treated as a switch to another edge.</summary>
        public const float JumpDistance = 0.25f;

        struct Slot
        {
            public bool Valid;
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

        /// <summary>True while a source glides to another edge.</summary>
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
        /// <param name="sources">Source buffer (length ≥ 2). Overwritten with the positions to use.</param>
        /// <param name="count">Source count from the query.</param>
        /// <param name="deltaTime">Frame time in seconds.</param>
        /// <param name="transitionTime">Seconds for a full transition; ≤ 0 switches instantly.</param>
        /// <returns>Number of positions to use (0, 1 or 2).</returns>
        public int Apply(Vector3 listener, Span<Vector3> sources, int count, float deltaTime, float transitionTime)
        {
            if (count <= 0 || sources.Length == 0)
                return 0;

            bool snap = !m_Initialized || transitionTime <= 0f;
            float step = transitionTime > 0f ? deltaTime / transitionTime : 1f;
            bool present = count >= 2 && sources.Length >= 2;
            Vector3 rawPrimary = sources[0];
            Vector3 rawSecondary = present ? sources[1] : default;

            if (!snap && m_Secondary.Valid)
            {
                if (present)
                {
                    // Keep the roles stable: on a notch bisector both sources are equidistant and the query's order
                    // can flip from frame to frame.
                    float keep = (rawPrimary - m_Primary.Target).sqrMagnitude + (rawSecondary - m_Secondary.Target).sqrMagnitude;
                    float swap = (rawPrimary - m_Secondary.Target).sqrMagnitude + (rawSecondary - m_Primary.Target).sqrMagnitude;
                    if (swap < keep)
                        (rawPrimary, rawSecondary) = (rawSecondary, rawPrimary);
                }
                else if (m_Weight > 0f &&
                         (rawPrimary - m_Secondary.Target).sqrMagnitude < (rawPrimary - m_Primary.Target).sqrMagnitude)
                {
                    // The one remaining source is where the second one was: swap the slots so the other one fades out.
                    (m_Primary, m_Secondary) = (m_Secondary, m_Primary);
                }
            }

            Retarget(ref m_Primary, rawPrimary, snap);
            if (present)
                Retarget(ref m_Secondary, rawSecondary, snap || m_Weight <= 0f); // appearing: the weight fade covers it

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

        static void Retarget(ref Slot slot, Vector3 position, bool snap)
        {
            if (snap || !slot.Valid)
            {
                slot = new Slot { Valid = true, Target = position, From = position, T = 1f, Display = position };
                return;
            }
            if ((position - slot.Target).sqrMagnitude > JumpDistance * JumpDistance)
            {
                // Switched to another edge: glide from what is heard now.
                slot.From = slot.Display;
                slot.T = 0f;
            }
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
