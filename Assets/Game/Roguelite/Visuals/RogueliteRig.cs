using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// P4 skeletal animation player for the baked KayKit clips (no Animator/Mecanim asset needed, so it works on runtime-built
/// characters). Two layers:
///   base   - locomotion blend: several looping clips sampled at one shared normalised phase (so feet stay in sync), weighted;
///   action - one-shot clips (attacks, dodge, hits, death...) cross-faded over the base, full-body or upper-body only.
/// Every transition is a cross-fade (quaternion nlerp per joint), so nothing pops. Visual only: never moves the gameplay root.
/// </summary>
public class RogueliteRig : MonoBehaviour
{
    public SkinnedMeshRenderer body;
    public Material bodyMaterial;
    public Material[] bodyMaterials;     // P5 multi-material characters
    public float Scale { get; private set; }

    private Transform[] joints;           // per library joint (null if this model lacks it)
    private Vector3[] restPos; private Quaternion[] restRot;
    private float[] upperMask;            // 1 for spine and above, 0 for hips/legs
    private Vector3[] basePos, actPos, tmpPos; private Quaternion[] baseRot, actRot, tmpRot;
    private readonly Dictionary<string, Transform> byName = new Dictionary<string, Transform>();

    // ----- base layer
    private struct LocoClip { public RogueliteAssetLib.Clip clip; public float weight; public bool reverse; }
    private readonly List<LocoClip> loco = new List<LocoClip>(6);
    private float phase;                  // 0..1 shared locomotion phase
    private float locoCycle = 1f;         // seconds per cycle for the current blend

    // ----- action layer
    private class Action
    {
        public RogueliteAssetLib.Clip clip; public float time, speed = 1f, weight, target = 1f, fadeIn = .1f, fadeOut = .15f, endTime;
        public bool upper, hold, fadingOut; public float maskBlend = 1f;
    }
    private Action current, previous;

    // ----- procedural extras
    public float lean;                     // degrees, applied to the spine (turning/acceleration)
    public float flinch;                   // 0..1, quick backwards jolt of the chest on a hit
    public Vector3 hipOffset;              // metres in model space (stagger shove, landing dip)
    public float twist;                    // degrees: hips toward the movement direction, torso counter-rotated (strafing)

    /// <summary>Clip set this rig plays (KayKit library by default; P5 characters use the Universal Animation Library).</summary>
    public Dictionary<string, RogueliteAssetLib.Clip> clips;
    public float Duration(string name) { RogueliteAssetLib.Clip c; return clips != null && clips.TryGetValue(name, out c) ? c.duration : 1f; }
    public bool HasClip(string name) { return clips != null && clips.ContainsKey(name); }

    public void Bind(Transform[] nodes, string[] libJoints, float scale, Dictionary<string, RogueliteAssetLib.Clip> clipSet = null)
    {
        Scale = scale;
        clips = clipSet ?? RogueliteAssetLib.Clips;
        foreach (var t in nodes) if (!byName.ContainsKey(t.name)) byName[t.name] = t;
        int J = libJoints.Length;
        joints = new Transform[J]; restPos = new Vector3[J]; restRot = new Quaternion[J]; upperMask = new float[J];
        basePos = new Vector3[J]; baseRot = new Quaternion[J]; actPos = new Vector3[J]; actRot = new Quaternion[J]; tmpPos = new Vector3[J]; tmpRot = new Quaternion[J];
        for (int j = 0; j < J; j++)
        {
            Transform t; byName.TryGetValue(libJoints[j], out t);
            joints[j] = t;
            if (t != null) { restPos[j] = t.localPosition; restRot[j] = t.localRotation; }
            else restRot[j] = Quaternion.identity;
            upperMask[j] = IsUpper(libJoints[j]) ? 1f : 0f;
        }
    }

    private static bool IsUpper(string n)
    {
        if (n.StartsWith("hand_") || n.StartsWith("weapon")) return true;
        if (n == "spine_01" || n == "spine_02" || n == "spine_03" || n == "neck_01" || n == "Head" || n.StartsWith("clavicle") || n.StartsWith("upperarm")
            || n.StartsWith("lowerarm") || n.StartsWith("index") || n.StartsWith("middle") || n.StartsWith("ring") || n.StartsWith("pinky") || n.StartsWith("thumb")) return true;
        return n == "spine" || n == "chest" || n == "head" || n.StartsWith("upperarm") || n.StartsWith("lowerarm") || n.StartsWith("wrist")
            || n.StartsWith("hand") || n.StartsWith("elbow") || n.StartsWith("handslot");
    }

    public Transform Bone(string name) { Transform t; byName.TryGetValue(name, out t); return t; }

    // ================================================================= base layer API
    /// <summary>Sets the locomotion blend for this frame. cycleSeconds: how long one stride cycle should take.</summary>
    public void SetLocomotion(string a, float wa, string b = null, float wb = 0f, string c = null, float wc = 0f, float cycleSeconds = 1f)
    {
        loco.Clear();
        AddLocomotion(a, wa); AddLocomotion(b, wb); AddLocomotion(c, wc);
        locoCycle = Mathf.Max(0.2f, cycleSeconds);
    }

    public void ClearLocomotion() { loco.Clear(); }
    public float LocomotionCycle { get { return locoCycle; } set { locoCycle = Mathf.Max(0.2f, value); } }
    public static float ClipDuration(string name) { RogueliteAssetLib.Clip c; return RogueliteAssetLib.Clips.TryGetValue(name, out c) ? c.duration : 1f; }

    public void AddLocomotion(string name, float w, bool reverse = false)
    {
        if (name == null || w <= 0.001f) return;
        RogueliteAssetLib.Clip clip;
        if (!clips.TryGetValue(name, out clip)) return;
        for (int i = 0; i < loco.Count; i++) if (loco[i].clip == clip && loco[i].reverse == reverse) { var l = loco[i]; l.weight += w; loco[i] = l; return; }
        loco.Add(new LocoClip { clip = clip, weight = w, reverse = reverse });
    }

    // ================================================================= action layer API
    /// <summary>
    /// Plays a one-shot (or held) clip over the base layer. start: seconds into the clip; speed: playback rate;
    /// upper: only spine/arms/head (legs keep the locomotion); hold: freeze on the last frame until Stop().
    /// </summary>
    public void Play(string name, float fadeIn = 0.1f, float speed = 1f, float start = 0f, bool upper = false, bool hold = false, float weight = 1f, float fadeOut = 0.15f)
    {
        RogueliteAssetLib.Clip clip;
        if (!clips.TryGetValue(name, out clip)) return;
        if (current != null) { previous = current; previous.fadingOut = true; }
        current = new Action { clip = clip, time = Mathf.Clamp(start, 0f, clip.duration), speed = speed, fadeIn = Mathf.Max(0.01f, fadeIn), fadeOut = fadeOut, upper = upper, hold = hold, target = weight };
        current.weight = 0f;
        current.maskBlend = upper ? 1f : 0f;
        current.endTime = clip.duration;
    }

    public void SetActionSpeed(float speed) { if (current != null) current.speed = speed; }
    public void SetActionUpper(bool upper) { if (current != null) current.upper = upper; }
    public void Stop(float fadeOut = 0.2f) { if (current != null) { current.fadingOut = true; current.fadeOut = fadeOut; } }
    public bool Playing(string name) { return current != null && !current.fadingOut && current.clip.name == name; }
    public bool ActionActive { get { return current != null && !current.fadingOut; } }
    public string ActionName { get { return current != null && !current.fadingOut ? current.clip.name : null; } }
    public float ActionTime { get { return current != null ? current.time : 0f; } }

    // ================================================================= evaluation
    /// <summary>When false the driver calls Evaluate() itself after setting this frame's parameters.</summary>
    public bool autoEvaluate = true;
    private void LateUpdate() { if (autoEvaluate) Evaluate(); }

    public void Evaluate()
    {
        if (joints == null) return;
        float dt = Time.deltaTime;
        int J = joints.Length;

        // ---- base: shared phase blend
        phase += dt / locoCycle;
        phase -= Mathf.Floor(phase);
        if (loco.Count == 0) { for (int j = 0; j < J; j++) { basePos[j] = restPos[j]; baseRot[j] = restRot[j]; } }
        else
        {
            float total = 0f;
            for (int i = 0; i < loco.Count; i++) total += loco[i].weight;
            bool first = true; float acc = 0f;
            for (int i = 0; i < loco.Count; i++)
            {
                float w = loco[i].weight / Mathf.Max(total, 1e-5f);
                Sample(loco[i].clip, (loco[i].reverse ? 1f - phase : phase) * loco[i].clip.duration, true, tmpPos, tmpRot);
                if (first) { for (int j = 0; j < J; j++) { basePos[j] = tmpPos[j]; baseRot[j] = tmpRot[j]; } acc = w; first = false; }
                else
                {
                    acc += w; float k = w / acc;
                    for (int j = 0; j < J; j++) { basePos[j] = Vector3.Lerp(basePos[j], tmpPos[j], k); baseRot[j] = Nlerp(baseRot[j], tmpRot[j], k); }
                }
            }
        }

        // ---- actions (previous fades out under the current one)
        Advance(previous, dt); Advance(current, dt);
        if (previous != null && previous.weight <= 0.001f) previous = null;
        if (current != null && current.fadingOut && current.weight <= 0.001f) current = null;
        ApplyAction(previous, J);
        ApplyAction(current, J);

        // ---- write + procedural extras
        for (int j = 0; j < J; j++)
        {
            Transform t = joints[j];
            if (t == null) continue;
            t.localPosition = basePos[j];
            t.localRotation = baseRot[j];
        }
        Transform spine = Bone("spine") ?? Bone("spine_02"), chest = Bone("chest") ?? Bone("spine_03"), hips = Bone("hips") ?? Bone("pelvis");
        // Strafe twist: legs follow the movement direction, the torso keeps facing the aim (UAL and KayKit names).
        if (Mathf.Abs(twist) > 0.01f && hips != null)
        {
            hips.rotation = Quaternion.AngleAxis(twist, transform.up) * hips.rotation;
            Transform s1 = Bone("spine_01") ?? spine, s3 = chest;
            if (s1 != null) s1.rotation = Quaternion.AngleAxis(-twist * 0.5f, transform.up) * s1.rotation;
            if (s3 != null) s3.rotation = Quaternion.AngleAxis(-twist * 0.5f, transform.up) * s3.rotation;
        }
        // World-axis offsets (bone local axes come from the source rig, so rotate about the character's own axes instead).
        if (spine != null && Mathf.Abs(lean) > 0.01f) spine.rotation = Quaternion.AngleAxis(-lean, transform.forward) * spine.rotation;
        if (chest != null && flinch > 0.001f) chest.rotation = Quaternion.AngleAxis(-22f * flinch, transform.right) * chest.rotation;
        if (hips != null && hipOffset.sqrMagnitude > 1e-6f) hips.position += transform.TransformVector(hipOffset / Mathf.Max(Scale, 0.01f));
    }

    private void Advance(Action a, float dt)
    {
        if (a == null) return;
        a.time += dt * a.speed;
        if (a.clip.loop) { if (a.time > a.clip.duration) a.time -= a.clip.duration * Mathf.Floor(a.time / a.clip.duration); }
        else if (a.time >= a.clip.duration) { a.time = a.clip.duration; if (!a.hold) a.fadingOut = true; }
        if (a.fadingOut) a.weight = Mathf.MoveTowards(a.weight, 0f, dt / Mathf.Max(0.01f, a.fadeOut));
        else a.weight = Mathf.MoveTowards(a.weight, a.target, dt / a.fadeIn);
        a.maskBlend = Mathf.MoveTowards(a.maskBlend, a.upper ? 1f : 0f, dt * 6f);
    }

    private void ApplyAction(Action a, int J)
    {
        if (a == null || a.weight <= 0.001f) return;
        Sample(a.clip, a.time, a.clip.loop, actPos, actRot);
        for (int j = 0; j < J; j++)
        {
            // full body weight 1 on every joint; upper-only weight follows the mask (legs keep locomotion)
            float m = Mathf.Lerp(1f, upperMask[j], a.maskBlend);
            float w = a.weight * m;
            if (w <= 0.0001f) continue;
            basePos[j] = Vector3.Lerp(basePos[j], actPos[j], w);
            baseRot[j] = Nlerp(baseRot[j], actRot[j], w);
        }
    }

    private void Sample(RogueliteAssetLib.Clip c, float time, bool loop, Vector3[] outPos, Quaternion[] outRot)
    {
        int J = joints.Length;
        float f = Mathf.Clamp(time, 0f, c.duration) * 30f;
        int f0 = Mathf.Clamp(Mathf.FloorToInt(f), 0, c.frames - 1);
        int f1 = Mathf.Min(f0 + 1, c.frames - 1);
        if (loop && f0 == c.frames - 1) f1 = 0;
        float k = Mathf.Clamp01(f - f0);
        int o0 = f0 * J, o1 = f1 * J;
        for (int j = 0; j < J; j++)
        {
            outPos[j] = Vector3.LerpUnclamped(c.pos[o0 + j], c.pos[o1 + j], k);
            outRot[j] = Nlerp(c.rot[o0 + j], c.rot[o1 + j], k);
        }
    }

    private static Quaternion Nlerp(Quaternion a, Quaternion b, float t)
    {
        float dot = a.x * b.x + a.y * b.y + a.z * b.z + a.w * b.w;
        float s = dot < 0f ? -1f : 1f;
        float x = a.x + (b.x * s - a.x) * t, y = a.y + (b.y * s - a.y) * t, z = a.z + (b.z * s - a.z) * t, w = a.w + (b.w * s - a.w) * t;
        float len = Mathf.Sqrt(x * x + y * y + z * z + w * w);
        if (len < 1e-6f) return a;
        return new Quaternion(x / len, y / len, z / len, w / len);
    }
}
