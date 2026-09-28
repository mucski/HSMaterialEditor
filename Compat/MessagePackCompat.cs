using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using UnityEngine;

// Stand-in for the MessagePack library upstream uses to turn its edit lists into byte[] blobs.
// Not wire-compatible with real MessagePack (HS1 has no existing Material Editor data to read):
// a small reflection-based binary format covering exactly the types those blobs contain -
// [MessagePackObject] classes with [Key] fields, primitives, strings, enums, nullables,
// Vector2/Color, byte[], List<T> and Dictionary<K,V>.

namespace MessagePack
{
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct)]
    public class MessagePackObjectAttribute : Attribute
    {
        public MessagePackObjectAttribute(bool keyAsPropertyName = false) { }
    }

    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
    public class KeyAttribute : Attribute
    {
        public string StringKey { get; private set; }
        public int IntKey { get; private set; }
        public KeyAttribute(string key) { StringKey = key; }
        public KeyAttribute(int key) { IntKey = key; StringKey = key.ToString(); }
    }

    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
    public class IgnoreMemberAttribute : Attribute { }

    public static class MessagePackSerializer
    {
        public static byte[] Serialize<T>(T obj)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                Write(w, obj, typeof(T));
                w.Flush();
                return ms.ToArray();
            }
        }

        public static T Deserialize<T>(byte[] data)
        {
            using (var ms = new MemoryStream(data))
            using (var r = new BinaryReader(ms))
                return (T)Read(r, typeof(T));
        }

        private static void Write(BinaryWriter w, object value, Type type)
        {
            Type nullable = Nullable.GetUnderlyingType(type);
            if (nullable != null || !type.IsValueType)
            {
                w.Write(value != null);
                if (value == null) return;
                if (nullable != null) type = nullable;
            }

            if (type == typeof(int)) w.Write((int)value);
            else if (type == typeof(float)) w.Write((float)value);
            else if (type == typeof(bool)) w.Write((bool)value);
            else if (type == typeof(string)) w.Write((string)value);
            else if (type == typeof(long)) w.Write((long)value);
            else if (type == typeof(double)) w.Write((double)value);
            else if (type.IsEnum) w.Write(Convert.ToInt32(value));
            else if (type == typeof(Vector2)) { var v = (Vector2)value; w.Write(v.x); w.Write(v.y); }
            else if (type == typeof(Color)) { var c = (Color)value; w.Write(c.r); w.Write(c.g); w.Write(c.b); w.Write(c.a); }
            else if (type == typeof(byte[])) { var b = (byte[])value; w.Write(b.Length); w.Write(b); }
            else if (IsGeneric(type, typeof(List<>)))
            {
                Type elem = type.GetGenericArguments()[0];
                var list = (IList)value;
                w.Write(list.Count);
                foreach (object o in list) Write(w, o, elem);
            }
            else if (IsGeneric(type, typeof(Dictionary<,>)))
            {
                Type[] args = type.GetGenericArguments();
                var dict = (IDictionary)value;
                w.Write(dict.Count);
                foreach (DictionaryEntry e in dict) { Write(w, e.Key, args[0]); Write(w, e.Value, args[1]); }
            }
            else
            {
                List<MemberInfo> members = KeyedMembers(type);
                w.Write(members.Count);
                foreach (MemberInfo m in members)
                {
                    w.Write(KeyOf(m));
                    Type mt = MemberType(m);
                    object mv = m is FieldInfo ? ((FieldInfo)m).GetValue(value) : ((PropertyInfo)m).GetValue(value, null);
                    // Length-prefixed so unknown keys from a future version can be skipped.
                    byte[] payload = SerializeMember(mv, mt);
                    w.Write(payload.Length);
                    w.Write(payload);
                }
            }
        }

        private static byte[] SerializeMember(object value, Type type)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                Write(w, value, type);
                w.Flush();
                return ms.ToArray();
            }
        }

        private static object Read(BinaryReader r, Type type)
        {
            Type nullable = Nullable.GetUnderlyingType(type);
            if (nullable != null || !type.IsValueType)
            {
                if (!r.ReadBoolean()) return null;
                if (nullable != null) type = nullable;
            }

            if (type == typeof(int)) return r.ReadInt32();
            if (type == typeof(float)) return r.ReadSingle();
            if (type == typeof(bool)) return r.ReadBoolean();
            if (type == typeof(string)) return r.ReadString();
            if (type == typeof(long)) return r.ReadInt64();
            if (type == typeof(double)) return r.ReadDouble();
            if (type.IsEnum) return Enum.ToObject(type, r.ReadInt32());
            if (type == typeof(Vector2)) return new Vector2(r.ReadSingle(), r.ReadSingle());
            if (type == typeof(Color)) return new Color(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            if (type == typeof(byte[])) return r.ReadBytes(r.ReadInt32());
            if (IsGeneric(type, typeof(List<>)))
            {
                Type elem = type.GetGenericArguments()[0];
                var list = (IList)Activator.CreateInstance(type);
                int n = r.ReadInt32();
                for (int i = 0; i < n; i++) list.Add(Read(r, elem));
                return list;
            }
            if (IsGeneric(type, typeof(Dictionary<,>)))
            {
                Type[] args = type.GetGenericArguments();
                var dict = (IDictionary)Activator.CreateInstance(type);
                int n = r.ReadInt32();
                for (int i = 0; i < n; i++)
                {
                    object k = Read(r, args[0]);
                    dict[k] = Read(r, args[1]);
                }
                return dict;
            }

            // Upstream's data classes only have parameterized constructors.
            object obj = FormatterServices.GetUninitializedObject(type);
            var byKey = new Dictionary<string, MemberInfo>();
            foreach (MemberInfo m in KeyedMembers(type)) byKey[KeyOf(m)] = m;
            int count = r.ReadInt32();
            for (int i = 0; i < count; i++)
            {
                string key = r.ReadString();
                byte[] payload = r.ReadBytes(r.ReadInt32());
                MemberInfo m;
                if (!byKey.TryGetValue(key, out m)) continue;
                object mv;
                using (var ms = new MemoryStream(payload))
                using (var mr = new BinaryReader(ms))
                    mv = Read(mr, MemberType(m));
                if (m is FieldInfo) ((FieldInfo)m).SetValue(obj, mv);
                else ((PropertyInfo)m).SetValue(obj, mv, null);
            }
            return obj;
        }

        private static bool IsGeneric(Type t, Type def)
        {
            return t.IsGenericType && t.GetGenericTypeDefinition() == def;
        }

        private static readonly Dictionary<Type, List<MemberInfo>> MemberCache = new Dictionary<Type, List<MemberInfo>>();

        private static List<MemberInfo> KeyedMembers(Type type)
        {
            List<MemberInfo> members;
            if (MemberCache.TryGetValue(type, out members)) return members;
            members = new List<MemberInfo>();
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            foreach (FieldInfo f in type.GetFields(flags))
                if (f.GetCustomAttributes(typeof(KeyAttribute), true).Length > 0) members.Add(f);
            foreach (PropertyInfo p in type.GetProperties(flags))
                if (p.GetCustomAttributes(typeof(KeyAttribute), true).Length > 0 && p.CanRead && p.CanWrite) members.Add(p);
            MemberCache[type] = members;
            return members;
        }

        private static string KeyOf(MemberInfo m)
        {
            return ((KeyAttribute)m.GetCustomAttributes(typeof(KeyAttribute), true)[0]).StringKey;
        }

        private static Type MemberType(MemberInfo m)
        {
            return m is FieldInfo ? ((FieldInfo)m).FieldType : ((PropertyInfo)m).PropertyType;
        }
    }
}
