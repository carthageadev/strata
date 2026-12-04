using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Strata
{
    public abstract class StrataPlug
    {
        static StrataPlug[] all;

        static IStrataTab[] tabs;

        public static IReadOnlyList<IStrataTab> Tabs => tabs ??= All.SelectMany(p => p.ExtraTabs).ToArray();

        public static IStrataTab TabFor(string id)
        {
            foreach (var t in Tabs) if (t.Id == id) return t;
            return null;
        }

        static IStrataBrush[] brushes;

        public static IReadOnlyList<IStrataBrush> Brushes => brushes ??= All.SelectMany(p => p.ExtraBrushes).ToArray();

        public static IStrataBrush BrushFor(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            foreach (var b in Brushes) if (b.Id == id) return b;
            return null;
        }

        public static StrataPlug[] All => all ??= TypeCache.GetTypesDerivedFrom<StrataPlug>()
            .Where(t => !t.IsAbstract && t.GetConstructor(Type.EmptyTypes) != null)
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .Select(t => (StrataPlug)Activator.CreateInstance(t)).ToArray();

        public static bool Multi => All.Any(p => p.MultiTerrain);

        public static IStrataWallShape ShapeFor(StrataTerrain t)
        {
            foreach (var p in All) { var s = p.WallShape(t); if (s != null) return s; }
            return null;
        }

        public static StrataMap BorderOf(StrataTerrain t)
        {
            foreach (var p in All) { var b = p.Border(t); if (b != null) return b; }
            return null;
        }

        public static bool OwnsShader(Shader s) => s && All.Any(p => p.Owns(s));

        public static string SignatureFor(StrataTileSet ts) => string.Join("|", All.Where(p => p.Shapes(ts)).Select(p => p.Key ?? p.GetType().FullName));

        public static bool Needs(StrataMaterial m)
        {
            if (!m || m.extras == null) return false;
            foreach (var e in m.extras)
                if (!string.IsNullOrEmpty(e.key) && !All.Any(p => p.Key == e.key)) return true;
            return false;
        }

        public static List<string> Absent(StrataTileSet ts)
        {
            var keys = new SortedSet<string>(StringComparer.Ordinal);
            void Add(List<StrataExtra> list) { if (list != null) foreach (var e in list) if (!string.IsNullOrEmpty(e.key)) keys.Add(e.key); }
            if (!ts) return new List<string>();
            Add(ts.extras);
            foreach (var m in ts.tops.Concat(ts.sides).Concat(ts.edges)) if (m) Add(m.extras);
            foreach (var st in ts.stairs) if (st) for (int k = 0; k < st.Parts; k++) if (st.Part(k)) Add(st.Part(k).extras);
            foreach (var p in All) if (p.Key != null) keys.Remove(p.Key);
            return keys.ToList();
        }

        public virtual string Key => null;
        public virtual bool Shapes(StrataTileSet ts) => true;

        public virtual IEnumerable<IStrataBrush> ExtraBrushes => Enumerable.Empty<IStrataBrush>();
        public virtual IEnumerable<IStrataTab> ExtraTabs => Enumerable.Empty<IStrataTab>();

        public virtual bool ShipsCore => false;
        public virtual bool MultiTerrain => false;
        public virtual void Joined(StrataTerrain t) { }
        public virtual void Rearranged() { }
        public virtual StrataMap Border(StrataTerrain t) => null;
        public virtual void Edited(StrataTerrain t, int x0, int z0, int x1, int z1) { }

        public virtual IStrataWallShape WallShape(StrataTerrain t) => null;
        public virtual void Configure(StrataTerrain t) { }
        public virtual void Apply(StrataTileSet ts, Material ground, Material walls) { }
        public virtual void EdgeTable(StrataTileSet ts, Color[] px, List<StrataMaterial> wallSlots, List<StrataMaterial> topSlots) { }
        public virtual float StairScale(StrataTileSet ts) => 1f;
        public virtual bool Owns(Shader s) => false;

        public virtual void Created(StrataMaterial m, StrataMaterial like, string name, StrataTileSet.Role role, bool stair) { }
        public virtual void SetSettings(StrataTileSet ts, Action changed) { }
        public virtual void MaterialHeader(StrataMaterial m, SerializedObject so) { }
        public virtual bool StraightBorders(StrataMaterial m, SerializedObject so) => false;
        public virtual void MaterialSettings(StrataMaterial m, SerializedObject so, StrataTileSet library, bool all) { }
    }

    public interface IStrataTab
    {
        string Id { get; }
        string Label { get; }
        void Draw(float width, float height);
    }

    public interface IStrataBrush
    {
        string Id { get; }
        string Label { get; }
        string Tooltip { get; }
        Texture2D Icon { get; }
        VisualElement Panel(Action rebuild);
        void SceneGUI(SceneView view);
        void Activated();
        void Deactivated();
    }

    public interface IStrataWallShape
    {
        int Reach { get; }
        bool Claims(StrataMap m, Wall w);
        bool ClaimsStyle(int style);
        void Build(StrataMap m, Wall w, double pivotX, double pivotZ, float codeA, MeshData into, List<int> tris);
    }

    [Serializable]
    public struct StrataExtra
    {
        public string key;
        public string value;

        public static string Get(List<StrataExtra> list, string key)
        {
            if (list == null) return null;
            foreach (var e in list) if (e.key == key) return e.value;
            return null;
        }

        public static void Set(List<StrataExtra> list, string key, string value)
        {
            int k = list.FindIndex(e => e.key == key);
            if (value == null) { if (k >= 0) list.RemoveAt(k); return; }
            if (k >= 0) list[k] = new StrataExtra { key = key, value = value };
            else list.Add(new StrataExtra { key = key, value = value });
        }
    }
}
