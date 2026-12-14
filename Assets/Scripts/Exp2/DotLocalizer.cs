// Exp 2 prototype, step 1: a dot the participant moves with the LEFT controller.
//
// What it does, in order:
//   1. A small dot appears at a random place in front of the head.
//   2. Hold the LEFT index trigger: the dot follows the controller's movement
//      (it moves by the same amount the controller moves, so it does not jump
//      to the controller).
//   3. Confirm (grip squeeze, or X; see confirmWith): the position is confirmed and saved,
//      and a new dot appears somewhere else.
//   Y (left controller) skips to a new dot without saving.
//
// Positions are saved in tracking-space coordinates (metres), the same
// space the rest of the app logs in, to a CSV in the app's files folder:
//   Android/data/<app id>/files/Exp2Proto/dot_log_<date>.csv
// This is a prototype only. Nothing here is used by the Exp 1 app.

using System.IO;
using System.Text;
using UnityEngine;

public class DotLocalizer : MonoBehaviour
{
    [Header("Run mode")]
    [Tooltip("On: dots appear one after another by themselves (step 1 test). " +
             "Off: a trial controller calls Begin() and listens to OnConfirmed (step 3).")]
    public bool autoRun = true;
    public System.Action<Vector3> OnConfirmed;   // tracking-space position of the confirmed dot

    [Header("How the dot is moved")]
    [Tooltip("Off: hold the trigger and move the controller (drag). " +
             "On: use the left thumbstick: push = move left/right and up/down; " +
             "hold the GRIP and push forward/back = move nearer/further. The left hand can stay still.")]
    public bool useThumbstick = false;
    [Tooltip("Drag mode: the dot moves this many times as far as the controller (2 = half the arm movement).")]
    public float dragGain = 2.0f;
    [Tooltip("Thumbstick mode: speed at full push, metres per second.")]
    public float stickSpeed = 0.15f;

    [Header("Safety")]
    [Tooltip("Confirming only counts after the dot has been moved, so an early press by mistake does nothing.")]
    public bool requireMoveBeforeConfirm = true;

    public enum ConfirmWith { X, Grip }
    [Tooltip("X: press X (left thumb). Grip: squeeze the left grip (middle finger). " +
             "Grip only counts when the trigger is released, so a squeeze while dragging does nothing. " +
             "In thumbstick mode the grip is used for depth, so X is used instead.")]
    public ConfirmWith confirmWith = ConfirmWith.Grip;

    [Header("Dot")]
    [Tooltip("Drag a URP material here (e.g. Assets/Materials/DefaultYellow). " +
             "Without one, the default sphere material may not render in a URP build.")]
    public Material dotMaterial;
    public float dotDiameter = 0.015f;          // 1.5 cm
    public Color idleColour = Color.yellow;
    public Color movingColour = Color.cyan;
    public Color confirmColour = Color.green;

    [Header("Where new dots appear, relative to the head (metres)")]
    // Same area as the 9 balls (columns -6..18 cm, 25..45 cm ahead) plus a margin,
    // so the dot never needs a long pull towards the body.
    public Vector2 xRange = new Vector2(-0.12f, 0.24f);   // left / right
    public Vector2 yRange = new Vector2(-0.25f, -0.05f);  // below eye level
    public Vector2 zRange = new Vector2(0.20f, 0.45f);    // in front
    [Tooltip("A new dot never appears closer than this to the pinch point (metres), " +
             "so it does not start on top of the hand or the answer.")]
    public float minDistanceFromPinch = 0.10f;

    OVRCameraRig _rig;
    Transform _dot;
    Renderer _dotRenderer;
    Vector3 _lastControllerPos;
    bool _dragging;
    bool _moved;                       // has the dot been moved since it appeared?
    int _trial;
    float _tSpawn;
    Vector3 _spawnPos;
    string _logPath;
    float _flashUntil;

    void Start()
    {
        _rig = FindFirstObjectByType<OVRCameraRig>();
        if (_rig == null) { Debug.LogError("DotLocalizer: no OVRCameraRig in the scene."); enabled = false; return; }

        var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        go.name = "LocalisationDot";
        Destroy(go.GetComponent<Collider>());               // the dot must never be grabbed or hit
        _dot = go.transform;
        _dot.SetParent(_rig.trackingSpace, false);           // localPosition = tracking-space position
        _dot.localScale = Vector3.one * dotDiameter;
        _dotRenderer = go.GetComponent<Renderer>();
        if (dotMaterial != null) _dotRenderer.material = new Material(dotMaterial);
        else Debug.LogWarning("DotLocalizer: no Dot Material assigned; the dot may be invisible in a URP build.");

        string dir = Path.Combine(Application.persistentDataPath, "Exp2Proto");
        Directory.CreateDirectory(dir);
        _logPath = Path.Combine(dir, "dot_log_" + System.DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".csv");
        File.WriteAllText(_logPath,
            "trial,t_spawn_s,t_confirm_s,spawn_x,spawn_y,spawn_z,dot_x,dot_y,dot_z,head_x,head_y,head_z\n");
        Debug.Log("DotLocalizer: logging to " + _logPath);

        _dot.gameObject.SetActive(false);
        StartCoroutine(FirstDotWhenTracked());
    }

    // The head position is (0,0,0) for the first frames, before tracking starts.
    // A dot placed then can end up under the floor, so wait until the head is tracked.
    System.Collections.IEnumerator FirstDotWhenTracked()
    {
        float t0 = Time.time;
        while (_rig.centerEyeAnchor.localPosition.sqrMagnitude < 1e-4f && Time.time - t0 < 5f)
            yield return null;
        yield return new WaitForSeconds(0.5f);
        if (autoRun) { _dot.gameObject.SetActive(true); NewDot(); }
    }

    // Called by the trial controller: show a new dot at a random place.
    // Read by Exp2FrameLogger: is the dot on screen, and where (tracking space).
    public bool DotShown => _dot != null && _dot.gameObject.activeSelf;
    public Vector3 DotPosition => _dot != null ? _dot.localPosition : Vector3.zero;

    public void Begin() => Begin(null);

    // Same, but the dot is kept at least minDistanceFromPinch away from 'avoid' (the pinch point).
    public void Begin(Vector3? avoid)
    {
        _avoid = avoid;
        _dot.gameObject.SetActive(true);
        NewDot();
    }
    Vector3? _avoid;

    void Update()
    {
        if (!_dot.gameObject.activeSelf) return;
        const OVRInput.Controller L = OVRInput.Controller.LTouch;
        Vector3 c = OVRInput.GetLocalControllerPosition(L);   // tracking space

        // Hold the left index trigger to drag. Relative movement: the dot moves by
        // the controller's change in position, so where you grab does not matter.
        bool trigger = OVRInput.Get(OVRInput.Button.PrimaryIndexTrigger, L);
        if (trigger && !_dragging) { _dragging = true; _lastControllerPos = c; }
        else if (!trigger) _dragging = false;

        if (useThumbstick)
        {
            _dragging = false;
            Vector2 st = OVRInput.Get(OVRInput.Axis2D.PrimaryThumbstick, L);
            if (st.sqrMagnitude > 0.01f)
            {
                // Directions follow the head's facing (yaw), so "right" is always the participant's right.
                Vector3 fwd = _rig.centerEyeAnchor.localRotation * Vector3.forward; fwd.y = 0;
                if (fwd.sqrMagnitude < 1e-6f) fwd = Vector3.forward;
                Quaternion yaw = Quaternion.LookRotation(fwd.normalized, Vector3.up);
                bool depth = OVRInput.Get(OVRInput.Button.PrimaryHandTrigger, L);   // grip held
                Vector3 move = depth ? new Vector3(st.x, 0, st.y) : new Vector3(st.x, st.y, 0);
                _dot.localPosition += yaw * move * stickSpeed * Time.deltaTime;
                _moved = true;
                _dragging = true;   // shows the "moving" colour
            }
        }
        else if (_dragging)
        {
            Vector3 delta = (c - _lastControllerPos) * dragGain;
            if (delta.sqrMagnitude > 1e-8f) _moved = true;
            _dot.localPosition += delta;
            _lastControllerPos = c;
        }

        // Confirm: X (with LTouch, X = Button.One), or a grip squeeze with the trigger released.
        bool confirmPressed = (confirmWith == ConfirmWith.X || useThumbstick)
            ? OVRInput.GetDown(OVRInput.Button.One, L)
            : OVRInput.GetDown(OVRInput.Button.PrimaryHandTrigger, L) && !trigger;
        if (confirmPressed && (_moved || !requireMoveBeforeConfirm))
        {
            Vector3 confirmed = _dot.localPosition;
            Confirm();
            if (autoRun) NewDot();
            else { _dot.gameObject.SetActive(false); OnConfirmed?.Invoke(confirmed); return; }
        }
        else if (OVRInput.GetDown(OVRInput.Button.Two, L))   // Y  (with LTouch, Y = Button.Two)
        {
            NewDot();
        }

        Color col = Time.time < _flashUntil ? confirmColour : (_dragging ? movingColour : idleColour);
        var m = _dotRenderer.material;
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", col);   // URP shaders
        else m.color = col;
    }

    void NewDot()
    {
        // Place the dot relative to where the head is now, facing direction only (yaw).
        Transform head = _rig.centerEyeAnchor;
        Vector3 headPos = head.localPosition;
        Vector3 fwd = head.localRotation * Vector3.forward; fwd.y = 0;
        if (fwd.sqrMagnitude < 1e-6f) fwd = Vector3.forward;
        Quaternion yaw = Quaternion.LookRotation(fwd.normalized, Vector3.up);

        // Try up to 50 random places; keep the first one far enough from the pinch point.
        Vector3 pos = headPos;
        for (int i = 0; i < 50; i++)
        {
            Vector3 offset = new Vector3(Random.Range(xRange.x, xRange.y),
                                         Random.Range(yRange.x, yRange.y),
                                         Random.Range(zRange.x, zRange.y));
            pos = headPos + yaw * offset;
            if (_avoid == null || Vector3.Distance(pos, _avoid.Value) >= minDistanceFromPinch) break;
        }
        _dot.localPosition = pos;
        _spawnPos = _dot.localPosition;
        _tSpawn = Time.time;
        _dragging = false;
        _moved = false;
        _trial++;
        Debug.Log($"DotLocalizer: dot {_trial} placed at {_dot.localPosition} (head at {headPos})");
    }

    void Confirm()
    {
        Vector3 d = _dot.localPosition, h = _rig.centerEyeAnchor.localPosition;
        var sb = new StringBuilder();
        sb.Append(_trial).Append(',')
          .Append(F(_tSpawn)).Append(',').Append(F(Time.time)).Append(',')
          .Append(F(_spawnPos.x)).Append(',').Append(F(_spawnPos.y)).Append(',').Append(F(_spawnPos.z)).Append(',')
          .Append(F(d.x)).Append(',').Append(F(d.y)).Append(',').Append(F(d.z)).Append(',')
          .Append(F(h.x)).Append(',').Append(F(h.y)).Append(',').Append(F(h.z)).Append('\n');
        File.AppendAllText(_logPath, sb.ToString());
        _flashUntil = Time.time + 0.3f;
        Debug.Log($"DotLocalizer: trial {_trial} confirmed at {d}");
    }

    static string F(float v) => v.ToString("F4", System.Globalization.CultureInfo.InvariantCulture);
}
