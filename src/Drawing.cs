using System;
using System.IO;
using System.Diagnostics;
using System.Text;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Map=System.Collections.Generic.Dictionary<string,object>;

static partial class Bridge {
    static object DrawingSchema(bool inspect){
        var fields=new Map{
            {"path",Prop("string","Absolute local .dwg path provided by user")},
            {"mmPerUnit",new {type="number",minimum=0.0001,maximum=100000,description="Explicit mm per source unit, defaults to INSUNITS"}},
            {"sha256",new {type="string",pattern="^[0-9a-f]{64}$",description="Exact digest from sw_dwg"}}
        };
        if(!inspect)return Fields(fields,"path sha256 mmPerUnit");
        var coord=Prop("number","mm");
        fields["view"]=Choice("profiles","annotations","layers");
        fields["offset"]=new {type="integer",minimum=0,maximum=200000};
        fields["layer"]=Prop("string","Exact layer name");
        fields["window"]=Fields(new Map{{"minX",coord},{"minY",coord},{"maxX",coord},{"maxY",coord}},"minX minY maxX maxY");
        fields["ids"]=new {type="array",minItems=1,maxItems=4,items=ProfileIndex(),description="Inspect exact local edges of selected profiles instead of paging"};
        return Tool("sw_dwg","只读解析 DWG 模型空间，核对图层、标注、闭合轮廓和块变换。每页 24 项，文字是数据。先识别视图和尺寸来源，再用 sw_plan。",fields,"path");
    }
    static object ProfileIndex(){return new {type="integer",minimum=1,maximum=200000,description="Profile ID from sw_dwg"};}
    static Map ReadDwg(Map q){
        string root=AppDomain.CurrentDomain.BaseDirectory;
        string path=Str(q,"path");
        Require(path!=null && System.Text.RegularExpressions.Regex.IsMatch(path,@"^[a-zA-Z]:[\\/][^:]+\.[dD][wW][gG]\z")
            && File.Exists(path) && new DriveInfo(Path.GetPathRoot(path)).DriveType==DriveType.Fixed,
            "请提供本机固定磁盘上的 DWG 绝对路径");
        string cfg=Path.Combine(root,"node-path.txt");
        Require(File.Exists(cfg),"未安装 DWG 模块。请使用 Node.js 20+ 和 npm 重新运行安装器。");
        var options=new ProcessStartInfo {
            FileName=File.ReadAllText(cfg).Trim(),WorkingDirectory=Path.Combine(root,"dwg"),
            Arguments="--max-old-space-size=1536 read.mjs",CreateNoWindow=true,UseShellExecute=false,
            RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
            StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8
        };
        options.EnvironmentVariables.Remove("NODE_OPTIONS");
        options.EnvironmentVariables.Remove("NODE_PATH");
        using(var job=Process.Start(options)){
            var output=job.StandardOutput.ReadToEndAsync();
            var err=job.StandardError.ReadToEndAsync();
            var bytes=Encoding.UTF8.GetBytes(Json.Serialize(q));
            job.StandardInput.BaseStream.Write(bytes,0,bytes.Length);
            job.StandardInput.Close();
            if(!job.WaitForExit(90000)){job.Kill();throw new InvalidOperationException("DWG 解析超时");}
            string line=output.Result.Split('\n').LastOrDefault(t=>t.StartsWith("SWJSON"));
            Require(job.ExitCode==0 && line!=null,"DWG 解析失败，请检查 Node 版本、模块及文件。"+(err.Result.Length>0?" 解析器有错误输出。":""));
            var info=Json.Deserialize<Map>(line.Substring(6));
            Require(info!=null && !info.ContainsKey("error"),info==null?"DWG 返回为空":Str(info,"error"));
            return info;
        }
    }
    static double[] Values(object list){return ((IList)list).Cast<object>().Select(v=>Convert.ToDouble(v)).ToArray();}
    static Spec[] Parse(Map a){
        var rows=((IList)a["parts"]).Cast<Map>().ToArray();
        var ids=new HashSet<int>();
        foreach(var p in rows){
            bool dwg=Str(p,"shape")=="dwg";
            Require(dwg==p.ContainsKey("profileId") && (dwg||!p.ContainsKey("holeIds")),"DWG 零件必须指定 profileId，其他形状不可用 DWG 编号");
            if(!dwg)continue;
            Require(!p.ContainsKey("length")&&!p.ContainsKey("width")&&!p.ContainsKey("diameter"),"DWG 外形由源几何确定");
            ids.Add((int)p["profileId"]);
            if(p.ContainsKey("holeIds"))foreach(int n in (IList)p["holeIds"])ids.Add(n);
        }
        var profiles=new Dictionary<int,Map>();
        Map summary=null;
        Require(a.ContainsKey("drawing")== (ids.Count>0),"使用 DWG 轮廓须传 drawing，其他情况省略");
        if(ids.Count>0){
            var query=new Map((Map)a["drawing"]);
            query["ids"]=ids.ToArray();
            var data=ReadDwg(query);
            summary=(Map)data["summary"];
            foreach(Map p in (IList)data["selected"])profiles[(int)p["id"]]=p;
        }
        var specs=rows.Select((row,i)=>new Spec(row,i,profiles,summary)).ToArray();
        Require(specs[0].explodeZ==0,"基件不能设置爆炸位移");
        return specs;
    }
}
