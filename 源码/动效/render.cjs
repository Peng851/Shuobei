// Optional art regeneration. The Windows build consumes the PNGs directly.
// Run from a local checkout with esbuild 0.27.3, playwright, sharp, React &
// react-dom 19.2.4, voice-glow 0.5.0 and thinking-orbs 0.3.2 installed.
const path=require('node:path');
const {chromium}=require('playwright');
const sharp=require('sharp');
const js=require('esbuild').buildSync({
  stdin:{loader:'jsx',resolveDir:process.cwd(),contents:[
    'import React from "react";import {createRoot} from "react-dom/client";',
    'import {ThinkingOrb} from "thinking-orbs";import {VoiceBeam} from "voice-glow";',
    'window.volume=0; const colors=["#ff725d","#fa6aa5","#e058f1","#964afe","#664cff","#7272fc","#928bff"];',
    'function Meter({mini}){return <VoiceBeam theme="dark" type={mini?"pill":"default"} level={()=>window.volume} active staticColors colors={colors} strength={1} scale={mini?.47:1.35} reach={mini?1.06:1.28} flow={62} sensitivity={1.05} spread={1.28} brightness={1.45} saturation={1.75} bandColors={{core:"#fff1ff",above:"#ee78b5",mid:"#9061ff",below:"#8692ff"}} bandOffset={mini?-24:-15} bandStrength={1.5} style={{display:"block",width:"100%"}}><div style={{width:"100%",height:mini?52:166,background:"#111115",borderRadius:mini?24:20}}/></VoiceBeam>}',
    'createRoot(document.getElementById("root")).render(<><div style={{width:864}}><Meter/></div><div style={{width:194}}><Meter mini/></div><section><ThinkingOrb theme="dark" size={64} state="composing" speed={1.25}/></section></>)'
  ].join('\n')},
  bundle:true,write:false,define:{'process.env.NODE_ENV':'"production"'}
}).outputFiles[0].text;
const target=process.argv[2]||__dirname;
async function sheet(name,buffers,width,height,cols){
  const cells=buffers.map((input,i)=>({input,left:i%cols*width,top:Math.floor(i/cols)*height}));
  await sharp({create:{width:width*cols,height:height*Math.ceil(cells.length/cols),channels:4,background:'#0000'}}).composite(cells).png({compressionLevel:9}).toFile(path.join(target,name+'.png'));
}
(async()=>{
 const browser=await chromium.launch({headless:true,executablePath:process.env.CHROME_BIN||undefined});
 try{
  const page=await browser.newPage({viewport:{width:900,height:400},deviceScaleFactor:2});
  await page.route('**/*',r=>r.abort());
  await page.clock.install({time:new Date('2026-01-01T00:00:00.000Z')});
  await page.clock.pauseAt(new Date('2026-01-01T00:00:01.000Z'));
  await page.setContent('<style>body{margin:0;background:#111115} #root>div canvas{filter:saturate(1.7) brightness(1.18)}</style><main id="root"></main>');
  await page.addScriptTag({content:js});
  await page.clock.runFor(400);
  const frames=[];
  for(let i=0;i<72;i++){
    await page.clock.runFor(40);
    const uri=await page.evaluate(()=>document.querySelector("section canvas").toDataURL());
    frames.push(Buffer.from(uri.split(',')[1],'base64'));
  }
  await sheet('orb',frames,128,128,9);
  const lights=[],small=[];
  for(let i=0;i<16;i++){
    await page.evaluate(v=>window.volume=v,i/15);
    await page.clock.runFor(200);
    const snap=await page.screenshot({clip:{x:0,y:0,width:864,height:218}});
    lights.push(await sharp(snap).extract({left:0,top:0,width:1728,height:332}).resize(648,125).png().toBuffer());
    small.push(await sharp(snap).extract({left:0,top:332,width:388,height:104}).png().toBuffer());
  }
  await sheet('glow',lights,648,125,2);await sheet('pill',small,388,104,4);
 }finally{await browser.close()}
})().catch(e=>{console.error(e);process.exitCode=1});
