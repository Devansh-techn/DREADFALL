using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Original procedural audio (no external assets): every sound effect, music loop and ambience bed is synthesised at
/// runtime from oscillators, envelopes and filtered noise, then cached as an AudioClip.
/// Music and ambience cross-fade between contexts (menu, hub, each realm, boss). Volumes come from RogueliteSettings.
/// </summary>
public class RogueliteAudio : MonoBehaviour
{
    private const int Rate = 22050;
    private static RogueliteAudio instance;
    private static readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>();
    private readonly List<AudioSource> pool = new List<AudioSource>();
    private AudioSource musicA, musicB, ambience;
    private bool musicOnA = true;
    private string musicKey = "", ambienceKey = "";
    private float fade = 1f;
    public static string CurrentMusic { get { return instance != null ? instance.musicKey : ""; } }
    public static int SfxPlayed { get; private set; }

    public static RogueliteAudio Ensure()
    {
        if (instance != null) return instance;
        var go = new GameObject("__RogueliteAudio");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<RogueliteAudio>();
        return instance;
    }

    private void Awake()
    {
        if (instance != null && instance != this) { Destroy(gameObject); return; }
        instance = this;
        musicA = MakeSource("MusicA", true);
        musicB = MakeSource("MusicB", true);
        ambience = MakeSource("Ambience", true);
        ApplyVolumes();
    }

    private AudioSource MakeSource(string n, bool loop)
    {
        var go = new GameObject(n);
        go.transform.SetParent(transform, false);
        var s = go.AddComponent<AudioSource>();
        s.loop = loop; s.playOnAwake = false; s.spatialBlend = 0f; s.volume = 0f;
        return s;
    }

    private void Update()
    {
        // Equal-power cross-fade between the two music sources.
        if (fade < 1f)
        {
            fade = Mathf.Min(1f, fade + Time.unscaledDeltaTime / 1.6f);
            AudioSource incoming = musicOnA ? musicA : musicB, outgoing = musicOnA ? musicB : musicA;
            float mv = RogueliteSettings.MusicVolume * .55f;
            incoming.volume = mv * Mathf.Sin(fade * Mathf.PI * .5f);
            outgoing.volume = mv * Mathf.Cos(fade * Mathf.PI * .5f);
            if (fade >= 1f) outgoing.Stop();
        }
    }

    public static void ApplyVolumes()
    {
        if (instance == null) return;
        float mv = RogueliteSettings.MusicVolume * .55f;
        (instance.musicOnA ? instance.musicA : instance.musicB).volume = mv;
        instance.ambience.volume = RogueliteSettings.AmbienceVolume * .5f;
    }

    // ------------------------------------------------------------------ public API
    public static void Play(string id, Vector3 position, float volume = 1f)
    {
        if (!Application.isPlaying) return;
        RogueliteAudio a = Ensure();
        AudioClip clip = GetClip(id);
        if (clip == null) return;
        AudioSource s = a.FreeSource();
        s.transform.position = position;
        s.clip = clip;
        s.volume = Mathf.Clamp01(volume * RogueliteSettings.SfxVolume);
        s.pitch = 1f + UnityEngine.Random.Range(-.06f, .06f);
        s.Play();
        SfxPlayed++;
    }

    public static void PlayUI(string id) { Play(id, Camera.main != null ? Camera.main.transform.position : Vector3.zero, .7f); }

    /// <summary>Context: "menu", "hub", "boss" or a realm id. Music and ambience cross-fade to it.</summary>
    public static void SetContext(string context)
    {
        if (!Application.isPlaying) return;
        RogueliteAudio a = Ensure();
        string music = "music_" + (context == "menu" || context == "hub" || context == "boss" ? context : "realm_" + context);
        if (music != a.musicKey)
        {
            a.musicKey = music;
            a.musicOnA = !a.musicOnA;
            AudioSource incoming = a.musicOnA ? a.musicA : a.musicB;
            incoming.clip = GetClip(music);
            incoming.volume = 0f;
            incoming.Play();
            a.fade = 0f;
        }
        string amb = context == "boss" ? a.ambienceKey : "amb_" + (context == "menu" ? "hub" : context);
        if (amb != a.ambienceKey)
        {
            a.ambienceKey = amb;
            a.ambience.clip = GetClip(amb);
            a.ambience.volume = RogueliteSettings.AmbienceVolume * .5f;
            if (a.ambience.clip != null) a.ambience.Play(); else a.ambience.Stop();
        }
    }

    private AudioSource FreeSource()
    {
        for (int i = 0; i < pool.Count; i++) if (!pool[i].isPlaying) return pool[i];
        if (pool.Count >= 24) return pool[SfxPlayed % pool.Count];
        var go = new GameObject("Sfx" + pool.Count);
        go.transform.SetParent(transform, false);
        var s = go.AddComponent<AudioSource>();
        s.playOnAwake = false; s.spatialBlend = .55f; s.minDistance = 4f; s.maxDistance = 40f; s.rolloffMode = AudioRolloffMode.Linear;
        pool.Add(s);
        return s;
    }

    // ------------------------------------------------------------------ synthesis
    public static AudioClip GetClip(string id)
    {
        AudioClip c;
        if (clips.TryGetValue(id, out c)) return c;
        float[] data = Synth(id);
        if (data == null) return null;
        c = AudioClip.Create(id, data.Length, 1, Rate, false);
        c.SetData(data, 0);
        clips[id] = c;
        return c;
    }

    private static uint noiseState = 22222;
    private static float Noise() { noiseState ^= noiseState << 13; noiseState ^= noiseState >> 17; noiseState ^= noiseState << 5; return (noiseState & 0xFFFF) / 32768f - 1f; }
    private static float Env(float t, float attack, float decay) { return t < attack ? t / attack : Mathf.Exp(-(t - attack) / decay); }

    private static float[] Synth(string id)
    {
        noiseState = (uint)id.GetHashCode() | 1u;
        switch (id)
        {
            case "swing": return Whoosh(.22f, 900f, .5f);
            case "swing_heavy": return Whoosh(.38f, 420f, .7f);
            case "dodge": return Whoosh(.25f, 1400f, .35f);
            case "hit": return Impact(.16f, 180f, .9f, .6f);
            case "hurt": return Impact(.25f, 110f, .8f, .9f);
            case "enemy_hurt": return Impact(.14f, 240f, .6f, .5f);
            case "enemy_die": return Tone(.5f, 220f, 70f, .6f, true);
            case "enemy_attack": return Whoosh(.3f, 600f, .5f);
            case "boss_roar": return Roar(1.4f);
            case "slam": return Impact(.7f, 55f, 1f, 1f);
            case "projectile": return Tone(.35f, 880f, 520f, .35f, false);
            case "jump": return Tone(.12f, 260f, 420f, .25f, false);
            case "flask": return Bubble(.6f);
            case "coin": return Chime(.35f, new[] { 1318f, 1760f });
            case "chest": return Chime(.6f, new[] { 523f, 659f, 784f, 1046f });
            case "objective": return Chime(1.1f, new[] { 392f, 523f, 659f, 784f, 1046f });
            case "levelup": return Chime(1.2f, new[] { 523f, 659f, 784f, 1046f, 1318f });
            case "portal": return Shimmer(1.2f, 330f);
            case "extract": return Shimmer(1.6f, 440f);
            case "death": return Tone(1.6f, 196f, 98f, .7f, true);
            case "trap": return Impact(.2f, 700f, .5f, .3f);
            case "ui_click": return Tone(.06f, 1200f, 900f, .25f, false);
            case "ui_confirm": return Chime(.25f, new[] { 880f, 1318f });
            case "ui_error": return Tone(.18f, 220f, 180f, .3f, false);
            // P5 combat cues
            case "parry": return Chime(.45f, new[] { 1760f, 2637f });
            case "block": return Impact(.2f, 320f, .7f, .5f);
            case "perfect": return Shimmer(.6f, 660f);
            case "execute": return Impact(.5f, 70f, 1f, 1f);
            case "guardbreak": return Tone(.4f, 300f, 120f, .5f, true);
            case "ability": return Whoosh(.45f, 700f, .8f);
            default:
                if (id.StartsWith("music_", StringComparison.Ordinal)) return Music(id.Substring(6));
                if (id.StartsWith("amb_", StringComparison.Ordinal)) return Ambience(id.Substring(4));
                return null;
        }
    }

    private static float[] Buffer(float seconds) { return new float[Mathf.Max(1, Mathf.RoundToInt(seconds * Rate))]; }

    private static float[] Whoosh(float len, float centre, float amp)
    {
        float[] d = Buffer(len); float lp = 0f, bp = 0f;
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)Rate, u = t / len;
            float f = centre * (0.6f + 0.8f * Mathf.Sin(u * Mathf.PI));
            float k = Mathf.Clamp01(2f * Mathf.PI * f / Rate);
            lp += k * (Noise() - lp); bp += k * (lp - bp);
            d[i] = (lp - bp) * amp * 3f * Mathf.Sin(u * Mathf.PI);
        }
        return d;
    }

    private static float[] Impact(float len, float freq, float amp, float noiseMix)
    {
        float[] d = Buffer(len); float lp = 0f, ph = 0f;
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)Rate;
            float f = freq * (1f + 2f * Mathf.Exp(-t * 40f));
            ph += 2f * Mathf.PI * f / Rate;
            lp += .25f * (Noise() - lp);
            float body = Mathf.Sin(ph) * Env(t, .002f, len * .3f);
            float crack = lp * Env(t, .001f, .03f) * noiseMix;
            d[i] = Mathf.Clamp((body + crack * 2f) * amp, -1f, 1f);
        }
        return d;
    }

    private static float[] Tone(float len, float f0, float f1, float amp, bool vibrato)
    {
        float[] d = Buffer(len); float ph = 0f;
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)Rate, u = t / len;
            float f = Mathf.Lerp(f0, f1, u) * (vibrato ? 1f + .03f * Mathf.Sin(t * 30f) : 1f);
            ph += 2f * Mathf.PI * f / Rate;
            float w = Mathf.Sin(ph) * .7f + Mathf.Sin(ph * 2f) * .2f + Mathf.Sin(ph * 3f) * .1f;
            d[i] = w * amp * Env(t, .005f, len * .35f);
        }
        return d;
    }

    private static float[] Chime(float len, float[] notes)
    {
        float[] d = Buffer(len);
        float step = len * .12f;
        for (int n = 0; n < notes.Length; n++)
        {
            int start = Mathf.RoundToInt(n * step * Rate);
            for (int i = start; i < d.Length; i++)
            {
                float t = (i - start) / (float)Rate;
                float ph = 2f * Mathf.PI * notes[n] * t;
                d[i] += (Mathf.Sin(ph) + .3f * Mathf.Sin(ph * 2.01f) + .12f * Mathf.Sin(ph * 4.2f)) * .18f * Env(t, .003f, .25f);
            }
        }
        return d;
    }

    private static float[] Bubble(float len)
    {
        float[] d = Buffer(len); float ph = 0f;
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)Rate;
            float f = 300f + 500f * Mathf.Abs(Mathf.Sin(t * 22f)) + 200f * t;
            ph += 2f * Mathf.PI * f / Rate;
            d[i] = Mathf.Sin(ph) * .25f * Env(t, .02f, len * .4f);
        }
        return d;
    }

    private static float[] Shimmer(float len, float baseF)
    {
        float[] d = Buffer(len);
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)Rate, u = t / len;
            float s = 0f;
            for (int h = 1; h <= 5; h++) s += Mathf.Sin(2f * Mathf.PI * baseF * h * (1f + u * .5f) * t + h) / h;
            d[i] = s * .16f * Mathf.Sin(u * Mathf.PI) + Noise() * .02f * Mathf.Sin(u * Mathf.PI);
        }
        return d;
    }

    private static float[] Roar(float len)
    {
        float[] d = Buffer(len); float lp = 0f, ph = 0f;
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)Rate, u = t / len;
            ph += 2f * Mathf.PI * (70f + 25f * Mathf.Sin(t * 9f)) / Rate;
            lp += .08f * (Noise() - lp);
            float saw = (ph / (2f * Mathf.PI)) % 1f * 2f - 1f;
            d[i] = Mathf.Clamp((saw * .5f + lp * 2.5f) * Mathf.Sin(u * Mathf.PI) * .8f, -1f, 1f);
        }
        return d;
    }

    // ------------------------------------------------------------------ music: chord pads + bass + arpeggio + percussion, seamless 16-bar loops
    private struct MusicStyle { public float root; public int[] prog; public bool minor; public float bpm; public float drums; public float arp; public float brightness; }

    private static MusicStyle StyleFor(string key)
    {
        switch (key)
        {
            case "menu": return new MusicStyle { root = 110f, prog = new[] { 0, 5, 3, 4 }, minor = true, bpm = 66, drums = 0f, arp = .35f, brightness = .5f };
            case "hub": return new MusicStyle { root = 130.8f, prog = new[] { 0, 3, 5, 4 }, minor = false, bpm = 72, drums = .1f, arp = .5f, brightness = .65f };
            case "boss": return new MusicStyle { root = 98f, prog = new[] { 0, 1, 0, 6 }, minor = true, bpm = 138, drums = 1f, arp = .8f, brightness = .9f };
            case "realm_InfernalArena": return new MusicStyle { root = 87.3f, prog = new[] { 0, 1, 0, 5 }, minor = true, bpm = 112, drums = .8f, arp = .4f, brightness = .8f };
            case "realm_EnchantedForest": return new MusicStyle { root = 146.8f, prog = new[] { 0, 4, 5, 3 }, minor = false, bpm = 84, drums = .2f, arp = .9f, brightness = .55f };
            case "realm_ForgottenDungeon": return new MusicStyle { root = 82.4f, prog = new[] { 0, 0, 5, 6 }, minor = true, bpm = 76, drums = .35f, arp = .2f, brightness = .3f };
            case "realm_SkyboundKingdom": return new MusicStyle { root = 164.8f, prog = new[] { 0, 3, 4, 5 }, minor = false, bpm = 96, drums = .3f, arp = .7f, brightness = .8f };
            case "realm_FrozenWasteland": return new MusicStyle { root = 123.5f, prog = new[] { 0, 5, 2, 4 }, minor = true, bpm = 70, drums = .15f, arp = .6f, brightness = .45f };
            default: return new MusicStyle { root = 110f, prog = new[] { 0, 3, 4, 3 }, minor = true, bpm = 90, drums = .5f, arp = .5f, brightness = .6f };
        }
    }

    private static readonly int[] Major = { 0, 2, 4, 5, 7, 9, 11 };
    private static readonly int[] Minor = { 0, 2, 3, 5, 7, 8, 10 };

    private static float Note(float root, int[] scale, int degree)
    {
        int oct = degree >= 0 ? degree / 7 : (degree - 6) / 7;
        int idx = ((degree % 7) + 7) % 7;
        return root * Mathf.Pow(2f, (scale[idx] + 12 * oct) / 12f);
    }

    private static float[] Music(string key)
    {
        MusicStyle st = StyleFor(key);
        int[] scale = st.minor ? Minor : Major;
        float beat = 60f / st.bpm;
        int bars = 8;
        float len = bars * 4 * beat;
        float[] d = Buffer(len);
        float lp = 0f;
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)Rate;
            int barIndex = Mathf.FloorToInt(t / (4 * beat)) % bars;
            int chord = st.prog[(barIndex / 2) % st.prog.Length];
            float tb = t - Mathf.Floor(t / beat) * beat;   // time inside the beat
            int beatIndex = Mathf.FloorToInt(t / beat);

            // Pad: three chord tones, slow detuned sines with gentle tremolo.
            float pad = 0f;
            for (int k = 0; k < 3; k++)
            {
                float f = Note(st.root * 2f, scale, chord + k * 2);
                pad += Mathf.Sin(2f * Mathf.PI * f * t) + .5f * Mathf.Sin(2f * Mathf.PI * f * 1.003f * t);
            }
            pad *= .07f * (.8f + .2f * Mathf.Sin(t * 1.3f));

            // Bass: root on each beat.
            float bf = Note(st.root, scale, chord);
            float bass = Mathf.Sin(2f * Mathf.PI * bf * t) * .16f * Env(tb, .01f, beat * .6f);

            // Arpeggio: eighth notes through the chord.
            float eighth = beat * .5f;
            int step = Mathf.FloorToInt(t / eighth);
            float te = t - step * eighth;
            float af = Note(st.root * 4f, scale, chord + (step % 4) * 2 % 7);
            float arp = Mathf.Sin(2f * Mathf.PI * af * t) * .07f * st.arp * Env(te, .004f, eighth * .5f);

            // Percussion: kick on 1 and 3, snare-ish noise on 2 and 4, soft hats.
            float drums = 0f;
            if (st.drums > 0f)
            {
                bool kickBeat = beatIndex % 2 == 0;
                float kick = kickBeat ? Mathf.Sin(2f * Mathf.PI * (50f + 90f * Mathf.Exp(-tb * 30f)) * tb) * Env(tb, .002f, .12f) * .35f : 0f;
                lp += .4f * (Noise() - lp);
                float snare = !kickBeat ? lp * Env(tb, .002f, .08f) * .22f : 0f;
                float hat = (Noise() - lp) * Env(te, .001f, .02f) * .05f;
                drums = (kick + snare + hat) * st.drums;
            }
            float s = pad * (.6f + .4f * st.brightness) + bass + arp + drums;
            // Fade the loop seam by 30 ms at both ends so it loops without a click.
            float edge = Mathf.Min(1f, Mathf.Min(t, len - t) / .03f);
            d[i] = Mathf.Clamp(s * edge, -1f, 1f);
        }
        return d;
    }

    private static float[] Ambience(string key)
    {
        float len = 8f;
        float[] d = Buffer(len);
        float lp = 0f, lp2 = 0f;
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)Rate;
            float n = Noise();
            float s;
            switch (key)
            {
                case "InfernalArena": lp += .02f * (n - lp); s = lp * 3f + Mathf.Sin(t * 2f * Mathf.PI * 38f) * .05f * (1f + Mathf.Sin(t * .7f)); break;
                case "EnchantedForest": lp += .05f * (n - lp); s = lp * .8f + (Mathf.Sin(t * 1.9f) > .97f ? Mathf.Sin(t * 2f * Mathf.PI * 3200f) * .05f : 0f); break;
                case "ForgottenDungeon": lp += .015f * (n - lp); s = lp * 2f + (((int)(t * 1.3f)) % 5 == 0 && (t * 1.3f) % 1f < .02f ? Mathf.Sin(t * 2f * Mathf.PI * 1400f) * .2f : 0f); break;
                case "SkyboundKingdom": lp += (.02f + .02f * Mathf.Sin(t * .8f)) * (n - lp); s = lp * 2.4f; break;
                case "FrozenWasteland": lp += (.05f + .04f * Mathf.Sin(t * 1.1f)) * (n - lp); lp2 += .5f * (lp - lp2); s = (lp - lp2) * 4f + lp * 1.2f; break;
                case "hub": lp += .01f * (n - lp); s = lp * 1.2f + Mathf.Sin(t * 2f * Mathf.PI * 110f) * .015f; break;
                default: lp += .03f * (n - lp); s = lp * 1.5f + (Mathf.Sin(t * 2.3f) > .985f ? Mathf.Sin(t * 2f * Mathf.PI * 2600f) * .04f : 0f); break;
            }
            float edge = Mathf.Min(1f, Mathf.Min(t, len - t) / .05f);
            d[i] = Mathf.Clamp(s * edge, -1f, 1f);
        }
        return d;
    }
}
