// Windows desktop, .NET Framework 4.8, SOLIDWORKS PIA. Each call rebinds the running application.
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using SolidWorks.Interop.sldworks;
using Map=System.Collections.Generic.Dictionary<string,object>;
using Feature=SolidWorks.Interop.sldworks.Feature;

static class Bridge {
    const string Version="1.0.0";
    static readonly JavaScriptSerializer Json=new JavaScriptSerializer {MaxJsonLength=1048576};
    static readonly Map Signatures=new Map();
    static readonly object[] Tools=Describe();
    static object Prop(string type,string desc){ return new {type,description=desc}; }
    static object Choice(params string[] values){return new {type="string",@enum=values};}
    static object Tool(string name,string description,Map fields,string required,bool read=true){
        if(name!="sw_connect"){
            fields["document"]=Prop("string","Exact document identifier returned by sw_connect");
            required=("document "+required).Trim();
        }
        var schema=new {type="object",properties=fields,additionalProperties=false,
            required=required.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries)};
        Signatures[name]=Json.Deserialize<Map>(Json.Serialize(schema));
        return new {name,description,inputSchema=schema,
            annotations=new {readOnlyHint=read,destructiveHint=false,idempotentHint=true,openWorldHint=false}};
    }
    static object[] Describe(){
        var page=new {type="integer",minimum=0,maximum=1000000,description="Zero-based offset. Follow next until null."};
        var item=Prop("string","Exact instance name from sw_components. Omit for the active part.");
        return new object[]{
            Tool("sw_connect","连接正在运行的 SOLIDWORKS，返回进程、版本、活动文件和配置。不会启动或保存文件。",new Map(),""),
            Tool("sw_components","列出合拢装配的零件实例，含隐藏件和未解析状态。每页 30 件，next 为空表示已读完。",new Map{{"offset",page}},""),
            Tool("sw_geometry","测量实体在总装坐标系的 XYZ 极值、尺寸和中心，单位 mm。检查实体与曲面数量。",new Map{{"component",item}},""),
            Tool("sw_position","沿总装指定正轴实测外件和内件的两端边距、中心偏移，可与两端目标比较。只测整体实体包络。",new Map{
                {"outer",item},{"inner",item},{"axis",Choice("X","Y","Z")},
                {"targetStart",Prop("number","Optional target at minimum coordinate in mm. Supply both targets.")},
                {"targetEnd",Prop("number","Optional target at maximum coordinate in mm. Supply both targets.")}},"outer inner axis"),
            Tool("sw_dimensions","读特征与草图中公开的尺寸名称、系统数值及单位，一页 40 条。不能替代实体复测。",new Map{{"component",item},{"offset",page}},""),
            Tool("sw_view","按要求切换当前模型的标准视图并缩放到合适大小。只改变视图。",new Map{{"view",Choice("front","back","left","right","top","bottom","iso","fit")}},"view",false)
        };
    }
    static void Require(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
    static string Str(Map a,string k){return a.ContainsKey(k)?a[k] as string:null;}
    static void Validate(string name,Map args){
        Require(name!=null && Signatures.ContainsKey(name),"没有这个工具。");
        var schema=(Map)Signatures[name];var props=(Map)schema["properties"];
        foreach(string key in (System.Collections.IList)schema["required"]) Require(args.ContainsKey(key),"缺少 "+key);
        foreach(var kv in args){
            Require(props.ContainsKey(kv.Key),"不支持的字段 "+kv.Key);
            var p=(Map)props[kv.Key];var val=kv.Value;var s=val as string;
            switch(Str(p,"type")){
                case "string":Require(!String.IsNullOrWhiteSpace(s) && s.Length<=4096,"请输入有效文本 "+kv.Key);
                    if(p.ContainsKey("enum"))Require(((System.Collections.IList)p["enum"]).Contains(s),"无效选项 "+kv.Key);break;
                case "integer":Require(val is int && (int)val>=0 && (int)val<=1000000,"分页位置无效");break;
                case "number":Require(val is int || val is double || val is long || val is decimal,"必须是数值");
                    Require(Math.Abs(Convert.ToDouble(val))<1e10,"尺寸超出范围");break;
            }
        }
        Require(args.ContainsKey("targetStart")==args.ContainsKey("targetEnd"),"请同时给出两端目标。");
    }
    static string Config(ModelDoc2 m){return m.GetType()==3?"":m.ConfigurationManager.ActiveConfiguration.Name;}
    static string Id(SldWorks app,ModelDoc2 m){
        return app.GetProcessID()+"|"+m.GetPathName()+"|"+m.GetTitle()+"|"+Config(m);
    }
    static ModelDoc2 Current(SldWorks app){return app.ActiveDoc as ModelDoc2;}
    static object Connect(SldWorks app,ModelDoc2 m){
        if(m==null)return new {connected=true,version=app.RevisionNumber(),pid=app.GetProcessID(),document=(string)null,note="请先打开模型。"};
        return new {connected=true,version=app.RevisionNumber(),pid=app.GetProcessID(),document=Id(app,m),
            title=m.GetTitle(),file=m.GetPathName(),kind=m.GetType()==1?"part":m.GetType()==2?"assembly":"drawing",
            configuration=Config(m),dirty=m.GetSaveFlag(),needsRebuild=m.Extension.NeedsRebuild2,
            selectionCount=((SelectionMgr)m.SelectionManager).GetSelectedObjectCount2(-1)};
    }
    static Component2[] Components(ModelDoc2 m){
        Require(m.GetType()==2,"需要活动装配体。");
        return (((AssemblyDoc)m).GetComponents(false) as object[]??new object[0])
            .Cast<Component2>().OrderBy(c=>c.Name2,StringComparer.Ordinal).ToArray();
    }
    static object ListParts(ModelDoc2 m,int offset){
        var items=Components(m);
        var rows=items.Skip(offset).Take(30).Select(c=>{
            var part=c.GetModelDoc2() as ModelDoc2;
            return new {name=c.Name2,configuration=c.ReferencedConfiguration,suppressed=c.IsSuppressed(),
                hidden=c.IsHidden(false),kind=part==null?"unresolved":part.GetType()==1?"part":"assembly"};
        }).ToArray();
        return new {total=items.Length,offset,next=offset+30<items.Length?(int?)(offset+30):null,items=rows};
    }
    static Component2 Find(ModelDoc2 m,string name){
        if(m.GetType()==1){Require(name==null,"活动零件无需传组件名。");return null;}
        Require(!String.IsNullOrEmpty(name),"请先用 sw_components 获取实例名。");
        var matches=Components(m).Where(x=>x.Name2==name).ToArray();
        Require(matches.Length==1,"未唯一匹配组件，请重新列出实例。");
        var c=matches[0];var part=c.GetModelDoc2() as ModelDoc2;
        Require(!c.IsSuppressed() && part!=null && part.GetType()==1,"请指定已解析、未压缩的叶级零件。");
        return c;
    }
    static double R(double v){return Math.Round(v,9);}
    static double[] Rounded(double[] v){return v.Select(R).ToArray();}
    class Box {
        public string name;
        public double[] min={Double.PositiveInfinity,Double.PositiveInfinity,Double.PositiveInfinity};
        public double[] max={Double.NegativeInfinity,Double.NegativeInfinity,Double.NegativeInfinity};
        public int solids,sheets,bad;
        public object Report(){
            return new {name,solids,sheets,bad,unit="mm",min=Rounded(min),max=Rounded(max),
                size=Rounded(max.Zip(min,(x,y)=>x-y).ToArray()),center=Rounded(max.Zip(min,(x,y)=>(x+y)/2).ToArray()),
                basis="XYZ / solid envelope, including hidden solids, assembly transform excluding explosion"};
        }
    }
    static object[] Bodies(ModelDoc2 m,Component2 c,int kind){
        object info;return (c==null?((PartDoc)m).GetBodies2(kind,false):c.GetBodies3(kind,out info)) as object[]??new object[0];
    }
    static Box Measure(ModelDoc2 m,string name){
        var c=Find(m,name);var bodies=Bodies(m,c,0);
        Require(bodies.Length>0,"无可用的三维实体。");
        var box=new Box{name=name??m.GetTitle(),solids=bodies.Length,sheets=Bodies(m,c,1).Length};
        var transform=c==null?null:c.Transform2;
        Require(c==null || transform!=null,"组件没有有效的总装变换。");
        foreach(Body2 original in bodies){
            if(original.Check2()!=0)box.bad++;
            var body=original;
            if(c!=null){
                body=original.Copy() as Body2;
                Require(body!=null && body.ApplyTransform(transform),"无法转换到总装坐标系。");
            }
            for(int j=0;j<3;j++){
                foreach(var sign in new[]{-1,1}){
                    double x,y,z;
                    Require(body.GetExtremePoint(j==0?sign:0,j==1?sign:0,j==2?sign:0,out x,out y,out z),"无法求取实体极值。");
                    double v=1000*new[]{x,y,z}[j];
                    if(sign<0)box.min[j]=Math.Min(box.min[j],v);else box.max[j]=Math.Max(box.max[j],v);
                }
            }
        }
        return box;
    }
    static object Position(ModelDoc2 m,Map p){
        Require(m.GetType()==2 && Str(p,"outer")!=Str(p,"inner"),"需要同一总装中的两个不同零件实例。");
        int i="XYZ".IndexOf(Str(p,"axis"),StringComparison.Ordinal);
        var a=Measure(m,Str(p,"outer"));var b=Measure(m,Str(p,"inner"));
        Require(a.bad+b.bad==0,"存在异常实体，先检查实体。");
        double start=b.min[i]-a.min[i],end=a.max[i]-b.max[i],outer=a.max[i]-a.min[i],inner=b.max[i]-b.min[i];
        object comparison=null;
        if(p.ContainsKey("targetStart")){
            double s=Convert.ToDouble(p["targetStart"]),e=Convert.ToDouble(p["targetEnd"]);
            comparison=new {targetStart=s,targetEnd=e,startMeasuredMinusTarget=R(start-s),endMeasuredMinusTarget=R(end-e),
                requiredInnerIfOuterFixed=R(outer-s-e),targetClosureError=R(outer-inner-s-e)};
        }
        return new {unit="mm",axis=Str(p,"axis"),outer=a.name,inner=b.name,outerLength=R(outer),innerLength=R(inner),
            outerMin=R(a.min[i]),outerMax=R(a.max[i]),innerMin=R(b.min[i]),innerMax=R(b.max[i]),
            startAtMin=R(start),endAtMax=R(end),centerOffset=R((start-end)/2),comparison,
            note="按合拢状态实体极值，负边距表示外伸。核对方向与实际定位面，勿用包络替代孔位或局部端面。"};
    }
    static IEnumerable<Feature> Features(Feature f,int depth=0){
        while(f!=null){
            yield return f;
            if(depth<4)foreach(var sub in Features(f.GetFirstSubFeature() as Feature,depth+1))yield return sub;
            f=(depth==0?f.GetNextFeature():f.GetNextSubFeature()) as Feature;
        }
    }
    static object Dimensions(ModelDoc2 m,string name,int offset){
        var c=Find(m,name);var part=c==null?m:(ModelDoc2)c.GetModelDoc2();
        Require(c==null || c.ReferencedConfiguration==Config(part),"组件引用配置和活动配置不同，不能混读尺寸。");
        var seen=new HashSet<string>();var rows=new List<object>();
        foreach(var f in Features(part.FirstFeature() as Feature)){
            for(var d=f.GetFirstDisplayDimension() as DisplayDimension;d!=null;d=f.GetNextDisplayDimension(d) as DisplayDimension){
                Dimension dim=d.GetDimension2(0) as Dimension;
                if(dim==null || !seen.Add(dim.FullName))continue;
                if(seen.Count<=offset)continue;
                if(rows.Count==40)return new {items=rows,next=offset+40};
                int kind=dim.GetType();var values=dim.GetSystemValue3(1,null) as double[];
                string unit=kind==0?"mm":kind==1?"deg":kind==2?"count":"system";
                rows.Add(new {name=dim.FullName,unit,value=values==null || values.Length==0?(double?)null:
                    R(values[0]*(kind==0?1000:kind==1?180/Math.PI:1))});
            }
        }
        return new {items=rows,next=(int?)null};
    }
    static object Run(string tool,Map p){
        Validate(tool,p);
        SldWorks app;
        try{app=Marshal.GetActiveObject("SldWorks.Application") as SldWorks;}
        catch(COMException){throw new InvalidOperationException("未连接。请在同一 Windows 用户、相同权限级别启动 SOLIDWORKS 并等待加载完成。");}
        Require(app!=null,"SOLIDWORKS 接口不可用。");
        var m=Current(app);
        if(tool=="sw_connect")return Connect(app,m);
        string key=Str(p,"document");
        Require(m!=null && Id(app,m)==key,"活动模型或配置已变更，请重新 sw_connect。");
        Require(m.GetType()==1 || m.GetType()==2,"仅支持原生零件与装配，工程图请单独读取。");
        int offset=p.ContainsKey("offset")?(int)p["offset"]:0;
        object result;
        switch(tool){
            case "sw_components":result=ListParts(m,offset);break;
            case "sw_geometry":result=Measure(m,Str(p,"component")).Report();break;
            case "sw_position":result=Position(m,p);break;
            case "sw_dimensions":result=Dimensions(m,Str(p,"component"),offset);break;
            case "sw_view":
                string view=Str(p,"view");
                int n=Array.IndexOf(new[]{"fit","front","back","left","right","top","bottom","iso"},view);
                if(n>0)m.ShowNamedView2("",n);
                m.ViewZoomtofit2();m.GraphicsRedraw2();result=new {view};break;
            default:throw new InvalidOperationException("工具未注册");
        }
        var current=Current(app);
        Require(current!=null && Id(app,current)==key,"操作期间模型改变，请重新连接。");return result;
    }
    static void Send(object packet){Console.WriteLine(Json.Serialize(packet));Console.Out.Flush();}
    static object Content(object value,bool error){
        return new {isError=error,content=new[]{new {type="text",text=error?value.ToString():Json.Serialize(value)}}};
    }
    static void Serve(string line){
        Map q;try{q=Json.Deserialize<Map>(line);}catch{Send(new {jsonrpc="2.0",id=(object)null,error=new {code=-32700,message="Parse error"}});return;}
        if(q==null || !q.ContainsKey("id"))return;
        var id=q["id"];string method=Str(q,"method");
        var p=q.ContainsKey("params")?q["params"] as Map:null;p=p??new Map();
        object result;
        switch(method){
            case "initialize":
                var version=Str(p,"protocolVersion");
                if(!new[]{"2024-11-05","2025-03-26","2025-06-18","2025-11-25"}.Contains(version))version="2025-11-25";
                result=new {protocolVersion=version,serverInfo=new {name="solidworks_local",version=Version},capabilities=new {tools=new {listChanged=false}}};break;
            case "ping":result=new {};break;
            case "tools/list":result=new {tools=Tools};break;
            case "tools/call":
                try{
                    var input=p.ContainsKey("arguments")?p["arguments"] as Map:new Map();
                    Require(input!=null,"参数应为对象。");
                    result=Content(Run(Str(p,"name"),input),false);
                }catch(Exception ex){result=Content(ex.Message,true);}
                finally{GC.Collect();GC.WaitForPendingFinalizers();}
                break;
            default:Send(new {jsonrpc="2.0",id,error=new {code=-32601,message="Method not found"}});return;
        }
        Send(new {jsonrpc="2.0",id,result});
    }
    [STAThread] static void Main(){
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        Console.InputEncoding=new UTF8Encoding(false);Console.OutputEncoding=new UTF8Encoding(false);
        string line;while((line=Console.ReadLine())!=null){try{Serve(line);}catch(Exception ex){Console.Error.WriteLine(ex.Message);}}
    }
}
