using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace SC6000DualMonitor
{
    internal sealed class CalibrationMapping
    {
        public string Camera { get; set; }
        public string Procedure { get; set; }
        public string Recipe { get; set; }
        public uint GlobalModuleId { get; set; }
        public string GlobalModuleName { get; set; }
        public CalibrationMappingRow[] Rows { get; set; }
        public decimal[] ActualMm { get; set; }
        public string SuggestedFrom { get; set; }
        public bool HasSizes
        {
            get { return ActualMm != null && ActualMm.Length == 4 && ActualMm.All(v => v > 0 && v <= 1000000); }
        }
        public void Validate()
        {
            if (string.IsNullOrWhiteSpace(Camera) || string.IsNullOrWhiteSpace(Procedure) || string.IsNullOrWhiteSpace(Recipe) ||
                string.IsNullOrWhiteSpace(GlobalModuleName) || Rows == null || Rows.Length != 4 || Rows.Any(r => r == null ||
                    string.IsNullOrWhiteSpace(r.Label) || string.IsNullOrWhiteSpace(r.Variable) || string.IsNullOrWhiteSpace(r.SourceName) ||
                    (r.Field != "L2LAbsDist" && r.Field != "CircleRadius")) || Rows.Select(r => r.Variable).Distinct(StringComparer.Ordinal).Count() != 4 ||
                Rows.Select(r => r.SourceId + ":" + r.Field).Distinct().Count() != 4)
                throw new InvalidOperationException("서로 다른 전역 변수와 측정 모듈 4개를 연결하고 표시 이름을 입력하세요.");
        }
        public bool Matches(string camera, string procedure, string recipe)
        { return Camera == camera && Procedure == procedure && Recipe == recipe; }
        public void RestoreSizes(CalibrationMapping previous)
        {
            if (previous == null || !previous.HasSizes || previous.GlobalModuleName != GlobalModuleName ||
                !previous.Matches(Camera, Procedure, Recipe) || previous.Rows == null || previous.Rows.Length != Rows.Length) return;
            var sizes = new decimal[Rows.Length];
            for (int i = 0; i < Rows.Length; i++)
            {
                var row = Rows[i];
                int index = Array.FindIndex(previous.Rows, r => r.Variable == row.Variable &&
                    r.SourceName == row.SourceName && r.Field == row.Field);
                if (index < 0) return;
                sizes[i] = previous.ActualMm[index];
            }
            ActualMm = sizes;
            SuggestedFrom = previous.SuggestedFrom;
        }
    }
    internal sealed class CalibrationMappingRow
    {
        public string Label { get; set; }
        public string Variable { get; set; }
        public uint SourceId { get; set; }
        public string SourceName { get; set; }
        public string Field { get; set; }
    }
    // Wiring and operator inputs are local. Coefficients belong to the camera recipe.
    internal static class CalibrationMappingStore
    {
        internal static string Key(string camera, string procedure, string recipe)
        {
            using (var hash = SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(
                    new JavaScriptSerializer().Serialize(new[] { camera, procedure, recipe })))).Replace("-", "");
        }
        internal static string PathFor(string camera, string procedure, string recipe)
        { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SC6000Monitor", "CalibrationMappings", Key(camera, procedure, recipe) + ".json"); }
        public static CalibrationMapping Load(string camera, string procedure, string recipe)
        {
            string path = PathFor(camera, procedure, recipe);
            if (!File.Exists(path)) return null;
            var mapping = new JavaScriptSerializer().Deserialize<CalibrationMapping>(File.ReadAllText(path, Encoding.UTF8));
            if (mapping == null || !mapping.Matches(camera, procedure, recipe)) throw new InvalidOperationException("보정 항목 연결 파일의 카메라/레시피가 일치하지 않습니다.");
            // Older CircleFormula metadata is ignored; preserve existing labels and wiring.
            mapping.Validate(); return mapping;
        }
        public static void Save(CalibrationMapping mapping)
        {
            mapping.Validate();
            string path = PathFor(mapping.Camera, mapping.Procedure, mapping.Recipe);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, new JavaScriptSerializer().Serialize(mapping), new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(temp, path, null); else File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        public static CalibrationMapping FindCompatible(string camera, string procedure, string recipe, Action<CalibrationMapping> validate)
        {
            var folder = new DirectoryInfo(Path.GetDirectoryName(PathFor(camera, procedure, recipe)));
            if (!folder.Exists) return null;
            CalibrationMapping wiringOnly = null;
            foreach (var file in folder.GetFiles("*.json").OrderByDescending(f => f.LastWriteTimeUtc))
            {
                try
                {
                    var candidate = new JavaScriptSerializer().Deserialize<CalibrationMapping>(File.ReadAllText(file.FullName, Encoding.UTF8));
                    if (candidate == null || candidate.Camera != camera || candidate.Procedure != procedure || candidate.Recipe == recipe) continue;
                    candidate.Validate();
                    if (candidate.HasSizes && string.IsNullOrEmpty(candidate.SuggestedFrom))
                        candidate.SuggestedFrom = Path.GetFileName(candidate.Recipe);
                    candidate.Recipe = recipe;
                    validate(candidate);
                    if (candidate.HasSizes) return candidate;
                    if (wiringOnly == null) wiringOnly = candidate;
                }
                catch (Exception ex) { System.Diagnostics.Trace.WriteLine("Calibration template: " + ex.Message); }
            }
            return wiringOnly;
        }
    }
}
