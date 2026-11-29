using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace ConsoleHub
{
    /// <summary>
    /// 3D-Modelle der Hüllen und Module: aus einem 2D-Umriss extrudiert, mit gefasten Kanten.
    /// Hüllen: gerundete Ecken je Format (DVD, Blu-ray, Switch, DS, PSP, CD-Jewel-Case).
    /// Module: Originalkontur (N64 mit Schultern und Griffstufen, SNES mit Griffmulden, Game Boy mit abgeschrägter Ecke ...).
    /// Jede Form wird einmal berechnet, eingefroren und von allen Hüllen geteilt -> kaum Leistungskosten.
    /// </summary>
    internal class CaseModel
    {
        public MeshGeometry3D Front, Back, Spine, Band, Bevel, Frame, Glare;
        public double W, H, D;

        private static readonly Dictionary<string, CaseModel> cache = new Dictionary<string, CaseModel>();

        public static CaseModel For(CaseStyle st)
        {
            lock (cache)
            {
                if (cache.TryGetValue(st.Key, out var m)) return m;
                m = Build(st);
                cache[st.Key] = m;
                return m;
            }
        }

        // ---------------- Umrisse ----------------
        private static List<Point> RoundedRect(double w, double h, double r, int seg = 6)
        {
            var pts = new List<Point>();
            r = Math.Max(0.0005, Math.Min(r, Math.Min(w, h) / 2 - 0.0005));
            void Arc(double cx, double cy, double a0)
            {
                for (int i = 0; i <= seg; i++)
                {
                    var a = (a0 + 90.0 * i / seg) * Math.PI / 180;
                    pts.Add(new Point(cx + r * Math.Cos(a), cy + r * Math.Sin(a)));
                }
            }
            Arc(w / 2 - r, -h / 2 + r, -90);
            Arc(w / 2 - r, h / 2 - r, 0);
            Arc(-w / 2 + r, h / 2 - r, 90);
            Arc(-w / 2 + r, -h / 2 + r, 180);
            return pts;
        }

        /// <summary>Umriss in Millimetern (Ursprung unten links, gegen den Uhrzeigersinn) auf Weltmaße skalieren und zentrieren.</summary>
        private static List<Point> Mm(double wmm, double hmm, double W, double H, params double[] xy)
        {
            var pts = new List<Point>();
            for (int i = 0; i + 1 < xy.Length; i += 2)
                pts.Add(new Point((xy[i] / wmm - 0.5) * W, (xy[i + 1] / hmm - 0.5) * H));
            return pts;
        }

        /// <summary>Kreisbogen in mm-Koordinaten als Punktliste (für Ecken und Griffmulden).</summary>
        private static double[] ArcMm(double cx, double cy, double r, double a0, double a1, int seg)
        {
            var list = new List<double>();
            for (int i = 0; i <= seg; i++)
            {
                var a = (a0 + (a1 - a0) * i / seg) * Math.PI / 180;
                list.Add(cx + r * Math.Cos(a)); list.Add(cy + r * Math.Sin(a));
            }
            return list.ToArray();
        }

        private static double[] Cat(params double[][] parts) => parts.SelectMany(p => p).ToArray();

        private static List<Point> Outline(CaseStyle st)
        {
            double W = st.W, H = st.H;
            switch (st.Key)
            {
                case "n64":
                    // 116 x 75 mm: breite, gerundete Schultern oben, leicht gewölbte Oberkante, Griffstufen an den Seiten
                    return Mm(116, 78, W, H, Cat(
                        new double[] { 5, 0, 111, 0 }, ArcMm(111, 5, 5, -90, 0, 3),
                        new double[] { 116, 46, 114, 48, 114, 56, 116, 58 },
                        ArcMm(103, 62, 13, 0, 75, 5),
                        new double[] { 80, 76.5, 58, 77.5, 36, 76.5 },
                        ArcMm(13, 62, 13, 105, 180, 5),
                        new double[] { 0, 58, 2, 56, 2, 48, 0, 46 },
                        ArcMm(5, 5, 5, 180, 270, 3)));
                case "snes":
                    // Super Famicom / PAL: gerundete Oberseite, runde Griffmulden links und rechts
                    return Mm(128, 89, W, H, Cat(
                        new double[] { 4, 0, 124, 0 }, ArcMm(124, 4, 4, -90, 0, 3),
                        new double[] { 128, 50 }, ArcMm(128, 60, 7, -90, -270, 8),
                        new double[] { 128, 70 }, ArcMm(118, 79, 10, 0, 90, 5),
                        ArcMm(10, 79, 10, 90, 180, 5),
                        new double[] { 0, 70 }, ArcMm(0, 60, 7, 90, -90, 8),
                        new double[] { 0, 50 }, ArcMm(4, 4, 4, 180, 270, 3)));
                case "nes":
                    return Mm(120, 133, W, H, Cat(
                        new double[] { 6, 0, 114, 0 }, ArcMm(114, 4, 4, -90, 0, 3),
                        new double[] { 120, 129 }, ArcMm(116, 129, 4, 0, 90, 3),
                        ArcMm(4, 129, 4, 90, 180, 3), new double[] { 0, 4 }, ArcMm(4, 4, 4, 180, 270, 3)));
                case "gb":
                case "gbc":
                    // Game-Boy-Modul: oben rechts abgeschrägte Ecke
                    return Mm(57, 65, W, H, Cat(
                        new double[] { 2, 0, 55, 0, 57, 2, 57, 57, 51, 65, 2, 65, 0, 63, 0, 2 }));
                case "gba":
                    return Mm(57, 35, W, H, Cat(
                        new double[] { 2, 0, 55, 0, 57, 2, 57, 29 }, ArcMm(52, 30, 5, 10, 90, 4),
                        ArcMm(5, 30, 5, 90, 170, 4), new double[] { 0, 29, 0, 2 }));
                case "md":
                case "32x":
                    // Mega-Drive-Modul: abgeschrägte Schultern oben
                    return Mm(110, 120, W, H, Cat(
                        new double[] { 5, 0, 105, 0, 110, 5, 110, 100, 98, 120, 12, 120, 0, 100, 0, 5 }));
                default:
                    if (st.Form == CaseForm.Cart) return RoundedRect(W, H, 0.05);
                    double r;
                    switch (st.Key)
                    {
                        case "switch": r = 0.05; break;
                        case "3ds": case "ds": r = 0.06; break;
                        case "psp": case "vita": r = 0.055; break;
                        case "apps": r = 0.05; break;
                        default: r = st.Form == CaseForm.Jewel ? 0.008 : 0.035; break;
                    }
                    return RoundedRect(W, H, r);
            }
        }

        // ---------------- Aufbau ----------------
        private static CaseModel Build(CaseStyle st)
        {
            double W = st.W, H = st.H, D = st.D;
            double b = st.Form == CaseForm.Cart ? Math.Min(0.022, D * 0.16) : st.Form == CaseForm.Jewel ? 0.004 : Math.Min(0.009, D * 0.12);
            var outer = Clean(Outline(st));
            if (SignedArea(outer) < 0) outer.Reverse();
            var inner = Offset(outer, -b);
            double zf = D / 2, zb = -D / 2;

            var m = new CaseModel { W = W, H = H, D = D };
            Func<Point, Point> uv = p => new Point((p.X + W / 2) / W, (H / 2 - p.Y) / H);

            // Vorder- und Rückseite (Rückseite gespiegelt, damit Rücken-Texturen passen würden)
            m.Front = Cap(inner, zf, true, uv);
            m.Back = Cap(inner, zb, false, p => new Point(1 - uv(p).X, uv(p).Y));
            // Fasen vorn und hinten
            var bevel = new MeshGeometry3D();
            Ring(bevel, outer, zf - b, inner, zf, +1);
            Ring(bevel, outer, zb + b, inner, zb, -1);
            m.Bevel = bevel;
            // Seitenband: gerade linke/rechte Seite = Rücken (Titel), Rest = Kante
            var spine = new MeshGeometry3D(); var band = new MeshGeometry3D();
            for (int i = 0; i < outer.Count; i++)
            {
                var p0 = outer[i]; var p1 = outer[(i + 1) % outer.Count];
                var d = p1 - p0; if (d.Length < 1e-6) continue;
                var n = new Vector(d.Y, -d.X); n.Normalize();
                var isSpine = st.SpineTitle && Math.Abs(n.X) > 0.97 && Math.Abs(Math.Abs(p0.X) - W / 2) < 0.02;
                if (isSpine)
                {
                    // Rücken-Textur: u entlang der Tiefe, v entlang der Höhe
                    Func<double, double> u = z => n.X < 0 ? (z - zb) / D : (zf - z) / D;
                    Quad(spine, new Point3D(p0.X, p0.Y, zf - b), new Point3D(p1.X, p1.Y, zf - b), new Point3D(p1.X, p1.Y, zb + b), new Point3D(p0.X, p0.Y, zb + b),
                         new Vector3D(n.X, n.Y, 0),
                         new Point(u(zf - b), (H / 2 - p0.Y) / H), new Point(u(zf - b), (H / 2 - p1.Y) / H),
                         new Point(u(zb + b), (H / 2 - p1.Y) / H), new Point(u(zb + b), (H / 2 - p0.Y) / H));
                }
                else
                    Quad(band, new Point3D(p0.X, p0.Y, zf - b), new Point3D(p1.X, p1.Y, zf - b), new Point3D(p1.X, p1.Y, zb + b), new Point3D(p0.X, p0.Y, zb + b),
                         new Vector3D(n.X, n.Y, 0), new Point(0, 0), new Point(1, 0), new Point(1, 1), new Point(0, 1));
            }
            m.Spine = spine; m.Band = band;
            // Auswahlrahmen: Umriss etwas größer, knapp hinter der Vorderseite
            m.Frame = Cap(Offset(outer, 0.012), zf - b * 0.5 - 0.002, true, uv);
            // Glanzfläche: genau auf der Vorderseite
            m.Glare = Cap(inner, zf + 0.002, true, uv);
            foreach (var g in new[] { m.Front, m.Back, m.Spine, m.Band, m.Bevel, m.Frame, m.Glare }) g.Freeze();
            return m;
        }

        private static List<Point> Clean(List<Point> pts)
        {
            var res = new List<Point>();
            foreach (var p in pts) if (res.Count == 0 || (p - res[res.Count - 1]).Length > 1e-5) res.Add(p);
            if (res.Count > 2 && (res[0] - res[res.Count - 1]).Length < 1e-5) res.RemoveAt(res.Count - 1);
            return res;
        }

        private static double SignedArea(List<Point> p)
        {
            double a = 0;
            for (int i = 0; i < p.Count; i++) { var q = p[(i + 1) % p.Count]; a += p[i].X * q.Y - q.X * p[i].Y; }
            return a / 2;
        }

        /// <summary>Umriss parallel verschieben (positiv = nach außen) – für Fasen und Auswahlrahmen.</summary>
        private static List<Point> Offset(List<Point> p, double dist)
        {
            var res = new List<Point>(p.Count);
            for (int i = 0; i < p.Count; i++)
            {
                var prev = p[(i - 1 + p.Count) % p.Count]; var cur = p[i]; var next = p[(i + 1) % p.Count];
                var e1 = cur - prev; var e2 = next - cur;
                var n1 = new Vector(e1.Y, -e1.X); var n2 = new Vector(e2.Y, -e2.X);
                if (n1.Length > 0) n1.Normalize(); if (n2.Length > 0) n2.Normalize();
                var m = n1 + n2; if (m.Length < 1e-6) m = n2; m.Normalize();
                var k = Math.Max(0.35, Vector.Multiply(m, n2));
                res.Add(cur + m * (dist / k));
            }
            return res;
        }

        /// <summary>Flache Kappe (Vorder-/Rückseite) per Ear-Clipping triangulieren.</summary>
        private static MeshGeometry3D Cap(List<Point> poly, double z, bool front, Func<Point, Point> uv)
        {
            var mesh = new MeshGeometry3D();
            foreach (var p in poly) { mesh.Positions.Add(new Point3D(p.X, p.Y, z)); mesh.TextureCoordinates.Add(uv(p)); mesh.Normals.Add(new Vector3D(0, 0, front ? 1 : -1)); }
            foreach (var t in EarClip(poly))
            {
                if (front) { mesh.TriangleIndices.Add(t.Item1); mesh.TriangleIndices.Add(t.Item2); mesh.TriangleIndices.Add(t.Item3); }
                else { mesh.TriangleIndices.Add(t.Item1); mesh.TriangleIndices.Add(t.Item3); mesh.TriangleIndices.Add(t.Item2); }
            }
            return mesh;
        }

        private static IEnumerable<Tuple<int, int, int>> EarClip(List<Point> poly)
        {
            var idx = Enumerable.Range(0, poly.Count).ToList();
            var guard = 0;
            while (idx.Count > 3 && guard++ < 10000)
            {
                bool clipped = false;
                for (int i = 0; i < idx.Count; i++)
                {
                    int a = idx[(i - 1 + idx.Count) % idx.Count], b = idx[i], c = idx[(i + 1) % idx.Count];
                    if (Cross(poly[a], poly[b], poly[c]) <= 1e-12) continue; // nicht konvex
                    bool inside = false;
                    foreach (var j in idx)
                    {
                        if (j == a || j == b || j == c) continue;
                        if (InTri(poly[j], poly[a], poly[b], poly[c])) { inside = true; break; }
                    }
                    if (inside) continue;
                    yield return Tuple.Create(a, b, c);
                    idx.RemoveAt(i);
                    clipped = true;
                    break;
                }
                if (!clipped) break; // entartet -> Rest als Fächer
            }
            for (int i = 1; i + 1 < idx.Count; i++) yield return Tuple.Create(idx[0], idx[i], idx[i + 1]);
        }

        private static double Cross(Point a, Point b, Point c) => (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        private static bool InTri(Point p, Point a, Point b, Point c)
        {
            var d1 = Cross(a, b, p); var d2 = Cross(b, c, p); var d3 = Cross(c, a, p);
            return d1 >= 0 && d2 >= 0 && d3 >= 0;
        }

        /// <summary>Ring zwischen zwei gleich langen Umrissen (Fase). dir: +1 vorne, -1 hinten.</summary>
        private static void Ring(MeshGeometry3D mesh, List<Point> a, double za, List<Point> b, double zb, int dir)
        {
            for (int i = 0; i < a.Count; i++)
            {
                int j = (i + 1) % a.Count;
                var d = a[j] - a[i]; if (d.Length < 1e-6) continue;
                var n = new Vector(d.Y, -d.X); n.Normalize();
                var normal = new Vector3D(n.X * 0.7, n.Y * 0.7, 0.7 * dir);
                Quad(mesh, new Point3D(a[i].X, a[i].Y, za), new Point3D(a[j].X, a[j].Y, za), new Point3D(b[j].X, b[j].Y, zb), new Point3D(b[i].X, b[i].Y, zb),
                     normal, new Point(0, 0), new Point(1, 0), new Point(1, 1), new Point(0, 1));
            }
        }

        /// <summary>Viereck mit flacher Normale; Wicklung wird so gedreht, dass die Fläche nach außen zeigt.</summary>
        private static void Quad(MeshGeometry3D mesh, Point3D p0, Point3D p1, Point3D p2, Point3D p3, Vector3D outward,
                                 Point t0, Point t1, Point t2, Point t3)
        {
            outward.Normalize();
            int s = mesh.Positions.Count;
            mesh.Positions.Add(p0); mesh.Positions.Add(p1); mesh.Positions.Add(p2); mesh.Positions.Add(p3);
            mesh.TextureCoordinates.Add(t0); mesh.TextureCoordinates.Add(t1); mesh.TextureCoordinates.Add(t2); mesh.TextureCoordinates.Add(t3);
            for (int k = 0; k < 4; k++) mesh.Normals.Add(outward);
            var n = Vector3D.CrossProduct(p1 - p0, p2 - p0);
            if (Vector3D.DotProduct(n, outward) >= 0)
            { mesh.TriangleIndices.Add(s); mesh.TriangleIndices.Add(s + 1); mesh.TriangleIndices.Add(s + 2); mesh.TriangleIndices.Add(s); mesh.TriangleIndices.Add(s + 2); mesh.TriangleIndices.Add(s + 3); }
            else
            { mesh.TriangleIndices.Add(s); mesh.TriangleIndices.Add(s + 2); mesh.TriangleIndices.Add(s + 1); mesh.TriangleIndices.Add(s); mesh.TriangleIndices.Add(s + 3); mesh.TriangleIndices.Add(s + 2); }
        }
    }

    internal static class ArcExt
    {
        /// <summary>Punktpaare einer Koordinatenliste umkehren (Bogen in Gegenrichtung).</summary>
        public static double[] Reverse2(this double[] xy)
        {
            var r = new double[xy.Length];
            for (int i = 0; i < xy.Length; i += 2) { r[xy.Length - 2 - i] = xy[i]; r[xy.Length - 1 - i] = xy[i + 1]; }
            return r;
        }
    }
}
