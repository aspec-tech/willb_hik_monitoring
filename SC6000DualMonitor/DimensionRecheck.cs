using System;
using System.Collections.Generic;
using System.Linq;
using VM.Core;
using VM.PlatformSDKCS;

namespace SC6000DualMonitor
{
    // Only follow data inputs of the judgement. Never execute Image Source, the
    // whole procedure or downstream outputs (I/O, file writers, communications).
    internal sealed class DimensionRecheck
    {
        private static readonly HashSet<string> Detectors = new HashSet<string> {
            "IMVSFastFeatureMatchModuCs.IMVSFastFeatureMatchModuTool",
            "IMVSCircleFindModuCs.IMVSCircleFindModuTool", "IMVSLineFindModuCs.IMVSLineFindModuTool",
            "IMVSL2LMeasureModuCs.IMVSL2LMeasureModuTool", "IMVSContourMatchModuCs.IMVSContourMatchModuTool",
            "IMVSHistToolModuCs.IMVSHistToolModuTool", "IMVSBlobFindModuCs.IMVSBlobFindModuTool"
        };
        private readonly VmProcedure _procedure;
        private readonly VmModule _condition;
        private readonly Dictionary<uint, VmModule> _modules = new Dictionary<uint, VmModule>();
        private readonly List<VmModule> _plan = new List<VmModule>();
        private readonly HashSet<uint> _visiting = new HashSet<uint>();
        private readonly Dictionary<uint, ImvsSdkDefine.IMVS_SUBSCRIBE_INFO[]> _inputs =
            new Dictionary<uint, ImvsSdkDefine.IMVS_SUBSCRIBE_INFO[]>();
        private readonly Dictionary<uint, Dictionary<string, double>> _numbers = new Dictionary<uint, Dictionary<string, double>>();
        private readonly VmModule _source;
        private readonly RecheckResult _result = new RecheckResult();

        public DimensionRecheck(VmProcedure procedure, VmModule condition)
        {
            _procedure = procedure; _condition = condition;
            var list = procedure.GetAllModuleList();
            for (int i = 0; i < list.nNum; i++)
            {
                var module = procedure.GetModuleByID(list.astModuleInfo[i].nModuleID) as VmModule;
                if (module != null) _modules.Add(module.ID, module);
            }
            var sources = _modules.Values.OfType<ImageSourceModuleCs.ImageSourceModuleTool>().ToArray();
            if (sources.Length != 1) throw new InvalidOperationException("원본 영상 모듈을 하나로 확인할 수 없습니다.");
            _source = sources[0];
            Visit(condition);
            if (!_inputs.Values.SelectMany(x => x).Any(l => l.nPubModuleID == _source.ID))
                throw new InvalidOperationException("검사 모듈과 원본 영상의 연결을 확인할 수 없습니다.");
        }

        private void Visit(VmModule module)
        {
            if (module.ID == _source.ID || _plan.Any(m => m.ID == module.ID)) return;
            if (module.ID != _condition.ID && !(module is CalculatorModuleCs.CalculatorModuleTool) &&
                !Detectors.Contains(module.GetType().FullName))
                throw new InvalidOperationException("재검사를 지원하지 않는 입력 모듈입니다. " + module.Name);
            if (!_visiting.Add(module.ID)) throw new InvalidOperationException("순환 연결된 모듈입니다. " + module.Name);
            var inputs = CalibrationDeviceData.Subscriptions(module).Where(l => l.nSubModuleID == module.ID && l.nIsPubConstant == 0).ToArray();
            _inputs.Add(module.ID, inputs);
            foreach (var id in inputs.Select(l => l.nPubModuleID).Distinct())
            {
                VmModule parent;
                // Global variables are solution-level inputs. They must never be executed.
                if (_modules.TryGetValue(id, out parent)) Visit(parent);
            }
            _visiting.Remove(module.ID);
            _plan.Add(module);
        }

        private void VerifySource(uint frame)
        {
            var source = _procedure.SolRoot.ServerSDKManagerInstance.mModuleManager.QueryModuleOneResult(_source.ID, false);
            if (!source.HasValue || source.Value.bIsSelfExecute != 0 || source.Value.nErrorCode != 0 ||
                source.Value.nExecuteCount != frame)
                throw new InvalidOperationException("카메라의 원본 사진과 화면의 회차가 일치하지 않습니다.");
        }

        public RecheckResult Execute(uint frame, IList<ConditionRange> ranges, Func<uint> displayed)
        {
            var manager = _procedure.SolRoot.ServerSDKManagerInstance.mModuleManager;
            VerifySource(frame);
            foreach (var module in _plan)
            {
                if (displayed() != frame) throw new InvalidOperationException("표시 이미지가 변경되었습니다.");
                manager.SyncSelfRun(module.ID, false);
                var raw = manager.QueryModuleOneResult(module.ID, false);
                if (!raw.HasValue || raw.Value.nErrorCode != 0 || raw.Value.bIsSelfExecute == 0)
                    throw new InvalidOperationException(module.Name + " 재검사 결과를 확인할 수 없습니다.");
                var data = manager.PreProData(raw.Value, true);
                if (data.pInfo == null) throw new InvalidOperationException(module.Name + " 결과가 없습니다.");
                var numbers = new Dictionary<string, double>();
                foreach (var item in data.pInfo)
                {
                    string name = (item.strParamName ?? "").Trim('%');
                    if (item.nValueStatus != 1 || item.nValueNum != 1) continue;
                    if (item.pFloatValue != null && item.pFloatValue.Length == 1 && !float.IsNaN(item.pFloatValue[0]) && !float.IsInfinity(item.pFloatValue[0]))
                        numbers[name] = item.pFloatValue[0];
                    if (item.pIntValue != null && item.pIntValue.Length == 1) numbers[name] = item.pIntValue[0];
                    if (module.ID == _condition.ID && name == "StrResult" && item.pStringValue != null && item.pStringValue.Length == 1)
                        _result.Verdict = (item.pStringValue[0].strValue ?? "").Trim().ToUpperInvariant();
                }
                _numbers.Add(module.ID, numbers);
                if (module.GetType().FullName == "IMVSCircleFindModuCs.IMVSCircleFindModuTool" ||
                    module.GetType().FullName == "IMVSL2LMeasureModuCs.IMVSL2LMeasureModuTool")
                    _result.Measurements.Add(module.ID, numbers);
            }
            VerifySource(frame);
            if (displayed() != frame) throw new InvalidOperationException("재검사 중 화면이 변경되었습니다.");
            if (_result.Verdict != "OK" && _result.Verdict != "NG") throw new InvalidOperationException("카메라 판정 결과가 없습니다.");
            foreach (var input in _inputs[_condition.ID])
            {
                VmModule publisher;
                if (!_modules.TryGetValue(input.nPubModuleID, out publisher) || !(publisher is CalculatorModuleCs.CalculatorModuleTool)) continue;
                string key = CalibrationDeviceData.Text(input.strSubInput).Trim('%');
                string output = CalibrationDeviceData.Text(input.strPubOutput).Trim('%');
                var range = ranges.SingleOrDefault(r => !r.Definition.IsInteger && r.Definition.Name == key);
                if (range == null) continue;
                double value, status;
                if (!_numbers[publisher.ID].TryGetValue(output, out value))
                    throw new InvalidOperationException(output + " 재측정값이 없습니다.");
                bool? passed = null;
                if (_numbers[_condition.ID].TryGetValue(key + "Out", out status) && (status == 0 || status == 1)) passed = status == 1;
                _result.Dimensions.Add(new RecheckDimension { Range = range, Value = value, Passed = passed });
            }
            if (_result.Dimensions.Count == 0) throw new InvalidOperationException("판정에 연결된 치수 결과가 없습니다.");
            _result.Dimensions.Sort((a, b) => ranges.IndexOf(a.Range).CompareTo(ranges.IndexOf(b.Range)));
            return _result;
        }
    }
}
