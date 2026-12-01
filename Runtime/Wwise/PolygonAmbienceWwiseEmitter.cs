using UnityEngine;

namespace PolygonAmbience.Wwise
{
    /// <summary>
    /// Plays a Wwise event for a <see cref="PolygonAmbienceArea"/> and drives it every frame:
    /// <list type="bullet">
    /// <item>Emitter positions = the Area's sources (nearest boundary points), sent with
    /// <c>SetMultiplePositions(MultiDirections)</c>: one voice, heard from both sides of a notch.</item>
    /// <item>Secondary RTPC (optional) = the second source's blend, 0 (one source) … 100 (both sides), ramped over
    /// the Area's Transition Time while the second position glides into place.</item>
    /// <item>Spatial Mix RTPC = how 3D the sound is: 0 inside the polygon (2D), rising to 100 over the Area's
    /// Blend Distance outside it.</item>
    /// <item>Volume RTPC (optional) = closeness: 100 inside / on the boundary, falling to 0 at
    /// <see cref="VolumeFalloffDistance"/> outside.</item>
    /// </list>
    /// The game object is registered with the sound engine directly (no AkGameObj), because AkGameObj would
    /// overwrite the multi-positions with the transform position every frame.
    /// </summary>
    [AddComponentMenu("Audio/Polygon Ambience/Polygon Ambience Wwise Emitter")]
    [RequireComponent(typeof(PolygonAmbienceArea))]
    [DisallowMultipleComponent]
    public sealed class PolygonAmbienceWwiseEmitter : MonoBehaviour
    {
        [Tooltip("SoundBank holding the event. Loaded when the emitter starts, unloaded when it is destroyed. Leave empty if the bank is loaded elsewhere.")]
        [SerializeField] AK.Wwise.Bank m_Bank = new AK.Wwise.Bank();

        [Tooltip("Looping ambience event.")]
        [SerializeField] AK.Wwise.Event m_Event = new AK.Wwise.Event();

        [SerializeField] bool m_PlayOnStart = true;

        [Header("Game Parameters")]
        [Tooltip("Receives the 3D amount, 0 (inside, 2D) … 100 (fully 3D). Map it to Speaker Panning / 3D Spatialization Mix with an increasing curve.")]
        [SerializeField] AK.Wwise.RTPC m_SpatialMixRtpc = new AK.Wwise.RTPC();

        [Tooltip("Optional. Receives closeness, 100 (inside / on the boundary) … 0 (Volume Falloff Distance outside).")]
        [SerializeField] AK.Wwise.RTPC m_VolumeRtpc = new AK.Wwise.RTPC();

        [Tooltip("Optional. Receives the second source's blend, 0 (one source) … 100 (in a notch, both sides). Ramped over the Area's Transition Time; map it to Volume to compensate the extra direction.")]
        [SerializeField] AK.Wwise.RTPC m_SecondaryRtpc = new AK.Wwise.RTPC();

        [Tooltip("Meters outside the boundary at which the Volume RTPC reaches 0.")]
        [SerializeField, Min(0.01f)] float m_VolumeFalloffDistance = 40f;

        [Header("Listener")]
        [Tooltip("Empty = the first active default AkAudioListener (falls back to Camera.main).")]
        [SerializeField] Transform m_ListenerOverride;

        PolygonAmbienceArea m_Area;
        AkPositionArray m_Positions;
        readonly Vector3[] m_Sources = new Vector3[PolygonAmbienceArea.MaxSupportedSources];
        bool m_Registered;
        bool m_BankLoaded;
        uint m_PlayingId;
        float m_LastSpatialMix = float.NaN;
        float m_LastVolume = float.NaN;
        float m_LastSecondary = float.NaN;
        PolygonAmbienceQuery m_LastQuery;
        int m_LastPositionCount;
        readonly SourceTransition m_Transition = new SourceTransition();

        public AK.Wwise.Event Event => m_Event;
        public float VolumeFalloffDistance { get => m_VolumeFalloffDistance; set => m_VolumeFalloffDistance = Mathf.Max(0.01f, value); }
        public bool IsPlaying => m_PlayingId != 0;

        /// <summary>Transition state of the positions sent to Wwise (second-source weight, gliding).</summary>
        public SourceTransition Transition => m_Transition;
        public PolygonAmbienceQuery LastQuery => m_LastQuery;

        /// <summary>Last value sent to the Spatial Mix RTPC (0–100).</summary>
        public float SpatialMixValue => m_LastSpatialMix;

        /// <summary>Last value sent to the Volume RTPC (0–100).</summary>
        public float VolumeValue => m_LastVolume;

        /// <summary>Last value sent to the Secondary RTPC (0–100).</summary>
        public float SecondaryValue => m_LastSecondary;

        /// <summary>Number of positions sent to Wwise last frame (includes a second source that is fading).</summary>
        public int PositionCount => m_LastPositionCount;

        /// <summary>Positions sent to Wwise last frame (first <see cref="PositionCount"/> are valid).</summary>
        public System.ReadOnlySpan<Vector3> Positions => m_Sources;

        void Awake()
        {
            m_Area = GetComponent<PolygonAmbienceArea>();
            m_Positions = new AkPositionArray(PolygonAmbienceArea.MaxSupportedSources);

            if (GetComponent<AkGameObj>() != null)
                Debug.LogWarning("[PolygonAmbience] Remove AkGameObj from this object: it overrides the polygon source positions.", this);
        }

        void Start()
        {
            if (m_PlayOnStart)
                Play();
        }

        void OnDestroy()
        {
            Stop();
            if (m_Registered && AkUnitySoundEngine.IsInitialized())
                AkUnitySoundEngine.UnregisterGameObj(gameObject);
            m_Registered = false;

            if (m_BankLoaded)
                m_Bank.Unload();
            m_BankLoaded = false;

            m_Positions?.Dispose();
            m_Positions = null;
        }

        /// <summary>Loads the bank if needed and posts the event. Returns false if the sound engine is not ready.</summary>
        public bool Play()
        {
            if (IsPlaying)
                return true;
            if (!EnsureRegistered())
                return false;

            if (!m_BankLoaded && m_Bank.IsValid())
            {
                m_Bank.Load();
                m_BankLoaded = true;
            }

            // Positions and RTPCs must be valid before the first audio frame.
            UpdateEmitter(force: true);

            if (!m_Event.IsValid())
            {
                Debug.LogWarning("[PolygonAmbience] No Wwise event assigned.", this);
                return false;
            }

            m_PlayingId = m_Event.Post(gameObject, (uint)AkCallbackType.AK_EndOfEvent, OnEventCallback);
            if (m_PlayingId == AkUnitySoundEngine.AK_INVALID_PLAYING_ID)
            {
                m_PlayingId = 0;
                Debug.LogWarning($"[PolygonAmbience] Posting '{m_Event.Name}' failed (is its SoundBank loaded and generated?).", this);
                return false;
            }
            return true;
        }

        public void Stop(int fadeOutMs = 0)
        {
            if (!IsPlaying)
                return;
            if (AkUnitySoundEngine.IsInitialized())
                m_Event.Stop(gameObject, fadeOutMs);
            m_PlayingId = 0;
        }

        void OnEventCallback(object cookie, AkCallbackType type, AkCallbackInfo info)
        {
            if (type == AkCallbackType.AK_EndOfEvent)
                m_PlayingId = 0;
        }

        void LateUpdate()
        {
            // AkInitializer may come up after this component's Start (scene load order): retry.
            if (m_PlayOnStart && !IsPlaying && !m_Registered)
            {
                Play();
                return;
            }

            if (m_Registered)
                UpdateEmitter(force: false);
        }

        bool EnsureRegistered()
        {
            if (m_Registered)
                return true;
            if (!AkUnitySoundEngine.IsInitialized())
                return false;

            // Registering explicitly keeps the integration from auto-adding an AkGameObj.
            m_Registered = AkUnitySoundEngine.RegisterGameObj(gameObject, name) == AKRESULT.AK_Success;
            return m_Registered;
        }

        void UpdateEmitter(bool force)
        {
            Transform listener = ResolveListener();
            if (listener == null)
                return;

            Vector3 listenerPos = listener.position;
            m_LastQuery = m_Area.Query(listenerPos, m_Sources);
            int count = m_Transition.Apply(listenerPos, m_Sources, m_LastQuery, m_Area.WorldPolygonXZ, Time.deltaTime,
                m_Area.TransitionTime);
            m_LastPositionCount = count;
            if (count == 0)
                return;

            m_Positions.Reset();
            for (int i = 0; i < count; i++)
            {
                // Orientation is irrelevant for position-only spatialization; face the listener anyway.
                Vector3 toListener = listenerPos - m_Sources[i];
                toListener.y = 0f;
                Vector3 forward = toListener.sqrMagnitude > 1e-6f ? toListener.normalized : Vector3.forward;
                m_Positions.Add(m_Sources[i], forward, Vector3.up);
            }
            AkUnitySoundEngine.SetMultiplePositions(gameObject, m_Positions, (ushort)count,
                AkMultiPositionType.AkMultiPositionType_MultiDirections);

            float spatialMix = m_LastQuery.SpatialBlend * 100f;
            if (m_SpatialMixRtpc.IsValid() && (force || !Mathf.Approximately(spatialMix, m_LastSpatialMix)))
                m_SpatialMixRtpc.SetValue(gameObject, spatialMix);
            m_LastSpatialMix = spatialMix;

            float secondary = m_Transition.SecondaryWeight * 100f;
            if (m_SecondaryRtpc.IsValid() && (force || !Mathf.Approximately(secondary, m_LastSecondary)))
                m_SecondaryRtpc.SetValue(gameObject, secondary);
            m_LastSecondary = secondary;

            float outside = Mathf.Max(0f, m_LastQuery.SignedDistance);
            float volume = (1f - Mathf.Clamp01(outside / m_VolumeFalloffDistance)) * 100f;
            if (m_VolumeRtpc.IsValid() && (force || !Mathf.Approximately(volume, m_LastVolume)))
                m_VolumeRtpc.SetValue(gameObject, volume);
            m_LastVolume = volume;
        }

        Transform ResolveListener()
        {
            if (m_ListenerOverride != null)
                return m_ListenerOverride;

            foreach (AkAudioListener l in AkAudioListener.DefaultListeners.ListenerList)
            {
                if (l != null && l.isActiveAndEnabled)
                    return l.transform;
            }

            Camera main = Camera.main;
            return main != null ? main.transform : null;
        }
    }
}
