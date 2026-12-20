import {EditorState,StateField,StateEffect,Prec} from '@codemirror/state'
import {EditorView,Decoration,WidgetType,keymap} from '@codemirror/view'
import {redo,defaultKeymap,history,historyKeymap,isolateHistory} from '@codemirror/commands'
import {autocompletion,acceptCompletion,closeCompletion,completionStatus,snippet,nextSnippetField,prevSnippetField} from '@codemirror/autocomplete'
const $=s=>document.querySelector(s), menu=$('aside'), host=window.chrome.webview
let view, cfg={}, busy=false, timer, paint, version=0,dirty=false, loading=false,cache=new Map()
const send=(action,extra={})=>host.postMessage({action,...extra})
function ranges(s,check=false){
 let out=[],start=-1,close='',block=false
 const re=/\\[\\$()[\]]|\$\$?|\n/g
 for(let m of s.matchAll(re)){
  let t=m[0],i=m.index
  if(t==='\n'){if(!block)start=-1;continue}
  if(t===close&&start>=0){
   out.push({from:start,to:i+t.length,block,body:s.slice(start+close.length,i)})
   start=-1;continue
  }
  if(start<0&&['$','$$','\\(','\\['].includes(t)){
   start=i;close=t==='\\('? '\\)':t==='\\['?'\\]':t;block=t==='$$'||t==='\\['
  }
 }
 return check?start>=0:out
}
function inside(pos){
 let a=view.state.doc.lineAt(Math.max(0,pos-8192)).from
 let s=view.state.sliceDoc(a,pos)
 return ranges(s,true)
}
const refresh=StateEffect.define()
const formulas=StateField.define({
 create:()=>Decoration.none,
 update(d,tr){
  for(let e of tr.effects)if(e.is(refresh))return e.value
  if(!cfg.render)return Decoration.none
  if(tr.docChanged){
   let changed=[]
   tr.changes.iterChangedRanges((a,b)=>changed.push([a,b]))
   d=d.update({filter:(a,b)=>!changed.some(([x,y])=>x<b&&y>a)}).map(tr.changes)
  }
  if(tr.selection||tr.docChanged)return d.update({filter:(a,b)=>!tr.state.selection.ranges.some(r=>r.head>a&&r.head<b)})
  return d
 },provide:f=>EditorView.decorations.from(f)
})
class MathBox extends WidgetType{
 constructor(html,block,title){super();this.title=title;this.html=html;this.block=block}
 eq(o){return o.title===this.title&&o.html===this.html&&o.block===this.block}
 toDOM(v){
  let n=document.createElement('span');n.className='eq'+(this.block?' block':'');n.innerHTML=this.html;if(this.title!=null){n.title=this.title;n.classList.add('yellow')}
  n.onmousedown=e=>{if(e.button)return;e.preventDefault();let a=v.posAtDOM(n);v.dispatch({selection:{anchor:a+(this.block?2:1)}});v.focus()}
  return n
 }
}
function schedule(ms=175){clearTimeout(paint);if(cfg.render)paint=setTimeout(render,ms)}
function render(){
 if(!cfg.render)return
 let {state,viewport}=view,doc=state.doc, a=doc.lineAt(Math.max(0,viewport.from-4096)).from
 let s=state.sliceDoc(a,Math.min(doc.length,viewport.to+4096)), ds=[]
 for(let r of ranges(s)){
  let l=a+r.from,h=a+r.to
  if(hidden(l)||intersects(l,h)||h<viewport.from||l>viewport.to||!r.body.trim()||r.body.length>3000||state.selection.ranges.some(x=>x.head>l&&x.head<h))continue
  if(!window.katex){
   if(!loading){loading=true;let css=document.createElement('link');css.rel='stylesheet';css.href='katex.min.css';document.head.append(css)
    let js=document.createElement('script');js.src='katex.min.js';js.onload=()=>schedule(1);document.head.append(js)}
   return
  }
  let k=String(r.block)+r.body
  if(!cache.has(k)){
   let html=''
   try{html=katex.renderToString(r.body,{displayMode:r.block,throwOnError:true,trust:false,maxExpand:300,maxSize:12,output:'html',strict:'ignore'})}catch{}
   if(html.length>160000)html=''
   if(cache.size>=80)cache.delete(cache.keys().next().value)
   cache.set(k,html)
  }
  let html=cache.get(k)
  if(html)ds.push(Decoration.replace({widget:new MathBox(html,r.block,marks().find(x=>!x.lost&&x.from<h&&x.to>l)?.note)}).range(l,h))
 }
 view.dispatch({effects:refresh.of(Decoration.set(ds))})
}
const groups={
 '希腊字母':'alpha beta gamma delta epsilon varepsilon zeta eta theta iota kappa lambda mu nu xi pi rho sigma tau upsilon phi varphi chi psi omega Gamma Delta Theta Lambda Xi Pi Sigma Phi Psi Omega',
 '逻辑与集合':'forall exists neg land lor oplus bot top in notin subset subseteq supset supseteq cup cap emptyset setminus',
 '关系与箭头':'leq geq neq approx equiv sim propto perp parallel to rightarrow leftarrow leftrightarrow Rightarrow Leftarrow Leftrightarrow mapsto uparrow downarrow',
 '运算':'infty pm times div cdot partial nabla sum prod int oint sqrt ldots cdots star circ'
}
const chars=['αβγδϵεζηθικλμνξπρστυϕφχψωΓΔΘΛΞΠΣΦΨΩ','∀∃¬∧∨⊕⊥⊤∈∉⊂⊆⊃⊇∪∩∅∖','≤≥≠≈≡∼∝⊥∥→→←↔⇒⇐⇔↦↑↓','∞±×÷⋅∂∇∑∏∫∮√…⋯⋆∘']
const symbols={}
Object.values(groups).forEach((g,i)=>g.split(' ').forEach((x,j)=>symbols[x]=chars[i][j]))
const templates={frac:['分式','frac{@}{@}'],floor:['向下取整','left\\lfloor @ \\right\\rfloor'],frac12:['二分之一','frac{1}{2}'],sqrt:['根式','sqrt{@}'],lim:['极限','lim_{@}'],log:['对数','log_{@}']}
for(let x of ['sum','prod','int','oint','iint'])templates[x]=['上下限',x+'_{@}^{@}']
for(let x of ['vec','hat','bar','overline','underline','text','mathbf','mathbb','binom','boxed'])templates[x]=['填空',x+'{@}'+(x==='binom'?'{@}':'')]
for(let x of ['matrix','pmatrix','bmatrix','cases','aligned'])templates[x]=['两行两列','begin{'+x+'}@ & @ \\\\ @ & @\\end{'+x+'}']
const names=[...new Set([...Object.keys(templates),...Object.keys(symbols),...'sin cos tan ln exp min max det mod infinity implies iff'.split(' ')])].filter(x=>x!=='infinity')
function token(state){
 let p=state.selection.main.head,s=state.sliceDoc(Math.max(0,p-80),p),m=s.match(/([/\\])([A-Za-z]+\d*)$/)
 if(!m)return null
 let from=p-m[0].length
 if(!inside(from)&&/[a-zA-Z0-9_:/\\.\-]$/.test(s.slice(0,m.index)))return null
 return {from,p,name:m[2]}
}
function insert(name,from,p){
 let wrap=!inside(from),i=0
 let body='\\'+(templates[name]?.[1]||name).replaceAll('@',()=> '#{'+(++i)+'}')
 let tpl=(wrap?'$'+body+'$':body)+'#{0}'
 view.dispatch({annotations:isolateHistory.of('after')})
 snippet(tpl)(view,null,from,p)
 view.focus()
}
function source(ctx){
 let t=token(ctx.state)
 if(!cfg.complete||!t)return null
 return {from:t.from,filter:false,options:names.filter(x=>x.startsWith(t.name)).map(x=>({label:'\\'+x,detail:templates[x]?.[0]||symbols[x]||'',apply:(v,c,a,b)=>insert(x,a,b)}))}
}
function tab(v){
 if(acceptCompletion(v))return true
 let t=cfg.complete&&token(v.state)
 if(t){let name=names.find(x=>x.startsWith(t.name));if(name){insert(name,t.from,t.p);return true}}
 return nextSnippetField(v)
}
function space(v){
 let t=cfg.convert&&token(v.state)
 if(!t||!Object.hasOwn(symbols,t.name)||inside(t.from)||v.state.sliceDoc(t.from,t.from+1)!=='\\')return false
 v.dispatch({changes:{from:t.from,to:t.p,insert:symbols[t.name]},selection:{anchor:t.from+1},annotations:isolateHistory.of('full'),userEvent:'input.complete'});return true
}
function action(action,extra={}){
 if(busy||!cfg.path)return
 menu.hidden=true;clearTimeout(timer)
 busy=true;view.contentDOM.inert=true
 send(action,{...(dirty||pending||action==="as"?payload(action==="as"):{file:cfg.path}),...extra,version,text:dirty?view.state.doc.toString():null})
}
function save(){if((dirty||pending)&&!busy)send('save',{...payload(),version,text:dirty?view.state.doc.toString():null})}
function shortcut(key,cmd){return {key,run:()=>{action(cmd);return true}}}
import {install} from './features.js'
const {extensions,load,update,payload,intersects,hidden,marks,settings}=install({
 $,get view(){return view},get cfg(){return cfg},get busy(){return busy},action,item,schedule,
 clear:()=>refresh.of(Decoration.none),
 change(){pending=true;version++;clearTimeout(timer);timer=setTimeout(save,400)}
})
let pending=false
function create(text){
 return EditorState.create({doc:text,extensions:[extensions,history(),EditorView.lineWrapping,formulas,
 Prec.highest(keymap.of([{key:'Ctrl-Shift-z',run:redo},{key:'Tab',run:tab,shift:prevSnippetField},{key:'Space',run:space},
 {key:'Mod-s',run:()=>{action('manual');return true},shift:()=>{action('as');return true}},shortcut('Mod-Shift-s','as'),shortcut('Mod-o','open'),shortcut('Mod-n','new'),shortcut('Mod-m','fold'),shortcut('Mod-t','pin')])),
 autocompletion({override:[source],activateOnTypingDelay:50,interactionDelay:0,icons:false,maxRenderedOptions:12}),
 keymap.of([...defaultKeymap,...historyKeymap]),EditorView.updateListener.of(u=>{
 update(u);if(u.docChanged){dirty=true;version++;$('#status').textContent='待保存';clearTimeout(timer);timer=setTimeout(save,650)}
 if(u.docChanged||u.selectionSet||u.viewportChanged)schedule()
 })]})
}
view=new EditorView({state:create(''),parent:$('main')})
view.contentDOM.inert=true
host.addEventListener('message',({data:m})=>{
 if(m.ask){action('close');return}
 if(m.cfg){
  cfg=m.cfg;$('#pin').className=cfg.pin?'on':'';$('#files').textContent=cfg.name+' ▾';$('#files').title=cfg.path
  if(m.text!=null){version++;dirty=pending=false;view.setState(create(m.text));load(m.meta)}
  if(!cfg.render)view.dispatch({effects:refresh.of(Decoration.none)})
  settings();busy=false;view.contentDOM.inert=false;view.focus();schedule(10)
 }
 if(m.version===version&&!m.error)dirty=pending=false
 if(m.cancelled&&(dirty||pending)){clearTimeout(timer);timer=setTimeout(save,650)}
 if(m.cfg||m.version===version)$('#status').textContent=m.error?'未保存':dirty?'待保存':'已保存'
})
function item(label,fn,cls=''){
 let b=document.createElement('button');b.textContent=label;b.className=cls;b.onclick=()=>{menu.hidden=true;fn();if(!busy&&!$('dialog').open)view.focus()};menu.append(b)
}
function panel(id,fill){
 $('#'+id).onclick=()=>{if(!menu.hidden&&menu.dataset.id===id){menu.hidden=true;return}menu.dataset.id=id;menu.replaceChildren();fill();menu.hidden=false}
}
document.addEventListener('keydown',e=>{
 if(!$('dialog').open&&e.ctrlKey&&e.shiftKey&&e.code==='KeyS'){e.stopImmediatePropagation();e.preventDefault();action('as')}
},true)
document.onmousedown=e=>{if(!e.target.closest('aside,button'))menu.hidden=true}
document.addEventListener('keydown',e=>{if(e.key==='Escape')menu.hidden=true})
for(let id of ['new','open','fold','pin'])$('#'+id).onclick=()=>action(id)
panel('files',()=>{item('另存为…    Ctrl+Shift+S',()=>action('as'));cfg.recent.forEach((p,i)=>item(p,()=>action('recent',{index:i})))})
panel('options',()=>{
 for(let [k,n] of Object.entries({numbering:'标题自动编号',render:'公式自动渲染',complete:'斜杠命令补全',convert:'普通文本反斜杠 + 空格转符号'}))item((cfg[k]?'✓ ':'○ ')+n,()=>action(k))
 for(let i of [100,95,90,80,70])item((cfg.alpha===i?'✓ ':'')+'透明度 '+i+'%',()=>action('alpha',{index:i}))
 item('打开备份目录',()=>action('backup'))
})
panel('symbols',()=>{
 Object.entries(groups).forEach(([g,s],i)=>{
 let b=document.createElement('b');b.textContent=g;menu.append(b)
 s.split(' ').forEach(x=>item(symbols[x],()=>view.dispatch(view.state.replaceSelection(inside(view.state.selection.main.head)?'\\'+x+' ':symbols[x])),'sym'))
 })
 for(let c of '★☆✓✗※●◆')item(c,()=>view.dispatch(view.state.replaceSelection(c)),'sym')
})
send('ready')

