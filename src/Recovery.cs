using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Windows.Forms;
using System.Drawing;
using System.Text;

class TransferRecord {
 public string Original,Current,Archive,Hash,Journal,Group,GroupHome;public bool IsImport;
 public override string ToString(){return (IsImport?"撤回拖入":"撤回拖出")+"  ·  "+Group+"  ·  "+Path.GetFileName(Original)+"  ·  "+Path.GetFileName(Journal);}
}

class Recovery {
 static readonly string Home=AppDomain.CurrentDomain.BaseDirectory;
 static readonly string Desktop=Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
 static readonly string PublicDesktop=Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
 static readonly string Groups=Path.Combine(Home,"Groups");
 static bool Eq(string a,string b){return String.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
 static string Hash(string p){using(var s=File.OpenRead(p))using(var h=SHA256.Create()){return BitConverter.ToString(h.ComputeHash(s)).Replace("-","");}}
 static bool Shortcut(string p){return p.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase)||p.EndsWith(".url",StringComparison.OrdinalIgnoreCase);}
 static void Plain(string p){if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)throw new IOException("不支持重解析点。");}
 static bool Desk(string p,bool pub){string d=Path.GetDirectoryName(p);return Eq(d,Desktop)||(pub&&Eq(d,PublicDesktop));}
 [DllImport("shell32.dll",CharSet=CharSet.Unicode)]static extern void SHChangeNotify(uint ev,uint flags,[MarshalAs(UnmanagedType.LPWStr)]string item,IntPtr other);
 static void Notify(uint ev,string p){try{SHChangeNotify(ev,5,p,IntPtr.Zero);SHChangeNotify(0x1000,5,Path.GetDirectoryName(p),IntPtr.Zero);}catch{}}
 static string GroupName(string g){return File.ReadAllText(Path.Combine(g,"GroupName.txt")).Trim();}
 static TransferRecord Read(string receipt,string group,bool import){
  string[] f=File.ReadAllText(receipt).TrimEnd('\r','\n').Split('\t');if(f.Length!=4||f[3].Length!=64||f[3].Any(c=>!Uri.IsHexDigit(c)))throw new IOException("恢复记录格式错误。");
  string j=Path.GetDirectoryName(receipt),name=Path.GetFileName(f[0]),apps=Path.Combine(group,"Apps");if(!Shortcut(name)||!Eq(name,Path.GetFileName(f[1])))throw new IOException("快捷方式名称不匹配。");
  foreach(string p in f.Take(3))if(!Eq(p,Path.GetFullPath(p)))throw new IOException("记录路径无效。");
  if(import?(!Desk(f[0],true)||!Eq(f[1],Path.Combine(apps,name))):(!Eq(f[0],Path.Combine(apps,name))||!Desk(f[1],false)))throw new IOException("路径不属于本组及当前桌面。");
  if(!Eq(f[2],Path.Combine(j,name)))throw new IOException("归档路径不匹配。");
  foreach(string p in new[]{Groups,group,apps,Path.GetDirectoryName(j),j,Path.GetDirectoryName(f[0]),Path.GetDirectoryName(f[1])})Plain(p);
  return new TransferRecord{Original=f[0],Current=f[1],Archive=f[2],Hash=f[3],Journal=j,Group=GroupName(group),GroupHome=group,IsImport=import};
 }
 static List<TransferRecord> List(){
  var r=new List<TransferRecord>();if(!Directory.Exists(Groups))return r;
  foreach(string g in Directory.GetDirectories(Groups)){
   if(!File.Exists(Path.Combine(g,"GroupName.txt")))continue;
   foreach(bool inward in new[]{true,false}){
    string b=Path.Combine(g,inward?"导入备份":"拖出备份");if(!Directory.Exists(b)||(File.GetAttributes(b)&FileAttributes.ReparsePoint)!=0)continue;
    foreach(string j in Directory.GetDirectories(b)){try{
     string p=Path.Combine(j,inward?"移入记录.tsv":"拖出记录.tsv");if(!File.Exists(p)||!File.Exists(Path.Combine(j,"成功.txt"))||File.Exists(Path.Combine(j,"已恢复.txt")))continue;
     var rec=Read(p,g,inward);if(!File.Exists(rec.Original)&&File.Exists(rec.Current)&&File.Exists(rec.Archive))r.Add(rec);
    }catch{}}
   }
  }
  return r.OrderByDescending(x=>Path.GetFileName(x.Journal)).ToList();
 }
 static bool LauncherOpen(){foreach(var p in Process.GetProcessesByName("AppLibrary"))using(p){try{string path=p.MainModule.FileName;if(path.StartsWith(Groups+"\\",StringComparison.OrdinalIgnoreCase))return true;}catch{}}return false;}
 static void Restore(TransferRecord r){
  if(LauncherOpen())throw new IOException("请先关闭所有分类弹窗，再恢复。");
  if(File.Exists(r.Original)||Directory.Exists(r.Original))throw new IOException("原位置已有同名文件，没有覆盖。");
  Plain(r.Current);Plain(r.Archive);if(Hash(r.Current)!=r.Hash||Hash(r.Archive)!=r.Hash)throw new IOException("快捷方式已修改，没有移动任何文件。");
  string saved=Path.Combine(r.Journal,"已恢复的副本"+Path.GetExtension(r.Current));if(File.Exists(saved)||Directory.Exists(saved))throw new IOException("恢复副本已存在，没有覆盖。");
  File.Move(r.Current,saved);try{File.Move(r.Archive,r.Original);}catch{if(!File.Exists(r.Current)&&File.Exists(saved)&&Hash(saved)==r.Hash)File.Move(saved,r.Current);throw;}
  if(Hash(r.Original)!=r.Hash)throw new IOException("恢复后哈希不匹配，另有完整备份保留。");
  File.WriteAllText(Path.Combine(r.Journal,"已恢复.txt"),DateTime.Now.ToString("s"),Encoding.UTF8);
  if(Desk(r.Original,true))Notify(2,r.Original);if(Desk(r.Current,true))Notify(4,r.Current);
  try{var exe=Path.Combine(r.GroupHome,"AppLibrary.exe");if(File.Exists(exe)){using(var p=Process.Start(new ProcessStartInfo(exe,"--refresh-icons"){UseShellExecute=false,CreateNoWindow=true})){if(p!=null)p.WaitForExit(3500);}}}catch{}
 }
 [STAThread]static int Main(string[] args){
  if(args.Length==1&&args[0]=="--verify"){try{foreach(var r in List()){if(Hash(r.Archive)!=r.Hash||Hash(r.Current)!=r.Hash)return 2;}return 0;}catch{return 3;}}
  Application.EnableVisualStyles();
  var items=List();if(items.Count==0){MessageBox.Show("没有可撤回的拖放记录。原始归档保留在各组的导入备份、拖出备份目录。","快捷方式恢复");return 0;}
  using(var f=new Form{Text="恢复拖入 / 拖出快捷方式",StartPosition=FormStartPosition.CenterScreen,ClientSize=new Size(650,350),Font=new Font("Microsoft YaHei UI",10)}){var list=new ListBox{Left=12,Top=12,Width=626,Height=275};list.Items.AddRange(items.Cast<object>().ToArray());list.SelectedIndex=0;
   var b=new Button{Text="恢复选中快捷方式",Left=428,Top=299,Width=210,Height=36};b.Click+=delegate{var r=list.SelectedItem as TransferRecord;if(r==null)return;if(MessageBox.Show("恢复到原来的位置？\n"+Path.GetFileName(r.Original),"恢复确认",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;try{Restore(r);list.Items.Remove(r);if(list.Items.Count>0)list.SelectedIndex=0;else f.Close();}catch(Exception e){MessageBox.Show(e.Message,"未更改",MessageBoxButtons.OK,MessageBoxIcon.Information);}};
   f.Controls.Add(list);f.Controls.Add(b);Application.Run(f);
  }return 0;
 }
}
