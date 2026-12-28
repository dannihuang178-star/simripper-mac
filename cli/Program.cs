using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using ProtoBuf;
using s4pi.Package;
using EA.Sims4.Persistence;

namespace TS4SimRipper
{
    static class Program
    {
        const string Usage = @"SimRipper for macOS (prototype, based on TS4 SimRipper by CmarNYC)

  simripper saves  [--json]
  simripper list   [--all] [--json] [--save FILE]
  simripper export NAME_OR_ID [--format glb|dae|both] [--out DIR] [--outfit N] [--hq] [--no-mods] [--save FILE]

  --json       machine readable output, used by the Blender add-on
  --all        list every sim in the save, not only played households
  --save FILE  save file to read (default: the most recently written Slot_*.save)
  --out DIR    where to put the result (default: ./export)
  --outfit N   outfit number as printed by export (default: what the sim is wearing)
  --format F   glb (default): one file with skeleton, materials and textures, for current Blender
               dae: Collada plus PNG files, for Blender 4.5 and older; both: write both
  --separate   dae only: one mesh per body part instead of a single mesh
  --hq         2048x4096 textures instead of 1024x2048
  --no-mods    ignore the Mods folder
  --game PATH  path of 'The Sims 4.app'
  --user PATH  path of the 'The Sims 4' folder in Documents

Game files, saves and mods are only read, never changed.";

        static int Main(string[] argv)
        {
            try { return Run(argv); }
            catch (UsageException e) { Console.Error.WriteLine("Error: " + e.Message); return 2; }
            catch (Exception e) { Console.Error.WriteLine($"Error: {e.Message}\n{e}"); return 1; }
        }

        internal sealed class UsageException : Exception { public UsageException(string m) : base(m) { } }

        static int Run(string[] argv)
        {
            string docs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Documents/Electronic Arts/The Sims 4");
            string game = "/Applications/EA Games/The Sims 4.app", save = null, output = "export", format = "glb";
            bool all = false, json = false, hq = false, separate = false, mods = true;
            int? outfit = null;
            var rest = new List<string>();
            for (int i = 0; i < argv.Length; i++)
            {
                string Value() => ++i < argv.Length ? argv[i] : throw new UsageException(argv[i - 1] + " needs a value");
                switch (argv[i])
                {
                    case "--all": all = true; break;
                    case "--json": json = true; break;
                    case "--hq": hq = true; break;
                    case "--separate": separate = true; break;
                    case "--no-mods": mods = false; break;
                    case "--format": format = Value(); if (format != "glb" && format != "dae" && format != "both") throw new UsageException("--format must be glb, dae or both"); break;
                    case "--save": save = Value(); break;
                    case "--out": output = Value(); break;
                    case "--game": game = Value(); break;
                    case "--user": docs = Value(); break;
                    case "--outfit": outfit = int.TryParse(Value(), out int n) ? n : throw new UsageException("--outfit needs a number"); break;
                    case "-h": case "--help": Console.WriteLine(Usage); return 0;
                    default:
                        if (argv[i].StartsWith("--")) throw new UsageException("unknown option " + argv[i]);
                        rest.Add(argv[i]); break;
                }
            }
            string command = rest.FirstOrDefault();
            if (command != "saves" && command != "list" && command != "export") { Console.WriteLine(Usage); return 2; }
            if (command == "saves") { Saves(Path.Combine(docs, "saves"), json); return 0; }

            save ??= NewestSave(Path.Combine(docs, "saves"));
            if (!File.Exists(save)) throw new UsageException("save file not found: " + save);
            SaveGameData data = ReadSave(save);
            if (command == "list" && json) { ListJson(data); return 0; }
            Console.WriteLine($"Save: {Path.GetFileName(save)}  \"{data.save_slot?.slot_name}\"  ({data.sims.Count} sims)");

            if (command == "list") { List(data, all); return 0; }
            if (rest.Count != 2) throw new UsageException("export needs one sim name or ID (put names with spaces in quotes)");
            SimData sim = Pick(data, rest[1]);
            if (!Directory.Exists(game)) throw new UsageException("game not found: " + game);

            var s = Properties.Settings.Default;
            s.TS4Path = Path.GetFullPath(game).TrimEnd('/');
            s.TS4SavesPath = Path.GetDirectoryName(Path.GetFullPath(save));
            string empty = null;
            if (!mods) { empty = Directory.CreateTempSubdirectory("simripper").FullName; s.TS4ModsPath = empty; }
            else s.TS4ModsPath = Path.Combine(docs, "Mods");
            s.TS4ContentPath = Path.Combine(docs, "content");
            s.HQTextures = hq;
            s.SeparateMeshesIndex = separate ? 1 : 0;
            Console.WriteLine($"Exporting {Name(sim)} ...");
            var clock = Stopwatch.StartNew();
            try { new Form1().Export(save, sim.sim_id, Path.GetFullPath(output), outfit, format, clock); }
            finally { if (empty != null) Directory.Delete(empty); }
            return 0;
        }

        static string NewestSave(string dir)
        {
            if (!Directory.Exists(dir)) throw new UsageException("saves folder not found: " + dir);
            return new DirectoryInfo(dir).GetFiles("Slot_*.save").OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault()?.FullName
                ?? throw new UsageException("no save files in " + dir);
        }

        static void Saves(string dir, bool json)
        {
            if (!Directory.Exists(dir)) throw new UsageException("saves folder not found: " + dir);
            var found = new List<object>();
            foreach (var f in new DirectoryInfo(dir).GetFiles("Slot_*.save").OrderByDescending(f => f.LastWriteTimeUtc))
            {
                string name;
                try { name = ReadSave(f.FullName).save_slot?.slot_name ?? ""; }
                catch (Exception e) { Console.Error.WriteLine($"[!] {f.Name}: {e.Message}"); continue; }
                found.Add(new { file = f.FullName, name, modified = f.LastWriteTime.ToString("yyyy-MM-dd HH:mm") });
                if (!json) Console.WriteLine($"  {f.LastWriteTime:yyyy-MM-dd HH:mm}  {f.Name}  \"{name}\"");
            }
            if (json) Console.WriteLine(JsonSerializer.Serialize(found));
        }

        static void ListJson(SaveGameData data)
        {
            var played = data.households.Where(h => h.is_player).Select(h => h.household_id).ToHashSet();
            Console.WriteLine(JsonSerializer.Serialize(data.sims.Select(s =>
            {
                var (outfits, current) = Outfits(s);
                return new
                {
                    id = s.sim_id.ToString(), name = Name(s), household = s.household_name ?? "", played = played.Contains(s.household_id),
                    age = ((AgeGender)s.age).ToString(), gender = ((AgeGender)s.gender).ToString(),
                    species = s.extended_species > 1 ? ((Species)s.extended_species).ToString() : "Human", outfits, current
                };
            })));
        }

        /// <summary>Outfit names in the order that export numbers them; follows Form1.DisplaySim.</summary>
        static (List<string> names, int current) Outfits(SimData s)
        {
            var list = s.outfits?.outfits;
            var tracker = s.attributes?.occult_tracker;
            var form = tracker?.occult_sim_infos?.LastOrDefault(o => o.occult_type == tracker.current_occult_types);
            if (form != null && (SimOccult)form.occult_type != SimOccult.Human && (SimOccult)form.occult_type != SimOccult.Spellcaster) list = form.outfits?.outfits;
            var names = new List<string>();
            int start = 0, count = 1;
            uint? last = null;
            for (int o = 0; list != null && o < list.Count; o++)
            {
                if (list[o].parts?.ids == null) continue;
                uint category = (uint)list[o].category;
                if (category == last) count++;
                else
                {
                    count = 1; last = category;
                    if (category == (uint)s.current_outfit_type) start = o;
                }
                names.Add(((OutfitCategory)category).ToString() + (count > 1 ? count.ToString() : ""));
            }
            int current = start + (int)s.current_outfit_index;
            return (names, current < names.Count ? current : 0);
        }

        static SaveGameData ReadSave(string path)
        {
            Package p = Package.OpenPackage(0, path, false);
            var entry = p.Find(r => r.ResourceType == 0x0000000D) ?? throw new UsageException("not a Sims 4 save file: " + path);
            return Serializer.Deserialize<SaveGameData>(p.GetResource(entry));
        }

        static string Name(SimData s) => (s.first_name + " " + s.last_name).Trim();

        static void List(SaveGameData data, bool all)
        {
            var played = data.households.Where(h => h.is_player).Select(h => h.household_id).ToHashSet();
            var groups = data.sims.Where(s => all || played.Contains(s.household_id)).GroupBy(s => s.household_id)
                .OrderByDescending(g => played.Contains(g.Key)).ThenBy(g => g.First().household_name).ToList();
            foreach (var g in groups)
            {
                Console.WriteLine($"\n{(string.IsNullOrEmpty(g.First().household_name) ? "(no household)" : g.First().household_name)}{(played.Contains(g.Key) ? "" : "  [not played]")}");
                foreach (var s in g)
                {
                    string species = s.extended_species > 1 ? ", " + (Species)s.extended_species : "";
                    Console.WriteLine($"  {s.sim_id}  {Name(s)}  ({(AgeGender)s.age}, {(AgeGender)s.gender}{species})");
                }
            }
            if (!all) Console.WriteLine($"\n{groups.Sum(g => g.Count())} sims in played households. Use --all for everyone.");
        }

        static SimData Pick(SaveGameData data, string key)
        {
            var found = data.sims.Where(s => s.sim_id.ToString() == key).ToList();
            if (found.Count == 0) found = data.sims.Where(s => string.Equals(Name(s), key, StringComparison.OrdinalIgnoreCase)).ToList();
            if (found.Count == 0) found = data.sims.Where(s => Name(s).Contains(key, StringComparison.OrdinalIgnoreCase)).ToList();
            if (found.Count == 0) throw new UsageException($"no sim matches \"{key}\"");
            if (found.Count > 1) throw new UsageException($"\"{key}\" matches several sims, use an ID:\n" + string.Join("\n", found.Take(20).Select(s => $"  {s.sim_id}  {Name(s)} ({s.household_name})")));
            return found[0];
        }
    }

    public partial class Form1
    {
        int requestedOutfit = -1;

        internal void Export(string save, ulong simId, string dir, int? outfit, string format, Stopwatch clock)
        {
            void Note(string t) => Console.WriteLine($"[{clock.Elapsed.TotalSeconds,5:0.0}s] {t}");
            if (gamePackages.Length == 0) throw new InvalidOperationException("No game packages could be read.");
            Note($"{gamePackages.Length} packages, {GameTGIs.Count} resources indexed");
            System.Windows.Forms.FileDialog.Answer = save;
            SaveGameFile_button_Click(this, EventArgs.Empty);
            sims_listBox.SelectedIndex = sims_listBox.Items.FindIndex(x => ((SimListing)x).sim.sim_id == simId);
            requestedOutfit = outfit ?? -1;
            sims_listBox_SelectedIndexChanged(this, EventArgs.Empty);
            if (outfit.HasValue && outfit != outfitIndex) throw new Program.UsageException($"--outfit must be between 0 and {Outfits_comboBox.Items.Count - 1}");
            Note("Sim assembled");
            for (int i = 0; i < Outfits_comboBox.Items.Count; i++) Console.WriteLine($"         {(i == outfitIndex ? "*" : " ")} outfit {i}: {Outfits_comboBox.Items[i]}");

            string safe = string.Concat(currentName.Select(c => c == '/' || c == ':' || char.IsControl(c) || c == ' ' ? '_' : c)).Trim('_', '.');
            if (safe.Length == 0) safe = "sim_" + simId;
            Directory.CreateDirectory(dir);
            if (format != "dae")
            {
                string glb = Path.Combine(dir, safe + ".glb");
                WriteGlb(glb);
                Note("Saved " + glb);
            }
            if (format != "glb")
            {
                string file = Path.Combine(dir, safe + ".dae");
                System.Windows.Forms.FileDialog.Answer = file;
                SaveModelMorph(MeshFormat.DAE);
                Note("Saved " + file);
            }
            string report = Path.Combine(dir, safe + "_report.txt");
            File.WriteAllText(report, (string)SimInfo_button.Tag + "\n--- Problems ---\n" + (startupErrors + errorList).Trim() + "\n");
            int problems = (startupErrors + errorList).Split('\n', StringSplitOptions.RemoveEmptyEntries).Length;
            if (problems > 0) Console.WriteLine($"         {problems} problem lines, see {report}");
        }
    }
}
