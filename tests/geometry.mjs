import {strict as assert} from 'node:assert';
import {analyze} from '../dwg/geometry.mjs';
const v=(x,y,bulge=0)=>({x,y,bulge});
const poly=(vertices,flag=512)=>({type:'LWPOLYLINE',vertices,flag,layer:'0',handle:'P'});
const rect=poly([v(1,2),v(5,2),v(5,4),v(1,4)]);
function read(entities,scale=1,blocks=[]){
  return analyze({entities,tables:{LAYER:{entries:[{name:'OFF',off:true}]},BLOCK_RECORD:{entries:blocks}}},scale);
}
const ref={name:'B',type:'INSERT',layer:'plate',handle:'A',insertionPoint:v(5,10),rotation:Math.PI/2,xScale:-2,yScale:2};
const res=read([ref],10,[{name:'B',basePoint:v(1,2),entities:[rect]}]).profiles[0];
assert.equal(res.kind,'box');
assert.equal(res.layer,'plate');
assert.equal(res.ref,'A/P');
assert.deepEqual(res.center.map(Math.round),[30,60]);
assert.deepEqual(res.size.map(Math.round),[40,80]);
assert.equal(read([poly(rect.vertices,0)]).profiles.length,0);
assert.equal(read([{...rect,layer:'OFF'}]).profiles.length,0);
const arc=read([poly([v(-5,0,1),v(5,0),v(5,2),v(-5,2)])]).profiles[0];
assert.ok(Math.abs(arc.area-20-Math.PI*12.5)<1e-8);
assert.ok(Math.abs(arc.size[1]-7)<1e-8);
const line=(startPoint,endPoint)=>({type:'LINE',startPoint,endPoint,layer:'A'});
const edge={type:'ARC',layer:'A',center:v(0,0),radius:5,startAngle:0,endAngle:Math.PI};
const half=read([edge,line(v(5,0),v(-5,0))]).profiles[0];
assert.ok(Math.abs(half.area-Math.PI*12.5)<1e-8);
assert.equal(read([edge,line(v(5,0),v(-5,0)),line(v(5,0),v(10,10))]).profiles.length,0);
assert.equal(read([{...ref,xScale:3}]).skipped['unsupported block'],1);
const dim=read([{type:'DIMENSION',layer:'D',text:'120',measurement:118,subDefinitionPoint1:v(0,2),subDefinitionPoint2:v(118,2)}]).annotations[0];
assert.ok(dim.manual && dim.delta[0]===118);
console.log('DWG geometry tests passed');
