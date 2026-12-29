using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace MwcSorbetKey
{
    /// <summary>
    /// Конфиг мода: Documents\My Winter Car\Mods\Config\MwcSorbetKey.json
    /// Управление — только мышью: ПКМ достать/убрать брелок, ЛКМ по кнопкам FIND/RPM/START.
    /// </summary>
    public class KeyConfig
    {
        // машина, к которой привязан брелок: auto — ближайшая/та, за рулём которой сидите; sorbet | corris — конкретная
        public string car = "auto";

        // автозапуск
        public float holdToStop = 0.65f;        // удержание клавиши «Автозапуск» для остановки
        public float startTimeout = 10f;        // максимум секунд работы стартера за попытку
        public int maxAttempts = 3;
        public float retryPause = 1.0f;

        // повышенные обороты (кнопка RPM, без таймера)
        public int highRpm = 1500;

        // подогрев двигателя без запуска (Webasto): целевая температура и скорость нагрева, °C/с
        public float heaterTargetTemp = 60f;
        public float heaterRate = 0.5f;

        // автоматические режимы (по умолчанию выключены)
        public float autoStopMinutes = 0f;      // 0 = не глушить по таймеру
        public bool autoStartOnSeat = false;
        public bool autoStartOnApproach = false;
        public float approachRange = 2.5f;

        // звук и внешний вид
        public bool sound = true;
        public float volume = 0.7f;
        public string ledColor = "green";       // green | ice | red

        // положение брелока в кадре (калибровка Numpad при debug=true)
        public float fobPosX = 0.158f;
        public float fobPosY = -0.142f;
        public float fobPosZ = 0.35f;
        public float fobRotX = 5f;
        public float fobRotY = -18f;
        public float fobRotZ = -10f;
        public float fobScale = 1.06f;

        public bool debug = false;

        public static string ConfigDir()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "My Winter Car\\Mods\\Config");
        }

        public static string ConfigPath()
        {
            return Path.Combine(ConfigDir(), "MwcSorbetKey.json");
        }

        public static KeyConfig Load()
        {
            KeyConfig c = new KeyConfig();
            try
            {
                string p = ConfigPath();
                if (File.Exists(p))
                {
                    Dictionary<string, object> d = KeyJson.AsObject(KeyJson.Parse(File.ReadAllText(p, Encoding.UTF8)));
                    if (d != null)
                    {
                        c.car = KeyJson.Str(d, "car", c.car).Trim().ToLowerInvariant();
                        c.holdToStop = KeyJson.Num(d, "holdToStop", c.holdToStop);
                        c.startTimeout = KeyJson.Num(d, "startTimeout", c.startTimeout);
                        c.maxAttempts = KeyJson.Int(d, "maxAttempts", c.maxAttempts);
                        c.retryPause = KeyJson.Num(d, "retryPause", c.retryPause);
                        c.highRpm = KeyJson.Int(d, "highRpm", c.highRpm);
                        c.heaterTargetTemp = KeyJson.Num(d, "heaterTargetTemp", c.heaterTargetTemp);
                        c.heaterRate = KeyJson.Num(d, "heaterRate", c.heaterRate);
                        c.autoStopMinutes = KeyJson.Num(d, "autoStopMinutes", c.autoStopMinutes);
                        c.autoStartOnSeat = KeyJson.Bool(d, "autoStartOnSeat", c.autoStartOnSeat);
                        c.autoStartOnApproach = KeyJson.Bool(d, "autoStartOnApproach", c.autoStartOnApproach);
                        c.approachRange = KeyJson.Num(d, "approachRange", c.approachRange);
                        c.sound = KeyJson.Bool(d, "sound", c.sound);
                        c.volume = KeyJson.Num(d, "volume", c.volume);
                        c.ledColor = KeyJson.Str(d, "ledColor", c.ledColor);
                        c.fobPosX = KeyJson.Num(d, "fobPosX", c.fobPosX);
                        c.fobPosY = KeyJson.Num(d, "fobPosY", c.fobPosY);
                        c.fobPosZ = KeyJson.Num(d, "fobPosZ", c.fobPosZ);
                        c.fobRotX = KeyJson.Num(d, "fobRotX", c.fobRotX);
                        c.fobRotY = KeyJson.Num(d, "fobRotY", c.fobRotY);
                        c.fobRotZ = KeyJson.Num(d, "fobRotZ", c.fobRotZ);
                        c.fobScale = KeyJson.Num(d, "fobScale", c.fobScale);
                        c.debug = KeyJson.Bool(d, "debug", c.debug);
                    }
                }
                else
                {
                    c.Save();
                }
            }
            catch (Exception e)
            {
                Debug.Log("[MwcSorbetKey] config load error: " + e.Message);
            }
            c.Validate();
            c.Save();
            return c;
        }

        public void Validate()
        {
            if (car == "сорбет") car = "sorbet";       // на случай кириллицы в конфиге
            if (car == "коррис" || car == "corris rivett") car = "corris";
            if (car != "sorbet" && car != "corris") car = "auto";
            if (holdToStop < 0.25f) holdToStop = 0.25f;
            if (holdToStop > 3f) holdToStop = 3f;
            if (startTimeout < 4f) startTimeout = 4f;
            if (startTimeout > 35f) startTimeout = 35f;
            if (maxAttempts < 1) maxAttempts = 1;
            if (maxAttempts > 6) maxAttempts = 6;
            if (retryPause < 0.3f) retryPause = 0.3f;
            if (retryPause > 3f) retryPause = 3f;
            if (highRpm < 800) highRpm = 800;
            if (highRpm > 3500) highRpm = 3500;
            if (heaterTargetTemp < 20f) heaterTargetTemp = 20f;
            if (heaterTargetTemp > 95f) heaterTargetTemp = 95f;
            if (heaterRate < 0.05f) heaterRate = 0.05f;
            if (heaterRate > 5f) heaterRate = 5f;
            if (autoStopMinutes < 0f) autoStopMinutes = 0f;
            if (approachRange < 1f) approachRange = 1f;
            if (volume < 0f) volume = 0f;
            if (volume > 1f) volume = 1f;
            if (fobScale < 0.3f) fobScale = 0.3f;
            if (fobScale > 2.5f) fobScale = 2.5f;
            if (ledColor != "ice" && ledColor != "red") ledColor = "green";
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(ConfigDir());
                StringBuilder sb = new StringBuilder();
                sb.Append("{\n");
                sb.Append("  \"car\": \"").Append(KeyJson.Esc(car)).Append("\",\n");
                sb.Append("  \"holdToStop\": ").Append(KeyJson.F(holdToStop)).Append(",\n");
                sb.Append("  \"startTimeout\": ").Append(KeyJson.F(startTimeout)).Append(",\n");
                sb.Append("  \"maxAttempts\": ").Append(maxAttempts).Append(",\n");
                sb.Append("  \"retryPause\": ").Append(KeyJson.F(retryPause)).Append(",\n");
                sb.Append("  \"highRpm\": ").Append(highRpm).Append(",\n");
                sb.Append("  \"heaterTargetTemp\": ").Append(KeyJson.F(heaterTargetTemp)).Append(",\n");
                sb.Append("  \"heaterRate\": ").Append(KeyJson.F(heaterRate)).Append(",\n");
                sb.Append("  \"autoStopMinutes\": ").Append(KeyJson.F(autoStopMinutes)).Append(",\n");
                sb.Append("  \"autoStartOnSeat\": ").Append(autoStartOnSeat ? "true" : "false").Append(",\n");
                sb.Append("  \"autoStartOnApproach\": ").Append(autoStartOnApproach ? "true" : "false").Append(",\n");
                sb.Append("  \"approachRange\": ").Append(KeyJson.F(approachRange)).Append(",\n");
                sb.Append("  \"sound\": ").Append(sound ? "true" : "false").Append(",\n");
                sb.Append("  \"volume\": ").Append(KeyJson.F(volume)).Append(",\n");
                sb.Append("  \"ledColor\": \"").Append(KeyJson.Esc(ledColor)).Append("\",\n");
                sb.Append("  \"fobPosX\": ").Append(KeyJson.F(fobPosX)).Append(",\n");
                sb.Append("  \"fobPosY\": ").Append(KeyJson.F(fobPosY)).Append(",\n");
                sb.Append("  \"fobPosZ\": ").Append(KeyJson.F(fobPosZ)).Append(",\n");
                sb.Append("  \"fobRotX\": ").Append(KeyJson.F(fobRotX)).Append(",\n");
                sb.Append("  \"fobRotY\": ").Append(KeyJson.F(fobRotY)).Append(",\n");
                sb.Append("  \"fobRotZ\": ").Append(KeyJson.F(fobRotZ)).Append(",\n");
                sb.Append("  \"fobScale\": ").Append(KeyJson.F(fobScale)).Append(",\n");
                sb.Append("  \"debug\": ").Append(debug ? "true" : "false").Append("\n");
                sb.Append("}\n");
                File.WriteAllText(ConfigPath(), sb.ToString(), new UTF8Encoding(false));
            }
            catch (Exception e)
            {
                Debug.Log("[MwcSorbetKey] config save error: " + e.Message);
            }
        }
    }
}
