// Exp 2, step 3: the home position, the approach sound, and the green marker.
//
// HOME IS FIXED relative to the eyes (default), the same way as the targets: set once at the
// start from the head position and facing direction. So every participant has the same
// distance from home to each target. Turn 'Use Fixed Home' OFF to measure it instead:
// hold the right hand still and press Y on the LEFT controller (or M in the Editor).
//
// BETWEEN TRIALS the hand is hidden in BOTH conditions. Two things guide it back:
//   - a small marker at home: grey = hand not there, GREEN = hand there;
//   - a click sound, like a car parking sensor: slow when far, fast when close,
//     one higher beep on arrival, then silence. Distance only, no direction.
// Both are the same in both conditions, so they are not a difference between conditions.
// Both are OFF from the go tone until the next trial, so they never show where the hand is
// during the reach.
//
// This script only watches and makes sounds. Exp2TrialController decides when.

using System.Collections.Generic;
using UnityEngine;

public class Exp2Home : MonoBehaviour
{
    [Header("Where home is")]
    [Tooltip("ON: home is at the fixed offset below, from the eyes at the start (same for everyone). " +
             "OFF: measured, hold the hand still and press Y.")]
    public bool useFixedHome = true;
    [Tooltip("Metres to the RIGHT of the eyes. 0.06 = the middle target column.")]
    public float homeRight = 0.06f;
    [Tooltip("Metres BELOW the eyes. Targets are 0.15 below the eyes.")]
    public float homeBelowEyes = 0.35f;
    [Tooltip("Metres IN FRONT of the eyes. Nearest targets are 0.25 in front.")]
    public float homeAhead = 0.15f;

    [Header("Home detection (index fingertip, right hand)")]
    [Tooltip("The fingertip counts as 'at home' within this distance (metres).")]
    public float homeRadius = 0.04f;
    [Tooltip("Extra distance before it counts as having LEFT home, so jitter at the edge " +
             "does not flicker between at home and away.")]
    public float exitMargin = 0.01f;

    [Header("Home marker")]
    public Material markerMaterial;          // drag a URP material, e.g. Assets/Materials/Lit
    public float markerDiameter = 0.02f;     // 2 cm
    public Color awayColour = new Color(0.6f, 0.6f, 0.6f);
    public Color atHomeColour = Color.green;

    [Header("Approach sound")]
    [Tooltip("At this distance or further, clicks are slowest (metres).")]
    public float farDistance = 0.50f;
    public float slowestIntervalSeconds = 0.70f;
    public float fastestIntervalSeconds = 0.07f;
    public float volume = 0.6f;

    [Header("Status (read-only while running)")]
    public bool homeSet;
    public Vector3 homePosition;             // tracking space, metres
    public bool handTracked;
    public bool atHome;
    public float distanceToHome = -1f;

    /// How long the hand has been at home without leaving, in seconds. 0 when not at home.
    public float HeldSeconds => atHome && _atHomeSince >= 0f ? Time.time - _atHomeSince : 0f;

    OVRCameraRig _rig;
    Transform _marker;
    Renderer _markerRenderer;
    AudioSource _src;
    AudioClip _click, _arrived;
    bool _guiding, _arrivedBeepPlayed;
    float _nextClickAt, _atHomeSince = -1f;
    readonly Queue<Vector3> _recent = new Queue<Vector3>();   // last few fingertip positions, for Measure()

    void Start()
    {
        _rig = FindFirstObjectByType<OVRCameraRig>();
        if (_rig == null) { Debug.LogError("Exp2Home: no OVRCameraRig in the scene."); enabled = false; return; }

        var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        go.name = "HomeMarker";
        Destroy(go.GetComponent<Collider>());
        _marker = go.transform;
        _marker.SetParent(_rig.trackingSpace, false);
        _marker.localScale = Vector3.one * markerDiameter;
        _markerRenderer = go.GetComponent<Renderer>();
        if (markerMaterial != null) _markerRenderer.material = new Material(markerMaterial);
        else Debug.LogWarning("Exp2Home: no Marker Material assigned; the home marker may be invisible.");
        go.SetActive(false);

        _src = gameObject.AddComponent<AudioSource>();
        _src.spatialBlend = 0f;              // 2D: the sound has no direction
        _src.playOnAwake = false;
        _click = MakeTone(900f, 0.035f);
        _arrived = MakeTone(1400f, 0.18f);
    }

    void Update()
    {
        handTracked = TryIndexTip(out Vector3 tip);
        if (handTracked)
        {
            _recent.Enqueue(tip);
            while (_recent.Count > 15) _recent.Dequeue();
        }

        if (!homeSet) return;

        if (!handTracked)
        {
            // Not tracked is not the same as away. Count it as not at home, and stay quiet.
            atHome = false; _atHomeSince = -1f; distanceToHome = -1f;
        }
        else
        {
            distanceToHome = Vector3.Distance(tip, homePosition);
            bool now = atHome ? distanceToHome <= homeRadius + exitMargin
                              : distanceToHome <= homeRadius;
            if (now && !atHome) _atHomeSince = Time.time;
            if (!now) _atHomeSince = -1f;
            atHome = now;
        }

        if (_marker.gameObject.activeSelf) SetMarkerColour(atHome ? atHomeColour : awayColour);
        if (_guiding) Guide();
    }

    /// Saves home = the mean of the last few fingertip positions. Returns false if the hand is not tracked.
    public bool Measure()
    {
        if (_recent.Count < 10)
        {
            Debug.LogWarning("Exp2Home: cannot set home, the right hand is not tracked. Hold it in view and try again.");
            return false;
        }
        Vector3 m = Vector3.zero;
        foreach (var p in _recent) m += p;
        homePosition = m / _recent.Count;
        homeSet = true;
        _marker.localPosition = homePosition;
        _src.PlayOneShot(_arrived, volume);
        Debug.Log($"Exp2Home: home SET at {homePosition} (tracking space, metres).");
        return true;
    }

    /// Fixed home: same rule as the targets (head position + facing direction at the start).
    public void SetFixed(Vector3 headAtStart, Quaternion yawAtStart)
    {
        homePosition = headAtStart + yawAtStart * new Vector3(homeRight, -homeBelowEyes, homeAhead);
        homeSet = true;
        _marker.localPosition = homePosition;
        Debug.Log($"Exp2Home: home FIXED at {homeRight:F2} m right, {homeBelowEyes:F2} m below eyes, " +
                  $"{homeAhead:F2} m ahead = {homePosition} (tracking space).");
    }

    public void ShowMarker(bool on) { if (_marker != null) _marker.gameObject.SetActive(on && homeSet); }

    /// Start the clicks. The trial controller calls this while it waits for the hand at home.
    public void BeginGuide() { _guiding = true; _arrivedBeepPlayed = false; _nextClickAt = 0f; }

    /// Stop the clicks. Called at the go tone, so the reach is silent.
    public void EndGuide() { _guiding = false; }

    void Guide()
    {
        if (!handTracked) return;                       // no invented distance
        if (atHome)
        {
            if (!_arrivedBeepPlayed) { _src.PlayOneShot(_arrived, volume); _arrivedBeepPlayed = true; }
            return;                                     // silence while waiting for go
        }
        _arrivedBeepPlayed = false;                     // drifted out: clicks again
        float d = Mathf.Clamp(distanceToHome, homeRadius, farDistance);
        float t01 = Mathf.InverseLerp(homeRadius, farDistance, d);
        float interval = Mathf.Lerp(fastestIntervalSeconds, slowestIntervalSeconds, t01);
        if (Time.time >= _nextClickAt) { _src.PlayOneShot(_click, volume); _nextClickAt = Time.time + interval; }
    }

    // Same method as PinchHoldDetector: right index fingertip, tracking space, high confidence only.
    public static bool TryIndexTip(out Vector3 tip)
    {
        tip = Vector3.zero;
        var s = default(OVRPlugin.HandState);
        bool got = OVRPlugin.GetHandState(OVRPlugin.Step.Render, OVRPlugin.Hand.HandRight, ref s);
        if (!got || s.BonePositions == null || s.BonePositions.Length <= (int)OVRPlugin.BoneId.XRHand_IndexTip) return false;
        if (s.HandConfidence != OVRPlugin.TrackingConfidence.High) return false;
        var p = s.BonePositions[(int)OVRPlugin.BoneId.XRHand_IndexTip];
        tip = new Vector3(p.x, p.y, -p.z);              // OVRPlugin right-handed -> Unity left-handed
        return true;
    }

    void SetMarkerColour(Color c)
    {
        var m = _markerRenderer.material;
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c); else m.color = c;
    }

    static AudioClip MakeTone(float hz, float seconds)
    {
        int rate = 44100, n = Mathf.CeilToInt(rate * seconds);
        var data = new float[n];
        int fade = Mathf.Max(1, (int)(0.005f * rate));
        for (int i = 0; i < n; i++)
        {
            float env = Mathf.Min(1f, Mathf.Min(i, n - i) / (float)fade);
            data[i] = 0.5f * env * Mathf.Sin(2f * Mathf.PI * hz * i / rate);
        }
        var clip = AudioClip.Create("homeTone", n, 1, rate, false);
        clip.SetData(data, 0);
        return clip;
    }
}
