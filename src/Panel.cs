using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Security.Principal;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Windows.Shell;
using System.Windows.Automation;
using Forms=System.Windows.Forms;
using Drawing=System.Drawing;
using Path=System.IO.Path;

public class PanelWindow:Window {
 static bool Profile;
 static readonly Stopwatch ProfileClock=Stopwatch.StartNew();
 static double processAgeAtEntry;
 static readonly List<string> ProfileMarks=new List<string>();
 static void Mark(string stage){if(Profile)ProfileMarks.Add(stage+"="+(processAgeAtEntry+ProfileClock.Elapsed.TotalMilliseconds).ToString("F1",System.Globalization.CultureInfo.InvariantCulture));}
 static void WriteProfile(){if(!Profile)return;try{File.WriteAllLines(Path.Combine(Library.Home,"open-profile.txt"),ProfileMarks,EncodingUtf8());}catch{}}
 static System.Text.Encoding EncodingUtf8(){return new System.Text.UTF8Encoding(false);}
 long renderTicks=0;List<double> frameIntervals=new List<double>();
 void ProfileFrame(object sender,EventArgs args){if(!Profile)return;long t=Stopwatch.GetTimestamp();if(renderTicks!=0)frameIntervals.Add((t-renderTicks)*1000.0/Stopwatch.Frequency);renderTicks=t;if(frameIntervals.Count==0)Mark("FirstCompositionFrame");}
 void FinishProfile(){if(!Profile)return;CompositionTarget.Rendering-=ProfileFrame;var frames=frameIntervals.ToArray();Array.Sort(frames);ProfileMarks.Add("Frames="+frames.Length);if(frames.Length>0){ProfileMarks.Add("FrameMedianMS="+frames[frames.Length/2].ToString("F1"));ProfileMarks.Add("FrameP95MS="+frames[(int)Math.Floor((frames.Length-1)*.95)].ToString("F1"));ProfileMarks.Add("FrameMaxMS="+frames[frames.Length-1].ToString("F1"));}ProfileMarks.Add("Tier="+(RenderCapability.Tier>>16));ProfileMarks.Add("RenderMode="+RenderOptions.ProcessRenderMode);ProfileMarks.Add("CPUms="+Process.GetCurrentProcess().TotalProcessorTime.TotalMilliseconds.ToString("F1"));WriteProfile();}
 [DllImport("dwmapi.dll")] static extern int DwmFlush();[DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);
 [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
 [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
 [DllImport("user32.dll",SetLastError=true)]static extern IntPtr SetWindowsHookEx(int type,MouseHook fn,IntPtr mod,uint thread);
 [DllImport("user32.dll")]static extern bool UnhookWindowsHookEx(IntPtr hook);
 [DllImport("user32.dll")]static extern IntPtr CallNextHookEx(IntPtr hook,int code,IntPtr msg,IntPtr data);
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern IntPtr GetModuleHandle(string name);
 [DllImport("user32.dll",EntryPoint="GetWindowLongPtrW")]static extern IntPtr GetWindowLongPtr(IntPtr h,int index);
 [DllImport("user32.dll",EntryPoint="SetWindowLongPtrW")]static extern IntPtr SetWindowLongPtr(IntPtr h,int index,IntPtr value);
 [StructLayout(LayoutKind.Sequential)]struct MousePoint{public int x,y;}
 delegate IntPtr MouseHook(int code,IntPtr msg,IntPtr data);
 MouseHook mouseHook;
 IntPtr hook=IntPtr.Zero;
 void StartMouseMonitor(){mouseHook=MouseObserved;hook=SetWindowsHookEx(14,mouseHook,GetModuleHandle(null),0);}
 void StopMouseMonitor(){if(hook!=IntPtr.Zero){UnhookWindowsHookEx(hook);hook=IntPtr.Zero;}}
 IntPtr MouseObserved(int code,IntPtr msg,IntPtr data){if(code>=0&&armed&&!closing&&!busy&&(msg.ToInt64()==0x201||msg.ToInt64()==0x204||msg.ToInt64()==0x207)){try{MousePoint p=(MousePoint)Marshal.PtrToStructure(data,typeof(MousePoint));if(!InsidePlate(new Point(p.x,p.y)))Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(Dismiss));}catch{}}return CallNextHookEx(IntPtr.Zero,code,msg,data);}
 void ClickThrough(){if(hwnd!=IntPtr.Zero){long style=GetWindowLongPtr(hwnd,-20).ToInt64();SetWindowLongPtr(hwnd,-20,new IntPtr(style|0x20L));}}
 static EventWaitHandle Handoff;
 static bool Down(int key){return (GetAsyncKeyState(key)&0x8000)!=0;}
 IntPtr hwnd=IntPtr.Zero;
 DispatcherTimer inputTimer;
 ScaleTransform popScale=new ScaleTransform(.72,.72);TranslateTransform popShift=new TranslateTransform();double travelX,travelY;
 bool armed=false,hadFocus=false,lastLeft=false,lastRight=false;
 Point anchor;
 static readonly Dictionary<string,SolidColorBrush> brushes=new Dictionary<string,SolidColorBrush>();static SolidColorBrush B(string v){SolidColorBrush b;if(brushes.TryGetValue(v,out b))return b;uint n=UInt32.Parse(v.Substring(1),System.Globalization.NumberStyles.HexNumber,System.Globalization.CultureInfo.InvariantCulture);b=new SolidColorBrush(v.Length==7?Color.FromRgb((byte)(n>>16),(byte)(n>>8),(byte)n):Color.FromArgb((byte)(n>>24),(byte)(n>>16),(byte)(n>>8),(byte)n));b.Freeze();brushes.Add(v,b);return b;}
 static readonly Brush Ink=B("#162941"),Sub=B("#455D72"),Faint=B("#60788D"),Clear=Brushes.Transparent;
 internal List<Entry> All,Filtered,global; int iconGeneration,pendingGeneration;bool initialRendered;List<Tuple<Entry,Image>> pendingIcons;Thread iconWorker;readonly object iconLock=new object();readonly AutoResetEvent iconSignal=new AutoResetEvent(false);List<Tuple<Entry,Image>> iconRequest;int iconRequestGeneration;volatile bool iconStop;Dictionary<double,ControlTemplate> templates=new Dictionary<double,ControlTemplate>(); int page=0,cols=4,rows=3;public string Folder;
 Grid shell=new Grid(),content=new Grid(),searchGrid=new Grid();UniformGrid tiles=new UniformGrid();StackPanel dots=new StackPanel();TextBox search=new TextBox();TextBlock hint,status;Button prev,next; Border chrome;int per{get{return rows*cols;}} int pages {get{return Math.Max(1,(Filtered.Count+per-1)/per);}} bool ready,closing,busy,dragging,dragConsumed,cancelDrag;DateTime lastWheel=DateTime.MinValue;
 FontFamily ui=new FontFamily("Segoe UI, Microsoft YaHei UI");FontFamily glyphs=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
 static CubicEase Ease(){return new CubicEase{EasingMode=EasingMode.EaseOut};}
 static void Animate(Animatable o,DependencyProperty p,double a,double b,int ms){o.BeginAnimation(p,new DoubleAnimation(a,b,TimeSpan.FromMilliseconds(ms)){EasingFunction=Ease()});}
 static void Fade(UIElement e,double a,double b,int t){e.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(a,b,TimeSpan.FromMilliseconds(t)){EasingFunction=Ease()});}
 TextBlock T(string s,double n,Brush c,FontWeight weight){return new TextBlock{Text=s,FontFamily=ui,FontSize=n,Foreground=c,FontWeight=weight,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};}
 static void Put(Grid g,UIElement e,int r,int c){Grid.SetColumn(e,c);Grid.SetRow(e,r);g.Children.Add(e);}
 static void Row(Grid g,double h){g.RowDefinitions.Add(new RowDefinition{Height=h<0?new GridLength(1,GridUnitType.Star):new GridLength(h)});}
 static void Col(Grid g,double w){g.ColumnDefinitions.Add(new ColumnDefinition{Width=w<0?new GridLength(1,GridUnitType.Star):new GridLength(w)});}
 ControlTemplate ButtonStyle(double rad){ControlTemplate prior;if(templates.TryGetValue(rad,out prior))return prior;var tmp=new ControlTemplate(typeof(Button));var bor=new FrameworkElementFactory(typeof(Border));bor.Name="plate";bor.SetValue(Border.CornerRadiusProperty,new CornerRadius(rad));bor.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));bor.SetValue(Border.SnapsToDevicePixelsProperty,true);var host=new FrameworkElementFactory(typeof(ContentPresenter));host.SetValue(FrameworkElement.HorizontalAlignmentProperty,HorizontalAlignment.Stretch);host.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);bor.AppendChild(host);tmp.VisualTree=bor;var hover=new Trigger{Property=UIElement.IsMouseOverProperty,Value=true};hover.Setters.Add(new Setter(Border.BackgroundProperty,B("#86FFFFFF"),"plate"));tmp.Triggers.Add(hover);var key=new Trigger{Property=UIElement.IsKeyboardFocusedProperty,Value=true};key.Setters.Add(new Setter(Border.BackgroundProperty,B("#A4D7EFFD"),"plate"));tmp.Triggers.Add(key);var down=new Trigger{Property=ButtonBase.IsPressedProperty,Value=true};down.Setters.Add(new Setter(Border.BackgroundProperty,B("#B4CCDFEE"),"plate"));tmp.Triggers.Add(down);templates.Add(rad,tmp);return tmp;}
 Button ButtonOf(object part,string label,Action act,double size=0){var b=new Button{Content=part,Background=Clear,Template=ButtonStyle(size>0?size/2:15),Cursor=Cursors.Hand,FocusVisualStyle=null,ToolTip=label,Padding=new Thickness(0),IsTabStop=true};AutomationProperties.SetName(b,label);if(size>0){b.Width=size;b.Height=size;}b.Click+=delegate {act();};return b;}
 TextBlock G(string code,double size,Brush ink){var t=T(code,size,ink,FontWeights.Normal);t.FontFamily=glyphs;t.HorizontalAlignment=HorizontalAlignment.Center;return t;}
 Border Round(double r,Brush bg,UIElement child){return new Border{Background=bg,CornerRadius=new CornerRadius(r),Child=child};}
 public PanelWindow(string folder){Mark("PanelStart");Folder=folder;All=Library.Load(folder);Mark("LoadComplete");Filtered=All.ToList();Title=Library.GroupName;Name="PocketLibrary";WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;ShowInTaskbar=false;WindowStartupLocation=WindowStartupLocation.Manual;Background=B("#F3F6FA");FontFamily=ui;UseLayoutRounding=true;SnapsToDevicePixels=true;AllowsTransparency=false;ShowActivated=true;Topmost=true;
 var scr=Forms.Screen.FromPoint(Forms.Cursor.Position);double dx=1;using(var g=Drawing.Graphics.FromHwnd(IntPtr.Zero)){dx=g.DpiX/96.0;}double sw=scr.WorkingArea.Width/dx,sh=scr.WorkingArea.Height/dx;cols=sw<490?3:4;rows=sh<484?2:Math.Min(3,Math.Max(2,(All.Count+cols-1)/cols));Width=Math.Min(cols==3?345:434,sw-14);Height=Math.Min(rows==2?354:444,sh-14);
 SourceInitialized+=delegate{Mark("SourceInitialized");hwnd=new WindowInteropHelper(this).Handle;var src=HwndSource.FromHwnd(hwnd);src.CompositionTarget.BackgroundColor=Color.FromRgb(243,246,250);try{int round=2;DwmSetWindowAttribute(hwnd,33,ref round,4);}catch{}Position(src);};
 Build();Render();Mark("BuildComplete");if(Profile)CompositionTarget.Rendering+=ProfileFrame;PreviewKeyDown+=OnKey;PreviewMouseWheel+=delegate(object s,MouseWheelEventArgs e){if((DateTime.UtcNow-lastWheel).TotalMilliseconds<190)return;lastWheel=DateTime.UtcNow;Change(page+(e.Delta<0?1:-1));e.Handled=true;};
 ContentRendered+=delegate{Mark("ContentRendered");if(Profile){var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(650)};timer.Tick+=delegate{timer.Stop();FinishProfile();Dismiss();};timer.Start();}
  Activate();Focus();SetForegroundWindow(hwnd);
  ready=true;Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(delegate{if(!closing&&!initialRendered)Render();}));if(pendingIcons!=null){Hydrate(pendingGeneration,pendingIcons,0);pendingIcons=null;}hadFocus=GetForegroundWindow()==hwnd;lastLeft=Down(1);lastRight=Down(2);
  StartMouseMonitor();inputTimer=new DispatcherTimer(DispatcherPriority.Input){Interval=TimeSpan.FromMilliseconds(hook==IntPtr.Zero?15:35)};inputTimer.Tick+=MonitorInput;inputTimer.Start();

 };
 Activated+=delegate{hadFocus=true;};
 Deactivated+=delegate{if(ready&&!busy&&!closing&&hadFocus)Dismiss();};
 Closed+=delegate{if(Profile){Mark("Closed");FinishProfile();}StopMouseMonitor();if(inputTimer!=null)inputTimer.Stop();iconStop=true;iconSignal.Set();};
 }
 void MonitorInput(object sender,EventArgs e){
  if(closing)return;
  if(Handoff!=null&&Handoff.WaitOne(0)){if(dragging){cancelDrag=true;return;}Dismiss();return;}
  bool l=Down(1),r=Down(2);
  if(!armed){if(!l&&!r)armed=true;lastLeft=l;lastRight=r;return;}
  if(hook==IntPtr.Zero&&!busy&&((l&&!lastLeft)||(r&&!lastRight))&&!InsidePlate()){Dismiss();return;}
  lastLeft=l;lastRight=r;
  if(dragging)return;if(Down(27)){Dismiss();return;}
  IntPtr fg=GetForegroundWindow();if(fg==hwnd)hadFocus=true;else if(hadFocus&&!busy){Dismiss();}
 }
 bool InsidePlate(){var c=Forms.Cursor.Position;return InsidePlate(new Point(c.X,c.Y));} bool InsidePlate(Point screen){try{Point p=chrome.PointFromScreen(screen);double w=chrome.ActualWidth,h=chrome.ActualHeight;double rad=26;if(p.X<0||p.Y<0||p.X>w||p.Y>h)return false;double x=p.X<rad?rad-p.X:p.X>w-rad?p.X-(w-rad):0;double y=p.Y<rad?rad-p.Y:p.Y>h-rad?p.Y-(h-rad):0;return x*x+y*y<=rad*rad;}catch{return true;}}
 void Position(HwndSource src){var cur=Forms.Cursor.Position;var a=Forms.Screen.FromPoint(cur).WorkingArea;var tr=src.CompositionTarget.TransformFromDevice;Point p=tr.Transform(new Point(cur.X,cur.Y));Point lo=tr.Transform(new Point(a.Left,a.Top)),hi=tr.Transform(new Point(a.Right,a.Bottom));double x=p.X-Width*.5,y=p.Y+36;
 if(y+Height>hi.Y-8){y=p.Y-Height-36;if(y<lo.Y+8){y=p.Y-Height*.5;x=p.X+38;if(x+Width>hi.X-8)x=p.X-Width-38;}}
 Left=Math.Max(lo.X+8,Math.Min(hi.X-Width-8,x));Top=Math.Max(lo.Y+8,Math.Min(hi.Y-Height-8,y));
 anchor=new Point(Math.Max(0,Math.Min(1,(p.X-Left)/Width)),Math.Max(0,Math.Min(1,(p.Y-Top)/Height)));chrome.RenderTransformOrigin=anchor;travelX=p.X<Left?-14:p.X>Left+Width?14:0;travelY=p.Y<Top?-14:p.Y>Top+Height?14:0;popShift.X=travelX;popShift.Y=travelY;
 }
 void Build(){var material=new LinearGradientBrush();material.StartPoint=new Point(0,0);material.EndPoint=new Point(1,1);material.GradientStops.Add(new GradientStop(Color.FromRgb(245,248,250),0));material.GradientStops.Add(new GradientStop(Color.FromRgb(235,240,246),0.56));material.GradientStops.Add(new GradientStop(Color.FromRgb(222,230,240),1));chrome=Round(26,material,shell);chrome.BorderThickness=new Thickness(1.1);chrome.BorderBrush=B("#C7FFFFFF");chrome.SnapsToDevicePixels=false;chrome.Opacity=1;Content=chrome;
 content.Margin=new Thickness(22,16,22,10);shell.Children.Add(content);Row(content,47);Row(content,40);Row(content,9);Row(content,-1);Row(content,34);
 var head=new Grid();Col(head,-1);Col(head,36);Col(head,36);Put(content,head,0,0);var title=T(Library.GroupName,25,Ink,FontWeights.SemiBold);title.Margin=new Thickness(4,0,0,2);Put(head,title,0,0);
 var manage=ButtonOf(G("\uE8B7",16,Sub),"管理快捷方式",delegate{Open(Folder);},32);manage.Background=B("#66FFFFFF");Put(head,manage,0,1);var close=ButtonOf(G("\uE8BB",12,Sub),"关闭 (Esc)",Dismiss,32);close.Background=B("#66FFFFFF");Put(head,close,0,2);
 var field=Round(15,B("#85FFFFFF"),searchGrid);field.BorderThickness=new Thickness(1);field.BorderBrush=B("#AEFFFFFF");field.Margin=new Thickness(1,2,1,4);Put(content,field,1,0);Col(searchGrid,36);Col(searchGrid,-1);Put(searchGrid,G("\uE721",14,Faint),0,0);hint=T("搜索全部分类",12.5,Faint,FontWeights.Normal);hint.IsHitTestVisible=false;Put(searchGrid,hint,0,1);search.Background=Clear;search.BorderThickness=new Thickness(0);search.Foreground=Ink;search.FontFamily=ui;search.FontSize=13;search.VerticalContentAlignment=VerticalAlignment.Center;search.Padding=new Thickness(0);search.Margin=new Thickness(0,0,8,0);search.CaretBrush=Ink;search.FocusVisualStyle=null;AutomationProperties.SetName(search,"搜索全部分类");Put(searchGrid,search,0,1);
 search.TextChanged+=delegate{string q=search.Text.Trim();hint.Visibility=q.Length==0?Visibility.Visible:Visibility.Collapsed;if(q.Length==0)Filtered=All.ToList();else{if(global==null)global=Library.Global(All);Filtered=global.Where(x=>x.Name.IndexOf(q,StringComparison.CurrentCultureIgnoreCase)>=0||x.Label.IndexOf(q,StringComparison.CurrentCultureIgnoreCase)>=0||x.Group.IndexOf(q,StringComparison.CurrentCultureIgnoreCase)>=0).ToList();}page=0;Render();};
 var body=new Grid();Put(content,body,3,0);tiles.Rows=rows;tiles.Columns=cols;body.Children.Add(tiles);status=T("",14,Sub,FontWeights.Normal);status.HorizontalAlignment=HorizontalAlignment.Center;body.Children.Add(status);
 var foot=new Grid();Col(foot,33);Col(foot,-1);Col(foot,33);Put(content,foot,4,0);dots.Orientation=Orientation.Horizontal;dots.HorizontalAlignment=HorizontalAlignment.Center;dots.VerticalAlignment=VerticalAlignment.Center;Put(foot,dots,0,1);prev=ButtonOf(G("\uE76B",12,Sub),"上一页",delegate{Change(page-1);},28);next=ButtonOf(G("\uE76C",12,Sub),"下一页",delegate{Change(page+1);},28);Put(foot,prev,0,0);Put(foot,next,0,2);}
 void Render(){int generation=++iconGeneration;var fill=new List<Tuple<Entry,Image>>();tiles.Children.Clear();status.Text=Filtered.Count==0?"没有找到应用":"";bool searching=search.Text.Trim().Length>0;foreach(var e in Filtered.Skip(page*per).Take(per)){var st=new StackPanel{VerticalAlignment=VerticalAlignment.Center};var im=new Image{Source=e.Icon??Placeholder(),Height=42,Width=42,Stretch=Stretch.Uniform,SnapsToDevicePixels=true};RenderOptions.SetBitmapScalingMode(im,BitmapScalingMode.HighQuality);if(e.Icon==null)fill.Add(Tuple.Create(e,im));var appIcon=Round(14,B("#96FFFFFF"),im);appIcon.Height=51;appIcon.Width=51;appIcon.Padding=new Thickness(4);appIcon.BorderBrush=B("#AEFFFFFF");appIcon.BorderThickness=new Thickness(0.7);st.Children.Add(appIcon);var t=T(e.Label,12,Ink,FontWeights.Medium);t.TextAlignment=TextAlignment.Center;t.Margin=new Thickness(2,5,2,0);st.Children.Add(t);if(searching){var group=T(e.Group,10,Faint,FontWeights.Normal);group.TextAlignment=TextAlignment.Center;group.Margin=new Thickness(1,1,1,0);st.Children.Add(group);}var b=ButtonOf(st,searching?e.Name+" · "+e.Group:e.Name,delegate{if(!dragConsumed)Open(e.File);});AttachDrag(b,e);b.Margin=new Thickness(1,1,1,1);tiles.Children.Add(b);}
 dots.Children.Clear();if(pages>1)for(int i=0;i<pages;i++){int j=i;var line=Round(4,i==page?B("#496478"):B("#6C8C9FAB"),null);line.Width=i==page?18:6;line.Height=6;var b=ButtonOf(line,"第 "+(i+1)+" 页",delegate{Change(j);});b.Width=i==page?28:20;b.Height=22;b.HorizontalContentAlignment=HorizontalAlignment.Center;dots.Children.Add(b);}prev.IsEnabled=page>0;next.IsEnabled=page+1<pages;prev.Opacity=prev.IsEnabled?1:0.22;next.Opacity=next.IsEnabled?1:0.22;prev.Visibility=next.Visibility=pages>1?Visibility.Visible:Visibility.Collapsed;if(!initialRendered){initialRendered=true;}QueueIcons(generation,fill);}
 void QueueIcons(int generation,List<Tuple<Entry,Image>> list){if(!ready){pendingIcons=list;pendingGeneration=generation;return;}Hydrate(generation,list,0);}
 static ImageSource fallbackIcon;
 static ImageSource Placeholder(){if(fallbackIcon!=null)return fallbackIcon;var geo=new GeometryGroup();geo.Children.Add(new RectangleGeometry(new Rect(3,3,26,26),5,5));geo.Children.Add(new RectangleGeometry(new Rect(9,9,14,14),2,2));var image=new DrawingImage(new GeometryDrawing(B("#AFC5D6"),new Pen(B("#708FA8"),1),geo));image.Freeze();return fallbackIcon=image;}
 void Hydrate(int generation,List<Tuple<Entry,Image>> list,int at){
  if(list.Count==0||closing)return;
  lock(iconLock){iconRequest=list;iconRequestGeneration=generation;if(iconWorker==null){iconWorker=new Thread(IconLoop){IsBackground=true,Name="Folder Icon STA"};iconWorker.SetApartmentState(ApartmentState.STA);iconWorker.Start();}}
  iconSignal.Set();
 }
 void IconLoop(){
  try{while(!iconStop){iconSignal.WaitOne();if(iconStop)break;List<Tuple<Entry,Image>> list;int generation;lock(iconLock){list=iconRequest;generation=iconRequestGeneration;iconRequest=null;}if(list==null)continue;
   foreach(var pair in list){if(iconStop||generation!=Volatile.Read(ref iconGeneration))break;
    try{var source=new Entry(pair.Item1.File,pair.Item1.GroupHome,pair.Item1.Group);if(!Library.TryCached(source))Library.Get(source,true);if(source.Icon==null)continue;
     var bitmap=source.Icon;Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(delegate{if(!closing&&generation==iconGeneration){pair.Item1.Icon=bitmap;pair.Item2.Source=bitmap;}}));
    }catch{}
   }
  }}catch{}finally{iconSignal.Dispose();}
 }
 void AttachDrag(Button b,Entry entry){
  Point start=new Point();bool down=false;
  b.PreviewMouseLeftButtonDown+=delegate(object s,MouseButtonEventArgs e){dragConsumed=false;down=true;start=e.GetPosition(b);};
  b.PreviewMouseLeftButtonUp+=delegate{down=false;};
  b.PreviewMouseMove+=delegate(object s,MouseEventArgs e){if(!down||dragging||busy||closing||e.LeftButton!=MouseButtonState.Pressed)return;Point now=e.GetPosition(b);if(Math.Abs(now.X-start.X)<SystemParameters.MinimumHorizontalDragDistance&&Math.Abs(now.Y-start.Y)<SystemParameters.MinimumVerticalDragDistance)return;down=false;dragConsumed=true;e.Handled=true;DragOut(b,entry);};
 }
 void DragOut(Button b,Entry entry){
  ExportTicket t=null;bool committed=false,allowDrop=false;dragging=true;busy=true;cancelDrag=false;
  try{
   string actualFolder=entry.Folder;string before=Library.Preview(actualFolder);t=Exporter.Prepare(entry.File,actualFolder);
   var data=new DataObject();data.SetData(DataFormats.FileDrop,new[]{t.Staged},true);
   data.SetData("Preferred DropEffect",new MemoryStream(BitConverter.GetBytes(1)),false);
   QueryContinueDragEventHandler query=delegate(object s,QueryContinueDragEventArgs e){
    if(e.EscapePressed||cancelDrag){allowDrop=false;e.Action=DragAction.Cancel;e.Handled=true;return;}
    if((e.KeyStates&DragDropKeyStates.LeftMouseButton)==0){allowDrop=t.Free&&DesktopDropPoint.IsBlank();e.Action=allowDrop?DragAction.Drop:DragAction.Cancel;e.Handled=true;}
   };
   b.ReleaseMouseCapture();
   DragDrop.AddQueryContinueDragHandler(b,query);
   DragDropEffects result;
   try{result=DragDrop.DoDragDrop(b,data,DragDropEffects.Copy);}finally{DragDrop.RemoveQueryContinueDragHandler(b,query);}
   committed=Exporter.Complete(t,allowDrop&&result==DragDropEffects.Copy);
   if(committed){Dismiss();try{if(before!=Library.Preview(actualFolder))Library.RefreshFold(actualFolder);}catch{}}
  }catch(Exception ex){status.Text=ex.Message;status.ToolTip=ex.Message;}
  finally{Exporter.Clean(t);dragging=false;busy=false;if(cancelDrag&&!closing)Dismiss();if(!committed&&!closing){hadFocus=GetForegroundWindow()==hwnd;}}
 }
 void Change(int n){if(n<0||n>=pages||n==page)return;int d=n>page?12:-12;page=n;Render();var mv=new TranslateTransform(d,0);tiles.RenderTransform=mv;Animate(mv,TranslateTransform.XProperty,d,0,145);Fade(tiles,0.6,1,120);}
 void OnKey(object s,KeyEventArgs e){if(dragging)return;if(e.Key==Key.Escape){Dismiss();e.Handled=true;}else if(e.Key==Key.PageDown||(e.Key==Key.Right&&!search.IsKeyboardFocused)){Change(page+1);e.Handled=true;}else if(e.Key==Key.PageUp||(e.Key==Key.Left&&!search.IsKeyboardFocused)){Change(page-1);e.Handled=true;}else if(e.Key==Key.Enter&&search.IsKeyboardFocused&&Filtered.Count>0){Open(Filtered[0].File);e.Handled=true;}else if(e.Key==Key.F&&Keyboard.Modifiers==ModifierKeys.Control){search.Focus();search.SelectAll();e.Handled=true;}}
 protected override void OnPreviewTextInput(TextCompositionEventArgs e){base.OnPreviewTextInput(e);if(!search.IsKeyboardFocusWithin&&e.Text.Length>0&&!Char.IsControl(e.Text[0])&&Keyboard.Modifiers==ModifierKeys.None){search.Focus();search.Text=e.Text;search.CaretIndex=search.Text.Length;e.Handled=true;}}
 void Open(string path){if(busy||closing)return;busy=true;try{NativeLaunch.Open(path,hwnd);Dismiss();}catch(Exception ex){status.Text="打不开这个快捷方式";status.ToolTip=ex.Message;}finally{busy=false;}}
 void Dismiss(){if(closing)return;if(dragging&&!busy){cancelDrag=true;return;}closing=true;++iconGeneration;StopMouseMonitor();if(inputTimer!=null)inputTimer.Stop();IsHitTestVisible=false;ClickThrough();Close();}
 static bool Acquire(Mutex m,int ms){try{return m.WaitOne(ms);}catch(AbandonedMutexException){return true;}}
 [STAThread]public static int Main(string[] args){
 try{
  string a=args.Length>0?args[0]:"";
  if(a=="--validate-link"){if(args.Length!=2||!Importer.IsShortcut(args[1])||!File.Exists(args[1]))return 2;try{ShortcutIdentity.Read(args[1],true);return 0;}catch{return 3;}}
  string folder=Library.Root;
 Profile=args.Length==0&&File.Exists(Path.Combine(Library.Home,"profile-once.flag"));
 if(Profile){processAgeAtEntry=(DateTime.Now-Process.GetCurrentProcess().StartTime).TotalMilliseconds-ProfileClock.Elapsed.TotalMilliseconds;Mark("Main");}
  if(a=="--refresh-icons"){var app=new Application();var list=Library.Load(folder);Library.MakeIcon(list);ShellRefresh.GroupIcon();return 0;}
  bool incoming=args.Length>0;Application gui=null;PanelWindow panel=null;
  string id=WindowsIdentity.GetCurrent().User.Value;string key=@"Local\PhoneStyleDesktopFolders."+id;
  using(var gate=new Mutex(false,key+".gate"))using(var active=new Mutex(false,key+".active"))using(var handoff=new EventWaitHandle(false,EventResetMode.AutoReset,key+".handoff")){
   if(!Acquire(gate,1800))return 4;bool owned=false;
   try{if(!Acquire(active,0)){handoff.Set();if(!incoming){gui=new Application{ShutdownMode=ShutdownMode.OnMainWindowClose};panel=new PanelWindow(folder);}if(!Acquire(active,2200))return 5;}owned=true;handoff.Reset();Handoff=handoff;}finally{gate.ReleaseMutex();}
   try{
    if(incoming){string warning=Importer.Run(args);if(warning.Length==0)return 0;gui=new Application{ShutdownMode=ShutdownMode.OnMainWindowClose};gui.Run(new ImportNotice(warning));return 3;}
    if(gui==null)gui=new Application{ShutdownMode=ShutdownMode.OnMainWindowClose};
    if(panel==null)panel=new PanelWindow(folder);
    Mark("RunGUI");return gui.Run(panel);
   }finally{Handoff=null;if(owned)active.ReleaseMutex();}
  }
 }catch(Exception ex){try{File.WriteAllText(Path.Combine(Library.Home,"launcher-error.txt"),ex.ToString());}catch{}return 2;}
 }
}
