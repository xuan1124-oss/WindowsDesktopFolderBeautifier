using System;
using System.IO;
using System.Linq;using System.Collections.Generic;using System.Web.Script.Serialization;
using System.Text;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using Forms=System.Windows.Forms;
using Path=System.IO.Path;

static class ShortcutIdentity{
 [ComImport,Guid("00021401-0000-0000-C000-000000000046")]class ShellLink{}
 [ComImport,InterfaceType(ComInterfaceType.InterfaceIsIUnknown),Guid("000214F9-0000-0000-C000-000000000046")]interface IShellLinkW{
 [PreserveSig]int GetPath([Out,MarshalAs(UnmanagedType.LPWStr)]StringBuilder path,int count,IntPtr find,uint flags);
 [PreserveSig]int GetIDList(out IntPtr list);}
 [DllImport("shell32.dll")]static extern int SHGetNameFromIDList(IntPtr list,uint kind,out IntPtr text);
 static string PidlName(IntPtr list,uint kind){IntPtr ptr=IntPtr.Zero;try{if(list!=IntPtr.Zero&&SHGetNameFromIDList(list,kind,out ptr)==0&&ptr!=IntPtr.Zero)return Marshal.PtrToStringUni(ptr)??"";return "";}finally{if(ptr!=IntPtr.Zero)Marshal.FreeCoTaskMem(ptr);}}
 static void Rel(object o){if(o!=null&&Marshal.IsComObject(o))Marshal.ReleaseComObject(o);}
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
 static extern uint GetFileAttributesW(string path);
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
 static extern uint GetDriveTypeW(string root);

 // Only suppress a confirmed missing local file. Never resolve or rewrite links.
 public static bool Visible(string file){
  if(!file.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase))return true;
  object native=null;
  try{
   native=new ShellLink();
   ((IPersistFile)native).Load(file,0);
   var path=new StringBuilder(1024);
   if(((IShellLinkW)native).GetPath(path,path.Capacity,IntPtr.Zero,4)!=0)return true;
   string target=path.ToString();
   if(target.Length<4||target.Length>=259||!Char.IsLetter(target[0])||
      target[1]!=':'||target[2]!='\\'||target.Contains("%")||target.IndexOf(':',2)>=0)return true;
   string root=target.Substring(0,3);
   if(GetDriveTypeW(root)!=3)return true;
   // Do not probe through junctions, offline placeholders or mounted volumes.
   int start=3;
   while(start<=target.Length){
    int end=target.IndexOf('\\',start);
    string part=end<0?target:target.Substring(0,end);
    uint attrs=GetFileAttributesW(part);
    if(attrs==UInt32.MaxValue){
     int error=Marshal.GetLastWin32Error();
     return error!=2&&error!=3;
    }
    if((attrs&0x1400)!=0||end<0)return true;
    start=end+1;
   }
   return true;
  }catch{return true;}finally{Rel(native);}
 }

 static string CanonicalLink(string p,out string friendly){friendly="";object o=null;IntPtr id=IntPtr.Zero;try{o=new ShellLink();((IPersistFile)o).Load(p,0);var link=(IShellLinkW)o;if(link.GetIDList(out id)==0&&id!=IntPtr.Zero){friendly=PidlName(id,0);return PidlName(id,0x80028000);}return "";}catch(Exception ex){throw new IOException("Windows 无法读取此快捷方式（可能已损坏）",ex);}finally{if(id!=IntPtr.Zero)Marshal.FreeCoTaskMem(id);Rel(o);}}
 static string ParsingTarget(string p){object sh=null,folder=null,item=null;try{sh=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));folder=((dynamic)sh).NameSpace(Path.GetDirectoryName(p));if(folder==null)return "";item=((dynamic)folder).ParseName(Path.GetFileName(p));if(item==null)return "";return Convert.ToString(((dynamic)item).ExtendedProperty("System.Link.TargetParsingPath"))??"";}catch{return "";}finally{Rel(item);Rel(folder);Rel(sh);}}
 static bool AppExists(string id){object sh=null,folder=null,item=null;try{sh=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));folder=((dynamic)sh).NameSpace("shell:AppsFolder");if(folder==null)return false;item=((dynamic)folder).ParseName(id);if(item==null)return false;return String.Equals(Convert.ToString(((dynamic)item).Path),id,StringComparison.OrdinalIgnoreCase)||String.Equals(Convert.ToString(((dynamic)item).ExtendedProperty("System.AppUserModel.ID")),id,StringComparison.OrdinalIgnoreCase);}catch{return false;}finally{Rel(item);Rel(folder);Rel(sh);}}
 static bool LooksAppId(string s){return !String.IsNullOrEmpty(s)&&s.Contains("!")&&!s.Contains("\\")&&!s.Contains("/")&&!s.Contains(":");}
 public static string[] Read(string p,bool requireUsable){
 if(Path.GetExtension(p).Equals(".url",StringComparison.OrdinalIgnoreCase)){var a=File.ReadAllLines(p).Where(s=>s.StartsWith("URL=",StringComparison.OrdinalIgnoreCase)||s.StartsWith("IconFile=",StringComparison.OrdinalIgnoreCase)||s.StartsWith("IconIndex=",StringComparison.OrdinalIgnoreCase)).ToArray();var url=a.FirstOrDefault(x=>x.StartsWith("URL=",StringComparison.OrdinalIgnoreCase));Uri u;if(String.IsNullOrEmpty(url)||!Uri.TryCreate(url.Substring(4).Trim(),UriKind.Absolute,out u))throw new IOException("网址快捷方式没有有效目标");return new[]{"URL",url}.Concat(a).ToArray();}
 if(!Path.GetExtension(p).Equals(".lnk",StringComparison.OrdinalIgnoreCase))throw new IOException("不是 Windows 快捷方式");
 byte[] header=new byte[20];using(var f=File.OpenRead(p)){if(f.Read(header,0,20)!=20||BitConverter.ToUInt32(header,0)!=0x4c||!header.Skip(4).SequenceEqual(new Guid("00021401-0000-0000-C000-000000000046").ToByteArray()))throw new IOException("快捷方式格式已损坏");}
 string friendly="",canonical="";
 string target="",args="",work="",icon="";object w=null,l=null;try{w=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));l=((dynamic)w).CreateShortcut(p);dynamic x=l;target=(string)x.TargetPath;args=(string)x.Arguments;work=(string)x.WorkingDirectory;icon=(string)x.IconLocation;}catch{}finally{Rel(l);Rel(w);}
 if(!String.IsNullOrWhiteSpace(target)){object native=null;try{native=new ShellLink();((IPersistFile)native).Load(p,0);}catch(Exception ex){throw new IOException("Windows 无法读取此快捷方式（可能已损坏）",ex);}finally{Rel(native);}
  if(requireUsable&&target.Length>2&&Char.IsLetter(target[0])&&target[1]==':'&&!File.Exists(target)&&!Directory.Exists(target))throw new IOException("快捷方式原目标当前不可用");
  return new[]{target,args??"",work??"",icon??""};
 }
 string parsed=ParsingTarget(p);
 if(LooksAppId(parsed)){object native=null;try{native=new ShellLink();((IPersistFile)native).Load(p,0);}finally{Rel(native);}if(requireUsable&&!AppExists(parsed))throw new IOException("此商店应用目前未安装或不可用，保留原快捷方式");return new[]{"AUMID:"+parsed,args??"",work??"",icon??""};}
 canonical=CanonicalLink(p,out friendly);if(!String.IsNullOrWhiteSpace(canonical)&&!String.IsNullOrWhiteSpace(friendly))return new[]{"SHELL:"+canonical,args??"",work??"",icon??""};
 if(LooksAppId(canonical)&&(!requireUsable||AppExists(canonical)))return new[]{"AUMID:"+canonical,args??"",work??"",icon??""};
 throw new IOException("Windows 无法识别有效的快捷方式目标，原件保留");
 }
 public static void Same(string source,string target,string hash,string[] info){if(Importer.Sha(source)!=hash||Importer.Sha(target)!=hash||!Read(target,false).SequenceEqual(info,StringComparer.OrdinalIgnoreCase))throw new IOException("快捷方式的原字节或启动目标校验不通过");}
}

static class ShellRefresh{
 [DllImport("shell32.dll",CharSet=CharSet.Unicode)]static extern void SHChangeNotify(uint ev,uint flags,[MarshalAs(UnmanagedType.LPWStr)]string item,IntPtr other);
 public static void Created(string p){try{SHChangeNotify(2,5,p,IntPtr.Zero);SHChangeNotify(0x1000,5,Path.GetDirectoryName(p),IntPtr.Zero);}catch{}}
 public static void Removed(string p){try{SHChangeNotify(4,5,p,IntPtr.Zero);SHChangeNotify(0x1000,5,Path.GetDirectoryName(p),IntPtr.Zero);}catch{}}
 public static void GroupIcon(string home=null){
  string h=home??Library.Home,p=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),Library.NameAt(h)+".lnk");
  try{UpdateFoldLink(h,p);}catch(Exception ex){try{File.WriteAllText(Path.Combine(h,"icon-refresh-error.txt"),ex.ToString());}catch{}}
  try{if(File.Exists(p))SHChangeNotify(0x2000,5,p,IntPtr.Zero);}catch{}
 }
 static void UpdateFoldLink(string h,string p){
  string ico=Path.Combine(h,"Library.ico");if(!File.Exists(p)||!File.Exists(ico))return;
  string root=Path.GetDirectoryName(Path.GetDirectoryName(h.TrimEnd('\\')));if(String.IsNullOrEmpty(root))return;
  string manifest=Path.Combine(root,"InstallManifest.json");if(!File.Exists(manifest))return;
  var serializer=new JavaScriptSerializer();var doc=serializer.DeserializeObject(File.ReadAllText(manifest)) as Dictionary<string,object>;if(doc==null||!doc.ContainsKey("InstallRoot")||!String.Equals(Convert.ToString(doc["InstallRoot"]),root,StringComparison.OrdinalIgnoreCase)||!doc.ContainsKey("DesktopLaunchers"))return;
  var records=doc["DesktopLaunchers"] as object[];if(records==null)return;Dictionary<string,object> record=null;
  foreach(var entry in records){var row=entry as Dictionary<string,object>;if(row!=null&&row.ContainsKey("Path")&&row.ContainsKey("Sha256")&&String.Equals(Convert.ToString(row["Path"]),p,StringComparison.OrdinalIgnoreCase)){record=row;break;}}
  if(record==null||!String.Equals(Convert.ToString(record["Sha256"]),Importer.Sha(p),StringComparison.OrdinalIgnoreCase))return;
  string folder=Path.Combine(h,"FoldIcons");Directory.CreateDirectory(folder);if((File.GetAttributes(folder)&FileAttributes.ReparsePoint)!=0)return;
  string version=Path.Combine(folder,"Library-"+Importer.Sha(ico)+".ico");if(!File.Exists(version))File.Copy(ico,version,false);
  object ws=null,link=null;string temp=Path.Combine(Path.GetDirectoryName(p),".fold-"+Guid.NewGuid().ToString("N")+".lnk"),prior=temp+".bak",manifestTemp=manifest+"."+Guid.NewGuid().ToString("N")+".tmp";bool swapped=false;
  try{
   var identity=ShortcutIdentity.Read(p,false);if(identity.Length!=4||!String.Equals(identity[0],Path.Combine(h,"AppLibrary.exe"),StringComparison.OrdinalIgnoreCase)||!String.IsNullOrEmpty(identity[1]))return;
   if(String.Equals(identity[3],version+",0",StringComparison.OrdinalIgnoreCase))return;
   File.Copy(p,temp,false);
   ws=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));link=((dynamic)ws).CreateShortcut(temp);((dynamic)link).IconLocation=version+",0";((dynamic)link).Save();
   var after=ShortcutIdentity.Read(temp,false);if(!after.Take(3).SequenceEqual(identity.Take(3),StringComparer.OrdinalIgnoreCase)||!String.Equals(after[3],version+",0",StringComparison.OrdinalIgnoreCase))throw new IOException("Desktop icon verification failed");
   record["Sha256"]=Importer.Sha(temp);File.WriteAllText(manifestTemp,serializer.Serialize(doc),new UTF8Encoding(true));
   File.Replace(temp,p,prior);swapped=true;if(Importer.Sha(p)!=Convert.ToString(record["Sha256"]))throw new IOException("Desktop link changed unexpectedly");
   File.Replace(manifestTemp,manifest,null);swapped=false;
   SHChangeNotify(0x2000,5,p,IntPtr.Zero);SHChangeNotify(0x1000,5,Path.GetDirectoryName(p),IntPtr.Zero);
  }catch{if(swapped&&File.Exists(prior))File.Replace(prior,p,null);throw;}
  finally{if(link!=null&&Marshal.IsComObject(link))Marshal.FinalReleaseComObject(link);if(ws!=null&&Marshal.IsComObject(ws))Marshal.FinalReleaseComObject(ws);foreach(string f in new[]{temp,prior,manifestTemp})try{if(File.Exists(f))File.Delete(f);}catch{}}
 }
}
class ExportTicket{
 public string Source,Dest,PublicDest,Group,Stage,Staged,Hash;
 public string[] Identity;
 public bool Free {get{return !File.Exists(Dest)&&!Directory.Exists(Dest)&&!File.Exists(PublicDest)&&!Directory.Exists(PublicDest);}}
}
static class Exporter{
 static void Plain(string p){if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)throw new IOException("不支持重解析点");}
 public static ExportTicket Prepare(string file,string group){
  string src=Path.GetFullPath(file);if(!String.Equals(Path.GetDirectoryName(src),group,StringComparison.OrdinalIgnoreCase)||!Importer.IsShortcut(src)||!File.Exists(src))throw new IOException("不是此分类中的快捷方式");Plain(src);Plain(group);
  string name=Path.GetFileName(src),desktop=Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),pub=Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);Plain(desktop);Plain(pub);
  var t=new ExportTicket{Source=src,Dest=Path.Combine(desktop,name),PublicDest=Path.Combine(pub,name),Group=group,Hash=Importer.Sha(src),Identity=ShortcutIdentity.Read(src,false)};if(!t.Free)throw new IOException("桌面已有同名快捷方式，未移动");
  string parent=Path.Combine(Path.GetDirectoryName(group),"拖出暂存");Directory.CreateDirectory(parent);Plain(parent);t.Stage=Path.Combine(parent,Guid.NewGuid().ToString("N"));Directory.CreateDirectory(t.Stage);t.Staged=Path.Combine(t.Stage,name);
  try{File.Copy(src,t.Staged,false);ShortcutIdentity.Same(src,t.Staged,t.Hash,t.Identity);return t;}catch{Clean(t);throw;}
 }
 public static void Clean(ExportTicket t){if(t==null||String.IsNullOrEmpty(t.Stage))return;try{if(File.Exists(t.Staged)&&Importer.Sha(t.Staged)==t.Hash&&(File.GetAttributes(t.Staged)&FileAttributes.ReparsePoint)==0)File.Delete(t.Staged);if(Directory.Exists(t.Stage)&&!Directory.EnumerateFileSystemEntries(t.Stage).Any())Directory.Delete(t.Stage);string p=Path.GetDirectoryName(t.Stage);if(Directory.Exists(p)&&!Directory.EnumerateFileSystemEntries(p).Any())Directory.Delete(p);}catch{}}
 public static bool Complete(ExportTicket t,bool dropped){
  if(!dropped)return false;
  for(int i=0;i<20&&!File.Exists(t.Dest);i++)Thread.Sleep(30);
  if(!File.Exists(t.Dest)||File.Exists(t.PublicDest))throw new IOException("没有确认复制到个人桌面，分类原件保留");
  Plain(t.Dest);ShortcutIdentity.Same(t.Source,t.Dest,t.Hash,t.Identity);
  string parent=Path.Combine(Path.GetDirectoryName(t.Group),"拖出备份");Directory.CreateDirectory(parent);Plain(parent);string j=Path.Combine(parent,DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,10));Directory.CreateDirectory(j);
  string archived=Path.Combine(j,Path.GetFileName(t.Source)),backup=Path.Combine(j,"已校验副本"+Path.GetExtension(t.Source));bool moved=false;
  try{File.WriteAllText(Path.Combine(j,"拖出记录.tsv"),t.Source+"\t"+t.Dest+"\t"+archived+"\t"+t.Hash+Environment.NewLine,Encoding.UTF8);
   File.Copy(t.Source,backup,false);if(Importer.Sha(backup)!=t.Hash)throw new IOException("拖出备份校验失败");if(Importer.Sha(t.Source)!=t.Hash||Importer.Sha(t.Dest)!=t.Hash)throw new IOException("快捷方式在拖放过程中改变");File.Move(t.Source,archived);moved=true;if(Importer.Sha(archived)!=t.Hash)throw new IOException("归档校验失败");File.WriteAllText(Path.Combine(j,"成功.txt"),DateTime.Now.ToString("s"),Encoding.UTF8);ShellRefresh.Created(t.Dest);return true;}
  catch{if(moved&&!File.Exists(t.Source)&&File.Exists(archived)&&Importer.Sha(archived)==t.Hash)File.Move(archived,t.Source);if(File.Exists(t.Source)&&File.Exists(t.Dest)&&Importer.Sha(t.Source)==t.Hash&&Importer.Sha(t.Dest)==t.Hash){string park=Path.Combine(j,"未完成桌面副本"+Path.GetExtension(t.Dest));if(!File.Exists(park)){File.Move(t.Dest,park);ShellRefresh.Removed(t.Dest);}}throw;}
 }
}
static class DesktopDropPoint{
 [StructLayout(LayoutKind.Sequential)]struct Pt{public int x,y;}
 [DllImport("user32.dll")]static extern bool GetCursorPos(out Pt p);
 [DllImport("user32.dll")]static extern IntPtr WindowFromPoint(Pt p);
 [DllImport("user32.dll")]static extern IntPtr GetAncestor(IntPtr h,uint flag);
 [DllImport("user32.dll")]static extern IntPtr GetParent(IntPtr h);
 [DllImport("user32.dll")]static extern bool ScreenToClient(IntPtr h,ref Pt p);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr h,StringBuilder b,int n);
 [ComImport,InterfaceType(ComInterfaceType.InterfaceIsIUnknown),Guid("6D5140C1-7436-11CE-8034-00AA006009FA")]interface Provider{[PreserveSig]int QueryService(ref Guid service,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out object obj);}
 [ComImport,InterfaceType(ComInterfaceType.InterfaceIsIUnknown),Guid("000214E2-0000-0000-C000-000000000046")]interface Browser{
 [PreserveSig]int GetWindow(out IntPtr h);[PreserveSig]int ContextSensitiveHelp(bool enter);[PreserveSig]int InsertMenusSB(IntPtr a,IntPtr b);[PreserveSig]int SetMenuSB(IntPtr a,IntPtr b,IntPtr c);[PreserveSig]int RemoveMenusSB(IntPtr a);[PreserveSig]int SetStatusTextSB([MarshalAs(UnmanagedType.LPWStr)]string s);[PreserveSig]int EnableModelessSB(bool b);[PreserveSig]int TranslateAcceleratorSB(IntPtr m,ushort id);[PreserveSig]int BrowseObject(IntPtr p,uint f);[PreserveSig]int GetViewStateStream(uint mode,out IntPtr s);[PreserveSig]int GetControlWindow(uint id,out IntPtr h);[PreserveSig]int SendControlMsg(uint id,uint msg,IntPtr w,IntPtr l,out IntPtr r);[PreserveSig]int QueryActiveShellView([MarshalAs(UnmanagedType.Interface)]out object view);}
 [ComImport,InterfaceType(ComInterfaceType.InterfaceIsIUnknown),Guid("CDE725B0-CCC9-4519-917E-325D72FAB4CE")]interface View{
 [PreserveSig]int GetCurrentViewMode(out uint mode);[PreserveSig]int SetCurrentViewMode(uint mode);[PreserveSig]int GetFolder(ref Guid id,out IntPtr folder);[PreserveSig]int Item(int index,out IntPtr pidl);[PreserveSig]int ItemCount(uint flags,out int count);[PreserveSig]int Items(uint flags,ref Guid id,out IntPtr obj);[PreserveSig]int GetSelectionMarkedItem(out int index);[PreserveSig]int GetFocusedItem(out int index);[PreserveSig]int GetItemPosition(IntPtr pidl,out Pt pos);[PreserveSig]int GetSpacing(out Pt pos);}
 static void Rel(object o){if(o!=null&&Marshal.IsComObject(o))Marshal.ReleaseComObject(o);}
 static string C(IntPtr h){var b=new StringBuilder(128);GetClassName(h,b,b.Capacity);return b.ToString();}
 static bool ViewBlank(IntPtr list,Pt screen){
  object shell=null,windows=null,desktop=null,browser=null,view=null;
  try{
   Pt point=screen;if(!ScreenToClient(list,ref point))return false;
   shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));windows=((dynamic)shell).Windows();object loc=0,root=0;int hwnd=0;desktop=((dynamic)windows).FindWindowSW(ref loc,ref root,8,out hwnd,1);if(desktop==null)return false;
   Guid service=new Guid("4C96BE40-915C-11CF-99D3-00AA004AE837"),iid=typeof(Browser).GUID;Marshal.ThrowExceptionForHR(((Provider)desktop).QueryService(ref service,ref iid,out browser));Marshal.ThrowExceptionForHR(((Browser)browser).QueryActiveShellView(out view));View fv=(View)view;
   int count;Pt space;Marshal.ThrowExceptionForHR(fv.ItemCount(2,out count));Marshal.ThrowExceptionForHR(fv.GetSpacing(out space));if(count<0||count>10000||space.x<=0||space.y<=0)return false;
   int gx=Math.Max(48,space.x),gy=Math.Max(48,space.y);
   for(int i=0;i<count;i++){IntPtr id=IntPtr.Zero;try{Marshal.ThrowExceptionForHR(fv.Item(i,out id));Pt pos;Marshal.ThrowExceptionForHR(fv.GetItemPosition(id,out pos));if(point.x>=pos.x-gx/2&&point.x<=pos.x+gx&&point.y>=pos.y-gy/3&&point.y<=pos.y+gy)return false;}finally{if(id!=IntPtr.Zero)Marshal.FreeCoTaskMem(id);}}
   return true;
  }catch{return false;}finally{Rel(view);Rel(browser);Rel(desktop);Rel(windows);Rel(shell);}
 }
 public static bool IsBlank(){Pt p;if(!GetCursorPos(out p))return false;return IsAt(p.x,p.y);}
 public static bool IsAt(int x,int y){Pt p=new Pt{x=x,y=y};IntPtr w=WindowFromPoint(p);if(w==IntPtr.Zero)return false;string root=C(GetAncestor(w,2));if(root!="Progman"&&root!="WorkerW")return false;IntPtr list=IntPtr.Zero;
  for(IntPtr h=w;h!=IntPtr.Zero;h=GetParent(h))if(C(h)=="SysListView32"){list=h;break;}if(list==IntPtr.Zero||C(GetParent(list))!="SHELLDLL_DefView")return false;
  try{var item=AutomationElement.FromPoint(new Point(x,y));if(item!=null){var ctl=item.Current.ControlType;if(ctl==ControlType.ListItem||ctl==ControlType.DataItem||ctl==ControlType.Button||ctl==ControlType.Hyperlink)return false;}}catch{}
  return ViewBlank(list,p);
 }
}
