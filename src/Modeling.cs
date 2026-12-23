using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using SolidWorks.Interop.sldworks;
using Feature=SolidWorks.Interop.sldworks.Feature;

static partial class Bridge {
    const double U=0.001; // mm to m
    static Feature[] Planes(ModelDoc2 doc){
        var list=Features(doc.FirstFeature() as Feature).Where(f=>f.GetTypeName2()=="RefPlane").Take(3).ToArray();
        Require(list.Length==3,"模板缺少标准基准面");
        return list;
    }
    static void Active(SldWorks sw,ModelDoc2 doc){
        Require(doc!=null && Current(sw)==doc,"活动文档发生变化，已停止建模");
    }
    static ModelDoc2 NewModel(SldWorks sw,string template,int type){
        var doc=sw.NewDocument(template,0,0,0) as ModelDoc2;
        Active(sw,doc);
        Require(doc.GetType()==type && String.IsNullOrEmpty(doc.GetPathName()),"需要空白标准模板");
        Require(type==1?Bodies(doc,null,0).Length==0 && Bodies(doc,null,1).Length==0:Components(doc).Length==0,
            "模板中已有实体或组件");
        return doc;
    }
    static void Drive(ModelDoc2 doc,SketchSegment seg,string name,double x,double y){
        doc.ClearSelection2(true);
        Require(seg.Select4(false,null),"选择草图元素失败");
        var display=doc.AddDimension2(x*U,y*U,0) as DisplayDimension;
        Require(display!=null,"无法添加尺寸 "+name);
        var dim=(Dimension)display.GetDimension2(0);
        dim.Name=name;
        doc.ClearSelection2(true);
    }
    static void Anchor(ModelDoc2 doc,SketchPoint pt){
        doc.ClearSelection2(true);
        Require(pt.Select4(false,null),"选择定位点失败");
        doc.SketchAddConstraints("sgFIXED");
        doc.ClearSelection2(true);
    }
    static void Circle(ModelDoc2 doc,double x,double y,double d,string name){
        var seg=doc.SketchManager.CreateCircleByRadius(x*U,y*U,0,d*U/2);
        Require(seg!=null,"圆轮廓失败");
        Anchor(doc,(SketchPoint)((SketchArc)seg).GetCenterPoint2());
        Drive(doc,seg,name,x+d*0.7,y+d*0.7);
    }
    static void Rectangle(ModelDoc2 doc,Spec s){
        var sk=doc.SketchManager;
        var lines=((object[])sk.CreateCenterRectangle(0,0,0,s.length*U/2,s.width*U/2,0)).Cast<SketchSegment>();
        foreach(var seg in lines.Where(t=>!t.ConstructionGeometry).Take(2)){
            var line=(SketchLine)seg;
            var a=(SketchPoint)line.GetStartPoint2();
            var b=(SketchPoint)line.GetEndPoint2();
            if(Math.Abs(a.X-b.X)>1e-8)Drive(doc,seg,"Length",0,-s.width/2-5);
            else Drive(doc,seg,"Width",s.length/2+5,0);
        }
        if(sk.ActiveSketch.GetConstrainedStatus()!=3){
            var diagonal=((object[])sk.ActiveSketch.GetSketchSegments()).Cast<SketchSegment>().First(t=>t.ConstructionGeometry);
            var center=sk.CreatePoint(0,0,0);
            Anchor(doc,center);
            Require(center.Select4(false,null) && diagonal.Select4(true,null),"中心约束选择失败");
            doc.SketchAddConstraints("sgATMIDDLE");
            doc.ClearSelection2(true);
        }
    }
    static ModelDoc2 MakePart(SldWorks sw,string template,Spec s){
        var doc=NewModel(sw,template,1);
        var sk=doc.SketchManager;
        doc.ClearSelection2(true);
        Require(Planes(doc)[0].Select2(false,0),"前视基准面选择失败");
        sk.InsertSketch(true);
        Require(sk.ActiveSketch!=null,"进入草图失败");
        sk.AddToDB=true;
        try{
            if(s.edges!=null){
                foreach(var e in s.edges){
                    var seg=e.Length==4?sk.CreateLine(e[0]*U,e[1]*U,0,e[2]*U,e[3]*U,0):
                        sk.Create3PointArc(e[0]*U,e[1]*U,0,e[2]*U,e[3]*U,0,e[4]*U,e[5]*U,0);
                    Require(seg!=null,"DWG 轮廓段创建失败");
                }
                doc.ClearSelection2(true);
                foreach(SketchSegment seg in (object[])sk.ActiveSketch.GetSketchSegments())
                    Require(seg.Select4(true,null),"轮廓选择失败");
                doc.SketchAddConstraints("sgFIXED");
                doc.ClearSelection2(true);
            }
            else if(s.round)Circle(doc,0,0,s.length,"OuterDiameter");
            else Rectangle(doc,s);
            int n=0;
            foreach(var hole in s.holes)Circle(doc,hole.x,hole.y,hole.d,"HoleDiameter"+(++n));
        }finally{sk.AddToDB=false;}
        Active(sw,doc);
        var profile=(Feature)sk.ActiveSketch;
        int state=sk.ActiveSketch.GetConstrainedStatus();
        sk.InsertSketch(true);
        Require(state==3,"草图约束状态 "+state);
        profile.Name="Profile";
        doc.ClearSelection2(true);
        Require(profile.Select2(false,0),"选择草图失败");
        var boss=doc.FeatureManager.FeatureExtrusion3(true,false,false,0,0,s.height*U,0,
            false,false,false,false,0,0,false,false,false,false,true,true,true,0,0,false);
        Require(boss!=null,"拉伸失败");
        boss.Name="BodyExtrude";
        var depth=(Dimension)((DisplayDimension)boss.GetFirstDisplayDimension()).GetDimension2(0);
        depth.Name="Height";
        var rgb=Enumerable.Range(0,3).Select(i=>Convert.ToInt32(s.color.Substring(1+i*2,2),16)/255.0);
        doc.MaterialPropertyValues=rgb.Concat(new[]{0.3,0.8,0.2,0.25,0.0,0.0}).ToArray();
        doc.ClearSelection2(true);
        return doc;
    }
    static ModelDoc2 Assemble(SldWorks sw,string template,Spec[] specs,ModelDoc2[] children){
        var doc=NewModel(sw,template,2);
        var assembly=(AssemblyDoc)doc;
        var planes=Planes(doc);
        var math=(MathUtility)sw.GetMathUtility();
        var components=new List<Component2>();
        for(int i=0;i<specs.Length;i++){
            Active(sw,doc);
            var s=specs[i];
            var part=children[i];
            var c=assembly.AddComponent5(part.GetPathName(),0,"",false,"",s.x*U,s.y*U,s.z*U);
            Require(c!=null,"组件插入失败 "+(i+1));
            components.Add(c);
            if(c.IsFixed()){
                Require(c.Select4(false,null,false),"无法选择组件");
                assembly.UnfixComponent();
            }
            doc.ClearSelection2(true);
            c.Transform2=(MathTransform)math.CreateTransform(new double[]{
                1,0,0,0,1,0,0,0,1,s.x*U,s.y*U,s.z*U,1,0,0,0});
            if(i==0){
                Require(c.Select4(false,null,false),"基件选择失败");
                assembly.FixComponent();
            }else{
                var other=Planes(part);
                for(int axis=0;axis<3;axis++){
                    int plane=2-axis; // Right, Top, Front
                    doc.ClearSelection2(true);
                    Require(planes[plane].Select2(false,1) && c.FeatureByName(other[plane].Name).Select2(true,1)
                        && ((SelectionMgr)doc.SelectionManager).GetSelectedObjectCount2(-1)==2,"配合基准选择失败");
                    double value=new[]{s.x,s.y,s.z}[axis];
                    double d=Math.Abs(value)*U;
                    int status;
                    var mate=assembly.AddMate5(d==0?0:5,0,value<0,d,d,d,1,1,0,0,0,false,false,0,out status);
                    Require(mate!=null && status==1,"组件 "+(i+1)+" 的 "+"XYZ"[axis]+" 配合失败 "+status);
                    ((Feature)mate).Name="P"+(i+1)+"_"+"XYZ"[axis];
                }
            }
            doc.ClearSelection2(true);
            doc.EditRebuild3();
        }
        if(specs.Any(s=>s.explodeZ!=0))Explode(doc,specs,components);
        return doc;
    }
}
