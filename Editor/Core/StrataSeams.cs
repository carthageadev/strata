using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Strata
{
    public sealed class StrataSeamsPlug : StrataPlug
    {
        public override bool MultiTerrain => true;
        public override bool Shapes(StrataTileSet ts) => false;
        public override void Joined(StrataTerrain t) => StrataSeams.Joined(t);
        public override void Rearranged() => StrataSeams.Changed();
        public override StrataMap Border(StrataTerrain t) => StrataSeams.Extended(t);
        public override void Edited(StrataTerrain t, int x0, int z0, int x1, int z1) => StrataSeams.Edited(t, x0, z0, x1, z1);
    }

    public static class StrataSeams
    {
        sealed class OnDisk { public DateTime stamp; public StrataMap map; }

        static readonly Dictionary<string, OnDisk> disk = new Dictionary<string, OnDisk>();
        static readonly Dictionary<StrataTerrain, (long key, StrataMap ext)> built = new Dictionary<StrataTerrain, (long, StrataMap)>();
        static string[] inScene;
        static int epoch;

        public static void Changed()
        {
            epoch++;
            inScene = null;
            built.Clear();
        }

        public static bool Touches(StrataMap a, StrataMap b) =>
            a != b && b.x0 <= a.x0 + a.w && a.x0 <= b.x0 + b.w && b.z0 <= a.z0 + a.h && a.z0 <= b.z0 + b.h;

        static bool Overlaps(StrataMap m, int x0, int z0, int x1, int z1) =>
            m.x0 < x1 && x0 < m.x0 + m.w && m.z0 < z1 && z0 < m.z0 + m.h;

        public static List<StrataMap> Near(StrataTerrain t)
        {
            var list = new List<StrataMap>();
            if (!t.Connected) return list;
            var seen = new HashSet<string> { t.dataPath };
            foreach (var o in StrataSessions.Opened)
                if (seen.Add(o.dataPath) && o.Connected && Touches(t.map, o.map)) list.Add(o.map);
            inScene ??= StrataSessions.TerrainsInScene();
            foreach (var path in inScene)
            {
                if (!seen.Add(path)) continue;
                var m = FromDisk(path);
                if (m != null && Touches(t.map, m)) list.Add(m);
            }
            return list;
        }

        static StrataMap FromDisk(string path)
        {
            try
            {
                var stamp = File.GetLastWriteTimeUtc(path);
                if (disk.TryGetValue(path, out var d) && d.stamp == stamp) return d.map;
                var m = StrataIO.Load(path);
                disk[path] = new OnDisk { stamp = stamp, map = m };
                return m;
            }
            catch (Exception) { return null; }
        }

        public static StrataMap Extended(StrataTerrain t)
        {
            var near = Near(t);
            if (near.Count == 0) return null;
            long key = epoch * 1000003L + t.map.revision;
            foreach (var n in near) key = key * 31 + n.revision * 7 + n.x0 * 131 + n.z0;
            if (built.TryGetValue(t, out var b) && b.key == key && b.ext.w == t.map.w + 2 && b.ext.h == t.map.h + 2) return b.ext;
            var ext = Build(t.map, near);
            built[t] = (key, ext);
            return ext;
        }

        static StrataMap Build(StrataMap m, List<StrataMap> near)
        {
            var e = new StrataMap { name = m.name, profile = m.profile, tileSet = m.tileSet, x0 = m.x0 - 1, z0 = m.z0 - 1, w = m.w + 2, h = m.h + 2, bakeChunk = m.bakeChunk, splatRes = 1 };
            e.Allocate();
            e.flights = m.flights; e.stairs = m.stairs; e.revision = m.revision; e.bakedRevision = m.bakedRevision;
            for (int r = 0; r < m.h; r++)
                for (int c = 0; c < m.w; c++)
                    Copy(m, r * m.w + c, e, (r + 1) * e.w + c + 1);
            for (int r = -1; r <= m.h; r++)
                for (int c = -1; c <= m.w; c++)
                {
                    if (c >= 0 && c < m.w && r >= 0 && r < m.h) continue;
                    int ei = (r + 1) * e.w + c + 1, wx = m.x0 + c, wz = m.z0 + r;
                    StrataMap from = null;
                    int fi = -1;
                    foreach (var n in near)
                    {
                        int nc = wx - n.x0, nr = wz - n.z0;
                        if (nc < 0 || nr < 0 || nc >= n.w || nr >= n.h) continue;
                        from = n; fi = nr * n.w + nc;
                        break;
                    }
                    if (from != null)
                    {
                        Copy(from, fi, e, ei);
                        if (e.kind[ei] == (byte)CellKind.Stair) e.kind[ei] = (byte)CellKind.Natural;
                        e.stairOf[ei] = -1;
                    }
                    else Continue(m, c, r, e, ei);
                }
            return e;
        }

        static void Copy(StrataMap a, int i, StrataMap b, int j)
        {
            Array.Copy(a.corner, i * 4, b.corner, j * 4, 4);
            b.kind[j] = a.kind[i]; b.wall[j] = a.wall[i]; b.rim[j] = a.rim[i]; b.stairOf[j] = a.stairOf[i];
        }

        static void Continue(StrataMap m, int c, int r, StrataMap e, int ei)
        {
            int i = Mathf.Clamp(r, 0, m.h - 1) * m.w + Mathf.Clamp(c, 0, m.w - 1), o = i * 4;
            float nw = m.corner[o], ne = m.corner[o + 1], se = m.corner[o + 2], sw = m.corner[o + 3];
            bool east = c >= m.w, west = c < 0, north = r < 0, south = r >= m.h;
            float a, b, cc, d;
            if ((east || west) && (north || south)) { a = b = cc = d = east ? (north ? ne : se) : (north ? nw : sw); }
            else if (east) { a = ne; b = ne; cc = se; d = se; }
            else if (west) { a = nw; b = nw; cc = sw; d = sw; }
            else if (north) { a = nw; b = ne; cc = ne; d = nw; }
            else { a = sw; b = se; cc = se; d = sw; }
            int q = ei * 4;
            e.corner[q] = a; e.corner[q + 1] = b; e.corner[q + 2] = cc; e.corner[q + 3] = d;
            e.kind[ei] = m.kind[i] == (byte)CellKind.Stair ? (byte)CellKind.Natural : m.kind[i];
            e.wall[ei] = m.wall[i]; e.rim[ei] = m.rim[i]; e.stairOf[ei] = -1;
        }

        public static void Joined(StrataTerrain t)
        {
            Changed();
            if (Near(t).Count == 0) return;
            t.SeamsChanged();
            t.Flush();
            foreach (var o in StrataSessions.Opened)
            {
                if (o == t || !Touches(o.map, t.map)) continue;
                o.SeamsChanged();
                o.Flush();
            }
        }

        public static void Edited(StrataTerrain t, int x0, int z0, int x1, int z1)
        {
            foreach (var o in StrataSessions.Opened)
            {
                if (o == t || !o.Connected || !Overlaps(o.map, x0 - 1, z0 - 1, x1 + 1, z1 + 1)) continue;
                o.SeamChanged(x0, z0, x1, z1);
                o.Flush();
            }
        }
    }
}
