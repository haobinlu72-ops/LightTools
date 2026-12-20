using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text;
public class Note {
 public string path, text;
 public byte[] original;
 Encoding enc;
 string newline;
 static UTF8Encoding utf=new UTF8Encoding(false,true);
 public static Note Read(string file){
  var data=File.ReadAllBytes(file);
  Encoding e=utf;
  int n=0;
  if(data.Take(3).SequenceEqual(new byte[]{239,187,191})){e=new UTF8Encoding(true,true);n=3;}
  else if(data.Length>=2&&((data[0]==255&&data[1]==254)||(data[0]==254&&data[1]==255))){
    e=new UnicodeEncoding(data[0]==254,true,true);n=2;
  }
  string t;
  try{t=e.GetString(data,n,data.Length-n);}
  catch(DecoderFallbackException) when(n==0){
   e=Encoding.GetEncoding(54936,EncoderFallback.ExceptionFallback,DecoderFallback.ExceptionFallback);
   t=e.GetString(data);
  }
  if(t.Contains("\0")||!e.GetPreamble().Concat(e.GetBytes(t)).SequenceEqual(data))throw new IOException("无法安全识别文本编码，请先转为 UTF-8。");
  return new Note{path=file,original=data,enc=e,newline=t.Contains("\r\n")?"\r\n":t.Contains("\r")?"\r":"\n",text=t.Replace("\r\n","\n").Replace('\r','\n')};
 }
 public static void Write(string path,byte[] data,bool replace,byte[] expected=null){
  string temp=Path.Combine(Path.GetDirectoryName(path),Guid.NewGuid().ToString()+".tmp");
  try{
   using(var f=new FileStream(temp,FileMode.CreateNew)){f.Write(data,0,data.Length);f.Flush(true);}
   if(!replace)File.Move(temp,path);
   else{
    // Windows can briefly deny replacement while a reader holds the target.
    // Retry only transient failures and only against the expected bytes.
    for(int attempt=0;;attempt++){
     try{File.Replace(temp,path,null);break;}
     catch(IOException ex){
      int code=ex.HResult&65535;
      if(attempt>=4||(code!=32&&code!=33&&code!=1175)||expected==null)throw;
      System.Threading.Thread.Sleep(25<<attempt);
      if(!File.Exists(temp)||!File.Exists(path)||!File.ReadAllBytes(path).SequenceEqual(expected))throw;
     }
    }
   }
  }finally{if(File.Exists(temp))File.Delete(temp);}
 }
 public void Save(string content){
  if(content==null||content==text)return;
  if(!File.Exists(path)||!File.ReadAllBytes(path).SequenceEqual(original))
   throw new IOException("原文件已被移动或修改，已停止自动覆盖。请按 Ctrl+Shift+S 另存为新文件。");
  var bytes=enc.GetPreamble().Concat(enc.GetBytes(content.Replace("\n",newline))).ToArray();
  Write(path,bytes,true,original);original=bytes;text=content;
 }
 public static void Backup(string path,string dest){
  if(!File.Exists(path))return;
  var dir=Path.Combine(dest,Path.GetDirectoryName(path).Replace(":","").TrimStart('\\','/'));
  Directory.CreateDirectory(dir);
  var copy=Path.Combine(dir,Path.GetFileName(path));
  if(!File.Exists(copy))File.Copy(path,copy,false);
 }
 public static void Tree(string dir,string dest){
  if(!Directory.Exists(dir)||(File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)return;
  foreach(var f in Directory.GetFiles(dir,"*.txt"))Backup(f,dest);
  foreach(var sub in Directory.GetDirectories(dir))Tree(sub,dest);
 }
}
