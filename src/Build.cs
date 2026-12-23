using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Collections.Generic;
using SolidWorks.Interop.sldworks;
using Map=System.Collections.Generic.Dictionary<string,object>;
using Feature=SolidWorks.Interop.sldworks.Feature;

static partial class Bridge {
    static string Template(SldWorks sw,int kind){
        var path=sw.GetUserPreferenceStringValue(kind==1?8:9);
        if(String.IsNullOrEmpty(path) || path.StartsWith("~BLANK_")){
            var files=(sw.GetUserPreferenceStringValue(6)??"").Split(';').Where(Directory.Exists)
                .SelectMany(dir=>Directory.GetFiles(dir,kind==1?"*.prtdot":"*.asmdot"))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            Require(files.Length==1,"未配置唯一模板，请在 SW 系统选项中指定默认零件和装配模板");
            path=files[0];
        }
        Require(File.Exists(path),
            "请先在 SOLIDWORKS 选项中设置有效的默认零件和装配模板");
        return path;
    }
    static bool Same(string a,string b){return String.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
    static void SaveNew(SldWorks sw,ModelDoc2 doc,string path){
        Active(sw,doc);
        doc.ForceRebuild3(false);
        doc.ShowNamedView2("",7);
        doc.ViewZoomtofit2();
        Require(!File.Exists(path) && String.IsNullOrEmpty(doc.GetPathName()),"拒绝覆盖已保存的文档");
        int e=0,w=0;
        bool ok=doc.Extension.SaveAs3(path,0,1,null,null,ref e,ref w);
        Require(ok && e==0 && w==0 && File.Exists(path) && Same(path,doc.GetPathName()),
            "保存未通过检查，错误 "+e+" 警告 "+w);
    }
    static void SaveChanges(ModelDoc2 doc,string path){
        Require(Same(doc.GetPathName(),path),"本次新文档路径已更改，停止保存");
        // Inserting a part into a new assembly can dirty its display state.
        if(doc.GetSaveFlag()){
            int error=0,warning=0;
            Require(doc.Save3(1,ref error,ref warning) && error==0 && warning==0,
                "新文档状态保存失败，保留打开状态 "+path);
        }
    }
    static void CloseNew(SldWorks sw,ModelDoc2 doc,string path){
        SaveChanges(doc,path);
        sw.CloseDoc(doc.GetTitle());
    }
    static object Build(SldWorks sw,Map args,Spec[] specs){
        Require((int)args["pid"]==sw.GetProcessID(),"SOLIDWORKS 进程改变，请重新连接");
        using(var mutex=new Mutex(false,@"Local\CodexSW_Build")){
            try{Require(mutex.WaitOne(0),"已有建模任务运行中");}catch(AbandonedMutexException){}
            try{return BuildLocked(sw,args,specs);}
            finally{mutex.ReleaseMutex();}
        }
    }
    static object BuildLocked(SldWorks sw,Map args,Spec[] specs){
        string root=Root();
        string id=Str(args,"requestId");
        string folder=Path.Combine(root,"SW_"+id);
        string ticket=Path.Combine(folder,"request.json");
        string receipt=Path.Combine(folder,"result.json");
        string signature=Json.Serialize(new {specs,exportStep=Str(args,"exportStep")});
        if(Directory.Exists(folder)){
            Require(File.Exists(ticket) && signature==File.ReadAllText(ticket),"编号已占用，请使用新 requestId");
            Require(File.Exists(receipt),"上次未通过检查。先查看 "+folder+"，保留原文件并使用新编号");
            var saved=Json.Deserialize<Map>(File.ReadAllText(receipt));
            Require(File.Exists(Str(saved,"file")),"历史文件已移走，请检查 "+folder);
            return new {reused=true,previousResult=saved,note="历史报告，未重新建模、打开或测量。"};
        }
        string partTpl=Template(sw,1),assTpl=specs.Length>1?Template(sw,2):null;
        bool prompt=sw.GetUserPreferenceToggle(10);
        bool busy=sw.CommandInProgress;
        Require(!busy,"SOLIDWORKS 正在执行其他自动化任务");
        string prefix="SW_"+Guid.NewGuid().ToString("N").Substring(0,10);
        Directory.CreateDirectory(folder);
        using(var writer=new StreamWriter(new FileStream(ticket,FileMode.CreateNew,FileAccess.Write)))writer.Write(signature);
        try{
            sw.CommandInProgress=true;
            sw.SetUserPreferenceToggle(10,false);
            Require(!sw.GetUserPreferenceToggle(10),"无法关闭新建尺寸提示");
            var paths=new string[specs.Length];
            var docs=new ModelDoc2[specs.Length];
            var unique=new Dictionary<string,int>();
            for(int i=0;i<specs.Length;i++){
                var key=specs[i].Definition();
                int n;
                if(unique.TryGetValue(key,out n)){
                    paths[i]=paths[n];docs[i]=docs[n];continue;
                }
                unique.Add(key,i);
                paths[i]=Path.Combine(folder,prefix+"_P"+(i+1)+".SLDPRT");
                docs[i]=MakePart(sw,partTpl,specs[i]);
                SaveNew(sw,docs[i],paths[i]);
            }
            int type=specs.Length==1?1:2;
            string file=paths[0];
            if(type==2){
                file=Path.Combine(folder,prefix+".SLDASM");
                var assembly=Assemble(sw,assTpl,specs,docs);
                SaveNew(sw,assembly,file);
                CloseNew(sw,assembly,file);
            }
            foreach(int i in unique.Values){
                var part=sw.GetOpenDocumentByName(paths[i]) as ModelDoc2;
                if(part!=null)CloseNew(sw,part,paths[i]);
                Require(sw.GetOpenDocumentByName(paths[i])==null,"零件仍在使用，无法回读");
            }
            Require(sw.GetOpenDocumentByName(file)==null,"目标文件未关闭");
            int e=0,w=0;
            var model=sw.OpenDoc6(file,type,1,"",ref e,ref w) as ModelDoc2;
            Require(model!=null && e==0 && w==0 && Same(model.GetPathName(),file),"重开错误 "+e+" 警告 "+w);
            Active(sw,model);
            var boxes=new Box[specs.Length];
            int? hits;
            var report=Verify(model,specs,paths,boxes,out hits);
            model.ShowNamedView2("",7);
            model.ViewZoomtofit2();
            model.GraphicsRedraw2();
            // Rebuild and interference detection can set save flags even after a clean reload.
            Active(sw,model);
            if(type==2)foreach(int i in unique.Values){
                var child=sw.GetOpenDocumentByName(paths[i]) as ModelDoc2;
                Require(child!=null,"重开后的组件不可用");
                SaveChanges(child,paths[i]);
            }
            SaveChanges(model,file);
            var delivery=Deliver(sw,model,file,args,specs,paths,report,boxes,hits);
            var result=new {requestId=id,file,folder,reopened=true,dirty=model.GetSaveFlag(),report,delivery};
            using(var writer=new StreamWriter(new FileStream(receipt,FileMode.CreateNew,FileAccess.Write)))writer.Write(Json.Serialize(result));
            return result;
        }catch(Exception ex){
            throw new InvalidOperationException(ex.Message+"。已停止，请检查本次目录 "+folder);
        }finally{
            try{sw.SetUserPreferenceToggle(10,prompt);}finally{sw.CommandInProgress=busy;}
        }
    }
    static void CheckFeatures(ModelDoc2 doc){
        foreach(var f in Features(doc.FirstFeature() as Feature)){
            bool warning;
            int code=f.GetErrorCode2(out warning);
            Require(code==0,"特征 "+f.Name+" 错误或警告 "+code);
        }
    }
    static object Verify(ModelDoc2 model,Spec[] specs,string[] paths,Box[] boxes,out int? hits){
        var assembly=model as AssemblyDoc;
        if(assembly!=null)assembly.ResolveAllLightWeightComponents(false);
        model.ForceRebuild3(false);
        CheckFeatures(model);
        var remaining=assembly==null?new List<Component2>():Components(model).ToList();
        Require(assembly==null || remaining.Count==specs.Length,"重开后组件数量不符");
        var rows=new List<object>();
        var ordered=new List<Component2>();
        for(int i=0;i<specs.Length;i++){
            var s=specs[i];
            Component2 c=null;
            var part=model;
            int mates=0;
            if(assembly!=null){
                c=remaining.FirstOrDefault(t=>Same(t.GetPathName(),paths[i]) && Pose(t,s));
                Require(c!=null && !c.IsSuppressed() && !c.IsHidden(false),"引用或姿态异常，第 "+(i+1)+" 件");
                remaining.Remove(c);ordered.Add(c);
                part=c.GetModelDoc2() as ModelDoc2;
                Require(part!=null && Same(part.GetPathName(),paths[i]),"组件未解析或路径不一致");
                mates=(c.GetMates() as object[]??new object[0]).Length;
                Require(i==0?c.IsFixed():!c.IsFixed() && c.GetConstrainedStatus()==3 && mates==3,
                    "组件约束异常 "+c.Name2+" mates="+mates+" state="+c.GetConstrainedStatus());
                CheckFeatures(part);
            }
            var b=Measure(model,c==null?null:c.Name2);
            boxes[i]=b;
            Require(b.solids==1 && b.sheets==0 && b.bad==0 && Near(b.min,s.Min) && Near(b.max,s.Max),"实体或尺寸复测异常 "+b.name);
            var body=(Body2)Bodies(part,null,0).Single();
            double volume=((double[])body.GetMassProperties(1))[3]*1e9;
            Require(Math.Abs(volume-s.Volume)<=Math.Max(0.0001,s.Volume*1e-7),"体积复测异常 "+b.name);
            var rgb=(double[])part.MaterialPropertyValues;
            string color="#"+String.Concat(rgb.Take(3).Select(v=>((int)Math.Round(v*255)).ToString("X2")));
            Require(color==s.color,"颜色回读异常 "+color);
            rows.Add(new {s.label,s.role,s.source,definedSketches=SketchCount(part),profileMode=s.edges==null?"driven":"fixed source segments",
                path=paths[i],geometry=b.Report(),volumeMm3=R(volume),color,mates,
                fixedBase=c!=null && c.IsFixed(),holes=CheckHoles(body,s)});
        }
        int explodeSteps=CheckExplosion(model,specs,ordered);
        int? interferences=null;
        if(assembly!=null){
            var manager=assembly.InterferenceDetectionManager;
            try{
                manager.IgnoreHiddenBodies=false;
                manager.TreatCoincidenceAsInterference=false;
                var collisions=manager.GetInterferences() as object[];
                interferences=manager.GetInterferenceCount();
                Require(interferences>=0 && interferences==(collisions==null?0:collisions.Length),"干涉检测结果不一致");
            }finally{manager.Done();}
        }
        hits=interferences;
        return new {parts=rows,explodeSteps,interferences,coincidenceExcluded=true,
            status=interferences>0?"存在体积干涉，请检查装配":"重开复测通过"};
    }
    static bool Near(double[] a,double[] b){return a.Length==b.Length && a.Zip(b,(x,y)=>Math.Abs(x-y)<0.0001).All(v=>v);}
    static bool Pose(Component2 c,Spec s){
        if(c.Transform2==null)return false;
        var data=(double[])c.Transform2.ArrayData;
        return Near(data.Take(9).ToArray(),new double[]{1,0,0,0,1,0,0,0,1}) &&
            Near(data.Skip(9).Take(3).Select(v=>v/U).ToArray(),new[]{s.x,s.y,s.z});
    }
    static object CheckHoles(Body2 body,Spec s){
        var cylinders=((object[])body.GetFaces()).Cast<Face2>().Select(f=>(Surface)f.GetSurface())
            .Where(t=>t.IsCylinder()).Select(t=>(double[])t.CylinderParams).ToList();
        var rows=new List<object>();
        foreach(var h in s.holes){
            var p=cylinders.FirstOrDefault(t=>Math.Abs(t[5])>0.999999 &&
                Near(new[]{t[0]/U,t[1]/U,2*t[6]/U},new[]{h.x,h.y,h.d}));
            Require(p!=null,"通孔位置或直径不匹配");
            cylinders.Remove(p);
            rows.Add(new {x=R(p[0]/U),y=R(p[1]/U),diameter=R(2*p[6]/U)});
        }
        return rows;
    }
}
