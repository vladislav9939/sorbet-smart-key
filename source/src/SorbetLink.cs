using System;
using System.Reflection;
using System.Text;
using UnityEngine;
using HutongGames.PlayMaker;

namespace MwcSorbetKey
{
    /// <summary>
    /// Связь с машиной (Sorbet или Corris Rivett). Никаких дальностей и телепортов:
    /// находим корень машины в сцене и управляем его штатными PlayMaker-автоматами
    /// (STARTERxSorbet/Starter + Electricity/Power; STARTERxCorris/Starter + Systems/Electrics/Electrics).
    /// </summary>
    public class SorbetLink
    {
        public Transform Car;
        public Drivetrain Drivetrain;
        public PlayMakerFSM Starter;
        public PlayMakerFSM StartHelp;

        /// <summary>"sorbet" | "corris".</summary>
        public string CarKey = "";
        /// <summary>Отображаемое имя машины на экране брелока: "SORBET" | "CORRIS".</summary>
        public string CarName = "";
        /// <summary>Выбор машины из конфига: "auto" | "sorbet" | "corris".</summary>
        public string Filter = "auto";
        /// <summary>Разрешить автоматическое переключение на другую машину (только когда брелок в фазе Off).</summary>
        public bool CanRebind = true;

        FsmBool fAcc;
        FsmBool fStarting;
        FsmBool fShutOff;
        FsmFloat fCharge;
        FsmFloat fBatteryCharge;   // Corris: db_Battery/Data.Charge (настоящий заряд АКБ)
        FsmBool fElectricsOk;      // Corris: Electrics/ElectricsOK
        GameObject electricsGo;    // Corris: GO с FSM Electrics (замок зажигания включает/выключает его)
        FsmBool fPlayerControl;
        FsmFloat fAmbientTemp;
        FsmFloat fEngineTemp;
        FuelTank tank;
        Rigidbody body;
        float nextFindTime;
        float nextAutoCheck;
        bool announced;
        GameObject keyMesh;
        bool keyMeshSearched;

        public bool IsCorris { get { return CarKey == "corris"; } }

        public bool Ready
        {
            get
            {
                return Car != null && Starter != null && Drivetrain != null &&
                       fAcc != null && fStarting != null && fShutOff != null;
            }
        }

        public string State
        {
            get { return Starter != null ? Starter.ActiveStateName : ""; }
        }

        public float Rpm
        {
            get { return Drivetrain != null ? Drivetrain.rpm : 0f; }
        }

        /// <summary>Минимальный заряд для запуска: Sorbet — 80, Corris — 91 (StarterVoltageLimit).</summary>
        public float MinCharge { get { return IsCorris ? 91f : 80f; } }

        /// <summary>Заряд АКБ в единицах игры (для Corris — с поправкой на температуру двигателя, как в Electrics/Battery).</summary>
        public float Charge
        {
            get
            {
                if (IsCorris)
                {
                    if (fBatteryCharge != null)
                    {
                        float t = fEngineTemp != null ? fEngineTemp.Value : 0f;
                        if (float.IsNaN(t) || float.IsInfinity(t)) t = 0f;
                        return fBatteryCharge.Value + Mathf.Clamp(t, -20f, -0.1f);
                    }
                    if (fCharge != null && electricsGo != null && electricsGo.activeInHierarchy) return fCharge.Value;
                    return 100f;
                }
                return fCharge != null ? fCharge.Value : 100f;
            }
        }

        /// <summary>Corris: признак «электрика в норме» из FSM Electrics (АКБ + клеммы + провод зажигания).</summary>
        public bool ElectricsOk
        {
            get { return fElectricsOk != null && fElectricsOk.Value; }
        }

        /// <summary>Температура улицы, °C (глобальная переменная AmbientTemperature).</summary>
        public float AmbientTemperature
        {
            get { return fAmbientTemp != null ? fAmbientTemp.Value : float.NaN; }
        }

        /// <summary>Температура двигателя, °C (Sorbet — EngineSim/OperatingTemp; Corris — глобальная EngineTemp/Cooling).</summary>
        public float EngineTemperature
        {
            get { return fEngineTemp != null ? fEngineTemp.Value : float.NaN; }
        }

        /// <summary>Есть ли переменная температуры двигателя (нужна для подогрева Webasto).</summary>
        public bool HasEngineTemp
        {
            get { return fEngineTemp != null; }
        }

        /// <summary>Задать температуру двигателя (подогрев Webasto): пишем в ту же переменную, которую читает игра.</summary>
        public void SetEngineTemperature(float temp)
        {
            if (fEngineTemp == null) return;
            try { fEngineTemp.Value = temp; } catch { }
        }

        public float Fuel
        {
            get
            {
                RefreshTank();
                if (tank != null) return tank.currentFuel;
                return -1f;
            }
        }

        /// <summary>Бак может появиться в Drivetrain только после первого включения Drivetrain.</summary>
        public void RefreshTank()
        {
            if (tank != null) return;
            try
            {
                if (Drivetrain != null && Drivetrain.fuelTanks != null && Drivetrain.fuelTanks.Length > 0)
                {
                    tank = Drivetrain.fuelTanks[0];
                    if (tank != null) return;
                }
                if (Car != null)
                {
                    FuelTank[] tanks = Car.GetComponentsInChildren<FuelTank>(true);
                    if (tanks != null && tanks.Length > 0) tank = tanks[0];
                }
            }
            catch { }
        }

        public float Speed
        {
            get
            {
                if (body == null) return 0f;
                return body.velocity.magnitude;
            }
        }

        public bool EngineRunning
        {
            get
            {
                return Ready && State == "Running" && Drivetrain.enabled && Drivetrain.rpm > 180f;
            }
        }

        public Vector3 Position
        {
            get { return Car != null ? Car.position : Vector3.zero; }
        }

        public bool IsPlayerDrivingThisCar(Vector3 playerPos)
        {
            if (Car == null || fPlayerControl == null) return false;
            bool control = false;
            try { control = fPlayerControl.Value; } catch { }
            return control && Vector3.Distance(playerPos, Car.position) < 3.5f;
        }

        static Vector3 PlayerPos()
        {
            Camera cam = Camera.main;
            return cam != null ? cam.transform.position : Vector3.zero;
        }

        public void TickFind()
        {
            if (Ready)
            {
                bool unbind = false;
                if (Car == null || !Car.gameObject.activeInHierarchy) unbind = true;
                else if (Filter != "auto" && CarKey != Filter) unbind = true;
                else if (Filter == "auto" && CanRebind && Time.time >= nextAutoCheck)
                {
                    nextAutoCheck = Time.time + 0.75f;
                    if (DrivingAnotherSupportedCar()) unbind = true;
                }
                if (unbind)
                {
                    if (Car != null) KeyLog.Write("unbind " + CarName);
                    Clear();
                    nextFindTime = 0f;
                }
            }
            if (Ready) return;
            if (Time.time < nextFindTime) return;
            nextFindTime = Time.time + 1.0f;
            Find();
        }

        void Clear()
        {
            Car = null;
            Drivetrain = null;
            Starter = null;
            StartHelp = null;
            CarKey = "";
            CarName = "";
            fAcc = null;
            fStarting = null;
            fShutOff = null;
            fCharge = null;
            fBatteryCharge = null;
            fElectricsOk = null;
            electricsGo = null;
            fPlayerControl = null;
            fAmbientTemp = null;
            fEngineTemp = null;
            tank = null;
            body = null;
            keyMesh = null;
            keyMeshSearched = false;
        }

        /// <summary>Сбросить текущую привязку: следующий Find/TickFind заново выберет машину по Filter.</summary>
        public void Unbind()
        {
            Clear();
            nextFindTime = 0f;
            nextAutoCheck = 0f;
        }

        static string CarKeyOf(Transform root, Transform dt)
        {
            if (root == null) return null;
            string rn = root.name.ToUpperInvariant();
            if (rn.Contains("SORBET")) return "sorbet";
            if (rn.Contains("CORRIS")) return "corris";
            string path = PathOf(dt).ToUpperInvariant();
            if (path.Contains("SORBET")) return "sorbet";
            if (path.Contains("CORRIS")) return "corris";
            return null;
        }

        /// <summary>Ищет подходящую машину: в режиме auto — та, за рулём которой игрок, иначе ближайшая к игроку.</summary>
        bool Scan(out Transform bestRoot, out Drivetrain bestD, out PlayMakerFSM bestStarter, out string bestKey)
        {
            bestRoot = null; bestD = null; bestStarter = null; bestKey = "";
            Drivetrain[] all;
            try { all = Resources.FindObjectsOfTypeAll<Drivetrain>(); }
            catch { all = null; }
            if (all == null) return false;

            FsmBool ctrl = fPlayerControl;
            if (ctrl == null) { try { ctrl = FsmVariables.GlobalVariables.GetFsmBool("PlayerCarControl"); } catch { } }
            bool control = false;
            if (ctrl != null) { try { control = ctrl.Value; } catch { } }
            Vector3 pp = PlayerPos();

            float bestScore = float.MaxValue;
            for (int i = 0; i < all.Length; i++)
            {
                Drivetrain d = all[i];
                if (d == null) continue;
                Transform dt = d.transform;
                if (dt == null) continue;
                Transform root = dt.root;
                if (root == null) continue;
                if (!root.gameObject.activeInHierarchy) continue;
                string key = CarKeyOf(root, dt);
                if (key == null) continue;
                if (Filter == "sorbet" && key != "sorbet") continue;
                if (Filter == "corris" && key != "corris") continue;

                Transform st = FindStarter(root, dt, key);
                if (st == null) continue;
                PlayMakerFSM starter = FindFsm(st.gameObject, "Starter");
                if (starter == null) continue;

                float score = 1f + Vector3.Distance(pp, root.position);
                if (control && Vector3.Distance(pp, root.position) < 3.5f) score = 0f;
                if (score < bestScore)
                {
                    bestScore = score;
                    bestRoot = root; bestD = d; bestStarter = starter; bestKey = key;
                    if (score <= 0f) break;
                }
            }
            return bestRoot != null;
        }

        static Transform FindStarter(Transform root, Transform dt, string key)
        {
            string n = key == "corris" ? "STARTERxCorris" : "STARTERxSorbet";
            Transform st = root.Find("Simulation/" + n);
            if (st == null) st = dt.Find("Simulation/" + n);
            if (st != null) return st;
            // запасной поиск: любой STARTERx* с FSM Starter в корне машины
            PlayMakerFSM[] fs = root.GetComponentsInChildren<PlayMakerFSM>(true);
            for (int i = 0; i < fs.Length; i++)
            {
                if (fs[i] == null || fs[i].FsmName != "Starter") continue;
                if (fs[i].gameObject.name.ToUpperInvariant().Contains("STARTER")) return fs[i].transform;
            }
            return null;
        }

        public bool Find()
        {
            if (Ready) return true;
            Transform root; Drivetrain d; PlayMakerFSM starter; string key;
            if (!Scan(out root, out d, out starter, out key)) return false;
            if (!Bind(root, d, starter, key)) return false;
            if (!announced)
            {
                announced = true;
                KeyLog.Write(CarName + " найден: " + root.name + " (Drivetrain + Starter FSM)");
            }
            return true;
        }

        /// <summary>
        /// Режим auto: переключиться на ближайшую к игроку машину (или ту, за рулём которой он сидит).
        /// Вызывается перед попыткой запуска/поиска, пока брелок не управляет запущенным двигателем.
        /// </summary>
        public bool RefreshAutoBinding()
        {
            if (Filter != "auto") return Ready;
            if (Ready)
            {
                // не переключаемся, если текущая машина не в покое (работает двигатель, идёт запуск/остановка)
                string cur = State;
                if (cur != "Wait for start" && cur != "ACC" && cur != "Wait" && cur != "Electricity OK" && cur != "ACC off") return true;
            }
            Transform root; Drivetrain d; PlayMakerFSM starter; string key;
            if (!Scan(out root, out d, out starter, out key)) return Ready;
            if (Ready && Car == root) return true;
            if (Ready) KeyLog.Write("switch " + CarName + " -> " + (key == "corris" ? "CORRIS" : "SORBET"));
            Clear();
            if (!Bind(root, d, starter, key)) return false;
            if (!announced)
            {
                announced = true;
                KeyLog.Write(CarName + " найден: " + root.name + " (Drivetrain + Starter FSM)");
            }
            return true;
        }

        bool DrivingAnotherSupportedCar()
        {
            if (fPlayerControl == null || Car == null) return false;
            bool control = false;
            try { control = fPlayerControl.Value; } catch { }
            if (!control) return false;
            Vector3 pp = PlayerPos();
            if (Vector3.Distance(pp, Car.position) < 3.5f) return false;
            Drivetrain[] all;
            try { all = Resources.FindObjectsOfTypeAll<Drivetrain>(); }
            catch { return false; }
            if (all == null) return false;
            for (int i = 0; i < all.Length; i++)
            {
                Drivetrain d = all[i];
                if (d == null || d.transform == null) continue;
                Transform root = d.transform.root;
                if (root == null || root == Car) continue;
                string key = CarKeyOf(root, d.transform);
                if (key == null) continue;
                if (Filter != "auto" && key != Filter) continue;
                if (Vector3.Distance(pp, root.position) < 3.5f) return true;
            }
            return false;
        }

        bool Bind(Transform root, Drivetrain d, PlayMakerFSM starter, string key)
        {
            try
            {
                FsmBool acc = starter.FsmVariables.GetFsmBool("ACC");
                FsmBool starting = starter.FsmVariables.GetFsmBool("Starting");
                FsmBool shut = starter.FsmVariables.GetFsmBool("ShutOff");
                if (acc == null || starting == null || shut == null) return false;

                Car = root;
                Drivetrain = d;
                Starter = starter;
                StartHelp = FindFsm(starter.gameObject, "StartHelp");
                CarKey = key;
                CarName = key == "corris" ? "CORRIS" : "SORBET";
                fAcc = acc;
                fStarting = starting;
                fShutOff = shut;
                fCharge = null;
                fBatteryCharge = null;
                fElectricsOk = null;
                electricsGo = null;

                if (key == "corris")
                {
                    Transform el = root.Find("Simulation/Systems/Electrics");
                    PlayMakerFSM e = el != null ? FindFsm(el.gameObject, "Electrics") : null;
                    if (e == null)
                    {
                        // запасной поиск FSM Electrics по всему корню машины
                        PlayMakerFSM[] fs = root.GetComponentsInChildren<PlayMakerFSM>(true);
                        for (int i = 0; i < fs.Length; i++)
                        {
                            if (fs[i] == null || fs[i].FsmName != "Electrics") continue;
                            try
                            {
                                if (fs[i].FsmVariables.GetFsmBool("ElectricsOK") != null &&
                                    fs[i].FsmVariables.GetFsmFloat("Charge") != null) { e = fs[i]; break; }
                            }
                            catch { }
                        }
                    }
                    if (e == null) return false;
                    fCharge = e.FsmVariables.GetFsmFloat("Charge");
                    fElectricsOk = e.FsmVariables.GetFsmBool("ElectricsOK");
                    electricsGo = e.gameObject;
                    // настоящий заряд АКБ: переменная Charge в Electrics пересчитывается только при включённом зажигании
                    try
                    {
                        FsmGameObject dbBatt = e.FsmVariables.GetFsmGameObject("db_Battery");
                        if (dbBatt != null && dbBatt.Value != null)
                        {
                            PlayMakerFSM data = FindFsm(dbBatt.Value, "Data");
                            if (data != null) fBatteryCharge = data.FsmVariables.GetFsmFloat("Charge");
                        }
                    }
                    catch { }
                }
                else
                {
                    Transform el = root.Find("Simulation/Electricity");
                    if (el != null)
                    {
                        PlayMakerFSM p = FindFsm(el.gameObject, "Power");
                        if (p != null) fCharge = p.FsmVariables.GetFsmFloat("Charge");
                    }
                }

                tank = null;
                FuelTank[] tanks = root.GetComponentsInChildren<FuelTank>(true);
                if (tanks != null && tanks.Length > 0) tank = tanks[0];
                if (tank == null) tank = root.GetComponentInChildren<FuelTank>();
                body = root.GetComponent<Rigidbody>();
                fPlayerControl = null;
                try { fPlayerControl = FsmVariables.GlobalVariables.GetFsmBool("PlayerCarControl"); } catch { }

                // датчики температуры: улица (глобальная AmbientTemperature) и двигатель
                fAmbientTemp = null;
                try { fAmbientTemp = FsmVariables.GlobalVariables.GetFsmFloat("AmbientTemperature"); } catch { }
                fEngineTemp = null;
                FsmFloat gTemp = null;
                try { gTemp = FsmVariables.GlobalVariables.GetFsmFloat("EngineTemp"); } catch { }
                if (key == "corris")
                {
                    // у Corris температура двигателя — глобальная EngineTemp (её читает Cooling/Electrics), запасной вариант — Cooling/CoolantTemp
                    fEngineTemp = gTemp;
                    if (fEngineTemp == null)
                    {
                        Transform co = root.Find("Simulation/Systems/Cooling");
                        if (co != null)
                        {
                            PlayMakerFSM cf = FindFsm(co.gameObject, "Cooling");
                            if (cf != null) fEngineTemp = cf.FsmVariables.GetFsmFloat("CoolantTemp");
                        }
                    }
                }
                else
                {
                    Transform es = root.Find("Simulation/Engine/EngineSim");
                    if (es == null) es = root.Find("Simulation/Engine");
                    if (es != null)
                    {
                        PlayMakerFSM[] efs = es.GetComponents<PlayMakerFSM>();
                        for (int i = 0; i < efs.Length && fEngineTemp == null; i++)
                        {
                            if (efs[i] == null) continue;
                            try
                            {
                                fEngineTemp = efs[i].FsmVariables.GetFsmFloat("OperatingTemp");
                                if (fEngineTemp == null) fEngineTemp = efs[i].FsmVariables.GetFsmFloat("EngineTemp");
                            }
                            catch { }
                        }
                    }
                    if (fEngineTemp == null) fEngineTemp = gTemp;
                }
                KeyLog.Write("bind " + CarName + ": starter=" + starter.FsmName + " state=" + starter.ActiveStateName +
                    " charge=" + (fCharge != null ? "fsm" : "нет") + (fBatteryCharge != null ? "+battery" : "") +
                    " electricsOK=" + (fElectricsOk != null) + " electricsGo=" + (electricsGo != null ? electricsGo.activeSelf.ToString() : "n/a") +
                    " | temp bind: ambient=" + (fAmbientTemp != null) + " engine=" + (fEngineTemp != null) + (fEngineTemp != null ? " (" + fEngineTemp.Name + ")" : ""));
                return true;
            }
            catch (Exception e)
            {
                KeyLog.Write("Bind error: " + e.Message);
                return false;
            }
        }

        static PlayMakerFSM FindFsm(GameObject go, string fsmName)
        {
            PlayMakerFSM[] fs = go.GetComponents<PlayMakerFSM>();
            for (int i = 0; i < fs.Length; i++)
            {
                if (fs[i] != null && fs[i].FsmName == fsmName) return fs[i];
            }
            return null;
        }

        static string PathOf(Transform t)
        {
            StringBuilder sb = new StringBuilder(t.name);
            while (t.parent != null) { t = t.parent; sb.Insert(0, t.name + "/"); }
            return sb.ToString();
        }

        /* ------------------------------ управление штатным FSM ------------------------------ */

        /// <summary>Повернуть ключ в ACC (питание включено, стартер ещё не крутит).</summary>
        public void TurnAcc()
        {
            if (!Ready) return;
            fShutOff.Value = false;
            fStarting.Value = false;
            fAcc.Value = true;
            // Corris: штатный замок зажигания в положении ACC включает GO с FSM Electrics
            if (electricsGo != null && !electricsGo.activeSelf) electricsGo.SetActive(true);
        }

        /// <summary>Повернуть ключ на старт: родной стартер начинает раскрутку.</summary>
        public void TurnStart()
        {
            if (!Ready) return;
            fStarting.Value = true;
        }

        /// <summary>Отпустить ключ из положения START (двигатель остаётся работать).</summary>
        public void ReleaseStart()
        {
            if (fStarting != null) fStarting.Value = false;
        }

        void PowerOffCorrisElectrics()
        {
            if (!IsCorris) return;
            // как штатный замок зажигания в положении OFF: ElectricsOK=false и GO Electrics выключается
            if (fElectricsOk != null) fElectricsOk.Value = false;
            if (electricsGo != null && electricsGo.activeSelf) electricsGo.SetActive(false);
        }

        /// <summary>Заглушить: OFF + ShutOff, как это делает штатный замок зажигания.</summary>
        public void StopEngineSequence()
        {
            if (!Ready) return;
            fStarting.Value = false;
            fAcc.Value = false;
            fShutOff.Value = true;
            PowerOffCorrisElectrics();
        }

        /// <summary>Сброс после остановки/отмены, когда FSM вернулся в Wait for start.</summary>
        public void ResetFlags()
        {
            if (!Ready) return;
            fStarting.Value = false;
            fAcc.Value = false;
            fShutOff.Value = false;
            PowerOffCorrisElectrics();
        }

        /// <summary>Аварийная отмена запуска (KEYUP + ACC off + ShutOff).</summary>
        public void CancelStart()
        {
            StopEngineSequence();
        }

        bool warmupHeld;
        FieldInfo engineVelField;

        /// <summary>
        /// Прогрев на 1500 об/мин: штатный StartHelp удерживает сцепление выжатым и передачу 1
        /// (машина стоит на месте), а обороты двигателя удерживаются на целевом значении.
        /// </summary>
        public void WarmupHold(bool on, float targetRpm)
        {
            if (StartHelp != null) StartHelp.enabled = on;
            warmupHeld = on;
            if (on) ForceWarmupRpm(targetRpm);
        }

        public void SetCanStall(bool v)
        {
            if (Drivetrain != null) Drivetrain.canStall = v;
        }

        /// <summary>Штатный ключ в замке зажигания машины (CarKeyMesh): показать/скрыть.</summary>
        public void SetKeyMesh(bool on)
        {
            if (Car == null) return;
            if (!keyMeshSearched)
            {
                keyMeshSearched = true;
                Transform[] all = Car.GetComponentsInChildren<Transform>(true);
                for (int i = 0; i < all.Length; i++)
                {
                    if (all[i] != null && all[i].name == "CarKeyMesh") { keyMesh = all[i].gameObject; break; }
                }
                if (keyMesh == null)
                {
                    GameObject g = GameObject.Find("CarKeyMesh");
                    if (g != null) keyMesh = g;
                }
                KeyLog.Write("CarKeyMesh " + (keyMesh != null ? "найден: " + PathOf(keyMesh.transform) : "НЕ НАЙДЕН"));
            }
            if (keyMesh != null && keyMesh.activeSelf != on) keyMesh.SetActive(on);
        }

        /// <summary>Удержать обороты двигателя на targetRpm (вызывается каждый LateUpdate).</summary>
        public void ForceWarmupRpm(float targetRpm)
        {
            if (Drivetrain == null) return;
            try
            {
                if (engineVelField == null)
                    engineVelField = typeof(Drivetrain).GetField("engineAngularVelo", BindingFlags.NonPublic | BindingFlags.Instance);
                if (engineVelField == null) return;
                engineVelField.SetValue(Drivetrain, targetRpm * Drivetrain.RPM2angularVelo);
                Drivetrain.rpm = targetRpm;
            }
            catch { }
        }
    }
}
