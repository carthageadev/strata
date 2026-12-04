using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;

namespace Strata
{
    [InitializeOnLoad]
    public static class StrataLayout
    {
        public struct Move { public string from, to; }

        const string Later = "Strata.Layout.Later";
        static string Never => "Strata.Layout.Never:" + Application.dataPath;

        static StrataLayout()
        {
            if (!Application.isBatchMode) EditorApplication.delayCall += Offer;
        }

        static string Parent(string path) => Path.GetDirectoryName(path).Replace('\\', '/');

        static List<string> Lines() => AssetDatabase.FindAssets("StrataLayout t:TextAsset").Select(AssetDatabase.GUIDToAssetPath)
            .Where(p => p.EndsWith(".txt") && Path.GetFileName(p).StartsWith("StrataLayout") && File.Exists(p))
            .SelectMany(File.ReadAllLines).ToList();

        public static List<Move> Plan()
        {
            var plan = new List<Move>();
            string asmdef = CompilationPipeline.GetAssemblyDefinitionFilePathFromAssemblyName("Strata.Editor");
            if (string.IsNullOrEmpty(asmdef) || !asmdef.StartsWith("Assets/")) return plan;
            var lines = Lines();
            string home = Parent(Parent(asmdef));
            foreach (var line in lines.Where(l => l.StartsWith("home ")))
            {
                var pair = line.Substring(5).Split(new[] { " => " }, StringSplitOptions.None);
                if (pair.Length != 2 || home != pair[0].Trim()) continue;
                home = pair[1].Trim();
                break;
            }
            foreach (var line in lines.Where(l => l.StartsWith("from ")))
            {
                var pair = line.Substring(5).Split(new[] { " => " }, StringSplitOptions.None);
                if (pair.Length == 2 && File.Exists(pair[0].Trim()) && pair[0].Trim() != home + "/" + pair[1].Trim())
                    plan.Add(new Move { from = pair[0].Trim(), to = home + "/" + pair[1].Trim() });
            }
            foreach (var line in lines)
            {
                if (line.IndexOf(' ') != 32) continue;
                string from = AssetDatabase.GUIDToAssetPath(line.Substring(0, 32)), to = home + "/" + line.Substring(33).Trim();
                if (from.StartsWith("Assets/") && !string.Equals(from, to, StringComparison.OrdinalIgnoreCase) && File.Exists(from)) plan.Add(new Move { from = from, to = to });
            }
            return plan;
        }

        public static string Fix()
        {
            var plan = Plan();
            if (plan.Count == 0) return "The folder layout is up to date.";
            StrataSessions.CloseAll();
            var moved = new List<string>();
            var stuck = new List<string>();
            string log = Path.Combine(StrataTerrain.BackupRoot, $"layout-{DateTime.Now:yyyyMMdd-HHmmss}");
            var listed = new HashSet<string>(Lines().Where(l => l.IndexOf(' ') == 32).Select(l => l.Substring(0, 32)));
            foreach (var m in plan.Where(m => Path.GetFileName(m.from) != Path.GetFileName(m.to) && File.Exists(m.to) && !listed.Contains(AssetDatabase.AssetPathToGUID(m.to))))
            {
                Directory.CreateDirectory(log);
                File.Copy(m.to, Path.Combine(log, Path.GetFileName(m.to)), true);
                AssetDatabase.MoveAssetToTrash(m.to);
            }
            foreach (var folder in plan.Select(m => Parent(m.to)).Distinct().OrderBy(f => f.Length)) StrataTerrain.EnsureFolder(folder);
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (var m in plan)
                {
                    string error = File.Exists(m.to) ? "another file is at " + m.to : AssetDatabase.MoveAsset(m.from, m.to);
                    if (!string.IsNullOrEmpty(error)) { stuck.Add(m.from + ": " + error); continue; }
                    if (File.Exists(m.from + "~") && !File.Exists(m.to + "~")) File.Move(m.from + "~", m.to + "~");
                    moved.Add(m.from + " => " + m.to);
                }
            }
            finally { AssetDatabase.StopAssetEditing(); }
            RemoveEmpty(plan.Select(m => Parent(m.from)));
            Directory.CreateDirectory(StrataTerrain.BackupRoot);
            File.WriteAllLines(log + ".txt", moved);
            AssetDatabase.Refresh();
            foreach (var s in stuck) Debug.LogWarning("Strata could not move " + s);
            return $"Strata moved {moved.Count} file(s)." + (stuck.Count > 0 ? $" {stuck.Count} stayed where they are, see the Console." : "");
        }

        static void RemoveEmpty(IEnumerable<string> folders)
        {
            var all = new HashSet<string>();
            foreach (var folder in folders)
                for (var d = folder; d.StartsWith("Assets/"); d = Parent(d)) all.Add(d);
            foreach (var d in all.OrderByDescending(x => x.Count(c => c == '/')))
                if (Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any(e => !e.EndsWith(".meta"))) AssetDatabase.DeleteAsset(d);
        }

        public static void Offer()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode) { EditorApplication.delayCall += Offer; return; }
            if (SessionState.GetBool(Later, false) || EditorPrefs.GetBool(Never, false)) return;
            var plan = Plan();
            if (plan.Count == 0) return;
            int pick = EditorUtility.DisplayDialogComplex("Strata", $"Strata has a new folder layout.\n\nMove its files into place? Your terrains, materials and scenes stay as they are.", "Fix layout", "Not now", "Don't ask again");
            if (pick == 1) SessionState.SetBool(Later, true);
            else if (pick == 2) EditorPrefs.SetBool(Never, true);
            else Debug.Log(Fix());
        }

        [MenuItem("Tools/Strata/Fix Folder Layout", priority = 40)]
        static void FromMenu() => EditorUtility.DisplayDialog("Strata", Fix(), "OK");

        sealed class Watch : AssetPostprocessor
        {
            static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
            {
                if (imported.Any(p => p.EndsWith(".txt") && Path.GetFileName(p).StartsWith("StrataLayout"))) EditorApplication.delayCall += Offer;
            }
        }
    }
}
