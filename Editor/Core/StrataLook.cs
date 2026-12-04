using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEditor;
using UnityEngine;

namespace Strata
{
    public enum StrataSideShape { Flat = 0, Rocks = 1 }

    public sealed class StrataLook
    {
        public const string Key = "Strata Look";

        public bool engineered;
        public bool rocks;
        public bool smooth = true;
        public float wander = 0.6f, size = 1.2f, jut = 0.25f, erosion = 0.5f, moss = 0.4f;

        public bool Rocky => !engineered && rocks;

        public static StrataLook Of(StrataMaterial m)
        {
            var v = m ? StrataExtra.Get(m.extras, Key) : null;
            return v != null ? Parse(v) : new StrataLook();
        }

        public static void Edit(StrataMaterial m, Action<StrataLook> change)
        {
            var look = Of(m);
            change(look);
            StrataExtra.Set(m.extras, Key, look.ToString());
            EditorUtility.SetDirty(m);
        }

        public static StrataLook Read(SerializedObject so)
        {
            var e = Entry(so, false);
            return e != null ? Parse(e.stringValue) : Of(so.targetObject as StrataMaterial);
        }

        public static void Write(SerializedObject so, StrataLook look) => Entry(so, true).stringValue = look.ToString();

        static SerializedProperty Entry(SerializedObject so, bool add)
        {
            var list = so.FindProperty("extras");
            for (int i = 0; i < list.arraySize; i++)
            {
                var e = list.GetArrayElementAtIndex(i);
                if (e.FindPropertyRelative("key").stringValue == Key) return e.FindPropertyRelative("value");
            }
            if (!add) return null;
            list.InsertArrayElementAtIndex(list.arraySize);
            var n = list.GetArrayElementAtIndex(list.arraySize - 1);
            n.FindPropertyRelative("key").stringValue = Key;
            return n.FindPropertyRelative("value");
        }

        public static float Texels(StrataTileSet ts)
        {
            var v = ts ? StrataExtra.Get(ts.extras, Key) : null;
            foreach (var (k, x) in Pairs(v))
                if (k == "texels" && int.TryParse(x, out var n) && n > 0) return n;
            return 16f;
        }

        public static void SetTexels(StrataTileSet ts, int texels)
        {
            StrataExtra.Set(ts.extras, Key, "texels=" + Mathf.Max(1, texels));
            EditorUtility.SetDirty(ts);
        }

        public bool Same(StrataLook o) => engineered == o.engineered && rocks == o.rocks && smooth == o.smooth && wander == o.wander && size == o.size && jut == o.jut && erosion == o.erosion && moss == o.moss;

        static string F(float v) => v.ToString("G9", CultureInfo.InvariantCulture);

        public override string ToString() =>
            $"engineered={(engineered ? 1 : 0)};shape={(rocks ? 1 : 0)};smooth={(smooth ? 1 : 0)};wander={F(wander)};size={F(size)};jut={F(jut)};erosion={F(erosion)};moss={F(moss)}";

        public static StrataLook Parse(string s)
        {
            var l = new StrataLook();
            foreach (var (k, v) in Pairs(s))
            {
                switch (k)
                {
                    case "engineered": l.engineered = v == "1"; break;
                    case "shape": l.rocks = v == "1"; break;
                    case "smooth": l.smooth = v == "1"; break;
                    case "wander": l.wander = Num(v, l.wander); break;
                    case "size": l.size = Num(v, l.size); break;
                    case "jut": l.jut = Num(v, l.jut); break;
                    case "erosion": l.erosion = Num(v, l.erosion); break;
                    case "moss": l.moss = Num(v, l.moss); break;
                }
            }
            return l;
        }

        static IEnumerable<(string, string)> Pairs(string s)
        {
            foreach (var part in (s ?? "").Split(';'))
            {
                int eq = part.IndexOf('=');
                if (eq > 0) yield return (part.Substring(0, eq).Trim(), part.Substring(eq + 1).Trim());
            }
        }

        static float Num(string v, float fallback) => float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f : fallback;
    }
}
