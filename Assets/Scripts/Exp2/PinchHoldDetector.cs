// Exp 2 prototype, step 2: detect a PINCH-AND-HOLD with the RIGHT hand and save
// where the index fingertip was.
//
// What counts as a hold:
//   1. The right index finger and thumb are pinched (the headset's own pinch flag).
//   2. While pinched, the fingertip stays inside a small ball (holdRadius, 1 cm)
//      for holdSeconds (0.5 s) in a row. Any bigger movement restarts the clock.
//   3. Then the hold is registered: the MEAN fingertip position over that 0.5 s
//      is saved, a small marker appears there for 1 s, and the detector waits
//      until you open your fingers before it can register the next hold.
//
// Positions are read the same way the Exp 1 app reads them (OVRPlugin hand state,
// x, y, -z) and saved in TRACKING SPACE, the same space DotLocalizer saves the dot in,
// so the two can be compared directly in step 3.
// Log: Android/data/<app id>/files/Exp2Proto/hold_log_<date>.csv
// Prototype only. Nothing here is used by the Exp 1 app.

using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

public class PinchHoldDetector : MonoBehaviour
{
    [Header("Hold rule")]
    public float holdSeconds = 0.5f;     // how long the fingertip must stay still
    public float holdRadius = 0.01f;     // "still" = within 1 cm of where the hold started
    public float pinchDistance = 0.025f; // also counts as a pinch if thumb tip and index tip are this close
    [Tooltip("Once pinched, the pinch only ends when the tips are further apart than this. " +
             "Stops the pinch flickering on and off when the gap sits near pinchDistance.")]
    public float releaseDistance = 0.035f;
    [Tooltip("Tracking can drop, or the pinch can read 'open' for a few frames, while you hold a pinch. " +
             "Gaps shorter than this do not cancel the hold; the clock simply keeps running.")]
    public float dropoutTolerance = 0.2f;
    public bool diagnostics = true;      // writes the hand state to the log once a second
    [Tooltip("Off: pinches are ignored. The trial controller switches this on only while a target is shown.")]
    public bool armed = true;

    [Header("Marker shown where the hold was saved")]
    public Material markerMaterial;      // drag a URP material here, e.g. Assets/Materials/DefaultRed
    public float markerDiameter = 0.015f;
    public float markerSeconds = 1.0f;
    public bool markerAtPinchPoint = true; // true: marker between thumb and index; false: at the index tip
    [Tooltip("Off in the real task: the marker shows exactly where the pinch was saved, " +
             "which is the answer the participant must give with the dot.")]
    public bool showMarker = true;

    // Other scripts (step 3) can listen for this: called with the saved pinch point.
    public System.Action<Vector3> OnHold;

    OVRCameraRig _rig;
    Transform _marker;
    float _markerUntil;
    string _logPath;
    int _holdCount;
    float _nextDiag;
    float _lastPinchedFrame = -1f;

    bool _waitForRelease;                // after a hold, ignore until fingers open
    float _pinchStart = -1f;             // when the current pinch began
    float _stillStart = -1f;             // when the fingertip last entered its 1 cm ball
    Vector3 _anchor;                     // centre of that ball
    bool _pinchedLast;                   // pinch state last frame, for the release threshold
    readonly List<Vector3> _samples = new List<Vector3>();   // pinch points during the still period
    readonly List<Vector3> _tipSamples = new List<Vector3>();
    readonly List<Vector3> _thumbSamples = new List<Vector3>();

    void Start()
    {
        _rig = FindFirstObjectByType<OVRCameraRig>();
        if (_rig == null) { Debug.LogError("PinchHoldDetector: no OVRCameraRig in the scene."); enabled = false; return; }

        var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        go.name = "HoldMarker";
        Destroy(go.GetComponent<Collider>());
        _marker = go.transform;
        _marker.SetParent(_rig.trackingSpace, false);
        _marker.localScale = Vector3.one * markerDiameter;
        if (markerMaterial != null) go.GetComponent<Renderer>().material = new Material(markerMaterial);
        else Debug.LogWarning("PinchHoldDetector: no Marker Material assigned; the marker may be invisible.");
        go.SetActive(false);

        string dir = Path.Combine(Application.persistentDataPath, "Exp2Proto");
        Directory.CreateDirectory(dir);
        _logPath = Path.Combine(dir, "hold_log_" + System.DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".csv");
        File.WriteAllText(_logPath,
            "hold,t_pinch_start_s,t_hold_s,tip_x,tip_y,tip_z,thumb_x,thumb_y,thumb_z,pinchpt_x,pinchpt_y,pinchpt_z,spread_mm,head_x,head_y,head_z\n");
        Debug.Log("PinchHoldDetector: logging to " + _logPath);
    }

    void Update()
    {
        if (_marker.gameObject.activeSelf && Time.time > _markerUntil) _marker.gameObject.SetActive(false);

        var s = default(OVRPlugin.HandState);
        bool got = OVRPlugin.GetHandState(OVRPlugin.Step.Render, OVRPlugin.Hand.HandRight, ref s);
        bool hasBones = got && s.BonePositions != null && s.BonePositions.Length > (int)OVRPlugin.BoneId.XRHand_IndexTip;
        bool ok = hasBones && s.HandConfidence == OVRPlugin.TrackingConfidence.High;
        float gap = hasBones ? Vector3.Distance(Bone(s, OVRPlugin.BoneId.XRHand_IndexTip),
                                                Bone(s, OVRPlugin.BoneId.XRHand_ThumbTip)) : -1f;
        bool flag = got && (s.Pinches & OVRPlugin.HandFingerPinch.Index) != 0;
        // Pinch = the headset's own pinch flag OR thumb and index tips within pinchDistance.
        // Once pinched, stay pinched until the tips are clearly apart (releaseDistance).
        float threshold = _pinchedLast ? releaseDistance : pinchDistance;
        bool pinched = ok && (flag || (gap >= 0 && gap < threshold));
        _pinchedLast = pinched;

        if (diagnostics && Time.time >= _nextDiag)
        {
            _nextDiag = Time.time + 1f;
            Debug.Log($"PinchHoldDetector DIAG: got={got} bones={hasBones} conf={s.HandConfidence} " +
                      $"flag={flag} gap_mm={gap * 1000f:F0} pinched={pinched}");
        }

        if (!armed)
        {
            // Not listening. If the fingers are already pinched when we get armed,
            // they must open first, so a held pinch cannot count for the next target.
            _waitForRelease = pinched;
            _pinchStart = -1f; _stillStart = -1f; ClearSamples();
            return;
        }

        if (pinched) _lastPinchedFrame = Time.time;
        else if (_pinchStart >= 0 && Time.time - _lastPinchedFrame < dropoutTolerance)
            return;   // brief dropout or brief 'open' reading during a pinch: wait, do not reset

        if (!pinched)
        {
            // Fingers open (or hand lost for longer than dropoutTolerance): reset, allow the next hold.
            _waitForRelease = false;
            _pinchStart = -1f; _stillStart = -1f; ClearSamples();
            return;
        }
        if (_waitForRelease) return;

        Vector3 tip = Bone(s, OVRPlugin.BoneId.XRHand_IndexTip);
        Vector3 thumb = Bone(s, OVRPlugin.BoneId.XRHand_ThumbTip);
        Vector3 pt = (tip + thumb) * 0.5f;            // pinch point: what we measure, so judge stillness on it
        if (_pinchStart < 0) _pinchStart = Time.time;

        if (_stillStart < 0 || Vector3.Distance(pt, _anchor) > holdRadius)
        {
            // Started moving (or first pinched frame): restart the stillness clock here.
            _anchor = pt; _stillStart = Time.time; ClearSamples();
        }
        _samples.Add(pt); _tipSamples.Add(tip); _thumbSamples.Add(thumb);

        if (Time.time - _stillStart >= holdSeconds)
        {
            Vector3 mean = Mean(_samples);
            float spread = 0f;                                  // largest distance from the mean, mm
            foreach (var p in _samples) spread = Mathf.Max(spread, Vector3.Distance(p, mean));

            Register(Mean(_tipSamples), Mean(_thumbSamples), spread * 1000f);
            _waitForRelease = true;
        }
    }

    void Register(Vector3 tip, Vector3 thumb, float spreadMm)
    {
        _holdCount++;
        // Pinch point = midpoint of the thumb tip and the index tip: where a pinched object sits.
        // tip and thumb are both means over the same 0.5 s, so the pinch point is too.
        Vector3 pinchPt = (tip + thumb) * 0.5f;
        Vector3 h = _rig.centerEyeAnchor.localPosition;
        var sb = new StringBuilder();
        sb.Append(_holdCount).Append(',').Append(F(_pinchStart)).Append(',').Append(F(Time.time)).Append(',')
          .Append(F(tip.x)).Append(',').Append(F(tip.y)).Append(',').Append(F(tip.z)).Append(',')
          .Append(F(thumb.x)).Append(',').Append(F(thumb.y)).Append(',').Append(F(thumb.z)).Append(',')
          .Append(F(pinchPt.x)).Append(',').Append(F(pinchPt.y)).Append(',').Append(F(pinchPt.z)).Append(',')
          .Append(spreadMm.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)).Append(',')
          .Append(F(h.x)).Append(',').Append(F(h.y)).Append(',').Append(F(h.z)).Append('\n');
        File.AppendAllText(_logPath, sb.ToString());

        _marker.localPosition = markerAtPinchPoint ? pinchPt : tip;
        _marker.gameObject.SetActive(showMarker);
        _markerUntil = Time.time + markerSeconds;
        Debug.Log($"PinchHoldDetector: hold {_holdCount} at {tip}, spread {spreadMm:F1} mm");
        OnHold?.Invoke(pinchPt);
    }

    void ClearSamples() { _samples.Clear(); _tipSamples.Clear(); _thumbSamples.Clear(); }

    static Vector3 Mean(List<Vector3> pts)
    {
        Vector3 m = Vector3.zero;
        foreach (var p in pts) m += p;
        return pts.Count > 0 ? m / pts.Count : m;
    }

    // Same conversion as ControlManager in the Exp 1 app: OVRPlugin is right-handed, Unity left-handed.
    // Result is in tracking space (no TransformPoint), matching DotLocalizer's localPosition.
    static Vector3 Bone(OVRPlugin.HandState s, OVRPlugin.BoneId b)
    {
        var p = s.BonePositions[(int)b];
        return new Vector3(p.x, p.y, -p.z);
    }

    static string F(float v) => v.ToString("F4", System.Globalization.CultureInfo.InvariantCulture);
}
