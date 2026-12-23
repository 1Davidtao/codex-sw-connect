using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Collections;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using SolidWorks.Interop.sldworks;
using Map=System.Collections.Generic.Dictionary<string,object>;

static partial class Bridge {
    static string Root(){return Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments),"CodexSW","Builds");}
    static object Parameters(Map args){
        string path=Path.Combine(Root(),"SW_"+Str(args,"requestId"),"parameters.json");
        Require(File.Exists(path)&&new FileInfo(path).Length<1048576,"找不到此编号的 2.1 参数文件");
        var plan=Json.Deserialize<Map>(File.ReadAllText(path));
        Validate("sw_plan",plan);
        return new {parameters=plan,note="这是已保存的建模输入。核对来源，修改参数并换新编号后先 sw_plan，不覆盖旧文件。"};
    }
    static double[] Size(Box b){return Rounded(b.max.Zip(b.min,(h,l)=>h-l).ToArray());}
    static void WriteDimensions(string folder,Spec[] specs,Box[] boxes){
        var rows=new List<string>{"Instance,Axis,TargetSize_mm,MeasuredSize_mm,Delta_mm,Min_mm,Max_mm,FromBaseMin_mm,ToBaseMax_mm,CenterOffset_mm,Closure_mm"};
        for(int i=0;i<specs.Length;i++){
            var b=boxes[i];var s=specs[i];var first=boxes[0];
            for(int j=0;j<3;j++){
                double size=b.max[j]-b.min[j],target=s.Max[j]-s.Min[j];
                double start=b.min[j]-first.min[j],end=first.max[j]-b.max[j];
                rows.Add(String.Join(",",i+1,"XYZ"[j],R(target),R(size),R(size-target),R(b.min[j]),R(b.max[j]),
                    R(start),R(end),R((start-end)/2),R(first.max[j]-first.min[j]-size-start-end)));
            }
        }
        File.WriteAllLines(Path.Combine(folder,"dimensions.csv"),rows,new UTF8Encoding(true));
    }
    static string Preview(SldWorks sw,string folder,Spec[] specs,string[] paths,Box[] boxes,int? hits){
        string app=AppDomain.CurrentDomain.BaseDirectory;
        string three=Path.Combine(app,"dwg","node_modules","three");
        if(!File.Exists(Path.Combine(three,"build","three.min.js")))return null;
        var parts=new List<object>();
        int total=0;
        for(int i=0;i<specs.Length;i++){
            var part=(PartDoc)sw.GetOpenDocumentByName(paths[i]);
            var s=specs[i];
            var triangles=part.GetTessTriangles(true) as float[];
            if(triangles==null || triangles.Length==0 || (total+=triangles.Length)>3000000)return null;
            parts.Add(new {name=s.label,s.role,s.color,xyz=new[]{s.x,s.y,s.z},shift=s.explodeZ,size=Size(boxes[i]),
                mesh=triangles.Select(n=>Math.Round(n*1000.0,6)).ToArray()});
        }
        var json=new JavaScriptSerializer{MaxJsonLength=60000000}.Serialize(new {parts,hits});
        var lib=File.ReadAllText(Path.Combine(three,"build","three.min.js"));
        var license=File.ReadAllText(Path.Combine(three,"LICENSE"));
        var html=File.ReadAllText(Path.Combine(app,"Preview.html"))
            .Replace("/*THREE_LIBRARY*/","/*"+license+"*/\n"+lib+"\n")
            .Replace("/*MODEL_DATA*/",json.Replace("<","\\u003c"));
        var file=Path.Combine(folder,"preview.html");
        File.WriteAllText(file,html,new UTF8Encoding(false));
        return file;
    }
    static string Package(string file,string[] paths,string step,string preview){
        string folder=Path.GetDirectoryName(file);
        var files=paths.Concat(new[]{file,step,preview,Path.Combine(folder,"components.csv"),
            Path.Combine(folder,"dimensions.csv"),Path.Combine(folder,"inspection.json")});
        string zip=Path.Combine(folder,"Delivery.zip");
        string tmp=zip+".partial";
        using(var archive=ZipFile.Open(tmp,ZipArchiveMode.Create)){
            foreach(var path in files.Where(p=>p!=null).Distinct()){
                var entry=archive.CreateEntry(Path.GetFileName(path),CompressionLevel.Fastest);
                using(var source=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite))
                using(var target=entry.Open())source.CopyTo(target);
            }
        }
        using(var archive=ZipFile.OpenRead(tmp))
            Require(archive.Entries.All(t=>t.Length>0) && archive.Entries.Count==files.Where(p=>p!=null).Distinct().Count(),"交付包检查失败");
        File.Move(tmp,zip);
        return zip;
    }
}
