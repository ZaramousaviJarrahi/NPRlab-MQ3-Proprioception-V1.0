// Exp 2 prototype: steps 2-4. Home, go tone, reach, dot, in ABBA / BAAB blocks.
//
//   START    Home is placed from the eyes at the start (fixed, like the targets). Sit still and look ahead.
//   0. HOME     Hand hidden. Clicks + grey/green marker guide the hand home (Exp2Home).
//               Hand held at home for a random 0.5-1.0 s -> GO.
//   1. GO       Go tone. Clicks stop, marker disappears. Target appears.
//      TARGET   A ball appears at one of 9 fixed places (see 'Fixed target layout'). Reach with the RIGHT hand,
//               pinch it, and hold still (PinchHoldDetector decides when).
//   2. SAVED    A short tone. The target disappears.
//   3. DOT      The yellow dot appears at a random place. Move it with the LEFT
//               controller (hold trigger) to where you think you pinched. Squeeze the grip
//               (or press X, see DotLocalizer.confirmWith) to confirm.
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

    [Header("Blocks (step 4)")]
    [Tooltip("ON: 4 blocks, ABBA for odd participant numbers, BAAB for even (A = visible, B = hidden). " +
             "The Hand Condition above is then set by the block. OFF: endless trials in the Hand Condition above.")]
    public bool useBlocks = true;
    [Tooltip("Odd = ABBA, even = BAAB.")]
    public int participantNumber = 1;
    [Tooltip("Each of the 9 positions this many times per block. 5 -> 45 trials per block, 90 per condition.")]
    public int repeatsPerBlock = 5;
    [Tooltip("Rest between blocks, seconds. Two beeps at the start, one beep at the end.")]
    public float restSeconds = 30f;

    [Header("Session file (step 5)")]
    [Tooltip("If Exp2Proto/session.txt is on the headset, it sets the participant number, block order and Exp 1 ID " +
             "(these override the Inspector). After reading, it is renamed to session_used_P<n>_<date>.txt, " +
             "so the same file can't be used twice by mistake.")]
    public bool readSessionFile = true;
    [Tooltip("Exp 1 participant ID, for people who did both experiments. Empty if none.")]
    public string exp1Id = "";

    // Change this when the code changes. It is saved in every row of the trial file.
    public const string CodeVersion = "exp2-2026-12-17b";
    string _order = "";                  // ABBA or BAAB
    string _configSource = "inspector";  // or session.txt

    [Header("Dot tool check (baseline)")]
    [Tooltip("Before the blocks: the ball stays VISIBLE and the participant puts the dot on it. No reaching. " +
             "Measures the error of the dot tool itself (hand control, tiredness), separate from hand localisation.")]
    public bool runToolCheck = true;
    [Tooltip("Each of the 9 positions this many times. 2 -> 18 trials, about 3-4 minutes.")]
    public int toolCheckRepeats = 2;
    bool _toolCheck;                              // true while running the tool check

    [Header("Hand check (baseline)")]
    [Tooltip("After the tool check: a normal reach with the hand VISIBLE, but the hand STAYS visible " +
             "after the pinch. The ball disappears and the participant puts the dot on their own (seen) " +
             "pinch point. Measures which point of the hand each person takes as 'the pinch' (personal bias), " +
             "separate from proprioception. Logged as condition HandCheck, block 0.")]
    public bool runHandCheck = true;
    [Tooltip("Each of the 9 positions this many times. 1 -> 9 trials, about 1-2 minutes.")]
    public int handCheckRepeats = 1;
    bool _handCheck;                              // true while running the hand check

    [Header("Home and go (step 3)")]
    public Exp2Home home;                         // found or added automatically
    [Tooltip("The hand must stay at home a random time between these (seconds) before the go tone. " +
             "Random, so the go cannot be predicted.")]
    public Vector2 holdBeforeGo = new Vector2(0.5f, 1.0f);
    Exp2HandHider _hider;
    bool _handSeenThisReach;

    [Header("Target")]
    public Material targetMaterial;              // drag a URP material, e.g. Assets/Materials/Lit
    [Tooltip("Optional: target shape. Drag Assets/Models/Apple_Red here for an apple. Same size and centre as the ball.")]
    public Mesh targetMesh;
    [Tooltip("Optional: target colour, e.g. Assets/Materials/DefaultRed. Empty = Target Material. The home marker keeps Target Material.")]
    public Material targetLookMaterial;
    [Tooltip("Adds a small brown stem and green leaf on top of the target (decoration only: no collider, centre unchanged).")]
    public bool appleStemAndLeaf = true;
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
    AudioClip _tone, _goTone, _restTone;
    int _block;                                   // 1..4, 0 when blocks are off
    float _tGo, _tLeftHome;
    Exp2FrameLogger _frames;                      // one row per frame for the whole session

    // Tells the frame logger which part of the trial each frame belongs to.
    void Phase(string p)
    {
        if (_frames == null) return;
        _frames.phase = p; _frames.trial = _trial; _frames.block = _block;
    }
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
        if (home == null) home = FindFirstObjectByType<Exp2Home>();
        if (home == null) home = gameObject.AddComponent<Exp2Home>();
        if (home.markerMaterial == null) home.markerMaterial = targetMaterial;   // same look as the target, colour changes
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
        if (targetMesh != null) go.GetComponent<MeshFilter>().sharedMesh = targetMesh;   // e.g. apple; centred, 1 unit wide like the ball
        Material look = targetLookMaterial != null ? targetLookMaterial : targetMaterial;
        if (look != null) go.GetComponent<Renderer>().material = new Material(look);
        if (targetMesh != null && appleStemAndLeaf) AddStemAndLeaf(go.transform, look);
        else Debug.LogWarning("Exp2TrialController: no Target Material assigned; the target may be invisible.");
        go.SetActive(false);

        _audio = gameObject.AddComponent<AudioSource>();
        _tone = MakeTone(880f, 0.12f);       // pinch saved
        _goTone = MakeTone(600f, 0.20f);     // go: lower and longer, so it is not confused with the others
        _restTone = MakeTone(500f, 0.15f);   // rest start (twice) / rest end (once)

        string dir = Path.Combine(Application.persistentDataPath, "Exp2Proto");
        Directory.CreateDirectory(dir);
        string stamp = System.DateTime.Now.ToString("yyyyMMdd_HHmmss");   // same stamp for both files of a session
        ReadSessionFile(dir, stamp);                                       // participant, order, Exp 1 ID
        _logPath = Path.Combine(dir, "trials_log_P" + participantNumber + "_" + stamp + ".csv");
        _frames = FindFirstObjectByType<Exp2FrameLogger>();
        if (_frames == null) _frames = gameObject.AddComponent<Exp2FrameLogger>();
        _frames.dot = dot; _frames.hider = _hider;
        _frames.Begin(Path.Combine(dir, "frames_P" + participantNumber + "_" + stamp + ".csv"));
        Phase("setup");
        File.WriteAllText(_logPath,
            "trial,loc_id,col,depth,t_target_s,t_pinch_s,t_dot_s," +
            "target_x,target_y,target_z,pinch_x,pinch_y,pinch_z,dot_x,dot_y,dot_z," +
            "reach_err_mm,loc_err_mm,perceived_err_mm,condition,hand_seen_in_reach," +
            "participant,block,t_go_s,t_left_home_s,home_x,home_y,home_z," +
            "order,exp1_id,code_version,config_source,confirm_with\n");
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

        // START: place home. Fixed (default): from the head at the start, like the targets.
        home.ShowMarker(false);
        if (home.useFixedHome) home.SetFixed(_headAtStart, _yawAtStart);
        else Debug.Log("Exp2TrialController: hold the right hand at home, still, and press Y (left controller) or M.");
        while (!home.homeSet)
        {
            if (OVRInput.GetDown(OVRInput.Button.Two, OVRInput.Controller.LTouch) || Input.GetKeyDown(KeyCode.M))
                home.Measure();
            yield return null;
        }
        yield return new WaitForSeconds(1.0f);

        // DOT TOOL CHECK: ball visible, put the dot on it. Block 0 in the log.
        if (runToolCheck)
        {
            _toolCheck = true; _block = 0;
            Phase("toolcheck");
            Debug.Log($"Exp2TrialController: DOT TOOL CHECK, {9 * toolCheckRepeats} trials. Put the dot on the ball.");
            int[] deck = new int[9 * Mathf.Max(1, toolCheckRepeats)];
            for (int k = 0; k < deck.Length; k++) deck[k] = k % 9;
            for (int i = deck.Length - 1; i > 0; i--) { int j = Random.Range(0, i + 1); (deck[i], deck[j]) = (deck[j], deck[i]); }
            foreach (int loc in deck) yield return RunToolCheckTrial(loc);
            _toolCheck = false;
            Debug.Log("Exp2TrialController: tool check done.");
            _audio.PlayOneShot(_restTone);
            yield return new WaitForSeconds(2.0f);
        }

        // HAND CHECK: reach and pinch with the hand visible; the hand STAYS visible while the
        // dot is put on it. Block 0 in the log, condition HandCheck.
        if (runHandCheck)
        {
            _handCheck = true; _block = 0;
            Debug.Log($"Exp2TrialController: HAND CHECK, {9 * handCheckRepeats} trials. Put the dot on your (visible) pinch.");
            int[] deck = new int[9 * Mathf.Max(1, handCheckRepeats)];
            for (int k = 0; k < deck.Length; k++) deck[k] = k % 9;
            for (int i = deck.Length - 1; i > 0; i--) { int j = Random.Range(0, i + 1); (deck[i], deck[j]) = (deck[j], deck[i]); }
            foreach (int loc in deck) yield return RunTrial(loc);
            _handCheck = false;
            Debug.Log("Exp2TrialController: hand check done.");
            _audio.PlayOneShot(_restTone);
            yield return new WaitForSeconds(2.0f);
        }

        string order = _order;   // from session.txt, or odd = ABBA, even = BAAB
        if (useBlocks) Debug.Log($"Exp2TrialController: participant {participantNumber}, block order {order} (A = visible, B = hidden).");

        int nBlocks = useBlocks ? order.Length : 1;
        for (int b = 0; b < nBlocks; b++)
        {
            _block = useBlocks ? b + 1 : 0;
            if (useBlocks) handCondition = order[b] == 'A' ? HandCondition.Visible : HandCondition.Hidden;
            _deck = null;                                  // fresh shuffled deck for each block
            int nTrials = useBlocks ? 9 * repeatsPerBlock : int.MaxValue;
            Debug.Log($"Exp2TrialController: BLOCK {_block} starts, hand {handCondition}, {(useBlocks ? nTrials.ToString() : "endless")} trials.");

            for (int t = 0; t < nTrials; t++)
                yield return RunTrial();

            if (useBlocks && b < nBlocks - 1)
            {
                Debug.Log($"Exp2TrialController: block {_block} done. Rest {restSeconds:F0} s.");
                Phase("rest");
                _audio.PlayOneShot(_restTone); yield return new WaitForSeconds(0.25f); _audio.PlayOneShot(_restTone);
                yield return new WaitForSeconds(restSeconds);
                _audio.PlayOneShot(_restTone);
                yield return new WaitForSeconds(1.0f);
            }
        }
        Phase("done");
        if (_frames != null) _frames.End();
        Debug.Log("Exp2TrialController: SESSION COMPLETE. Log: " + _logPath);
        _audio.PlayOneShot(MakeTone(700f, 0.6f));
    }

    // One tool-check trial: the ball is shown and STAYS visible; the dot is placed on it.
    // The hand is hidden and not used. Error = dot vs ball = error of the dot tool.
    // Decoration for the apple target. Children of the target, so they show and hide with it.
    // Sizes are in target units (1 = target width). The apple body top is at y = 0.4.
    void AddStemAndLeaf(Transform t, Material baseMat)
    {
        var stem = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        stem.name = "Stem";
        Destroy(stem.GetComponent<Collider>());
        stem.transform.SetParent(t, false);
        stem.transform.localPosition = new Vector3(0f, 0.48f, 0f);
        stem.transform.localRotation = Quaternion.Euler(0f, 0f, -12f);
        stem.transform.localScale = new Vector3(0.07f, 0.12f, 0.07f);
        Tint(stem, baseMat, new Color(0.36f, 0.22f, 0.10f));

        var leaf = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        leaf.name = "Leaf";
        Destroy(leaf.GetComponent<Collider>());
        leaf.transform.SetParent(t, false);
        leaf.transform.localPosition = new Vector3(0.13f, 0.50f, 0f);
        leaf.transform.localRotation = Quaternion.Euler(0f, 20f, 25f);
        leaf.transform.localScale = new Vector3(0.30f, 0.04f, 0.14f);
        Tint(leaf, baseMat, new Color(0.25f, 0.62f, 0.20f));
    }

    static void Tint(GameObject g, Material baseMat, Color c)
    {
        var r = g.GetComponent<Renderer>();
        var m = baseMat != null ? new Material(baseMat) : new Material(r.sharedMaterial);
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        if (m.HasProperty("_Color")) m.SetColor("_Color", c);
        r.material = m;
    }

    IEnumerator RunToolCheckTrial(int loc)
    {
        _trial++;
        Phase("toolcheck");
        _hider.Hide();
        _loc = loc;
        _targetPos = FixedPosition(loc);
        _target.localPosition = _targetPos;
        _target.gameObject.SetActive(true);
        _tGo = _tTarget = Time.time;
        _tLeftHome = -1f;
        _handSeenThisReach = false;
        _gotDot = false;
        dot.Begin(_targetPos);   // dot starts at least 10 cm from the ball
        while (!_gotDot) yield return null;
        _target.gameObject.SetActive(false);
        Save(Time.time);
        Phase("pause");
        yield return new WaitForSeconds(pauseBetweenTrials);
    }

    // fixedLoc >= 0: use that position (hand check). Otherwise the next one from the block's deck.
    IEnumerator RunTrial(int fixedLoc = -1)
    {
        _trial++;

        // 0. HOME: hand hidden in both conditions; clicks + marker guide it back.
        Phase("home");
        _hider.Hide();
        home.ShowMarker(true);
        home.BeginGuide();
        float wait = Random.Range(holdBeforeGo.x, holdBeforeGo.y);
        while (home.HeldSeconds < wait) yield return null;   // leaving home sets HeldSeconds back to 0

        // 1. GO: sound off, marker off, go tone, target on.
        home.EndGuide();
        home.ShowMarker(false);
        if (fixedLoc >= 0) { _loc = fixedLoc; _targetPos = FixedPosition(fixedLoc); }
        else _targetPos = useFixedLayout ? NextFixedTarget() : RandomTarget();
        _target.localPosition = _targetPos;
        _target.gameObject.SetActive(true);
        if (_handCheck || handCondition == HandCondition.Visible) _hider.Show(); else _hider.Hide();
        _handSeenThisReach = !_hider.hidden;   // what really happened, for the log
        _audio.PlayOneShot(_goTone);
        Phase("reach");
        _tGo = _tTarget = Time.time;
        _tLeftHome = -1f;
        _gotPinch = false;
        pinch.armed = true;
        while (!_gotPinch)
        {
            if (_tLeftHome < 0f && home.handTracked && !home.atHome) _tLeftHome = Time.time;   // reaction time
            yield return null;
        }

        // 2. SAVED: tone, target gone, stop listening to pinches
        pinch.armed = false;
        if (!_handCheck) _hider.Hide();        // both conditions: no hand from here to the dot confirm
                                               // (hand check: the hand stays visible)
        _target.gameObject.SetActive(false);
        _audio.PlayOneShot(_tone);

        // 3. DOT
        Phase("dot");
        _gotDot = false;
        dot.Begin(_pinchPos);   // new dot never starts on top of the pinch point
        while (!_gotDot) yield return null;

        Save(Time.time);
        _hider.Hide();

        // 4. PAUSE
        Phase("pause");
        yield return new WaitForSeconds(pauseBetweenTrials);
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

    // Takes the next position from a shuffled deck. With blocks: each of the 9 positions
    // 'repeatsPerBlock' times, in random order, a fresh deck every block. Without blocks: all 9,
    // each once before any comes again.
    Vector3 NextFixedTarget()
    {
        if (_deck == null || _deckPos >= _deck.Length)
        {
            int reps = useBlocks ? Mathf.Max(1, repeatsPerBlock) : 1;
            _deck = new int[9 * reps];
            for (int k = 0; k < _deck.Length; k++) _deck[k] = k % 9;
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
        if (_toolCheck) { SaveToolCheck(tDot); return; }
        float reach = Vector3.Distance(_pinchPos, _targetPos) * 1000f;
        float loc = Vector3.Distance(_dotPos, _pinchPos) * 1000f;
        float perc = Vector3.Distance(_dotPos, _targetPos) * 1000f;
        var sb = new StringBuilder();
        string col = _loc >= 0 ? F(columns[_loc % 3]) : "";
        string dep = _loc >= 0 ? F(depths[_loc / 3]) : "";
        sb.Append(_trial).Append(',').Append(_loc).Append(',').Append(col).Append(',').Append(dep).Append(',').Append(F(_tTarget)).Append(',').Append(F(_tPinch)).Append(',').Append(F(tDot)).Append(',')
          .Append(V(_targetPos)).Append(',').Append(V(_pinchPos)).Append(',').Append(V(_dotPos)).Append(',')
          .Append(M(reach)).Append(',').Append(M(loc)).Append(',').Append(M(perc)).Append(',')
          .Append(_handCheck ? "HandCheck" : handCondition.ToString()).Append(',').Append(_handSeenThisReach ? 1 : 0).Append(',')
          .Append(participantNumber).Append(',').Append(_block).Append(',')
          .Append(F(_tGo)).Append(',').Append(_tLeftHome >= 0f ? F(_tLeftHome) : "").Append(',')
          .Append(V(home.homePosition)).Append(',').Append(SessionColumns()).Append('\n');
        File.AppendAllText(_logPath, sb.ToString());
        Debug.Log($"Exp2TrialController: trial {_trial} position {_loc} reach {reach:F0} mm, localisation {loc:F0} mm, perceived {perc:F0} mm");
    }

    // Same columns as a normal trial. No pinch: pinch and reach/localisation errors are empty.
    // perceived_err_mm = dot vs ball = the TOOL ERROR. condition = ToolCheck, block = 0.
    void SaveToolCheck(float tDot)
    {
        float tool = Vector3.Distance(_dotPos, _targetPos) * 1000f;
        var sb = new StringBuilder();
        sb.Append(_trial).Append(',').Append(_loc).Append(',').Append(F(columns[_loc % 3])).Append(',').Append(F(depths[_loc / 3])).Append(',')
          .Append(F(_tTarget)).Append(",,").Append(F(tDot)).Append(',')
          .Append(V(_targetPos)).Append(",,,,").Append(V(_dotPos)).Append(',')
          .Append(",,").Append(M(tool)).Append(',')
          .Append("ToolCheck,0,").Append(participantNumber).Append(",0,")
          .Append(F(_tGo)).Append(",,").Append(V(home.homePosition)).Append(',').Append(SessionColumns()).Append('\n');
        File.AppendAllText(_logPath, sb.ToString());
        Debug.Log($"Exp2TrialController: tool check {_trial} position {_loc}: dot {tool:F0} mm from the ball");
    }

    // Reads Exp2Proto/session.txt, for example:
    //   participant=7
    //   order=BAAB
    //   exp1_id=P12
    // Lines starting with # are ignored. Any line can be left out.
    void ReadSessionFile(string dir, string stamp)
    {
        string path = Path.Combine(dir, "session.txt");
        if (readSessionFile && File.Exists(path))
        {
            foreach (string raw in File.ReadAllLines(path))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                int eq = line.IndexOf('=');
                if (eq < 0) continue;
                string key = line.Substring(0, eq).Trim().ToLowerInvariant();
                string val = line.Substring(eq + 1).Trim();
                if (key == "participant" && int.TryParse(val, out int n)) participantNumber = n;
                else if (key == "order") _order = val.ToUpperInvariant();
                else if (key == "exp1_id") exp1Id = val;
            }
            _configSource = "session.txt";
            try { File.Move(path, Path.Combine(dir, "session_used_P" + participantNumber + "_" + stamp + ".txt")); }
            catch (System.Exception e) { Debug.LogWarning("Exp2TrialController: could not rename session.txt: " + e.Message); }
        }
        else if (readSessionFile)
            Debug.LogWarning("Exp2TrialController: no session.txt on the headset. Using the Inspector values.");

        if (_order != "ABBA" && _order != "BAAB")
        {
            if (_order != "") Debug.LogWarning($"Exp2TrialController: order '{_order}' is not ABBA or BAAB. Using odd/even.");
            _order = participantNumber % 2 == 1 ? "ABBA" : "BAAB";
        }
        exp1Id = exp1Id.Replace(",", " ");   // a comma would break the CSV
        Debug.Log($"Exp2TrialController: participant {participantNumber}, order {_order}, Exp 1 ID '{exp1Id}', " +
                  $"from {_configSource}, code {CodeVersion}.");
    }

    string SessionColumns() => _order + "," + exp1Id + "," + CodeVersion + "," + _configSource + "," + dot.confirmWith;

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
