using Playnite.SDK.Data;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

namespace ConsoleHub
{
    /// <summary>
    /// Real 3D models (glTF 2.0 / .glb) for the shelf, e.g. from Sketchfab ("Download 3D Model" -> glTF).
    /// Location: C:\Emulation\Modelle\&lt;key&gt;\modell.glb (or .gltf) - keys like n64, snes, nes, gb, gba, switch, ps2 ...
    /// Optionally next to it modell.json:
    ///   { "label": "Label",          // material or node name whose surface gets the game cover (substring)
    ///     "rotateY": 0, "rotateX": 0,  // correct orientation (degrees), front should face the camera (+Z)
    ///     "height": 0.8,                // height on the shelf (world units, case ~1.4)
    ///     "gloss": 0.3 }                // highlight (0 = matte)
    /// Without a setting, a material with "label", "sticker", "cover" or "decal" in its name is used as the label.
    /// WPF ignores custom PBR maps (normal/roughness) - the base colour texture and the shape are kept.
    /// </summary>
    internal class ExternalModel
    {
        public class Part { public MeshGeometry3D Mesh; public Brush Brush; public bool IsLabel; public bool Blend; }
        public List<Part> Parts = new List<Part>();
        public double W, H, D, Gloss = 0.3, LabelAspect = 1.0;

        public static string Root => LumenPaths.Models;
        private static readonly Dictionary<string, ExternalModel> cache = new Dictionary<string, ExternalModel>();

        /// <summary>Preload all available models in the background (no stutter on first display).</summary>
        public static void Preload()
        {
            if (!Directory.Exists(Root)) return;
            // 3.3: separate folder for console housings (kept apart from the modules/cases on the shelf)
            try
            {
                var kd = Path.Combine(Root, "_konsolen"); Directory.CreateDirectory(kd);
                var readme = Path.Combine(kd, "_LIES MICH.txt");
                if (!File.Exists(readme)) File.WriteAllText(readme,
                    "This is where the 3D models of the consoles themselves live (Emulation main menu + console select).\r\n\r\n" +
                    "File: <key>.glb   (or .gltf / .stl / .obj)   e.g.  gc.glb  or  n64.stl\r\n" +
                    "or a folder <key>\\ with any file name (e.g. an extracted download).\r\n" +
                    "Key: nes, snes, n64, gc, wii, wiiu, switch, gb, gbc, gba, ds, 3ds, ps1, ps2, ps3, ps4, ps5, psp, vita, xbox, x360, xone, xsx, md, sms, gg, dc, saturn, segacd, 32x\r\n\r\n" +
                    "If the model is upside down or lying on its side: create <key>.json next to it, e.g.\r\n" +
                    "  { \"flip\": true }                      (turn upside down)\r\n" +
                    "  { \"up\": \"z\" }                        (file is Z-up; possible: y, -y, z, -z, x, -x)\r\n" +
                    "  { \"rotateY\": 90, \"color\": \"#5A4FCF\" }  (rotate / color, only for .stl/.obj)\r\n" +
                    "Not supported: .fbx .blend .3ds .dae - export as .glb from Blender first.\r\n" +
                    "Cartridges/cases for the shelf are still located in <key>\\modell.*\r\n");
            }
            catch { }
            System.Threading.Tasks.Task.Run(() =>
            {
                foreach (var d in Directory.GetDirectories(Root))
                    if (!Path.GetFileName(d).StartsWith("_") && Directory.EnumerateFiles(d, "*.*", SearchOption.AllDirectories).Any(f => !f.EndsWith(".md") && !f.EndsWith(".json"))) For(Path.GetFileName(d));
            });
        }

        public static ExternalModel For(string key)
        {
            lock (cache)
            {
                if (cache.TryGetValue(key, out var m)) return m;
                try { m = Load(key); }
                catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "3D model " + key); m = null; }
                cache[key] = m;
                return m;
            }
        }

        private class Settings
        {
            public string label { get; set; } public double rotateY { get; set; } public double rotateX { get; set; } public double rotateZ { get; set; }
            public double height { get; set; } public double gloss { get; set; } = 0.3;
            public string color { get; set; }            // override plastic colour, e.g. "#8C8F95"
            public double[] labelRect { get; set; }      // label: [x, y, width, height] relative to the front (y from the top)
            public bool flip { get; set; }               // swap front/back if the automatic detection is wrong
            public bool labelFlipV { get; set; }         // label art upside down/mirrored in the model's own UVs -> flip vertically
            public bool labelFlipH { get; set; }         // ... or horizontally
        }

        /// <summary>Flips the label UVs (0..1) of the label parts, for models whose own UV layout shows the cover mirrored.</summary>
        private static void FlipLabelUv(ExternalModel m, Settings cfg)
        {
            if (!cfg.labelFlipV && !cfg.labelFlipH) return;
            foreach (var p in m.Parts.Where(x => x.IsLabel))
            {
                var res = new PointCollection(p.Mesh.TextureCoordinates.Count);
                foreach (var t in p.Mesh.TextureCoordinates) res.Add(new Point(cfg.labelFlipH ? 1 - t.X : t.X, cfg.labelFlipV ? 1 - t.Y : t.Y));
                p.Mesh.TextureCoordinates = res;
            }
        }

        private static ExternalModel LoadPrintFile(string key, string file, Settings cfg)
        {
            var info = PlatformInfo.ByKey(key);
            var st = info?.Case;
            var tris = MeshFiles.ReadTriangles(file);
            var before = tris.Count / 3;
            tris = MeshFiles.Simplify(tris, MeshFiles.TargetTriangles);
            var tall = st == null || st.Form != CaseForm.Cart || st.H >= st.W;
            var m = MeshFiles.AutoOrient(tris, tall);
            if (cfg.flip) m.Rotate(new Quaternion(new Vector3D(0, 1, 0), 180));
            if (cfg.rotateZ != 0) m.Rotate(new Quaternion(new Vector3D(0, 0, 1), cfg.rotateZ));
            if (cfg.rotateX != 0) m.Rotate(new Quaternion(new Vector3D(1, 0, 0), cfg.rotateX));
            if (cfg.rotateY != 0) m.Rotate(new Quaternion(new Vector3D(0, 1, 0), cfg.rotateY));
            for (int i = 0; i < tris.Count; i++) tris[i] = m.Transform(tris[i]);
            // centre and bring to shelf height
            var b = MeshFiles.Bounds(tris);
            var height = cfg.height > 0 ? cfg.height : (st?.H ?? 1.0);
            var s = height / Math.Max(1e-6, b.SizeY);
            for (int i = 0; i < tris.Count; i++)
                tris[i] = new Point3D((tris[i].X - (b.X + b.SizeX / 2)) * s, (tris[i].Y - (b.Y + b.SizeY / 2)) * s, (tris[i].Z - (b.Z + b.SizeZ / 2)) * s);
            var recess = cfg.labelRect == null ? MeshFiles.FindLabelRecess(tris) : null;
            var label = cfg.labelRect != null && cfg.labelRect.Length == 4 ? new Rect(cfg.labelRect[0], cfg.labelRect[1], cfg.labelRect[2], cfg.labelRect[3])
                      : recess ?? (st != null && st.Form == CaseForm.Cart ? st.Label : new Rect(0.03, 0.02, 0.94, 0.96));
            MeshFiles.Build(tris, label, out var body, out var labelMesh);
            var color = st?.Body ?? Color.FromRgb(0x2A, 0x2B, 0x31);
            if (!string.IsNullOrEmpty(cfg.color)) try { color = (Color)ColorConverter.ConvertFromString(cfg.color); } catch { }
            var em = new ExternalModel { Gloss = cfg.gloss };
            if (cfg.labelFlipV || cfg.labelFlipH)
            {
                var uvs = new PointCollection(labelMesh.TextureCoordinates.Count);
                foreach (var t in labelMesh.TextureCoordinates) uvs.Add(new Point(cfg.labelFlipH ? 1 - t.X : t.X, cfg.labelFlipV ? 1 - t.Y : t.Y));
                labelMesh.TextureCoordinates = uvs;
            }
            body.Freeze(); labelMesh.Freeze();
            var bodyBrush = new SolidColorBrush(color); bodyBrush.Freeze();
            em.Parts.Add(new Part { Mesh = body, Brush = bodyBrush });
            if (labelMesh.TriangleIndices.Count > 0) em.Parts.Add(new Part { Mesh = labelMesh, IsLabel = true });
            var bb = MeshFiles.Bounds(tris);
            em.W = bb.SizeX; em.H = bb.SizeY; em.D = bb.SizeZ;
            em.LabelAspect = Math.Max(0.3, Math.Min(3, (label.Height * bb.SizeY) / Math.Max(1e-6, label.Width * bb.SizeX)));
            ConsoleHubPlugin.Log.Info($"3D-print model loaded: {key} ({Path.GetFileName(file)}, {before} -> {tris.Count / 3} triangles, label {labelMesh.TriangleIndices.Count / 3} triangles, recess detected={recess != null})");
            return em;
        }

        private static bool IsConsoleFile(string f) => Path.GetFileNameWithoutExtension(f).Equals("konsole", StringComparison.OrdinalIgnoreCase);

        private static ExternalModel Load(string key)
        {
            var dir = Path.Combine(Root, key);
            if (!Directory.Exists(dir)) return null;
            // just put a Sketchfab download (ZIP with scene.gltf + textures) into the folder -> it is unpacked here
            if (!Directory.EnumerateFiles(dir, "*.gl*", SearchOption.AllDirectories).Any(f => f.EndsWith(".glb") || f.EndsWith(".gltf")))
                foreach (var zip in Directory.GetFiles(dir, "*.zip"))
                    try { System.IO.Compression.ZipFile.ExtractToDirectory(zip, dir); } catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Model ZIP " + zip); }
            // 3.3: console housings (konsole.*) do NOT belong to the module/case on the shelf
            var file = Directory.EnumerateFiles(dir, "*.glb", SearchOption.AllDirectories).Concat(Directory.EnumerateFiles(dir, "*.gltf", SearchOption.AllDirectories)).FirstOrDefault(f => !IsConsoleFile(f));
            var cfgFile0 = Path.Combine(dir, "modell.json");
            if (file == null)
            {
                // 3D-print file (STL/OBJ): shape only -> simplify, align, colour, project label on it
                var mesh = Directory.EnumerateFiles(dir, "*.stl", SearchOption.AllDirectories).Concat(Directory.EnumerateFiles(dir, "*.obj", SearchOption.AllDirectories)).Where(f => !IsConsoleFile(f))
                                    .OrderByDescending(f => Path.GetFileNameWithoutExtension(f).Equals("modell", StringComparison.OrdinalIgnoreCase))
                                    .ThenByDescending(f => Path.GetFileName(f).IndexOf("front", StringComparison.OrdinalIgnoreCase) >= 0 || Path.GetFileName(f).IndexOf("top", StringComparison.OrdinalIgnoreCase) >= 0)
                                    .ThenByDescending(f => new FileInfo(f).Length).FirstOrDefault();
                if (mesh == null) return null;
                return LoadPrintFile(key, mesh, File.Exists(cfgFile0) ? new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Settings>(File.ReadAllText(cfgFile0)) : new Settings());
            }
            var cfgFile = Path.Combine(dir, "modell.json");
            var cfg = File.Exists(cfgFile) ? new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Settings>(File.ReadAllText(cfgFile)) : new Settings();
            var g = GltfFile.Read(file);
            var m = g.Build(cfg.label);
            if (m.Parts.Count == 0) return null;
            FlipLabelUv(m, cfg);

            // align, centre and scale to shelf height
            var rot = new Transform3DGroup();
            if (cfg.rotateX != 0) rot.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(1, 0, 0), cfg.rotateX)));
            if (cfg.rotateY != 0) rot.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 1, 0), cfg.rotateY)));
            var bounds = Rect3D.Empty;
            foreach (var p in m.Parts) foreach (var v in p.Mesh.Positions) bounds.Union(rot.Transform(v));
            // R7: same shelf height as the built-in case of this console (glb carts/cases were 1.0 = several times too big)
            var height = cfg.height > 0 ? cfg.height : (PlatformInfo.ByKey(key)?.Case?.H ?? 1.0);
            var s = height / Math.Max(1e-6, bounds.SizeY);
            var cx = bounds.X + bounds.SizeX / 2; var cy = bounds.Y + bounds.SizeY / 2; var cz = bounds.Z + bounds.SizeZ / 2;
            foreach (var p in m.Parts)
            {
                var pos = new Point3DCollection(p.Mesh.Positions.Count);
                foreach (var v in p.Mesh.Positions) { var t = rot.Transform(v); pos.Add(new Point3D((t.X - cx) * s, (t.Y - cy) * s, (t.Z - cz) * s)); }
                var nor = new Vector3DCollection(p.Mesh.Normals.Count);
                foreach (var n in p.Mesh.Normals) { var t = rot.Transform(n); t.Normalize(); nor.Add(t); }
                p.Mesh.Positions = pos;
                if (nor.Count == pos.Count) p.Mesh.Normals = nor;
                p.Mesh.Freeze();
                if (p.Brush != null && p.Brush.CanFreeze && !p.Brush.IsFrozen) p.Brush.Freeze();
            }
            m.W = bounds.SizeX * s; m.H = height; m.D = bounds.SizeZ * s;
            var lb = Rect3D.Empty;
            foreach (var p in m.Parts.Where(x => x.IsLabel)) foreach (var v in p.Mesh.Positions) lb.Union(v);
            if (!lb.IsEmpty && lb.SizeX > 1e-6) m.LabelAspect = Math.Max(0.3, Math.Min(3, lb.SizeY / lb.SizeX));
            m.Gloss = cfg.gloss;
            ConsoleHubPlugin.Log.Info($"3D model loaded: {key} ({m.Parts.Count} parts, {m.Parts.Sum(p => p.Mesh.TriangleIndices.Count) / 3} triangles, label={m.Parts.Any(p => p.IsLabel)})");
            return m;
        }
    }

    /// <summary>Minimal glTF 2.0 reader (meshes, node transforms, base colour/texture).</summary>
    internal class GltfFile
    {
        // ---- JSON structure (only needed fields) ----
        public class Root
        {
            public List<Node> nodes { get; set; } = new List<Node>();
            public List<Mesh> meshes { get; set; } = new List<Mesh>();
            public List<Accessor> accessors { get; set; } = new List<Accessor>();
            public List<BufferView> bufferViews { get; set; } = new List<BufferView>();
            public List<Buffer> buffers { get; set; } = new List<Buffer>();
            public List<Material> materials { get; set; } = new List<Material>();
            public List<Texture> textures { get; set; } = new List<Texture>();
            public List<Image> images { get; set; } = new List<Image>();
            public List<Scene> scenes { get; set; } = new List<Scene>();
            public int scene { get; set; }
        }
        public class Scene { public List<int> nodes { get; set; } }
        public class Node
        {
            public string name { get; set; }
            public List<int> children { get; set; }
            public int? mesh { get; set; }
            public List<double> matrix { get; set; }
            public List<double> translation { get; set; }
            public List<double> rotation { get; set; }
            public List<double> scale { get; set; }
        }
        public class Mesh { public string name { get; set; } public List<Primitive> primitives { get; set; } }
        public class Primitive { public Dictionary<string, int> attributes { get; set; } public int? indices { get; set; } public int? material { get; set; } public int? mode { get; set; } }
        public class Accessor { public int? bufferView { get; set; } public int byteOffset { get; set; } public int componentType { get; set; } public int count { get; set; } public string type { get; set; } public bool normalized { get; set; } }
        public class BufferView { public int buffer { get; set; } public int byteOffset { get; set; } public int byteLength { get; set; } public int? byteStride { get; set; } }
        public class Buffer { public string uri { get; set; } public int byteLength { get; set; } }
        public class Material { public string name { get; set; } public Pbr pbrMetallicRoughness { get; set; } public string alphaMode { get; set; } }
        public class Pbr { public List<double> baseColorFactor { get; set; } public TexRef baseColorTexture { get; set; } }
        public class TexRef { public int index { get; set; } }
        public class Texture { public int? source { get; set; } }
        public class Image { public string uri { get; set; } public int? bufferView { get; set; } public string mimeType { get; set; } }

        private Root root;
        private readonly List<byte[]> buffers = new List<byte[]>();
        private string dir;

        public static GltfFile Read(string path)
        {
            var f = new GltfFile { dir = Path.GetDirectoryName(path) };
            var bytes = File.ReadAllBytes(path);
            string json; byte[] bin = null;
            if (bytes.Length > 12 && BitConverter.ToUInt32(bytes, 0) == 0x46546C67) // "glTF"
            {
                int pos = 12;
                json = null;
                while (pos + 8 <= bytes.Length)
                {
                    int len = BitConverter.ToInt32(bytes, pos); uint type = BitConverter.ToUInt32(bytes, pos + 4);
                    if (type == 0x4E4F534A) json = Encoding.UTF8.GetString(bytes, pos + 8, len);
                    else if (type == 0x004E4942) { bin = new byte[len]; Array.Copy(bytes, pos + 8, bin, 0, len); }
                    pos += 8 + len;
                }
            }
            else json = Encoding.UTF8.GetString(bytes);
            f.root = new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Root>(json); // .NET's own reader: also testable outside Playnite
            foreach (var b in f.root.buffers)
            {
                if (b.uri == null) f.buffers.Add(bin);
                else if (b.uri.StartsWith("data:")) f.buffers.Add(Convert.FromBase64String(b.uri.Substring(b.uri.IndexOf(',') + 1)));
                else f.buffers.Add(File.ReadAllBytes(Path.Combine(f.dir, Uri.UnescapeDataString(b.uri))));
            }
            return f;
        }

        private float[] ReadFloats(int accessorIndex, int comps)
        {
            var a = root.accessors[accessorIndex];
            var res = new float[a.count * comps];
            if (a.bufferView == null) return res;
            var bv = root.bufferViews[a.bufferView.Value];
            var buf = buffers[bv.buffer];
            int csize = a.componentType == 5126 ? 4 : a.componentType == 5123 || a.componentType == 5122 ? 2 : 1;
            int stride = bv.byteStride ?? csize * comps;
            int start = bv.byteOffset + a.byteOffset;
            for (int i = 0; i < a.count; i++)
                for (int c = 0; c < comps; c++)
                {
                    int o = start + i * stride + c * csize;
                    float v;
                    switch (a.componentType)
                    {
                        case 5126: v = BitConverter.ToSingle(buf, o); break;
                        case 5123: v = BitConverter.ToUInt16(buf, o) / (a.normalized ? 65535f : 1f); break;
                        case 5122: v = BitConverter.ToInt16(buf, o) / (a.normalized ? 32767f : 1f); break;
                        case 5121: v = buf[o] / (a.normalized ? 255f : 1f); break;
                        default: v = (sbyte)buf[o] / (a.normalized ? 127f : 1f); break;
                    }
                    res[i * comps + c] = v;
                }
            return res;
        }

        private int[] ReadIndices(int accessorIndex)
        {
            var a = root.accessors[accessorIndex];
            var bv = root.bufferViews[a.bufferView.Value];
            var buf = buffers[bv.buffer];
            int start = bv.byteOffset + a.byteOffset;
            var res = new int[a.count];
            for (int i = 0; i < a.count; i++)
            {
                switch (a.componentType)
                {
                    case 5125: res[i] = (int)BitConverter.ToUInt32(buf, start + i * 4); break;
                    case 5123: res[i] = BitConverter.ToUInt16(buf, start + i * 2); break;
                    default: res[i] = buf[start + i]; break;
                }
            }
            return res;
        }

        private readonly Dictionary<int, Brush> brushCache = new Dictionary<int, Brush>();
        private Brush MaterialBrush(int? matIndex)
        {
            if (matIndex == null || matIndex.Value >= root.materials.Count) return new SolidColorBrush(Color.FromRgb(0x9A, 0x9C, 0xA2));
            if (brushCache.TryGetValue(matIndex.Value, out var cached)) return cached;
            var mat = root.materials[matIndex.Value];
            var pbr = mat.pbrMetallicRoughness;
            Brush b = null;
            if (pbr?.baseColorTexture != null)
            {
                try
                {
                    var tex = root.textures[pbr.baseColorTexture.index];
                    var img = root.images[tex.source ?? 0];
                    byte[] data;
                    if (img.bufferView != null)
                    {
                        var bv = root.bufferViews[img.bufferView.Value];
                        data = new byte[bv.byteLength];
                        Array.Copy(buffers[bv.buffer], bv.byteOffset, data, 0, bv.byteLength);
                    }
                    else if (img.uri.StartsWith("data:")) data = Convert.FromBase64String(img.uri.Substring(img.uri.IndexOf(',') + 1));
                    else data = File.ReadAllBytes(Path.Combine(dir, Uri.UnescapeDataString(img.uri)));
                    var bmp = new BitmapImage();
                    bmp.BeginInit(); bmp.CacheOption = BitmapCacheOption.OnLoad; bmp.StreamSource = new MemoryStream(data);
                    bmp.DecodePixelWidth = 1024; // enough for the shelf, saves memory
                    bmp.EndInit(); bmp.Freeze();
                    // R7: glTF default alphaMode is OPAQUE = texture alpha must be ignored (WPF used it -> see-through shells, half-drawn screens)
                    BitmapSource src = bmp;
                    if (!IsBlend(mat) && !string.Equals(mat.alphaMode, "MASK", StringComparison.OrdinalIgnoreCase)) { var conv = new FormatConvertedBitmap(bmp, PixelFormats.Bgr32, null, 0); conv.Freeze(); src = conv; }
                    var ib = new ImageBrush(src) { ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, 1, 1), TileMode = TileMode.Tile };
                    RenderOptions.SetBitmapScalingMode(ib, BitmapScalingMode.HighQuality);
                    b = ib;
                }
                catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "glTF texture"); }
            }
            if (b == null)
            {
                var f = pbr?.baseColorFactor;
                var c = f != null && f.Count >= 3
                    ? Color.FromRgb(ToSrgb(f[0]), ToSrgb(f[1]), ToSrgb(f[2]))
                    : Color.FromRgb(0x9A, 0x9C, 0xA2);
                // R7: pure black (e.g. Xbox 360 Elite) renders as a flat silhouette with WPF's diffuse-only lighting -> lift to a dark grey
                if (c.R < 0x24 && c.G < 0x24 && c.B < 0x24) c = Color.FromRgb(0x24, 0x25, 0x28);
                b = new SolidColorBrush(c);
            }
            brushCache[matIndex.Value] = b;
            return b;
        }

        private static bool IsBlend(Material m) => string.Equals(m?.alphaMode, "BLEND", StringComparison.OrdinalIgnoreCase);
        private bool IsBlend(int? matIndex) => matIndex != null && matIndex.Value < root.materials.Count && IsBlend(root.materials[matIndex.Value]);

        private static byte ToSrgb(double lin)
        {
            lin = Math.Max(0, Math.Min(1, lin));
            var s = lin <= 0.0031308 ? lin * 12.92 : 1.055 * Math.Pow(lin, 1 / 2.4) - 0.055;
            return (byte)Math.Round(s * 255);
        }

        public ExternalModel Build(string labelHint)
        {
            var model = new ExternalModel();
            var sceneNodes = root.scenes.Count > 0 ? root.scenes[Math.Min(root.scene, root.scenes.Count - 1)].nodes : Enumerable.Range(0, root.nodes.Count).ToList();
            var keys = string.IsNullOrEmpty(labelHint) ? new[] { "label", "sticker", "cover", "decal" } : new[] { labelHint.ToLowerInvariant() };
            foreach (var n in sceneNodes) Walk(n, Matrix3D.Identity, model, keys, 0);
            // R7: WPF has no transparency sorting - draw blended parts (glass) after everything opaque, or they hide what is behind them
            model.Parts = model.Parts.Where(p => !p.Blend).Concat(model.Parts.Where(p => p.Blend)).ToList();
            return model;
        }

        private void Walk(int nodeIndex, Matrix3D parent, ExternalModel model, string[] labelKeys, int depth)
        {
            // 1.2: a corrupt file with a node loop would overflow the stack (uncatchable -> Playnite ends)
            if (depth > 64 || nodeIndex < 0 || nodeIndex >= root.nodes.Count) return;
            var node = root.nodes[nodeIndex];
            var local = Matrix3D.Identity;
            if (node.matrix != null && node.matrix.Count == 16)
            {
                var m = node.matrix;
                local = new Matrix3D(m[0], m[1], m[2], m[3], m[4], m[5], m[6], m[7], m[8], m[9], m[10], m[11], m[12], m[13], m[14], m[15]);
            }
            else
            {
                if (node.scale != null) local.Scale(new Vector3D(node.scale[0], node.scale[1], node.scale[2]));
                if (node.rotation != null) local.Rotate(new Quaternion(node.rotation[0], node.rotation[1], node.rotation[2], node.rotation[3]));
                if (node.translation != null) local.Translate(new Vector3D(node.translation[0], node.translation[1], node.translation[2]));
            }
            var world = local * parent;
            if (node.mesh != null)
            {
                var mesh = root.meshes[node.mesh.Value];
                foreach (var prim in mesh.primitives)
                {
                    if (prim.mode != null && prim.mode.Value != 4) continue; // triangles only
                    if (!prim.attributes.TryGetValue("POSITION", out var posAcc)) continue;
                    var pos = ReadFloats(posAcc, 3);
                    var g = new MeshGeometry3D();
                    var normalMatrix = world; normalMatrix.OffsetX = normalMatrix.OffsetY = normalMatrix.OffsetZ = 0;
                    for (int i = 0; i < pos.Length; i += 3) g.Positions.Add(world.Transform(new Point3D(pos[i], pos[i + 1], pos[i + 2])));
                    if (prim.attributes.TryGetValue("NORMAL", out var norAcc))
                    {
                        var nor = ReadFloats(norAcc, 3);
                        for (int i = 0; i < nor.Length; i += 3) { var v = normalMatrix.Transform(new Vector3D(nor[i], nor[i + 1], nor[i + 2])); v.Normalize(); g.Normals.Add(v); }
                    }
                    if (prim.attributes.TryGetValue("TEXCOORD_0", out var uvAcc))
                    {
                        var uv = ReadFloats(uvAcc, 2);
                        for (int i = 0; i < uv.Length; i += 2) g.TextureCoordinates.Add(new Point(uv[i], uv[i + 1]));
                    }
                    var idx = prim.indices != null ? ReadIndices(prim.indices.Value) : Enumerable.Range(0, g.Positions.Count).ToArray();
                    // mirroring in the node matrix reverses the face direction
                    var flip = world.Determinant < 0;
                    for (int i = 0; i + 2 < idx.Length; i += 3)
                    {
                        g.TriangleIndices.Add(idx[i]);
                        g.TriangleIndices.Add(flip ? idx[i + 2] : idx[i + 1]);
                        g.TriangleIndices.Add(flip ? idx[i + 1] : idx[i + 2]);
                    }
                    var matName = prim.material != null && prim.material.Value < root.materials.Count ? root.materials[prim.material.Value].name ?? "" : "";
                    var hay = (matName + " " + (node.name ?? "") + " " + (mesh.name ?? "")).ToLowerInvariant();
                    var isLabel = labelKeys.Any(k => hay.Contains(k));
                    if (isLabel) NormalizeUv(g);
                    model.Parts.Add(new ExternalModel.Part { Mesh = g, Brush = isLabel ? null : MaterialBrush(prim.material), IsLabel = isLabel, Blend = IsBlend(prim.material) });
                }
            }
            if (node.children != null) foreach (var c in node.children) Walk(c, world, model, labelKeys, depth + 1);
        }

        /// <summary>Stretch label UVs to 0..1 so the game cover exactly fills the label surface.</summary>
        private static void NormalizeUv(MeshGeometry3D g)
        {
            if (g.TextureCoordinates.Count == 0) return;
            double minX = g.TextureCoordinates.Min(p => p.X), maxX = g.TextureCoordinates.Max(p => p.X);
            double minY = g.TextureCoordinates.Min(p => p.Y), maxY = g.TextureCoordinates.Max(p => p.Y);
            double w = Math.Max(1e-6, maxX - minX), h = Math.Max(1e-6, maxY - minY);
            var res = new PointCollection(g.TextureCoordinates.Count);
            foreach (var p in g.TextureCoordinates) res.Add(new Point((p.X - minX) / w, (p.Y - minY) / h));
            g.TextureCoordinates = res;
        }
    }
}
