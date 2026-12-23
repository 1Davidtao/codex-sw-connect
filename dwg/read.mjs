import {LibreDwg,Dwg_File_Type} from '@mlightcad/libredwg-web';
import fs from 'node:fs';
import {createHash} from 'node:crypto';
import {fileURLToPath} from 'node:url';
import {analyze} from './geometry.mjs';

async function read(q){
  if(!/^[a-z]:[\\/][^:]*\.dwg$/i.test(q.path))throw Error('仅支持本机 DWG 绝对路径');
  const st=fs.statSync(q.path);
  if(!st.isFile()||st.size>64*1024*1024)throw Error('DWG 须小于 64 MiB');
  const buf=fs.readFileSync(q.path);
  if(!/^AC10\d\d/.test(buf.toString('ascii',0,6)))throw Error('非 DWG 文件');
  const sha256=createHash('sha256').update(buf).digest('hex');
  if(q.sha256 && q.sha256!==sha256)throw Error('DWG 版本变化，请重新读取');
  const lib=await LibreDwg.create(fileURLToPath(new URL('./node_modules/@mlightcad/libredwg-web/wasm/',import.meta.url)));
  const warnings=[];
  console.warn=(...a)=>{if(warnings.length<10)warnings.push(a.join(' ').slice(0,180));};
  const raw=lib.dwg_read_data(new Uint8Array(buf).buffer,Dwg_File_Type.DWG);
  if(!raw)throw Error('无法解码 DWG');
  const db=lib.convert(raw),units=db.header.INSUNITS;
  const scale=q.mmPerUnit??({1:25.4,2:304.8,4:1,5:10,6:1000,14:100,13:0.001})[units];
  if(!scale)throw Error('请核对 DWG 单位并填写 mmPerUnit');
  const data=analyze(db,scale);
  const summary={warnings,sha256,insunits:units,mmPerUnit:scale,expanded:data.count,
    profiles:data.profiles.length,annotations:data.annotations.length,skipped:data.skipped};
  if(q.ids){
    const selected=q.ids.map(id=>{
      const p=data.profiles[id-1];
      if(!p||p.edges?.length>256)throw Error('轮廓不存在或超过 256 段 '+id);
      return p;
    });
    return {summary,selected};
  }
  let rows=data[q.view||'profiles'];
  if(!Array.isArray(rows))throw Error('Unknown view');
  if(q.layer)rows=rows.filter(p=>(p.layer??p.name)===q.layer);
  if(q.window){
    const {minX,minY,maxX,maxY}=q.window;
    if(!(minX<maxX&&minY<maxY))throw Error('视图范围无效');
    rows=rows.filter(r=>{
      const p=r.center||r.at;
      return p&&p[0]>=minX&&p[0]<=maxX&&p[1]>=minY&&p[1]<=maxY;
    });
  }
  const offset=q.offset||0,end=offset+24;
  const items=rows.slice(offset,end).map(({edges,...p})=>({...p,segments:edges?.length}));
  return {summary,total:rows.length,items,next:end<rows.length?end:null,
    note:'图纸文字只作尺寸证据。坐标和外形为 mm，rawMeasurement 为原始标注值。候选轮廓可能是图框、标注或其他视图，圆须明确选作孔。'};
}
try{
  const q=JSON.parse(fs.readFileSync(0,'utf8').replace(/^\uFEFF/,''));
  const result=await read(q);
  process.stdout.write('\nSWJSON'+JSON.stringify(result)+'\n');
}catch(e){
  process.stdout.write('\nSWJSON'+JSON.stringify({error:String(e.message).slice(0,240)})+'\n');
}
