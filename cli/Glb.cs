// Writes the assembled sim as one binary glTF 2.0 file: a mesh per body part, one shared skeleton, embedded textures.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace TS4SimRipper
{
    sealed class GlbWriter
    {
        readonly MemoryStream bin = new MemoryStream();
        readonly List<object> views = new List<object>(), accessors = new List<object>(), images = new List<object>(), textures = new List<object>(),
            materials = new List<object>(), meshes = new List<object>(), nodes = new List<object>();
        readonly RIG rig;
        readonly Dictionary<uint, int> joint = new Dictionary<uint, int>();
        public readonly List<string> Warnings = new List<string>();
        public int Triangles { get; private set; }

        public GlbWriter(RIG rig)
        {
            this.rig = rig;
            for (int i = 0; i < rig.NumberBones; i++) joint.TryAdd(rig.Bones[i].BoneHash, i);
        }

        /// <summary>Adds the 4-byte aligned data as a buffer view.</summary>
        int View(ReadOnlySpan<byte> data, int target = 0)
        {
            while (bin.Length % 4 != 0) bin.WriteByte(0);
            var v = new Dictionary<string, object> { ["buffer"] = 0, ["byteOffset"] = bin.Length, ["byteLength"] = data.Length };
            if (target != 0) v["target"] = target;
            bin.Write(data);
            views.Add(v);
            return views.Count - 1;
        }

        int Accessor<T>(T[] data, int perItem, string type, int component, int target, bool bounds = false) where T : unmanaged
        {
            var a = new Dictionary<string, object>
            {
                ["bufferView"] = View(System.Runtime.InteropServices.MemoryMarshal.AsBytes(data.AsSpan()), target),
                ["componentType"] = component, ["count"] = data.Length / perItem, ["type"] = type
            };
            if (bounds)
            {
                var f = (float[])(object)data;
                a["min"] = Enumerable.Range(0, perItem).Select(k => Enumerable.Range(0, f.Length / perItem).Min(i => f[i * perItem + k])).ToArray();
                a["max"] = Enumerable.Range(0, perItem).Select(k => Enumerable.Range(0, f.Length / perItem).Max(i => f[i * perItem + k])).ToArray();
            }
            accessors.Add(a);
            return accessors.Count - 1;
        }

        public int? Texture(Bitmap img, string name)
        {
            if (img == null) return null;
            using var png = new MemoryStream();
            img.Save(png, System.Drawing.Imaging.ImageFormat.Png);
            images.Add(new { name, mimeType = "image/png", bufferView = View(png.ToArray()) });
            textures.Add(new { source = images.Count - 1, sampler = 0 });
            return textures.Count - 1;
        }

        public int Material(string name, int? color, int? roughness, int? normal, int? emission, bool blend, string role)
        {
            var pbr = new Dictionary<string, object> { ["metallicFactor"] = 0f, ["roughnessFactor"] = roughness.HasValue ? 1f : .6f };
            if (color.HasValue) pbr["baseColorTexture"] = new { index = color.Value };
            if (roughness.HasValue) pbr["metallicRoughnessTexture"] = new { index = roughness.Value };
            var m = new Dictionary<string, object> { ["name"] = name, ["doubleSided"] = true, ["alphaMode"] = blend ? "BLEND" : "MASK", ["pbrMetallicRoughness"] = pbr,
                ["extras"] = new { sim_role = role } };     // read by the Sim Studio add-on for Blender
            if (!blend) m["alphaCutoff"] = .4f;
            if (normal.HasValue) m["normalTexture"] = new { index = normal.Value };
            if (emission.HasValue) { m["emissiveTexture"] = new { index = emission.Value }; m["emissiveFactor"] = new[] { 1f, 1f, 1f }; }
            materials.Add(m);
            return materials.Count - 1;
        }

        /// <param name="pick">Chooses the material of a triangle from its three texture coordinates.</param>
        public void Mesh(string name, GEOM g, Func<float[][], int> pick)
        {
            GEOM.GeometryState state = g.GeometryStates.FirstOrDefault() ?? g.FullMeshGeometryState();
            // Keep only vertices that the exported faces use.
            var map = new Dictionary<uint, uint>();
            var order = new List<int>();
            var parts = new SortedDictionary<int, List<uint>>();
            for (int f = state.StartFace; f < state.PrimitiveCount; f++)
            {
                uint[] t = g.getFaceIndicesUint(f);
                if (t[0] == t[1] || t[1] == t[2] || t[0] == t[2]) continue;
                int material = pick(g.hasUVs ? t.Select(v => g.getUV((int)v, 0)).ToArray() : null);
                if (!parts.TryGetValue(material, out List<uint> index)) parts[material] = index = new List<uint>();
                foreach (uint v in t)
                {
                    if (!map.TryGetValue(v, out uint n)) { map[v] = n = (uint)order.Count; order.Add((int)v); }
                    index.Add(n);
                }
            }
            if (parts.Count == 0) return;
            Triangles += parts.Values.Sum(x => x.Count) / 3;

            int count = order.Count;
            float[] pos = new float[count * 3], nor = new float[count * 3], uv = new float[count * 2], weight = new float[count * 4];
            ushort[] bone = new ushort[count * 4];
            uint[] hashes = g.BoneHashList;
            int lost = 0;
            for (int i = 0; i < count; i++)
            {
                int v = order[i];
                g.getPosition(v).AsSpan(0, 3).CopyTo(pos.AsSpan(i * 3));
                float[] n = g.hasNormals ? g.getNormal(v) : new float[3];
                float len = MathF.Sqrt(n[0] * n[0] + n[1] * n[1] + n[2] * n[2]);
                for (int k = 0; k < 3; k++) nor[i * 3 + k] = len > 1e-6f ? n[k] / len : k == 1 ? 1 : 0;
                if (g.hasUVs) g.getUV(v, 0).AsSpan(0, 2).CopyTo(uv.AsSpan(i * 2));

                float sum = 0;
                if (g.hasBones)
                {
                    byte[] b = g.getBones(v), w = g.getBoneWeights(v);
                    for (int k = 0; k < 4; k++)
                    {
                        if (w[k] == 0) continue;
                        if (b[k] >= hashes.Length || !joint.TryGetValue(hashes[b[k]], out int j)) { lost++; continue; }
                        bone[i * 4 + k] = (ushort)j; weight[i * 4 + k] = w[k]; sum += w[k];
                    }
                }
                if (sum == 0) weight[i * 4] = 1;    // falls back to the root bone
                else for (int k = 0; k < 4; k++) weight[i * 4 + k] /= sum;
            }
            if (lost > 0) Warnings.Add($"Mesh {name}: {lost} bone assignments point to bones that are not in the rig and were dropped.");

            var attributes = new Dictionary<string, int>
            {
                ["POSITION"] = Accessor(pos, 3, "VEC3", 5126, 34962, true),
                ["NORMAL"] = Accessor(nor, 3, "VEC3", 5126, 34962),
                ["TEXCOORD_0"] = Accessor(uv, 2, "VEC2", 5126, 34962),
                ["JOINTS_0"] = Accessor(bone, 4, "VEC4", 5123, 34962),
                ["WEIGHTS_0"] = Accessor(weight, 4, "VEC4", 5126, 34962)
            };
            meshes.Add(new { name, primitives = parts.Select(x => new { attributes, indices = Accessor(x.Value.ToArray(), 1, "SCALAR", 5125, 34963), material = x.Key }).ToArray() });
            meshNames.Add(name);
        }
        readonly List<string> meshNames = new List<string>();

        public void Save(string path, string simName)
        {
            int bones = rig.NumberBones;
            var children = Enumerable.Range(0, bones).ToLookup(i => rig.Bones[i].ParentBoneIndex >= 0 && rig.Bones[i].ParentBoneIndex < bones ? rig.Bones[i].ParentBoneIndex : -1);
            float[] inverse = new float[bones * 16];
            for (int i = 0; i < bones; i++)
            {
                RIG.Bone b = rig.Bones[i];
                var n = new Dictionary<string, object> { ["name"] = b.BoneName, ["translation"] = b.PositionVector.Coordinates, ["rotation"] = Unit(b.LocalRotation.Coordinates) };
                float[] s = b.ScalingVector.Coordinates;
                if (s.Any(x => Math.Abs(x - 1) > 1e-6f)) n["scale"] = s;
                if (children[i].Any()) n["children"] = children[i].ToArray();
                nodes.Add(n);
                double[,] m = b.GlobalTransform.Inverse().Matrix;
                for (int c = 0; c < 4; c++) for (int r = 0; r < 4; r++) inverse[i * 16 + c * 4 + r] = r == 3 ? (c == 3 ? 1 : 0) : (float)m[r, c];
            }
            int binds = Accessor(inverse, 16, "MAT4", 5126, 0);
            int root = nodes.Count;
            var top = children[-1].ToList();
            nodes.Add(null);
            for (int i = 0; i < meshes.Count; i++) { top.Add(nodes.Count); nodes.Add(new { name = meshNames[i], mesh = i, skin = 0 }); }
            nodes[root] = new { name = simName, children = top };

            while (bin.Length % 4 != 0) bin.WriteByte(0);
            var doc = new Dictionary<string, object>
            {
                ["asset"] = new { version = "2.0", generator = "SimRipper for macOS" },
                ["scene"] = 0, ["scenes"] = new[] { new { name = simName, nodes = new[] { root } } },
                ["nodes"] = nodes, ["meshes"] = meshes, ["materials"] = materials,
                ["skins"] = new[] { new { name = simName + "_rig", inverseBindMatrices = binds, skeleton = root, joints = Enumerable.Range(0, bones).ToArray() } },
                ["accessors"] = accessors, ["bufferViews"] = views, ["buffers"] = new[] { new { byteLength = bin.Length } }
            };
            if (textures.Count > 0)
            {
                doc["images"] = images; doc["textures"] = textures;
                doc["samplers"] = new[] { new { magFilter = 9729, minFilter = 9987, wrapS = 10497, wrapT = 10497 } };
            }
            byte[] json = JsonSerializer.SerializeToUtf8Bytes(doc);
            int pad = (4 - json.Length % 4) % 4;
            using var w = new BinaryWriter(File.Create(path));
            w.Write(0x46546C67); w.Write(2); w.Write((uint)(12 + 8 + json.Length + pad + 8 + bin.Length));
            w.Write(json.Length + pad); w.Write(0x4E4F534A); w.Write(json);
            for (int i = 0; i < pad; i++) w.Write((byte)' ');
            w.Write((uint)bin.Length); w.Write(0x004E4942); w.Flush();
            bin.Position = 0; bin.CopyTo(w.BaseStream);
        }

        static float[] Unit(float[] q)
        {
            float l = MathF.Sqrt(q.Sum(x => x * x));
            return l > 1e-6f ? q.Select(x => x / l).ToArray() : new float[] { 0, 0, 0, 1 };
        }
    }

    public partial class Form1
    {
        internal void WriteGlb(string path)
        {
            var w = new GlbWriter(currentRig);
            int? spec = w.Texture(RoughnessFrom(currentSpecular, currentClothing), "roughness"), bump = w.Texture(NormalFrom(currentBump), "normal");
            int? color = w.Texture(BleedEdges(currentTexture), "basecolor"), emit = w.Texture(currentEmission == null ? null : new Bitmap(currentEmission), "emission");
            int? skin = null, eyes = null, mouth = null, hair = null, strand = null, glass = null, wings = null, glassColor = null, glassSpec = null;
            bool human = currentSpecies == Species.Human && currentOccult != SimOccult.Werewolf;
            for (int part = 0; part < CurrentModel.Length; part++)
            {
                int i = part;
                if (CurrentModel[i] != null)
                {
                    if ((BodyType)i == BodyType.Hair)
                    {
                        hair ??= w.Material("Sim_Hair", color, spec, bump, emit, false, "hair");
                        w.Mesh(partNames[i], CurrentModel[i], _ => hair.Value);
                    }
                    else w.Mesh(partNames[i], CurrentModel[i], uv =>
                    {
                        // Every human head keeps its eyeballs and its teeth in fixed corners of the texture.
                        if (human && uv != null && (BodyType)i <= BodyType.Face)
                        {
                            if (uv.All(t => t[0] < .115f && t[1] > .245f && t[1] < .31f)) return eyes ??= w.Material("Sim_Eyes", color, spec, null, emit, false, "eyes");
                            if (uv.All(t => t[0] > .925f && t[1] > .245f && t[1] < .34f)) return mouth ??= w.Material("Sim_Mouth", color, spec, null, emit, false, "mouth");
                        }
                        return skin ??= w.Material("Sim_Skin_Clothes", color, spec, bump, emit, false, human ? "skin" : "fur");
                    });
                }
                if (GlassModel[i] != null)
                {
                    // Much custom hair and 3D lashes use the game's glass shader. Blending thousands of overlapping strands
                    // sorts badly in EEVEE, so those are cut out instead; real glass and sheer fabric stay blended.
                    bool strands = (BodyType)i == BodyType.Hair || (BodyType)i == BodyType.FacialHair || (BodyType)i == BodyType.Mascara || (BodyType)i == BodyType.Eyebrows;
                    glassColor ??= currentGlassTexture != null ? w.Texture(BleedEdges(currentGlassTexture), "glass_basecolor") : color;
                    glassSpec ??= w.Texture(RoughnessFrom(currentGlassSpecular), "glass_roughness");
                    int m = strands
                        ? strand ??= w.Material("Sim_Hair_Strands", glassColor, glassSpec, bump, null, false, "hair")
                        : glass ??= w.Material("Sim_Glass", glassColor, glassSpec, null, null, true, "glass");
                    w.Mesh(partNames[i] + "_Glass", GlassModel[i], _ => m);
                }
                if (WingsModel[i] != null)
                {
                    wings ??= w.Material("Sim_Wings", currentWingsTexture != null ? w.Texture(BleedEdges(currentWingsTexture), "wings_basecolor") : color,
                        w.Texture(RoughnessFrom(currentWingsSpecular), "wings_roughness"), null, null, true, "glass");
                    w.Mesh(partNames[i] + "_Wings", WingsModel[i], _ => wings.Value);
                }
            }
            foreach (string s in w.Warnings) errorList += s + Environment.NewLine;
            w.Save(path, currentName);
            Console.WriteLine($"         {w.Triangles} triangles, {currentRig.NumberBones} bones");
        }

        /// <summary>The game stores shine strength in alpha; glTF wants roughness in green (metalness, in blue, stays 0).
        /// glTF ignores red here, so it carries a mask for Blender: white where bare skin shows, black where clothes cover it.</summary>
        static Bitmap RoughnessFrom(Image spec, Image clothes = null)
        {
            if (spec == null) return null;
            var b = new Bitmap(spec);
            byte[] cover = clothes == null ? null : new Bitmap(clothes, b.Size).Data;
            for (int o = 0; o < b.Data.Length; o += 4)
            {
                float shine = b.Data[o + 3] / 255f;
                b.Data[o] = 0; b.Data[o + 1] = (byte)(255 * (.75f - .5f * shine)); b.Data[o + 2] = cover == null ? (byte)255 : (byte)(255 - cover[o + 3]); b.Data[o + 3] = 255;
            }
            return b;
        }

        /// <summary>The game stores X in alpha and Y in green, already in glTF's direction; Z is rebuilt.</summary>
        static Bitmap NormalFrom(Image bump)
        {
            if (bump == null) return null;
            var b = new Bitmap(bump);
            for (int o = 0; o < b.Data.Length; o += 4)
            {
                float x = (b.Data[o + 3] - 128) / 127f, y = (b.Data[o + 1] - 128) / 127f;
                b.Data[o] = (byte)(127.5f + 127.5f * MathF.Sqrt(Math.Max(0, 1 - x * x - y * y)));
                b.Data[o + 2] = b.Data[o + 3]; b.Data[o + 3] = 255;
            }
            return b;
        }

        /// <summary>Spreads colour into fully transparent pixels, so texture filtering does not draw dark rims around hair.</summary>
        static Bitmap BleedEdges(Image img)
        {
            if (img == null) return null;
            var b = new Bitmap(img);
            int w = b.Width, h = b.Height;
            byte[] d = b.Data;
            var filled = new bool[w * h];
            for (int i = 0; i < filled.Length; i++) filled[i] = d[i * 4 + 3] > 0;
            for (int pass = 0; pass < 8; pass++)
            {
                var next = (bool[])filled.Clone();
                Parallel.For(0, h, y =>
                {
                    for (int x = 0; x < w; x++)
                    {
                        int i = y * w + x, n = 0, bl = 0, g = 0, r = 0;
                        if (filled[i]) continue;
                        void Take(int j) { if (!filled[j]) return; bl += d[j * 4]; g += d[j * 4 + 1]; r += d[j * 4 + 2]; n++; }
                        if (x > 0) Take(i - 1); if (x < w - 1) Take(i + 1); if (y > 0) Take(i - w); if (y < h - 1) Take(i + w);
                        if (n == 0) continue;
                        d[i * 4] = (byte)(bl / n); d[i * 4 + 1] = (byte)(g / n); d[i * 4 + 2] = (byte)(r / n);
                        next[i] = true;
                    }
                });
                filled = next;
            }
            return b;
        }
    }
}
