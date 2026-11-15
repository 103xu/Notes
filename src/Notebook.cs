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
        public List<Entry> Entries { get; private set; }
        private string snapshot;
        private readonly string recovery = "未保存的编辑-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".md";
        private const string Format = "yyyy-MM-dd";
        public Notebook(string folder) { Folder = folder; Directory.CreateDirectory(folder); }
        internal static string DateLabel(DateTime day) { return day.ToString(Format, CultureInfo.InvariantCulture); }
        private string PathFor(DateTime day) { return Path.Combine(Folder, DateLabel(day) + ".md"); }
        private static readonly Regex Item = new Regex(@"^- \[([ xX])\] (.*)$");
        private static readonly Regex Origin = new Regex(@" <!-- created:(\d{4}-\d{2}-\d{2}) -->$");
        private static List<Entry> Read(string content, DateTime day)
        {
            var entries = new List<Entry>();
            foreach (string line in content.Replace("\r\n", "\n").Split('\n'))
            {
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
                    entries.Add(new Entry { Text = title, Done = match.Groups[1].Value != " ", Created = created });
                }
                else if (line.StartsWith("  ") && entries.Count > 0)
                    entries[entries.Count - 1].Text += "\n" + line.Substring(2);
                else if (!String.IsNullOrWhiteSpace(line))
                    throw new InvalidDataException(DateLabel(day) + ".md 含有无法识别的行，请保留原文件并检查待办格式。");
            }
            return entries;
        }

        private static string Render(IEnumerable<Entry> entries)
        {
            var output = new StringBuilder();
            foreach (var entry in entries.Where(e => !String.IsNullOrWhiteSpace(e.Text)))
            {
                string[] lines = entry.Text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
                output.AppendLine((entry.Done ? "- [x] " : "- [ ] ") + lines[0] + " <!-- created:" + DateLabel(entry.Created) + " -->");
                foreach (string line in lines.Skip(1)) output.AppendLine("  " + line);
            }
            return output.ToString();
        }

        public void Open(DateTime date)
        {
            date = date.Date;
            string path = PathFor(date);
            string content;
            List<Entry> entries;
            if (File.Exists(path))
            {
                content = File.ReadAllText(path);
                entries = Read(content, date);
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
                entries = previous == DateTime.MinValue ? new List<Entry>() :
                    Read(File.ReadAllText(PathFor(previous)), previous).Where(e => !e.Done).ToList();
                content = Render(entries);
                Files.Write(path, content);
            }
            Day = date;
            Entries = entries;
            snapshot = content;
        }

        public void Save()
        {
            string content = Render(Entries);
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

    public sealed class Preferences
    {
        public int X { get; set; }
        public int Y { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public int Alpha { get; set; }
        public int FontSize { get; set; }
        public bool Locked { get; set; }
        public bool Cool { get; set; }
        public Preferences() { X = Int32.MinValue; Alpha = 225; FontSize = 16; }
        public static Preferences Load(string path)
        {
            return File.Exists(path) ? new JavaScriptSerializer().Deserialize<Preferences>(File.ReadAllText(path)) ?? new Preferences() : new Preferences();
        }
        public void Save(string path) { Files.Write(path, new JavaScriptSerializer().Serialize(this)); }
    }
}
