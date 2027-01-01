using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Interop;
using System.Text;
using System.Globalization;
using Icon=System.Drawing.Icon;
using Color=System.Windows.Media.Color;

class Entry {
 public string File,Name,Label,Source,Method,Folder,GroupHome,Group,CachePath; // Defer WPF type loading until a cache miss or a refresh.
 object icon;
 public BitmapSource Icon {get{return (BitmapSource)icon;} set{icon=value;}}
 public Entry(string p):this(p,null,null){}
 public Entry(string p,string home,string group){File=p;Name=Path.GetFileNameWithoutExtension(p);Label=Name.Replace(" - 快捷方式","");Folder=Path.GetDirectoryName(p);GroupHome=home??Library.ResolveHome(Folder);Group=group??Library.NameAt(GroupHome);}
}
class Library {
 public static string Home=AppDomain.CurrentDomain.BaseDirectory;
 static string title;
 public static string Root {get {string a=Path.Combine(Home,"Apps");if(!Directory.Exists(a))throw new DirectoryNotFoundException(a);return a;}}
 public static string ResolveHome(string folder){string h=Path.GetDirectoryName(folder.TrimEnd('\\'));return h!=null&&File.Exists(Path.Combine(h,"GroupName.txt"))?h:Home;}
 public static string NameAt(string h){string p=Path.Combine(h,"GroupName.txt");return File.Exists(p)?File.ReadAllText(p).Trim():Path.GetFileName(h.TrimEnd('\\'));}
 public static string GroupName {get{return title??(title=NameAt(Home));}}
 public static List<Entry> Load(string folder){string h=ResolveHome(folder),g=NameAt(h);string sort=Path.Combine(h,"SortOrder.txt");string[] order=File.Exists(sort)?File.ReadAllLines(sort).Where(x=>!String.IsNullOrWhiteSpace(x)).ToArray():new string[0];var a=Directory.GetFiles(folder).Where(p=>String.Equals(Path.GetExtension(p),".lnk",StringComparison.OrdinalIgnoreCase)||String.Equals(Path.GetExtension(p),".url",StringComparison.OrdinalIgnoreCase)).Where(ShortcutIdentity.Visible).Select(p=>new Entry(p,h,g));return a.OrderBy(x=> {int i=Array.IndexOf(order,x.Name);return i<0?999:i;}).ThenBy(x=>x.Name,StringComparer.Create(CultureInfo.GetCultureInfo("zh-CN"),true)).ToList();}
 static readonly string[] DefaultOrder={"AI","游戏","影音创作","网络网盘","通讯办公","系统与开发工具"};
 public static IEnumerable<string> GroupHomes(){string parent=Path.GetDirectoryName(Home.TrimEnd('\\'));if(parent==null||!Directory.Exists(parent))return Enumerable.Empty<string>();return Directory.GetDirectories(parent).Where(h=>{try{string folder=Path.Combine(h,"Apps");return (File.GetAttributes(h)&FileAttributes.ReparsePoint)==0&&Directory.Exists(folder)&&(File.GetAttributes(folder)&FileAttributes.ReparsePoint)==0&&File.Exists(Path.Combine(h,"GroupName.txt"))&&File.Exists(Path.Combine(h,"AppLibrary.exe"));}catch{return false;}}).OrderBy(h=>{int i=Array.IndexOf(DefaultOrder,NameAt(h));return i<0?999:i;}).ThenBy(h=>NameAt(h),StringComparer.CurrentCultureIgnoreCase).ToArray();}
 public static bool IsGroupLauncher(string target){try{return GroupHomes().Any(h=>String.Equals(Path.Combine(h,"AppLibrary.exe"),target,StringComparison.OrdinalIgnoreCase));}catch{return false;}}
 public static List<Entry> Global(List<Entry> current){var result=current.ToList();foreach(string h in GroupHomes()){if(String.Equals(h.TrimEnd('\\'),Home.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase))continue;try{result.AddRange(Load(Path.Combine(h,"Apps")));}catch{}}return result.GroupBy(x=>x.File,StringComparer.OrdinalIgnoreCase).Select(x=>x.First()).ToList();} public static string Preview(string folder){return String.Join("|",Load(folder).Take(4).Select(x=>x.File));}
 public static void RefreshFold(string folder){MakeIcon(Load(folder),ResolveHome(folder));ShellRefresh.GroupIcon(ResolveHome(folder));}
 public static string CachePathFor(Entry e){return Cache(e);} static string Cache(Entry e){if(e.CachePath!=null)return e.CachePath;var i=new FileInfo(e.File);using(var sha=new SHA256Cng()){string key=BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(e.Name+"|"+i.Length+"|"+i.LastWriteTimeUtc.Ticks))).Replace("-","");return e.CachePath=Path.Combine(e.GroupHome,"Icons",key+".png");}}
 public static bool TryCached(Entry e){if(e.Icon!=null)return true;try{string p=Cache(e);if(!File.Exists(p))return false;using(var s=File.OpenRead(p)){var b=new PngBitmapDecoder(s,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad).Frames[0];b.Freeze();e.Icon=b;e.Method="cached";return true;}}catch{return false;}}
 static bool Local(string p){return !String.IsNullOrEmpty(p)&&p.Length>2&&Char.IsLetter(p[0])&&p[1]==':'&&(p[2]=='\\'||p[2]=='/');}
 static string Clean(string p){return Environment.ExpandEnvironmentVariables((p??"").Trim().Trim('"'));}
 static BitmapSource Decode(string p){using(var s=File.OpenRead(p)){var decoder=BitmapDecoder.Create(s,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);var b=decoder.Frames.OrderByDescending(x=>x.PixelWidth).First();b.Freeze();return b;}}
 public static void Png(BitmapSource b,string p){var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(b));using(var s=new FileStream(p,FileMode.Create,FileAccess.Write,FileShare.None)){enc.Save(s);}}
 public static void Get(Entry e,bool build){if(TryCached(e))return;string cache=Cache(e);
 string target=null,ic=null;int idx=0;object w=null,l=null;try{if(Path.GetExtension(e.File).Equals(".lnk",StringComparison.OrdinalIgnoreCase)){w=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));l=((dynamic)w).CreateShortcut(e.File);target=Clean((string)((dynamic)l).TargetPath);string spec=(string)((dynamic)l).IconLocation;int i=String.IsNullOrEmpty(spec)?-1:spec.LastIndexOf(',');if(i>=0){ic=Clean(spec.Substring(0,i));Int32.TryParse(spec.Substring(i+1),out idx);}else ic=Clean(spec);}else{foreach(string s in File.ReadAllLines(e.File)){if(s.StartsWith("IconFile=",StringComparison.OrdinalIgnoreCase))ic=Clean(s.Substring(9));if(s.StartsWith("IconIndex=",StringComparison.OrdinalIgnoreCase))Int32.TryParse(s.Substring(10),out idx);}}}catch{}finally{if(l!=null)Marshal.FinalReleaseComObject(l);if(w!=null)Marshal.FinalReleaseComObject(w);}
 foreach(string candidate in new[]{ic,target,e.File}){if(!Local(candidate)||(!File.Exists(candidate)&&!Directory.Exists(candidate)))continue;
 try{BitmapSource b=null;string m="";if(candidate==ic){if(Path.GetExtension(candidate).Equals(".ico",StringComparison.OrdinalIgnoreCase)){b=Decode(candidate);m="declared-ico";}else {b=Native.Resource(candidate,idx);m="declared-resource";}}
 if(b==null){b=Native.ShellImage(candidate,80);m=(candidate==e.File?"shortcut-shell":"target-shell");}
 if(b!=null){e.Icon=b;e.Source=candidate;e.Method=m;break;}}catch{}}
 if(e.Icon==null){try{e.Icon=Native.Small(e.File);e.Method="shell-fallback";e.Source=e.File;}catch{}}
 if(e.Icon!=null&&build){try{Directory.CreateDirectory(Path.GetDirectoryName(cache));string temp=cache+"."+Guid.NewGuid().ToString("N")+".tmp";try{Png(e.Icon,temp);if(File.Exists(cache))File.Replace(temp,cache,null);else File.Move(temp,cache);}finally{if(File.Exists(temp))File.Delete(temp);}}catch{}}
 }
 public static void MakeIcon(List<Entry> apps,string groupHome=null){foreach(var e in apps.Take(4))try{Get(e,true);}catch{}int[] sizes={16,20,24,32,40,48,64,96,128,256};var pngs=new List<byte[]>();foreach(int size in sizes){var v=new DrawingVisual();using(var dc=v.RenderOpen()){dc.PushTransform(new ScaleTransform(size/256.0,size/256.0));var box=new Rect(5,5,246,246);var bg=new LinearGradientBrush(Color.FromArgb(248,225,238,251),Color.FromArgb(247,141,174,208),72);dc.DrawRoundedRectangle(bg,new Pen(new SolidColorBrush(Color.FromArgb(224,248,253,255)),4),box,58,58);dc.DrawRoundedRectangle(null,new Pen(new SolidColorBrush(Color.FromArgb(96,255,255,255)),2),new Rect(10,10,236,236),53,53);for(int i=0;i<Math.Min(4,apps.Count);i++){var x=28+(i%2)*104;var y=27+(i/2)*104;var tile=new Rect(x,y,95,95);dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(153,248,252,255)),null,tile,21,21);if(apps[i].Icon!=null)dc.DrawImage(apps[i].Icon,new Rect(x+8,y+8,79,79));}dc.Pop();}
 var bmp=new RenderTargetBitmap(size,size,96,96,PixelFormats.Pbgra32);bmp.Render(v);var en=new PngBitmapEncoder();en.Frames.Add(BitmapFrame.Create(bmp));using(var mem=new MemoryStream()){en.Save(mem);pngs.Add(mem.ToArray());}}
 string ico=Path.Combine(groupHome??Home,"Library.ico");string tmp=Path.Combine(groupHome??Home,"Library."+Guid.NewGuid().ToString("N")+".tmp");try{using(var f=new BinaryWriter(File.Create(tmp))){f.Write((ushort)0);f.Write((ushort)1);f.Write((ushort)sizes.Length);int off=6+sizes.Length*16;for(int i=0;i<sizes.Length;i++){f.Write((byte)(sizes[i]%256));f.Write((byte)(sizes[i]%256));f.Write((byte)0);f.Write((byte)0);f.Write((ushort)1);f.Write((ushort)32);f.Write(pngs[i].Length);f.Write(off);off+=pngs[i].Length;}foreach(byte[] b in pngs)f.Write(b);}
 if(File.Exists(ico))File.Replace(tmp,ico,null);else File.Move(tmp,ico);}finally{if(File.Exists(tmp))File.Delete(tmp);}
 }
}
class Native {
 [StructLayout(LayoutKind.Sequential)] public struct SIZE{public int cx,cy;}
 [ComImport,InterfaceType(ComInterfaceType.InterfaceIsIUnknown),Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")] interface ImageFactory{[PreserveSig]int GetImage(SIZE s,int flags,out IntPtr hb);}
 [DllImport("shell32.dll",CharSet=CharSet.Unicode,PreserveSig=true)]static extern int SHCreateItemFromParsingName(string path,IntPtr bc,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out ImageFactory obj);
 [DllImport("shell32.dll",CharSet=CharSet.Unicode,EntryPoint="SHDefExtractIconW")]static extern int SHDefExtractIcon(string s,int idx,uint flags,out IntPtr large,out IntPtr small,uint sizes);
 [DllImport("user32.dll")]static extern bool DestroyIcon(IntPtr h); [DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr h);
 [StructLayout(LayoutKind.Sequential)] public struct Header {public uint size;public int w,h;public ushort planes,bits;public uint comp,bytes;public int x,y;public uint used,important;}
 [DllImport("gdi32.dll")]static extern int GetDIBits(IntPtr dc,IntPtr bmp,uint start,uint lines,[Out]byte[] bytes,ref Header h,uint kind);
 [DllImport("user32.dll")]static extern IntPtr GetDC(IntPtr h);[DllImport("user32.dll")]static extern int ReleaseDC(IntPtr h,IntPtr dc);
 public static BitmapSource ShellImage(string p,int n){ImageFactory f=null;IntPtr hb=IntPtr.Zero,dc=IntPtr.Zero;try{Guid id=typeof(ImageFactory).GUID;if(SHCreateItemFromParsingName(p,IntPtr.Zero,ref id,out f)!=0||f==null||f.GetImage(new SIZE{cx=n,cy=n},5,out hb)!=0||hb==IntPtr.Zero)return null;var temp=Imaging.CreateBitmapSourceFromHBitmap(hb,IntPtr.Zero,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());int w=temp.PixelWidth,h=temp.PixelHeight;var a=new byte[w*h*4];Header header=new Header{size=40,w=w,h=-h,planes=1,bits=32};dc=GetDC(IntPtr.Zero);if(GetDIBits(dc,hb,0,(uint)h,a,ref header,0)==0)return null;if(!Enumerable.Range(0,w*h).Any(i=>a[i*4+3]!=0)){temp.Freeze();return temp;}var bm=BitmapSource.Create(w,h,96,96,PixelFormats.Pbgra32,null,a,w*4);bm.Freeze();return bm;}finally{if(dc!=IntPtr.Zero)ReleaseDC(IntPtr.Zero,dc);if(hb!=IntPtr.Zero)DeleteObject(hb);if(f!=null)Marshal.FinalReleaseComObject(f);}}
 public static BitmapSource Resource(string p,int idx){IntPtr l=IntPtr.Zero,s=IntPtr.Zero;try{if(SHDefExtractIcon(p,idx,0,out l,out s,(uint)(80|(32<<16)))!=0||l==IntPtr.Zero)return null;var b=Imaging.CreateBitmapSourceFromHIcon(l,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());b.Freeze();return b;}finally{if(l!=IntPtr.Zero)DestroyIcon(l);if(s!=IntPtr.Zero)DestroyIcon(s);}}
 public static BitmapSource Small(string p){using(Icon icon=Icon.ExtractAssociatedIcon(p)){if(icon==null)return null;var b=Imaging.CreateBitmapSourceFromHIcon(icon.Handle,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());b.Freeze();return b;}}
}