using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SC6000DualMonitor;
using VM.Core;
using VM.PlatformSDKCS;
using Link = VM.PlatformSDKCS.ImvsSdkDefine.IMVS_SUBSCRIBE_INFO;

// In-memory camera for the same graph walker and renderer that ship in the viewer.
namespace VM.PlatformSDKCS
{
    public class ImvsSdkDefine
    {
        public struct IMVS_SUBSCRIBE_INFO
        {
            public uint nSubModuleID, nPubModuleID, nIsPubConstant;
            public string strSubInput, strPubOutput;
        }
    }
    public class Field
    {
        public string strParamName, strValue;
        public int nValueStatus = 1, nValueNum = 1;
        public float[] pFloatValue;
        public int[] pIntValue;
        public Field[] pStringValue;
    }
    public struct Sample
    {
        public uint nExecuteCount, nErrorCode, bIsSelfExecute;
        public Field[] pInfo;
    }
}
namespace VM.Core
{
    public class VmModule
    {
        public uint ID;
        public string Name = "test";
        public Link[] Inputs = new Link[0];
    }
    public class VmProcedure
    {
        public VmProcedure SolRoot { get { return this; } }
        public VmProcedure ServerSDKManagerInstance { get { return this; } }
        public VmProcedure mModuleManager { get { return this; } }
        public Dictionary<uint, VmModule> Modules = new Dictionary<uint, VmModule>();
        public List<uint> Calls = new List<uint>();
        public VmProcedure GetAllModuleList() { return this; }
        public int nNum { get { return Modules.Count; } }
        public VmProcedure[] astModuleInfo { get { return Modules.Keys.Select(k => new VmProcedure { nModuleID = k }).ToArray(); } }
        public uint nModuleID, Frame = 7;
        public bool ChangeImage, Stale;
        public VmModule GetModuleByID(uint id) { return Modules[id]; }
        public void SyncSelfRun(uint id, bool pump)
        {
            Calls.Add(id);
            if (ChangeImage) Frame++;
        }
        public Sample? QueryModuleOneResult(uint id, bool cached)
        {
            if (id == 1) return new Sample { nExecuteCount = Frame };
            var fields = new List<Field>();
            if (id == 13) fields.Add(new Field { strParamName="%height%", pFloatValue=new[] {14.12f} });
            if (id == 14)
            {
                fields.Add(new Field { strParamName="StrResult", pStringValue=new[] {new Field { strValue="OK" }} });
                fields.Add(new Field { strParamName="float0Out", pIntValue=new[] {1} });
            }
            return new Sample { bIsSelfExecute=Stale ? 0u : 1u, pInfo=fields.ToArray() };
        }
        public Sample PreProData(Sample data, bool filter) { return data; }
    }
}
namespace ImageSourceModuleCs { class ImageSourceModuleTool : VmModule {} }
namespace CalculatorModuleCs { class CalculatorModuleTool : VmModule {} }
namespace IMVSCircleFindModuCs { class IMVSCircleFindModuTool : VmModule {} }
namespace IMVSL2LMeasureModuCs { class IMVSL2LMeasureModuTool : VmModule {} }
namespace IMVSLineFindModuCs { class IMVSLineFindModuTool : VmModule {} }
namespace SC6000DualMonitor
{
    static class CalibrationDeviceData
    {
        public static Link[] Subscriptions(VmModule module) { return module.Inputs; }
        public static string Text(string text) { return text; }
    }
}

class DimensionRecheckTests
{
    static int passed;
    static void Check(bool success, string label)
    {
        if (!success) throw new Exception(label);
        passed++;
    }
    static void Reject(Action a, string label)
    {
        try { a(); } catch (InvalidOperationException) { passed++; return; }
        throw new Exception(label);
    }
    static void Add(VmProcedure vm, uint id, VmModule m, params uint[] inputs)
    {
        m.ID=id;
        m.Inputs=inputs.Select(i=>new Link { nSubModuleID=id, nPubModuleID=i, strSubInput="%float0%", strPubOutput="%height%" }).ToArray();
        vm.Modules[id]=m;
    }

    [STAThread]
    static void Main()
    {
        var vm=new VmProcedure();
        Add(vm,1,new ImageSourceModuleCs.ImageSourceModuleTool());
        Add(vm,2,new IMVSCircleFindModuCs.IMVSCircleFindModuTool(),1);
        Add(vm,3,new IMVSLineFindModuCs.IMVSLineFindModuTool(),1);
        Add(vm,4,new IMVSLineFindModuCs.IMVSLineFindModuTool(),1);
        Add(vm,10,new IMVSL2LMeasureModuCs.IMVSL2LMeasureModuTool(),3,4,3);
        Add(vm,13,new CalculatorModuleCs.CalculatorModuleTool(),10,2,9999);
        Add(vm,14,new VmModule(),13);
        Add(vm,15,new VmModule(),14);
        var ranges=new[] {new ConditionRange(new ConditionDefinition("float0","CB"),13.8,14.3)};
        Func<RecheckResult> run=()=>new DimensionRecheck(vm,vm.Modules[14]).Execute(7,ranges,()=>7);
        var result=run();
        Check(vm.Calls.SequenceEqual(new uint[]{3,4,10,2,13,14}),"detectors run once before judgement without acquisition or I/O");
        Check(result.Verdict=="OK" && result.Dimensions.Single().Passed==true && Math.Abs(result.Dimensions.Single().Value-14.12)<0.001,"camera result and linked measurement");
        vm.Calls.Clear(); vm.Frame=8;
        Reject(()=>run(),"stale photo"); Check(vm.Calls.Count==0,"no calls for stale photo");
        vm.Frame=7; vm.ChangeImage=true;
        Reject(()=>run(),"image changed during recheck");
        vm.Frame=7; vm.ChangeImage=false; vm.Stale=true;
        Reject(()=>run(),"normal trigger result instead of self execution");
        vm.Stale=false; vm.Calls.Clear();
        Add(vm,14,new VmModule(),13,15);
        Reject(()=>run(),"unsupported dependency fails before any run");
        Check(vm.Calls.Count==0,"no outputs invoked");
        Add(vm,14,new VmModule(),13);
        Add(vm,3,new IMVSLineFindModuCs.IMVSLineFindModuTool(),10);
        Reject(()=>run(),"cyclic inputs");

        var pixels=Enumerable.Repeat((byte)110,640*480).ToArray();
        var photo=BitmapSource.Create(640,480,96,96,PixelFormats.Gray8,null,pixels,640);
        var picture=new RecheckPicture(photo,new Rect(0,0,640,480));
        result.Measurements[2]=new Dictionary<string,double>{{"CircleCenterX",320},{"CircleCenterY",240},{"CircleRadius",80}};
        result.Measurements[10]=new Dictionary<string,double>{{"InputLine1StartPointX",100},{"InputLine1StartPointY",350},{"InputLine1EndPointX",535},{"InputLine1EndPointY",350}};
        foreach (var name in new[]{"WIRE","INS","CIRCLE"})
            result.Dimensions.Add(new RecheckDimension { Range=new ConditionRange(new ConditionDefinition("float1",name),3,4),Value=3.15,Passed=true });
        var first=picture.Render(result);
        result.Dimensions[1].Value=4.25; result.Dimensions[1].Passed=false; result.Verdict="NG";
        var second=picture.Render(result);
        Check(first.IsFrozen && second.IsFrozen,"independent frozen renders");
        byte[] a=new byte[1280*1110*4],b=new byte[a.Length];
        first.CopyPixels(a,5120,0);second.CopyPixels(b,5120,0);
        Check(a.Take(960*5120).SequenceEqual(b.Take(960*5120)) && !a.SequenceEqual(b),"same photo, replaced measurements");
        Check(b[(700*1280+640)*4+1]>200 && b[(480*1280+800)*4+1]>200,"new line and circle");
        using(var file=System.IO.File.Create("test-results/recheck-preview.png"))
        {
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(second));encoder.Save(file);
        }
        using(var panel=new System.Windows.Forms.Panel())
        using(var hold=new InspectionDisplayHold(panel))
        {
            hold.ShowRecheck(7,first,"OK"); hold.ShowRecheck(7,second,"NG");
            hold.CheckRecheckFrame(7);
            Check(!hold.IsHeld && hold.RecheckFrame==7,"replaced image stays until next trigger without NG hold");
            hold.CheckRecheckFrame(8);
            Check(hold.RecheckFrame==0,"return to production");
            hold.ShowRecheck(8,picture.Photo,null);
            var banner=panel.Controls[0].Controls.OfType<System.Windows.Forms.Label>().Single();
            Check(banner.Text.Contains("미확인") && !banner.Text.Contains("OK"),"failed recheck never shows previous judgement");
            hold.ShowRecheck(8,second,"NG");hold.CheckRecheckFrame(0);
            Check(hold.RecheckFrame==0,"clear on model switch");
        }
        Console.WriteLine("PASS: "+passed+" same-image reinspection and main view checks (simulated camera)");
    }
}
