using System;
using System.IO;
using System.Text;
using System.Linq;
class Test{
 static void Main(){
  Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
  var dir=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString());Directory.CreateDirectory(dir);
  var dest=dir+"/backup";
  var src=dir+"/笔记/子目录";Directory.CreateDirectory(src);
  int i=0;
  foreach(var enc in new Encoding[]{new UTF8Encoding(false),new UTF8Encoding(true),Encoding.Unicode,Encoding.BigEndianUnicode,Encoding.GetEncoding(54936)}){
   string f=src+"/"+(++i)+".txt";
   var t="原文 ABC\r\n"+@"$\frac{a}{b}$";
   File.WriteAllText(f,t,enc);var bytes=File.ReadAllBytes(f);
   Note.Tree(dir+"/笔记",dest);
   var n=Note.Read(f);
   n.Save(n.text);if(!File.ReadAllBytes(f).SequenceEqual(bytes))throw new Exception();
   n.Save(n.text+"\n新行");if(File.ReadAllText(f,enc)!=t+"\r\n新行")throw new Exception();
   Note.Backup(f,dest);if(!File.ReadAllBytes(Directory.GetFiles(dest,i+".txt",SearchOption.AllDirectories).Single()).SequenceEqual(bytes))throw new Exception();
   File.WriteAllText(f,"other");try{n.Save("冲突");throw new Exception();}catch(IOException){}
   try{Note.Write(f,bytes,false);throw new Exception();}catch(IOException){}
   if(File.ReadAllText(f)!="other")throw new Exception();
   Console.WriteLine("PASS "+enc.EncodingName);
  }
  Directory.Delete(dir,true);
 }
}
