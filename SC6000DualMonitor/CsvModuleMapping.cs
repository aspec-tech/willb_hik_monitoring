using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using System.Drawing;

namespace SC6000DualMonitor
{
    internal sealed class CsvModuleMapping
    {
        public readonly string[] ModuleNames;
        public CsvModuleMapping(IEnumerable<string> names)
        {
            ModuleNames = (names ?? Enumerable.Empty<string>()).ToArray();
            if (ModuleNames.Length != 4 || ModuleNames.Any(string.IsNullOrWhiteSpace) ||
                ModuleNames.Distinct(StringComparer.Ordinal).Count() != 4)
                throw new InvalidOperationException("저장된 CSV 연결 정보에 서로 다른 Format 모듈 4개가 필요합니다.");
        }
        public void Validate(IEnumerable<string> available)
        {
            var set = new HashSet<string>(available, StringComparer.Ordinal);
            var missing = ModuleNames.Where(n => !set.Contains(n)).ToArray();
            if (missing.Length > 0)
                throw new InvalidOperationException("현재 레시피에서 CSV 모듈을 찾을 수 없습니다: " + string.Join(", ", missing) +
                    ". CSV 항목 확인에서 현재 레시피의 모듈 이름을 확인하세요.");
        }
    }

    internal sealed class CsvMappingStore
    {
        private readonly string _folder;
        public CsvMappingStore(string ip)
        {
            string safeIp = new string((ip ?? "camera").Select(c => char.IsLetterOrDigit(c) || c == '.' ? c : '_').ToArray());
            _folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "WILLB", "SC6000Monitor", "CsvHistory", safeIp, "Mappings");
        }
        private string FileFor(string procedure, string recipe)
        {
            if (string.IsNullOrWhiteSpace(recipe)) throw new InvalidOperationException("현재 카메라 레시피 경로가 확인된 후 CSV 항목을 설정하세요.");
            using (var hash = System.Security.Cryptography.SHA256.Create())
                return Path.Combine(_folder, BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(procedure + "\n" + recipe))).Replace("-", "") + ".txt");
        }
        // The four slots and recording preference survive recipe switches independently.
        private string FixedFile(string procedure)
        {
            if (string.IsNullOrWhiteSpace(procedure)) throw new InvalidOperationException("CSV 검사 흐름을 확인할 수 없습니다.");
            return Path.Combine(_folder, "fixed-" + Path.GetFileName(FileFor(procedure, "shared")));
        }
        private string RecordingMarker { get { return Path.Combine(_folder, "recording.enabled"); } }
        public bool RecordingRequested { get { return File.Exists(RecordingMarker); } }
        public void SaveRecordingPreference(bool enabled)
        {
            if (enabled)
            {
                Directory.CreateDirectory(_folder);
                using (File.Open(RecordingMarker, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read)) { }
            }
            else if (Directory.Exists(_folder)) File.Delete(RecordingMarker);
        }
        public CsvModuleMapping Read(string procedure, string recipe)
        {
            string file = FixedFile(procedure);
            if (!File.Exists(file))
            {
                if (string.IsNullOrWhiteSpace(recipe)) return null;
                file = FileFor(procedure, recipe);
                if (!File.Exists(file)) return null;
            }
            return new CsvModuleMapping(File.ReadAllLines(file, Encoding.UTF8));
        }
        public CsvModuleMapping Current(string procedure, string recipe)
        {
            return Read(procedure, recipe) ?? new CsvModuleMapping(new[] { "CB", "WIRE", "INS", "Circle_Format" });
        }
        public CsvModuleMapping Resolve(string procedure, string recipe, IEnumerable<string> available)
        {
            var mapping = Current(procedure, recipe);
            mapping.Validate(available);
            // Persist only names verified in the active recipe. Opening the read-only view never writes.
            if (!File.Exists(FixedFile(procedure))) Write(procedure, recipe, mapping);
            return mapping;
        }
        public void Write(string procedure, string recipe, CsvModuleMapping mapping)
        {
            string file = FixedFile(procedure);
            Directory.CreateDirectory(_folder);
            string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllLines(temp, mapping.ModuleNames, new UTF8Encoding(false));
                if (File.Exists(file)) File.Replace(temp, file, null); else File.Move(temp, file);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }

    internal sealed class CsvMappingForm : Form
    {
        public CsvMappingForm(IEnumerable<string> modules, CsvModuleMapping mapping)
        {
            Text = "CSV 측정 항목 확인";
            Font = new Font("Segoe UI", 10);
            ClientSize = new Size(520, 258);
            MinimumSize = Size;
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            var names = new HashSet<string>(modules, StringComparer.Ordinal);
            var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 6, Padding = new Padding(12) };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 116));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 92));
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            for (int i = 0; i < 4; i++) table.RowStyles.Add(new RowStyle(SizeType.Percent, 25));
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            table.Controls.Add(Cell("측정 항목"), 0, 0);
            table.Controls.Add(Cell("Format 모듈 (읽기 전용)"), 1, 0);
            table.Controls.Add(Cell("현재 레시피"), 2, 0);
            string[] labels = { "CB (Top)", "WIRE (Middle)", "INS (Bottom)", "C (Circle)" };
            for (int i = 0; i < labels.Length; i++)
            {
                string name = mapping.ModuleNames[i];
                bool found = names.Contains(name);
                var value = Cell(name);
                value.BackColor = SystemColors.Window;
                value.Padding = new Padding(8, 0, 0, 0);
                value.Margin = new Padding(3);
                var status = Cell(found ? "있음" : "없음");
                status.ForeColor = found ? Color.DarkGreen : Color.Firebrick;
                table.Controls.Add(Cell(labels[i]), 0, i + 1);
                table.Controls.Add(value, 1, i + 1);
                table.Controls.Add(status, 2, i + 1);
            }
            var close = new Button { Text = "닫기", Dock = DockStyle.Fill, DialogResult = DialogResult.Cancel };
            table.Controls.Add(close, 2, 5);
            Controls.Add(table);
            AcceptButton = close; CancelButton = close;
        }

        private static Label Cell(string text)
        {
            return new Label { Text = text, UseMnemonic = false, Dock = DockStyle.Fill,
                AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
        }
    }
}
