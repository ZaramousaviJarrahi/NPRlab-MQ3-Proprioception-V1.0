// Exp 2: hides and shows the virtual hand.
//
// The Exp 2 scene draws the hand with Meta's OVRHandPrefab (not the Interaction SDK
// hands that HandVisibilityToggle handles in Exp 1), so it needs its own small hider.
//
// WHY NOT JUST renderer.enabled = false:
// OVRMeshRenderer switches its hand mesh back on in its own Update() every frame
// the hand is tracked. So we first switch OVRMeshRenderer (and OVRSkeletonRenderer,
// which can draw bones) OFF, then the renderers. Then nothing turns them back on.
//
// Hand TRACKING keeps running (OVRHand, OVRSkeleton are not touched), so the pinch
// is still detected while the hand is hidden. Only what is drawn changes.

using System.Collections.Generic;
using UnityEngine;

public class Exp2HandHider : MonoBehaviour
{
    [Header("Status (read-only while running)")]
    [Tooltip("True only when nothing of the hand is being drawn by us.")]
    public bool hidden;
    public int renderersHidden;

    readonly List<Behaviour> _offBehaviours = new List<Behaviour>();
    readonly List<Renderer> _offRenderers = new List<Renderer>();

    public void Hide()
    {
        if (hidden) return;
        foreach (var hand in FindObjectsByType<OVRHand>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            // 1. Stop the scripts that switch the mesh back on every frame.
            foreach (var b in hand.GetComponentsInChildren<OVRMeshRenderer>(true)) Off(b);
            foreach (var b in hand.GetComponentsInChildren<OVRSkeletonRenderer>(true)) Off(b);
            // 2. Then switch the drawing off.
            foreach (var r in hand.GetComponentsInChildren<Renderer>(true))
                if (r.enabled) { r.enabled = false; _offRenderers.Add(r); }
        }
        renderersHidden = _offRenderers.Count;
        // Hidden = there is a hand, and none of its renderers is on. (At app start the hand
        // is not tracked yet, so its mesh may already be off; that still counts as hidden.)
        int hands = 0, stillOn = 0;
        foreach (var hand in FindObjectsByType<OVRHand>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            hands++;
            foreach (var r in hand.GetComponentsInChildren<Renderer>(true)) if (r.enabled) stillOn++;
        }
        hidden = hands > 0 && stillOn == 0;
        if (!hidden)
            Debug.LogError($"Exp2HandHider: hand NOT hidden ({hands} hands, {stillOn} renderers still on)!");
        else
            Debug.Log($"Exp2HandHider: hand HIDDEN ({renderersHidden} renderers off)");
    }

    public void Show()
    {
        foreach (var r in _offRenderers) if (r != null) r.enabled = true;
        foreach (var b in _offBehaviours) if (b != null) b.enabled = true;
        _offRenderers.Clear();
        _offBehaviours.Clear();
        renderersHidden = 0;
        if (hidden) Debug.Log("Exp2HandHider: hand VISIBLE");
        hidden = false;
    }

    void Off(Behaviour b)
    {
        if (b.enabled) { b.enabled = false; _offBehaviours.Add(b); }
    }
}
