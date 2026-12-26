using System;
using System.Reflection;
using System.Text;
using UnityEngine;
using HutongGames.PlayMaker;

namespace MwcSorbetKey
{
    /// <summary>
    /// Связь с машиной Sorbet. Никаких дальностей и телепортов:
    /// находим корень Sorbet в сцене и управляем его штатными PlayMaker-автоматами
    /// (STARTERxSorbet/Starter и Electricity/Power).
    /// </summary>
    public class SorbetLink
    {
        public Transform Car;
        public Drivetrain Drivetrain;
        public PlayMakerFSM Starter;
        public PlayMakerFSM StartHelp;

        FsmBool fAcc;
        FsmBool fStarting;
        FsmBool fShutOff;
        FsmFloat fCharge;
        FsmBool fPlayerControl;
        FsmFloat fAmbientTemp;
        FsmFloat fEngineTemp;
        FuelTank tank;
        Rigidbody body;
        float nextFindTime;
        bool announced;
        GameObject keyMesh;
        bool keyMeshSearched;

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

        public float Charge
        {
            get { return fCharge != null ? fCharge.Value : 100f; }
        }

        /// <summary>Температура улицы, °C (глобальная переменная AmbientTemperature).</summary>
        public float AmbientTemperature
        {
            get { return fAmbientTemp != null ? fAmbientTemp.Value : float.NaN; }
        }

        /// <summary>Температура двигателя Сорбета, °C (EngineSim/OperatingTemp, запасной вариант — глобальная EngineTemp).</summary>
        public float EngineTemperature
        {
            get { return fEngineTemp != null ? fEngineTemp.Value : float.NaN; }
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

        public void TickFind()
        {
            if (Ready) return;
            if (Car != null && !Car.gameObject.activeInHierarchy) { Clear(); }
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
            fAcc = null;
            fStarting = null;
            fShutOff = null;
            fCharge = null;
            fPlayerControl = null;
            fAmbientTemp = null;
            fEngineTemp = null;
            tank = null;
            body = null;
            keyMesh = null;
            keyMeshSearched = false;
        }

        public bool Find()
        {
            if (Ready) return true;
            Drivetrain[] all;
            try { all = Resources.FindObjectsOfTypeAll<Drivetrain>(); }
            catch { all = null; }
            if (all == null) return false;

            for (int i = 0; i < all.Length; i++)
            {
                Drivetrain d = all[i];
                if (d == null) continue;
                Transform dt = d.transform;
                if (dt == null) continue;
                Transform root = dt.root;
                if (root == null) continue;
                string rn = root.name.ToUpperInvariant();
                string path = PathOf(dt).ToUpperInvariant();
                if (!rn.Contains("SORBET") && !path.Contains("SORBET")) continue;

                Transform st = root.Find("Simulation/STARTERxSorbet");
                if (st == null) st = dt.Find("Simulation/STARTERxSorbet");
                if (st == null) continue;
                PlayMakerFSM starter = FindFsm(st.gameObject, "Starter");
                if (starter == null) continue;
                if (!Bind(root, d, starter)) continue;
                if (!announced)
                {
                    announced = true;
                    KeyLog.Write("Sorbet найден: " + root.name + " (Drivetrain + Starter FSM)");
                }
                return true;
            }
            return false;
        }

        bool Bind(Transform root, Drivetrain d, PlayMakerFSM starter)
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
                fAcc = acc;
                fStarting = starting;
                fShutOff = shut;

                fCharge = null;
                Transform el = root.Find("Simulation/Electricity");
                if (el != null)
                {
                    PlayMakerFSM p = FindFsm(el.gameObject, "Power");
                    if (p != null) fCharge = p.FsmVariables.GetFsmFloat("Charge");
                }
                tank = null;
                FuelTank[] tanks = root.GetComponentsInChildren<FuelTank>(true);
                if (tanks != null && tanks.Length > 0) tank = tanks[0];
                if (tank == null) tank = root.GetComponentInChildren<FuelTank>();
                body = root.GetComponent<Rigidbody>();
                fPlayerControl = null;
                try { fPlayerControl = FsmVariables.GlobalVariables.GetFsmBool("PlayerCarControl"); } catch { }

                // датчики температуры: улица (глобальная AmbientTemperature) и двигатель Сорбета
                fAmbientTemp = null;
                try { fAmbientTemp = FsmVariables.GlobalVariables.GetFsmFloat("AmbientTemperature"); } catch { }
                fEngineTemp = null;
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
                if (fEngineTemp == null)
                {
                    try { fEngineTemp = FsmVariables.GlobalVariables.GetFsmFloat("EngineTemp"); } catch { }
                }
                KeyLog.Write("temp bind: ambient=" + (fAmbientTemp != null) + " engine=" + (fEngineTemp != null) + (fEngineTemp != null ? " (" + fEngineTemp.Name + ")" : ""));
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

        /// <summary>Заглушить: OFF + ShutOff, как это делает штатный замок зажигания.</summary>
        public void StopEngineSequence()
        {
            if (!Ready) return;
            fStarting.Value = false;
            fAcc.Value = false;
            fShutOff.Value = true;
        }

        /// <summary>Сброс после остановки/отмены, когда FSM вернулся в Wait for start.</summary>
        public void ResetFlags()
        {
            if (!Ready) return;
            fStarting.Value = false;
            fAcc.Value = false;
            fShutOff.Value = false;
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

        /// <summary>Штатный ключ в замке зажигания Сорбета (CarKeyMesh): показать/скрыть.</summary>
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
