using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace ConsoleHub
{
    /// <summary>
    /// 3D-print files (STL binary/ASCII, OBJ) as shelf model: shape only, no colours/UVs.
    /// - simplified to ~TargetTriangles (vertex clustering) so the shelf stays smooth
    /// - aligned automatically: thinnest axis = depth, longest remaining = height, the large smooth outer side faces the camera
    /// - coloured in the console's plastic colour; in the label area of the front the game cover is projected on
    /// </summary>
    internal static class MeshFiles
    {
        public const int TargetTriangles = 7000;

        public static List<Point3D> ReadTriangles(string file)
        {
            var ext = Path.GetExtension(file).ToLowerInvariant();
            if (ext == ".obj") return ReadObj(file);
            var bytes = File.ReadAllBytes(file);
            // ASCII STL starts with "solid" and contains "facet"; some binary files also start with "solid" -> check the size
            if (bytes.Length > 84)
            {
                var count = BitConverter.ToUInt32(bytes, 80);
                if (84 + count * 50 == bytes.Length) return ReadBinaryStl(bytes, count);
            }
            return ReadAsciiStl(Encoding.ASCII.GetString(bytes));
        }

        private static List<Point3D> ReadBinaryStl(byte[] b, uint count)
        {
            var res = new List<Point3D>((int)count * 3);
            for (int i = 0; i < count; i++)
            {
                int o = 84 + i * 50 + 12;
                for (int k = 0; k < 3; k++, o += 12)
                    res.Add(new Point3D(BitConverter.ToSingle(b, o), BitConverter.ToSingle(b, o + 4), BitConverter.ToSingle(b, o + 8)));
            }
            return res;
        }

        private static List<Point3D> ReadAsciiStl(string text)
        {
            var res = new List<Point3D>();
            foreach (var line in text.Split('\n'))
            {
                var t = line.Trim();
                if (!t.StartsWith("vertex", StringComparison.OrdinalIgnoreCase)) continue;
                var p = t.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (p.Length >= 4) res.Add(new Point3D(D(p[1]), D(p[2]), D(p[3])));
            }
            return res;
        }

        private static List<Point3D> ReadObj(string file)
        {
            var v = new List<Point3D>(); var res = new List<Point3D>();
            foreach (var line in File.ReadLines(file))
            {
                var t = line.Trim();
                if (t.StartsWith("v "))
                {
                    var p = t.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    v.Add(new Point3D(D(p[1]), D(p[2]), D(p[3])));
                }
                else if (t.StartsWith("f "))
                {
                    var idx = t.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).Skip(1)
                               .Select(s => int.Parse(s.Split('/')[0], CultureInfo.InvariantCulture)).Select(i => i < 0 ? v.Count + i : i - 1).ToList();
                    for (int k = 1; k + 1 < idx.Count; k++) { res.Add(v[idx[0]]); res.Add(v[idx[k]]); res.Add(v[idx[k + 1]]); }
                }
            }
            return res;
        }

        private static double D(string s) => double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);

        /// <summary>Vertex clustering: merge points in the same grid cell, remove degenerate triangles.</summary>
        public static List<Point3D> Simplify(List<Point3D> tris, int target)
        {
            if (tris.Count / 3 <= target) return tris;
            var b = Bounds(tris);
            var diag = Math.Sqrt(b.SizeX * b.SizeX + b.SizeY * b.SizeY + b.SizeZ * b.SizeZ);
            var cells = 90.0;
            List<Point3D> res = tris;
            for (int round = 0; round < 8; round++)
            {
                var size = diag / cells;
                var sum = new Dictionary<long, Tuple<Vector3D, int>>();
                Func<Point3D, long> key = p => ((long)Math.Floor((p.X - b.X) / size) * 73856093L) ^ ((long)Math.Floor((p.Y - b.Y) / size) * 19349663L) ^ ((long)Math.Floor((p.Z - b.Z) / size) * 83492791L);
                foreach (var p in tris)
                {
                    var k = key(p);
                    sum.TryGetValue(k, out var s);
                    sum[k] = Tuple.Create((s?.Item1 ?? new Vector3D()) + (Vector3D)p, (s?.Item2 ?? 0) + 1);
                }
                var rep = sum.ToDictionary(kv => kv.Key, kv => (Point3D)(kv.Value.Item1 / kv.Value.Item2));
                var outList = new List<Point3D>();
                var seen = new HashSet<Tuple<long, long, long>>();
                for (int i = 0; i + 2 < tris.Count; i += 3)
                {
                    long a = key(tris[i]), c = key(tris[i + 1]), d = key(tris[i + 2]);
                    if (a == c || c == d || a == d) continue;
                    var sorted = new[] { a, c, d }.OrderBy(x => x).ToArray();
                    if (!seen.Add(Tuple.Create(sorted[0], sorted[1], sorted[2]))) continue;
                    outList.Add(rep[a]); outList.Add(rep[c]); outList.Add(rep[d]);
                }
                res = outList;
                if (res.Count / 3 <= target * 1.15) break;
                cells *= Math.Sqrt((double)target / (res.Count / 3));
            }
            return res;
        }

        public static Rect3D Bounds(IEnumerable<Point3D> pts)
        {
            var r = Rect3D.Empty;
            foreach (var p in pts) r.Union(p);
            return r;
        }

        /// <summary>
        /// Rotation so that the thinnest axis becomes depth (Z), the longer of the others height (Y),
        /// and the side with the largest smooth outer surface faces the camera (+Z).
        /// </summary>
        public static Matrix3D AutoOrient(List<Point3D> tris, bool tall)
        {
            var b = Bounds(tris);
            var size = new[] { b.SizeX, b.SizeY, b.SizeZ };
            var thin = Array.IndexOf(size, size.Min());
            var others = new[] { 0, 1, 2 }.Where(i => i != thin).OrderByDescending(i => size[i]).ToArray();
            var up = tall ? others[0] : others[1];   // cases upright, modules more sideways: the shorter axis is then the height
            var side = others.First(i => i != up);
            Func<int, Vector3D> axis = i => i == 0 ? new Vector3D(1, 0, 0) : i == 1 ? new Vector3D(0, 1, 0) : new Vector3D(0, 0, 1);
            Vector3D X = axis(side), Y = axis(up), Z = axis(thin);
            // determine the outer side: smooth surface near the edge of the depth axis
            double plus = 0, minus = 0;
            double min = thin == 0 ? b.X : thin == 1 ? b.Y : b.Z, max = min + size[thin], tol = size[thin] * 0.12;
            for (int i = 0; i + 2 < tris.Count; i += 3)
            {
                var n = Vector3D.CrossProduct(tris[i + 1] - tris[i], tris[i + 2] - tris[i]);
                var area = n.Length / 2; if (area <= 0) continue; n.Normalize();
                var c = ((Vector3D)tris[i] + (Vector3D)tris[i + 1] + (Vector3D)tris[i + 2]) / 3;
                var d = Vector3D.DotProduct(n, Z); var pos = Vector3D.DotProduct(c, Z);
                if (d > 0.95 && pos > max - tol) plus += area;
                if (d < -0.95 && pos < min + tol) minus += area;
            }
            if (minus > plus) { Z = -Z; X = -X; } // flip (right-handed system is kept)
            if (Vector3D.DotProduct(Vector3D.CrossProduct(X, Y), Z) < 0) X = -X;
            // matrix rows = new basis vectors (WPF: row vector * matrix)
            return new Matrix3D(X.X, Y.X, Z.X, 0, X.Y, Y.Y, Z.Y, 0, X.Z, Y.Z, Z.Z, 0, 0, 0, 0, 1);
        }

        /// <summary>
        /// Find the label recess: a flat, forward-facing surface slightly behind the outer surface and large enough.
        /// Returns relative to the front view (x from the left, y from the top) or null if there is no clear recess.
        /// </summary>
        public static Rect? FindLabelRecess(List<Point3D> tris)
        {
            var b = Bounds(tris);
            double depth = Math.Max(1e-6, b.SizeZ), front = b.Z + b.SizeZ, bin = depth * 0.02;
            var bins = new Dictionary<int, double>(); var boxes = new Dictionary<int, Rect>();
            for (int i = 0; i + 2 < tris.Count; i += 3)
            {
                var n = Vector3D.CrossProduct(tris[i + 1] - tris[i], tris[i + 2] - tris[i]);
                var area = n.Length / 2; if (area <= 0) continue; n.Normalize();
                if (n.Z < 0.97) continue;
                var z = (tris[i].Z + tris[i + 1].Z + tris[i + 2].Z) / 3;
                var k = (int)Math.Round((front - z) / bin);
                bins.TryGetValue(k, out var a); bins[k] = a + area;
                var r = boxes.TryGetValue(k, out var rr) ? rr : Rect.Empty;
                for (int j = 0; j < 3; j++) r.Union(new Point(tris[i + j].X, tris[i + j].Y));
                boxes[k] = r;
            }
            if (bins.Count == 0) return null;
            var outer = bins.Where(kv => kv.Key <= 5).OrderByDescending(kv => kv.Value).Select(kv => kv.Key).DefaultIfEmpty(0).First();
            var faceArea = b.SizeX * b.SizeY;
            // candidates: recessed planes with enough area whose outline is not nearly the whole front
            // (on some shells the whole main surface is lowered relative to the edge - that is not a label)
            var cand = bins.Where(kv => kv.Key > outer && kv.Key <= outer + 18 && kv.Value > faceArea * 0.12)
                           .Where(kv => { var bx = boxes[kv.Key]; return bx.Width * bx.Height < faceArea * 0.72 && (bx.Width < b.SizeX * 0.9 || bx.Height < b.SizeY * 0.9); })
                           .OrderByDescending(kv => kv.Value).Select(kv => (int?)kv.Key).FirstOrDefault();
            if (cand == null) return null;
            var box = boxes[cand.Value];
            foreach (var k in new[] { cand.Value - 1, cand.Value + 1 })
            {
                if (!boxes.ContainsKey(k) || bins[k] <= faceArea * 0.02) continue;
                var u = box; u.Union(boxes[k]);
                if (u.Width * u.Height < faceArea * 0.72) box = u; // neighbouring plane only if the label does not thereby become the whole front
            }
            if (box.Width * box.Height >= faceArea * 0.72) return null;
            // in front-view coordinates (x from the left, y from the top), slightly inward so the edge of the recess stays visible
            var inset = Math.Min(box.Width, box.Height) * 0.015;
            return new Rect((box.X + inset - b.X) / b.SizeX, (b.Y + b.SizeY - (box.Bottom - inset)) / b.SizeY,
                            (box.Width - 2 * inset) / b.SizeX, (box.Height - 2 * inset) / b.SizeY);
        }

        /// <summary>
        /// Splits the model into body (plastic colour) and label (front inside the label rectangle, with planar projection for the cover).
        /// Triangles are cut exactly at the label edge (polygon clipping) so the cover has clean edges.
        /// label: relative to the front view (x from the left, y from the top, 0..1).
        /// </summary>
        public static void Build(List<Point3D> tris, Rect label, out MeshGeometry3D body, out MeshGeometry3D labelMesh)
        {
            var b = Bounds(tris);
            body = new MeshGeometry3D(); labelMesh = new MeshGeometry3D();
            double lx0 = b.X + label.X * b.SizeX, lx1 = lx0 + label.Width * b.SizeX;
            double ly1 = b.Y + b.SizeY - label.Y * b.SizeY, ly0 = ly1 - label.Height * b.SizeY;
            for (int i = 0; i + 2 < tris.Count; i += 3)
            {
                Point3D a = tris[i], c = tris[i + 1], d = tris[i + 2];
                var n = Vector3D.CrossProduct(c - a, d - a); if (n.Length <= 0) continue; n.Normalize();
                var poly = new List<Point3D> { a, c, d };
                if (n.Z < 0.85) { AddPoly(body, poly, n, null); continue; }
                // cut off parts outside: left, right, bottom, top - the rest lies in the label
                var rest = poly;
                AddPoly(body, Clip(rest, p => lx0 - p.X), n, null); rest = Clip(rest, p => p.X - lx0);
                AddPoly(body, Clip(rest, p => p.X - lx1), n, null); rest = Clip(rest, p => lx1 - p.X);
                AddPoly(body, Clip(rest, p => ly0 - p.Y), n, null); rest = Clip(rest, p => p.Y - ly0);
                AddPoly(body, Clip(rest, p => p.Y - ly1), n, null); rest = Clip(rest, p => ly1 - p.Y);
                AddPoly(labelMesh, rest, n, p => new Point((p.X - lx0) / (lx1 - lx0), (ly1 - p.Y) / (ly1 - ly0)));
            }
        }

        /// <summary>Sutherland-Hodgman: keeps the part with f(p) &gt;= 0.</summary>
        private static List<Point3D> Clip(List<Point3D> poly, Func<Point3D, double> f)
        {
            var res = new List<Point3D>();
            if (poly == null || poly.Count < 3) return res;
            for (int i = 0; i < poly.Count; i++)
            {
                var p = poly[i]; var q = poly[(i + 1) % poly.Count];
                double fp = f(p), fq = f(q);
                if (fp >= 0) res.Add(p);
                if ((fp >= 0) != (fq >= 0))
                {
                    var t = fp / (fp - fq);
                    res.Add(new Point3D(p.X + (q.X - p.X) * t, p.Y + (q.Y - p.Y) * t, p.Z + (q.Z - p.Z) * t));
                }
            }
            return res;
        }

        private static void AddPoly(MeshGeometry3D m, List<Point3D> poly, Vector3D n, Func<Point3D, Point> uv)
        {
            if (poly == null || poly.Count < 3) return;
            for (int k = 1; k + 1 < poly.Count; k++)
            {
                int s = m.Positions.Count;
                foreach (var p in new[] { poly[0], poly[k], poly[k + 1] })
                {
                    m.Positions.Add(p); m.Normals.Add(n);
                    if (uv != null) m.TextureCoordinates.Add(uv(p));
                }
                m.TriangleIndices.Add(s); m.TriangleIndices.Add(s + 1); m.TriangleIndices.Add(s + 2);
            }
        }
    }
}
