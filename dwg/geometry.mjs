// Coordinates in drawing units until the root scale is applied. Arcs are never faceted.
const tau = 2*Math.PI, eps=1e-6;
const dist=(a,b)=>Math.hypot(a[0]-b[0],a[1]-b[1]);
const key=p=>p.map(n=>Math.round(n/eps)).join(':');
const mod=x=>(x%tau+tau)%tau;
const point=(c,r,t)=>[c[0]+r*Math.cos(t),c[1]+r*Math.sin(t)];
const ident=[1,0,0,1,0,0];
function xy(m,p){
  const a=[m[0]*p.x+m[2]*p.y+m[4],m[1]*p.x+m[3]*p.y+m[5]];
  if(!a.every(Number.isFinite))throw Error('Invalid drawing coordinate');
  return a;
}
function insert(m,e,base){
  const t=e.rotation||0, c=Math.cos(t),s=Math.sin(t),x=e.xScale??1,y=e.yScale??1;
  const n=[x*(m[0]*c+m[2]*s),x*(m[1]*c+m[3]*s),
           y*(m[2]*c-m[0]*s),y*(m[3]*c-m[1]*s),...xy(m,e.insertionPoint)];
  n[4]-=n[0]*base.x+n[2]*base.y;
  n[5]-=n[1]*base.x+n[3]*base.y;
  return n;
}
function segment(a,b,bulge){
  if(!bulge)return {a,b};
  const h=(1/bulge-bulge)/4;
  const c=[(a[0]+b[0])/2-(b[1]-a[1])*h,(a[1]+b[1])/2+(b[0]-a[0])*h];
  return {a,b,c,sweep:4*Math.atan(bulge)};
}
function reverse(e){
  return {...e,a:e.b,b:e.a,sweep:e.sweep?-e.sweep:undefined};
}
function profile(path){
  let area=0;
  const low=[Infinity,Infinity],high=[-Infinity,-Infinity];
  function include(p){for(let i=0;i<2;i++){low[i]=Math.min(low[i],p[i]);high[i]=Math.max(high[i],p[i]);}}
  const origin=path[0].a;
  const edges=path.map(({a,b,c,sweep})=>{
    include(a); include(b);
    area+=((a[0]-origin[0])*(b[1]-origin[1])-(a[1]-origin[1])*(b[0]-origin[0]))/2;
    if(!c)return [...a,...b];
    const r=dist(a,c),start=Math.atan2(a[1]-c[1],a[0]-c[0]);
    for(let i=0;i<4;i++){
      const t=i*tau/4;
      if(mod(Math.sign(sweep)*(t-start))<=Math.abs(sweep)+1e-10)include(point(c,r,t));
    }
    area+=r*r*(sweep-Math.sin(sweep))/2;
    return [...a,...b,...point(c,r,start+sweep/2)];
  });
  const center=low.map((v,i)=>(v+high[i])/2),size=low.map((v,i)=>high[i]-v);
  const box=edges.length===4 && edges.every(([x,y,u,v,...rest])=>!rest.length &&
      (Math.abs(x-u)<eps || Math.abs(y-v)<eps)) && Math.abs(Math.abs(area)-size[0]*size[1])<1e-6;
  return {kind:box?'box':'profile',center,size,area:Math.abs(area),
    edges:edges.map(a=>a.map((v,i)=>v-center[i%2]))};
}
export function analyze(db,scale){
  const blocks=new Map(db.tables.BLOCK_RECORD.entries.map(b=>[b.name,b]));
  const hidden=new Set(db.tables.LAYER.entries.filter(l=>l.off||l.frozen).map(l=>l.name));
  const profiles=[],annotations=[],layers=new Map(),skipped=new Map(),groups=new Map();
  let count=0;
  const skip=t=>skipped.set(t,(skipped.get(t)||0)+1);
  function add(p,layer,ref){
    if(p.area>1e-8 && p.size.every(Number.isFinite))profiles.push({...p,layer,ref});
    else skip('degenerate');
  }
  function visit(entities,m,parent,prefix,depth){
    if(depth>12)throw Error('Block nesting limit');
    const sx=Math.hypot(m[0],m[1]), sy=Math.hypot(m[2],m[3]);
    const sign=Math.sign(m[0]*m[3]-m[1]*m[2]);
    const P=p=>xy(m,p);
    for(const e of entities){
      if(++count>200000)throw Error('Drawing exceeds 200000 expanded entities');
      const layer=e.layer==='0'?parent:e.layer;
      if(hidden.has(layer)||e.isVisible===false){skip('hidden');continue;}
      layers.set(layer,(layers.get(layer)||0)+1);
      const ref=prefix+e.handle;
      const normal=e.extrusionDirection||{};
      if(normal.x||normal.y||normal.z<0||e.elevation||e.thickness){skip('nonXY');continue;}
      if(e.type==='INSERT'){
        const b=blocks.get(e.name);
        if(!b?.entities?.length || e.rowCount>1 || e.columnCount>1 || !e.insertionPoint ||
           Math.abs(Math.abs(e.xScale??1)-Math.abs(e.yScale??1))>1e-9 ||
           !sign || e.insertionPoint.z || b.basePoint?.z){skip('unsupported block');continue;}
        visit(b.entities,insert(m,e,b.basePoint||{x:0,y:0}),layer,ref+'/',depth+1);
        continue;
      }
      if(e.type==='DIMENSION'||e.type==='TEXT'||e.type==='MTEXT'){
        const pos=e.textPoint||e.startPoint||e.insertionPoint||e.definitionPoint;
        const row={ref,layer,type:e.type,text:String(e.text??e.contents??'').slice(0,240),at:pos&&P(pos)};
        if(e.type==='DIMENSION'){
          row.rawMeasurement=e.measurement;row.dimensionType=e.dimensionType&7;
          row.manual=!!e.text&&!e.text.includes('<>');
          row.from=e.subDefinitionPoint1&&P(e.subDefinitionPoint1);
          row.to=e.subDefinitionPoint2&&P(e.subDefinitionPoint2);
          if(row.from&&row.to)row.delta=row.to.map((v,i)=>v-row.from[i]);
        }
        annotations.push(row);continue;
      }
      if(e.startPoint?.z||e.endPoint?.z||e.center?.z){skip('nonXY');continue;}
      if(e.type==='CIRCLE'){
        const r=e.radius*sx;
        add({kind:'cylinder',center:P(e.center),size:[2*r,2*r],area:Math.PI*r*r},layer,ref);
        continue;
      }
      const group=prefix+'|'+layer;
      function link(edge){
        if(dist(edge.a,edge.b)<eps){skip('short');return;}
        if(!groups.has(group))groups.set(group,[]);
        groups.get(group).push({...edge,ref,layer});
      }
      if(e.type==='LINE')link({a:P(e.startPoint),b:P(e.endPoint)});
      else if(e.type==='ARC'){
        const c=[e.center.x,e.center.y];
        const at=t=>{const [x,y]=point(c,e.radius,t);return P({x,y});};
        link({a:at(e.startAngle),b:at(e.endAngle),c:P(e.center),sweep:sign*mod(e.endAngle-e.startAngle)});
      }else if(e.type==='LWPOLYLINE'){
        const v=e.vertices||[];
        if(v.length<2||v.length>10000||e.constantWidth||v.some(p=>p.startWidth||p.endWidth)){skip('polyline width/size');continue;}
        const path=[];
        for(let j=1;j<v.length;j++)path.push(segment(P(v[j-1]),P(v[j]),sign*v[j-1].bulge));
        if((e.flag&512)||e.closed||dist(P(v[0]),P(v.at(-1)))<eps){
          if(dist(P(v[0]),P(v.at(-1)))>=eps)path.push(segment(P(v.at(-1)),P(v[0]),sign*v.at(-1).bulge));
          if(path.every(s=>dist(s.a,s.b)>eps))add(profile(path),layer,ref);
          else skip('degenerate polyline');
        }else path.forEach(link);
      }else skip(e.type);
    }
  }
  visit(blocks.get('*MODEL_SPACE')?.entities??db.entities,[scale,0,0,scale,0,0],'0','',0);
  // Join only unbranched endpoints in the same layer and block instance.
  for(const lines of groups.values()){
    const ends=new Map(),seen=new Set();
    for(const l of lines)for(const p of [l.a,l.b]){
      const k=key(p);if(!ends.has(k))ends.set(k,[]);ends.get(k).push(l);
    }
    for(const first of lines){
      if(seen.has(first))continue;
      const path=[];let current=first,last=first.a,closed=false;
      while(!seen.has(current)){
        seen.add(current);
        const edge=key(last)===key(current.a)?current:reverse(current);
        path.push(edge);last=edge.b;
        const options=ends.get(key(last));
        if(options.length!==2)break;
        current=options.find(t=>t!==current);
        if(current===first){closed=key(first.a)===key(last);break;}
      }
      if(closed)add(profile(path),first.layer,first.ref);
      else skip('open/branch');
    }
  }
  profiles.sort((a,b)=>b.area-a.area);
  profiles.forEach((p,i)=>p.id=i+1);
  return {profiles,annotations,count,skipped:Object.fromEntries(skipped),
    layers:[...layers].map(([name,entities])=>({name,entities}))};
}
