using System;
using System.IO;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Map=System.Collections.Generic.Dictionary<string,object>;

static partial class Bridge {
    static object Fields(Map fields,string keys){
        return new {type="object",properties=fields,additionalProperties=false,
            required=keys.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries)};
    }
    static object BuildTool(bool write){
        var length=new {type="number",minimum=0.1,maximum=3000,description="mm"};
        var offset=new {type="number",minimum=-3000,maximum=3000,description="mm, default 0"};
        var hole=Fields(new Map{{"x",offset},{"y",offset},{"diameter",length}},"x y diameter");
        var part=Fields(new Map{
            {"shape",Choice("box","cylinder")},{"height",length},{"length",length},{"width",length},{"diameter",length},
            {"x",offset},{"y",offset},{"z",offset},
            {"color",new {type="string",pattern="^#[0-9a-fA-F]{6}$",description="RGB e.g. #3978AC"}},
            {"holes",new {type="array",items=hole,maxItems=24,description="Through holes along Z in local XY, relative to part center"}}
        },"shape height");
        var args=new Map{
            {"requestId",new {type="string",pattern="^[A-Za-z0-9_-]{1,40}$",description="Unique build ID. Reuse only on retry."}},
            {"parts",new {type="array",minItems=1,maxItems=16,items=part,description="mm. box: length X, width Y. cylinder: diameter. height +Z. x,y,z locate bottom center. First at origin."}}
        };
        if(write)args["pid"]=new {type="integer",minimum=1,maximum=Int32.MaxValue,description="From sw_connect"};
        return Tool(write?"sw_build":"sw_plan",write?
            "在运行中的 SOLIDWORKS 新建并保存独立零件或静态装配，重开复测。只在用户要求建模时调用。参数同 sw_plan，另传 pid。":
            "预检新建零件或装配参数，输出名义范围及体积。单件或多件，毫米，底面中心定位，可含通孔。无文件操作。",
            args,write?"pid requestId parts":"requestId parts",!write);
    }
    static void CheckFields(Map schema,Map args){
        var props=(Map)schema["properties"];
        foreach(string key in (IList)schema["required"])Require(args.ContainsKey(key),"缺少 "+key);
        foreach(var kv in args){
            Require(props.ContainsKey(kv.Key),"不支持的字段 "+kv.Key);
            CheckValue((Map)props[kv.Key],kv.Value,kv.Key);
        }
    }
    static void CheckValue(Map p,object val,string key){
        switch(Str(p,"type")){
            case "object":
                Require(val is Map,key+" 应为对象");
                CheckFields(p,(Map)val);break;
            case "array":
                var list=val as IList;
                Require(list!=null && list.Count>=Num(p,"minItems") && list.Count<=Num(p,"maxItems"),key+" 列表长度无效");
                foreach(var item in list)CheckValue((Map)p["items"],item,key);
                break;
            case "string":
                var s=val as string;
                Require(!String.IsNullOrWhiteSpace(s) && s.Length<=4096,"请输入有效文本 "+key);
                if(p.ContainsKey("enum"))Require(((IList)p["enum"]).Contains(s),"无效选项 "+key);
                if(p.ContainsKey("pattern"))Require(Regex.IsMatch(s,Str(p,"pattern").TrimEnd('$')+@"\z"),"格式错误 "+key);
                break;
            case "integer":
            case "number":
                if(Str(p,"type")=="integer")Require(val is int,"需要整数 "+key);
                Require(val is int || val is double || val is long || val is decimal,"必须是数值 "+key);
                double v=Convert.ToDouble(val);
                Require(Math.Abs(v)<1e10 && (!p.ContainsKey("minimum") || v>=Num(p,"minimum")) &&
                    (!p.ContainsKey("maximum") || v<=Num(p,"maximum")),"超出范围 "+key);
                break;
            default:throw new InvalidOperationException("未知参数类型");
        }
    }
    static double Num(Map a,string k){return a.ContainsKey(k)?Convert.ToDouble(a[k]):0;}
    static double Distance(double x,double y){return Math.Sqrt(x*x+y*y);}
    class Hole {
        public double x,y,d;
        public Hole(Map h){x=Num(h,"x");y=Num(h,"y");d=Num(h,"diameter");}
    }
    class Spec {
        public bool round;
        public double length,width,height,x,y,z;
        public string color;
        public List<Hole> holes=new List<Hole>();
        public double[] Min{get{return new[]{x-length/2,y-width/2,z};}}
        public double[] Max{get{return new[]{x+length/2,y+width/2,z+height};}}
        public double Volume{get{return ((round?Math.PI/4:1)*length*width-holes.Sum(h=>Math.PI*h.d*h.d/4))*height;}}
        public Spec(Map a,int i){
            round=Str(a,"shape")=="cylinder";
            length=Num(a,round?"diameter":"length");width=round?length:Num(a,"width");height=Num(a,"height");
            Require(round?!a.ContainsKey("width") && !a.ContainsKey("length") && length>0:
                !a.ContainsKey("diameter") && length>0 && width>0,"box 需 length 和 width，cylinder 需 diameter，不可混用");
            color=(Str(a,"color")??new[]{"#4679A1","#D99A47","#589D83","#9C789F"}[i%4]).ToUpperInvariant();
            x=Num(a,"x");y=Num(a,"y");z=Num(a,"z");
            Require(i!=0 || (x==0 && y==0 && z==0),"首件底面中心必须在原点");
            foreach(Map row in a.ContainsKey("holes")?(IList)a["holes"]:new object[0]){
                var h=new Hole(row);
                double edge=round?length/2-Distance(h.x,h.y):Math.Min(length/2-Math.Abs(h.x),width/2-Math.Abs(h.y));
                Require(edge-h.d/2>=0.01 && holes.All(k=>Distance(h.x-k.x,h.y-k.y)-(h.d+k.d)/2>=0.01),
                    "孔距边缘或其他孔须留至少 0.01 mm，检查第 "+(i+1)+" 件");
                holes.Add(h);
            }
        }
        public string Definition(){return Json.Serialize(new {round,length,width,height,color,holes});}
    }
    static Spec[] Parse(Map a){return ((IList)a["parts"]).Cast<Map>().Select((p,i)=>new Spec(p,i)).ToArray();}
    static object Plan(Spec[] parts){
        return new {unit="mm",nominal=parts.Select(s=>new {min=s.Min,max=s.Max,volumeMm3=R(s.Volume),s.color}).ToArray(),
            note="仅参数预检。重开实测和干涉检测在 sw_build 中执行。"};
    }
}
