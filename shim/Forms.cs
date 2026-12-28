// Headless stand-ins for the Windows Forms controls that upstream uses as plain state holders.
using System.Collections.Generic;
using System.Linq;

namespace System.Windows.Forms
{
    public class Control
    {
        public string Text { get; set; } = "";
        public object Tag { get; set; }
        public bool Enabled { get; set; } = true;
        public bool Visible { get; set; }
        public void Refresh() { }
        public void ResetText() => Text = "";
        public void Close() { }
        public void Show() { }
    }
    public class Form : Control { public DialogResult ShowDialog() => DialogResult.Cancel; }
    public class MenuStrip : Control { public System.Drawing.Font Font; }
    public class Label : Control { }
    public class TextBox : Control { }
    public class Button : Control { }
    public class CheckBox : Control { public bool Checked { get; set; } }
    public class RadioButton : Control { public bool Checked { get; set; } }
    public class NumericUpDown : Control { public decimal Value { get; set; } }
    public class TrackBar : Control { public int Value { get; set; } public event EventHandler Scroll { add { } remove { } } }

    public class ListBox : Control
    {
        int selected = -1;
        public List<object> Items { get; } = new List<object>();
        public event EventHandler SelectedIndexChanged;
        public int SelectedIndex { get => selected; set { if (value == selected) return; selected = value; SelectedIndexChanged?.Invoke(this, EventArgs.Empty); } }
        public object SelectedItem { get => selected >= 0 && selected < Items.Count ? Items[selected] : null; set => SelectedIndex = Items.IndexOf(value); }
    }
    public class ComboBox : ListBox { }
    public class ItemCheckEventArgs : EventArgs { public int Index; }
    public delegate void ItemCheckEventHandler(object sender, ItemCheckEventArgs e);
    public class CheckedListBox : ListBox
    {
        public event ItemCheckEventHandler ItemCheck { add { } remove { } }
        public void SetItemChecked(int i, bool v) { }
        public bool GetItemChecked(int i) => true;
    }
    public class FormClosingEventArgs : EventArgs { }

    public enum DialogResult { None, OK, Cancel, Retry }
    public enum MessageBoxButtons { OK, OKCancel, RetryCancel }
    public static class MessageBox
    {
        public static DialogResult Show(string text, string caption = null, MessageBoxButtons b = MessageBoxButtons.OK)
        {
            Console.Error.WriteLine("[!] " + text.TrimEnd());
            return DialogResult.Cancel;
        }
    }
    /// <summary>File dialogs answer with <see cref="Answer"/>, which the CLI sets beforehand.</summary>
    public abstract class FileDialog
    {
        public static string Answer;
        public string Filter, Title, DefaultExt, FileName, InitialDirectory;
        public int FilterIndex;
        public bool AddExtension, CheckPathExists, CheckFileExists, OverwritePrompt;
        public System.IO.Stream OpenFile() => System.IO.File.Create(FileName);
        public DialogResult ShowDialog() { if (Answer == null) return DialogResult.Cancel; FileName = Answer; return DialogResult.OK; }
    }
    public sealed class SaveFileDialog : FileDialog { }
    public sealed class OpenFileDialog : FileDialog { }
    public static class Application { public static string StartupPath => AppContext.BaseDirectory.TrimEnd('/'); public static void Exit() { } }
}
