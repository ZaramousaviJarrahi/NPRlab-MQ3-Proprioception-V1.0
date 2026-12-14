// Exp 2: one row per rendered frame for the WHOLE session (like Exp 1's _frames.csv).
//
// WHY: the trial file has one row per trial. To line the headset up with Vicon (matching
// hand-speed profiles, as the Exp 1 pipeline does) and to measure reaction time or the
// reach path, we need the hand position continuously. That is this file.
//
// WHERE: Android/data/<app id>/files/Exp2Proto/frames_P<n>_<date>.csv, next to the trial file
// (same date stamp in the name, so the two files of one session belong together).
//
// WHAT (tracking space, metres, same conversion as PinchHoldDetector):
//   right index tip, thumb tip, pinch point (their midpoint), wrist; hand tracked + confidence;
//   head position + yaw; left controller position; the dot (when shown);
//   trial, block, phase (setup / toolcheck / home / reach / dot / pause / rest / done),
//   and whether the virtual hand was visible on that frame.
//
// COST: about 72 rows a second, roughly 40-60 MB for a full session. Rows are kept in memory
// and written to disk only OUTSIDE the reach (home, dot, pause, rest), so no file write
// happens while the participant is reaching.
//
// The trial controller starts it (Begin), tells it the phase, and ends it (End).

using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

public class Exp2FrameLogger : MonoBehaviour
{
    [Tooltip("Turn off only for quick tests where you do not need the frame file.")]
    public bool recordFrames = true;

    [Header("Set by the trial controller")]
    public string phase = "setup";
    public int trial;
    public int block;
    public DotLocalizer dot;
    public Exp2HandHider hider;

    [Header("Status (read-only)")]
    public bool recording;
    public int rowsWritten;

    const string Header =
        "frame,t_s,trial,block,phase,hand_visible,tracked,confidence," +
        "tip_x,tip_y,tip_z,thumb_x,thumb_y,thumb_z,pinch_x,pinch_y,pinch_z,wrist_x,wrist_y,wrist_z," +
        "head_x,head_y,head_z,head_yaw_deg,lctrl_x,lctrl_y,lctrl_z,dot_shown,dot_x,dot_y,dot_z";

    OVRCameraRig _rig;
    StreamWriter _writer;
    readonly List<string> _buffer = new List<string>(4096);
    readonly StringBuilder _sb = new StringBuilder(320);
    string _path;

    public void Begin(string path)
    {
        if (!recordFrames) { Debug.Log("Exp2FrameLogger: recordFrames is OFF, no frame file."); return; }
        _rig = FindFirstObjectByType<OVRCameraRig>();
        _path = path;
        _writer = new StreamWriter(path, false, new UTF8Encoding(false));
        _writer.WriteLine(Header);
        _writer.Flush();
        recording = true;
        Debug.Log("Exp2FrameLogger: logging frames to " + path);
    }

    public void End()
    {
        if (!recording) return;
        Flush();
        _writer.Close();
        _writer = null;
        recording = false;
        Debug.Log($"Exp2FrameLogger: closed, {rowsWritten} rows in {_path}");
    }

    // LateUpdate so the head and hand are read after everything else has moved this frame.
    void LateUpdate()
    {
        if (!recording || _rig == null) return;
        _buffer.Add(Row());
        // Write to disk only outside the reach, so no disk write happens mid-movement.
        if (phase != "reach" && _buffer.Count >= 300) Flush();
    }

    string Row()
    {
        var s = default(OVRPlugin.HandState);
        bool got = OVRPlugin.GetHandState(OVRPlugin.Step.Render, OVRPlugin.Hand.HandRight, ref s);
        bool bones = got && s.BonePositions != null && s.BonePositions.Length > (int)OVRPlugin.BoneId.XRHand_IndexTip;
        Vector3 tip = Vector3.zero, thumb = Vector3.zero, wrist = Vector3.zero;
        if (bones)
        {
            tip = Bone(s, OVRPlugin.BoneId.XRHand_IndexTip);
            thumb = Bone(s, OVRPlugin.BoneId.XRHand_ThumbTip);
            wrist = Bone(s, OVRPlugin.BoneId.XRHand_Wrist);
        }
        Vector3 pinch = (tip + thumb) * 0.5f;
        Transform head = _rig.centerEyeAnchor;
        Vector3 lc = OVRInput.GetLocalControllerPosition(OVRInput.Controller.LTouch);
        bool dotShown = dot != null && dot.DotShown;
        Vector3 d = dotShown ? dot.DotPosition : Vector3.zero;
        bool visible = hider != null && !hider.hidden;

        _sb.Clear();
        _sb.Append(Time.frameCount).Append(',').Append(F(Time.time)).Append(',')
           .Append(trial).Append(',').Append(block).Append(',').Append(phase).Append(',')
           .Append(visible ? 1 : 0).Append(',').Append(bones ? 1 : 0).Append(',')
           .Append(got ? s.HandConfidence.ToString() : "").Append(',');
        if (bones) { V(tip); V(thumb); V(pinch); V(wrist); }
        else _sb.Append(",,,,,,,,,,,,");                                   // 12 empty: hand not tracked
        V(head.localPosition); _sb.Append(F(head.localRotation.eulerAngles.y)).Append(',');
        V(lc);
        _sb.Append(dotShown ? 1 : 0).Append(',');
        if (dotShown) _sb.Append(F(d.x)).Append(',').Append(F(d.y)).Append(',').Append(F(d.z));
        else _sb.Append(",,");
        return _sb.ToString();
    }

    void V(Vector3 v) { _sb.Append(F(v.x)).Append(',').Append(F(v.y)).Append(',').Append(F(v.z)).Append(','); }

    void Flush()
    {
        if (_writer == null || _buffer.Count == 0) return;
        for (int i = 0; i < _buffer.Count; i++) _writer.WriteLine(_buffer[i]);
        rowsWritten += _buffer.Count;
        _buffer.Clear();
        _writer.Flush();
    }

    // Headset taken off / app paused or closed: save what is in memory.
    void OnApplicationPause(bool paused) { if (paused) Flush(); }
    void OnApplicationQuit() { End(); }
    void OnDisable() { End(); }

    // Same conversion as PinchHoldDetector: OVRPlugin is right-handed, Unity left-handed.
    static Vector3 Bone(OVRPlugin.HandState s, OVRPlugin.BoneId b)
    {
        int i = (int)b;
        if (i < 0 || i >= s.BonePositions.Length) return Vector3.zero;
        var p = s.BonePositions[i];
        return new Vector3(p.x, p.y, -p.z);
    }

    static string F(float v) => v.ToString("F4", CultureInfo.InvariantCulture);
}
