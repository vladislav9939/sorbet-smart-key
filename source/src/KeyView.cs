using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace MwcSorbetKey
{
    public enum KeyVisual
    {
        Hidden,
        Idle,
        Starting,
        Running,
        Error,
        Find,
        Stopping
    }

    /// <summary>
    /// Процедурный брелок Sorbet в правой руке в зимней перчатке.
    /// Геометрия, текстуры, анимации и LED строятся в рантайме — без внешних ассетов.
    /// </summary>
    public class KeyView : MonoBehaviour
    {
        KeyConfig cfg;
        Transform cam;
        GameObject rigGo;
        Transform rigT;
        Transform fobT;
        Transform startBtnT, findBtnT, lockBtnT;
        Vector3 startBtnBase, findBtnBase, lockBtnBase;

        Material ledMat, haloMat, startBtnMat;
        GameObject haloGo;
        Renderer haloRenderer;

        // экран брелока
        const int SW = 256;
        const int SH = 160;
        Texture2D screenTex;
        Color32[] screenFlipBuf;
        PixelCanvas screenCanvas;
        float nextScreenAt;

        KeyVisual visual = KeyVisual.Hidden;
        bool pinned;
        bool forceHidden;
        float stateStart;
        float autoHideAt;
        bool targetRaised;
        float show, showVel;
        float pressStartAt = -10f, pressFindAt = -10f, pressRpmAt = -10f;
        Vector3 swayRot, swayRotTarget;
        int lastFrame = -1;
        float nextDebugLog;

        const float FobDepthFront = -0.0145f;

        public void Init(KeyConfig c)
        {
            cfg = c;
            Build();
        }

        /* ============================== API ============================== */

        /// <summary>Ключ «в руке» постоянно (достали отдельной кнопкой) — не прячется сам.</summary>
        public bool Pinned
        {
            get { return pinned; }
            set { pinned = value; }
        }

        public KeyVisual Visual { get { return visual; } }

        /// <summary>Игрок в машине: рука с брелоком принудительно скрыта (ключ в замке зажигания).</summary>
        public bool ForceHidden
        {
            get { return forceHidden; }
            set { forceHidden = value; }
        }

        public void SetVisual(KeyVisual v, float autoHideSeconds)
        {
            if (v == KeyVisual.Hidden)
            {
                visual = KeyVisual.Hidden;
                if (!cfg.debug && !pinned) targetRaised = false;
                return;
            }
            // если брелок убран (F3), никакие состояния не показывают его снова
            if (KeyCore.Inst != null && !KeyCore.Inst.KeyOut) return;
            if (v == KeyVisual.Starting && visual != KeyVisual.Starting) pressStartAt = Time.unscaledTime;
            if (v == KeyVisual.Find && visual != KeyVisual.Find) pressFindAt = Time.unscaledTime;
            visual = v;
            stateStart = Time.unscaledTime;
            autoHideAt = stateStart + Mathf.Max(0.1f, autoHideSeconds);
            targetRaised = true;
            EnsureCamera();
            if (rigGo != null && !forceHidden) rigGo.SetActive(true);
            if (screenTex != null) RedrawScreen();
        }

        public void Hide()
        {
            visual = KeyVisual.Hidden;
            if (!cfg.debug) targetRaised = false;
        }

        /// <summary>Мгновенно убрать брелок (клавиша «убрать брелок»): без плавного исчезновения.</summary>
        public void HideNow()
        {
            visual = KeyVisual.Hidden;
            targetRaised = false;
            show = 0f;
            showVel = 0f;
            if (rigGo != null) rigGo.SetActive(false);
        }

        /// <summary>Для повторной попытки автозапуска: заново проиграть нажатие кнопки START.</summary>
        public void RestartPress()
        {
            pressStartAt = Time.unscaledTime;
        }

        /// <summary>Нажатие средней кнопки RPM (поднять/опустить обороты).</summary>
        public void PressRpmButton()
        {
            pressRpmAt = Time.unscaledTime;
        }

        public bool IsRaised
        {
            get { return targetRaised || (cfg != null && cfg.debug); }
        }

        /* ============================== жизненный цикл ============================== */

        void Update()
        {
            if (cfg == null || rigGo == null) return;
            if (Time.frameCount == lastFrame) return;
            lastFrame = Time.frameCount;

            if (forceHidden)
            {
                targetRaised = false;
                show = 0f;
                showVel = 0f;
                if (rigGo.activeSelf) rigGo.SetActive(false);
                return;
            }
            // брелок убран — не показываем его, даже если остались краткие состояния
            if (!pinned && KeyCore.Inst != null && !KeyCore.Inst.KeyOut && visual == KeyVisual.Hidden && targetRaised)
            {
                targetRaised = false;
            }

            EnsureCamera();
            HandleCalibration();

            if (cfg.debug)
            {
                targetRaised = true;
            }
            else if (pinned)
            {
                targetRaised = true;
                if (visual != KeyVisual.Hidden && visual != KeyVisual.Idle && Time.unscaledTime >= autoHideAt)
                {
                    // ключ остаётся в руке: краткие состояния (FIND/ERROR/STOP) сменяются экраном RUN или READY
                    bool engRun = KeyCore.Inst != null && KeyCore.Inst.phase == KeyPhase.Running;
                    if (engRun)
                    {
                        if (visual != KeyVisual.Running) { visual = KeyVisual.Running; stateStart = Time.unscaledTime; }
                    }
                    else
                    {
                        visual = KeyVisual.Idle;
                        stateStart = Time.unscaledTime;
                    }
                }
            }
            else if (visual != KeyVisual.Hidden && Time.unscaledTime >= autoHideAt)
            {
                visual = KeyVisual.Hidden;
                targetRaised = false;
            }

            float target = targetRaised ? 1f : 0f;
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            float smooth = target > show ? 0.12f : 0.19f;
            show = Mathf.SmoothDamp(show, target, ref showVel, smooth, 20f, dt);

            bool active = target > 0.5f || show > 0.015f;
            if (rigGo.activeSelf != active) rigGo.SetActive(active);
            if (!active) return;

            UpdatePose(dt);
            UpdateLed();
            if (screenTex != null && Time.unscaledTime >= nextScreenAt)
            {
                nextScreenAt = Time.unscaledTime + 0.10f;
                RedrawScreen();
            }
            if (cfg.debug && Time.unscaledTime >= nextDebugLog)
            {
                nextDebugLog = Time.unscaledTime + 2f;
                string camInfo = Camera.main != null ? (Camera.main.name + " depth=" + Camera.main.depth + " mask=" + Camera.main.cullingMask + " fov=" + Camera.main.fieldOfView.ToString("0.0") + " near=" + Camera.main.nearClipPlane) : "null";
                string par = rigT.parent != null ? rigT.parent.name : "none";
                KeyLog.Write("VIEW show=" + show.ToString("0.00") + " active=" + rigGo.activeSelf + " parent=" + par + " lp=" + rigT.localPosition.ToString("0.000") + " le=" + rigT.localEulerAngles.ToString("0.0") + " ls=" + rigT.localScale.ToString("0.00") + " layer=" + rigGo.layer + " cam=" + camInfo);
            }
        }

        void EnsureCamera()
        {
            Transform c = null;
            Camera main = Camera.main;
            if (main != null && main.isActiveAndEnabled) c = main.transform;
            if (c == null)
            {
                Camera[] cams = Camera.allCameras;
                for (int i = 0; i < cams.Length; i++)
                {
                    if (cams[i] != null && cams[i].isActiveAndEnabled) { c = cams[i].transform; break; }
                }
            }
            if (c == null) return;
            if (c != cam)
            {
                cam = c;
                rigT.parent = cam;
                rigT.localPosition = new Vector3(cfg.fobPosX, cfg.fobPosY - 0.4f, cfg.fobPosZ);
                rigT.localRotation = Quaternion.identity;
            }
        }

        void UpdatePose(float dt)
        {
            float t = Time.unscaledTime;
            float s = Mathf.Clamp01(show);
            float e = s * s * (3f - 2f * s);

            // лёгкое покачивание от движения мыши/камеры
            float mx = 0f, my = 0f;
            try { mx = Input.GetAxisRaw("Mouse X"); my = Input.GetAxisRaw("Mouse Y"); } catch { }
            swayRotTarget = new Vector3(Mathf.Clamp(my * 2.2f, -4f, 4f), Mathf.Clamp(mx * 2.8f, -6f, 6f), Mathf.Clamp(-mx * 2.0f, -5f, 5f));
            swayRot = Vector3.Lerp(swayRot, swayRotTarget, 1f - Mathf.Exp(-dt * 8f));

            // нажатия кнопок: START (ps), верхняя FIND (pf), средняя RPM (pr)
            float ps = PressCurve(t - pressStartAt);
            float pf = PressCurve(t - pressFindAt);
            float pr = PressCurve(t - pressRpmAt);
            if (fobT != null)
            {
                fobT.localPosition = new Vector3(0f, -0.0012f * ps, 0.0016f * ps + 0.0010f * pr);
                fobT.localRotation = Quaternion.Euler(-3.5f * ps, 0f, 2.2f * pr);
            }
            if (startBtnT != null) startBtnT.localPosition = startBtnBase + new Vector3(0f, 0f, 0.0018f * ps);
            if (lockBtnT != null) lockBtnT.localPosition = lockBtnBase + new Vector3(0f, 0f, 0.0014f * pf);
            if (findBtnT != null) findBtnT.localPosition = findBtnBase + new Vector3(0f, 0f, 0.0014f * pr);

            Vector3 basePos = new Vector3(cfg.fobPosX, cfg.fobPosY, cfg.fobPosZ);
            Vector3 hiddenPos = basePos + new Vector3(0.02f, -0.42f, 0.08f);
            Vector3 baseEuler = new Vector3(cfg.fobRotX, cfg.fobRotY, cfg.fobRotZ);
            Vector3 hiddenEuler = baseEuler + new Vector3(-34f, 10f, 8f);

            Vector3 idle = new Vector3(Mathf.Sin(t * 1.35f) * 0.0030f, Mathf.Sin(t * 1.85f + 0.7f) * 0.0024f, Mathf.Sin(t * 1.05f + 1.4f) * 0.0014f);
            Vector3 pos = Vector3.Lerp(hiddenPos, basePos, e) + idle * e;
            Vector3 euler = Vector3.Lerp(hiddenEuler, baseEuler, e) + swayRot * e + new Vector3(0f, 0f, Mathf.Sin(t * 0.9f) * 0.9f * e);

            // при запуске/остановке лёгкий наклон вперёд
            if (visual == KeyVisual.Starting) euler.x += 1.5f * ps;
            if (visual == KeyVisual.Error) euler.z += Mathf.Sin(t * 55f) * 0.7f * (1f - Mathf.Clamp01((t - stateStart) / 0.7f));

            rigT.localPosition = pos;
            rigT.localRotation = Quaternion.Euler(euler);
            rigT.localScale = Vector3.one * cfg.fobScale;
        }

        static float PressCurve(float dt)
        {
            if (dt < 0f || dt > 0.42f) return 0f;
            return Mathf.Sin(Mathf.Clamp01(dt / 0.42f) * Mathf.PI);
        }

        static float SquareBlink(float t, float period, float onFraction)
        {
            float ph = Mathf.Repeat(t, period);
            float edge = 0.012f;
            float on = Mathf.Clamp01((period * onFraction - ph) / edge);
            on = Mathf.Min(on, Mathf.Clamp01(ph / edge));
            return Mathf.Clamp01(on);
        }

        Color RunColor()
        {
            if (cfg.ledColor == "ice") return new Color(0.35f, 0.86f, 1f);
            if (cfg.ledColor == "red") return new Color(1f, 0.22f, 0.15f);
            return new Color(0.16f, 1f, 0.42f);
        }

        void UpdateLed()
        {
            if (ledMat == null) return;
            float t = Time.unscaledTime - stateStart;
            Color c = new Color(1f, 0.18f, 0.10f);
            float inten = 0.35f;
            Color amber = new Color(1f, 0.55f, 0.08f);
            Color run = RunColor();

            switch (visual)
            {
                case KeyVisual.Idle:
                    c = new Color(0.55f, 0.76f, 1f);
                    inten = 0.55f + 0.15f * Mathf.Sin(t * 2.2f);
                    break;
                case KeyVisual.Starting:
                    c = amber;
                    inten = 0.25f + 0.75f * SquareBlink(t, 0.24f, 0.5f);
                    break;
                case KeyVisual.Running:
                    c = run;
                    {
                        float k = 0.88f;
                        if (t < 0.16f) k = 1f;
                        else if (t > 0.24f && t < 0.40f) k = 1f;
                        inten = k;
                    }
                    break;
                case KeyVisual.Error:
                    c = new Color(1f, 0.13f, 0.10f);
                    if (t < 0.85f) inten = SquareBlink(t, 0.17f, 0.5f);
                    else inten = 0.5f;
                    break;
                case KeyVisual.Find:
                    c = new Color(1f, 0.62f, 0.12f);
                    if (t < 0.62f) inten = 0.15f + 0.85f * SquareBlink(t, 0.22f, 0.5f);
                    else inten = 0.82f;
                    break;
                case KeyVisual.Stopping:
                    c = new Color(1f, 0.30f, 0.12f);
                    inten = 0.25f + 0.6f * SquareBlink(t, 0.3f, 0.5f);
                    break;
                default:
                    c = new Color(1f, 0.16f, 0.10f);
                    inten = 0.34f;
                    break;
            }
            inten = Mathf.Clamp01(inten);
            Color lc = new Color(c.r * inten, c.g * inten, c.b * inten, 1f);
            ledMat.color = lc;
            if (ledMat.HasProperty("_Color")) ledMat.SetColor("_Color", lc);
            if (haloMat != null)
            {
                Color hc = new Color(c.r, c.g, c.b, Mathf.Clamp01(0.15f + 0.65f * inten));
                haloMat.color = hc;
                if (haloMat.HasProperty("_Color")) haloMat.SetColor("_Color", hc);
            }
            if (haloGo != null)
            {
                float hs = 0.0105f * (0.80f + 0.45f * inten);
                haloGo.transform.localScale = new Vector3(hs, hs, 1f);
            }
            if (startBtnMat != null && startBtnMat.HasProperty("_EmissionColor"))
            {
                float em = (visual == KeyVisual.Starting || t < 0.45f) ? 0.9f : 0.28f;
                if (visual == KeyVisual.Running) em = 0.22f + 0.25f * SquareBlink(t, 1.6f, 0.15f);
                startBtnMat.SetColor("_EmissionColor", new Color(1f, 0.10f, 0.05f) * em);
                startBtnMat.EnableKeyword("_EMISSION");
            }
        }

        /* ============================== экран брелока ============================== */

        static string FmtTime(float sec)
        {
            int s = Mathf.CeilToInt(Mathf.Max(0f, sec));
            return (s / 60).ToString("00") + ":" + (s % 60).ToString("00");
        }

        static string FmtDist(float d)
        {
            if (d < 0f) return "--";
            if (d >= 1000f) return (d / 1000f).ToString("0.0", CultureInfo.InvariantCulture) + " KM";
            return Mathf.RoundToInt(d) + " M";
        }

        static string FmtTemp(float t)
        {
            if (float.IsNaN(t) || float.IsInfinity(t)) return "--°C";
            int v = Mathf.RoundToInt(t);
            if (v > 999) v = 999;
            if (v < -99) v = -99;
            return v + "°C";
        }

        static string ErrorCode(string msg)
        {
            if (string.IsNullOrEmpty(msg)) return "START FAILED";
            if (msg.IndexOf("АКБ", StringComparison.Ordinal) >= 0) return "LOW BATTERY";
            if (msg.IndexOf("топлив", StringComparison.Ordinal) >= 0) return "NO FUEL";
            if (msg.IndexOf("движении", StringComparison.Ordinal) >= 0) return "CAR MOVING";
            if (msg.IndexOf("не найден", StringComparison.Ordinal) >= 0) return "NO SIGNAL";
            if (msg.IndexOf("Зажигание", StringComparison.Ordinal) >= 0) return "IGNITION BUSY";
            if (msg.IndexOf("питани", StringComparison.Ordinal) >= 0) return "NO POWER";
            if (msg.IndexOf("тартер", StringComparison.Ordinal) >= 0) return "STARTER FAULT";
            if (msg.IndexOf("маховик", StringComparison.Ordinal) >= 0) return "NO FLYWHEEL";
            if (msg.IndexOf("отмен", StringComparison.Ordinal) >= 0) return "CANCELLED";
            return "START FAILED";
        }

        Color32 RunCol32()
        {
            if (cfg.ledColor == "ice") return new Color32(100, 220, 255, 255);
            if (cfg.ledColor == "red") return new Color32(255, 100, 84, 255);
            return new Color32(92, 255, 146, 255);
        }

        void CenterText(PixelCanvas c, string s, int y, int scale, Color32 col)
        {
            int w = c.TextWidth(s, scale);
            c.DrawText(s, (SW - w) / 2, y, scale, col);
        }

        void RedrawScreen()
        {
            if (screenCanvas == null || screenTex == null) return;
            PixelCanvas c = screenCanvas;
            KeyCore core = KeyCore.Inst;

            Color32 white = new Color32(240, 246, 254, 255);
            Color32 dim = new Color32(116, 138, 162, 255);
            Color32 amber = new Color32(255, 178, 66, 255);
            Color32 red = new Color32(255, 96, 84, 255);
            Color32 orange = new Color32(255, 170, 72, 255);
            Color32 run = RunCol32();
            KeyVisual v = visual;
            Color32 accent = run;

            // фон
            c.FillRect(0, 0, SW, SH, new Color32(5, 8, 13, 255));
            c.FillRect(0, 0, SW, 22, new Color32(11, 18, 28, 255));
            c.FillRect(0, 22, SW, 2, new Color32(30, 44, 62, 255));
            c.FillRect(0, 156, SW, 4, new Color32(11, 18, 28, 255));

            // шапка: имя активной машины (SORBET / CORRIS), батарея, уровень сигнала
            string carName = core != null ? core.CarTitle : "";
            if (string.IsNullOrEmpty(carName)) carName = "SMART";
            c.DrawText(carName, 8, 4, 2, new Color32(176, 206, 238, 255));
            Color32 hdrIcon = (v == KeyVisual.Hidden) ? new Color32(120, 80, 76, 255) : accent;
            c.FillRect(196, 7, 24, 10, new Color32(60, 78, 98, 255));
            c.FillRect(198, 9, 20, 6, new Color32(9, 14, 21, 255));
            c.FillRect(199, 10, 14, 4, hdrIcon);
            c.FillRect(221, 9, 2, 6, new Color32(60, 78, 98, 255));
            for (int i = 0; i < 5; i++)
            {
                int bh = 4 + i * 3;
                c.FillRect(230 + i * 4, 19 - bh, 3, bh, i < 4 ? hdrIcon : new Color32(60, 78, 98, 255));
            }

            // температура улицы и двигателя — всегда на экране, под шапкой
            float amb = core != null ? core.AmbientTemp : float.NaN;
            float eng = core != null ? core.EngineTemp : float.NaN;
            Color32 airCol = new Color32(150, 206, 255, 255);
            Color32 engCol = float.IsNaN(eng) ? dim : (eng >= 100f ? red : (eng >= 40f ? white : new Color32(255, 205, 130, 255)));
            string airS = "AIR " + FmtTemp(amb);
            string engS = "ENG " + FmtTemp(eng);
            c.DrawText(airS, 10, 28, 2, airCol);
            c.DrawText(engS, SW - 10 - c.TextWidth(engS, 2), 28, 2, engCol);
            c.FillRect(10, 46, SW - 20, 1, new Color32(30, 44, 62, 255));

            float t = Time.unscaledTime;

            switch (v)
            {
                case KeyVisual.Idle:
                {
                    accent = new Color32(120, 190, 255, 255);
                    bool armed = core != null && core.RpmTargetArmed;
                    bool heat = core != null && core.HeaterOn;
                    if (heat)
                    {
                        // подогрев Webasto: плавно греем двигатель без запуска
                        accent = orange;
                        CenterText(c, "HEATER", 51, 5, orange);
                        float tgt = core != null ? core.HeaterTarget : 60f;
                        string sub = "ENG " + FmtTemp(eng) + " > " + Mathf.RoundToInt(tgt) + "°C";
                        if (c.TextWidth(sub, 2) > SW - 20) sub = FmtTemp(eng) + " > " + Mathf.RoundToInt(tgt) + "°C";
                        CenterText(c, sub, 93, 2, white);
                        c.FillRect(16, 116, 224, 8, new Color32(24, 34, 48, 255));
                        float p = 0f;
                        if (!float.IsNaN(eng) && !float.IsInfinity(eng))
                            p = Mathf.Clamp01((eng + 30f) / Mathf.Max(1f, tgt + 30f));
                        c.FillRect(16, 116, Mathf.Clamp(Mathf.RoundToInt(224f * p), 6, 224), 8, orange);
                        string lkH = "HEAT " + SorbetKeyMod.KeyHeatName();
                        string rkH = Mathf.RoundToInt(tgt) + "°C";
                        c.DrawText(lkH, 16, 140, 2, dim);
                        c.DrawText(rkH, SW - 12 - c.TextWidth(rkH, 2), 140, 2, amber);
                        break;
                    }
                    CenterText(c, "READY", 51, 5, accent);
                    string sub2 = armed ? (cfg.highRpm + " RPM SET") : "ENGINE OFF";
                    CenterText(c, sub2, 93, 2, armed ? amber : dim);
                    c.FillRect(16, 116, 224, 8, new Color32(24, 34, 48, 255));
                    if (armed) c.FillRect(16, 116, 224, 8, amber);
                    else c.FillRect(16, 116, 34, 8, accent);
                    string lk = SorbetKeyMod.KeyFobName();
                    string rk = "START " + SorbetKeyMod.KeyStartName();
                    if (c.TextWidth(lk, 2) + c.TextWidth(rk, 2) + 28 > SW) rk = SorbetKeyMod.KeyStartName();
                    if (c.TextWidth(lk, 2) + c.TextWidth(rk, 2) + 28 > SW) lk = "";
                    if (lk.Length > 0) c.DrawText(lk, 16, 140, 2, dim);
                    c.DrawText(rk, SW - 12 - c.TextWidth(rk, 2), 140, 2, armed ? amber : dim);
                    break;
                }
                case KeyVisual.Starting:
                {
                    accent = amber;
                    string sub;
                    if (core != null && core.phase == KeyPhase.RetryWait)
                        sub = "RETRY " + (core.Attempt + 1) + "/" + core.MaxAttempts;
                    else
                        sub = "CRANK " + (core != null ? core.Attempt : 1) + "/" + (core != null ? core.MaxAttempts : 1);
                    CenterText(c, "START", 51, 5, amber);
                    CenterText(c, sub, 93, 2, white);
                    c.FillRect(24, 116, 208, 7, new Color32(24, 34, 48, 255));
                    float bx = 24f + Mathf.PingPong(t * 95f, 208f - 48f);
                    c.FillRect((int)bx, 116, 48, 7, amber);
                    c.DrawText("ENGINE START", 16, 140, 2, dim);
                    string dd = FmtDist(core != null ? core.Distance : -1f);
                    c.DrawText(dd, SW - 14 - c.TextWidth(dd, 2), 140, 2, dim);
                    break;
                }
                case KeyVisual.Running:
                {
                    accent = run;
                    bool high = core != null && core.RpmHighActive;
                    int rpm = core != null ? Mathf.RoundToInt(core.Rpm) : 0;
                    string rpms = rpm > 0 ? rpm.ToString() : "---";
                    string topRight = high ? "HIGH" : "IDLE";
                    Color32 trCol = high ? amber : dim;
                    c.DrawText("RUN", 12, 52, 3, run);
                    c.DrawText(topRight, SW - 10 - c.TextWidth(topRight, 2), 55, 2, trCol);

                    int rscale = rpms.Length >= 4 ? 6 : 7;
                    int ry = rpms.Length >= 4 ? 82 : 79;
                    int rw = c.TextWidth(rpms, rscale);
                    int unitW = c.TextWidth("RPM", 2);
                    int totalW = rw + 6 + unitW;
                    int rx = (SW - totalW) / 2;
                    c.DrawText(rpms, rx + 1, ry + 1, rscale, new Color32(0, 0, 0, 190));
                    c.DrawText(rpms, rx, ry, rscale, high ? white : new Color32(225, 245, 235, 255));
                    c.DrawText("RPM", rx + rw + 6, ry + 7 * rscale - 16, 2, high ? amber : run);

                    // полоса: при поднятых оборотах — полная янтарная (без таймера), иначе короткая зелёная / автостоп
                    c.FillRect(16, 129, 224, 6, new Color32(24, 34, 48, 255));
                    if (high)
                    {
                        c.FillRect(16, 129, 224, 6, amber);
                    }
                    else if (core != null && core.remoteStarted && cfg.autoStopMinutes > 0.01f)
                    {
                        float p = 1f - Mathf.Clamp01(core.AutoStopRemaining / (cfg.autoStopMinutes * 60f));
                        c.FillRect(16, 129, Mathf.Clamp(Mathf.RoundToInt(224f * p), 2, 224), 6, run);
                    }
                    else
                    {
                        c.FillRect(16, 129, 34, 6, run);
                    }

                    // нижняя строка: дистанция и подсказка по кнопке RPM
                    string dist = FmtDist(core != null ? core.Distance : -1f);
                    c.DrawText("DIST " + dist, 16, 140, 2, dim);
                    string hint = high ? "RPM = LOWER" : "RPM = RAISE";
                    c.DrawText(hint, SW - 12 - c.TextWidth(hint, 2), 140, 2, high ? amber : dim);
                    break;
                }
                case KeyVisual.Find:
                {
                    accent = orange;
                    CenterText(c, "FIND", 51, 5, orange);
                    string ds = FmtDist(core != null ? core.Distance : -1f);
                    bool compact = ds.Length <= 5;
                    CenterText(c, ds, compact ? 92 : 96, compact ? 5 : 4, white);
                    CenterText(c, "ALARM SIGNAL", 137, 2, dim);
                    c.FillRect(24, 153, 208, 3, orange);
                    break;
                }
                case KeyVisual.Error:
                {
                    accent = red;
                    c.Line(22, 56, 40, 74, red, 3);
                    c.Line(40, 56, 22, 74, red, 3);
                    CenterText(c, "ERROR", 51, 5, red);
                    string code = ErrorCode(core != null ? core.errorMessage : "");
                    int cscale = c.TextWidth(code, 3) <= 186 ? 3 : 2;
                    int areaX = 52, areaW = SW - areaX - 10;
                    c.DrawText(code, areaX + (areaW - c.TextWidth(code, cscale)) / 2, cscale == 3 ? 94 : 99, cscale, white);
                    CenterText(c, "CHECK CAR, TRY AGAIN", 122, 2, dim);
                    c.DrawText("ATTEMPT " + (core != null ? core.Attempt : 1) + "/" + (core != null ? core.MaxAttempts : 1), 16, 141, 2, dim);
                    break;
                }
                case KeyVisual.Stopping:
                {
                    accent = orange;
                    CenterText(c, "STOP", 53, 5, orange);
                    CenterText(c, "ENGINE OFF", 96, 3, white);
                    c.FillRect(24, 130, 208, 6, new Color32(24, 34, 48, 255));
                    float sx = 24f + Mathf.Repeat(t * 140f, 208f);
                    c.FillRect(24, 130, Mathf.Clamp((int)(sx - 24f), 4, 208), 6, orange);
                    break;
                }
                default:
                {
                    accent = new Color32(255, 120, 96, 255);
                    CenterText(c, "OFF", 60, 6, new Color32(150, 82, 74, 255));
                    string foot = core != null ? core.CarTitle : "";
                    foot = string.IsNullOrEmpty(foot) ? "SMART KEY" : foot + " SMART KEY";
                    CenterText(c, foot, 122, 2, dim);
                    break;
                }
            }

            c.FillRect(0, 157, SW, 1, accent);

            for (int y = 0; y < SH; y++)
            {
                int src = y * SW;
                int dst = (SH - 1 - y) * SW;
                for (int x = 0; x < SW; x++) screenFlipBuf[dst + x] = c.P[src + x];
            }
            screenTex.SetPixels32(screenFlipBuf);
            screenTex.Apply(false);
        }

        /* ============================== сборка модели ============================== */

        void Build()
        {
            rigGo = new GameObject("MwcSorbetKey_Rig");
            rigGo.layer = 2;
            rigT = rigGo.transform;
            rigT.localScale = Vector3.one * cfg.fobScale;

            GameObject sway = new GameObject("Sway");
            sway.layer = 2;
            sway.transform.parent = rigT;
            sway.transform.localPosition = Vector3.zero;
            sway.transform.localRotation = Quaternion.identity;

            Texture2D carbon = KeyTex.Carbon(64);
            Texture2D glowTex = KeyTex.RadialGlow(64);

            Material chrome = MakeStandard(new Color(0.82f, 0.84f, 0.88f), 0.65f, 0.82f);
            Material bodyMat = MakeStandard(Color.white, 0.25f, 0.62f, carbon);
            bodyMat.mainTextureScale = new Vector2(3.2f, 3.2f);
            Material bezelMat = MakeStandard(new Color(0.022f, 0.025f, 0.032f), 0.35f, 0.84f);
            Material darkBtn = MakeStandard(new Color(0.075f, 0.08f, 0.092f), 0.45f, 0.55f);
            startBtnMat = MakeStandard(new Color(0.68f, 0.035f, 0.03f), 0.15f, 0.86f);
            SetEmission(startBtnMat, new Color(1f, 0.1f, 0.05f) * 0.45f);

            // только брелок с экраном — без руки
            BuildFob(sway.transform, chrome, bodyMat, bezelMat, darkBtn, glowTex);

            // мягкая подсветка только для слоя 2 — ключ не проваливается в темноте
            GameObject lightGo = new GameObject("KeyFillLight");
            lightGo.layer = 2;
            lightGo.transform.parent = sway.transform;
            lightGo.transform.localPosition = new Vector3(0.10f, 0.13f, -0.22f);
            lightGo.transform.localRotation = Quaternion.identity;
            Light l = lightGo.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = new Color(0.94f, 0.97f, 1.0f);
            l.intensity = 2.3f;
            l.range = 1.0f;
            l.cullingMask = 1;
            l.shadows = LightShadows.None;

            // Слой 0 (Default): его точно рисует игровая камера. Коллайдеров у модели нет.
            SetLayerRecursive(rigGo, 0);
            rigGo.SetActive(false);
        }

        static void SetLayerRecursive(GameObject go, int layer)
        {
            go.layer = layer;
            for (int i = 0; i < go.transform.childCount; i++)
                SetLayerRecursive(go.transform.GetChild(i).gameObject, layer);
        }

        void BuildFob(Transform parent, Material chrome, Material bodyMat, Material bezelMat, Material darkBtn, Texture2D glowTex)
        {
            Transform fob = Node("Fob", parent);
            fobT = fob;
            // лёгкий наклон всего брелока в руке
            // (наклон задаётся через локальный поворот дочернего контейнера)
            Transform tilt = Node("FobTilt", fob);
            tilt.localRotation = Quaternion.Euler(0f, 0f, 0f);

            // квадратный корпус: хромированная рамка и карбон (экран увеличен до 68x42.5 мм)
            AddMesh("ChromeFrame", tilt, RoundedSlabMesh(0.088f, 0.088f, 0.012f, 0.019f, 0.0042f, 6), chrome, new Vector3(0f, 0f, 0.0012f), Vector3.zero, Vector3.one);
            AddMesh("Body", tilt, RoundedSlabMesh(0.084f, 0.084f, 0.016f, 0.0165f, 0.004f, 6), bodyMat, Vector3.zero, Vector3.zero, Vector3.one);
            AddMesh("FrontPanel", tilt, RoundedSlabMesh(0.078f, 0.078f, 0.0016f, 0.0135f, 0.0006f, 6), bezelMat, new Vector3(0f, 0f, -0.0087f), Vector3.zero, Vector3.one);

            // большой экран брелока (динамическая текстура 256x160, соотношение 1.6:1)
            AddMesh("ScreenBezel", tilt, RoundedSlabMesh(0.072f, 0.0465f, 0.0018f, 0.0050f, 0.0007f, 5), chrome, new Vector3(0f, 0.0110f, -0.00955f), Vector3.zero, Vector3.one);
            AddMesh("ScreenGlass", tilt, RoundedSlabMesh(0.070f, 0.0445f, 0.0012f, 0.0042f, 0.0005f, 5), bezelMat, new Vector3(0f, 0.0110f, -0.01005f), Vector3.zero, Vector3.one);
            screenCanvas = new PixelCanvas(SW, SH);
            screenFlipBuf = new Color32[SW * SH];
            screenTex = new Texture2D(SW, SH, TextureFormat.RGBA32, false);
            screenTex.name = "sk_screen";
            screenTex.wrapMode = TextureWrapMode.Clamp;
            screenTex.filterMode = FilterMode.Bilinear;
            Material screenMat = MakeOverlay(screenTex);
            screenMat.renderQueue = 3100;
            AddOverlay("Screen", tilt, screenMat, new Vector3(0f, 0.0110f, -0.01080f), 0.068f, 0.0425f);

            // LED и его свечение (над экраном)
            haloMat = MakeOverlay(glowTex);
            haloMat.color = new Color(1f, 0.2f, 0.1f, 0.4f);
            haloGo = AddOverlay("LedHalo", tilt, haloMat, new Vector3(0f, 0.0367f, -0.01075f), 0.0105f, 0.0105f);
            haloRenderer = haloGo.GetComponent<Renderer>();
            ledMat = MakeUnlitColor(new Color(1f, 0.18f, 0.1f, 1f));
            AddSphere("Led", tilt, ledMat, new Vector3(0f, 0.0367f, -0.01115f), new Vector3(0.0038f, 0.0038f, 0.0028f), Vector3.zero);
            AddMesh("LedRing", tilt, TorusMesh(0.0028f, 0.0005f, 20, 8), chrome, new Vector3(0f, 0.0367f, -0.01080f), Vector3.zero, Vector3.one);

            // кнопки: три широкие плашки под экраном
            lockBtnT = AddMesh("BtnLock", tilt, RoundedSlabMesh(0.054f, 0.0068f, 0.0042f, 0.0034f, 0.0012f, 5), darkBtn, new Vector3(0f, -0.0162f, -0.0101f), Vector3.zero, Vector3.one).transform;
            lockBtnBase = lockBtnT.localPosition;
            AddOverlay("LblFindTop", lockBtnT, MakeOverlay(KeyTex.ButtonLabel("FIND", new Color32(230, 236, 246, 245))), new Vector3(0f, 0f, -0.00225f), 0.0480f, 0.0080f);

            findBtnT = AddMesh("BtnRpm", tilt, RoundedSlabMesh(0.054f, 0.0068f, 0.0042f, 0.0034f, 0.0012f, 5), darkBtn, new Vector3(0f, -0.0237f, -0.0101f), Vector3.zero, Vector3.one).transform;
            findBtnBase = findBtnT.localPosition;
            AddOverlay("LblRpm", findBtnT, MakeOverlay(KeyTex.ButtonLabel("RPM", new Color32(255, 206, 120, 250))), new Vector3(0f, 0f, -0.00225f), 0.0480f, 0.0080f);

            GameObject startBtn = AddMesh("BtnStart", tilt, RoundedSlabMesh(0.056f, 0.0088f, 0.0062f, 0.0044f, 0.0016f, 6), startBtnMat, new Vector3(0f, -0.0327f, -0.0110f), Vector3.zero, Vector3.one);
            startBtnT = startBtn.transform;
            startBtnBase = startBtnT.localPosition;
            AddOverlay("LblStart", startBtnT, MakeOverlay(KeyTex.ButtonLabel("START", new Color32(255, 244, 238, 255))), new Vector3(0f, 0f, -0.00325f), 0.0480f, 0.0080f);
        }

        void BuildHand(Transform parent, Material skin, Material cuffMat, Material sleeveMat)
        {
            // рукав куртки уходит вниз-вправо за кадр
            AddSphere("Sleeve", parent, sleeveMat, new Vector3(0.094f, -0.172f, 0.070f), new Vector3(0.076f, 0.155f, 0.072f), new Vector3(0f, 8f, -35f));
            AddSphere("Cuff", parent, cuffMat, new Vector3(0.066f, -0.110f, 0.053f), new Vector3(0.058f, 0.032f, 0.050f), new Vector3(0f, 8f, -32f));
            AddSphere("Wrist", parent, skin, new Vector3(0.046f, -0.084f, 0.047f), new Vector3(0.036f, 0.048f, 0.034f), new Vector3(0f, 8f, -26f));

            // ладонь и основание пальцев целиком ЗА брелоком, правее и ниже — без «ореола» слева
            AddSphere("Palm", parent, skin, new Vector3(0.036f, -0.046f, 0.038f), new Vector3(0.052f, 0.064f, 0.032f), new Vector3(0f, 10f, -20f));
            AddSphere("Knuckles", parent, skin, new Vector3(0.002f, -0.008f, 0.031f), new Vector3(0.034f, 0.052f, 0.028f), new Vector3(0f, 0f, -6f));

            // три тонких пальца выглядывают из-за левого края брелока и обхватывают его
            AddSphere("FingerIndex", parent, skin, new Vector3(-0.0265f, 0.0050f, -0.0030f), new Vector3(0.0225f, 0.0120f, 0.0185f), new Vector3(0f, 0f, -10f));
            AddSphere("FingerMiddle", parent, skin, new Vector3(-0.0275f, -0.0078f, -0.0035f), new Vector3(0.0235f, 0.0128f, 0.0190f), new Vector3(0f, 0f, -4f));
            AddSphere("FingerRing", parent, skin, new Vector3(-0.0265f, -0.0200f, -0.0030f), new Vector3(0.0220f, 0.0122f, 0.0180f), new Vector3(0f, 0f, 4f));

            // большой палец справа — придерживает брелок у кнопки START
            AddSphere("Thumb", parent, skin, new Vector3(0.0345f, -0.0240f, 0.0020f), new Vector3(0.0185f, 0.0380f, 0.0205f), new Vector3(0f, 0f, 28f));
            AddSphere("ThumbTip", parent, skin, new Vector3(0.0295f, -0.0060f, -0.0020f), new Vector3(0.0165f, 0.0210f, 0.0180f), new Vector3(0f, 0f, 20f));
        }

        /* ============================== материалы и примитивы ============================== */

        static Shader FindShader(string name, params string[] fallbacks)
        {
            Shader s = Shader.Find(name);
            if (s != null) return s;
            for (int i = 0; i < fallbacks.Length; i++)
            {
                s = Shader.Find(fallbacks[i]);
                if (s != null) return s;
            }
            return Shader.Find("Diffuse");
        }

        static Material MakeStandard(Color c, float metallic, float smoothness, Texture2D tex = null)
        {
            Shader sh = FindShader("Standard", "Diffuse");
            Material m = new Material(sh);
            m.color = c;
            if (m.HasProperty("_Color")) m.SetColor("_Color", c);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", smoothness);
            if (tex != null)
            {
                m.mainTexture = tex;
                if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);
            }
            return m;
        }

        static void SetEmission(Material m, Color c)
        {
            if (m.HasProperty("_EmissionColor"))
            {
                m.SetColor("_EmissionColor", c);
                m.EnableKeyword("_EMISSION");
            }
        }

        static Material MakeUnlitColor(Color c)
        {
            Shader sh = FindShader("Unlit/Color", "Standard", "Diffuse");
            Material m = new Material(sh);
            m.color = c;
            if (m.HasProperty("_Color")) m.SetColor("_Color", c);
            return m;
        }

        static Material MakeOverlay(Texture2D tex)
        {
            Shader sh = FindShader("Unlit/Transparent", "Sprites/Default", "Standard");
            Material m = new Material(sh);
            m.mainTexture = tex;
            if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);
            m.color = Color.white;
            if (m.HasProperty("_Color")) m.SetColor("_Color", Color.white);
            return m;
        }

        static Transform Node(string name, Transform parent)
        {
            GameObject go = new GameObject(name);
            go.layer = 2;
            go.transform.parent = parent;
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;
            return go.transform;
        }

        static void SetupRenderer(Renderer r)
        {
            if (r == null) return;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
        }

        static GameObject AddMesh(string name, Transform parent, Mesh mesh, Material mat, Vector3 pos, Vector3 euler, Vector3 scale)
        {
            GameObject go = new GameObject(name);
            go.layer = 2;
            go.transform.parent = parent;
            go.transform.localPosition = pos;
            go.transform.localRotation = Quaternion.Euler(euler);
            go.transform.localScale = scale;
            MeshFilter mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            SetupRenderer(mr);
            return go;
        }

        static GameObject AddOverlay(string name, Transform parent, Material mat, Vector3 pos, float width, float height)
        {
            Mesh m = QuadMesh();
            GameObject go = AddMesh(name, parent, m, mat, pos, Vector3.zero, new Vector3(width, height, 1f));
            return go;
        }

        static GameObject AddSphere(string name, Transform parent, Material mat, Vector3 pos, Vector3 size, Vector3 euler)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = name;
            go.layer = 2;
            Collider col = go.GetComponent<Collider>();
            if (col != null) { col.enabled = false; Destroy(col); }
            go.transform.parent = parent;
            go.transform.localPosition = pos;
            go.transform.localRotation = Quaternion.Euler(euler);
            go.transform.localScale = size;
            MeshRenderer mr = go.GetComponent<MeshRenderer>();
            if (mr != null) { mr.sharedMaterial = mat; SetupRenderer(mr); }
            return go;
        }

        /* ============================== меши ============================== */

        static Mesh QuadMesh()
        {
            Mesh m = new Mesh();
            m.name = "sk_quad";
            m.vertices = new Vector3[]
            {
                new Vector3(-0.5f, -0.5f, 0f),
                new Vector3( 0.5f, -0.5f, 0f),
                new Vector3( 0.5f,  0.5f, 0f),
                new Vector3(-0.5f,  0.5f, 0f),
            };
            m.uv = new Vector2[]
            {
                new Vector2(0f, 0f), new Vector2(1f, 0f),
                new Vector2(1f, 1f), new Vector2(0f, 1f),
            };
            m.triangles = new int[] { 0, 2, 1, 0, 3, 2 };
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        static void AddCorner(List<Vector2> pts, List<Vector2> nrm, Vector2 center, float a0, float a1, int segs)
        {
            for (int k = 0; k <= segs; k++)
            {
                float a = (a0 + (a1 - a0) * (k / (float)segs)) * Mathf.Deg2Rad;
                Vector2 n = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                pts.Add(center + n * 0.0f); // радиус добавим по нормали ниже
                nrm.Add(n);
            }
        }

        /// <summary>Скруглённая пластина с фаской (brevel) — корпус, кнопки, лезвие.</summary>
        static Mesh RoundedSlabMesh(float w, float h, float d, float radius, float bevel, int segs)
        {
            float r = Mathf.Min(radius, Mathf.Min(w, h) * 0.49f);
            float b = Mathf.Min(bevel, Mathf.Min(r * 0.9f, d * 0.45f));
            float hw = w * 0.5f - r;
            float hh = h * 0.5f - r;
            List<Vector2> P = new List<Vector2>();
            List<Vector2> Nn = new List<Vector2>();
            AddCornerRaw(P, Nn, new Vector2(hw, -hh), r, -90f, 0f, segs);
            AddCornerRaw(P, Nn, new Vector2(hw, hh), r, 0f, 90f, segs);
            AddCornerRaw(P, Nn, new Vector2(-hw, hh), r, 90f, 180f, segs);
            AddCornerRaw(P, Nn, new Vector2(-hw, -hh), r, 180f, 270f, segs);
            int n = P.Count;

            Vector3[] v = new Vector3[n * 4 + 2];
            Vector2[] uv = new Vector2[n * 4 + 2];
            float z0 = -d * 0.5f, z1 = -d * 0.5f + b, z2 = d * 0.5f - b, z3 = d * 0.5f;

            for (int i = 0; i < n; i++)
            {
                Vector2 p = P[i];
                Vector2 nn = Nn[i];
                Vector2 inset = p - nn * b;
                // ring0 — фронтальная кромка (со сдвигом внутрь)
                v[i] = new Vector3(inset.x, inset.y, z0);
                uv[i] = new Vector2(p.x / w + 0.5f, p.y / h + 0.5f);
                // ring1 — начало боковины
                v[n + i] = new Vector3(p.x, p.y, z1);
                uv[n + i] = new Vector2(i / (float)n * 2f, 0.1f);
                // ring2 — конец боковины
                v[2 * n + i] = new Vector3(p.x, p.y, z2);
                uv[2 * n + i] = new Vector2(i / (float)n * 2f, 0.9f);
                // ring3 — задняя кромка
                v[3 * n + i] = new Vector3(inset.x, inset.y, z3);
                uv[3 * n + i] = new Vector2(p.x / w + 0.5f, p.y / h + 0.5f);
            }
            int fc = 4 * n, bc = 4 * n + 1;
            v[fc] = new Vector3(0f, 0f, z0); uv[fc] = new Vector2(0.5f, 0.5f);
            v[bc] = new Vector3(0f, 0f, z3); uv[bc] = new Vector2(0.5f, 0.5f);

            List<int> tris = new List<int>();
            // передняя грань (нормаль -Z)
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                tris.Add(fc); tris.Add(j); tris.Add(i);
            }
            // задняя грань (+Z)
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                tris.Add(bc); tris.Add(3 * n + i); tris.Add(3 * n + j);
            }
            // боковины и фаски
            for (int ring = 0; ring < 3; ring++)
            {
                int a = ring * n;
                int c = (ring + 1) * n;
                for (int i = 0; i < n; i++)
                {
                    int j = (i + 1) % n;
                    tris.Add(a + i); tris.Add(a + j); tris.Add(c + j);
                    tris.Add(a + i); tris.Add(c + j); tris.Add(c + i);
                }
            }

            Mesh m = new Mesh();
            m.name = "sk_slab";
            m.vertices = v;
            m.uv = uv;
            m.triangles = tris.ToArray();
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        static void AddCornerRaw(List<Vector2> pts, List<Vector2> nrm, Vector2 center, float r, float a0, float a1, int segs)
        {
            for (int k = 0; k <= segs; k++)
            {
                float a = (a0 + (a1 - a0) * (k / (float)segs)) * Mathf.Deg2Rad;
                Vector2 nn = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                pts.Add(center + nn * r);
                nrm.Add(nn);
            }
        }

        static Mesh TorusMesh(float R, float r, int major, int minor)
        {
            int nv = major * minor;
            Vector3[] v = new Vector3[nv];
            Vector2[] uv = new Vector2[nv];
            for (int i = 0; i < major; i++)
            {
                float u = (i / (float)major) * Mathf.PI * 2f;
                float cu = Mathf.Cos(u), su = Mathf.Sin(u);
                for (int j = 0; j < minor; j++)
                {
                    float vv = (j / (float)minor) * Mathf.PI * 2f;
                    float cv = Mathf.Cos(vv), sv = Mathf.Sin(vv);
                    float rr = R + r * cv;
                    int idx = i * minor + j;
                    v[idx] = new Vector3(rr * cu, rr * su, r * sv);
                    uv[idx] = new Vector2(i / (float)major, j / (float)minor);
                }
            }
            int[] tri = new int[major * minor * 6];
            int t = 0;
            for (int i = 0; i < major; i++)
            {
                int ni = (i + 1) % major;
                for (int j = 0; j < minor; j++)
                {
                    int nj = (j + 1) % minor;
                    int a = i * minor + j, b = ni * minor + j, c = ni * minor + nj, d = i * minor + nj;
                    tri[t++] = a; tri[t++] = b; tri[t++] = c;
                    tri[t++] = a; tri[t++] = c; tri[t++] = d;
                }
            }
            Mesh m = new Mesh();
            m.name = "sk_torus";
            m.vertices = v;
            m.uv = uv;
            m.triangles = tri;
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        /* ============================== калибровка ============================== */

        void HandleCalibration()
        {
            if (!cfg.debug) return;
            bool moved = false;
            float step = 0.004f;
            if (Input.GetKeyDown(KeyCode.Keypad8)) { cfg.fobPosY += step; moved = true; }
            if (Input.GetKeyDown(KeyCode.Keypad2)) { cfg.fobPosY -= step; moved = true; }
            if (Input.GetKeyDown(KeyCode.Keypad6)) { cfg.fobPosX += step; moved = true; }
            if (Input.GetKeyDown(KeyCode.Keypad4)) { cfg.fobPosX -= step; moved = true; }
            if (Input.GetKeyDown(KeyCode.Keypad9)) { cfg.fobPosZ += step * 2f; moved = true; }
            if (Input.GetKeyDown(KeyCode.Keypad7)) { cfg.fobPosZ -= step * 2f; moved = true; }
            if (Input.GetKeyDown(KeyCode.Keypad3)) { cfg.fobRotZ -= 1.5f; moved = true; }
            if (Input.GetKeyDown(KeyCode.Keypad1)) { cfg.fobRotZ += 1.5f; moved = true; }
            if (Input.GetKeyDown(KeyCode.KeypadPlus) || Input.GetKeyDown(KeyCode.Equals)) { cfg.fobScale += 0.03f; moved = true; }
            if (Input.GetKeyDown(KeyCode.KeypadMinus) || Input.GetKeyDown(KeyCode.Minus)) { cfg.fobScale -= 0.03f; moved = true; }
            if (moved)
            {
                cfg.Validate();
                Debug.Log("[MwcSorbetKey] calib pos=" + cfg.fobPosX.ToString("0.000") + "," + cfg.fobPosY.ToString("0.000") + "," + cfg.fobPosZ.ToString("0.000") + " rotZ=" + cfg.fobRotZ.ToString("0.0") + " scale=" + cfg.fobScale.ToString("0.00"));
            }
            if (Input.GetKeyDown(KeyCode.Keypad0))
            {
                cfg.Validate();
                cfg.Save();
                Debug.Log("[MwcSorbetKey] calib saved");
            }
        }
    }
}
