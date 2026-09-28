using System;
using System.IO;

namespace HSMaterialEditor
{
    // Opt-in debug logging: nothing is written unless Plugins/Logs/enabled.txt exists. Lines go to
    // Plugins/Logs/HSPlugins.debug.log, prefixed with the plugin name.
    internal static class Log
    {
        private const string PluginName = "HSMaterialEditor";
        private const string LogDir = "Plugins/Logs";
        private const string LogPath = LogDir + "/HSPlugins.debug.log";
        private const string EnabledMarker = LogDir + "/enabled.txt";

        public static void Write(string message)
        {
            try
            {
                if (!File.Exists(EnabledMarker)) return;
                Directory.CreateDirectory(LogDir);
                File.AppendAllText(LogPath, DateTime.Now.ToString("HH:mm:ss.fff") + "  [" + PluginName + "]  " + message + Environment.NewLine);
            }
            catch { }
        }
    }
}
