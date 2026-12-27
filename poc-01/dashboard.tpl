<!doctype html><html lang="th"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>CH Architecture | Purity benchmark</title>
<style>
*{box-sizing:border-box}body{margin:0;background:#f6f7fa;color:#172b41;font:16px/1.65 system-ui,sans-serif}main{max-width:1130px;padding:24px;margin:auto}h1{font-size:clamp(25px,4vw,39px);line-height:1.2;letter-spacing:-.03em;margin:12px 0}h2{font-size:21px;margin:28px 0 8px}p{margin:6px 0 15px}small,.hint{color:#50637a;font-size:14px}header{border-bottom:1px solid #cdd7df;padding-bottom:8px}strong{color:#125e70}label{display:inline-flex;align-items:center;gap:8px;flex-wrap:wrap}select,input,button{font:inherit;color:inherit;border:1px solid #bcc8d4;border-radius:7px;background:white;padding:6px 9px;max-width:100%}button{cursor:pointer}button:hover{background:#e9f5f6}.bar{display:flex;gap:12px;flex-wrap:wrap;align-items:center;margin:16px 0}.wrap{background:white;border:1px solid #dce2eb;border-radius:10px;overflow:auto}table{width:100%;border-collapse:collapse;text-align:left;white-space:nowrap;font-size:14px}td,th{padding:10px 14px;border-bottom:1px solid #ebeff4}th{background:#e9eef5;color:#344c63}b{font-weight:650}.block{color:#ab3324}.review{color:#885600}.silent{color:#3a5b6e}.good{color:#026455}.track{display:flex;height:7px;margin-top:6px;background:#dae3ec;overflow:hidden;border-radius:6px}.track i{background:#176e80}.track em{background:#e4ad48}pre{white-space:pre-wrap;overflow-wrap:anywhere;color:#f4f7fb;background:#142a40;border-radius:8px;padding:15px;font-size:14px}details{margin:12px 0}summary{cursor:pointer;color:#125e70}.detail td{white-space:normal;max-width:70vw;overflow-wrap:anywhere} .grid{max-height:64vh}thead th{position:sticky;top:0;z-index:1}code{font-size:14px}#message{font-weight:550} @media(max-width:580px){main{padding:13px}td,th{padding:8px}body{font-size:15px}}
</style><main>
<header><strong>CH.ARCHITECTURE　/　FC012</strong><h1>วัดผลการตรวจ Side Effects ใน C#</h1>
<p>โค้ดชุดเดียวกัน · .NET SDK 10.0.100 · Roslyn จาก SDK · ซอร์สที่ปรับเฉพาะการ build</p></header>
<div class="bar"><label>กลุ่มทดสอบ <select id="suite"><option value="main">ชุดหลัก · 72</option><option value="original">ชุดเดิม · 22</option><option value="extra">เพิ่มใหม่ · 50</option><option value="unmarked">ไม่มี Attribute · 4</option><option value="all">ทั้งหมด · 76</option></select></label><label><input id="strict" type="checkbox">จำลองให้ทุก Review เป็น Block</label></div>
<div class="wrap"><table><thead><tr><th>Analyzer</th><th>Effect · บล็อก / ส่งตรวจ / หลุด</th><th>Pure · บล็อก / ส่งตรวจ / ผ่าน</th><th>Opaque · เงียบ</th><th>Gate</th></tr></thead><tbody id="summary"></tbody></table></div>
<p class="hint">แถบสีเขียวเข้มแสดงสัดส่วนที่บล็อก สีเหลืองคือส่งตรวจ สีเทาคือไม่มีรายงาน สำหรับ Pure ยิ่งบล็อกน้อยยิ่งดี · Gate ใช้เกณฑ์ใน YAML กับกลุ่มที่เลือก เฉพาะชุดหลักใช้ตัดสินจริง</p>
<p id="message"></p>
<details><summary>วิธีอ่านผลและ architecture.yaml</summary><p>Effect รวมการอ่านสภาพแวดล้อมและพฤติกรรมไม่คงที่ Pure ประเมินจากผลที่สังเกตได้เมื่อ input คงที่ รวมการแก้ข้อมูลที่สร้างภายในและคืนค่าใหม่ Opaque ไม่รู้พฤติกรรมขณะรัน ส่วน Policy เป็นข้อห้ามเฉพาะสถาปัตยกรรม สองกลุ่มหลังไม่ใช้คิดผลบวกหรือลบลวง</p><p>นับต่อไฟล์ ให้ Block มาก่อน Review ไม่มีรายงานไม่ได้รับประกันความบริสุทธิ์ การจำลองโหมดเข้มเปลี่ยนการตัดสินหลังวิเคราะห์เท่านั้น ทั้งสองโครงการภายนอกใช้ค่าเริ่มต้น ใส่ attribute บนจุดเข้าของเคส ส่วน CH สแกนทั้ง assembly ดังนั้นการตรวจพบอาจเกิดใน helper ได้</p><pre id="spec"></pre></details>
<h2>ดูโค้ดและคำวินิจฉัยรายเคส</h2>
<div class="bar"><input id="q" placeholder="ค้นหาชื่อเคสหรือโค้ด" aria-label="ค้นหา"><select id="filter" aria-label="แสดงผล"><option value="all">ทุกประเภท</option><option value="effect">Effect</option><option value="pure">Pure</option><option value="opaque">Opaque</option><option value="policy">Policy</option><option value="diff">ผลไม่ตรงกัน</option><option value="issue">หลุดหรือบล็อกผิดอย่างน้อยหนึ่งตัว</option></select><small id="count"></small></div>
<div class="wrap grid"><table><thead><tr><th>กดชื่อเคสเพื่อดูรายละเอียด</th><th>ประเภท</th><th>PurityAnalyzer</th><th>Purity.Analyzer</th><th>CH.Architecture</th></tr></thead><tbody id="matrix"></tbody></table></div>
<h2>เวลา Compile เฉพาะชุดที่ผ่านทุกตัว</h2><div class="wrap"><table><thead><tr><th>Analyzer</th><th>Median (ms)</th><th>Min</th><th>Max</th><th>เทียบ Baseline</th></tr></thead><tbody id="timings"></tbody></table></div>
<p class="hint">128 ไฟล์จาก 8 รูปแบบ ทำซ้ำรูปแบบละ 16 ครั้ง · 1 รอบอุ่นเครื่องและ 8 รอบสลับลำดับ · เรียก csc โปรเซสใหม่รวมเวลาเริ่มต้น ไม่รวม restore หรือ MSBuild ไม่ใช่เวลาบิลด์ระบบจริง</p>
</main><script>
const D=/*PAYLOAD*/;
const el=id=>document.getElementById(id), tools=Object.keys(D.labels), cases=Object.keys(D.cases);
function state(t,k){let s=D.states[t][k];return el('strict').checked&&s==='review'?'block':s}
function detail(k,btn){
 const row=btn.closest('tr');if(row.nextElementSibling?.classList.contains('detail')){row.nextElementSibling.remove();btn.setAttribute('aria-expanded','false');return}
 btn.setAttribute('aria-expanded','true');const tr=document.createElement('tr');tr.className='detail';const td=tr.insertCell();td.colSpan=5;const pre=document.createElement('pre');pre.textContent=D.cases[k].source;td.append(pre);
 for(const t of tools){const b=document.createElement('b');b.textContent=D.labels[t];td.append(b);const p=document.createElement('p');p.textContent=D.raw[t][k].map(x=>x.id+' ['+x.line+','+x.column+'] '+x.message).join(' • ')||'ไม่มีรายงาน';td.append(p)}
 row.after(tr)
}
function render(){
 const s=el('suite').value,p=D.policy.policy,keys=cases.filter(k=>s==='all'||(s==='main'?D.cases[k].suite!=='unmarked':D.cases[k].suite===s));
 el('summary').innerHTML=tools.map(t=>{
 const totals=kind=>['block','review','silent'].map(a=>keys.filter(k=>D.cases[k].truth===kind&&state(t,k)===a).length);
 let e=totals('effect'),u=totals('pure'),o=totals('opaque'),ok=e[2]<=p.max_silent_misses&&u[0]<=p.max_pure_blocks&&(!p.require_opaque_review||!o[2]);
 const sum=x=>x.reduce((a,b)=>a+b,0),bar=x=>x.join(' / ')+'<div class="track"><i style="width:'+100*x[0]/(sum(x)||1)+'%"></i><em style="width:'+100*x[1]/(sum(x)||1)+'%"></em></div>';
 return '<tr><td><b>'+D.labels[t]+'</b></td><td>'+bar(e)+'</td><td>'+bar(u)+'</td><td>'+o[2]+' / '+sum(o)+'</td><td class="'+(ok?'good':'block')+'">'+(ok?'PASS':'FAIL')+'</td></tr>'}).join('');
 el('message').textContent='CH.Architecture มี '+keys.filter(k=>state('CH',k)==='review').length+' เคสที่ต้องรีวิว จาก '+keys.length+' เคสในกลุ่มนี้';
 const f=el('filter').value,q=el('q').value.toLowerCase(),rows=keys.filter(k=>{let a=tools.map(t=>state(t,k)),v=D.cases[k];return (k+' '+v.source).toLowerCase().includes(q)&&(f==='all'||f===v.truth||f==='diff'&&new Set(a).size>1||f==='issue'&&(v.truth==='effect'&&a.includes('silent')||v.truth==='pure'&&a.includes('block')))});
 el('count').textContent=rows.length+' เคส';el('matrix').replaceChildren();
 for(const k of rows){let r=el('matrix').insertRow(),b=document.createElement('button');b.textContent=k;b.onclick=()=>detail(k,b);b.setAttribute('aria-expanded','false');r.insertCell().append(b);const kind=D.cases[k].truth;r.insertCell().textContent=kind;
 for(const t of tools){let td=r.insertCell(),a=state(t,k);td.className=(a==='silent'&&kind==='effect')?'block':a;td.textContent=a==='silent'?(kind==='effect'?'หลุด':'เงียบ'):a==='review'?'ส่งตรวจ':'บล็อก';}}
}
el('spec').textContent=JSON.stringify(D.policy,null,2);for(const v of D.times){let row=el('timings').insertRow();v.forEach((a,i)=>row.insertCell().textContent=i===4?(a>0?'+':'')+a+'%':a)}
for(const id of ['suite','filter','strict','q'])el(id).oninput=render;render()
</script></html>
