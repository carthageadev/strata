using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Strata.Formats;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Strata
{
    public enum StrataProblemKind { AddOn, Shaders, TileSet, Items }

    public sealed class StrataProblem
    {
        public StrataProblemKind kind;
        public string title, text;

        public Color Color => kind == StrataProblemKind.AddOn ? new Color(0.72f, 0.16f, 0.14f)
            : kind == StrataProblemKind.Shaders ? new Color(0.8f, 0.08f, 0.6f)
            : new Color(0.55f, 0.16f, 0.85f);
    }

    public static class StrataHealth
    {
        public static Func<string, string, string, string, bool> Prompt = (title, text, yes, no) => EditorUtility.DisplayDialog(title, text, yes, no);

        static readonly List<StrataTerrain> waiting = new List<StrataTerrain>();

        public static bool LostShader(Material m) => !m || !m.shader || m.shader.name == "Hidden/InternalErrorShader";

        public static bool LostShaders(StrataTerrain t) => LostShader(t.groundMaterial) || (t.wallsMaterial && LostShader(t.wallsMaterial));

        static bool CanSwitch(StrataTerrain t) => t.map.profile == BasicProfile.Id && LostShaders(t);

        public static bool LostTileSet(StrataTerrain t) => t.map.profile == BasicProfile.Id && !string.IsNullOrEmpty(t.map.tileSet)
            && !AssetDatabase.LoadAssetAtPath<StrataTileSet>(AssetDatabase.GUIDToAssetPath(t.map.tileSet));

        static StrataTileSet Tiles(StrataTerrain t) => t.map.profile == BasicProfile.Id ? BasicProfile.TilesOf(t.map) : null;

        public static List<string> AddOns(StrataTerrain t) => StrataPlug.Absent(Tiles(t));

        public static string Blocking(StrataTerrain t) => string.Join(";", AddOns(t)) + (LostShaders(t) ? ";shaders" : "") + (LostTileSet(t) ? ";tileset" : "");

        public static List<StrataProblem> Problems(StrataTerrain t)
        {
            var list = new List<StrataProblem>();
            if (t == null) return list;
            if (AddOns(t).Count > 0)
                list.Add(new StrataProblem { kind = StrataProblemKind.AddOn, title = "NEEDS AN ADD-ON", text = "An add-on it was made with isn't installed. Its settings are kept, but its look can't be drawn." });
            if (LostShaders(t))
                list.Add(new StrataProblem { kind = StrataProblemKind.Shaders, title = "MISSING SHADERS", text = "The shaders this terrain was made with aren't in the project, so it shows pink." });
            if (t.map.profile == BasicProfile.Id && !t.wallsMaterial)
                list.Add(new StrataProblem { kind = StrataProblemKind.Items, title = "MISSING MATERIAL", text = "The terrain's walls material file is gone." });
            var ts = Tiles(t);
            if (LostTileSet(t))
                list.Add(new StrataProblem { kind = StrataProblemKind.TileSet, title = "MISSING TILE SET", text = "Its tile set isn't in the project. It would be drawn with " + (ts ? ts.name : "nothing") + "." });
            else if (ts)
            {
                var gone = ts.Missing();
                if (gone.Count > 0)
                    list.Add(new StrataProblem { kind = StrataProblemKind.Items, title = "MISSING " + gone.Count + (gone.Count == 1 ? " ITEM" : " ITEMS"), text = string.Join(", ", gone.Take(8)) + (gone.Count > 8 ? " and " + (gone.Count - 8) + " more" : "") + ". Drawn as a purple checker." });
            }
            return list;
        }

        public static void Offer(StrataTerrain t)
        {
            if (t == null || !t.Held || !CanSwitch(t) || SessionState.GetBool("Strata.Asked:" + t.dataPath, false)) return;
            if (waiting.Count == 0) EditorApplication.delayCall += AskWaiting;
            if (!waiting.Contains(t)) waiting.Add(t);
        }

        public static void AskWaiting()
        {
            var list = waiting.Where(t => t.history != null && t.Held && CanSwitch(t)).ToList();
            waiting.Clear();
            if (list.Count == 0) return;
            foreach (var t in list) SessionState.SetBool("Strata.Asked:" + t.dataPath, true);
            if (!AskShaders(list)) return;
            foreach (var t in list) Allow(t);
        }

        static bool AskShaders(List<StrataTerrain> list)
        {
            var names = string.Join(", ", list.Take(6).Select(t => t.Name)) + (list.Count > 6 ? " and " + (list.Count - 6) + " more" : "");
            var text = list.Count == 1
                ? names + " is broken: its shaders are missing, so it shows pink. It was made with different shaders."
                : list.Count + " terrains are broken: their shaders are missing, so they show pink. They were made with different shaders.\n" + names;
            var other = list.SelectMany(Problems).Where(p => p.kind != StrataProblemKind.Shaders).Select(p => "- " + p.text).Distinct().ToList();
            if (other.Count > 0) text += "\n\nAlso:\n" + string.Join("\n", other);
            text += "\n\nSwitch to Strata's default shaders, or keep it as it is? Keeping changes nothing, so you can put the missing shaders back.";
            return Prompt("Missing shaders", text, "Use default shaders", "Keep as is");
        }

        static void KeepMaterials(StrataTerrain t)
        {
            var dir = Path.Combine(StrataTerrain.BackupRoot, t.Name, "materials-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            foreach (var m in new[] { t.groundMaterial, t.wallsMaterial })
            {
                var path = m ? AssetDatabase.GetAssetPath(m) : "";
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) continue;
                Directory.CreateDirectory(dir);
                File.Copy(path, Path.Combine(dir, Path.GetFileName(path)), true);
            }
        }

        public static void Allow(StrataTerrain t)
        {
            t.Backup(force: true);
            bool lost = LostShaders(t);
            if (lost) KeepMaterials(t);
            t.Allow();
            BasicProfile.UseOwnShaders(t);
            t.Recheck();
            t.Allow();
            if (lost) SessionState.EraseBool("Strata.Asked:" + t.dataPath);
            StrataProfiles.Configure(t);
            t.wallShape = StrataPlug.ShapeFor(t);
            t.RebuildAll();
            StrataSessions.Raise();
            SceneView.RepaintAll();
        }

        static string ButtonText(StrataTerrain t) => CanSwitch(t) ? "Use default shaders…" : "Edit anyway…";

        public static void Ask(StrataTerrain t)
        {
            if (CanSwitch(t))
            {
                if (AskShaders(new List<StrataTerrain> { t })) Allow(t);
                return;
            }
            var why = string.Join("\n", Problems(t).Select(p => "- " + p.text));
            if (Prompt("Rebuild " + t.Name + " anyway?", why + "\n\nEditing rebuilds it with what is installed now. Anything that needs what is missing is drawn plain or purple. A backup of the data is made first.", "Rebuild anyway", "Cancel")) Allow(t);
        }

        public static void Draw(StrataTerrain t, List<StrataProblem> list, Action<Action> run)
        {
            if (list == null || list.Count == 0) return;
            var style = new GUIStyle(EditorStyles.wordWrappedLabel) { fontSize = 11, richText = true, padding = new RectOffset(8, 8, 5, 5) };
            style.normal.textColor = style.hover.textColor = Color.white;
            foreach (var p in list)
            {
                var content = new GUIContent("<b>" + p.title + "</b>\n" + p.text);
                var r = GUILayoutUtility.GetRect(content, style);
                if (Event.current.type == EventType.Repaint) EditorGUI.DrawRect(r, p.Color);
                GUI.Label(r, content, style);
                GUILayout.Space(2);
            }
            if (t.Held && GUILayout.Button(new GUIContent(ButtonText(t), "The terrain is locked so nothing is overwritten"), GUILayout.Height(22))) run(() => Ask(t));
        }

        public static VisualElement Label(Color color, string title, string text)
        {
            var box = new VisualElement();
            box.style.backgroundColor = color;
            box.style.marginTop = 3;
            box.style.paddingLeft = box.style.paddingRight = 6;
            box.style.paddingTop = box.style.paddingBottom = 4;
            if (!string.IsNullOrEmpty(title))
            {
                var head = new UnityEngine.UIElements.Label(title);
                head.style.color = Color.white; head.style.fontSize = 11; head.style.unityFontStyleAndWeight = FontStyle.Bold; head.style.whiteSpace = WhiteSpace.Normal;
                box.Add(head);
            }
            var body = new UnityEngine.UIElements.Label(text);
            body.style.color = Color.white; body.style.fontSize = 10; body.style.whiteSpace = WhiteSpace.Normal;
            box.Add(body);
            return box;
        }

        public static VisualElement Banner(StrataTerrain t)
        {
            var root = new VisualElement();
            foreach (var p in Problems(t)) root.Add(Label(p.Color, p.title, p.text));
            if (t.Held)
            {
                var button = new Button(() => Ask(t)) { text = ButtonText(t), tooltip = "The terrain is locked so nothing is overwritten" };
                button.style.marginTop = 4;
                root.Add(button);
            }
            return root;
        }
    }
}
