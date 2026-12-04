using System;
using System.Collections.Generic;
using Strata.Formats;
using UnityEditor;
using UnityEngine;

namespace Strata
{
    public sealed class StrataLookPlug : StrataPlug
    {
        public override string Key => StrataLook.Key;

        public override bool Shapes(StrataTileSet ts)
        {
            if (StrataExtra.Get(ts.extras, Key) != null) return true;
            foreach (var list in new[] { ts.tops, ts.sides, ts.edges })
                foreach (var m in list)
                    if (m && StrataExtra.Get(m.extras, Key) != null) return true;
            return false;
        }

        static StrataTileSet Tiles(StrataTerrain t) => t.map.profile == BasicProfile.Id ? BasicProfile.TilesOf(t.map) : null;

        public static RockStyle[] Rocks(StrataTileSet ts)
        {
            var o = new RockStyle[StrataTileSet.MaxSides + 1];
            float texel = 1f / StrataLook.Texels(ts);
            bool any = false;
            for (int k = 0; k < o.Length; k++)
            {
                var m = SideSlot(ts, k);
                if (!m) continue;
                var l = StrataLook.Of(m);
                if (!l.Rocky) continue;
                o[k] = new RockStyle { on = true, smooth = l.smooth, size = l.size, jut = l.jut, erosion = l.erosion, moss = l.moss, wander = l.smooth ? l.wander : 0f, texel = texel };
                any = true;
            }
            return any ? o : null;
        }

        static StrataMaterial SideSlot(StrataTileSet ts, int style)
        {
            var sides = ts.sides;
            if (sides.Count == 0) return null;
            int nw = Math.Max(3, Math.Min(StrataTileSet.MaxSides, sides.Count));
            if (style < 0 || style > nw) return null;
            var m = sides[Math.Min(Math.Max(style - 1, 0), sides.Count - 1)];
            return m ? m : null;
        }

        public override IStrataWallShape WallShape(StrataTerrain t)
        {
            var ts = Tiles(t);
            var rocks = ts ? Rocks(ts) : null;
            return rocks != null ? new StrataRockShape(rocks) : null;
        }

        public override void Configure(StrataTerrain t)
        {
            var ts = Tiles(t);
            if (!ts) return;
            var g = t.groundMaterial; var w = t.wallsMaterial;
            bool healed = Healed(g) | Healed(w);
            var rocks = Rocks(ts);
            t.wallShape = rocks != null ? new StrataRockShape(rocks) : null;
            int stamp = RockStyle.Stamp(rocks);
            if (healed)
            {
                ts.Apply(g, w);
                if (w && w.HasProperty("_RockStamp")) w.SetFloat("_RockStamp", stamp);
                Unmark(g);
                Unmark(w);
                t.RebuildAll();
                return;
            }
            if (!w || !w.HasProperty("_RockStamp") || (int)w.GetFloat("_RockStamp") == stamp) return;
            w.SetFloat("_RockStamp", stamp);
            ts.Apply(g, w);
            EditorUtility.SetDirty(w);
            AssetDatabase.SaveAssetIfDirty(w);
            t.Remesh();
        }

        static bool Healed(Material m) => m && !string.IsNullOrEmpty(m.GetTag(BasicProfile.HealedTag, false, ""));

        static void Unmark(Material m)
        {
            if (!m) return;
            m.SetOverrideTag(BasicProfile.HealedTag, "");
            EditorUtility.SetDirty(m);
            AssetDatabase.SaveAssetIfDirty(m);
        }

        public override void Apply(StrataTileSet ts, Material ground, Material walls)
        {
            float tpm = StrataLook.Texels(ts);
            if (ground)
            {
                ground.SetFloat("_TexelsPerMetre", tpm);
                var wob = new float[12]; var rag = new float[12];
                for (int k = 0; k < Math.Min(12, ts.tops.Count); k++)
                {
                    var t = ts.tops[k];
                    if (!t) continue;
                    bool built = StrataLook.Of(t).engineered;
                    wob[k] = built ? -1f : t.wobble; rag[k] = built ? -1f : t.ragged;
                }
                for (int k = 0; k < 3; k++)
                {
                    ground.SetVector("_Wob" + k, new Vector4(wob[k * 4], wob[k * 4 + 1], wob[k * 4 + 2], wob[k * 4 + 3]));
                    ground.SetVector("_Rag" + k, new Vector4(rag[k * 4], rag[k * 4 + 1], rag[k * 4 + 2], rag[k * 4 + 3]));
                }
                EditorUtility.SetDirty(ground);
            }
            if (walls)
            {
                walls.SetFloat("_TexelsPerMetre", tpm);
                walls.SetTexture("_GroundAlbedo", ts.groundAlbedo);
                walls.SetTexture("_GroundNormal", ts.groundNormal);
                walls.SetTexture("_GroundORM", ts.groundOrm);
                if (ts.noise) walls.SetTexture("_NoiseMap", ts.noise);
                walls.SetFloat("_Macro", ts.noise ? ts.macro : 0f);
                EditorUtility.SetDirty(walls);
            }
        }

        public override void EdgeTable(StrataTileSet ts, Color[] px, List<StrataMaterial> wallSlots, List<StrataMaterial> topSlots)
        {
            float tpm = StrataLook.Texels(ts);
            for (int k = 0; k < 16; k++)
            {
                if (tpm != 16f)
                {
                    if (k < wallSlots.Count) px[48 + k] = new Color(Grid(ts, wallSlots[k], ts.wallAlbedo, k, tpm), 0, 0, 1);
                    if (k < topSlots.Count) px[64 + k] = new Color(Grid(ts, topSlots[k], ts.groundAlbedo, k, tpm), 0, 0, 1);
                }
                var rk = k < wallSlots.Count ? wallSlots[k] : null;
                if (!rk) continue;
                var l = StrataLook.Of(rk);
                if (l.Rocky) px[80 + k] = new Color(1f, l.moss, l.erosion, 1f);
            }
        }

        static float Grid(StrataTileSet ts, StrataMaterial m, Texture2DArray arr, int slice, float tpm)
        {
            if (ts.pixelGrid > 0) return Mathf.Clamp(ts.pixelGrid, 16, 1024) * tpm / 256;
            if (m && m.pixelSize > 0) return tpm / Mathf.Clamp(m.pixelSize, 1, 16);
            return tpm / StrataTileSet.PixelSize(arr, slice);
        }

        public override float StairScale(StrataTileSet ts) => StrataLook.Texels(ts) / 16f;

        public override void Created(StrataMaterial m, StrataMaterial like, string name, StrataTileSet.Role role, bool stair)
        {
            var copied = like ? StrataExtra.Get(like.extras, StrataLook.Key) : null;
            if (copied != null) StrataExtra.Set(m.extras, StrataLook.Key, copied);
        }

        static readonly GUIContent DensityLabel = new GUIContent("Texels per metre", "How sharp the art is: any whole number. A 256 texture covers 256 divided by this, in metres.");

        public override void SetSettings(StrataTileSet ts, Action changed)
        {
            int tpm = (int)StrataLook.Texels(ts);
            int pick = Mathf.Max(1, EditorGUILayout.DelayedIntField(DensityLabel, tpm));
            if (pick == tpm) return;
            Undo.RecordObject(ts, "Strata: texels per metre");
            StrataLook.SetTexels(ts, pick);
            changed();
        }

        static readonly GUIContent EngineeredLabel = new GUIContent("Engineered", "Made by people (bricks, cobbles, slabs, planks): its borders and walls stay straight. Off: natural, so its borders wander and its walls can break into rocks.");
        static readonly GUIContent ShapeLabel = new GUIContent("Shape", "As a side: a flat wall, or rock blocks standing out of it.");
        static readonly GUIContent SmoothLabel = new GUIContent("Smooth rock logic", "As a side: fit the rocks to a smoothed, wandering outline, so even a straight painted edge comes out natural. Off: the rocks follow the painted lines.");
        static readonly GUIContent SizeLabel = new GUIContent("Rock size", "As a side: the usual width of a rock, in metres.");
        static readonly GUIContent JutLabel = new GUIContent("Jut", "As a side: how far the rocks stand out of the wall, in metres.");
        static readonly GUIContent ErosionLabel = new GUIContent("Erosion", "As a side: worn edges, leaning faces and missing rocks.");
        static readonly GUIContent MossLabel = new GUIContent("Moss", "As a side: how much of the rocks' tops the edge grows over.");
        static readonly GUIContent WanderLabel = new GUIContent("Wander", "As a side, with smooth rock logic: how far the rock face wanders in and out, in metres.");

        public override void MaterialHeader(StrataMaterial m, SerializedObject so)
        {
            var l = StrataLook.Read(so);
            bool b = EditorGUILayout.Toggle(EngineeredLabel, l.engineered);
            if (b == l.engineered) return;
            l.engineered = b;
            StrataLook.Write(so, l);
        }

        public override bool StraightBorders(StrataMaterial m, SerializedObject so) => StrataLook.Read(so).engineered;

        public override void MaterialSettings(StrataMaterial m, SerializedObject so, StrataTileSet library, bool all)
        {
            var l = StrataLook.Read(so);
            if (l.engineered || !((m.meantAs & StrataMaterial.Use.Side) != 0 || (!all && library && library.sides.Contains(m)))) return;
            GUILayout.Label("As a side", EditorStyles.miniBoldLabel);
            var was = l.ToString();
            l.rocks = (StrataSideShape)EditorGUILayout.EnumPopup(ShapeLabel, l.rocks ? StrataSideShape.Rocks : StrataSideShape.Flat) == StrataSideShape.Rocks;
            if (l.rocks)
            {
                l.smooth = EditorGUILayout.ToggleLeft(SmoothLabel, l.smooth, EditorStyles.boldLabel);
                l.size = EditorGUILayout.Slider(SizeLabel, l.size, 0.4f, 4f);
                l.jut = EditorGUILayout.Slider(JutLabel, l.jut, 0.05f, 0.6f);
                l.erosion = EditorGUILayout.Slider(ErosionLabel, l.erosion, 0f, 1f);
                l.moss = EditorGUILayout.Slider(MossLabel, l.moss, 0f, 1f);
                if (l.smooth) l.wander = EditorGUILayout.Slider(WanderLabel, l.wander, 0f, 1.5f);
            }
            if (l.ToString() != was) StrataLook.Write(so, l);
        }
    }

    sealed class StrataRockShape : IStrataWallShape
    {
        readonly RockStyle[] styles;
        public StrataRockShape(RockStyle[] styles) { this.styles = styles; }
        public int Reach => StrataRocks.Reach;
        public bool Claims(StrataMap m, Wall w) => StrataRocks.Eligible(m, w, styles);
        public bool ClaimsStyle(int style) => StrataRocks.Rocky(styles, style);
        public void Build(StrataMap m, Wall w, double pivotX, double pivotZ, float codeA, MeshData into, List<int> tris) => StrataRocks.Add(m, w, styles, pivotX, pivotZ, codeA, into, tris);
    }
}
