using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using SolidWorks.Interop.sldworks;
using Map=System.Collections.Generic.Dictionary<string,object>;
using Feature=SolidWorks.Interop.sldworks.Feature;

static partial class Bridge {
    static void Explode(ModelDoc2 doc,Spec[] specs,List<Component2> components){
        var ass=(AssemblyDoc)doc;
        Require(ass.GetExplodedViewCount()==0 && ass.CreateExplodedView(),"新装配无法创建爆炸视图");
        var cfg=doc.ConfigurationManager.ActiveConfiguration;
        int initial=cfg.GetNumberOfExplodeSteps();
        for(int j=0;j<initial;j++){
            var old=(cfg.GetExplodeStep(0)??cfg.GetExplodeStep(1)) as ExplodeStep;
            Require(old!=null && cfg.DeleteExplodeStep(old.Name),"初始爆炸步骤清理失败");
        }
        for(int i=1;i<specs.Length;i++){
            double dz=specs[i].explodeZ;
            if(dz==0)continue;
            doc.ClearSelection2(true);
            var sd=((SelectionMgr)doc.SelectionManager).CreateSelectData();sd.Mark=1;
            Require(components[i].Select4(false,sd,false),"选择爆炸组件失败");
            int error;
            var step=cfg.AddExplodeStep2(Math.Abs(dz)*U,2,dz<0,0,2,false,false,false,out error) as ExplodeStep;
            Require(step!=null && error==0,"爆炸步骤失败 "+error);
            step.Name="Explode_P"+(i+1);
        }
        doc.ClearSelection2(true);
        ass.ShowExploded(false);
    }
    static int CheckExplosion(ModelDoc2 doc,Spec[] specs,List<Component2> ordered){
        int expected=specs.Count(s=>s.explodeZ!=0);
        if(expected==0)return 0;
        var ass=(AssemblyDoc)doc;
        var cfg=doc.ConfigurationManager.ActiveConfiguration;
        Require(ass.GetExplodedViewCount()==1 && cfg.GetNumberOfExplodeSteps()==expected,"重开后爆炸步骤数量不符");
        try{
            ass.ShowExploded(true);
            for(int i=0;i<ordered.Count;i++)CheckShift(ordered[i],specs[i],specs[i].explodeZ);
        }finally{ass.ShowExploded(false);}
        for(int i=0;i<ordered.Count;i++)CheckShift(ordered[i],specs[i],0);
        return expected;
    }
    static void CheckShift(Component2 c,Spec s,double dz){
        var transform=(MathTransform)c.GetSpecificTransform(false);
        var xyz=((double[])transform.ArrayData).Skip(9).Take(3).Select(v=>v/U).ToArray();
        Require(Near(xyz,new[]{s.x,s.y,s.z+dz}),"爆炸或复位偏差 "+c.Name2+" Z="+xyz[2]);
    }
    static int SketchCount(ModelDoc2 part){
        var sketches=Features(part.FirstFeature() as Feature).Where(f=>f.GetTypeName2()=="ProfileFeature").ToArray();
        Require(sketches.Length>0 && sketches.All(f=>!f.IsSuppressed() &&
            ((Sketch)f.GetSpecificFeature2()).GetConstrainedStatus()==3),"草图未完全定义或被压缩");
        return sketches.Select(f=>f.Name).Distinct().Count();
    }
    static object Deliver(SldWorks sw,ModelDoc2 model,string file,Map args,Spec[] specs,string[] paths,object report,Box[] boxes,int? hits){
        string folder=Path.GetDirectoryName(file);
        var recipe=new Map(args);recipe.Remove("pid");
        File.WriteAllText(Path.Combine(folder,"parameters.json"),Json.Serialize(recipe),new UTF8Encoding(false));
        var list=new List<string>{"Instance,Label,Role,PartFile,SizeX_mm,SizeY_mm,Height_mm,X_mm,Y_mm,Z_mm,ExplodeZ_mm,ProfileId"};
        for(int i=0;i<specs.Length;i++){
            var s=specs[i];
            var p=(Map)((System.Collections.IList)args["parts"])[i];
            list.Add(String.Join(",",i+1,s.label,s.role,Path.GetFileName(paths[i]),R(s.length),R(s.width),s.height,s.x,s.y,s.z,s.explodeZ,
                p.ContainsKey("profileId")?p["profileId"]:""));
        }
        File.WriteAllLines(Path.Combine(folder,"components.csv"),list,new UTF8Encoding(true));
        string step=null;
        string status="未请求";
        if(Str(args,"exportStep")=="yes"){
            int error=0,warn=0;
            string target=Path.ChangeExtension(file,".STEP");
            model.ClearSelection2(true);
            bool ok=model.Extension.SaveAs3(target,0,1,null,null,ref error,ref warn);
            if(ok && error==0 && File.Exists(target) && new FileInfo(target).Length>0){
                step=target;status="已导出，未回读 STEP。警告码 "+warn;
            }else status="导出失败，错误码 "+error;
        }
        WriteDimensions(folder,specs,boxes);
        var inspection=Json.Deserialize<Map>(Json.Serialize(report));
        foreach(Map row in (System.Collections.IList)inspection["parts"])row["path"]=Path.GetFileName(Str(row,"path"));
        inspection["stepStatus"]=status;
        inspection["drawing"]=specs.Select(s=>s.drawing).FirstOrDefault(t=>t!=null);
        File.WriteAllText(Path.Combine(folder,"inspection.json"),Json.Serialize(inspection),new UTF8Encoding(false));
        string preview=null,warning=null;
        try{preview=Preview(sw,folder,specs,paths,boxes,hits);}
        catch(Exception ex){warning=ex.Message;}
        string zip=Package(file,paths,step,preview);
        return new {zip,preview,previewWarning=warning,step,stepStatus=status,parameterFile="parameters.json",instanceList="components.csv",
            drawing=specs.Select(s=>s.drawing).FirstOrDefault(t=>t!=null),uniqueParts=paths.Distinct().Count()};
    }
}
