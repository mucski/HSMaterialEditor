using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using IllusionPlugin;
using UnityEngine;

// Minimal stand-ins for the parts of BepInEx that upstream Material Editor uses, so the upstream
// source compiles for HS1's IPA loader nearly unchanged. Config values persist through IPA's
// ModPrefs (UserData\modprefs.ini, section [HSMaterialEditor]); logging goes to the shared
// opt-in plugin log.

namespace BepInEx
{
    public abstract class BaseUnityPlugin : MonoBehaviour
    {
        private BepInEx.Configuration.ConfigFile _config;
        private BepInEx.Logging.ManualLogSource _logger;

        protected BepInEx.Configuration.ConfigFile Config
        {
            get { return _config ?? (_config = new BepInEx.Configuration.ConfigFile("HSMaterialEditor")); }
        }

        protected BepInEx.Logging.ManualLogSource Logger
        {
            get { return _logger ?? (_logger = new BepInEx.Logging.ManualLogSource(GetType().Name)); }
        }
    }

    [AttributeUsage(AttributeTargets.Class)]
    public class BepInPlugin : Attribute
    {
        public BepInPlugin(string guid, string name, string version) { }
    }

    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
    public class BepInDependency : Attribute
    {
        public enum DependencyFlags { HardDependency = 1, SoftDependency = 2 }
        public BepInDependency(string guid) { }
        public BepInDependency(string guid, string version) { }
        public BepInDependency(string guid, DependencyFlags flags) { }
    }

    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
    public class BepInProcess : Attribute
    {
        public BepInProcess(string processName) { }
    }

    public static class Paths
    {
        // IPA runs with the game folder as the working directory.
        public static string GameRootPath { get { return Directory.GetCurrentDirectory(); } }
    }
}

namespace BepInEx.Bootstrap
{
    public static class Chainloader
    {
        public static readonly Dictionary<string, object> PluginInfos = new Dictionary<string, object>();

        // Upstream finds its controllers under BepInEx's manager object; here it's our own host.
        private static GameObject _managerObject;
        public static GameObject ManagerObject
        {
            get
            {
                if (_managerObject == null)
                {
                    _managerObject = new GameObject("HSMaterialEditor");
                    UnityEngine.Object.DontDestroyOnLoad(_managerObject);
                }
                return _managerObject;
            }
        }
    }
}

namespace BepInEx.Logging
{
    [Flags]
    public enum LogLevel { None = 0, Fatal = 1, Error = 2, Warning = 4, Message = 8, Info = 16, Debug = 32, All = 63 }

    public class ManualLogSource
    {
        private readonly string _name;
        public ManualLogSource(string name) { _name = name; }

        public void Log(LogLevel level, object data)
        {
            string text = "[" + _name + "] " + level + ": " + data;
            HSMaterialEditor.Log.Write(text);
            if ((level & (LogLevel.Error | LogLevel.Fatal)) != 0) Debug.LogError(text);
        }

        public void LogFatal(object data) { Log(LogLevel.Fatal, data); }
        public void LogError(object data) { Log(LogLevel.Error, data); }
        public void LogWarning(object data) { Log(LogLevel.Warning, data); }
        public void LogMessage(object data) { Log(LogLevel.Message, data); }
        public void LogInfo(object data) { Log(LogLevel.Info, data); }
        public void LogDebug(object data) { Log(LogLevel.Debug, data); }
    }
}

namespace BepInEx.Configuration
{
    public struct KeyboardShortcut
    {
        private static readonly KeyCode[] AllModifiers = { KeyCode.LeftControl, KeyCode.RightControl, KeyCode.LeftAlt, KeyCode.RightAlt, KeyCode.LeftShift, KeyCode.RightShift };

        public KeyCode MainKey { get; private set; }
        public KeyCode[] Modifiers { get; private set; }

        public KeyboardShortcut(KeyCode mainKey, params KeyCode[] modifiers) : this()
        {
            MainKey = mainKey;
            Modifiers = modifiers ?? new KeyCode[0];
        }

        // Like BepInEx: the main key went down this frame and exactly the listed modifiers are held.
        public bool IsDown() { return MainKey != KeyCode.None && Input.GetKeyDown(MainKey) && ModifiersMatch(); }
        public bool IsPressed() { return MainKey != KeyCode.None && Input.GetKey(MainKey) && ModifiersMatch(); }
        public bool IsUp() { return MainKey != KeyCode.None && Input.GetKeyUp(MainKey) && ModifiersMatch(); }

        private bool ModifiersMatch()
        {
            KeyCode[] mods = Modifiers ?? new KeyCode[0];
            foreach (KeyCode k in AllModifiers)
                if (Input.GetKey(k) != (Array.IndexOf(mods, k) >= 0)) return false;
            return true;
        }

        public override string ToString()
        {
            var parts = new List<string> { MainKey.ToString() };
            foreach (KeyCode k in Modifiers ?? new KeyCode[0]) parts.Add(k.ToString());
            return string.Join(" + ", parts.ToArray());
        }

        public static KeyboardShortcut Deserialize(string text)
        {
            try
            {
                string[] parts = text.Split(new[] { '+' }, StringSplitOptions.RemoveEmptyEntries);
                var keys = new List<KeyCode>();
                foreach (string p in parts) keys.Add((KeyCode)Enum.Parse(typeof(KeyCode), p.Trim()));
                if (keys.Count == 0) return new KeyboardShortcut(KeyCode.None);
                KeyCode main = keys[0];
                keys.RemoveAt(0);
                return new KeyboardShortcut(main, keys.ToArray());
            }
            catch
            {
                return new KeyboardShortcut(KeyCode.None);
            }
        }
    }

    public class ConfigDescription
    {
        public string Description { get; private set; }
        public AcceptableValueBase AcceptableValues { get; private set; }
        public object[] Tags { get; private set; }

        public ConfigDescription(string description, AcceptableValueBase acceptableValues = null, params object[] tags)
        {
            Description = description;
            AcceptableValues = acceptableValues;
            Tags = tags;
        }
    }

    public abstract class AcceptableValueBase
    {
        public abstract object Clamp(object value);
    }

    public class AcceptableValueRange<T> : AcceptableValueBase where T : IComparable
    {
        public T MinValue { get; private set; }
        public T MaxValue { get; private set; }
        public AcceptableValueRange(T minValue, T maxValue) { MinValue = minValue; MaxValue = maxValue; }

        public override object Clamp(object value)
        {
            T v = (T)value;
            if (v.CompareTo(MinValue) < 0) return MinValue;
            if (v.CompareTo(MaxValue) > 0) return MaxValue;
            return v;
        }
    }

    public class AcceptableValueList<T> : AcceptableValueBase where T : IEquatable<T>
    {
        public T[] AcceptableValues { get; private set; }
        public AcceptableValueList(params T[] acceptableValues) { AcceptableValues = acceptableValues; }
        public override object Clamp(object value) { return value; }
    }

    public abstract class ConfigEntryBase
    {
        public event EventHandler SettingChanged;
        protected void OnSettingChanged() { if (SettingChanged != null) SettingChanged(this, EventArgs.Empty); }
    }

    public class ConfigEntry<T> : ConfigEntryBase
    {
        private readonly string _section;
        private readonly string _key;
        private readonly AcceptableValueBase _range;
        private T _value;

        public T DefaultValue { get; private set; }

        internal ConfigEntry(string section, string key, T defaultValue, AcceptableValueBase range)
        {
            _section = section;
            _key = key;
            _range = range;
            DefaultValue = defaultValue;
            _value = Load(defaultValue);
        }

        public T Value
        {
            get { return _value; }
            set
            {
                T v = _range != null ? (T)_range.Clamp(value) : value;
                if (typeof(T) != typeof(KeyboardShortcut) && Equals(v, _value)) return;
                _value = v;
                ModPrefs.SetString(_section, _key, ToText(v));
                OnSettingChanged();
            }
        }

        private T Load(T defaultValue)
        {
            string text = ModPrefs.GetString(_section, _key, ToText(defaultValue), true);
            try
            {
                if (typeof(T) == typeof(string)) return (T)(object)text;
                if (typeof(T) == typeof(KeyboardShortcut)) return (T)(object)KeyboardShortcut.Deserialize(text);
                if (typeof(T).IsEnum) return (T)Enum.Parse(typeof(T), text);
                return (T)Convert.ChangeType(text, typeof(T), CultureInfo.InvariantCulture);
            }
            catch
            {
                return defaultValue;
            }
        }

        private static string ToText(T v)
        {
            return v == null ? "" : Convert.ToString(v, CultureInfo.InvariantCulture);
        }
    }

    public class ConfigFile
    {
        private readonly string _prefix;
        public ConfigFile(string prefix) { _prefix = prefix; }

        public ConfigEntry<T> Bind<T>(string section, string key, T defaultValue, ConfigDescription configDescription = null)
        {
            return new ConfigEntry<T>(_prefix, section + "." + key, defaultValue,
                configDescription != null ? configDescription.AcceptableValues : null);
        }

        public ConfigEntry<T> Bind<T>(string section, string key, T defaultValue, string description)
        {
            return Bind(section, key, defaultValue, new ConfigDescription(description));
        }
    }
}
