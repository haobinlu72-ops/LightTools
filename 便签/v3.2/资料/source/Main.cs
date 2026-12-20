using System;
using System.Drawing;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Linq;
using System.Web.Script.Serialization;
using System.Diagnostics;
[assembly:System.Reflection.AssemblyVersion("3.2.0.0")]
class Config {
 public string current_file,geometry,backup;
 public List<string> recent_files=new List<string>();
 public bool always_on_top=true,render=true,complete=true,convert=true;
 public bool numbering,docked;
 public int sidebar=168,extraWidth,leftShift;
 public double opacity=1;
}
class Msg{public string meta{get;set;} public string file{get;set;} public string action{get;set;} public string text{get;set;} public int index{get;set;} public int version{get;set;}}
class Pad:Form{
 static string dir=AppDomain.CurrentDomain.BaseDirectory, pref=Path.Combine(dir,"preferences-v3.json");
 JavaScriptSerializer json=new JavaScriptSerializer{MaxJsonLength=Int32.MaxValue};
 WebView2 web=new WebView2{Dock=DockStyle.Fill,AllowExternalDrop=false};
 Config cfg;
 Note note;
 bool done,ready;
 Form tab;
 string lastError="";
 [STAThread] static void Main(){
  Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
  using(var mutex=new System.Threading.Mutex(true,@"Local\SuiNoteV3_7DAD",out bool first)){
   if(!first){MessageBox.Show("随手记已启动，请查看任务栏或右侧折叠标签。");return;}
   try{var p=new Pad();if(p.Setup())Application.Run(p);}
   catch(Exception ex){MessageBox.Show(ex.Message,"随手记启动失败");}
  }
 }
 bool Setup(){
  Text="随手记";StartPosition=FormStartPosition.Manual;MinimumSize=new Size(310,195);
  var work=Screen.PrimaryScreen.WorkingArea;Bounds=new Rectangle(work.Right-420,work.Top+100,360,245);
  if(File.Exists(pref))cfg=json.Deserialize<Config>(File.ReadAllText(pref));
  else{
   string root=dir;
   if(!File.Exists(Path.Combine(dir,"settings.json"))){
    var r=MessageBox.Show("是否接入旧版笔记？\n\n是：请选择含 floating_notes.py 和 settings.json 的旧版文件夹。先备份，随后继续编辑原 TXT。\n否：使用全新笔记目录。\n取消：退出。","随手记 · 首次启动",MessageBoxButtons.YesNoCancel);
    if(r==DialogResult.Cancel)return false;
    if(r==DialogResult.Yes){
     using(var d=new FolderBrowserDialog{Description="选择旧版随手记的程序文件夹（不是里面的笔记子目录）",ShowNewFolderButton=false}){
      if(d.ShowDialog()!=DialogResult.OK)return false;
      root=d.SelectedPath;
      if(!File.Exists(Path.Combine(root,"settings.json"))&&!File.Exists(Path.Combine(root,"随手记.txt"))&&!Directory.Exists(Path.Combine(root,"笔记")))throw new Exception("没有发现旧版数据，请重新启动并选择旧版程序文件夹。");
     }
    }
   }
   string old=Path.Combine(root,"settings.json"),legacy=Path.Combine(root,"随手记.txt"),notes=Path.Combine(root,"笔记");
   cfg=File.Exists(old)?json.Deserialize<Config>(File.ReadAllText(old)):new Config();
   cfg.backup=Path.Combine(dir,"备份",DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
   Directory.CreateDirectory(cfg.backup);
   Note.Backup(old,cfg.backup);Note.Backup(legacy,cfg.backup);
   if(cfg.backup.StartsWith(notes+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new IOException("请把 v3 放在旧版笔记目录外。");
   Note.Tree(notes,cfg.backup);
   if(File.Exists(old)||File.Exists(legacy))foreach(var f in Directory.GetFiles(root,"*.txt"))Note.Backup(f,cfg.backup);
   cfg.recent_files=cfg.recent_files.Prepend(cfg.current_file).Concat(new[]{legacy,Path.Combine(notes,"随手记.txt")})
    .Where(x=>!string.IsNullOrWhiteSpace(x)&&x.EndsWith(".txt",StringComparison.OrdinalIgnoreCase))
    .Select(x=>Path.GetFullPath(Path.Combine(root,x))).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
   foreach(var x in cfg.recent_files)Note.Backup(x,cfg.backup);
   cfg.current_file=cfg.recent_files.FirstOrDefault(File.Exists);
   cfg.recent_files=cfg.recent_files.Where(File.Exists).ToList();
  }
  var m=Regex.Match(cfg.geometry??"",@"^(\d+)x(\d+)([+-]\d+)([+-]\d+)$");
  if(m.Success){
   var a=m.Groups.Cast<Group>().Skip(1).Select(g=>int.Parse(g.Value)).ToArray();
   Rectangle box=new Rectangle(a[2],a[3],a[0],a[1]);
   if(Screen.AllScreens.Any(x=>x.WorkingArea.Contains(new Rectangle(box.X,box.Y,80,35))))Bounds=box;
  }
  TopMost=cfg.always_on_top;Opacity=Math.Min(1,Math.Max(.7,cfg.opacity));
  var path=cfg.current_file;
  if(!File.Exists(path)){
   if(path!=null)MessageBox.Show("找不到上次的文件，将打开其他笔记。可用 Ctrl+O 重新选择。");
   path=cfg.recent_files.FirstOrDefault(File.Exists);
   if(path==null){
    string local=Path.Combine(dir,"笔记");Directory.CreateDirectory(local);
    path=Path.Combine(local,"随手记.txt");
    if(!File.Exists(path))Note.Write(path,new byte[0],false);
   }
  }
  OpenNote(path);Settings();
  Controls.Add(web);
  Shown+=async(s,e)=>{
   try{
    var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"SuiQuickNotesV3","WebView"));
    await web.EnsureCoreWebView2Async(env);
    var w=web.CoreWebView2;
    w.Settings.AreDevToolsEnabled=false;w.Settings.AreBrowserAcceleratorKeysEnabled=false;
    w.Settings.IsStatusBarEnabled=false;w.Settings.IsPasswordAutosaveEnabled=false;w.Settings.IsGeneralAutofillEnabled=false;
    w.Settings.IsZoomControlEnabled=false;
    w.NewWindowRequested+=(o,v)=>v.Handled=true;
    string url=new Uri(Path.Combine(dir,"ui","index.html")).AbsoluteUri;
    w.NavigationStarting+=(o,v)=>{if(ready||new Uri(v.Uri)!=new Uri(url))v.Cancel=true;};
    w.WebMessageReceived+=(o,v)=>{if(new Uri(v.Source)==new Uri(url)){var msg=json.Deserialize<Msg>(v.WebMessageAsJson);BeginInvoke(new Action(()=>HandleMsg(msg)));}};
    w.Navigate(url);
   }catch(Exception ex){MessageBox.Show("无法启动编辑器，请检查 WebView2 运行时和解压目录。\n"+ex.Message);done=true;Close();}
  };
  FormClosing+=(s,e)=>{if(!done&&ready){e.Cancel=true;Post(new{ask=true});}};
  return true;
 }
 void Settings(){
  if(WindowState==FormWindowState.Normal)cfg.geometry=Width+"x"+Height+(Left<0?"":"+")+Left+(Top<0?"":"+")+Top;
  cfg.always_on_top=TopMost;cfg.opacity=Opacity;
  var before=File.Exists(pref)?File.ReadAllBytes(pref):null;
  var next=Encoding.UTF8.GetBytes(json.Serialize(cfg));
  if(before==null||!before.SequenceEqual(next))Note.Write(pref,next,before!=null,before);
 }
 void OpenNote(string f){
  if(!f.EndsWith(".txt",StringComparison.OrdinalIgnoreCase))throw new IOException("请选择 TXT 文件。");
  var n=Note.Read(f);Note.Backup(f,cfg.backup);
  note=n;
  raw=null; blocked=false;
  try{
   if(File.Exists(Side)){
    raw=File.ReadAllBytes(Side);
    new UTF8Encoding(false,true).GetString(raw);
   }
  }catch{blocked=true;}cfg.current_file=f;cfg.recent_files.RemoveAll(x=>string.Equals(x,f,StringComparison.OrdinalIgnoreCase));
  cfg.recent_files.Insert(0,f);cfg.recent_files=cfg.recent_files.Take(16).ToList();
  Text=Path.GetFileName(f)+" · 随手记 3.2";
 }
 byte[] raw;
 bool blocked;
 string Side {get{return note.path+".suinote.json";}}
 void SaveMeta(string data){
  if(data==null)return;
  if(blocked || (raw==null ? File.Exists(Side) : !File.Exists(Side)||!File.ReadAllBytes(Side).SequenceEqual(raw)))
   throw new IOException("标记文件已改变，停止覆盖。请另存为。");
  var bytes=Encoding.UTF8.GetBytes(data);
  if(raw!=null&&raw.SequenceEqual(bytes))return;
  Note.Write(Side,bytes,raw!=null,raw);
  raw=bytes;
 }
 void Post(object obj)=>web.CoreWebView2.PostWebMessageAsJson(json.Serialize(obj));
 void State(int version,bool load,bool error=false,bool cancelled=false){
  Post(new{version,error,cancelled,meta=load?(blocked?"!":raw==null?null:Encoding.UTF8.GetString(raw)):null,text=load?note.text:null,cfg=new{name=Path.GetFileName(note.path),path=note.path,recent=cfg.recent_files,pin=TopMost,alpha=(int)Math.Round(Opacity*100),cfg.render,cfg.complete,cfg.convert,cfg.numbering,cfg.docked,cfg.sidebar}});
 }
 bool Choose(bool copy,string content){
  using(var d=new SaveFileDialog{Title=copy?"另存为新的 TXT":"新建 TXT",Filter="文本文件|*.txt",DefaultExt="txt",InitialDirectory=Path.GetDirectoryName(note.path),FileName=copy?Path.GetFileNameWithoutExtension(note.path)+"-副本.txt":"新笔记.txt",OverwritePrompt=false}){
   if(d.ShowDialog(this)!=DialogResult.OK)return false;
   if(!d.FileName.EndsWith(".txt",StringComparison.OrdinalIgnoreCase)||File.Exists(d.FileName)||File.Exists(d.FileName+".suinote.json"))throw new IOException("请选择未使用的 TXT 文件名，已有文件不会被覆盖。");
   Note.Write(d.FileName,Encoding.UTF8.GetBytes(copy?content:""),false);OpenNote(d.FileName);return true;
  }
 }
 void HandleMsg(Msg m){
  if(done)return;
  bool load=false;
  try{
   if(m.action!="ready" && !String.Equals(m.file,note.path,StringComparison.OrdinalIgnoreCase))return;
   if(m.action!="as"){note.Save(m.text);SaveMeta(m.meta);}
   lastError="";
   switch(m.action){
    case "ready":ready=true;load=true;break;
    case "save":Post(new{version=m.version});return;
    case "close":Settings();done=true;Close();return;
    case "as":load=Choose(true,m.text??note.text);if(load)SaveMeta(m.meta);break;
    case "new":load=Choose(false,"");break;
    case "open":
     using(var d=new OpenFileDialog{Filter="文本文件|*.txt",InitialDirectory=Path.GetDirectoryName(note.path)}){
      if(d.ShowDialog(this)==DialogResult.OK){OpenNote(d.FileName);load=true;}
     }break;
    case "recent":OpenNote(cfg.recent_files[m.index]);load=true;break;
    case "numbering":cfg.numbering=!cfg.numbering;break;
    case "dock":DockOutline(m.index);break;
    case "width":if(cfg.docked)DockOutline(m.index);else cfg.sidebar=m.index;break;
    case "pin":TopMost=!TopMost;break;
    case "render":cfg.render=!cfg.render;break;
    case "complete":cfg.complete=!cfg.complete;break;
    case "convert":cfg.convert=!cfg.convert;break;
    case "alpha":Opacity=m.index/100.0;break;
    case "fold":Fold();break;
    case "backup":Process.Start("explorer.exe","\""+cfg.backup+"\"");break;
   }
   Settings();State(m.version,load,m.action=="as"&&!load&&m.text!=null,m.action=="as"&&!load);
  }catch(Exception e){
   if(m.action=="save")Post(new{version=m.version,error=true});else State(m.version,load,true);
   if(lastError!=e.Message||m.action!="save"){lastError=e.Message;MessageBox.Show(this,e.Message,"随手记 · 操作未完成");}
  }
 }
 void DockOutline(int width){
  if(WindowState==FormWindowState.Normal){
   var work=Screen.FromControl(this).WorkingArea;
   int baseWidth=Math.Max(MinimumSize.Width,Width-cfg.extraWidth);
   int x=Left+cfg.leftShift;
   cfg.extraWidth=Math.Max(0,Math.Min(work.Width-baseWidth,width));
   cfg.leftShift=Math.Min(cfg.extraWidth,Math.Max(0,x+baseWidth+cfg.extraWidth-work.Right));
   Bounds=new Rectangle(x-cfg.leftShift,Top,baseWidth+cfg.extraWidth,Height);
  }
  cfg.docked=width>0;
  if(cfg.docked)cfg.sidebar=width;
 }
 void Fold(){
  var w=Screen.FromControl(this).WorkingArea;
  tab=new Form{TopMost=true,ShowInTaskbar=false,FormBorderStyle=FormBorderStyle.None,StartPosition=FormStartPosition.Manual,Bounds=new Rectangle(w.Right-111,Math.Max(w.Top,Math.Min(Top,w.Bottom-36)),110,36)};
  var btn=new Button{Text="◀   展开便签",Dock=DockStyle.Fill,FlatStyle=FlatStyle.Flat,BackColor=Color.FromArgb(31,79,98),ForeColor=Color.White};
  btn.Click+=(s,e)=>tab.Close();tab.Controls.Add(btn);
  tab.FormClosed+=(s,e)=>{Show();Activate();web.Focus();};
  Hide();tab.Show();
 }
}
