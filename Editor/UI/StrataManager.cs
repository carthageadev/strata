using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Strata.Formats;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Strata
{
    public static class StrataManager
    {
        public static RectInt Area(StrataMap m) => new RectInt(m.x0, m.z0, m.w, m.h);

        public static RectInt Beside(StrataMap m, int dx, int dz) => new RectInt(m.x0 + dx * m.w, m.z0 + dz * m.h, m.w, m.h);

        public static bool Free(RectInt area, IEnumerable<StrataMap> maps) => !maps.Any(m => area.Overlaps(Area(m)));

        public static bool CanGrow(StrataTerrain from) => from != null && from.Connected && !from.Held && from.groundMaterial && from.wallsMaterial;

        static float EdgeLevel(StrataMap m, int dx, int dz)
        {
            var seen = new Dictionary<float, int>();
            int along = dx != 0 ? m.h : m.w;
            for (int k = 0; k < along; k++)
            {
                int c = dx < 0 ? 0 : dx > 0 ? m.w - 1 : k, r = dz < 0 ? 0 : dz > 0 ? m.h - 1 : k;
                int a = dx < 0 ? 0 : dx > 0 ? 1 : dz < 0 ? 0 : 3, b = dx < 0 ? 3 : dx > 0 ? 2 : dz < 0 ? 1 : 2;
                foreach (int corner in new[] { a, b })
                {
                    float y = Mathf.Round(m.corner[(r * m.w + c) * 4 + corner] * 4f) / 4f;
                    seen[y] = seen.TryGetValue(y, out var n) ? n + 1 : 1;
                }
            }
            return seen.OrderByDescending(p => p.Value).ThenBy(p => Mathf.Abs(p.Key)).First().Key;
        }

        static IEnumerable<int> Edge(int w, int h, int dx, int dz) =>
            Enumerable.Range(0, dx != 0 ? h : w).Select(k => (dz < 0 ? 0 : dz > 0 ? h - 1 : k) * w + (dx < 0 ? 0 : dx > 0 ? w - 1 : k));

        static byte Common(byte[] values, StrataMap m, int dx, int dz) =>
            Edge(m.w, m.h, dx, dz).GroupBy(i => values[i]).OrderByDescending(g => g.Count()).First().Key;

        static byte EdgeLayer(StrataMap m, int dx, int dz)
        {
            var sum = new long[StrataMap.Layers];
            foreach (int i in Edge(m.splatW, m.splatH, dx, dz))
                for (int p = 0; p < 3; p++)
                {
                    var c = m.splat[p][i];
                    sum[p * 4] += c.r; sum[p * 4 + 1] += c.g; sum[p * 4 + 2] += c.b; sum[p * 4 + 3] += c.a;
                }
            return (byte)Array.IndexOf(sum, sum.Max());
        }

        static string Like(StrataTerrain from, string name, string folder, RectInt area, int dx, int dz, Action<string, float> progress)
        {
            var m = from.map;
            var map = StrataMap.Create(name, area.width, area.height, area.x, area.y, EdgeLevel(m, dx, dz), EdgeLayer(m, dx, dz));
            map.profile = m.profile;
            map.tileSet = m.tileSet;
            map.bakeChunk = m.bakeChunk;
            byte wall = Common(m.wall, m, dx, dz), rim = Common(m.rim, m, dx, dz);
            for (int i = 0; i < map.wall.Length; i++) { map.wall[i] = wall; map.rim[i] = rim; }
            StrataTerrain.EnsureFolder(folder + "/Materials");
            Material Copy(Material source, string part)
            {
                var copy = new Material(source) { name = name + "_" + part };
                AssetDatabase.CreateAsset(copy, $"{folder}/Materials/{name}_{part}.mat");
                return copy;
            }
            var stairs = from.instance.GetComponentsInChildren<MeshRenderer>(true).FirstOrDefault(r => r.name == "Stairs");
            var t = StrataTerrain.Create(map, folder, Copy(from.groundMaterial, "Ground"), Copy(from.wallsMaterial, "Walls"), stairs ? stairs.sharedMaterials : null, progress);
            var made = (GameObject)PrefabUtility.InstantiatePrefab(t.prefab, from.instance.scene);
            Undo.RegisterCreatedObjectUndo(made, "Strata: new terrain");
            Selection.activeGameObject = made;
            EditorSceneManager.MarkSceneDirty(made.scene);
            string path = t.dataPath;
            t.Dispose();
            return path;
        }

        static string FreeName(string from)
        {
            var stem = from.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9').TrimEnd();
            if (stem.Length == 0) stem = "Terrain";
            var taken = new HashSet<string>(StrataSessions.FindTerrains().Select(Path.GetFileNameWithoutExtension), StringComparer.OrdinalIgnoreCase);
            for (int n = 2; ; n++)
                if (!taken.Contains(stem + " " + n)) return stem + " " + n;
        }

        public static string Add(StrataTerrain from, int dx, int dz, Action<string, float> progress = null)
        {
            if (!CanGrow(from)) throw new InvalidOperationException("Open a terrain in this scene first.");
            var name = FreeName(from.Name);
            var parent = Path.GetDirectoryName(from.Folder).Replace('\\', '/');
            var area = Beside(from.map, dx, dz);
            var source = from.instance;
            var folder = parent + "/" + name;
            var path = from.map.profile == BasicProfile.Id
                ? BasicProfile.CreateTerrain(name, folder, area.width, area.height, BasicProfile.TilesOf(from.map), progress, area.x, area.y, EdgeLevel(from.map, dx, dz))
                : Like(from, name, folder, area, dx, dz, progress);
            var made = Selection.activeGameObject;
            if (made && source)
            {
                if (made.scene != source.scene) SceneManager.MoveGameObjectToScene(made, source.scene);
                made.transform.SetParent(source.transform.parent, false);
                made.transform.localPosition = source.transform.localPosition;
                EditorSceneManager.MarkSceneDirty(made.scene);
            }
            StrataSessions.OpenForScene();
            var added = StrataSessions.Find(path);
            if (added != null) StrataSessions.Focus(added);
            StrataSessions.Raise();
            SceneView.RepaintAll();
            return path;
        }
    }

    sealed class StrataManagerView
    {
        sealed class Tile
        {
            public string path;
            public StrataMap map;
        }

        static readonly Color Accent = new Color(0.95f, 0.72f, 0.3f);

        readonly List<Tile> tiles = new List<Tile>();
        bool stale = true;
        GUIStyle name, size, plus;

        public void Forget() => stale = true;

        void Know()
        {
            if (!stale) return;
            stale = false;
            tiles.Clear();
            foreach (var path in StrataSessions.TerrainsInScene())
            {
                var open = StrataSessions.Find(path);
                try { tiles.Add(new Tile { path = path, map = open != null ? open.map : StrataIO.Load(path) }); }
                catch (Exception ex) { Debug.LogWarning("Strata: " + ex.Message); }
            }
        }

        void Styles()
        {
            if (name != null) return;
            name = new GUIStyle(EditorStyles.boldLabel) { alignment = TextAnchor.MiddleCenter, clipping = TextClipping.Clip, fontSize = 11 };
            size = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleCenter, clipping = TextClipping.Clip };
            name.normal.textColor = name.hover.textColor = Color.white;
            size.normal.textColor = size.hover.textColor = new Color(1f, 1f, 1f, 0.75f);
            plus = new GUIStyle(EditorStyles.boldLabel) { alignment = TextAnchor.MiddleCenter, fontSize = 22 };
        }

        public void Draw(float width, float height, Action<Action> run)
        {
            Know();
            Styles();
            var active = StrataSessions.Active;
            if (tiles.Count == 0)
            {
                GUILayout.Space(8);
                if (GUILayout.Button("New terrain…", GUILayout.Height(28))) StrataNewTerrain.Open();
                return;
            }

            var board = GUILayoutUtility.GetRect(width - 12f, Mathf.Max(220f, height - 110f));
            EditorGUI.DrawRect(board, EditorGUIUtility.isProSkin ? new Color(0.14f, 0.14f, 0.15f) : new Color(0.72f, 0.72f, 0.74f));

            var current = tiles.FirstOrDefault(t => active != null && t.path == active.dataPath) ?? tiles.FirstOrDefault(t => t.path == StrataSessions.SelectedTerrain()) ?? tiles[0];
            bool opened = active != null && current.path == active.dataPath;
            var spots = new List<(int dx, int dz, RectInt area)>();
            if (!opened || StrataManager.CanGrow(active))
                foreach (var (dx, dz) in new[] { (0, -1), (-1, 0), (1, 0), (0, 1) })
                {
                    var area = StrataManager.Beside(current.map, dx, dz);
                    if (StrataManager.Free(area, tiles.Select(t => t.map))) spots.Add((dx, dz, area));
                }

            var all = tiles.Select(t => StrataManager.Area(t.map)).Concat(spots.Select(s => s.area)).ToList();
            float x0 = all.Min(a => a.xMin), z0 = all.Min(a => a.yMin), x1 = all.Max(a => a.xMax), z1 = all.Max(a => a.yMax);
            var first = current.map;
            float scale = Mathf.Min((board.width - 24f) / (x1 - x0), (board.height - 24f) / (z1 - z0), 110f / Mathf.Max(first.w, first.h));
            var origin = new Vector2(board.center.x - (x1 + x0) * scale / 2f, board.center.y - (z1 + z0) * scale / 2f);
            Rect At(RectInt a) => new Rect(origin.x + a.x * scale + 2f, origin.y + a.y * scale + 2f, a.width * scale - 4f, a.height * scale - 4f);
            var mouse = Event.current.mousePosition;

            foreach (var tile in tiles)
            {
                var r = At(StrataManager.Area(tile.map));
                bool mine = tile == current, over = r.Contains(mouse);
                EditorGUI.DrawRect(r, mine ? new Color(0.36f, 0.47f, 0.24f) : over ? new Color(0.33f, 0.4f, 0.25f) : new Color(0.27f, 0.33f, 0.22f));
                if (mine) Frame(r, Accent, 2f);
                if (r.height > 30f)
                {
                    GUI.Label(new Rect(r.x + 2f, r.center.y - 15f, r.width - 4f, 16f), tile.map.name, name);
                    GUI.Label(new Rect(r.x + 2f, r.center.y + 1f, r.width - 4f, 14f), tile.map.w + " × " + tile.map.h, size);
                }
                EditorGUIUtility.AddCursorRect(r, MouseCursor.Link);
                if (GUI.Button(r, new GUIContent("", tile.map.name), GUIStyle.none))
                {
                    var path = tile.path;
                    run(() => Pick(path));
                }
            }

            foreach (var spot in spots)
            {
                var r = At(spot.area);
                bool over = r.Contains(mouse);
                EditorGUI.DrawRect(r, new Color(Accent.r, Accent.g, Accent.b, over ? 0.3f : 0.1f));
                Frame(r, new Color(Accent.r, Accent.g, Accent.b, over ? 1f : 0.55f), 1f);
                plus.normal.textColor = plus.hover.textColor = Accent;
                GUI.Label(r, "+", plus);
                EditorGUIUtility.AddCursorRect(r, MouseCursor.Link);
                if (GUI.Button(r, new GUIContent("", "Add a terrain here"), GUIStyle.none))
                {
                    var path = current.path;
                    int dx = spot.dx, dz = spot.dz;
                    EditorApplication.delayCall += () => run(() =>
                    {
                        try { StrataManager.Add(StrataSessions.Open(path), dx, dz, (s, f) => EditorUtility.DisplayProgressBar("Strata", s, f)); }
                        finally { EditorUtility.ClearProgressBar(); stale = true; }
                    });
                }
            }

            GUILayout.Space(4);
            GUILayout.Label(current.map.name + " · " + current.map.w + " × " + current.map.h + " m", EditorStyles.centeredGreyMiniLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Edit", GUILayout.Height(26)))
                {
                    if (!opened) Pick(current.path);
                    UnityEditor.EditorTools.ToolManager.SetActiveTool<StrataTool>();
                    SceneView.lastActiveSceneView?.Focus();
                }
                if (GUILayout.Button("Frame", GUILayout.Height(26), GUILayout.Width(70))) SceneView.lastActiveSceneView?.FrameSelected();
            }
        }

        void Pick(string path)
        {
            var t = StrataSessions.Open(path);
            if (t != null && t.instance) Selection.activeGameObject = t.instance;
            stale = true;
        }

        static void Frame(Rect r, Color c, float w)
        {
            EditorGUI.DrawRect(new Rect(r.x, r.y, r.width, w), c);
            EditorGUI.DrawRect(new Rect(r.x, r.yMax - w, r.width, w), c);
            EditorGUI.DrawRect(new Rect(r.x, r.y, w, r.height), c);
            EditorGUI.DrawRect(new Rect(r.xMax - w, r.y, w, r.height), c);
        }
    }
}
