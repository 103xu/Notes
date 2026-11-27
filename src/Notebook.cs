using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace DesktopNotes
{
    internal sealed class Entry
    {
        public string Text = "";
        public bool Done;
        public DateTime Created;
    }

    internal sealed class Note
    {
        public const string MainName = "主便笺";
        public const string NewName = "新便笺";
        public readonly int Id;
        public readonly List<Entry> Entries = new List<Entry>();
        public string Name;

        public Note(int id, string name) { Id = id; Name = name; }
    }

    internal static class Files
    {
        public static void Write(string path, string content)
        {
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, content, new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
    }

    internal sealed class Notebook
    {
        public readonly string Folder;
        public DateTime Day { get; private set; }
        public List<Note> Notes { get; private set; }
        private string snapshot;
        private readonly string recovery = "未保存的编辑-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".md";
        private const string Format = "yyyy-MM-dd";
        public Notebook(string folder) { Folder = folder; Directory.CreateDirectory(folder); }
        internal static string DateLabel(DateTime day) { return day.ToString(Format, CultureInfo.InvariantCulture); }
        private string PathFor(DateTime day) { return Path.Combine(Folder, DateLabel(day) + ".md"); }
        private static readonly Regex Item = new Regex(@"^- \[([ xX])\] (.*)$");
        private static readonly Regex Origin = new Regex(@" <!-- created:(\d{4}-\d{2}-\d{2}) -->$");
        private static readonly Regex Heading = new Regex(@"^## (.+) <!-- note:([1-9][0-9]*) -->$");
        private const string HeadingPunctuation = @"[\\`*_{}\[\]()<>#+\-.!|~&]";
        private static readonly Regex EscapeHeading = new Regex(HeadingPunctuation);
        private static readonly Regex UnescapeHeading = new Regex(@"\\(" + HeadingPunctuation + ")");

        private static List<Note> Read(string content, DateTime day)
        {
            var main = new Note(1, Note.MainName);
            var notes = new List<Note> { main };
            var current = main;
            var headings = new HashSet<int>();
            foreach (string line in content.Replace("\r\n", "\n").Split('\n'))
            {
                Match heading = Heading.Match(line);
                if (heading.Success)
                {
                    int id;
                    string name = UnescapeHeading.Replace(heading.Groups[1].Value, "$1");
                    if (!Int32.TryParse(heading.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out id) ||
                        !headings.Add(id) || String.IsNullOrWhiteSpace(name) || (id == main.Id && main.Entries.Count != 0))
                        throw new InvalidDataException(DateLabel(day) + ".md 含有无效或重复的便笺标题。");
                    if (id == main.Id) { main.Name = name; current = main; }
                    else { current = new Note(id, name); notes.Add(current); }
                    continue;
                }
                Match match = Item.Match(line);
                if (match.Success)
                {
                    string title = match.Groups[2].Value;
                    DateTime created = day;
                    Match origin = Origin.Match(title);
                    if (origin.Success)
                    {
                        created = DateTime.ParseExact(origin.Groups[1].Value, Format, CultureInfo.InvariantCulture);
                        title = title.Substring(0, origin.Index);
                    }
                    current.Entries.Add(new Entry { Text = title, Done = match.Groups[1].Value != " ", Created = created });
                }
                else if (line.StartsWith("  ", StringComparison.Ordinal) && current.Entries.Count > 0)
                    current.Entries[current.Entries.Count - 1].Text += "\n" + line.Substring(2);
                else if (!String.IsNullOrWhiteSpace(line))
                    throw new InvalidDataException(DateLabel(day) + ".md 含有无法识别的行，请保留原文件并检查待办格式。");
            }
            return notes;
        }

        private static string Render(List<Note> notes)
        {
            var output = new StringBuilder();
            bool includeHeadings = notes.Count > 1 || notes[0].Name != Note.MainName;
            foreach (var note in notes)
            {
                if (includeHeadings)
                {
                    if (output.Length != 0) output.AppendLine();
                    output.AppendLine("## " + EscapeHeading.Replace(note.Name, m => "\\" + m.Value) +
                        " <!-- note:" + note.Id.ToString(CultureInfo.InvariantCulture) + " -->");
                }
                foreach (var entry in note.Entries.Where(e => !String.IsNullOrWhiteSpace(e.Text)))
                {
                    string[] lines = entry.Text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
                    output.AppendLine((entry.Done ? "- [x] " : "- [ ] ") + lines[0] + " <!-- created:" + DateLabel(entry.Created) + " -->");
                    foreach (string line in lines.Skip(1)) output.AppendLine("  " + line);
                }
            }
            return output.ToString();
        }

        public void Open(DateTime date)
        {
            date = date.Date;
            string path = PathFor(date);
            string content;
            List<Note> notes;
            if (File.Exists(path))
            {
                content = File.ReadAllText(path);
                notes = Read(content, date);
            }
            else
            {
                // The newest earlier page already contains everything carried from older pages.
                DateTime previous = DateTime.MinValue;
                foreach (string file in Directory.EnumerateFiles(Folder, "*.md"))
                {
                    DateTime found;
                    if (DateTime.TryParseExact(Path.GetFileNameWithoutExtension(file), Format, CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out found) && found < date && found > previous) previous = found;
                }
                notes = previous == DateTime.MinValue ? new List<Note> { new Note(1, Note.MainName) } :
                    Read(File.ReadAllText(PathFor(previous)), previous);
                foreach (var note in notes) note.Entries.RemoveAll(entry => entry.Done);
                content = Render(notes);
                Files.Write(path, content);
            }
            Day = date;
            Notes = notes;
            snapshot = content;
        }

        public void Save()
        {
            string content = Render(Notes);
            if (content == snapshot) return;
            string path = PathFor(Day);
            if (!File.Exists(path) || File.ReadAllText(path) != snapshot)
            {
                Files.Write(Path.Combine(Folder, recovery), content);
                throw new IOException("日期文件已在外部更改。窗口中的编辑已另存为 " + recovery + "。请退出并重新打开程序。");
            }
            Files.Write(path, content);
            snapshot = content;
        }
    }

    public class Preferences
    {
        public int X { get; set; }
        public int Y { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public int Alpha { get; set; }
        public int FontSize { get; set; }
        public bool Locked { get; set; }
        public bool Cool { get; set; }
        public bool Hidden { get; set; }
        public Preferences() { X = Int32.MinValue; Alpha = 225; FontSize = 16; }
    }

    public sealed class WindowSettings : Preferences
    {
        public Dictionary<string, Preferences> AdditionalNotes { get; set; }

        public WindowSettings() { AdditionalNotes = new Dictionary<string, Preferences>(); }

        public static WindowSettings Load(string path)
        {
            var settings = File.Exists(path) ? new JavaScriptSerializer().Deserialize<WindowSettings>(File.ReadAllText(path)) : null;
            settings = settings ?? new WindowSettings();
            if (settings.AdditionalNotes == null) settings.AdditionalNotes = new Dictionary<string, Preferences>();
            return settings;
        }
        public void Save(string path) { Files.Write(path, new JavaScriptSerializer().Serialize(this)); }
    }
}
