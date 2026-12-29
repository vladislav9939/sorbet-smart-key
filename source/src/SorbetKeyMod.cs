using MSCLoader;
using UnityEngine;

namespace MwcSorbetKey
{
    /// <summary>
    /// Sorbet Smart Key — брелок с экраном для Sorbet и Corris Rivett (без руки и без HUD).
    /// Клавиши регистрируются в MSCLoader и переназначаются в игре:
    /// Настройки MSCLoader → Mod Settings → Sorbet Smart Key.
    /// </summary>
    public class SorbetKeyMod : Mod
    {
        public override string ID { get { return "MwcSorbetKey"; } }
        public override string Name { get { return "Sorbet Smart Key"; } }
        public override string Author { get { return "Vlad"; } }
        public override string Version { get { return "1.3.2"; } }
        public override string Description { get { return "Брелок с экраном для Sorbet и Corris Rivett: автозапуск с любой точки карты, обороты 1500 без таймера, подогрев двигателя (Webasto), переключение машины, сигналка StarLine. Клавиши настраиваются в Mod Settings."; } }
        public override Game SupportedGames { get { return Game.MyWinterCar; } }

        public static SettingsKeybind KeyFob;
        public static SettingsKeybind KeyRpm;
        public static SettingsKeybind KeyStart;
        public static SettingsKeybind KeyFind;
        public static SettingsKeybind KeyCar;
        public static SettingsKeybind KeyHeat;

        public override void ModSetup()
        {
            SetupFunction(Setup.OnLoad, OnLoad);
            SetupFunction(Setup.ModSettings, ModSettings);
        }

        void OnLoad()
        {
            KeyCore.Init();
        }

        void ModSettings()
        {
            KeyFob = Keybind.Add("keyFob4", "Достать / убрать брелок", KeyCode.F4);
            KeyRpm = Keybind.Add("rpm4", "Обороты 1500: поднять / опустить", KeyCode.F5);
            KeyStart = Keybind.Add("start4", "Автозапуск (удержание — заглушить)", KeyCode.F6);
            KeyFind = Keybind.Add("find4", "Найти машину (сигналка + аварийка)", KeyCode.F7);
            KeyCar = Keybind.Add("car4", "Переключить машину (Sorbet / Corris)", KeyCode.F8);
            KeyHeat = Keybind.Add("heat4", "Подогрев двигателя (Webasto): вкл / выкл", KeyCode.F9);
        }

        /* ------------------------------ чтение клавиш (с запасными значениями) ------------------------------ */

        public static bool KeyFobDown()
        {
            return KeyFob != null ? KeyFob.GetKeybindDown() : Input.GetKeyDown(KeyCode.F4);
        }

        public static bool KeyRpmDown()
        {
            return KeyRpm != null ? KeyRpm.GetKeybindDown() : Input.GetKeyDown(KeyCode.F5);
        }

        public static bool KeyStartDown()
        {
            return KeyStart != null ? KeyStart.GetKeybindDown() : Input.GetKeyDown(KeyCode.F6);
        }

        public static bool KeyStartHeld()
        {
            return KeyStart != null ? KeyStart.GetKeybind() : Input.GetKey(KeyCode.F6);
        }

        public static bool KeyFindDown()
        {
            return KeyFind != null ? KeyFind.GetKeybindDown() : Input.GetKeyDown(KeyCode.F7);
        }

        public static bool KeyCarDown()
        {
            return KeyCar != null ? KeyCar.GetKeybindDown() : Input.GetKeyDown(KeyCode.F8);
        }

        public static string KeyCarName()
        {
            return ShortName(KeyCar != null ? KeyCar.GetKeyValue : KeyCode.F8);
        }

        public static bool KeyHeatDown()
        {
            return KeyHeat != null ? KeyHeat.GetKeybindDown() : Input.GetKeyDown(KeyCode.F9);
        }

        public static string KeyHeatName()
        {
            return ShortName(KeyHeat != null ? KeyHeat.GetKeyValue : KeyCode.F9);
        }

        public static string KeyFobName()
        {
            return ShortName(KeyFob != null ? KeyFob.GetKeyValue : KeyCode.F4);
        }

        public static string KeyStartName()
        {
            return ShortName(KeyStart != null ? KeyStart.GetKeyValue : KeyCode.F6);
        }

        public static string KeyRpmName()
        {
            return ShortName(KeyRpm != null ? KeyRpm.GetKeyValue : KeyCode.F5);
        }

        public static string KeyFindName()
        {
            return ShortName(KeyFind != null ? KeyFind.GetKeyValue : KeyCode.F7);
        }

        static string ShortName(KeyCode k)
        {
            string s = k.ToString().ToUpperInvariant();
            if (s.Length > 8) s = s.Substring(0, 8);
            return s;
        }
    }
}
