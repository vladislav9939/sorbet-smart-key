using System;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace MwcSorbetKey
{
    /// <summary>
    /// Звук мода.
    /// Сигналка — НАСТОЯЩИЕ звуки брелока StarLine A93, вырезанные из ролика
    /// https://www.youtube.com/shorts/jG_owYTgPhc (двойной и одинарный "бип" постановки,
    /// двойной высокий "бип" снятия). Сэмплы вшиты в DLL ресурсами.
    /// Служебные щелчки/ошибка брелока синтезируются в рантайме.
    /// </summary>
    public class KeyAudio : MonoBehaviour
    {
        const int SR = 44100;
        KeyConfig cfg;
        AudioSource ui;
        AudioSource carSrc;
        Transform carParent;

        AudioClip click, deny, tick;
        AudioClip starArm, starSingle, starDisarm; // реальные звуки StarLine A93 из ролика
        bool built;

        public void Init(KeyConfig c)
        {
            cfg = c;
            ui = gameObject.AddComponent<AudioSource>();
            ui.playOnAwake = false;
            ui.spatialBlend = 0f;
            ui.volume = 1f;
            ui.priority = 32;
            ui.dopplerLevel = 0f;
            ui.ignoreListenerPause = true;
            if (cfg.sound)
            {
                BuildClips();
                built = true;
            }
        }

        /* ------------------------------ API ------------------------------ */

        public void Click() { Play(click, 0.55f); }
        public void Tick() { Play(tick, 0.3f); }
        public void Deny() { Play(deny, 0.85f); }

        /// <summary>Брелок принял команду: двойной "бип-бип" постановки (StarLine).</summary>
        public void Accept() { Play(starArm, 0.72f); }

        /// <summary>Двигатель успешно завёлся: короткий одинарный "бип" (StarLine).</summary>
        public void Success() { Play(starSingle, 0.72f); }

        /// <summary>Остановка/снятие: двойной высокий "бип" снятия с охраны (StarLine).</summary>
        public void Stop() { Play(starDisarm, 0.72f); }

        /// <summary>Поиск машины на брелоке: двойной "бип-бип" постановки (StarLine).</summary>
        public void FindCue() { Play(starArm, 0.65f); }

        /// <summary>Сигналка самой машины: kind 0 — двойной "бип" постановки, kind 1 — двойной высокий "бип" снятия.</summary>
        public void CarChirp(Transform car, int kind)
        {
            if (!cfg.sound || !built || car == null) return;
            AudioClip c = kind == 0 ? starArm : starDisarm;
            if (c == null) return;
            EnsureCarSource(car);
            if (carSrc != null) carSrc.PlayOneShot(c, 0.92f);
        }

        /* ------------------------------ источники ------------------------------ */

        void Play(AudioClip clip, float gain)
        {
            if (!cfg.sound || !built || clip == null || ui == null) return;
            float v = Mathf.Clamp01(cfg.volume * gain);
            if (v <= 0.001f) return;
            ui.PlayOneShot(clip, v);
        }

        void EnsureCarSource(Transform car)
        {
            if (carParent == car && carSrc != null) return;
            if (carSrc != null) Destroy(carSrc.gameObject);
            carParent = car;
            GameObject go = new GameObject("MwcSorbetKey_AlarmSource");
            go.layer = 2;
            go.transform.parent = car;
            go.transform.localPosition = new Vector3(0f, 0.85f, 0f);
            go.transform.localRotation = Quaternion.identity;
            carSrc = go.AddComponent<AudioSource>();
            carSrc.playOnAwake = false;
            carSrc.spatialBlend = 1f;
            carSrc.rolloffMode = AudioRolloffMode.Linear;
            carSrc.minDistance = 7f;
            carSrc.maxDistance = 180f;
            carSrc.dopplerLevel = 0f;
            carSrc.volume = 1f;
            carSrc.priority = 48;
        }

        /* ------------------------------ сборка клипов ------------------------------ */

        void BuildClips()
        {
            try
            {
                click = MakeClick();
                deny = MakeBeeps("sk_deny", 360f, 0.085f, 0.060f, 2, 0.42f, true);
                tick = MakeBeeps("sk_tick", 2100f, 0.018f, 0f, 1, 0.14f, false);

                // реальные звуки брелока StarLine A93 из ролика пользователя
                starArm = LoadEmbeddedWav("MwcSorbetKey.Resources.starline_arm.wav");
                starSingle = LoadEmbeddedWav("MwcSorbetKey.Resources.starline_single.wav");
                starDisarm = LoadEmbeddedWav("MwcSorbetKey.Resources.starline_disarm.wav");
                bool realLoaded = starArm != null && starSingle != null && starDisarm != null;

                // запасной вариант — только если ресурс почему-то не прочитался
                if (starArm == null) starArm = MakeFallbackBeeps("sk_fb_arm", 2718f, 2);
                if (starSingle == null) starSingle = MakeFallbackBeeps("sk_fb_single", 2718f, 1);
                if (starDisarm == null) starDisarm = MakeFallbackBeeps("sk_fb_disarm", 5430f, 2);
                KeyLog.Write("audio: " + (realLoaded ? "StarLine A93 real samples loaded (arm/single/disarm)" : "FALLBACK synth used, embedded WAV missing"));
            }
            catch (Exception e)
            {
                Debug.Log("[MwcSorbetKey] audio build error: " + e.Message);
                built = false;
            }
        }

        static AudioClip Finish(string name, float[] data)
        {
            AudioClip clip = AudioClip.Create(name, data.Length, 1, SR, false);
            clip.SetData(data, 0);
            return clip;
        }

        /// <summary>Читает WAV PCM16 mono 44100 из ресурса сборки.</summary>
        static AudioClip LoadEmbeddedWav(string resourceName)
        {
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                using (Stream s = asm.GetManifestResourceStream(resourceName))
                {
                    if (s == null) return null;
                    byte[] b;
                    using (MemoryStream ms = new MemoryStream())
                    {
                        byte[] buf = new byte[4096];
                        int n;
                        while ((n = s.Read(buf, 0, buf.Length)) > 0) ms.Write(buf, 0, n);
                        b = ms.ToArray();
                    }
                    if (b.Length < 44) return null;
                    if (b[0] != 'R' || b[1] != 'I' || b[2] != 'F' || b[3] != 'F') return null;
                    if (b[8] != 'W' || b[9] != 'A' || b[10] != 'V' || b[11] != 'E') return null;

                    int channels = 1, rate = SR, bits = 16, dataOff = -1, dataLen = 0;
                    int pos = 12;
                    while (pos + 8 <= b.Length)
                    {
                        string id = "" + (char)b[pos] + (char)b[pos + 1] + (char)b[pos + 2] + (char)b[pos + 3];
                        int size = BitConverter.ToInt32(b, pos + 4);
                        int body = pos + 8;
                        if (id == "fmt " && body + 16 <= b.Length)
                        {
                            channels = BitConverter.ToInt16(b, body + 2);
                            rate = BitConverter.ToInt32(b, body + 4);
                            bits = BitConverter.ToInt16(b, body + 14);
                        }
                        else if (id == "data")
                        {
                            dataOff = body;
                            dataLen = size;
                            break;
                        }
                        pos = body + size + (size & 1);
                    }
                    if (dataOff < 0 || bits != 16 || rate != SR || channels < 1) return null;
                    if (dataOff + dataLen > b.Length) dataLen = b.Length - dataOff;
                    int frames = dataLen / (2 * channels);
                    if (frames <= 0) return null;
                    float[] data = new float[frames];
                    int p = dataOff;
                    for (int i = 0; i < frames; i++)
                    {
                        float sum = 0f;
                        for (int ch = 0; ch < channels; ch++)
                        {
                            short v = (short)(b[p] | (b[p + 1] << 8));
                            sum += v / 32768f;
                            p += 2;
                        }
                        data[i] = sum / channels;
                    }
                    AudioClip clip = AudioClip.Create("sk_star_" + resourceName, frames, 1, SR, false);
                    clip.SetData(data, 0);
                    return clip;
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[MwcSorbetKey] WAV resource '" + resourceName + "': " + e.Message);
                return null;
            }
        }

        /* ------------------------------ синтез служебных тонов ------------------------------ */

        static float[] Buf(float seconds)
        {
            return new float[Mathf.CeilToInt(seconds * SR)];
        }

        static void AddTone(float[] buf, float start, float dur, float f0, float f1, float amp, float decay, float attack, float release, int harmonics)
        {
            int s0 = Mathf.RoundToInt(start * SR);
            int n = Mathf.RoundToInt(dur * SR);
            double phase = 0.0;
            for (int i = 0; i < n; i++)
            {
                int idx = s0 + i;
                if (idx < 0) continue;
                if (idx >= buf.Length) break;
                float t = (float)i / SR;
                float k = t / dur;
                float f = f0 + (f1 - f0) * k;
                phase += 2.0 * Math.PI * f / SR;
                float env = 1f;
                if (attack > 0f) env *= Mathf.Clamp01(t / attack);
                if (release > 0f) env *= Mathf.Clamp01((dur - t) / release);
                if (decay > 0f) env *= Mathf.Exp(-decay * t);
                float s = 0f;
                for (int h = 1; h <= harmonics; h++)
                    s += (float)Math.Sin(phase * h) / Mathf.Pow(h, 1.35f);
                buf[idx] += s * amp * env;
            }
        }

        static AudioClip MakeClick()
        {
            float[] buf = Buf(0.05f);
            int n = Mathf.RoundToInt(0.028f * SR);
            System.Random rnd = new System.Random(7);
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / SR;
                float env = Mathf.Exp(-t * 150f);
                float noise = (float)(rnd.NextDouble() * 2.0 - 1.0);
                float tone = (float)Math.Sin(2.0 * Math.PI * 1450.0 * t);
                buf[i] += (tone * 0.35f + noise * 0.25f) * env * 0.55f;
            }
            return Finish("sk_click", buf);
        }

        static AudioClip MakeBeeps(string name, float freq, float dur, float gap, int count, float amp, bool low)
        {
            float total = count * dur + (count - 1) * gap + 0.04f;
            float[] buf = Buf(total);
            int harms = low ? 3 : 2;
            for (int i = 0; i < count; i++)
            {
                float st = i * (dur + gap);
                AddTone(buf, st, dur, freq, freq, amp, 0f, 0.004f, 0.012f, harms);
                if (low) AddTone(buf, st, dur, freq * 2f, freq * 2f, amp * 0.25f, 3f, 0.004f, 0.012f, 1);
            }
            return Finish(name, buf);
        }

        static AudioClip MakeFallbackBeeps(string name, float freq, int count)
        {
            float dur = 0.075f, gap = 0.045f;
            float[] buf = Buf(count * dur + (count - 1) * gap + 0.06f);
            float amp = freq > 4000f ? 0.22f : 0.42f;
            for (int i = 0; i < count; i++)
                AddTone(buf, i * (dur + gap), dur, freq, freq, amp, 0f, 0.004f, 0.012f, freq > 4000f ? 1 : 2);
            return Finish(name, buf);
        }
    }
}
