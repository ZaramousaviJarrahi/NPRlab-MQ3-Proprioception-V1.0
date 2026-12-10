// Exp 2 prototype, step 4: one full trial, repeated, at 9 FIXED target positions.
//
//   1. TARGET   A ball appears at one of 9 fixed places (see 'Fixed target layout'). Reach with the RIGHT hand,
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
// Hand condition (step 2): set 'Hand Condition' in the Inspector.
//   Visible: the hand is seen during the reach.  Hidden: never seen.
//   In BOTH: the hand is hidden from the pinch until the dot is confirmed, and during the pause,
//   so the dot task is the same in both conditions. Only vision during the reach differs.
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

    public enum HandCondition { Visible, Hidden }
    [Header("Hand condition")]
    [Tooltip("Visible: hand seen during the reach. Hidden: never seen. " +
             "In both, the hand is hidden from the pinch until the dot is confirmed.")]
    public HandCondition handCondition = HandCondition.Visible;
    Exp2HandHider _hider;
    bool _handSeenThisReach;

    [Header("Target")]
    public Material targetMaterial;              // drag a URP material, e.g. Assets/Materials/Lit
    public float targetDiameter = 0.03f;         // 3 cm
    [Header("Fixed target layout (step 4)")]
    [Tooltip("ON = the 9 fixed positions below. OFF = random positions (old prototype).")]
    public bool useFixedLayout = true;
    [Tooltip("Columns, metres to the RIGHT of the eyes (negative = left). Centred 6 cm right so the right hand " +
             "never reaches far across the body. Hardest target uses about 88% of a 152 cm person's reach.")]
    public float[] columns = { -0.06f, 0.06f, 0.18f };
    [Tooltip("Depths, metres IN FRONT of the eyes: near, middle, far.")]
    public float[] depths = { 0.25f, 0.35f, 0.45f };
    [Tooltip("All 9 targets sit on one flat level this far BELOW the eyes. 0.15 = Exp 1's middle row.")]
    public float belowEyes = 0.15f;

    [Header("Random targets (only used when Fixed layout is OFF)")]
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
    Quaternion _yawAtStart = Quaternion.identity;
    int _loc = -1;                       // 0..8 = which fixed position, -1 = random
    int[] _deck; int _deckPos;           // the 9 positions, shuffled; every position once before any repeats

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

        _hider = FindFirstObjectByType<Exp2HandHider>();
        if (_hider == null) _hider = gameObject.AddComponent<Exp2HandHider>();
        _hider.Hide();                // start hidden; shown at the target only if Visible
        pinch.showMarker = false;     // the red marker would show where the pinch was saved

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
            "trial,loc_id,col,depth,t_target_s,t_pinch_s,t_dot_s," +
            "target_x,target_y,target_z,pinch_x,pinch_y,pinch_z,dot_x,dot_y,dot_z," +
            "reach_err_mm,loc_err_mm,perceived_err_mm,condition,hand_seen_in_reach\n");
        Debug.Log("Exp2TrialController: logging to " + _logPath);

        yield return new WaitForSeconds(1.5f);           // let tracking settle
        _headAtStart = _rig.centerEyeAnchor.localPosition;
        // Like Exp 1: the layout faces the way the head faced at the start (turn only, no tilt),
        // and then stays fixed in the room.
        _yawAtStart = Quaternion.Euler(0f, _rig.centerEyeAnchor.localRotation.eulerAngles.y, 0f);
        if (useFixedLayout)
            for (int i = 0; i < 9; i++)
                Debug.Log($"Exp2TrialController: position {i} = column {columns[i % 3]:F2} m right, " +
                          $"depth {depths[i / 3]:F2} m ahead, {belowEyes:F2} m below eyes");

        while (true)
        {
            _trial++;

            // 1. TARGET
            _targetPos = useFixedLayout ? NextFixedTarget() : RandomTarget();
            _target.localPosition = _targetPos;
            _target.gameObject.SetActive(true);
            if (handCondition == HandCondition.Visible) _hider.Show(); else _hider.Hide();
            _handSeenThisReach = !_hider.hidden;   // what really happened, for the log
            _tTarget = Time.time;
            _gotPinch = false;
            pinch.armed = true;
            while (!_gotPinch) yield return null;

            // 2. SAVED: tone, target gone, stop listening to pinches
            pinch.armed = false;
            _hider.Hide();                         // both conditions: no hand from here to the dot confirm
            _target.gameObject.SetActive(false);
            _audio.PlayOneShot(_tone);

            // 3. DOT
            _gotDot = false;
            dot.Begin(_pinchPos);   // new dot never starts on top of the pinch point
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

    // Position number: 0-2 near row (left to right), 3-5 middle row, 6-8 far row.
    Vector3 FixedPosition(int i)
    {
        var offset = new Vector3(columns[i % 3], -belowEyes, depths[i / 3]);
        return _headAtStart + _yawAtStart * offset;
    }

    // Takes the next position from a shuffled deck of all 9, so each position comes once
    // before any comes again. (The real block order, ABBA with 10 repeats, is step 6.)
    Vector3 NextFixedTarget()
    {
        if (_deck == null || _deckPos >= _deck.Length)
        {
            _deck = new int[] { 0, 1, 2, 3, 4, 5, 6, 7, 8 };
            for (int i = _deck.Length - 1; i > 0; i--) { int j = Random.Range(0, i + 1); (_deck[i], _deck[j]) = (_deck[j], _deck[i]); }
            _deckPos = 0;
        }
        _loc = _deck[_deckPos++];
        return FixedPosition(_loc);
    }

    Vector3 RandomTarget()
    {
        _loc = -1;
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
        string col = _loc >= 0 ? F(columns[_loc % 3]) : "";
        string dep = _loc >= 0 ? F(depths[_loc / 3]) : "";
        sb.Append(_trial).Append(',').Append(_loc).Append(',').Append(col).Append(',').Append(dep).Append(',').Append(F(_tTarget)).Append(',').Append(F(_tPinch)).Append(',').Append(F(tDot)).Append(',')
          .Append(V(_targetPos)).Append(',').Append(V(_pinchPos)).Append(',').Append(V(_dotPos)).Append(',')
          .Append(M(reach)).Append(',').Append(M(loc)).Append(',').Append(M(perc)).Append(',')
          .Append(handCondition).Append(',').Append(_handSeenThisReach ? 1 : 0).Append('\n');
        File.AppendAllText(_logPath, sb.ToString());
        Debug.Log($"Exp2TrialController: trial {_trial} position {_loc} reach {reach:F0} mm, localisation {loc:F0} mm, perceived {perc:F0} mm");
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
