using System.Collections;
using TMPro;
using UnityEngine;

// Sync taps at the start and end of every session.
//
// WHY THIS EXISTS:
// Vicon and the Quest have no shared clock. They are aligned after the session by
// cross-correlating the two hand-speed traces, which works well when Vicon records the whole
// session (z 11-21 on the sessions so far). This is the backup for the day it does not: a
// sparse session, a Vicon dropout, a restart. Three sharp taps on the table, with uneven
// spacing (tap-tap ... tap), give a spike pattern that appears in both systems and cannot be
// matched to the wrong place. Doing it at the start AND the end also gives a direct clock-
// drift check: the offset from the start taps should equal the offset from the end taps.
//
// WHY THE FRAME LOGGER HAS TO BE TOLD:
// The Quest frame log only records from each trial's warning tone to its last grasp. Taps
// made before trial 1 or after the last trial would be in Vicon and missing from the Quest
// file. So this component opens a short logging window of its own (FingertipFrameLogger.
// OnSync), marked with trial_number 0 and an event row 'sync_start' or 'sync_end'. Trial 0
// can never be confused with a real trial, and the analysis is driven by the grasp file, so
// it ignores these rows except where they help (the cross-correlation uses all frames).
//
// WHAT THE PARTICIPANT SEES:
// "Tap the table" and the rhythm, in the same place as the rest countdown and the cue panel,
// for syncSeconds. Then it disappears. At the start, trial 1 is armed straight after.
//
// TO TURN IT OFF: untick enableSyncTaps. The session then runs exactly as before.
//
// Added automatically by SessionRunner if it is not on the GameObject; add it to
// ControlManager yourself to edit the settings in the Inspector.
//
// Added 23 Dec 2026. Zara / NPRLab
public class SyncTaps : MonoBehaviour
{
    [Tooltip("Show the tap prompt and log it before trial 1 and after the last trial.")]
    public bool enableSyncTaps = true;

    [Tooltip("How long the prompt shows and the Quest logs, in seconds.")]
    public float syncSeconds = 10f;

    [Tooltip("At the END only: wait this long first, so the last trial's frame window " +
             "(1 s after the last grasp) closes on its own before the sync window opens.")]
    public float waitBeforeEndSync = 1.5f;

    [Header("Display")]
    public Color inkColour = Color.white;
    public float textHeightMetres = 0.12f;

    public bool IsRunning => _running;

    private TextMeshPro _label;
    private bool _running;

    // label is "sync_start" or "sync_end". Yield on this to wait for it to finish.
    public IEnumerator Run(string label)
    {
        if (!enableSyncTaps) yield break;
        _running = true;

        if (label == "sync_end" && waitBeforeEndSync > 0f)
            yield return new WaitForSeconds(waitBeforeEndSync);

        var log = GetComponent<FingertipFrameLogger>();
        if (log != null) log.OnSync(label, syncSeconds);
        else Debug.LogWarning("SyncTaps: no FingertipFrameLogger - the taps will be in Vicon only.");

        // The grid has to be calibrated BEFORE the label is placed, or GridPosition() is still
        // the world origin and the text appears near the floor. ArmAndStartTrial calibrates
        // too, but only after the sync step. Found on the first headset test, 23 Dec 2026.
        var seq = GetComponent<TaskSequencer>();
        if (seq != null && !seq.IsCalibrated) seq.CalibrateGrid();

        Debug.Log($"SYNC {label}: participant taps the table (tap-tap ... tap), {syncSeconds:F0} s.");
        // A countdown, so the participant knows how long they have and the prompt does not
        // seem to vanish without warning.
        float end = Time.time + syncSeconds;
        int shown = -1;
        while (Time.time < end)
        {
            int left = Mathf.CeilToInt(end - Time.time);
            if (left != shown)
            {
                shown = left;
                ShowLabel($"Tap the table\ntap-tap ... tap\n{left}");
            }
            yield return null;
        }
        if (_label != null) _label.gameObject.SetActive(false);

        _running = false;
        Debug.Log($"SYNC {label}: done.");
    }

    // Called by SessionRunner.AbandonCurrentTrial if the start taps are interrupted.
    public void Cancel()
    {
        if (_label != null) _label.gameObject.SetActive(false);
        _running = false;
    }

    // Same anchor as RestBreak and TrialDisplay: above the top-centre of the grid.
    private void ShowLabel(string text)
    {
        if (_label == null)
        {
            var go = new GameObject("SyncTapsPrompt");
            go.transform.SetParent(transform, false);
            _label = go.AddComponent<TextMeshPro>();
            _label.alignment = TextAlignmentOptions.Center;
            _label.enableWordWrapping = false;
            _label.rectTransform.sizeDelta = new Vector2(0.5f, 0.5f);
        }
        _label.gameObject.SetActive(true);
        _label.color = inkColour;
        _label.text = text;
        ScaleToMetres(_label, textHeightMetres);

        var seq = GetComponent<TaskSequencer>();
        var cue = GetComponent<TrialDisplay>();
        if (seq != null)
        {
            Vector3 right = (seq.GridPosition(3) - seq.GridPosition(1)).normalized;
            Vector3 up = (seq.GridPosition(1) - seq.GridPosition(7)).normalized;
            Vector3 forward = Vector3.Cross(right, up).normalized;
            float above = cue != null ? cue.panelAboveGrid : 0.20f;
            float side = cue != null ? cue.panelSideways : 0f;
            _label.transform.position = seq.GridPosition(2) + up * above + right * side;
            _label.transform.rotation = Quaternion.LookRotation(forward, up);
        }
        else if (Camera.main != null)
        {
            Transform cam = Camera.main.transform;
            Vector3 flat = Vector3.ProjectOnPlane(cam.forward, Vector3.up).normalized;
            _label.transform.position = cam.position + flat * 0.6f;
            _label.transform.rotation = Quaternion.LookRotation(flat, Vector3.up);
        }
    }

    private static void ScaleToMetres(TextMeshPro label, float targetHeightMetres)
    {
        label.transform.localScale = Vector3.one;
        label.fontSize = 10f;
        label.ForceMeshUpdate();
        float rendered = label.textBounds.size.y;
        if (rendered <= 0.0001f) return;
        float parentScale = label.transform.parent != null ? label.transform.parent.lossyScale.y : 1f;
        if (parentScale < 0.0001f) parentScale = 1f;
        label.transform.localScale = Vector3.one * Mathf.Max(0.0001f, targetHeightMetres / rendered / parentScale);
    }
}
