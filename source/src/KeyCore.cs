using System;
using UnityEngine;

namespace MwcSorbetKey
{
    public enum KeyPhase
    {
        Off,
        StartingAcc,
        StartingCrank,
        RetryWait,
        Running,
        Stopping,
        Error
    }

    /// <summary>
    /// Ядро мода: дистанционный автозапуск Sorbet / Corris Rivett с брелока из любой точки карты.
    /// Управляет штатным PlayMaker-автоматом стартера (ACC → START → Running → Stall),
    /// анимацией ключа, звуками, HUD и аварийкой.
    /// </summary>
    public class KeyCore : MonoBehaviour
    {
        public static KeyCore Inst;

        KeyConfig cfg;
        SorbetLink link;
        KeyView view;
        KeyAudio audio;
        HazardFx fx;

        // публичное состояние для экрана брелока
        public KeyPhase phase = KeyPhase.Off;
        public string errorMessage = "";
        public float phaseStart;
        public float findUntil;
        public float hintUntil;
        public float holdProgress;
        public bool remoteStarted;
        public float runStartTime;
        public float AutoStopRemaining;
        public Vector3 PlayerPosition;
        public float Distance = -1f;
        public float Rpm;

        public SorbetLink Link { get { return link; } }
        public int Attempt { get { return attempt; } }
        public int MaxAttempts { get { return cfg != null ? cfg.maxAttempts : 1; } }

        public bool RpmHighActive { get { return rpmHigh; } }
        public bool RpmTargetArmed { get { return rpmTargetArmed; } }
        public int HighRpm { get { return cfg != null ? cfg.highRpm : 1500; } }
        public bool KeyOut { get { return keyOut; } }
        /// <summary>Имя активной машины для экрана: "SORBET" | "CORRIS" | "" (машина ещё не найдена).</summary>
        public string CarTitle { get { return link != null && link.Ready ? link.CarName : ""; } }
        public float AmbientTemp { get { return link != null && link.Ready ? link.AmbientTemperature : float.NaN; } }
        public float EngineTemp { get { return link != null && link.Ready ? link.EngineTemperature : float.NaN; } }
        /// <summary>Подогрев двигателя без запуска (Webasto) включён.</summary>
        public bool HeaterOn { get { return heaterOn; } }
        public float HeaterTarget { get { return cfg != null ? cfg.heaterTargetTemp : 60f; } }

        public Color RunAccent
        {
            get
            {
                if (cfg == null) return new Color(0.25f, 1f, 0.52f);
                if (cfg.ledColor == "ice") return new Color(0.42f, 0.86f, 1f);
                if (cfg.ledColor == "red") return new Color(1f, 0.38f, 0.28f);
                return new Color(0.28f, 1f, 0.55f);
            }
        }

        // внутренние таймеры
        float errorUntil;
        float cooldownUntil;
        float holdStart;
        bool holdingK;
        float crankRunSince = -1f;
        float stallSince = -1f;
        float tickAt;
        bool cancelResetPending;
        float carCueAt = -1f;
        int carCueKind;
        float hazardsAt = -1f;
        int hazardsCount;
        float seatTimer;
        bool seatBlocked;
        float approachTimer;
        bool approachArmed = true;
        float nextLinkLog;
        int attempt = 1;
        float retryAt;
        bool rpmHigh;
        bool rpmTargetArmed;
        bool heaterOn;
        Transform heaterCar;
        float nextHeaterLog;
        bool keyOut;
        bool seatedInCar;
        float lastFobToggleAt = -10f;
        float nextRpmLog;
        bool canStallRestorePending;
        float canStallRestoreAt;
        float canStallLatest;
        float canStallStableSince = -1f;

        public static void Init()
        {
            if (Inst != null) return;
            GameObject go = new GameObject("MwcSorbetKey_Core");
            UnityEngine.Object.DontDestroyOnLoad(go);
            Inst = go.AddComponent<KeyCore>();
        }

        void Awake()
        {
            Inst = this;
            cfg = KeyConfig.Load();
            KeyLog.Clear();
            link = new SorbetLink();
            link.Filter = cfg.car;
            fx = new HazardFx();
            audio = gameObject.AddComponent<KeyAudio>();
            audio.Init(cfg);
            view = gameObject.AddComponent<KeyView>();
            view.Init(cfg);
            phase = KeyPhase.Off;
            nextLinkLog = Time.time + 2f;
            link.TickFind();
            KeyLog.Write("loaded. car=" + cfg.car + " keybinds: fob=" + SorbetKeyMod.KeyFobName() + " start=" + SorbetKeyMod.KeyStartName() + " rpm=" + SorbetKeyMod.KeyRpmName() + " find=" + SorbetKeyMod.KeyFindName() + " highRpm=" + cfg.highRpm + " timeout=" + cfg.startTimeout.ToString("0") + "s attempts=" + cfg.maxAttempts + " retryPause=" + cfg.retryPause.ToString("0.0") + "s debug=" + cfg.debug + " config=" + KeyConfig.ConfigPath());
        }

        void Update()
        {
            if (cfg == null) return;
            float now = Time.time;
            float dt = Time.deltaTime;

            if (link == null) return;
            link.Filter = cfg.car;
            link.CanRebind = phase == KeyPhase.Off;
            link.TickFind();
            UpdateDerived(now);
            fx.Tick();
            UpdateSeatState();

            if (cancelResetPending && link.Ready)
            {
                string cs = link.State;
                if (cs == "Wait for start" || cs == "ACC off") { link.ResetFlags(); cancelResetPending = false; }
            }
            if (carCueAt > 0f && now >= carCueAt)
            {
                carCueAt = -1f;
                if (cfg.sound && link.Ready) audio.CarChirp(link.Car, carCueKind);
            }
            if (hazardsAt > 0f && now >= hazardsAt)
            {
                hazardsAt = -1f;
                if (link.Ready) fx.Flash(link.Car, hazardsCount);
            }

            // отдельная кнопка: достать / убрать брелок в любой фазе (кроме посадки в машину);
            // антидребезг 0.25 с, чтобы случайное двойное нажатие не возвращало брелок обратно
            if (SorbetKeyMod.KeyFobDown() && !seatedInCar && now - lastFobToggleAt >= 0.25f)
            {
                lastFobToggleAt = now;
                ToggleKeyOut(now);
            }

            // отдельная кнопка: переключить машину Sorbet ↔ Corris (не во время запуска/работы двигателя)
            if (SorbetKeyMod.KeyCarDown()) ToggleCar(now);

            // отдельная кнопка: подогрев двигателя без запуска (Webasto)
            if (SorbetKeyMod.KeyHeatDown()) ToggleHeater(now);

            switch (phase)
            {
                case KeyPhase.Off: UpdateOff(now, dt); break;
                case KeyPhase.StartingAcc: UpdateStartingAcc(now); break;
                case KeyPhase.StartingCrank: UpdateStartingCrank(now); break;
                case KeyPhase.RetryWait: UpdateRetryWait(now); break;
                case KeyPhase.Running: UpdateRunning(now, dt); break;
                case KeyPhase.Stopping: UpdateStopping(now); break;
                case KeyPhase.Error: UpdateError(now); break;
            }

            if (canStallRestorePending && link.Ready)
            {
                if (phase != KeyPhase.Running)
                {
                    link.SetCanStall(true);
                    canStallRestorePending = false;
                    canStallStableSince = -1f;
                }
                else
                {
                    float rr = link.Rpm;
                    if (Time.unscaledTime >= canStallRestoreAt && rr >= 615f && rr <= 720f)
                    {
                        if (canStallStableSince < 0f) canStallStableSince = Time.unscaledTime;
                        if (Time.unscaledTime - canStallStableSince >= 1.2f)
                        {
                            link.SetCanStall(true);
                            canStallRestorePending = false;
                            canStallStableSince = -1f;
                        }
                    }
                    else
                    {
                        canStallStableSince = -1f;
                    }
                    if (canStallRestorePending && Time.unscaledTime >= canStallLatest)
                    {
                        link.SetCanStall(true);
                        canStallRestorePending = false;
                        canStallStableSince = -1f;
                    }
                }
            }
        }

        void UpdateDerived(float now)
        {
            Camera cam = Camera.main;
            if (cam != null) PlayerPosition = cam.transform.position;
            if (link.Ready)
            {
                Distance = Vector3.Distance(PlayerPosition, link.Position);
                Rpm = link.Rpm;
                if (phase == KeyPhase.Running && remoteStarted && cfg.autoStopMinutes > 0.01f)
                    AutoStopRemaining = Mathf.Max(0f, cfg.autoStopMinutes * 60f - (now - runStartTime));
                else AutoStopRemaining = 0f;
            }
            else
            {
                Distance = -1f;
                Rpm = 0f;
                AutoStopRemaining = 0f;
                if (Time.time >= nextLinkLog)
                {
                    nextLinkLog = Time.time + 10f;
                    if (cfg.debug) Debug.Log("[MwcSorbetKey] Машина ещё не найдена в сцене...");
                }
            }
        }

        /* ============================== ключ в руке / в замке ============================== */

        /// <summary>
        /// Сел за руль Сорбета — брелок с рукой исчезает, в замке зажигания показывается
        /// штатный ключ машины (CarKeyMesh). Вышел — ключ из замка, брелок снова в руке.
        /// </summary>
        void UpdateSeatState()
        {
            bool seated = link != null && link.Ready && link.IsPlayerDrivingThisCar(PlayerPosition);
            if (seated == seatedInCar) return;
            seatedInCar = seated;
            view.ForceHidden = seated;
            if (seated)
            {
                if (rpmHigh) StopHighRpm("driver");
                view.Pinned = false;
                view.Hide();
                link.SetKeyMesh(true);
                KeyLog.Write("SEATED: ключ в замке зажигания, рука с брелоком убрана");
            }
            else
            {
                link.SetKeyMesh(false);
                if (keyOut)
                {
                    view.Pinned = true;
                    if (phase == KeyPhase.Running) view.SetVisual(KeyVisual.Running, 1f);
                    else view.SetVisual(KeyVisual.Idle, 1f);
                }
                else
                {
                    view.Pinned = false;
                    view.Hide();
                }
                KeyLog.Write("LEFT CAR: ключ вынут из замка, брелок " + (keyOut ? "снова в руке" : "убран"));
            }
        }

        void ToggleKeyOut(float now)
        {
            keyOut = !keyOut;
            if (cfg.sound) audio.Click();
            if (keyOut)
            {
                view.Pinned = true;
                if (phase == KeyPhase.Running) view.SetVisual(KeyVisual.Running, 1f);
                else if (phase == KeyPhase.Error) view.SetVisual(KeyVisual.Error, 1.9f);
                else if (phase == KeyPhase.StartingAcc || phase == KeyPhase.StartingCrank || phase == KeyPhase.RetryWait)
                    view.SetVisual(KeyVisual.Starting, cfg.startTimeout + 2f);
                else if (phase == KeyPhase.Stopping) view.SetVisual(KeyVisual.Stopping, 1f);
                else view.SetVisual(KeyVisual.Idle, 1f);
                KeyLog.Write("KEY OUT (" + SorbetKeyMod.KeyFobName() + ")");
            }
            else
            {
                view.Pinned = false;
                view.HideNow();
                KeyLog.Write("KEY IN (" + SorbetKeyMod.KeyFobName() + ")");
            }
            hintUntil = now + 3f;
        }

        /* ============================== фазы ============================== */

        void UpdateOff(float now, float dt)
        {
            if (link.Ready && link.EngineRunning && link.State == "Running")
            {
                EnterRunningExternal(now);
                return;
            }

            bool startDown = SorbetKeyMod.KeyStartDown();
            bool findDown = SorbetKeyMod.KeyFindDown();
            bool rpmDown = SorbetKeyMod.KeyRpmDown();
            if (startDown)
            {
                TryStart(false);
                if (phase != KeyPhase.Off) return;
            }
            if (findDown)
            {
                DoFind();
                if (phase != KeyPhase.Off) return;
            }
            if (rpmDown)
            {
                // при выключенном двигателе кнопка RPM заранее выбирает целевые обороты:
                // с ними двигатель заведётся и сразу встанет на highRpm
                rpmTargetArmed = !rpmTargetArmed;
                view.PressRpmButton();
                view.SetVisual(KeyVisual.Idle, 1f);
                if (cfg.sound) audio.Click();
                KeyLog.Write("RPM TARGET " + (rpmTargetArmed ? (cfg.highRpm + " armed") : "idle") + " (" + SorbetKeyMod.KeyRpmName() + ")");
                hintUntil = now + 3f;
            }

            bool driving = link.Ready && link.IsPlayerDrivingThisCar(PlayerPosition);
            if (!driving)
            {
                seatTimer = 0f;
                seatBlocked = false;
            }
            else if (cfg.autoStartOnSeat && !seatBlocked)
            {
                seatTimer += dt;
                if (seatTimer >= 0.45f)
                {
                    seatTimer = 0f;
                    TryStart(true);
                    if (phase == KeyPhase.Error) seatBlocked = true;
                    if (phase != KeyPhase.Off) return;
                }
            }
            else if (!cfg.autoStartOnSeat)
            {
                seatTimer = 0f;
            }

            // автостарт при приближении
            if (link.Ready)
            {
                float d = Vector3.Distance(PlayerPosition, link.Position);
                if (d > cfg.approachRange + 1.5f) approachArmed = true;
                if (cfg.autoStartOnApproach && approachArmed && !link.EngineRunning && !driving)
                {
                    if (d <= cfg.approachRange)
                    {
                        approachTimer += dt;
                        if (approachTimer >= 0.6f)
                        {
                            approachTimer = 0f;
                            approachArmed = false;
                            TryStart(true);
                        }
                    }
                    else approachTimer = 0f;
                }
                else if (!cfg.autoStartOnApproach)
                {
                    approachTimer = 0f;
                }
            }
        }

        void EnterRunningExternal(float now)
        {
            phase = KeyPhase.Running;
            phaseStart = now;
            runStartTime = now;
            remoteStarted = false;
            holdProgress = 0f;
            holdingK = false;
            errorMessage = "";
            stallSince = -1f;
            hintUntil = now + 4f;
            if (keyOut)
            {
                view.Pinned = true;
                view.SetVisual(KeyVisual.Running, 1f);
                if (rpmTargetArmed) StartHighRpm("armed " + SorbetKeyMod.KeyRpmName());
            }
            if (cfg.debug) Debug.Log("[MwcSorbetKey] двигатель уже работает (запущен игроком)");
        }

        public void TryStart(bool automatic)
        {
            float now = Time.time;
            if (phase != KeyPhase.Off && phase != KeyPhase.Error) return;
            if (now < cooldownUntil) return;
            if (link == null) link = new SorbetLink();
            link.Filter = cfg.car;
            if (cfg.car == "auto") link.RefreshAutoBinding();
            if (!link.Ready) link.Find();
            if (!link.Ready)
            {
                Fail("Машина не найдена");
                return;
            }
            if (link.EngineRunning || link.State == "Running")
            {
                if (phase == KeyPhase.Error) { phase = KeyPhase.Off; errorMessage = ""; }
                EnterRunningExternal(now);
                return;
            }
            if (link.Speed > 1.0f)
            {
                Fail(link.CarName + " в движении");
                return;
            }
            string st = link.State;
            if (st != "Wait for start" && st != "ACC")
            {
                Fail("Зажигание занято");
                return;
            }
            if (link.Charge < link.MinCharge)
            {
                Fail("АКБ разряжена");
                return;
            }
            if (link.Fuel >= 0f && link.Fuel < 0.06f)
            {
                Fail("Нет топлива");
                return;
            }

            if (heaterOn) StopHeater("engine start", now, false);
            cancelResetPending = false;
            crankRunSince = -1f;
            stallSince = -1f;
            remoteStarted = false;
            holdingK = false;
            holdProgress = 0f;
            errorMessage = "";
            attempt = 1;
            retryAt = 0f;
            phase = KeyPhase.StartingAcc;
            phaseStart = now;
            cooldownUntil = now + 0.25f;

            link.TurnAcc();
            view.SetVisual(KeyVisual.Starting, 0.67f);
            if (cfg.sound) { audio.Click(); audio.Accept(); }
            hintUntil = now + 5f;

            if (link.IsPlayerDrivingThisCar(PlayerPosition)) seatBlocked = true;
            if (Distance >= 0f && Distance < cfg.approachRange + 1.5f) approachArmed = false;

            if (cfg.debug)
                KeyLog.Write("TryStart auto=" + automatic + " st=" + st + " charge=" + link.Charge.ToString("0.0") + " fuel=" + link.Fuel.ToString("0.00") + " speed=" + link.Speed.ToString("0.00") + " dist=" + Distance.ToString("0.0"));
        }

        void UpdateStartingAcc(float now)
        {
            // Повторные нажатия K во время запуска игнорируем: автозапуск не должен срываться.
            if (link == null || !link.Ready)
            {
                CancelStart("Машина не найдена");
                return;
            }
            if (link.EngineRunning)
            {
                CompleteStart(now);
                return;
            }
            float waited = now - phaseStart;
            // Corris: перед стартером ждём, пока штатный FSM Electrics разрешит запуск (ElectricsOK); максимум 1.6 с
            if (link.IsCorris && !link.ElectricsOk && waited < 1.6f) return;
            if (waited >= 0.56f)
            {
                if (link.IsCorris && !link.ElectricsOk)
                {
                    HandleAttemptFailure(DiagnoseStartFailure());
                    return;
                }
                phase = KeyPhase.StartingCrank;
                phaseStart = now;
                crankRunSince = -1f;
                link.TurnStart();
                view.SetVisual(KeyVisual.Starting, cfg.startTimeout + 1.5f);
                tickAt = now + 0.35f;
            }
        }

        void UpdateStartingCrank(float now)
        {
            if (link == null || !link.Ready)
            {
                CancelStart("Машина не найдена");
                return;
            }
            float elapsed = now - phaseStart;
            string st = link.State;

            if (st == "Running" && link.EngineRunning)
            {
                if (crankRunSince < 0f) crankRunSince = now;
                if (now - crankRunSince >= 0.22f)
                {
                    CompleteStart(now);
                    return;
                }
            }
            else
            {
                crankRunSince = -1f;
            }

            if (link.IsCorris)
            {
                // характерные отказы Corris (см. FSM STARTERxCorris/Starter)
                if (st == "Broken starter") { HandleAttemptFailure("Стартер неисправен"); return; }
                if (st == "No Flywheel") { HandleAttemptFailure("Нет маховика"); return; }
                // застряли в Electricity OK: АКБ разряжена / клеммы / проводка / нет двигателя
                if (st == "Electricity OK" && elapsed > 1.0f)
                {
                    HandleAttemptFailure(DiagnoseStartFailure());
                    return;
                }
                if (elapsed > 1.0f && (st == "Wait for start" || st == "ACC" || st == "Wait" || st == "ACC off"))
                {
                    HandleAttemptFailure(DiagnoseStartFailure());
                    return;
                }
            }
            else if (elapsed > 0.75f && (st == "Wait for start" || st == "ACC" || st == "Wait" || st == "ACC off"))
            {
                HandleAttemptFailure(DiagnoseStartFailure());
                return;
            }
            if (elapsed > cfg.startTimeout)
            {
                HandleAttemptFailure("Двигатель не завёлся");
                return;
            }
            if (cfg.sound && now >= tickAt)
            {
                tickAt = now + 0.55f;
                audio.Tick();
            }
        }

        /// <summary>
        /// Неудачная попытка запуска. Если проблема не фатальная (не АКБ/топливо)
        /// и попытки ещё остались — отпускаем стартер и пробуем ещё раз.
        /// </summary>
        void HandleAttemptFailure(string reason)
        {
            float now = Time.time;
            if (link != null && link.Ready)
            {
                link.CancelStart();
                cancelResetPending = true;
            }
            // повторяем только «не схватился» (топливная смесь); остальные причины требуют вмешательства
            bool hard = reason != "Двигатель не завёлся";
            if (!hard && attempt < cfg.maxAttempts)
            {
                phase = KeyPhase.RetryWait;
                phaseStart = now;
                retryAt = now + cfg.retryPause;
                holdProgress = 0f;
                holdingK = false;
                remoteStarted = false;
                errorMessage = "";
                crankRunSince = -1f;
                view.SetVisual(KeyVisual.Starting, cfg.retryPause + cfg.startTimeout + 2f);
                hintUntil = now + cfg.retryPause + 5f;
                KeyLog.Write("attempt " + attempt + "/" + cfg.maxAttempts + " failed (" + reason + "), retry after " + cfg.retryPause.ToString("0.0") + "s");
                return;
            }
            Fail(reason);
        }

        void UpdateRetryWait(float now)
        {
            if (link == null || !link.Ready)
            {
                Fail("Машина не найдена");
                return;
            }
            if (link.EngineRunning && link.State == "Running")
            {
                CompleteStart(now);
                return;
            }
            string st = link.State;
            bool resetOk = st == "Wait for start";
            if (now - phaseStart > cfg.retryPause + 7f)
            {
                KeyLog.Write("retry wait timeout: state=" + st + " rpm=" + link.Rpm.ToString("0"));
                Fail("Двигатель не завёлся");
                return;
            }
            if (!resetOk || now < retryAt) return;

            // перед повтором ещё раз проверяем АКБ и топливо
            if (link.Charge < link.MinCharge) { Fail("АКБ разряжена"); return; }
            if (link.Fuel >= 0f && link.Fuel < 0.06f) { Fail("Нет топлива"); return; }

            attempt++;
            crankRunSince = -1f;
            stallSince = -1f;
            cancelResetPending = false;
            phase = KeyPhase.StartingAcc;
            phaseStart = now;
            link.ResetFlags();
            link.TurnAcc();
            view.SetVisual(KeyVisual.Starting, 0.67f);
            view.RestartPress();
            if (cfg.sound) { audio.Click(); audio.Accept(); }
            hintUntil = now + 5f;
            KeyLog.Write("RETRY attempt " + attempt + "/" + cfg.maxAttempts + " st=" + st + " charge=" + link.Charge.ToString("0.0") + " fuel=" + link.Fuel.ToString("0.00"));
        }

        string DiagnoseStartFailure()
        {
            if (link != null && link.Ready)
            {
                if (link.Charge < link.MinCharge) return "АКБ разряжена";
                if (link.Fuel >= 0f && link.Fuel < 0.08f) return "Нет топлива";
                if (link.IsCorris && !link.ElectricsOk) return "Нет питания (проводка/клеммы)";
            }
            return "Двигатель не завёлся";
        }

        void CompleteStart(float now)
        {
            if (link != null && link.Ready) { link.ReleaseStart(); link.RefreshTank(); }
            if (link == null || !link.Ready || !link.EngineRunning)
            {
                CancelStart(DiagnoseStartFailure());
                return;
            }
            phase = KeyPhase.Running;
            phaseStart = now;
            runStartTime = now;
            remoteStarted = true;
            errorMessage = "";
            holdProgress = 0f;
            holdingK = false;
            stallSince = -1f;
            crankRunSince = -1f;
            cooldownUntil = now + 0.5f;

            view.SetVisual(KeyVisual.Running, 2.4f);
            if (cfg.sound) audio.Success();
            carCueAt = now + 0.28f;
            carCueKind = 0;
            hazardsAt = now + 0.28f;
            hazardsCount = 2;
            hintUntil = now + 5f;
            KeyLog.Write("START OK: attempt=" + attempt + "/" + cfg.maxAttempts + " rpm=" + link.Rpm.ToString("0") + " charge=" + link.Charge.ToString("0.0") + " fuel=" + link.Fuel.ToString("0.00") + " state=" + link.State + " dist=" + Distance.ToString("0.0"));
            // если заранее выбрали обороты кнопкой RPM — сразу держим их; иначе штатный холостой ход
            if (rpmTargetArmed) StartHighRpm("armed " + SorbetKeyMod.KeyRpmName());
            else view.SetVisual(KeyVisual.Running, 2.6f);
        }

        /* ============================== обороты 1500 (кнопка, без таймера) ============================== */

        void StartHighRpm(string reason)
        {
            if (phase != KeyPhase.Running || link == null || !link.Ready || !link.EngineRunning || rpmHigh) return;
            rpmHigh = true;
            rpmTargetArmed = true;
            canStallRestorePending = false;
            link.WarmupHold(true, cfg.highRpm);
            nextRpmLog = Time.unscaledTime + 1.5f;
            // ключ с экраном остаётся в руке, пока обороты подняты
            view.SetVisual(KeyVisual.Running, 86400f);
            view.PressRpmButton();
            hintUntil = Time.time + 4f;
            KeyLog.Write("RPM HIGH " + cfg.highRpm + " (" + reason + ")");
        }

        public void StopHighRpm(string reason)
        {
            if (!rpmHigh) return;
            float lastRpm = (link != null && link.Ready) ? link.Rpm : 0f;
            rpmHigh = false;
            rpmTargetArmed = false;
            if (link != null && link.Ready)
            {
                link.WarmupHold(false, cfg.highRpm);
                // не даём двигателю заглохнуть при сбросе с 1500 к холостым:
                // страхуем от остановки, пока подхватывается штатный idle-throttle
                link.SetCanStall(false);
                canStallRestorePending = true;
                canStallRestoreAt = Time.unscaledTime + 0.8f;
                canStallLatest = Time.unscaledTime + 8f;
                canStallStableSince = -1f;
                view.SetVisual(KeyVisual.Running, 1.8f);
            }
            KeyLog.Write("RPM LOW (" + reason + ") rpm=" + lastRpm.ToString("0"));
        }

        /// <summary>Держим 1500 об/мин после всех Update-скриптов, включая AxisCarController.</summary>
        void LateUpdate()
        {
            if (cfg == null || link == null) return;
            if (rpmHigh && link.Ready && phase == KeyPhase.Running && link.EngineRunning)
                link.ForceWarmupRpm(cfg.highRpm);
            TickHeater();
        }

        /* ============================== подогрев двигателя (Webasto) ============================== */

        /// <summary>
        /// Кнопка «Подогрев двигателя»: греет двигатель без запуска — плавно поднимает
        /// штатную температуру (OperatingTemp / EngineTemp) до heaterTargetTemp.
        /// </summary>
        public void ToggleHeater(float now)
        {
            if (heaterOn)
            {
                StopHeater("button " + SorbetKeyMod.KeyHeatName(), now, true);
                return;
            }
            if (phase != KeyPhase.Off && phase != KeyPhase.Error)
            {
                if (cfg.sound) audio.Deny();
                return;
            }
            if (link == null) link = new SorbetLink();
            link.Filter = cfg.car;
            if (cfg.car == "auto") link.RefreshAutoBinding();
            if (!link.Ready) link.Find();
            if (!link.Ready)
            {
                Fail("Машина не найдена");
                return;
            }
            if (link.EngineRunning || link.State == "Running")
            {
                if (cfg.sound) audio.Deny();
                return;
            }
            if (link.IsPlayerDrivingThisCar(PlayerPosition))
            {
                if (cfg.sound) audio.Deny();
                return;
            }
            if (!link.HasEngineTemp)
            {
                Fail("Нет датчика температуры");
                return;
            }
            if (link.Speed > 1.0f)
            {
                Fail(link.CarName + " в движении");
                return;
            }
            float cur = link.EngineTemperature;
            if (!float.IsNaN(cur) && !float.IsInfinity(cur) && cur >= cfg.heaterTargetTemp)
            {
                Fail("Двигатель уже тёплый");
                return;
            }

            heaterOn = true;
            heaterCar = link.Car;
            nextHeaterLog = Time.unscaledTime + 1.5f;
            if (phase == KeyPhase.Error) { phase = KeyPhase.Off; errorMessage = ""; }
            if (cfg.sound) { audio.Click(); audio.Accept(); }
            hintUntil = now + 4f;
            if (keyOut && !seatedInCar) view.SetVisual(KeyVisual.Idle, 86400f);
            KeyLog.Write("HEATER ON target=" + cfg.heaterTargetTemp.ToString("0") + "C rate=" + cfg.heaterRate.ToString("0.00") + "/s temp=" + (float.IsNaN(cur) ? "n/a" : cur.ToString("0.0")) + " car=" + link.CarName + " (" + SorbetKeyMod.KeyHeatName() + ")");
        }

        void StopHeater(string reason, float now, bool manual)
        {
            if (!heaterOn) return;
            heaterOn = false;
            heaterCar = null;
            float endTemp = (link != null && link.Ready && link.HasEngineTemp) ? link.EngineTemperature : float.NaN;
            KeyLog.Write("HEATER OFF (" + reason + ") temp=" + (float.IsNaN(endTemp) ? "n/a" : endTemp.ToString("0.0")) + "C");
            if (manual && cfg.sound) audio.Click();
            if (keyOut && !seatedInCar && phase == KeyPhase.Off && view != null) view.SetVisual(KeyVisual.Idle, 1.8f);
        }

        /// <summary>Нагрев в LateUpdate — после игровых FSM, чтобы охлаждение не съедало прибавку.</summary>
        void TickHeater()
        {
            if (!heaterOn) return;
            if (link == null || !link.Ready || link.Car != heaterCar)
            {
                StopHeater("lost", Time.time, false);
                return;
            }
            if (link.EngineRunning || link.State == "Running")
            {
                StopHeater("engine running", Time.time, false);
                return;
            }
            if (!link.HasEngineTemp) return;
            float cur = link.EngineTemperature;
            if (float.IsNaN(cur) || float.IsInfinity(cur)) return;
            float target = cfg.heaterTargetTemp;
            if (cur >= target)
            {
                StopHeater("target " + target.ToString("0") + "C reached", Time.time, false);
                return;
            }
            float dt = Mathf.Min(Time.deltaTime, 0.1f);
            float next = Mathf.Min(target, cur + cfg.heaterRate * dt);
            link.SetEngineTemperature(next);
            if (cfg.debug && Time.unscaledTime >= nextHeaterLog)
            {
                nextHeaterLog = Time.unscaledTime + 3f;
                KeyLog.Write("HEATER temp=" + cur.ToString("0.0") + " -> " + next.ToString("0.0") + " target=" + target.ToString("0") + " rate=" + cfg.heaterRate.ToString("0.00") + "/s");
            }
        }

        void UpdateRunning(float now, float dt)
        {
            if (link == null || !link.Ready)
            {
                StopHighRpm("lost");
                phase = KeyPhase.Off;
                remoteStarted = false;
                if (keyOut) view.SetVisual(KeyVisual.Idle, 1f); else view.Hide();
                holdProgress = 0f;
                return;
            }
            if (!link.EngineRunning)
            {
                if (stallSince < 0f) stallSince = now;
                if (now - stallSince > 0.45f)
                {
                    if (cfg.debug) Debug.Log("[MwcSorbetKey] двигатель остановлен извне, state=" + link.State + " rpm=" + link.Rpm.ToString("0"));
                    StopHighRpm("stalled");
                    phase = KeyPhase.Off;
                    phaseStart = now;
                    remoteStarted = false;
                    holdProgress = 0f;
                    holdingK = false;
                    stallSince = -1f;
                    if (keyOut) view.SetVisual(KeyVisual.Idle, 1f); else view.Hide();
                    hintUntil = now + 3f;
                    return;
                }
            }
            else
            {
                stallSince = -1f;
            }

            // ручной режим оборотов: кнопка поднимает до highRpm и опускает обратно, без таймера
            if (rpmHigh && Time.unscaledTime >= nextRpmLog)
            {
                nextRpmLog = Time.unscaledTime + 5f;
                KeyLog.Write("RPM HIGH rpm=" + link.Rpm.ToString("0") + " target=" + cfg.highRpm + " speed=" + link.Speed.ToString("0.00") + " mode=HOLD");
            }
            if (SorbetKeyMod.KeyRpmDown())
            {
                if (rpmHigh) StopHighRpm("button " + SorbetKeyMod.KeyRpmName());
                else StartHighRpm("button " + SorbetKeyMod.KeyRpmName());
                view.PressRpmButton();
            }
            if (SorbetKeyMod.KeyFindDown())
            {
                DoFind();
            }

            if (SorbetKeyMod.KeyStartHeld())
            {
                if (!holdingK) { holdingK = true; holdStart = now; }
                holdProgress = Mathf.Clamp01((now - holdStart) / cfg.holdToStop);
                if (holdProgress >= 1f)
                {
                    StopEngine(false);
                    return;
                }
            }
            else
            {
                holdingK = false;
                holdProgress = 0f;
            }

            if (remoteStarted && cfg.autoStopMinutes > 0.01f)
            {
                float total = cfg.autoStopMinutes * 60f;
                if (now - runStartTime >= total)
                {
                    StopEngine(true);
                    return;
                }
            }
        }

        public void StopEngine(bool byTimer)
        {
            float now = Time.time;
            if (phase != KeyPhase.Running || link == null || !link.Ready) return;
            bool wasRemote = remoteStarted;
            StopHighRpm("stop");
            phase = KeyPhase.Stopping;
            phaseStart = now;
            remoteStarted = false;
            holdProgress = 0f;
            holdingK = false;
            errorMessage = "";
            cooldownUntil = now + 0.6f;

            if (link.IsPlayerDrivingThisCar(PlayerPosition)) seatBlocked = true;
            if (Distance >= 0f && Distance < cfg.approachRange + 1.5f) approachArmed = false;

            link.StopEngineSequence();
            view.SetVisual(KeyVisual.Stopping, 0.9f);
            if (cfg.sound) { audio.Click(); audio.Stop(); }
            carCueAt = now + 0.18f;
            carCueKind = 1;
            hazardsAt = now + 0.18f;
            hazardsCount = 1;
            hintUntil = now + 4f;
            KeyLog.Write("StopEngine byTimer=" + byTimer + " wasRemote=" + wasRemote + " state=" + link.State);
        }

        void UpdateStopping(float now)
        {
            if (link == null || !link.Ready)
            {
                phase = KeyPhase.Off;
                phaseStart = now;
                if (keyOut) view.SetVisual(KeyVisual.Idle, 1f); else view.Hide();
                return;
            }
            string st = link.State;
            float elapsed = now - phaseStart;
            if (st == "Wait for start")
            {
                link.ResetFlags();
                FinishStop(now, elapsed);
                return;
            }
            if (elapsed > 4.5f)
            {
                if (cfg.debug) Debug.Log("[MwcSorbetKey] STOP timeout: state=" + st + " rpm=" + link.Rpm.ToString("0"));
                link.ResetFlags();
                FinishStop(now, elapsed);
            }
        }

        void FinishStop(float now, float elapsed)
        {
            phase = KeyPhase.Off;
            phaseStart = now;
            errorMessage = "";
            holdProgress = 0f;
            holdingK = false;
            remoteStarted = false;
            cancelResetPending = false;
            stallSince = -1f;
            view.Hide();
            if (keyOut) view.SetVisual(KeyVisual.Idle, 1f);
            hintUntil = now + 4f;
            cooldownUntil = now + 0.5f;
            KeyLog.Write("STOP OK in " + elapsed.ToString("0.00") + "s");
        }

        void UpdateError(float now)
        {
            if (now >= errorUntil)
            {
                if (link != null && link.Ready && link.EngineRunning)
                {
                    phase = KeyPhase.Running;
                    phaseStart = now;
                    runStartTime = now;
                    remoteStarted = false;
                    errorMessage = "";
                    hintUntil = now + 4f;
                    if (keyOut) view.SetVisual(KeyVisual.Running, 1f);
                }
                else
                {
                    phase = KeyPhase.Off;
                    phaseStart = now;
                    errorMessage = "";
                    hintUntil = now + 3f;
                    if (keyOut) view.SetVisual(KeyVisual.Idle, 1f); else view.Hide();
                }
                holdProgress = 0f;
            }
        }

        /* ============================== ошибки / отмена ============================== */

        public void Fail(string msg)
        {
            float now = Time.time;
            KeyLog.Write("FAIL: " + msg + " st=" + (link != null && link.Ready ? link.State : "n/a") + " charge=" + (link != null && link.Ready ? link.Charge.ToString("0.0") : "n/a") + " fuel=" + (link != null && link.Ready ? link.Fuel.ToString("0.00") : "n/a") + " speed=" + (link != null && link.Ready ? link.Speed.ToString("0.00") : "n/a") + " dist=" + Distance.ToString("0.0"));
            errorMessage = msg;
            phase = KeyPhase.Error;
            phaseStart = now;
            errorUntil = now + 2.25f;
            holdProgress = 0f;
            holdingK = false;
            remoteStarted = false;
            cooldownUntil = now + 0.35f;
            view.SetVisual(KeyVisual.Error, 1.95f);
            if (cfg.sound) audio.Deny();
            hintUntil = errorUntil;
            if (cfg.autoStartOnSeat && link != null && link.Ready && link.IsPlayerDrivingThisCar(PlayerPosition)) seatBlocked = true;
        }

        void CancelStart(string reason)
        {
            if (link != null && link.Ready)
            {
                link.CancelStart();
                cancelResetPending = true;
            }
            Fail(reason);
        }

        /* ============================== переключение машины ============================== */

        /// <summary>Кнопка «Переключить машину»: Sorbet ↔ Corris; выбор сохраняется в конфиг ("car").</summary>
        public void ToggleCar(float now)
        {
            if (phase != KeyPhase.Off && phase != KeyPhase.Error)
            {
                // во время запуска / работы / остановки двигателя не переключаем
                if (cfg.sound) audio.Deny();
                return;
            }
            if (link == null) link = new SorbetLink();
            if (link.Ready && link.IsPlayerDrivingThisCar(PlayerPosition)) return; // сидите за рулём — брелок в замке зажигания
            if (heaterOn) StopHeater("car switch", now, false);
            string target;
            if (link.Ready) target = link.IsCorris ? "sorbet" : "corris";
            else target = cfg.car == "corris" ? "sorbet" : "corris";
            cfg.car = target;
            cfg.Save();
            link.Filter = target;
            link.CanRebind = false;
            link.Unbind();
            bool found = link.Find();
            KeyLog.Write("CAR SWITCH -> " + target + " found=" + found + " (" + SorbetKeyMod.KeyCarName() + ")");
            if (found)
            {
                if (phase == KeyPhase.Error) { phase = KeyPhase.Off; errorMessage = ""; }
                if (cfg.sound) { audio.Click(); audio.Accept(); }
                hintUntil = now + 3f;
                if (keyOut) view.SetVisual(KeyVisual.Idle, 1.5f);
            }
            else
            {
                Fail(target.ToUpperInvariant() + " не найден");
            }
        }

        /* ============================== поиск / сигналка ============================== */

        public void DoFind()
        {
            float now = Time.time;
            if (phase == KeyPhase.StartingAcc || phase == KeyPhase.StartingCrank || phase == KeyPhase.RetryWait || phase == KeyPhase.Stopping || phase == KeyPhase.Error)
            {
                if (cfg.sound) audio.Deny();
                return;
            }
            if (link == null) link = new SorbetLink();
            link.Filter = cfg.car;
            if (cfg.car == "auto") link.RefreshAutoBinding();
            if (!link.Ready) link.Find();
            if (!link.Ready)
            {
                Fail("Машина не найдена");
                return;
            }
            findUntil = now + 2.1f;
            hintUntil = Mathf.Max(hintUntil, now + 2.6f);
            view.SetVisual(KeyVisual.Find, 1.28f);
            if (cfg.sound) { audio.Click(); audio.FindCue(); }
            carCueAt = now + 0.12f;
            carCueKind = 0;
            hazardsAt = now + 0.12f;
            hazardsCount = 2;
            if (cfg.debug) Debug.Log("[MwcSorbetKey] FIND dist=" + Distance.ToString("0.0"));
        }

    }
}
