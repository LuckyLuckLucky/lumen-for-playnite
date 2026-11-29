using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

namespace ConsoleHub
{
    /// <summary>Ein Objekt auf der 3D-Bühne (Hülle aus dem Regal oder Hardware-Modell).</summary>
    internal interface IStageObj
    {
        ModelVisual3D Visual { get; }
        ModelVisual3D Mirror { get; }
        ScaleTransform3D Scale { get; }
        AxisAngleRotation3D Rot { get; }
        TranslateTransform3D Move { get; }
        double H { get; }
        void SetLight(double l);
    }

    internal class BoxObj : IStageObj
    {
        public readonly ShelfControl.Box B;
        public BoxObj(ShelfControl.Box b) { B = b; }
        public ModelVisual3D Visual => B.Visual; public ModelVisual3D Mirror => B.Mirror;
        public ScaleTransform3D Scale => B.Scale; public AxisAngleRotation3D Rot => B.Rot; public TranslateTransform3D Move => B.Move;
        public double H => B.H; public void SetLight(double l) => B.SetLight(l);
    }

    /// <summary>
    /// 4.0 (S3.4/P01): placeholder for a stage object far from the selection. The real object (model build ~15 ms each,
    /// ~30 consoles = one 500 ms frame) is created later, one per idle dispatch, or at once when the carousel gets close.
    /// </summary>
    internal class LazyObj : IStageObj
    {
        private readonly Func<IStageObj> make;
        public IStageObj Inner { get; private set; }
        public ModelVisual3D Visual { get; } = new ModelVisual3D();
        public ModelVisual3D Mirror { get; } = new ModelVisual3D();
        private readonly ScaleTransform3D s0 = new ScaleTransform3D(1, 1, 1);
        private readonly AxisAngleRotation3D r0 = new AxisAngleRotation3D(new Vector3D(0, 1, 0), 0);
        private readonly TranslateTransform3D m0 = new TranslateTransform3D();
        private double light = 1;
        public LazyObj(Func<IStageObj> make) { this.make = make; }
        public ScaleTransform3D Scale => Inner?.Scale ?? s0;
        public AxisAngleRotation3D Rot => Inner?.Rot ?? r0;
        public TranslateTransform3D Move => Inner?.Move ?? m0;
        public double H => Inner?.H ?? 1.4;
        public void SetLight(double l) { light = l; Inner?.SetLight(l); }
        /// <summary>Build the real object (UI thread). false = already built.</summary>
        public bool Realize()
        {
            if (Inner != null) return false;
            var o = make();
            o.Scale.ScaleX = s0.ScaleX; o.Scale.ScaleY = s0.ScaleY; o.Scale.ScaleZ = s0.ScaleZ;
            o.Rot.Angle = r0.Angle;
            o.Move.OffsetX = m0.OffsetX; o.Move.OffsetY = m0.OffsetY; o.Move.OffsetZ = m0.OffsetZ;
            o.SetLight(light);
            Inner = o;
            Visual.Children.Add(o.Visual); Mirror.Children.Add(o.Mirror);
            return true;
        }
    }

    /// <summary>
    /// 3.1 – Hardware-Modelle für Hauptmenü (PC-Tower, Konsole, Server, Tablet) und Konsolenwahl.
    /// Eigene Dateien haben Vorrang (Ordnerstruktur in C:\Emulation\Modelle):
    ///   _hub\pc.*  _hub\server.*  _hub\apps.*      – Hauptmenü
    ///   &lt;konsole&gt;\konsole.*                         – Konsolen-Gehäuse (Hauptmenü Emulation + Konsolenwahl)
    ///   &lt;konsole&gt;\modell.*                          – Spiel-Modul/-Hülle im Regal (wie bisher)
    /// Formate: .glb/.gltf (mit Farben) oder .stl/.obj (Form, wird in Konsolenfarbe eingefärbt); optional konsole.json / pc.json
    /// ({ "color": "#5A4FCF", "rotateX": 0, "rotateY": 0, "rotateZ": 0 }). Fehlt eine Datei, baut der Hub ein eigenes Modell im Lumen-Stil.
    /// </summary>
    internal class HwObj : IStageObj
    {
        public ModelVisual3D Visual { get; } = new ModelVisual3D();
        public ModelVisual3D Mirror { get; } = new ModelVisual3D();
        public ScaleTransform3D Scale { get; } = new ScaleTransform3D(1, 1, 1);
        public AxisAngleRotation3D Rot { get; } = new AxisAngleRotation3D(new Vector3D(0, 1, 0), 0);
        public TranslateTransform3D Move { get; } = new TranslateTransform3D();
        public double H { get; set; } = 1.4;
        public bool FromFile;
        private readonly List<DiffuseMaterial> mats = new List<DiffuseMaterial>();
        private double last = -1;

        public HwObj(Model3DGroup content, double h, List<DiffuseMaterial> m)
        {
            H = h; mats = m;
            content.Transform = new Transform3DGroup { Children = { Scale, new RotateTransform3D(Rot), Move } };
            Visual.Content = content; Mirror.Content = content;
        }

        public void SetLight(double l)
        {
            if (Math.Abs(l - last) < 0.01) return;
            last = l;
            var v = (byte)(255 * Math.Max(0, Math.Min(1, l)));
            foreach (var d in mats) { d.Color = Color.FromRgb(v, v, v); d.AmbientColor = d.Color; }
        }
    }

    internal static class Hardware
    {
        public static string Root => ExternalModel.Root;
        private static readonly string[] Ext = { ".glb", ".gltf", ".stl", ".obj" };

        /// <summary>Datei für ein Hardware-Modell (oder null).</summary>
        public static string FileFor(string folder, string name)
        {
            var dir = Path.Combine(Root, folder);
            if (!Directory.Exists(dir)) return null;
            return Ext.Select(e => Path.Combine(dir, name + e)).FirstOrDefault(File.Exists);
        }

        private static readonly string[] ModelExt = { ".glb", ".gltf", ".stl", ".obj" };

        /// <summary>
        /// 3.3: Konsolen-Gehaeuse haben einen eigenen Ordner, getrennt von den Modulen/Huellen im Regal:
        ///   _konsolen\&lt;schluessel&gt;.glb (oder .gltf/.stl/.obj)   oder   _konsolen\&lt;schluessel&gt;\ (beliebiger Dateiname, z. B. entpackter Download)
        /// Weiterhin gueltig: &lt;schluessel&gt;\konsole.*
        /// </summary>
        public static string ConsoleFile(string key)
        {
            var dir = Path.Combine(Root, "_konsolen");
            if (Directory.Exists(dir))
            {
                var flat = ModelExt.Select(e => Path.Combine(dir, key + e)).FirstOrDefault(File.Exists);
                if (flat != null) return flat;
                var sub = Path.Combine(dir, key);
                if (Directory.Exists(sub))
                {
                    var f = Directory.EnumerateFiles(sub, "*.*", SearchOption.AllDirectories).Where(x => ModelExt.Contains(Path.GetExtension(x).ToLowerInvariant()))
                                     .OrderBy(x => Array.IndexOf(ModelExt, Path.GetExtension(x).ToLowerInvariant()))
                                     .ThenByDescending(x => Path.GetFileNameWithoutExtension(x).Equals("konsole", StringComparison.OrdinalIgnoreCase))
                                     .ThenByDescending(x => new FileInfo(x).Length).FirstOrDefault();
                    if (f != null) return f;
                }
            }
            return FileFor(key, "konsole");
        }

        /// <summary>kind: "pc", "server", "apps" oder "console:&lt;schlüssel&gt;".</summary>
        public static HwObj Create(string kind, PlatformInfo info)
        {
            var isConsole = kind.StartsWith("console:");
            var key = isConsole ? kind.Substring(8) : kind;
            var file = isConsole ? ConsoleFile(key) : FileFor("_hub", key);
            if (file != null)
            {
                try { var o = FromFile(file, info); if (o != null) { o.FromFile = true; return o; } }
                catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Hardware-Modell " + file); }
            }
            var b = new Builder();
            switch (kind)
            {
                case "pc": b.Tower(); break;
                case "server": case "recomp": b.Server(); break;
                case "apps": b.Tablet(); break;
                default: b.Console(key, info); break;
            }
            return b.Done();
        }

        // ---------------- Dateien ----------------
        private class Cfg
        {
            public string color { get; set; } public double rotateX { get; set; } public double rotateY { get; set; } public double rotateZ { get; set; }
            public string up { get; set; }        // 3.3: welche Achse der Datei "oben" ist: y (Standard), -y, z, -z, x, -x
            public bool flip { get; set; }        // 3.3: auf den Kopf stellen (Kurzform fuer up = "-y")
            public double scale { get; set; } = 1; // R7: optional size factor per model
            public double lift { get; set; }       // R7: 0..0.8 blend colours toward light grey (near-black models)
            public double desat { get; set; }      // R7: 0..1 remove colour cast
        }

        // 4.0 (S3.4/P01): parsed STL/OBJ triangles per file (the 7.6 MB gbc.obj took ~350 ms on the UI thread when the
        // console select was first built). Pure data (Point3D structs) -> can be read on a background thread in advance.
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, List<Point3D>> triCache =
            new System.Collections.Concurrent.ConcurrentDictionary<string, List<Point3D>>(StringComparer.OrdinalIgnoreCase);
        private static List<Point3D> Triangles(string file)
        {
            var key = file + "|" + File.GetLastWriteTimeUtc(file).Ticks;
            return triCache.GetOrAdd(key, _ =>
            {
                var t = MeshFiles.ReadTriangles(file);
                return t.Count > 36000 ? MeshFiles.Simplify(t, 12000) : t;
            });
        }
        // 4.0 R6 (P01): the Sketchfab console models are .glb – JSON parse, mesh build and texture decode for ~20 of them
        // landed in the console-select build on the UI thread (S11 49.7 FPS, frames up to 374 ms). Build each model once,
        // freeze meshes/brushes (frozen Freezables can be used from any thread) and share it; FromFile only wraps it.
        // Lazy: GetOrAdd alone may run the factory twice (UI thread + warm-up) - the UI thread now waits for the running build instead
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<ExternalModel>> glbCache =
            new System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<ExternalModel>>(StringComparer.OrdinalIgnoreCase);
        private static ExternalModel Glb(string file)
        {
            var cfg = ReadCfg(file); var lift = Math.Max(0, Math.Min(0.8, cfg.lift)); var desat = Math.Max(0, Math.Min(1, cfg.desat));
            var key = file + "|" + File.GetLastWriteTimeUtc(file).Ticks + "|" + lift + "|" + desat;
            return glbCache.GetOrAdd(key, _ => new Lazy<ExternalModel>(() =>
            {
                var m = GltfFile.Read(file).Build(null);
                foreach (var p in m.Parts)
                {
                    if (lift > 0 || desat > 0) p.Brush = Tone(p.Brush, lift, desat);
                    if (p.Mesh != null && p.Mesh.CanFreeze) p.Mesh.Freeze();
                    if (p.Brush != null && p.Brush.CanFreeze) p.Brush.Freeze();
                }
                return m;
            }, System.Threading.LazyThreadSafetyMode.ExecutionAndPublication)).Value;
        }
        private static Cfg ReadCfg(string file)
        {
            var cfgFile = Path.ChangeExtension(file, ".json");
            if (!File.Exists(cfgFile)) cfgFile = Path.Combine(Path.GetDirectoryName(file), "konsole.json");   // Ordner-Form: _konsolen\<schluessel>\konsole.json
            try { return File.Exists(cfgFile) ? new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Cfg>(File.ReadAllText(cfgFile)) ?? new Cfg() : new Cfg(); }
            catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Model config " + cfgFile); return new Cfg(); }
        }
        // R7: "lift" (0..0.8) blends a model's colours toward a light grey - near-black consoles vanish on the dark stage;
        // "desat" (0..1) removes colour cast (Saturn texture is blotchy blue)
        private static Brush Tone(Brush b, double lift, double desat)
        {
            Action<byte[], int> f = (c, i) =>
            {
                double y = 0.114 * c[i] + 0.587 * c[i + 1] + 0.299 * c[i + 2];
                for (int k = 0; k < 3; k++) { var v = c[i + k] + (y - c[i + k]) * desat; v += (0xC8 - v) * lift; c[i + k] = (byte)Math.Max(0, Math.Min(255, Math.Round(v))); }
            };
            if (b is SolidColorBrush sb) { var c = new[] { sb.Color.B, sb.Color.G, sb.Color.R }; f(c, 0); return new SolidColorBrush(Color.FromRgb(c[2], c[1], c[0])); }
            if (b is ImageBrush ib && ib.ImageSource is BitmapSource src)
            {
                var bgra = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
                int w = bgra.PixelWidth, h = bgra.PixelHeight, stride = w * 4; var px = new byte[stride * h];
                bgra.CopyPixels(px, stride, 0);
                for (int i = 0; i < px.Length; i += 4) f(px, i);
                var outSrc = BitmapSource.Create(w, h, bgra.DpiX, bgra.DpiY, PixelFormats.Bgra32, null, px, stride); outSrc.Freeze();
                var nb = ib.Clone(); nb.ImageSource = outSrc; return nb;
            }
            return b;
        }
        private static int warmed;
        /// <summary>Read all console/hub STL/OBJ models once in the background (called when the main menu is first shown).</summary>
        public static void WarmFiles()
        {
            if (System.Threading.Interlocked.Exchange(ref warmed, 1) == 1) return;
            System.Threading.Tasks.Task.Run(() =>
            {
                var sw = System.Diagnostics.Stopwatch.StartNew(); int n = 0;
                try
                {
                    if (!Directory.Exists(Root)) return;
                    var files = Directory.EnumerateFiles(Root, "*.*", SearchOption.AllDirectories)
                        .Where(f => { var e = Path.GetExtension(f).ToLowerInvariant(); return e == ".obj" || e == ".stl" || e == ".glb" || e == ".gltf"; })
                        .Where(f => f.IndexOf(Path.DirectorySeparatorChar + "_konsolen" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) >= 0
                                 || f.IndexOf(Path.DirectorySeparatorChar + "_hub" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) >= 0
                                 || Path.GetFileNameWithoutExtension(f).Equals("konsole", StringComparison.OrdinalIgnoreCase))
                        .ToList();
                    foreach (var f in files) { try { var e = Path.GetExtension(f).ToLowerInvariant(); if (e == ".glb" || e == ".gltf") Glb(f); else Triangles(f); n++; } catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Preload model " + f); } }
                }
                catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Preload models"); }
                ConsoleHubPlugin.Log.Info($"3D models preloaded: {n} files, {sw.ElapsedMilliseconds} ms");
            });
        }

        private static HwObj FromFile(string file, PlatformInfo info)
        {
            var cfg = ReadCfg(file);
            var group = new Model3DGroup(); var mats = new List<DiffuseMaterial>();
            var ext = Path.GetExtension(file).ToLowerInvariant();
            if (ext == ".stl" || ext == ".obj")
            {
                var tris = Triangles(file);
                var mesh = new MeshGeometry3D();
                foreach (var p in tris) mesh.Positions.Add(p);
                for (int i = 0; i < tris.Count; i++) mesh.TriangleIndices.Add(i);
                var col = Parse(cfg.color) ?? Workds(info);
                var d = new DiffuseMaterial(new SolidColorBrush(col)); mats.Add(d);
                var mg = new MaterialGroup(); mg.Children.Add(d); mg.Children.Add(new SpecularMaterial(new SolidColorBrush(Tokens.White(70)), 30));
                group.Children.Add(new GeometryModel3D(mesh, mg) { BackMaterial = d });
            }
            else
            {
                var m = Glb(file);
                foreach (var p in m.Parts)
                {
                    var d = new DiffuseMaterial(p.Brush); mats.Add(d);
                    group.Children.Add(new GeometryModel3D(p.Mesh, d) { BackMaterial = d });
                }
            }
            // drehen, mittig auf den Boden stellen, auf Bühnenhöhe skalieren
            var rot = new Transform3DGroup();
            // 3.3: "oben" der Datei auf Lumens Y-Achse drehen. glTF/OBJ sind meist Y-oben, STL (3D-Druck/CAD) und Blender-Rohdaten Z-oben -> STL standardmaessig Z-oben
            var up = (cfg.flip ? "-y" : cfg.up) ?? (ext == ".stl" ? "z" : "y");
            switch ((up ?? "y").Trim().ToLowerInvariant())
            {
                case "-y": rot.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(1, 0, 0), 180))); break;
                case "z": rot.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(1, 0, 0), -90))); break;
                case "-z": rot.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(1, 0, 0), 90))); break;
                case "x": rot.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 0, 1), 90))); break;
                case "-x": rot.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 0, 1), -90))); break;
            }
            if (cfg.rotateX != 0) rot.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(1, 0, 0), cfg.rotateX)));
            if (cfg.rotateY != 0) rot.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 1, 0), cfg.rotateY)));
            if (cfg.rotateZ != 0) rot.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 0, 1), cfg.rotateZ)));
            var inner = new Model3DGroup { Transform = rot }; foreach (var c in group.Children.ToList()) { group.Children.Remove(c); inner.Children.Add(c); }
            var bnd = inner.Bounds;
            if (bnd.IsEmpty || bnd.SizeY <= 0) return null;
            var size = Math.Max(bnd.SizeX, Math.Max(bnd.SizeY, bnd.SizeZ));
            var s = Math.Min(1.6 / size, 1.3 / bnd.SizeY);   // R7: upright handhelds (GB/GBC) must not reach the top bar
            if (cfg.scale > 0.1 && cfg.scale < 5) s *= cfg.scale;
            var norm = new Transform3DGroup();
            norm.Children.Add(rot);
            norm.Children.Add(new TranslateTransform3D(-(bnd.X + bnd.SizeX / 2), -(bnd.Y + bnd.SizeY / 2), -(bnd.Z + bnd.SizeZ / 2)));
            norm.Children.Add(new ScaleTransform3D(s, s, s));
            inner.Transform = norm;
            var outer = new Model3DGroup(); outer.Children.Add(inner);
            return new HwObj(outer, bnd.SizeY * s, mats);
        }

        private static Color Workds(PlatformInfo info) => info?.Case?.Body ?? Color.FromRgb(0x2A, 0x2C, 0x33);

        private static Color? Parse(string hex)
        {
            if (string.IsNullOrWhiteSpace(hex)) return null;
            try { return (Color)ColorConverter.ConvertFromString(hex); } catch { return null; }
        }

        // ---------------- eigene Modelle im Lumen-Stil ----------------
        private class Builder
        {
            private readonly Model3DGroup g = new Model3DGroup();
            private readonly List<DiffuseMaterial> mats = new List<DiffuseMaterial>();
            private double height = 1.4;

            public HwObj Done()
            {
                // Modell steht mittig auf y = -height/2 .. height/2 (wie die Hüllen)
                return new HwObj(g, height, mats);
            }

            private Material Mat(Color c, double gloss = 0.25)
            {
                var d = new DiffuseMaterial(new SolidColorBrush(c)); mats.Add(d);
                if (gloss <= 0) return d;
                var mg = new MaterialGroup(); mg.Children.Add(d);
                mg.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromArgb((byte)(255 * gloss), 255, 255, 255)), 40));
                return mg;
            }
            private Material Glow(Color c)
            {
                var mg = new MaterialGroup();
                mg.Children.Add(new DiffuseMaterial(new SolidColorBrush(Color.FromRgb((byte)(c.R / 3), (byte)(c.G / 3), (byte)(c.B / 3)))));
                mg.Children.Add(new EmissiveMaterial(new SolidColorBrush(c)));
                return mg;
            }
            private Material Tex(ImageSource img)
            {
                var d = new DiffuseMaterial(new ImageBrush(img) { ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, 1, 1) }); mats.Add(d);
                var mg = new MaterialGroup(); mg.Children.Add(d); mg.Children.Add(new EmissiveMaterial(new ImageBrush(img) { Opacity = 0.55 }));
                return mg;
            }

            /// <summary>Quader (Mitte, Größe) mit optional abgerundeter Front (Fase).</summary>
            private void Box(Point3D c, Vector3D s, Material m, double bevel = 0)
            {
                var mesh = new MeshGeometry3D();
                double x0 = c.X - s.X / 2, x1 = c.X + s.X / 2, y0 = c.Y - s.Y / 2, y1 = c.Y + s.Y / 2, z0 = c.Z - s.Z / 2, z1 = c.Z + s.Z / 2;
                var b = Math.Min(bevel, Math.Min(s.X, s.Y) / 3);
                if (b > 0)
                {
                    // Front mit Fase: inneres Rechteck + 4 schräge Flächen
                    Quad(mesh, new Point3D(x0 + b, y0 + b, z1), new Point3D(x1 - b, y0 + b, z1), new Point3D(x1 - b, y1 - b, z1), new Point3D(x0 + b, y1 - b, z1));
                    var zf = z1 - b;
                    Quad(mesh, new Point3D(x0, y0, zf), new Point3D(x1, y0, zf), new Point3D(x1 - b, y0 + b, z1), new Point3D(x0 + b, y0 + b, z1));
                    Quad(mesh, new Point3D(x1, y0, zf), new Point3D(x1, y1, zf), new Point3D(x1 - b, y1 - b, z1), new Point3D(x1 - b, y0 + b, z1));
                    Quad(mesh, new Point3D(x1, y1, zf), new Point3D(x0, y1, zf), new Point3D(x0 + b, y1 - b, z1), new Point3D(x1 - b, y1 - b, z1));
                    Quad(mesh, new Point3D(x0, y1, zf), new Point3D(x0, y0, zf), new Point3D(x0 + b, y0 + b, z1), new Point3D(x0 + b, y1 - b, z1));
                    z1 = zf;
                }
                else Quad(mesh, new Point3D(x0, y0, z1), new Point3D(x1, y0, z1), new Point3D(x1, y1, z1), new Point3D(x0, y1, z1));
                Quad(mesh, new Point3D(x1, y0, z0), new Point3D(x0, y0, z0), new Point3D(x0, y1, z0), new Point3D(x1, y1, z0));   // hinten
                Quad(mesh, new Point3D(x0, y0, z0), new Point3D(x0, y0, z1), new Point3D(x0, y1, z1), new Point3D(x0, y1, z0));   // links
                Quad(mesh, new Point3D(x1, y0, z1), new Point3D(x1, y0, z0), new Point3D(x1, y1, z0), new Point3D(x1, y1, z1));   // rechts
                Quad(mesh, new Point3D(x0, y1, z1), new Point3D(x1, y1, z1), new Point3D(x1, y1, z0), new Point3D(x0, y1, z0));   // oben
                Quad(mesh, new Point3D(x0, y0, z0), new Point3D(x1, y0, z0), new Point3D(x1, y0, z1), new Point3D(x0, y0, z1));   // unten
                g.Children.Add(new GeometryModel3D(mesh, m) { BackMaterial = m });
            }

            private static void Quad(MeshGeometry3D m, Point3D a, Point3D b, Point3D c, Point3D d)
            {
                int i = m.Positions.Count;
                m.Positions.Add(a); m.Positions.Add(b); m.Positions.Add(c); m.Positions.Add(d);
                m.TextureCoordinates.Add(new Point(0, 1)); m.TextureCoordinates.Add(new Point(1, 1)); m.TextureCoordinates.Add(new Point(1, 0)); m.TextureCoordinates.Add(new Point(0, 0));
                m.TriangleIndices.Add(i); m.TriangleIndices.Add(i + 1); m.TriangleIndices.Add(i + 2);
                m.TriangleIndices.Add(i); m.TriangleIndices.Add(i + 2); m.TriangleIndices.Add(i + 3);
            }

            private static readonly Color Dark = Color.FromRgb(0x1B, 0x1D, 0x24), Darker = Color.FromRgb(0x10, 0x11, 0x16), Accent = Color.FromRgb(0x7A, 0x8C, 0xFF), Teal = Color.FromRgb(0x2E, 0xE6, 0xC8);

            // PC-Tower: dunkles Gehäuse, Glasfront mit Lichtleiste, Lüfter-Ringe, Einschalter
            public void Tower()
            {
                height = 1.75; double w = 0.78, d = 1.55, h = height;
                Box(new Point3D(0, 0, 0), new Vector3D(w, h, d), Mat(Dark, 0.35), 0.05);
                Box(new Point3D(0, 0.02, d / 2 + 0.006), new Vector3D(w * 0.86, h * 0.9, 0.02), Mat(Color.FromRgb(0x0C, 0x0D, 0x12), 0.6));   // Glasfront
                Box(new Point3D(-w * 0.36, 0.02, d / 2 + 0.02), new Vector3D(0.025, h * 0.78, 0.012), Glow(Accent));                       // Lichtleiste
                for (int i = 0; i < 3; i++)                                                                                                  // Lüfter
                {
                    var y = h * 0.28 - i * h * 0.27;
                    Box(new Point3D(0.04, y, d / 2 + 0.018), new Vector3D(w * 0.5, w * 0.5, 0.008), Glow(Color.FromArgb(255, 0x3A, 0x44, 0x88)));
                    Box(new Point3D(0.04, y, d / 2 + 0.022), new Vector3D(w * 0.34, w * 0.34, 0.008), Mat(Darker, 0.2));
                }
                Box(new Point3D(w * 0.3, h / 2 - 0.08, d * 0.25), new Vector3D(0.07, 0.012, 0.07), Glow(Teal));                            // Einschalter oben
                Box(new Point3D(0, h / 2 + 0.004, -0.1), new Vector3D(w * 0.7, 0.01, d * 0.6), Mat(Darker, 0));                            // Lüftungsgitter oben
            }

            // Server-Rack: Einschübe mit Status-Lichtern
            public void Server()
            {
                height = 1.8; double w = 0.95, d = 1.2, h = height;
                Box(new Point3D(0, 0, 0), new Vector3D(w, h, d), Mat(Darker, 0.3), 0.04);
                var rnd = new Random(7);
                for (int i = 0; i < 8; i++)
                {
                    var y = h / 2 - 0.16 - i * (h - 0.25) / 8;
                    Box(new Point3D(0, y, d / 2 + 0.01), new Vector3D(w * 0.86, 0.15, 0.03), Mat(Color.FromRgb(0x26, 0x2A, 0x34), 0.4));
                    for (int k = 0; k < 4; k++)
                        Box(new Point3D(w * 0.24 + k * 0.045, y, d / 2 + 0.028), new Vector3D(0.022, 0.022, 0.01), Glow(rnd.NextDouble() < 0.7 ? Teal : Color.FromRgb(0x8A, 0x9C, 0xFF)));
                    Box(new Point3D(-w * 0.3, y, d / 2 + 0.028), new Vector3D(w * 0.2, 0.02, 0.01), Mat(Color.FromRgb(0x3A, 0x3F, 0x4C), 0.5));
                }
            }

            // Tablet mit App-Raster auf dem Bildschirm
            public void Tablet()
            {
                height = 1.0; double w = 1.5, h = height, d = 0.09;
                Box(new Point3D(0, 0, 0), new Vector3D(w, h, d), Mat(Dark, 0.45), 0.03);
                var screen = new MeshGeometry3D();
                Quad(screen, new Point3D(-w * 0.45, -h * 0.42, d / 2 + 0.003), new Point3D(w * 0.45, -h * 0.42, d / 2 + 0.003), new Point3D(w * 0.45, h * 0.42, d / 2 + 0.003), new Point3D(-w * 0.45, h * 0.42, d / 2 + 0.003));
                var m = Tex(AppGrid());
                g.Children.Add(new GeometryModel3D(screen, m));
                Box(new Point3D(0, -0.03, -d / 2 - 0.02), new Vector3D(0.5, 0.5, 0.04), Mat(Darker, 0));    // Ständer
            }

            private static ImageSource AppGrid()
            {
                int w = 900, h = 500;
                var gr = new Grid { Width = w, Height = h, Background = new LinearGradientBrush(Color.FromRgb(0x14, 0x18, 0x2A), Color.FromRgb(0x08, 0x09, 0x10), 90) };
                var wrap = new WrapPanel { Margin = new Thickness(70, 60, 40, 40) };
                foreach (var a in Apps.All.Take(10))
                {
                    var tile = new Border { Width = 130, Height = 130, CornerRadius = new CornerRadius(Tokens.RadiusXL), Margin = new Thickness(18), Background = new SolidColorBrush(Tokens.White(0x26)) };
                    tile.Child = new TextBlock { Text = a.Icon, FontFamily = HubOverlay.Icons, FontSize = 62, Foreground = new SolidColorBrush(Color.FromRgb((byte)Math.Min(255, a.C1.R + 60), (byte)Math.Min(255, a.C1.G + 60), (byte)Math.Min(255, a.C1.B + 60))), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                    wrap.Children.Add(tile);
                }
                gr.Children.Add(wrap);
                gr.Measure(new Size(w, h)); gr.Arrange(new Rect(0, 0, w, h)); gr.UpdateLayout();
                var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32); rtb.Render(gr); rtb.Freeze();
                return rtb;
            }

            // Konsolen: gemeinsame Bauweise, Maße/Farben/Details je Konsole
            public void Console(string key, PlatformInfo info)
            {
                var body = info?.Case?.Body ?? Dark;
                var band = info?.Case?.BannerBg ?? Accent;
                Color C(int r, int gg, int b) => Color.FromRgb((byte)r, (byte)gg, (byte)b);
                switch (key)
                {
                    case "nes":
                        height = 0.5; Box(new Point3D(0, 0, 0), new Vector3D(1.55, 0.5, 1.3), Mat(C(0xC9, 0xC9, 0xC4), 0.15), 0.02);
                        Box(new Point3D(0, -0.11, 0.655), new Vector3D(1.5, 0.24, 0.02), Mat(C(0x3A, 0x3A, 0x3E), 0.1));
                        Box(new Point3D(0, 0.1, 0.66), new Vector3D(0.9, 0.12, 0.02), Mat(C(0x8E, 0x8E, 0x8A), 0.1));
                        Box(new Point3D(-0.55, -0.11, 0.672), new Vector3D(0.12, 0.05, 0.02), Glow(C(0xE0, 0x30, 0x30)));
                        break;
                    case "snes":
                        height = 0.45; Box(new Point3D(0, 0, 0), new Vector3D(1.45, 0.42, 1.35), Mat(C(0xCF, 0xCF, 0xD2), 0.15), 0.06);
                        Box(new Point3D(-0.3, 0.215, 0.2), new Vector3D(0.18, 0.04, 0.12), Mat(C(0x7B, 0x6F, 0xB8), 0.3));
                        Box(new Point3D(0.3, 0.215, 0.2), new Vector3D(0.18, 0.04, 0.12), Mat(C(0x7B, 0x6F, 0xB8), 0.3));
                        Box(new Point3D(0, 0.215, -0.15), new Vector3D(0.7, 0.03, 0.4), Mat(C(0x9A, 0x9A, 0xA0), 0.1));
                        Box(new Point3D(-0.55, -0.05, 0.68), new Vector3D(0.06, 0.03, 0.01), Glow(C(0xE0, 0x30, 0x30)));
                        break;
                    case "n64":
                        height = 0.5; Box(new Point3D(0, 0, 0), new Vector3D(1.6, 0.5, 1.2), Mat(C(0x2C, 0x2D, 0x31), 0.3), 0.08);
                        Box(new Point3D(0, 0.255, 0), new Vector3D(0.7, 0.03, 0.3), Mat(C(0x14, 0x14, 0x16), 0));
                        for (int i = 0; i < 4; i++) Box(new Point3D(-0.36 + i * 0.24, -0.08, 0.605), new Vector3D(0.14, 0.1, 0.01), Mat(C(0x18, 0x18, 0x1A), 0));
                        Box(new Point3D(0.6, 0.1, 0.61), new Vector3D(0.05, 0.03, 0.01), Glow(C(0xE0, 0x30, 0x30)));
                        break;
                    case "gc":
                        height = 0.95; Box(new Point3D(0, 0, 0), new Vector3D(1.05, 0.95, 1.15), Mat(C(0x5B, 0x4F, 0xC8), 0.35), 0.06);
                        Box(new Point3D(0, 0.49, -0.42), new Vector3D(0.7, 0.07, 0.12), Mat(C(0x3E, 0x35, 0x8E), 0.3));       // Griff
                        Box(new Point3D(0, 0.48, 0.1), new Vector3D(0.8, 0.02, 0.8), Mat(C(0x4C, 0x42, 0xAE), 0.3));           // Deckel
                        for (int i = 0; i < 4; i++) Box(new Point3D(-0.36 + i * 0.24, -0.25, 0.58), new Vector3D(0.14, 0.12, 0.01), Mat(C(0x2E, 0x28, 0x6C), 0));
                        Box(new Point3D(0.35, 0.1, 0.585), new Vector3D(0.05, 0.05, 0.01), Glow(Teal));
                        break;
                    case "wii":
                        height = 1.3; Box(new Point3D(0, 0, 0), new Vector3D(0.4, 1.3, 1.2), Mat(C(0xF2, 0xF2, 0xF2), 0.4), 0.04);
                        Box(new Point3D(0, 0.15, 0.605), new Vector3D(0.035, 0.85, 0.01), Glow(C(0x5C, 0xC8, 0xFF)));
                        break;
                    case "wiiu":
                        height = 0.36; Box(new Point3D(0, 0, 0), new Vector3D(1.4, 0.36, 1.05), Mat(C(0x1A, 0x1A, 0x1E), 0.6), 0.1);
                        Box(new Point3D(0, 0.04, 0.53), new Vector3D(1.0, 0.025, 0.01), Mat(C(0x08, 0x08, 0x0A), 0));
                        Box(new Point3D(0.6, -0.08, 0.53), new Vector3D(0.05, 0.03, 0.01), Glow(C(0x5C, 0xC8, 0xFF)));
                        break;
                    case "switch":
                        height = 0.85; Box(new Point3D(0, -0.1, 0), new Vector3D(1.3, 0.65, 0.4), Mat(C(0x2B, 0x2B, 0x2E), 0.2), 0.05);
                        Box(new Point3D(0, 0.12, 0.23), new Vector3D(1.02, 0.6, 0.06), Mat(C(0x0E, 0x0E, 0x10), 0.6));
                        Box(new Point3D(0, 0.12, 0.262), new Vector3D(0.86, 0.5, 0.005), Glow(C(0x22, 0x2A, 0x44)));
                        Box(new Point3D(-0.57, 0.12, 0.23), new Vector3D(0.14, 0.6, 0.065), Mat(C(0x00, 0xA6, 0xD6), 0.3));
                        Box(new Point3D(0.57, 0.12, 0.23), new Vector3D(0.14, 0.6, 0.065), Mat(C(0xE6, 0x3B, 0x3B), 0.3));
                        break;
                    case "gb": case "gbc": case "gba": case "ds": case "3ds": case "psp": case "vita":
                        {
                            var vertical = key == "gb" || key == "gbc";
                            var col = key == "gbc" ? C(0x7A, 0x3C, 0xC8) : key == "gb" ? C(0xC8, 0xC6, 0xBE) : key == "gba" ? C(0x4B, 0x3C, 0xB0) : key == "3ds" ? C(0x22, 0x2E, 0x6A) : body;
                            double w = vertical ? 0.85 : 1.45, h = vertical ? 1.4 : 0.75; height = h;
                            Box(new Point3D(0, 0, 0), new Vector3D(w, h, 0.16), Mat(col, 0.35), 0.04);
                            if (key == "ds" || key == "3ds")
                            {
                                Box(new Point3D(0, h * 0.62, -0.05), new Vector3D(w, h * 0.95, 0.06), Mat(col, 0.35), 0.03);
                                Box(new Point3D(0, h * 0.62, -0.015), new Vector3D(w * 0.6, h * 0.62, 0.005), Glow(C(0x22, 0x2A, 0x44)));
                                height = h * 1.6;
                            }
                            var sw = vertical ? w * 0.7 : w * 0.45; var sh = vertical ? h * 0.38 : h * 0.6;
                            Box(new Point3D(0, vertical ? h * 0.18 : 0, 0.083), new Vector3D(sw + 0.08, sh + 0.08, 0.005), Mat(C(0x30, 0x30, 0x36), 0.2));
                            Box(new Point3D(0, vertical ? h * 0.18 : 0, 0.086), new Vector3D(sw, sh, 0.005), Glow(key == "gb" ? C(0x6E, 0x86, 0x3A) : C(0x22, 0x2A, 0x44)));
                            var by = vertical ? -h * 0.28 : 0; var bx = vertical ? w * 0.25 : w * 0.38;
                            Box(new Point3D(-bx, by, 0.085), new Vector3D(0.16, 0.05, 0.02), Mat(Darker, 0.1));
                            Box(new Point3D(-bx, by, 0.085), new Vector3D(0.05, 0.16, 0.02), Mat(Darker, 0.1));
                            Box(new Point3D(bx - 0.04, by - 0.03, 0.085), new Vector3D(0.07, 0.07, 0.02), Mat(C(0xB0, 0x20, 0x50), 0.3));
                            Box(new Point3D(bx + 0.06, by + 0.04, 0.085), new Vector3D(0.07, 0.07, 0.02), Mat(C(0xB0, 0x20, 0x50), 0.3));
                            if (key == "ds" || key == "3ds") Box(new Point3D(0, 0, 0.083), new Vector3D(w * 0.42, h * 0.55, 0.004), Glow(C(0x1A, 0x20, 0x34)));
                            break;
                        }
                    default:
                        {
                            // Heimkonsole allgemein: flaches Gehäuse in Konsolenfarbe mit Farbband und Leuchte (PS/Xbox/Sega …)
                            var tall = key == "ps5" || key == "xsx";
                            height = tall ? 1.4 : 0.42;
                            var w = tall ? 0.55 : 1.45; var d = tall ? 1.15 : 1.15;
                            var col = body.R + body.G + body.B < 60 ? C(0x22, 0x24, 0x2A) : body;
                            if (key == "ps5") col = C(0xEE, 0xEF, 0xF2);
                            Box(new Point3D(0, 0, 0), new Vector3D(w, height, d), Mat(col, 0.45), 0.05);
                            Box(new Point3D(0, tall ? 0 : height * 0.18, d / 2 + 0.006), new Vector3D(tall ? 0.03 : w * 0.8, tall ? height * 0.8 : 0.025, 0.01), Mat(Darker, 0));
                            var bandCol = band.R + band.G + band.B < 90 ? Accent : band;
                            Box(new Point3D(tall ? w * 0.3 : w * 0.38, tall ? -height * 0.35 : -height * 0.2, d / 2 + 0.01), new Vector3D(0.06, 0.04, 0.01), Glow(bandCol));
                            if (key == "ps5") { Box(new Point3D(0, 0, 0), new Vector3D(w * 0.55, height * 1.02, d * 0.98), Mat(C(0x14, 0x15, 0x19), 0.4)); }
                            break;
                        }
                }
            }
        }
    }
}
