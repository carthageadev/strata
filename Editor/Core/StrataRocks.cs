using System;
using System.Collections.Generic;
using UnityEngine;

namespace Strata
{
    public struct RockStyle
    {
        public bool on, smooth;
        public float size, jut, erosion, moss, wander, texel;

        public static int Stamp(RockStyle[] styles)
        {
            if (styles == null) return 0;
            uint h = 17;
            bool any = false;
            for (int k = 0; k < styles.Length; k++)
            {
                var s = styles[k];
                if (!s.on) continue;
                any = true;
                h = StrataRocks.Mix(h ^ (uint)k * 0x9E3779B1u);
                h = StrataRocks.Mix(h ^ (s.smooth ? 0x2545F491u : 0x9E37u));
                h = StrataRocks.Mix(h ^ (uint)Mathf.RoundToInt(s.size * 1000f));
                h = StrataRocks.Mix(h ^ (uint)Mathf.RoundToInt(s.jut * 1000f));
                h = StrataRocks.Mix(h ^ (uint)Mathf.RoundToInt(s.erosion * 1000f));
                h = StrataRocks.Mix(h ^ (uint)Mathf.RoundToInt(s.wander * 1000f));
                h = StrataRocks.Mix(h ^ (uint)Mathf.RoundToInt(s.texel * 1e6f));
            }
            return any ? (int)(h & 0xFFFFF) | 1 : 0;
        }
    }

    public static class StrataRocks
    {
        static readonly int[,] SideNormal = { { 0, 0, -1 }, { 1, 0, 0 }, { 0, 0, 1 }, { -1, 0, 0 } };
        public const int Reach = 16;
        const int Support = 4, MaxPanel = 48, PerSeg = 4;
        const double Sigma = 0.6, Step = 1.0 / PerSeg, Deep = 1.5;
        enum End { Far, Free, Outer, Inner }

        internal static uint Mix(uint h)
        {
            h ^= h >> 16; h *= 0x7feb352du; h ^= h >> 15; h *= 0x846ca68bu; h ^= h >> 16;
            return h;
        }

        static float H(uint key, int a, int b, int c)
        {
            uint h = Mix(key ^ Mix((uint)a * 0x9E3779B1u ^ Mix((uint)b * 0x85EBCA77u ^ Mix((uint)c * 0xC2B2AE3Du + 0x165667B1u))));
            return (h & 0xFFFFFF) / 16777216f;
        }

        static double Q(double v, double t) => Math.Round(v / t) * t;

        public static bool Rocky(RockStyle[] rocks, int style) => rocks != null && style >= 0 && style < rocks.Length && rocks[style].on;

        public static bool Eligible(StrataMap m, Wall w, RockStyle[] rocks)
        {
            if (!Rocky(rocks, w.style)) return false;
            if (Math.Abs(w.t0 - w.t1) > 1e-4) return false;
            if (m.kind[w.hi] == (byte)CellKind.Stair || m.kind[w.lo] == (byte)CellKind.Stair) return false;
            return w.t0 - Math.Min(w.b0, w.b1) >= 0.3;
        }

        public static void Add(StrataMap m, Wall w, RockStyle[] rocks, double pivotX, double pivotZ, float codeA, MeshData into, List<int> tris)
        {
            if (rocks[w.style].smooth) AddSmooth(m, w, rocks, pivotX, pivotZ, codeA, into, tris);
            else AddStraight(m, w, rocks, pivotX, pivotZ, codeA, into, tris);
        }

        static int GroundLayer(StrataMap m, double x, double z)
        {
            int sx = Math.Max(0, Math.Min(m.splatW - 1, (int)Math.Floor((x - m.x0) * m.splatRes)));
            int sy = Math.Max(0, Math.Min(m.splatH - 1, (int)Math.Floor((z - m.z0) * m.splatRes)));
            int i = sy * m.splatW + sx, best = 0, bw = -1;
            for (int k = 0; k < StrataMap.Layers; k++) { int v = m.Weight(i, k); if (v > bw) { bw = v; best = k; } }
            return best;
        }

        static double TopOf(double r, double h2, double T, double tx) =>
            r < 0.62 || r >= 0.78 ? T + 0.01 : T + tx * (3 + Math.Floor(h2 * 4.999));

        static void Rubble(RockStyle st, double tx, uint key, int k, int id, double halfW, double y0, double y1, double d0, double d1,
            double T, double bot, Frame f, double pivotX, double pivotZ, float codeA, MeshData into, List<int> tris)
        {
            if (2 * halfW < 4 * tx || y1 - y0 < 4 * tx) return;
            double tilt = Q((H(key, k, id, 8) - 0.5) * 0.12, tx);
            Octagon(Math.Max(0.5, st.erosion), tx, key, k, id, f.sc - halfW, f.sc + halfW, y0, y1, Q(d0, tx), Q(d1 - tilt, tx), Q(d1 + tilt, tx), d0,
                double.NegativeInfinity, double.NegativeInfinity, double.PositiveInfinity, bot, -1, T, f, pivotX, pivotZ, codeA, into, tris);
        }


        static bool WallAt(StrataMap m, bool xLine, int line, int s, out Wall w) =>
            xLine ? StrataRules.EastWall(m, line - m.x0 - 1, s - m.z0, out w) : StrataRules.SouthWall(m, s - m.x0, line - m.z0 - 1, out w);

        static bool PerpAt(StrataMap m, bool xLine, int line, int e, bool plus, out Wall w)
        {
            int start = plus ? line : line - 1;
            return xLine ? StrataRules.SouthWall(m, start - m.x0, e - m.z0 - 1, out w) : StrataRules.EastWall(m, e - m.x0 - 1, start - m.z0, out w);
        }

        static End Classify(StrataMap m, bool xLine, int line, int e, int n, int u, RockStyle[] rocks, out double otherJut, out double cornerBot)
        {
            otherJut = 0;
            cornerBot = double.MaxValue;
            int axis = xLine ? 2 : 0;
            if (PerpAt(m, xLine, line, e, n < 0, out var p) && SideNormal[p.side, axis] == u) { cornerBot = Math.Min(p.b0, p.b1); return End.Outer; }
            if (PerpAt(m, xLine, line, e, n > 0, out p) && SideNormal[p.side, axis] == -u && Eligible(m, p, rocks))
            {
                otherJut = rocks[p.style].jut;
                return End.Inner;
            }
            return End.Free;
        }

        static void AddStraight(StrataMap m, Wall w, RockStyle[] rocks, double pivotX, double pivotZ, float codeA, MeshData into, List<int> tris)
        {
            var st = rocks[w.style];
            double tx = st.texel > 0 ? st.texel : 1.0 / 16;
            bool xLine = w.side == 1 || w.side == 3;
            int line = xLine ? w.x0 : w.z0, sa = xLine ? w.z0 : w.x0;
            int n = xLine ? SideNormal[w.side, 0] : SideNormal[w.side, 2];
            double T = w.t0;
            uint key = Mix(Mix((uint)(xLine ? 1 : 2) * 0x27d4eb2fu ^ (uint)w.side) ^ Mix((uint)line * 0x9E3779B1u ^ (uint)Math.Round(T * 1000)));
            double size = Math.Max(0.3, st.size), panelW = size * 2.6;
            int reach = (int)Math.Ceiling(panelW * 2) + 2;
            bool Same(Wall o) => o.side == w.side && o.style == w.style && Math.Abs(o.t0 - T) < 1e-4 && Eligible(m, o, rocks);
            var frame = xLine ? new Frame { cx = line, cz = 0, tx = 0, tz = 1, nx = n, nz = 0, sc = 0 } : new Frame { cx = 0, cz = line, tx = 1, tz = 0, nx = 0, nz = n, sc = 0 };

            var bots = new double[reach * 2 + 1];
            for (int k = 0; k < bots.Length; k++) bots[k] = double.MaxValue;
            bots[reach] = Math.Min(w.b0, w.b1);
            int left = sa, right = sa + 1;
            bool farL = true, farR = true;
            for (int k = 1; k <= reach; k++)
            {
                if (WallAt(m, xLine, line, sa - k, out var o) && Same(o)) { left = sa - k; bots[reach - k] = Math.Min(o.b0, o.b1); }
                else { farL = false; break; }
            }
            for (int k = 1; k <= reach; k++)
            {
                if (WallAt(m, xLine, line, sa + k, out var o) && Same(o)) { right = sa + k + 1; bots[reach + k] = Math.Min(o.b0, o.b1); }
                else { farR = false; break; }
            }

            double jL = 0, jR = 0, cbL = double.MaxValue, cbR = double.MaxValue;
            End endL = farL ? End.Far : Classify(m, xLine, line, left, n, -1, rocks, out jL, out cbL);
            End endR = farR ? End.Far : Classify(m, xLine, line, right, n, 1, rocks, out jR, out cbR);
            double runL = left, runR = right;
            bool owner = !xLine;
            if (!owner && endL == End.Inner) runL += Q(jL * Deep, tx) + tx;
            if (!owner && endR == End.Inner) runR -= Q(jR * Deep, tx) + tx;
            if (runR - runL < 4 * tx) return;
            bool extL = owner && endL == End.Outer, extR = owner && endR == End.Outer;

            double Bottom(double s0, double s1)
            {
                double bot = double.MaxValue;
                for (int s = (int)Math.Floor(s0); s < (int)Math.Ceiling(s1); s++)
                {
                    int at = s - sa + reach;
                    if (at >= 0 && at < bots.Length) bot = Math.Min(bot, bots[at]);
                }
                return bot == double.MaxValue ? bots[reach] : bot;
            }

            double top = T - 2 * tx, minPanel = size * 0.6;
            double phase = H(key, 0, 0, 71) * panelW;
            double Pd(int j) => Q(phase + j * panelW + panelW * (0.2 + 0.6 * H(key, j, 0, 70)), tx);
            var panels = new List<(int j, double s0, double s1)>();
            for (int j = (int)Math.Floor((runL - phase) / panelW) - 1, j1 = (int)Math.Ceiling((runR - phase) / panelW) + 1; j <= j1; j++)
            {
                double s0 = Math.Max(Pd(j), runL), s1 = Math.Min(Pd(j + 1), runR);
                if (s1 - s0 > 1e-6) panels.Add((j, s0, s1));
            }
            if (panels.Count > 1 && !farL && panels[0].s1 - panels[0].s0 < minPanel) { var b = panels[1]; panels[1] = (b.j, panels[0].s0, b.s1); panels.RemoveAt(0); }
            int last = panels.Count - 1;
            if (panels.Count > 1 && !farR && panels[last].s1 - panels[last].s0 < minPanel) { var b = panels[last - 1]; panels[last - 1] = (b.j, b.s0, panels[last].s1); panels.RemoveAt(last); }

            void Leaf(int j, int id, double s0, double s1, double y0, double y1, double g)
            {
                double c = (s0 + s1) / 2;
                if (c < sa || c >= sa + 1) return;
                double bot = Bottom(s0, s1);
                if (y1 <= bot + tx) return;
                bool eL = extL && Math.Abs(s0 - runL) < 1e-6 && y0 >= cbL - 2 * tx, eR = extR && Math.Abs(s1 - runR) < 1e-6 && y0 >= cbR - 2 * tx;
                bool high = Math.Abs(y1 - top) < 1e-6;
                if (!high && !eL && !eR && H(key, j, id, 9) < st.erosion * 0.08) return;

                double gL = high ? 0 : tx * Math.Floor(H(key, j, id, 4) * 1.999), gR = high ? 0 : tx * Math.Floor(H(key, j, id, 5) * 1.999);
                if (!high && H(key, j, id, 18) < 0.1) gR += tx * (2 + Math.Floor(H(key, j, id, 19) * 2.999));
                double gT = high ? 0 : tx * Math.Floor(H(key, j, id, 6) * 1.999);
                double jg = 1 + (g - 1) * 0.75;
                double D = st.jut * jg * (0.25 + 0.75 * Math.Pow(H(key, j, id, 7), 0.7));
                if (H(key, j, id, 17) < 0.12) D *= 1.35;
                D = Math.Max(2 * tx, Q(Math.Min(D, st.jut * Deep), tx));
                double tilt = Q((H(key, j, id, 8) - 0.5) * st.erosion * st.jut * 1.2, tx);
                double Dt = Math.Max(tx, D + tilt), Db = Math.Max(tx, D - tilt);
                double a0 = eL ? s0 - D : s0 + gL, a1 = eR ? s1 + D : s1 - gR;
                int cap = -1;
                double b1 = y1 - gT;
                if (high)
                {
                    double r = H(key, j, id, 24);
                    b1 = TopOf(r, H(key, j, id, 25), T, tx);
                    cap = GroundLayer(m, xLine ? line - n * 0.5 : c, xLine ? c : line - n * 0.5);
                }
                if (a1 - a0 < 3 * tx || b1 - y0 < 3 * tx) return;
                bool ramp = high && !eL && !eR;
                Octagon(st.erosion, tx, key, j, id, a0, a1, y0, b1, ramp ? -0.3 : 0, Db, Dt, 0, T, eL ? s0 : double.NegativeInfinity, eR ? s1 : double.PositiveInfinity,
                    bot, cap, T, frame, pivotX, pivotZ, codeA, into, tris, ramp ? T - 0.5 * tx : double.PositiveInfinity);
            }

            void Split(int j, int id, double s0, double s1, double y0, double y1, int depth)
            {
                double wd = s1 - s0, h = y1 - y0;
                double g = 1 + 0.08 * Math.Min(5.0, T - y1);
                double bw = size * 1.15 * g, bh = size * 0.75 * g;
                bool done = (wd <= bw && h <= bh) || (wd <= bw * 1.5 && h <= bh * 1.4 && H(key, j, id, 72) < 0.22);
                if (depth >= 14 || done) { Leaf(j, id, s0, s1, y0, y1, g); return; }
                bool along = wd / bw > h / bh;
                if (wd > bw * 0.6 && h > bh * 0.6 && H(key, j, id, 73) < 0.15) along = !along;
                double fr = 0.3 + 0.4 * H(key, j, id, 74);
                double cut = along ? Q(s0 + wd * fr, tx) : Q(y0 + h * fr, tx);
                if (along ? (cut - s0 < 3 * tx || s1 - cut < 3 * tx) : (cut - y0 < 3 * tx || y1 - cut < 3 * tx)) { Leaf(j, id, s0, s1, y0, y1, g); return; }
                if (along) { Split(j, id * 2, s0, cut, y0, y1, depth + 1); Split(j, id * 2 + 1, cut, s1, y0, y1, depth + 1); }
                else { Split(j, id * 2, s0, s1, cut, y1, depth + 1); Split(j, id * 2 + 1, s0, s1, y0, cut, depth + 1); }
            }

            foreach (var (j, s0, s1) in panels)
            {
                if (s1 < sa - size * 2 || s0 > sa + 1 + size * 2) continue;
                double yBot = Q(Bottom(s0, s1) - 0.25, tx);
                if (top - yBot < 2 * tx) continue;
                Split(j, 1, s0, s1, yBot, top, 0);
            }

            double wb = Math.Min(w.b0, w.b1);
            if (T - wb < 0.45) return;
            for (double a = sa + H(key, sa, 0, 40) * 1.2; a < sa + 1; a += 0.8 + 1.4 * H(key, sa, (int)(a * 100), 41))
            {
                int rid = 5000 + (int)Math.Round(a * 100);
                if (H(key, sa, rid, 42) > 0.7) continue;
                double rw = 0.32 + 0.5 * H(key, sa, rid, 43), rh = 0.18 + 0.4 * H(key, sa, rid, 44) * H(key, sa, rid, 44), rd = 0.35 + 0.45 * H(key, sa, rid, 45);
                var f = frame; f.sc = a;
                double d0 = st.jut * 0.55 - rd * 0.3;
                Rubble(st, tx, key, sa, rid, rw * 0.5, Q(wb - 0.15, tx), Q(wb + rh, tx), d0, d0 + rd, T, wb, f, pivotX, pivotZ, codeA, into, tris);
            }
        }


        struct Seg
        {
            public int vx, vz, dx, dz;
            public Wall w;
            public bool Is(Seg o) => vx == o.vx && vz == o.vz && dx == o.dx && dz == o.dz;
            public int Dir => dx > 0 ? 0 : dx < 0 ? 1 : dz > 0 ? 2 : 3;
            public double Bottom => Math.Min(w.b0, w.b1);
        }

        static Seg Orient(Wall w)
        {
            int nx = SideNormal[w.side, 0], nz = SideNormal[w.side, 2];
            var s = new Seg { dx = nz, dz = -nx, w = w };
            if (w.x1 - w.x0 == s.dx && w.z1 - w.z0 == s.dz) { s.vx = w.x0; s.vz = w.z0; }
            else { s.vx = w.x1; s.vz = w.z1; }
            return s;
        }

        static bool Edge(StrataMap m, int vx, int vz, int dx, int dz, out Wall w)
        {
            if (dz == 0) return StrataRules.SouthWall(m, Math.Min(vx, vx + dx) - m.x0, vz - m.z0 - 1, out w);
            return StrataRules.EastWall(m, vx - m.x0 - 1, Math.Min(vz, vz + dz) - m.z0, out w);
        }

        static bool Link(StrataMap m, RockStyle[] rocks, Wall like, int vx, int vz, int dx, int dz, out Seg s)
        {
            s = default;
            if (!Edge(m, vx, vz, dx, dz, out var w)) return false;
            if (w.style != like.style || Math.Abs(w.t0 - like.t0) > 1e-4 || !Eligible(m, w, rocks)) return false;
            s = Orient(w);
            return s.vx == vx && s.vz == vz && s.dx == dx && s.dz == dz;
        }

        static bool Next(StrataMap m, RockStyle[] rocks, Seg a, out Seg b)
        {
            int ex = a.vx + a.dx, ez = a.vz + a.dz, nx = -a.dz, nz = a.dx;
            if (Link(m, rocks, a.w, ex, ez, -nx, -nz, out b)) return true;
            if (Link(m, rocks, a.w, ex, ez, a.dx, a.dz, out b)) return true;
            return Link(m, rocks, a.w, ex, ez, nx, nz, out b);
        }

        static bool Prev(StrataMap m, RockStyle[] rocks, Seg b, out Seg a)
        {
            int nx = -b.dz, nz = b.dx;
            for (int k = 0; k < 3; k++)
            {
                int cx = k == 0 ? b.dx : k == 1 ? nx : -nx, cz = k == 0 ? b.dz : k == 1 ? nz : -nz;
                if (Link(m, rocks, b.w, b.vx - cx, b.vz - cz, cx, cz, out a) && Next(m, rocks, a, out var c) && c.Is(b)) return true;
            }
            a = default;
            return false;
        }

        static float Hs(uint key, Seg s) => H(key, s.vx, s.vz, 900 + s.Dir);

        static bool IsBreak(uint key, Seg s, bool hasPrev, Seg prev, bool hasNext, Seg next)
        {
            if (!hasPrev) return true;
            float h = Hs(key, s);
            return h < Hs(key, prev) && (!hasNext || h < Hs(key, next));
        }

        static double VN(double x, double z, uint key)
        {
            int xi = (int)Math.Floor(x), zi = (int)Math.Floor(z);
            double fx = x - xi, fz = z - zi;
            fx = fx * fx * (3 - 2 * fx); fz = fz * fz * (3 - 2 * fz);
            double a = H(key, xi, zi, 5), b = H(key, xi + 1, zi, 5), c = H(key, xi, zi + 1, 5), d = H(key, xi + 1, zi + 1, 5);
            double ab = a + (b - a) * fx, cd = c + (d - c) * fx;
            return (ab + (cd - ab) * fz) * 2 - 1;
        }

        static double Wander(RockStyle st, uint key, double x, double z, double y)
        {
            if (st.wander <= 0) return 0;
            double lam = Math.Max(1.5, st.size * 2.2);
            double n1 = VN(x / lam, z / lam, key), n2 = VN(x / (lam * 0.45) + 11.3, z / (lam * 0.45) + y / 1.7, key ^ 0x51ED27u);
            return st.wander * Math.Max(0, 0.55 + 0.45 * n1 + 0.25 * n2);
        }

        sealed class Curve
        {
            public double[] x, z, tx, tz, arc;
            public int count;

            public void At(double a, out double px, out double pz, out double ux, out double uz, out double u)
            {
                int lo = 0, hi = count - 1;
                while (hi - lo > 1) { int mid = (lo + hi) >> 1; if (arc[mid] <= a) lo = mid; else hi = mid; }
                double span = arc[hi] - arc[lo], f = span > 1e-9 ? Math.Max(0, Math.Min(1, (a - arc[lo]) / span)) : 0;
                px = x[lo] + (x[hi] - x[lo]) * f; pz = z[lo] + (z[hi] - z[lo]) * f;
                ux = tx[lo] + (tx[hi] - tx[lo]) * f; uz = tz[lo] + (tz[hi] - tz[lo]) * f;
                double l = Math.Sqrt(ux * ux + uz * uz);
                if (l > 1e-9) { ux /= l; uz /= l; }
                u = (lo + f) * Step;
            }
        }

        static Curve Smooth(List<Seg> segs, bool cyclic)
        {
            int n = segs.Count, k = cyclic ? n * PerSeg : n * PerSeg + 1;
            var qx = new double[k]; var qz = new double[k];
            for (int i = 0; i < k; i++)
            {
                int si = Math.Min(i / PerSeg, n - 1);
                double f = (i - si * PerSeg) * Step;
                qx[i] = segs[si].vx + segs[si].dx * f; qz[i] = segs[si].vz + segs[si].dz * f;
            }
            int r = (int)Math.Ceiling(3 * Sigma / Step);
            var wt = new double[r + 1];
            for (int j = 0; j <= r; j++) wt[j] = Math.Exp(-(j * Step) * (j * Step) / (2 * Sigma * Sigma));
            double Sx(int i) => cyclic ? qx[((i % k) + k) % k] : i < 0 ? 2 * qx[0] - qx[Math.Min(-i, k - 1)] : i >= k ? 2 * qx[k - 1] - qx[Math.Max(0, 2 * (k - 1) - i)] : qx[i];
            double Sz(int i) => cyclic ? qz[((i % k) + k) % k] : i < 0 ? 2 * qz[0] - qz[Math.Min(-i, k - 1)] : i >= k ? 2 * qz[k - 1] - qz[Math.Max(0, 2 * (k - 1) - i)] : qz[i];
            int cnt = cyclic ? k + 1 : k;
            var c = new Curve { count = cnt, x = new double[cnt], z = new double[cnt], tx = new double[cnt], tz = new double[cnt], arc = new double[cnt] };
            for (int i = 0; i < k; i++)
            {
                double ax = 0, az = 0, ws = 0;
                for (int j = -r; j <= r; j++) { double wv = wt[Math.Abs(j)]; ax += Sx(i + j) * wv; az += Sz(i + j) * wv; ws += wv; }
                c.x[i] = ax / ws; c.z[i] = az / ws;
            }
            if (cyclic) { c.x[k] = c.x[0]; c.z[k] = c.z[0]; }
            for (int i = 0; i < cnt; i++)
            {
                int a = cyclic ? ((i - 1) % k + k) % k : Math.Max(0, i - 1), b = cyclic ? (i + 1) % k : Math.Min(cnt - 1, i + 1);
                double ux = c.x[b] - c.x[a], uz = c.z[b] - c.z[a], l = Math.Sqrt(ux * ux + uz * uz);
                var sg = segs[Math.Min((i % k) / PerSeg, n - 1)];
                c.tx[i] = l > 1e-9 ? ux / l : sg.dx;
                c.tz[i] = l > 1e-9 ? uz / l : sg.dz;
                c.arc[i] = i == 0 ? 0 : c.arc[i - 1] + Math.Sqrt((c.x[i] - c.x[i - 1]) * (c.x[i] - c.x[i - 1]) + (c.z[i] - c.z[i - 1]) * (c.z[i] - c.z[i - 1]));
            }
            return c;
        }

        static void AddSmooth(StrataMap m, Wall w, RockStyle[] rocks, double pivotX, double pivotZ, float codeA, MeshData into, List<int> tris)
        {
            var st = rocks[w.style];
            double tx = st.texel > 0 ? st.texel : 1.0 / 16;
            double T = w.t0;
            uint key = Mix((uint)Math.Round(T * 1000) * 0x9E3779B1u ^ Mix((uint)w.style + 0x51ED27u));
            var s0 = Orient(w);
            bool hasPrev = Prev(m, rocks, s0, out var p0), hasNext = Next(m, rocks, s0, out var n0);
            if (!IsBreak(key, s0, hasPrev, p0, hasNext, n0)) return;

            var panel = new List<Seg> { s0 };
            bool loop = false;
            {
                var cur = s0; bool more = hasNext; var nxt = n0;
                while (more && panel.Count < MaxPanel)
                {
                    if (nxt.Is(s0)) { loop = true; break; }
                    bool nh = Next(m, rocks, nxt, out var nn);
                    if (IsBreak(key, nxt, true, cur, nh, nn)) break;
                    panel.Add(nxt);
                    cur = nxt; more = nh; nxt = nn;
                }
            }

            List<Seg> segs;
            int ua, ub;
            bool cyclic = loop;
            if (cyclic) { segs = panel; ua = 0; ub = panel.Count; }
            else
            {
                var ring = new List<Seg>(panel);
                var probe = panel[panel.Count - 1];
                for (int k = 0; k < 2 * Support + 2 && Next(m, rocks, probe, out var pn); k++)
                {
                    if (pn.Is(s0)) { cyclic = true; break; }
                    ring.Add(pn); probe = pn;
                }
                if (cyclic) { segs = ring; ua = 0; ub = panel.Count; }
                else
                {
                    segs = new List<Seg>();
                    var before = new List<Seg>();
                    var b = p0; bool hb = hasPrev;
                    while (hb && before.Count < Support) { before.Add(b); hb = Prev(m, rocks, b, out var pb); b = pb; }
                    before.Reverse();
                    segs.AddRange(before);
                    ua = segs.Count;
                    segs.AddRange(panel);
                    ub = segs.Count;
                    var a = panel[panel.Count - 1];
                    for (int k = 0; k < Support && Next(m, rocks, a, out var na); k++) { segs.Add(na); a = na; }
                }
            }

            var curve = Smooth(segs, cyclic);
            double As = curve.arc[Math.Min(ua * PerSeg, curve.count - 1)], Ae = curve.arc[Math.Min(ub * PerSeg, curve.count - 1)];
            double Lp = Ae - As;
            if (Lp < 4 * tx) return;

            double Bottom(double u0, double u1)
            {
                double bot = double.MaxValue;
                int i0 = Math.Max(0, (int)Math.Floor(u0 - 1e-6)), i1 = Math.Min(segs.Count - 1, (int)Math.Ceiling(u1 + 1e-6) - 1);
                for (int i = i0; i <= i1; i++) bot = Math.Min(bot, segs[i % segs.Count].Bottom);
                return bot == double.MaxValue ? segs[Math.Max(0, Math.Min(segs.Count - 1, (int)u0))].Bottom : bot;
            }

            void Cover(double cx, double cz, double ux, double uz, double half, out double front, out double back)
            {
                double nx = -uz, nz = ux;
                front = 0; back = 0;
                for (int i = 0; i <= segs.Count; i++)
                {
                    double vx, vz;
                    if (i < segs.Count) { vx = segs[i].vx; vz = segs[i].vz; }
                    else { vx = segs[i - 1].vx + segs[i - 1].dx; vz = segs[i - 1].vz + segs[i - 1].dz; }
                    double along = (vx - cx) * ux + (vz - cz) * uz;
                    if (Math.Abs(along) > half + 0.6) continue;
                    double d = (vx - cx) * nx + (vz - cz) * nz;
                    front = Math.Max(front, d); back = Math.Min(back, d);
                }
            }

            int kp = s0.vx * 73856093 ^ s0.vz * 19349663 ^ s0.Dir * 83492791;
            double size = Math.Max(0.3, st.size);
            double top = T - 2 * tx;

            void Leaf(int id, double a0, double a1, double y0, double y1, double g)
            {
                double sc = (a0 + a1) * 0.5;
                curve.At(As + sc, out double cx, out double cz, out double ux, out double uz, out _);
                curve.At(As + a0, out _, out _, out _, out _, out double uA);
                curve.At(As + a1, out _, out _, out _, out _, out double uB);
                double bot = Bottom(Math.Min(uA, uB), Math.Max(uA, uB));
                if (y1 <= bot + tx) return;
                bool high = Math.Abs(y1 - top) < 1e-6;
                if (!high && H(key, kp, id, 9) < st.erosion * 0.08) return;
                Cover(cx, cz, ux, uz, (a1 - a0) * 0.5, out double front, out double back);
                var f = new Frame { cx = cx, cz = cz, tx = ux, tz = uz, nx = -uz, nz = ux, sc = sc };

                double gL = high ? 0 : tx * Math.Floor(H(key, kp, id, 4) * 1.999), gR = high ? 0 : tx * Math.Floor(H(key, kp, id, 5) * 1.999);
                if (!high && H(key, kp, id, 18) < 0.1) gR += tx * (2 + Math.Floor(H(key, kp, id, 19) * 2.999));
                double gT = high ? 0 : tx * Math.Floor(H(key, kp, id, 6) * 1.999);
                double jg = 1 + (g - 1) * 0.75;
                double D = st.jut * jg * (0.25 + 0.75 * Math.Pow(H(key, kp, id, 7), 0.7));
                if (H(key, kp, id, 17) < 0.12) D *= 1.35;
                D = Math.Min(D, st.jut * Deep) + Wander(st, key, cx, cz, (y0 + y1) * 0.5);
                D = Math.Max(Math.Max(2 * tx, front + 0.12), Q(D, tx));
                double tilt = Q((H(key, kp, id, 8) - 0.5) * st.erosion * st.jut * 1.2, tx);
                double Dt = Math.Max(front + 0.08, D + tilt), Db = Math.Max(front + 0.08, D - tilt);
                int cap = -1;
                double b1 = y1 - gT;
                if (high)
                {
                    double r = H(key, kp, id, 24);
                    b1 = TopOf(r, H(key, kp, id, 25), T, tx);
                    cap = GroundLayer(m, cx - f.nx * 0.5, cz - f.nz * 0.5);
                }
                curve.At(As + a0, out _, out _, out double u0x, out double u0z, out _);
                curve.At(As + a1, out _, out _, out double u1x, out double u1z, out _);
                double reachD = Math.Max(Dt, Db) + 0.1;
                double bend0 = Math.Abs(ux * u0z - uz * u0x) / Math.Max(0.5, ux * u0x + uz * u0z);
                double bend1 = Math.Abs(ux * u1z - uz * u1x) / Math.Max(0.5, ux * u1x + uz * u1z);
                double c0 = a0 + gL - Math.Min(0.3, reachD * bend0), c1 = a1 - gR + Math.Min(0.3, reachD * bend1);
                if (c1 - c0 < 3 * tx || b1 - y0 < 3 * tx) return;
                Octagon(st.erosion, tx, key, kp, id, c0, c1, y0, b1, Q(Math.Min(-0.25, back - 0.15), tx), Db, Dt, 0, T,
                    double.NegativeInfinity, double.PositiveInfinity, bot, cap, T, f, pivotX, pivotZ, codeA, into, tris, high ? T - 0.5 * tx : double.PositiveInfinity);
            }

            double Curl(double a0, double a1)
            {
                double most = 0;
                for (double a = a0; a <= a1 + 1e-6; a += 0.35)
                {
                    curve.At(As + Math.Max(0, a - 0.4), out _, out _, out double px, out double pz, out _);
                    curve.At(As + Math.Min(Lp, a + 0.4), out _, out _, out double qx, out double qz, out _);
                    most = Math.Max(most, Math.Acos(Math.Max(-1, Math.Min(1, px * qx + pz * qz))) / 0.8);
                }
                return most;
            }

            void Split(int id, double a0, double a1, double y0, double y1, int depth)
            {
                double wd = a1 - a0, h = y1 - y0;
                double g = 1 + 0.08 * Math.Min(5.0, T - y1);
                double bw = size * 1.15 * g / (1 + 2.5 * Curl(a0, a1)), bh = size * 0.75 * g;
                bool done = (wd <= bw && h <= bh) || (wd <= bw * 1.5 && h <= bh * 1.4 && H(key, kp, id, 72) < 0.22);
                if (depth >= 14 || done) { Leaf(id, a0, a1, y0, y1, g); return; }
                bool along = wd / bw > h / bh;
                if (wd > bw * 0.6 && h > bh * 0.6 && H(key, kp, id, 73) < 0.15) along = !along;
                double fr = 0.3 + 0.4 * H(key, kp, id, 74);
                double cut = along ? Q(a0 + wd * fr, tx) : Q(y0 + h * fr, tx);
                if (along ? (cut - a0 < 3 * tx || a1 - cut < 3 * tx) : (cut - y0 < 3 * tx || y1 - cut < 3 * tx)) { Leaf(id, a0, a1, y0, y1, g); return; }
                if (along) { Split(id * 2, a0, cut, y0, y1, depth + 1); Split(id * 2 + 1, cut, a1, y0, y1, depth + 1); }
                else { Split(id * 2, a0, a1, cut, y1, depth + 1); Split(id * 2 + 1, a0, a1, y0, cut, depth + 1); }
            }

            double minBot = double.MaxValue;
            for (int i = ua; i < ub; i++) minBot = Math.Min(minBot, segs[i].Bottom);
            double yBot = Q(minBot - 0.25, tx);
            if (top - yBot >= 2 * tx) Split(1, 0, Lp, yBot, top, 0);

            for (double a = H(key, kp, 0, 40) * 1.2; a < Lp; a += 0.8 + 1.4 * H(key, kp, (int)Math.Round(a * 100), 41))
            {
                int rid = 5000 + (int)Math.Round(a * 100);
                if (H(key, kp, rid, 42) > 0.7) continue;
                curve.At(As + a, out double cx, out double cz, out double ux, out double uz, out double u);
                double bot = Bottom(u, u);
                if (T - bot < 0.45) continue;
                double rw = 0.32 + 0.5 * H(key, kp, rid, 43), rh = 0.18 + 0.4 * H(key, kp, rid, 44) * H(key, kp, rid, 44), rd = 0.35 + 0.45 * H(key, kp, rid, 45);
                Cover(cx, cz, ux, uz, rw * 0.5, out double front, out _);
                double face = Math.Max(front + 0.1, st.jut * 0.55) + Wander(st, key, cx, cz, bot);
                var f = new Frame { cx = cx, cz = cz, tx = ux, tz = uz, nx = -uz, nz = ux, sc = 0 };
                double d0 = face - rd * 0.3;
                Rubble(st, tx, key, kp, rid, rw * 0.5, Q(bot - 0.15, tx), Q(bot + rh, tx), d0, d0 + rd, T, bot, f, pivotX, pivotZ, codeA, into, tris);
            }
        }


        struct Frame { public double cx, cz, tx, tz, nx, nz, sc; }

        static List<double[]> Clip(List<double[]> poly, int axis, double value, bool keepAbove)
        {
            var o = new List<double[]>();
            if (double.IsInfinity(value)) { if ((value < 0) == keepAbove) o.AddRange(poly); return o; }
            for (int i = 0; i < poly.Count; i++)
            {
                var p = poly[i]; var q = poly[(i + 1) % poly.Count];
                bool inP = keepAbove ? p[axis] >= value : p[axis] <= value, inQ = keepAbove ? q[axis] >= value : q[axis] <= value;
                if (inP) o.Add(p);
                if (inP != inQ)
                {
                    double t = (value - p[axis]) / (q[axis] - p[axis]);
                    o.Add(new[] { p[0] + (q[0] - p[0]) * t, p[1] + (q[1] - p[1]) * t, p[2] + (q[2] - p[2]) * t });
                }
            }
            return o;
        }

        static void Octagon(double e, double tx, uint key, int k, int id, double a0, double a1, double b0, double b1, double dB, double Db, double Dt, double dRef,
            double clipY, double backL, double backR, double bot, int cap, double T, Frame f, double pivotX, double pivotZ, float codeA, MeshData into, List<int> tris, double rampY = double.PositiveInfinity)
        {
            double bw = a1 - a0, bh = b1 - b0;
            double it = tx * Math.Round(1.5 + e * 4 * H(key, k, id, 10) + 1.5 * H(key, k, id, 13));
            double ib = tx * Math.Round(1 + 1.5 * H(key, k, id, 14));
            double il = tx * Math.Round(1 + e * 2.5 * H(key, k, id, 11)), ir = tx * Math.Round(1 + e * 2.5 * H(key, k, id, 15));
            double capH = Math.Floor(bh * 0.35 / tx) * tx, capW = Math.Floor(bw * 0.35 / tx) * tx;
            it = Math.Min(it, capH); ib = Math.Min(ib, capH); il = Math.Min(il, capW); ir = Math.Min(ir, capW);
            if (cap >= 0) it = Math.Min(it, tx);
            double room = Math.Min(Dt, Db) - Math.Max(dB, dRef);
            double bd = Math.Min(Math.Floor(Math.Max(0, room) / tx) * tx, tx * Math.Round(1.5 + 1.5 * H(key, k, id, 16)));
            if (bd <= 0) it = ib = il = ir = 0;
            double bulge = Math.Min(bw - il - ir, bh - ib - it) * (0.16 + 0.22 * H(key, k, id, 30)) * (0.6 + 0.8 * e);
            double Dm = Math.Max(1e-3, Math.Max(Dt, Db) + bulge - dRef);
            float seed = Mathf.Floor(H(key, k, id, 12) * 4096f) / 4096f;
            var t0 = new Vector2(StrataMesher.U5(T), StrataMesher.U5(bot));
            var t1 = new Vector4((float)b1, (float)b0, (float)Math.Max(Dt, Db), cap >= 0 ? cap + 1 : 0);

            Vector3 G(double s, double y, double d)
            {
                double ds = s - f.sc;
                double x = f.cx + f.tx * ds + f.nx * d, z = f.cz + f.tz * ds + f.nz * d;
                return new Vector3((float)(x - pivotX), (float)y, (float)-(z - pivotZ));
            }
            Vector3 Dir(double ds, double dy, double dd)
            {
                double x = f.tx * ds + f.nx * dd, z = f.tz * ds + f.nz * dd;
                return new Vector3((float)x, (float)dy, (float)-z);
            }
            Color C(double d) => new Color(codeA, seed, (float)Math.Max(0, Math.Min(1, (d - dRef) / Dm)), 0f);
            void Poly(IList<double[]> pts, Vector3 hint)
            {
                if (pts.Count < 3) return;
                var P = new Vector3[pts.Count];
                for (int i = 0; i < pts.Count; i++) P[i] = G(pts[i][0], pts[i][1], pts[i][2]);
                var nrm = Vector3.zero;
                for (int i = 1; i + 1 < P.Length; i++) nrm += Vector3.Cross(P[i] - P[0], P[i + 1] - P[0]);
                if (nrm.sqrMagnitude < 1e-12f) return;
                nrm.Normalize();
                bool same = Vector3.Dot(nrm, hint) >= 0;
                if (!same) nrm = -nrm;
                int b = into.VertexCount;
                for (int i = 0; i < P.Length; i++) into.Add(P[i], nrm, t0, C(pts[i][2]), t1);
                for (int i = 1; i + 1 < P.Length; i++)
                {
                    if (same) { tris.Add(b); tris.Add(b + i); tris.Add(b + i + 1); }
                    else { tris.Add(b); tris.Add(b + i + 1); tris.Add(b + i); }
                }
            }
            void Quad(double[] p, double[] q, double[] r, double[] u, Vector3 hint) => Poly(new[] { p, q, r, u }, hint);
            void Tri(double[] p, double[] q, double[] r, Vector3 hint) => Poly(new[] { p, q, r }, hint);

            double[] V(double s, double y, double d) => new[] { s, y, d };
            double Depth(double y) => Db + (Dt - Db) * Math.Max(0, Math.Min(1, (y - b0) / bh));

            double cmax = Math.Min(bw, bh) * 0.4;
            double Ch(int j, double fct) => Q(Math.Min(cmax, cmax * fct * Math.Pow(H(key, k, id, 60 + j), 1.2) * (0.3 + 0.7 * e)), tx);
            double cbx0 = Ch(0, 0.8), cby0 = Ch(1, 0.8), cbx1 = Ch(2, 0.8), cby1 = Ch(3, 0.8);
            double ctx1 = Ch(4, 1.3), cty1 = Ch(5, 1.3), ctx0 = Ch(6, 1.3), cty0 = Ch(7, 1.3);
            if (cap >= 0 && b1 > T + 2.5 * tx)
            {
                double hm = b1 - T;
                cty0 = cty1 = Q(Math.Min(hm, Math.Max(tx, bh - 2 * tx)), tx);
                ctx0 = ctx1 = Q(Math.Min(hm * 1.8, bw * 0.35), tx);
            }
            else if (cap >= 0) { cty0 = Math.Min(cty0, 2 * tx); cty1 = Math.Min(cty1, 2 * tx); }
            var os = new[] { a0 + cbx0, a1 - cbx1, a1, a1, a1 - ctx1, a0 + ctx0, a0, a0 };
            var oy = new[] { b0, b0, b0 + cby1, b1 - cty1, b1, b1, b1 - cty0, b0 + cby0 };
            const int NP = 8;
            double cs = (a0 + a1) * 0.5 + (il - ir) * 0.5, cy = (b0 + b1) * 0.5 + (ib - it) * 0.5;
            double sx = (bw - il - ir) / bw, sy = (bh - ib - it) / bh;
            var O0 = new double[NP][]; var O1 = new double[NP][]; var I = new double[NP][]; var M = new double[NP][];
            double js = (bw - il - ir) * 0.08, jy = (bh - ib - it) * 0.08;
            for (int q = 0; q < NP; q++)
            {
                O0[q] = V(os[q], Math.Min(oy[q], rampY), dB);
                O1[q] = V(os[q], oy[q], Depth(oy[q]) - bd);
                double isx = cs + (os[q] - (a0 + a1) * 0.5) * sx, isy = cy + (oy[q] - (b0 + b1) * 0.5) * sy;
                I[q] = V(isx, isy, Depth(isy));
                double ms = cs + (isx - cs) * 0.58 + (H(key, k, id, 70 + q) - 0.5) * js, my = cy + (isy - cy) * 0.58 + (H(key, k, id, 80 + q) - 0.5) * jy;
                M[q] = V(ms, my, Depth(my) + bulge * (0.5 + 0.4 * H(key, k, id, 100 + q)) * (my > cy ? 1.0 : 0.85));
            }
            var Ct = V(cs + (H(key, k, id, 110) - 0.5) * js * 2, cy + (H(key, k, id, 111) - 0.2) * jy * 2, Depth(cy) + bulge);
            var fwd = Dir(0, 0, 1);
            for (int q = 0; q < NP; q++)
            {
                int r = (q + 1) % NP;
                double es = os[r] - os[q], ey = oy[r] - oy[q];
                if (Math.Abs(es) + Math.Abs(ey) < 1e-9) continue;
                double ol = Math.Sqrt(es * es + ey * ey), ox = ey / ol, oyy = -es / ol;
                Quad(O0[q], O0[r], O1[r], O1[q], Dir(ox, oyy, 0));
                if (bd > 0) Quad(O1[q], O1[r], I[r], I[q], Dir(ox, oyy, 1));
            }
            for (int q = 0; q < NP; q++)
            {
                int r = (q + 1) % NP;
                if (H(key, k, id, 120 + q) < 0.5) { Tri(I[q], I[r], M[r], fwd); Tri(I[q], M[r], M[q], fwd); }
                else { Tri(I[q], I[r], M[q], fwd); Tri(I[r], M[r], M[q], fwd); }
                Tri(M[q], M[r], Ct, fwd);
            }

            var outline = new List<double[]>(O0);
            var back = Dir(0, 0, -1);
            Poly(Clip(Clip(Clip(outline, 0, backL, true), 0, backR, false), 1, clipY, true), back);
            if (!double.IsInfinity(backL)) Poly(Clip(outline, 0, backL, false), back);
            if (!double.IsInfinity(backR)) Poly(Clip(outline, 0, backR, true), back);
        }
    }
}
