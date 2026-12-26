using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Forms=System.Windows.Forms;
using Path=System.IO.Path;

class Importer {
 static readonly string[] Reserved={"AI","游戏","影音创作","网络网盘","通讯办公","系统与开发工具","应用库"};
 public static bool IsShortcut(string p){string e=Path.GetExtension(p);return String.Equals(e,".lnk",StringComparison.OrdinalIgnoreCase)||String.Equals(e,".url",StringComparison.OrdinalIgnoreCase);}
 public static bool IsDesktop(string p){string d=Path.GetDirectoryName(p);return String.Equals(d,Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),StringComparison.OrdinalIgnoreCase)||String.Equals(d,Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),StringComparison.OrdinalIgnoreCase);}
 public static string Sha(string p){using(var s=File.OpenRead(p))using(var h=SHA256.Create()){return BitConverter.ToString(h.ComputeHash(s)).Replace("-","");}}
 static void Plain(string p){if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)throw new IOException("不支持重解析点");}
 public static string MoveIn(string candidate,string group){string src=Path.GetFullPath(candidate.Trim('"'));if(!Path.IsPathRooted(candidate)||src.Length<3||src[1]!=':'||!IsDesktop(src)||!IsShortcut(src)||!File.Exists(src))throw new IOException("只接受桌面上的 .lnk 或 .url 快捷方式");Plain(src);Plain(Path.GetDirectoryName(src));Plain(group);
 string name=Path.GetFileName(src);if(Reserved.Contains(Path.GetFileNameWithoutExtension(name),StringComparer.CurrentCultureIgnoreCase)||Library.GroupHomes().Any(h=>String.Equals(Library.NameAt(h),Path.GetFileNameWithoutExtension(name),StringComparison.OrdinalIgnoreCase)))throw new IOException("不能把分类入口拖入分类");
 string[] spec=ShortcutIdentity.Read(src,true);
 if(Library.IsGroupLauncher(spec[0]))throw new IOException("不能把分类入口拖入分类");
 string dest=Path.Combine(group,name);if(File.Exists(dest)||Directory.Exists(dest))throw new IOException("同名快捷方式已存在，原件保留");
 string hash=Sha(src);string parent=Path.Combine(Path.GetDirectoryName(group),"导入备份");Directory.CreateDirectory(parent);Plain(parent);string journal=Path.Combine(parent,DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,10));Directory.CreateDirectory(journal);string archive=Path.Combine(journal,name),backup=Path.Combine(journal,"已校验副本"+Path.GetExtension(name)),receipt=Path.Combine(journal,"移入记录.tsv");
 File.WriteAllLines(receipt,new[]{src+"\t"+dest+"\t"+archive+"\t"+hash},Encoding.UTF8);
 bool copied=false,moved=false;
 try{File.Copy(src,backup,false);if(Sha(backup)!=hash)throw new IOException("备份校验失败");File.Copy(src,dest,false);copied=true;ShortcutIdentity.Same(src,dest,hash,spec);File.Move(src,archive);moved=true;if(Sha(archive)!=hash||Sha(dest)!=hash)throw new IOException("归档校验失败");File.WriteAllText(Path.Combine(journal,"成功.txt"),DateTime.Now.ToString("s"),Encoding.UTF8);ShellRefresh.Removed(src);return name;}
 catch{if(moved&&!File.Exists(src)&&File.Exists(archive)&&Sha(archive)==hash)File.Move(archive,src);if(copied&&File.Exists(dest)&&Sha(dest)==hash){var temp=Path.Combine(journal,"未移入副本"+Path.GetExtension(name));if(!File.Exists(temp))File.Move(dest,temp);}throw;}
 }
 public static string Run(string[] paths){var errors=new List<string>();bool changed=false;string before=Library.Preview(Library.Root);foreach(var arg in paths){try{var n=MoveIn(arg,Library.Root);changed=true;}catch(Exception ex){errors.Add(Path.GetFileName(arg)+"："+ex.Message);}}if(changed){try{if(Library.Preview(Library.Root)!=before)Library.RefreshFold(Library.Root);}catch{}}return String.Join("\n",errors);}
}

class ImportNotice:Window{
 public ImportNotice(string message){Title="快捷方式未移入";WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;AllowsTransparency=true;ShowInTaskbar=false;Topmost=true;Background=Brushes.Transparent;Width=370;MaxHeight=270;SizeToContent=SizeToContent.Height;
 var box=new Border{CornerRadius=new CornerRadius(19),Padding=new Thickness(20,14,20,16),Background=new SolidColorBrush(Color.FromArgb(248,242,246,250)),BorderBrush=Brushes.White,BorderThickness=new Thickness(1)};var stack=new StackPanel();stack.Children.Add(new TextBlock{Text="部分快捷方式未移入",FontSize=17,FontWeight=FontWeights.SemiBold,Foreground=new SolidColorBrush(Color.FromRgb(32,47,63)),Margin=new Thickness(0,0,0,8)});
 stack.Children.Add(new TextBlock{Text=message,TextWrapping=TextWrapping.Wrap,FontSize=13,MaxHeight=160,Foreground=new SolidColorBrush(Color.FromRgb(65,84,108))});box.Child=stack;Content=box;WindowStartupLocation=WindowStartupLocation.CenterScreen;MouseDown+=delegate{Close();};PreviewKeyDown+=delegate(object s,KeyEventArgs e){if(e.Key==Key.Escape)Close();};Loaded+=delegate{var t=new DispatcherTimer{Interval=TimeSpan.FromSeconds(4)};t.Tick+=delegate{t.Stop();Close();};t.Start();};}
}
