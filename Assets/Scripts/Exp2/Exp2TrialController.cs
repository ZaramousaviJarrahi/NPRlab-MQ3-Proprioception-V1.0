// Exp 2 prototype, step 3: one full trial, repeated.
//
//   1. TARGET   A ball appears in front of you. Reach with the RIGHT hand,
//               pinch it, and hold still (PinchHoldDetector decides when).
//   2. SAVED    A short tone. The target disappears.
//   3. DOT      The yellow dot appears at a random place. Move it with the LEFT
//               controller (hold trigger) to where you think you pinched. Press X.
//   4. PAUSE    1 s, then the next target.
//
// Saved per trial (tracking space, metres):
//   target, pinch point, dot, and three errors in mm:
//     reach_err_mm      = pinch point vs target  (how well the hand moved)
//     loc_err_mm        = dot vs pinch point     (how well you know where your hand is)
//     perceived_err_mm  = dot vs target          (where you think you landed vs the target)
// Log: Android/data/<app id>/files/Exp2Proto/trials_log_<date>.csv
//
// Hand visible vs hidden is NOT done yet: the hand is always visible in this prototype.
// Prototype only. Nothing here is used by the Exp 1 app.

using System.Collections;
using System.IO;
using System.Text;
using UnityEngine;

public class Exp2TrialController : MonoBehaviour
{
    [Header("Parts (found automatically if left empty)")]
    public PinchHoldDetector pinch;
    public DotLocalizer dot;

    [Header("Target")]
    public Material targetMaterial;              // drag a URP material, e.g. Assets/Materials/Lit
    public float targetDiameter = 0.03f;         // 3 cm
    [Tooltip("Where targets appear, relative to the head at the start (metres).")]
    public Vector2 xRange = new Vector2(-0.20f, 0.20f);
    public Vector2 yRange = new Vector2(-0.30f, -0.10f);
    public Vector2 zRange = new Vector2(0.35f, 0.50f);

    [Header("Clean-up of Meta's sample scene")]
    [Tooltip("Hide the pointer rays, the sample's text panels and the gaze pointer. " +
             "The rays show where the hands point, which must not be visible in the hidden-hand condition.")]
    public bool hideSampleUI = true;

    [Header("Timing")]
    public float pauseBetweenTrials = 1.0f;

    OVRCameraRig _rig;
    Transform _target;
    AudioSource _audio;
    AudioClip _tone;
    string _logPath;
    int _trial;
    Vector3 _headAtStart, _targetPos, _pinchPos;
    float _tTarget, _tPinch;
    bool _gotPinch, _gotDot;
    Vector3 _dotPos;

    IEnumerator Start()
    {
        _rig = FindFirstObjectByType<OVRCameraRig>();
        if (pinch == null) pinch = FindFirstObjectByType<PinchHoldDetector>();
        if (dot == null) dot = FindFirstObjectByType<DotLocalizer>();
        if (_rig == null || pinch == null || dot == null)
        {
            Debug.LogError("Exp2TrialController: needs OVRCameraRig, PinchHoldDetector and DotLocalizer in the scene.");
            yield break;
        }

        if (hideSampleUI) HideSampleUI();

        // The controller runs the show: the dot waits to be called, pinches only count when armed.
        dot.autoRun = false;
        pinch.armed = false;
        pinch.OnHold += p => { _pinchPos = p; _tPinch = Time.time; _gotPinch = true; };
        dot.OnConfirmed += p => { _dotPos = p; _gotDot = true; };

        var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        go.name = "Target";
        Destroy(go.GetComponent<Collider>());
        _target = go.transform;
        _target.SetParent(_rig.trackingSpace, false);
        _target.localScale = Vector3.one * targetDiameter;
        if (targetMaterial != null) go.GetComponent<Renderer>().material = new Material(targetMaterial);
        else Debug.LogWarning("Exp2TrialController: no Target Material assigned; the target may be invisible.");
        go.SetActive(false);

        _audio = gameObject.AddComponent<AudioSource>();
        _tone = MakeTone(880f, 0.12f);

        string dir = Path.Combine(Application.persistentDataPath, "Exp2Proto");
        Directory.CreateDirectory(dir);
        _logPath = Path.Combine(dir, "trials_log_" + System.DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".csv");
        File.WriteAllText(_logPath,
            "trial,t_target_s,t_pinch_s,t_dot_s," +
            "target_x,target_y,target_z,pinch_x,pinch_y,pinch_z,dot_x,dot_y,dot_z," +
            "reach_err_mm,loc_err_mm,perceived_err_mm\n");
        Debug.Log("Exp2TrialController: logging to " + _logPath);

        yield return new WaitForSeconds(1.5f);           // let tracking settle
        _headAtStart = _rig.centerEyeAnchor.localPosition;

        while (true)
        {
            _trial++;

            // 1. TARGET
            _targetPos = RandomTarget();
            _target.localPosition = _targetPos;
            _target.gameObject.SetActive(true);
            _tTarget = Time.time;
            _gotPinch = false;
            pinch.armed = true;
            while (!_gotPinch) yield return null;

            // 2. SAVED: tone, target gone, stop listening to pinches
            pinch.armed = false;
            _target.gameObject.SetActive(false);
            _audio.PlayOneShot(_tone);

            // 3. DOT
            _gotDot = false;
            dot.Begin();
            while (!_gotDot) yield return null;

            Save(Time.time);

            // 4. PAUSE
            yield return new WaitForSeconds(pauseBetweenTrials);
        }
    }

    // Meta's sample scene comes with UI pointer rays on both hands and controllers,
    // text panels and a gaze pointer. None belong in the task: the rays even show
    // where the hand is pointing. Switch them off at start (the scene file is untouched).
    void HideSampleUI()
    {
        int n = 0;
        // OVRHand and OVRControllerHelper switch their ray back ON every frame, so switching the
        // ray off is not enough: first take the ray away from them, then switch it off.
        foreach (var h in FindObjectsByType<OVRHand>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (h.RayHelper != null) { h.RayHelper.gameObject.SetActive(false); h.RayHelper = null; n++; }
        foreach (var c in FindObjectsByType<OVRControllerHelper>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (c.RayHelper != null) { c.RayHelper.gameObject.SetActive(false); c.RayHelper = null; n++; }
        foreach (var r in FindObjectsByType<OVRRayHelper>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        { r.gameObject.SetActive(false); n++; }
        foreach (var e in FindObjectsByType<UnityEngine.EventSystems.EventSystem>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        { e.gameObject.SetActive(false); n++; }   // stops the UI module from driving the rays
        foreach (var c in FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        { c.gameObject.SetActive(false); n++; }
        var gaze = GameObject.Find("Gaze Pointer");
        if (gaze != null) { gaze.SetActive(false); n++; }
        Debug.Log($"Exp2TrialController: hid {n} sample UI objects (rays, event system, panels, gaze pointer).");
    }

    Vector3 RandomTarget()
    {
        // Fixed to the head position at the start and the room's forward direction,
        // so targets do not follow the head around during the session.
        return _headAtStart + new Vector3(Random.Range(xRange.x, xRange.y),
                                          Random.Range(yRange.x, yRange.y),
                                          Random.Range(zRange.x, zRange.y));
    }

    void Save(float tDot)
    {
        float reach = Vector3.Distance(_pinchPos, _targetPos) * 1000f;
        float loc = Vector3.Distance(_dotPos, _pinchPos) * 1000f;
        float perc = Vector3.Distance(_dotPos, _targetPos) * 1000f;
        var sb = new StringBuilder();
        sb.Append(_trial).Append(',').Append(F(_tTarget)).Append(',').Append(F(_tPinch)).Append(',').Append(F(tDot)).Append(',')
          .Append(V(_targetPos)).Append(',').Append(V(_pinchPos)).Append(',').Append(V(_dotPos)).Append(',')
          .Append(M(reach)).Append(',').Append(M(loc)).Append(',').Append(M(perc)).Append('\n');
        File.AppendAllText(_logPath, sb.ToString());
        Debug.Log($"Exp2TrialController: trial {_trial} reach {reach:F0} mm, localisation {loc:F0} mm, perceived {perc:F0} mm");
    }

    static AudioClip MakeTone(float hz, float seconds)
    {
        int rate = 44100, n = Mathf.CeilToInt(rate * seconds);
        var data = new float[n];
        for (int i = 0; i < n; i++)
        {
            float env = Mathf.Min(1f, Mathf.Min(i, n - i) / (0.01f * rate));   // 10 ms fade in/out, no click
            data[i] = 0.4f * env * Mathf.Sin(2f * Mathf.PI * hz * i / rate);
        }
        var clip = AudioClip.Create("tone", n, 1, rate, false);
        clip.SetData(data, 0);
        return clip;
    }

    static string F(float v) => v.ToString("F4", System.Globalization.CultureInfo.InvariantCulture);
    static string V(Vector3 v) => F(v.x) + "," + F(v.y) + "," + F(v.z);
    static string M(float mm) => mm.ToString("F1", System.Globalization.CultureInfo.InvariantCulture);
}
