import {StateField,StateEffect} from '@codemirror/state'
import {EditorView,WidgetType,Decoration as D} from '@codemirror/view'
import {invertedEffects} from '@codemirror/commands'

export function install(app){
 const {$,action,item}=app,V=()=>app.view,doc=()=>V().state.doc,sel=()=>V().state.selection.main
 const menu=$('aside'),dialog=$('dialog'),area=$('textarea'),find=$('#find'),input=$('#find input'),toc=$('#toc'),tree=$('#tree')
 let heads=[],folds=[],matches=[],current=0,flash=null,locked=false,redraw,fade,active=-1
 const set=StateEffect.define(),paint=StateEffect.define()
 const marks=()=>V().state.field(field)
 function map(m,c,old){
  if(m.lost)return m
  let from=c.mapPos(m.from,1),to=c.mapPos(m.to,-1)
  if(from>=to){
   from=c.mapPos(m.from,-1);to=c.mapPos(m.to,1)
   let covered=false
   c.iterChangedRanges((a,b)=>{if(a<=m.from&&b>=m.to&&(a<m.from||b>m.to))covered=true})
   if(from>=to||covered)return {...m,from,to:from,lost:true,quote:old.sliceString(m.from,m.to)}
  }
  return {...m,from,to}
 }
 const field=StateField.define({create:()=>[],update(ms,t){
  for(let e of t.effects)if(e.is(set))return e.value
  if(!t.docChanged)return ms
  let next=ms.map(m=>map(m,t.changes,t.startState.doc))
  for(let e of t.effects)if(e.is(restore)){
   let saved=new Map(e.value.map(m=>[m.id,m]))
   next=next.map(m=>saved.has(m.id)?{...saved.get(m.id),note:m.note}:m)
  }
  return next
 }})
 // Restore affected positions without reverting later annotation edits.
 const restore=StateEffect.define()
 const positions=StateField.define({create:()=>D.none,update(d,t){
  for(let e of t.effects)if(e.is(paint))return e.value
  return d.map(t.changes)
 },provide:f=>EditorView.decorations.from(f)})
 const inverse=invertedEffects.of(t=>{
  if(!t.docChanged)return []
  let old=t.startState.field(field),after=t.state.field(field),back=t.changes.invertedDesc
  let delta=old.filter((m,i)=>{
   let r=map(after[i],back,t.newDoc)
   return r.from!==m.from||r.to!==m.to||r.lost!==m.lost
  })
  return delta.length?[restore.of(delta)]:[]
 })
 const extensions=[field,positions,inverse]
 function payload(copy){
  flush()
  return {file:app.cfg.path,meta:locked||(!copy&&!marks().length&&!folds.length&&!had)?null:
   JSON.stringify({schema:1,signature:signature(doc().toString()),marks:marks().map(m=>m.lost?m:{...m,quote:doc().sliceString(m.from,m.to),
    before:doc().sliceString(Math.max(0,m.from-40),m.from),after:doc().sliceString(m.to,m.to+40)}),folds})}
 }
 let had=false
 function load(raw){
  clearTimeout(redraw);redraw=null;find.hidden=menu.hidden=true;input.value='';matches.length=0;flash=null
  folds=[];heads=[];locked=false;had=raw!=null
  let ms=[]
  try{
   if(had){
    let obj=JSON.parse(raw),s=doc().toString(),ids=new Set(),same=obj.signature===signature(s)
    if(typeof obj.signature!=='string'||!/^\d+-\d+$/.test(obj.signature)||obj.schema!==1||!Array.isArray(obj.marks)||!Array.isArray(obj.folds)||!obj.folds.every(Number.isSafeInteger))throw Error()
    ms=obj.marks.map(m=>{
     if(typeof m.id!=='string'||ids.has(m.id)||typeof m.note!=='string'||typeof m.quote!=='string'||!m.quote||
      !Number.isSafeInteger(m.from)||!Number.isSafeInteger(m.to)||m.from<0||m.to<m.from||typeof m.lost!=='boolean')throw Error()
     ids.add(m.id)
     if(m.lost)return m
     if(typeof m.before!=='string'||typeof m.after!=='string'||m.to-m.from!==m.quote.length)throw Error()
     if(same){
      if(s.slice(m.from,m.to)!==m.quote)throw Error()
      return m
     }
     let a=s.indexOf(m.quote),pos=-1,count=0
     while(a>=0){
      let b=a+m.quote.length
      if(s.slice(Math.max(0,a-m.before.length),a)===m.before&&s.slice(b,b+m.after.length)===m.after){count++;pos=a}
      a=s.indexOf(m.quote,a+1)
     }
     if(count!==1){
      let first=s.indexOf(m.quote)
      if(first<0||s.indexOf(m.quote,first+1)>=0||
        !(m.before&&s.slice(0,first).endsWith(m.before.slice(-10))||m.after&&s.startsWith(m.after.slice(0,10),first+m.quote.length)))return {...m,lost:true}
      pos=first
     }
     return {...m,from:pos,to:pos+m.quote.length}
    })
    folds=obj.folds.filter(p=>p>=0&&p<s.length)
   }
  }catch{locked=true}
  $('#warning').hidden=!locked
  V().dispatch({effects:set.of(ms)})
  scan()
 }
 function signature(s){
  let n=2166136261
  for(let i=0;i<s.length;i++)n=Math.imul(n^s.charCodeAt(i),16777619)
  return s.length+'-'+(n>>>0)
 }
 let rescan=false
 function scan(){
  rescan=false
  let stack=[],fence='',math='',root={count:0},closed=new Set(heads.filter(h=>h.closed).map(h=>h.from))
  heads=[]
  let p=0
  for(let line of doc().iterLines()){
   let from=p;p+=line.length+1
   if(fence){if(line.trim().startsWith(fence))fence='';continue}
   let code=/^ {0,3}(`{3,}|~{3,})/.exec(line)
   if(!math&&code){fence=code[1];continue}
   let m=!math&&/^(#{1,6}) (.*)$/.exec(line)
   for(let x of line.matchAll(/\\[\\$\[\]]|\$\$/g)){
    if(math===x[0])math=''
    else if(!math)math=x[0]==='\\['?'\\]':x[0]==='$$'?'$$':''
   }
   if(!m)continue
   let level=m[1].length
   while(stack.length&&stack.at(-1).level>=level)stack.pop().end=from-1
   let parent=stack.at(-1),base=parent||root,title=m[2].trim()||'（空标题）'
   let num=(parent?parent.num+'.':'')+(++base.count)
   let h={from,to:p-1,end:doc().length,level,title,parent,num,count:0,depth:stack.length,closed:closed.has(from)}
   stack.push(h);heads.push(h)
  }
  let valid=new Set(heads.filter(h=>h.to<h.end).map(h=>h.from))
  folds=folds.filter(p=>valid.has(p))
  buildTree()
 }
 const prefix=h=>app.cfg.numbering&&!/^(?:\d+(?:\.\d+)*[、.）)\s]|第.+?[章节篇])/.test(h.title)?h.num+' ':''
 let collapsed=[]
 function hidden(p){
  let a=0,b=collapsed.length
  while(a<b){let m=(a+b)>>1;if(collapsed[m].to<p)a=m+1;else b=m}
  return a>0&&p<=collapsed[a-1].end
 }
 function intersects(a,b){
  let l=0,r=matches.length
  while(l<r){let m=(l+r)>>1;if(matches[m].to<=a)l=m+1;else r=m}
  return l<matches.length&&matches[l].from<b
 }
 class Label extends WidgetType{
  constructor(text,h){super();this.text=text;this.h=h}
  eq(o){return o.text===this.text&&o.h===this.h}
  toDOM(){
   let n=document.createElement('span');n.textContent=this.text
   if(this.h){n.className='triangle';n.onmousedown=e=>{e.preventDefault();toggle(this.h)}}
   else n.className='number'
   return n
  }
 }
 function draw(){
  if(redraw){flush();return}
  collapsed=[]
  let ds=[],cursor=sel().head,end=-1,foldSet=new Set(folds)
  for(let h of heads){
   h.fold=foldSet.has(h.from)
   if(h.from<=end)continue
   ds.push(D.line({class:'heading h'+h.level}).range(h.from))
   if(h.to<h.end)ds.push(D.widget({widget:new Label(h.fold?'▸':'▾',h),side:-2}).range(h.from))
   if(prefix(h))ds.push(D.widget({widget:new Label(prefix(h)),side:-1}).range(h.from))
   if((cursor<h.from||cursor>h.to)&&!intersects(h.from,h.from+h.level+1))
    ds.push(D.replace({}).range(h.from,h.from+h.level+1))
   if(h.fold){collapsed.push(h);end=h.end;ds.push(D.replace({block:false}).range(h.to,end))}
  }
  function mark(m,cls,title=''){
   if(!m.lost&&m.to>m.from&&m.to<=doc().length)ds.push(D.mark({class:cls,attributes:title?{title}:{}}).range(m.from,m.to))
  }
  for(let m of marks())mark(m,'yellow',m.note)
  matches.forEach((m,i)=>mark(m,i===current?'hit chosen':'hit'))
  if(flash)mark(flash,'flash')
  V().dispatch({effects:paint.of(D.set(ds,true))})
 }
 function fold(next){
  folds=next
  let nextSet=new Set(next)
  let target=heads.find(h=>nextSet.has(h.from)&&sel().head>h.to&&sel().head<=h.end)
  V().dispatch({effects:app.clear(),selection:target?{anchor:target.to}:undefined})
  draw();app.schedule(10);changed()
 }
 function changed(){if(!locked){had=true;app.change()}}
 function toggle(h){if(redraw){flush();return}fold(h.fold?folds.filter(x=>x!==h.from):[...folds,h.from])}
 function jump(from,to=from,focus=true){
  let open=new Set(heads.filter(h=>from<=h.end&&to>h.to).map(h=>h.from))
  let next=folds.filter(p=>!open.has(p))
  if(next.length!==folds.length)fold(next)
  V().dispatch({selection:{anchor:from},effects:app.clear()})
  draw()
  V().dispatch({effects:EditorView.scrollIntoView(from,{y:'center'})})
  if(focus)V().focus()
  app.schedule(20)
 }


 function search(reset=false){
  matches.length=0
  if(!find.hidden&&input.value){
   let re=new RegExp(input.value.replaceAll('↵','\n').replace(/[.*+?^{}$()|[\]\\]/g,'\\$&'),'gi')
   for(let m of doc().toString().matchAll(re))matches.push({from:m.index,to:m.index+m[0].length})
  }
  if(reset||current>=matches.length)current=0
  count()
 }
 function count(){$('output').textContent=(matches.length?current+1:0)+'/'+matches.length}
 function step(n){
  flush()
  if(matches.length){
   current=(current+n+matches.length)%matches.length;count()
   let r=matches[current];jump(r.from,r.to,false)
  }else draw()
  input.focus()
 }
 input.oninput=()=>{search(true);step(0)}
 function openFind(){
  menu.hidden=true;find.hidden=false
  if(!sel().empty)input.value=doc().sliceString(sel().from,sel().to).replaceAll('\n','↵')
  input.select();input.oninput()
 }
 function closeFind(){find.hidden=true;search();draw();V().focus();app.schedule(1)}
 ;[()=>step(-1),()=>step(1),closeFind].forEach((fn,i)=>find.querySelectorAll('button')[i].onclick=fn)
 let commit
 function edit(m){
  if(locked){$('#warning').hidden=false;return}
  if(app.busy)return
  menu.hidden=true
  $('dialog div').textContent=m.note==null?'添加标记':'编辑注释'
  area.value=m.note||'';dialog.showModal();area.focus()
  commit=()=>{
   let next=marks().filter(x=>x.id!==m.id)
   next.push({...m,note:area.value})
   dialog.close();saveMarks(next);V().focus()
  }
 }
 function saveMarks(next){
  V().dispatch({effects:[set.of(next),app.clear()]});changed();draw();app.schedule(1)
 }
 $('footer button').onclick=()=>dialog.close()
 $('footer button:last-child').onclick=()=>commit()
 function add(){
  let {from,to}=sel()
  if(from===to)({from,to}=doc().lineAt(from))
  if(from===to)return
  edit(marks().find(m=>!m.lost&&m.from===from&&m.to===to)||{id:crypto.randomUUID(),from,to,lost:false})
 }
 function remove(m){
  if(confirm('删除这条标记及注释？正文将保留。'))saveMarks(marks().filter(x=>x.id!==m.id))
 }
 function chapter(p){
  for(let i=heads.length-1;i>=0;i--)if(heads[i].from<=p)return heads[i]
 }
 function list(){
  flush()
  if(!menu.hidden&&menu.dataset.id==='list'){menu.hidden=true;return}
  menu.dataset.id='list';menu.replaceChildren()
  item('标记表 · '+marks().length+' 条　　　 ×',()=>{})
  for(let m of [...marks()].sort((a,b)=>a.lost-b.lost||a.from-b.from||a.to-b.to)){
   let text=m.lost?m.quote:doc().sliceString(m.from,m.to)
   let label=m.lost?'已失去定位':'第 '+doc().lineAt(m.from).number+' 行 '+(chapter(m.from)?.title||'')
   item(label+'\n'+text.slice(0,80)+(text.length>80?'…':'')+'\n'+m.note,()=>{
    if(m.lost)return
    flash=m;jump(m.from,m.to);clearTimeout(fade);fade=setTimeout(()=>{flash=null;draw()},1100)
   },'entry')
   item('编辑',()=>edit(m),'mini');item('删除',()=>remove(m),'mini')
  }
  menu.hidden=false
 }
 $('#warning').onclick=()=>$('#warning').hidden=true
 $('#mark').onclick=add;$('#list').onclick=list
 $('main').oncontextmenu=e=>{
  e.preventDefault();menu.replaceChildren();menu.dataset.id='context'
  item('添加标记　Ctrl+H',add)
  let p=V().posAtCoords({x:e.clientX,y:e.clientY})
  for(let m of marks())if(!m.lost&&p>=m.from&&p<=m.to){
   item('编辑注释 '+m.note.slice(0,20),()=>edit(m));item('删除标记',()=>remove(m))
  }
  for(let [name,cmd] of [['复制','copy'],['剪切','cut'],['粘贴','paste'],['全选','selectAll']])
   item(name,async()=>{
    V().focus()
    if(cmd==='paste'){
     let state=V().state
     try{let s=await navigator.clipboard.readText();if(s&&V().state===state&&!app.busy)V().dispatch(state.replaceSelection(s))}catch{alert('请按 Ctrl+V 粘贴')}
    }else document.execCommand(cmd)
   })
  menu.hidden=false
 }
 function button(row,label,fn){
  let b=document.createElement('button');b.textContent=label;b.onclick=fn;row.append(b);return b
 }
 function buildTree(){
  tree.replaceChildren();active=-1
  if(toc.hidden)return
  for(let h of heads){
   h.omit=h.parent&&(h.parent.closed||h.parent.omit)
   if(h.omit)continue
   let row=document.createElement('div');row.style.paddingLeft=h.depth*10+'px'
   button(row,h.count?h.closed?'▸':'▾':' ',()=>{h.closed=!h.closed;buildTree()})
   let title=prefix(h)+h.title
   h.node=button(row,title,()=>{
    if(!app.cfg.docked)toc.hidden=true
    jump(h.from,h.to);highlight(h)
   })
   h.node.title=title;tree.append(row)
  }
  if(!heads.length)tree.textContent='输入 # 和空格创建标题'
  requestAnimationFrame(sync)
 }
 function highlight(h){
  while(h?.omit)h=h.parent
  if(active===h)return
  active?.node?.classList.remove('on');active=h;h?.node?.classList.add('on')
 }
 function sync(){
  if(toc.hidden)return
  let r=V().scrollDOM.getBoundingClientRect()
  highlight(chapter(V().posAtCoords({x:r.left+12,y:r.top+12},false)))
 }
 let width=168,queued=false
 $('main').addEventListener('scroll',()=>{
  if(!queued&&!toc.hidden){queued=true;requestAnimationFrame(()=>{queued=false;sync()})}
 },true)
 function settings(){
  width=app.cfg.sidebar||168;toc.style.width=width+'px'
  toc.classList.toggle('dock',app.cfg.docked)
  $('.tools button').classList.toggle('on',app.cfg.docked)
  if(app.cfg.docked)toc.hidden=false
  buildTree();draw()
 }
 function closeTree(){toc.hidden=true;if(app.cfg.docked)action('dock',{index:0})}
 function outline(){
  menu.hidden=true
  if(!toc.hidden)return closeTree()
  toc.hidden=false;buildTree()
 }
 $('#outline').onclick=outline
 ;[()=>action('dock',{index:app.cfg.docked?0:width}),()=>fold([]),()=>fold(heads.filter(h=>h.end>h.to).map(h=>h.from)),closeTree]
 .forEach((fn,i)=>$('.tools').children[i].onclick=fn)
 const grip=$('#grip')
 grip.onpointerdown=e=>grip.setPointerCapture(e.pointerId)
 grip.onpointermove=e=>{
  if(grip.hasPointerCapture(e.pointerId)){
   width=Math.max(112,Math.min(innerWidth-40,e.clientX));toc.style.width=width+'px'
  }
 }
 grip.onpointerup=()=>action('width',{index:width})
 document.addEventListener('mousedown',e=>{
  if(!app.cfg.docked&&!e.target.closest('#toc,#outline'))toc.hidden=true
 })
 function heading(n){
  let changes=[]
  for(let i=doc().lineAt(sel().from).number;i<=doc().lineAt(Math.max(sel().from,sel().to-1)).number;i++){
   let l=doc().line(i),size=/^#{1,6} /.exec(l.text)?.[0].length||0
   changes.push({from:l.from,to:l.from+size,insert:n?'#'.repeat(n)+' ':''})
  }
  V().dispatch({changes})
 }
 document.addEventListener('keydown',e=>{
  if(app.busy||e.isComposing)return
  let cmd
  if(dialog.open){
   if(e.ctrlKey&&e.key==='Enter')cmd=commit
   else return
  }else if(e.key==='Escape'&&!menu.hidden)cmd=()=>menu.hidden=true
  else if(e.key==='Escape'&&!find.hidden)cmd=closeFind
  else if(e.target===input&&e.key==='Enter')cmd=()=>step(e.shiftKey?-1:1)
  else if(e.ctrlKey&&!e.altKey){
   if(e.code==='KeyF'&&!e.shiftKey)cmd=openFind
   if(e.code==='KeyH')cmd=e.shiftKey?list:add
   if(e.code==='KeyO'&&e.shiftKey)cmd=outline
   if(/^Digit[0-6]$/.test(e.code)&&!e.shiftKey&&V().hasFocus)cmd=()=>heading(+e.key)
  }
  if(cmd){e.preventDefault();e.stopImmediatePropagation();flush();cmd()}
 },true)
 function flush(){
  if(redraw){clearTimeout(redraw);redraw=null;if(rescan)scan();search();draw()}
 }
 function update(u){
  if(u.docChanged){
   menu.hidden=true
   flash=null
   // Ordinary text edits only shift section boundaries. Reparse structural changes after a pause.
   let before=u.startState.doc,after=u.state.doc
   if(!rescan)u.changes.iterChangedRanges((a,b,c,d)=>{
    let l=before.lineAt(a),r=after.lineAt(c)
    if(b>l.to||d>r.to||/^[#]|[~\x60$\\]/.test(l.text)||/^[#]|[~\x60$\\]/.test(r.text))rescan=true
   })
   if(!rescan)for(let h of heads){
    h.from=u.changes.mapPos(h.from,1)
    h.to=u.changes.mapPos(h.to,1)
    h.end=u.changes.mapPos(h.end,1)
   }
   folds=folds.map(p=>u.changes.mapPos(p,1))
   clearTimeout(redraw);redraw=setTimeout(flush,95)
  }else if(u.selectionSet&&!redraw){
   let before=u.startState.selection.main.head,after=u.state.selection.main.head
   if(hidden(after)){
    queueMicrotask(()=>{if(!redraw&&hidden(after))jump(after)})
    return
   }
   if(heads.some(h=>(before>=h.from&&before<=h.to)!==(after>=h.from&&after<=h.to)))queueMicrotask(()=>{if(!redraw)draw()})
  }
 }
 return {extensions,load,update,payload,intersects,hidden,marks,settings}
}
