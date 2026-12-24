using UnityEngine;

// Adds a small brown stem and green leaf to an apple target - the same look as the
// Exp 2 apples (Exp2TrialController.AddStemAndLeaf), for the Exp 1 Target prefab.
//
// DECORATION ONLY:
//   - no colliders, ever: see MakePart for why that matters for grasping
//   - the apple's centre and size are unchanged, so endpoint error is unchanged
//   - children are added at the END, so TargetController's transform.GetChild(0)
//     (the hand-grab interaction) still finds the same child
//
// The stem and leaf hide whenever the apple is not showing its normal material: while it
// fades out after a grasp, and while it is tinted as the closest target (if that option is
// on). Otherwise they would hang in the air while the apple fades.
//
// Does nothing unless the mesh on this object is an apple, so it is safe on any target.
//
// SETUP: open Assets/Prefabs/Target.prefab, Add Component -> Apple Stem And Leaf.
// Added 23 Dec 2026. Zara / NPRLab
public class AppleStemAndLeaf : MonoBehaviour
{
    private MeshRenderer _r;
    private string _normalName;
    private GameObject _stem, _leaf;

    void Start()
    {
        _r = GetComponent<MeshRenderer>();
        var mf = GetComponent<MeshFilter>();
        if (_r == null || mf == null || mf.sharedMesh == null ||
            !mf.sharedMesh.name.ToLowerInvariant().Contains("apple"))
        {
            enabled = false;
            return;
        }

        // Compare by NAME: TargetController swaps in an instance of the same material
        // ("DefaultRed (Instance)"), so the object itself changes but the name prefix does not.
        _normalName = _r.sharedMaterial != null ? _r.sharedMaterial.name.Replace(" (Instance)", "") : "";
        Material baseMat = _r.sharedMaterial;

        // Same sizes and positions as Exp 2. Units are the apple's own: 1 = apple width,
        // apple top at y = 0.4.
        _stem = MakePart(PrimitiveType.Cylinder, "Stem");
        _stem.transform.localPosition = new Vector3(0f, 0.48f, 0f);
        _stem.transform.localRotation = Quaternion.Euler(0f, 0f, -12f);
        _stem.transform.localScale = new Vector3(0.07f, 0.12f, 0.07f);
        Tint(_stem, baseMat, new Color(0.36f, 0.22f, 0.10f));

        _leaf = MakePart(PrimitiveType.Sphere, "Leaf");
        _leaf.transform.localPosition = new Vector3(0.13f, 0.50f, 0f);
        _leaf.transform.localRotation = Quaternion.Euler(0f, 20f, 25f);
        _leaf.transform.localScale = new Vector3(0.30f, 0.04f, 0.14f);
        Tint(_leaf, baseMat, new Color(0.25f, 0.62f, 0.20f));
    }

    void LateUpdate()
    {
        if (_stem == null) return;
        Material m = _r.sharedMaterial;
        bool normal = m != null && m.name.Replace(" (Instance)", "") == _normalName
                      && (!m.HasProperty("_Color") || m.color.a >= 0.99f);
        bool show = normal && _r.enabled;
        if (_stem.activeSelf != show) { _stem.SetActive(show); _leaf.SetActive(show); }
    }

    // The collider is removed with DestroyImmediate BEFORE the part is parented to the apple.
    //
    // The first version used Destroy() after parenting, as Exp 2 does. Destroy() only takes
    // effect at the end of the frame, and in that frame the Meta HandGrabInteractable on this
    // target ran its Start(), which caches Rigidbody.GetComponentsInChildren<Collider>().
    // It cached the stem and leaf colliders, they were then destroyed, and grasping the apples
    // stopped working. Found on the headset 23 Dec 2026. Exp 2 is not affected: its target has
    // no Rigidbody and no hand-grab interaction.
    GameObject MakePart(PrimitiveType shape, string partName)
    {
        var g = GameObject.CreatePrimitive(shape);
        g.name = partName;
        var c = g.GetComponent<Collider>();
        if (c != null) DestroyImmediate(c);
        g.transform.SetParent(transform, false);
        return g;
    }

    static void Tint(GameObject g, Material baseMat, Color c)
    {
        var r = g.GetComponent<Renderer>();
        var m = baseMat != null ? new Material(baseMat) : new Material(r.sharedMaterial);
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        if (m.HasProperty("_Color")) m.SetColor("_Color", c);
        r.material = m;
    }
}
