// The parts of Form1 that the Windows designer, settings and resource files provide upstream.
using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace TS4SimRipper
{
    public partial class Form1
    {
        readonly TextBox SaveGameFile = new TextBox(), GameName = new TextBox();
        readonly ListBox sims_listBox = new ListBox();
        readonly Label Working_label = new Label();
        readonly ComboBox Outfits_comboBox = new ComboBox(), Occults_comboBox = new ComboBox(), SkinState_comboBox = new ComboBox(),
            SeparateMeshes_comboBox = new ComboBox(), OverlaySort_comboBox = new ComboBox(), SortBy_comboBox = new ComboBox();
        readonly TrackBar Pregnancy_trackBar = new TrackBar();
        readonly CheckBox CleanDAE_checkBox = new CheckBox(), NormalConvert_checkBox = new CheckBox(), LinkTexture_checkBox = new CheckBox(),
            TanLines_checkBox = new CheckBox { Checked = true }, SkinOverlay_checkBox = new CheckBox { Checked = true };
        readonly RadioButton HQSize_radioButton = new RadioButton(), SkinBlend1_radioButton = new RadioButton(), SkinBlend2_radioButton = new RadioButton(),
            SkinBlend3_radioButton = new RadioButton(), Skinblend37_radioButton = new RadioButton();
        readonly Button SimInfo_button = new Button(), SimError_button = new Button();
        readonly CheckedListBox SimFilter_checkedListBox = new CheckedListBox();
        readonly MenuStrip menuStrip1 = new MenuStrip();
        readonly NumericUpDown BoneSize_numericUpDown = new NumericUpDown();
        readonly MorphPreview morphPreview1 = new MorphPreview();
        void InitializeComponent() { SkinState_comboBox.Items.AddRange(new object[] { "Normal", "Tanned", "Burned" }); }
    }

    class StartMessage : Form { }
    class PathsPrompt : Form { public PathsPrompt(params string[] ignored) { } }
    class ListingForm : Form { public ListingForm(string text, string title) { } }
    class MorphPreview { public void Stop_Mesh() { } public void Start_Mesh(params object[] ignored) { } }
}

namespace TS4SimRipper.Properties
{
    /// <summary>Same defaults as upstream's app.config, but never written to disk.</summary>
    class Settings
    {
        public static readonly Settings Default = new Settings();
        public string TS4Path = "", TS4ModsPath = "", TS4SavesPath = "", TS4ContentPath = "", LastSavePath = "";
        public decimal BlenderBoneLength = 2;
        public bool BlenderClean, HQTextures, LinkTextures = true, ConvertBump = true;
        public int SeparateMeshesIndex, OverlaySortOrder = 2, SkinBlendIndex;
        public void Save() { }
    }

    static class Resources
    {
        public static readonly System.Resources.ResourceManager ResourceManager = null;   // upstream keeps an unused reference
        static Stream Open(string n) => typeof(Resources).Assembly.GetManifestResourceStream(n) ?? throw new FileNotFoundException("Embedded resource " + n);
        static Bitmap Img(string n) { using var s = Open(n); return new Bitmap(s); }
        static byte[] Bin(string n) { using var s = Open(n); var b = new byte[s.Length]; s.ReadExactly(b); return b; }
        public static Bitmap CatSkin => Img("CatSkin");
        public static Bitmap DogSkin => Img("DogSkin");
        public static Bitmap HorseSkin => Img("HorseSkin");
        public static Bitmap FairySkin => Img("FairySkin");
        public static Bitmap WerewolfSkin => Img("WerewolfSkin");
        public static Bitmap HeadMouthColor => Img("HeadMouthColor");
        public static byte[] WaistFiller => Bin("WaistFiller");
        public static byte[] ymBody_Female_Shape => Bin("ymBody_Female_Shape");
        public static byte[] ymBody_Female_Normals => Bin("ymBody_Female_Normals");
        public static byte[] yfBody_Male_Shape => Bin("yfBody_Male_Shape");
        public static byte[] yfBody_Male_Normals => Bin("yfBody_Male_Normals");
    }
}
