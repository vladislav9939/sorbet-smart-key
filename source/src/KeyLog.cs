using System;
using System.IO;
using System.Text;
using UnityEngine;

namespace MwcSorbetKey
{
    /// <summary>Небольшой лог мода рядом с конфигом (удобно для диагностики).</summary>
    public static class KeyLog
    {
        public static string PathFile()
        {
            return Path.Combine(KeyConfig.ConfigDir(), "MwcSorbetKey.log");
        }

        public static void Clear()
        {
            try
            {
                Directory.CreateDirectory(KeyConfig.ConfigDir());
                File.WriteAllText(PathFile(), "", Encoding.UTF8);
            }
            catch { }
        }

        public static void Write(string msg)
        {
            try
            {
                File.AppendAllText(PathFile(), DateTime.Now.ToString("HH:mm:ss.fff") + " " + msg + "\n", Encoding.UTF8);
            }
            catch { }
            Debug.Log("[MwcSorbetKey] " + msg);
        }
    }
}
