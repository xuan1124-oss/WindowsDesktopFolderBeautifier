using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Security.Principal;
using System.Runtime.InteropServices;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Globalization;

static class FastLauncher {
 static bool Acquire(Mutex m,int ms){try{return m.WaitOne(ms);}catch(AbandonedMutexException){return true;}}
 // Keep WPF command handling out of the JIT path for ordinary opens.
 [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
 static int HandleCommands(string[] args){return PanelWindow.Main(args);}
 [STAThread] public static int Main(string[] args){
  // Existing import, refresh, validation and warning workflows are unchanged.
  if(args.Length!=0)return HandleCommands(args);
  try{
   string folder=Library.Root,id=WindowsIdentity.GetCurrent().User.Value,key=@"Local\PhoneStyleDesktopFolders."+id;
   using(var gate=new Mutex(false,key+".gate"))using(var active=new Mutex(false,key+".active"))using(var handoff=new EventWaitHandle(false,EventResetMode.AutoReset,key+".handoff")){
    if(!Acquire(gate,1800))return 4;bool owned=false;
    try{if(!Acquire(active,0)){handoff.Set();if(!Acquire(active,2200))return 5;}owned=true;handoff.Reset();}finally{gate.ReleaseMutex();}
    try{Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);using(var f=new FastFolder(folder,handoff))Application.Run(f);return 0;}finally{if(owned)active.ReleaseMutex();}
   }
  }catch(Exception ex){try{File.WriteAllText(Path.Combine(Library.Home,"launcher-error.txt"),ex.ToString());}catch{}return 2;}
 }
}

sealed class FastFolder:Form{
 [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
 [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr SendMessage(IntPtr h,int m,IntPtr w,string s);
 [DllImport("dwmapi.dll")]static extern int DwmFlush();
 readonly string folder,group;readonly EventWaitHandle handoff;
 readonly List<Entry> all;List<Entry> filtered,global;readonly Dictionary<string,Bitmap> images=new Dictionary<string,Bitmap>(StringComparer.OrdinalIgnoreCase);
 readonly object iconLock=new object();readonly AutoResetEvent iconSignal=new AutoResetEvent(false);Thread iconWorker;List<Entry> iconRequest;int generation,requestGeneration;volatile bool ended;
 readonly TextBox search=new TextBox();readonly System.Windows.Forms.Timer input=new System.Windows.Forms.Timer();readonly ToolTip tip=new ToolTip();
 readonly Font titleFont,labelFont,smallFont,hintFont;
 readonly Color ink=Color.FromArgb(28,43,63),sub=Color.FromArgb(76,99,120);
 readonly bool profile;readonly DateTime processStart;readonly List<string> marks=new List<string>();bool firstPaint=true,shown,busy,armed,lastLeft,lastRight,dragging,cancelDrag;

 int page,cols,rows,w,h,hover=-1,pressed=-1,selected=-1;float scale;Point start;string message="";
 int Per{get{return cols*rows;}}int Pages{get{return Math.Max(1,(filtered.Count+Per-1)/Per);}}
 void Mark(string v){if(profile)marks.Add(v+"="+(DateTime.Now-processStart).TotalMilliseconds.ToString("F1",CultureInfo.InvariantCulture));}
 void WriteProfile(){if(!profile)return;try{File.WriteAllLines(Path.Combine(Library.Home,"open-profile.txt"),marks.ToArray());}catch{}}
 public FastFolder(string path,EventWaitHandle hnd){
  folder=path;handoff=hnd;profile=File.Exists(Path.Combine(Library.Home,"profile-once.flag"));processStart=profile?Process.GetCurrentProcess().StartTime:DateTime.Now;Mark("PanelStart");
  group=Library.GroupName;all=Library.Load(folder);filtered=all.ToList();Mark("LoadComplete");
  using(var g=Graphics.FromHwnd(IntPtr.Zero))scale=g.DpiX/96f;if(scale<=0)scale=1;
  titleFont=new Font("Microsoft YaHei UI",P(24),FontStyle.Regular,GraphicsUnit.Pixel);
  labelFont=new Font("Microsoft YaHei UI",P(13),FontStyle.Regular,GraphicsUnit.Pixel);
  smallFont=new Font("Microsoft YaHei UI",P(11),FontStyle.Regular,GraphicsUnit.Pixel);
  hintFont=new Font("Microsoft YaHei UI",P(13),FontStyle.Regular,GraphicsUnit.Pixel);
  var cur=Cursor.Position;var area=Screen.FromPoint(cur).WorkingArea;cols=area.Width/scale<490?3:4;rows=area.Height/scale<484?2:Math.Min(3,Math.Max(2,(all.Count+cols-1)/cols));w=Math.Min(cols==3?345:434,(int)(area.Width/scale)-14);h=Math.Min(rows==2?354:444,(int)(area.Height/scale)-14);
  SuspendLayout();SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.Opaque|ControlStyles.ResizeRedraw,true);AutoScaleMode=AutoScaleMode.None;FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;TopMost=true;StartPosition=FormStartPosition.Manual;KeyPreview=true;Text=group;AccessibleName=group;BackColor=Color.FromArgb(243,246,250);ClientSize=new Size(P(w),P(h));
  int x=cur.X-Width/2,y=cur.Y+P(36);if(y+Height>area.Bottom-P(8)){y=cur.Y-Height-P(36);if(y<area.Top+P(8)){y=cur.Y-Height/2;x=cur.X+P(38);if(x+Width>area.Right-P(8))x=cur.X-Width-P(38);}}
  Location=new Point(Math.Max(area.Left+P(8),Math.Min(area.Right-Width-P(8),x)),Math.Max(area.Top+P(8),Math.Min(area.Bottom-Height-P(8),y)));
  resting=Location;
  pivot=new Point(Math.Max(0,Math.Min(Width,cur.X-Left)),Math.Max(0,Math.Min(Height,cur.Y-Top)));
  travel=new Point(cur.X<Left?-P(14):cur.X>Right?P(14):0,cur.Y<Top?-P(14):cur.Y>Bottom?P(14):0);
  ApplyFrame();
  search.Visible=false;
  search.BorderStyle=BorderStyle.None;search.BackColor=Color.White;search.ForeColor=ink;search.Font=hintFont;search.AccessibleName="搜索全部分类";search.Bounds=Px(new Rectangle(58,72,w-88,25));search.TextChanged+=delegate{Filter();};search.KeyDown+=delegate(object sender,KeyEventArgs e){if(e.KeyCode==Keys.Enter&&filtered.Count>0){e.Handled=true;Open(filtered[0].File);}else if(e.KeyCode==Keys.Escape){e.Handled=true;Close();}};Controls.Add(search);
  // Do not focus the search field by default, so the caret does not obscure the native cue.
  search.TabStop=true;ActiveControl=null;
  input.Interval=30;input.Tick+=delegate{CheckInput();};ResumeLayout(false);Mark("BuildComplete");
 }
 int P(double x){return (int)Math.Round(x*scale);}
 Rectangle Px(Rectangle r){return new Rectangle(P(r.X),P(r.Y),P(r.Width),P(r.Height));}
 Point Dip(Point p){return new Point((int)(p.X/scale),(int)(p.Y/scale));}
 static GraphicsPath Round(Rectangle r,int radius){var path=new GraphicsPath();int d=Math.Max(2,Math.Min(radius*2,Math.Min(r.Width,r.Height)));path.AddArc(r.X,r.Y,d,d,180,90);path.AddArc(r.Right-d,r.Y,d,d,270,90);path.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);path.AddArc(r.X,r.Bottom-d,d,d,90,90);path.CloseFigure();return path;}
 void Rounded(Graphics g,Rectangle r,int radius,Color c){using(var b=new SolidBrush(c))using(var p=Round(Px(r),P(radius)))g.FillPath(b,p);}

 void TextAt(Graphics g,string s,Font f,Rectangle r,Color c,bool left=false){
  using(var format=new StringFormat(StringFormatFlags.NoWrap))
  using(var brush=new SolidBrush(c)){
   format.Alignment=left?StringAlignment.Near:StringAlignment.Center;
   format.LineAlignment=StringAlignment.Center;
   format.Trimming=StringTrimming.EllipsisCharacter;
   g.DrawString(s,f,brush,Px(r),format);
  }
 }
 Rectangle Tile(int i){int x=22+(w-44)*(i%cols)/cols,y=114+(h-162)*(i/cols)/rows;return new Rectangle(x,y,Math.Max(5,(w-44)/cols-2),Math.Max(5,(h-162)/rows-1));}
 Rectangle ManageBox{get{return new Rectangle(w-96,21,32,32);}}Rectangle CloseBox{get{return new Rectangle(w-58,21,32,32);}}
 Rectangle PrevBox{get{return new Rectangle(22,h-39,30,29);}}Rectangle NextBox{get{return new Rectangle(w-52,h-39,30,29);}}
 List<Entry> VisibleEntries(){return filtered.Skip(page*Per).Take(Per).ToList();}

 protected override void OnLoad(EventArgs e){
  base.OnLoad(e);
  RequestIcons();
  // Prepare the full-resolution surface before showing the translucent window.
  surface=new Bitmap(Width,Height,System.Drawing.Imaging.PixelFormat.Format32bppRgb);
  using(var canvas=Graphics.FromImage(surface))DrawPanel(canvas);
  dirty=false;
 }
 protected override void OnPaint(PaintEventArgs e){
  var sw=firstPaint?Stopwatch.StartNew():null;
  if(surface==null)surface=new Bitmap(Width,Height,System.Drawing.Imaging.PixelFormat.Format32bppRgb);
  if(dirty||(!moving&&!firstPaint)){
   using(var canvas=Graphics.FromImage(surface))DrawPanel(canvas);
   dirty=false;
  }
  if(frame==ClientRectangle)e.Graphics.DrawImageUnscaled(surface,0,0);
  else{
   e.Graphics.CompositingMode=CompositingMode.SourceCopy;
   e.Graphics.InterpolationMode=InterpolationMode.Bilinear;
   e.Graphics.PixelOffsetMode=PixelOffsetMode.Half;
   e.Graphics.DrawImage(surface,frame,0,0,Width,Height,GraphicsUnit.Pixel);
  }
  base.OnPaint(e);
  if(firstPaint){
   firstPaint=false;Mark("FirstPaintDone");
   if(profile){marks.Add("PaintCPUms="+sw.Elapsed.TotalMilliseconds.ToString("F1"));DwmFlush();Mark("FirstPresented");}
   if(!closingMotion&&!ended)StartMotion(false);
  }
 }
 void DrawPanel(Graphics g){
  g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
  g.TextContrast=2;
  g.SmoothingMode=SmoothingMode.AntiAlias;g.InterpolationMode=InterpolationMode.HighQualityBilinear;
  using(var brush=new LinearGradientBrush(ClientRectangle,Color.FromArgb(245,248,250),Color.FromArgb(222,230,240),45f)){
   brush.InterpolationColors=new ColorBlend{Colors=new[]{Color.FromArgb(245,248,250),Color.FromArgb(235,240,246),Color.FromArgb(222,230,240)},Positions=new[]{0f,.56f,1f}};
   g.FillRectangle(brush,ClientRectangle);
  }
  using(var path=Round(new Rectangle(1,1,Width-2,Height-2),P(26)))
  using(var pen=new Pen(Color.FromArgb(199,255,255,255),scale))g.DrawPath(pen,path);
  // The native edit control is hidden during scaling. Paint its contents into the same frame.
  TextAt(g,group,titleFont,new Rectangle(25,18,w-126,40),ink,true);
  Rounded(g,ManageBox,16,hover==-2?Color.White:Color.FromArgb(239,244,250));Rounded(g,CloseBox,16,hover==-3?Color.White:Color.FromArgb(239,244,250));
  using(var p=new Pen(sub,Math.Max(1,P(1)))){var a=Px(new Rectangle(w-86,30,13,10));g.DrawRectangle(p,a);g.DrawLine(p,P(w-86),P(28),P(w-80),P(28));g.DrawLine(p,P(w-48),P(31),P(w-38),P(41));g.DrawLine(p,P(w-38),P(31),P(w-48),P(41));}
  Rounded(g,new Rectangle(23,65,w-46,34),15,Color.White);
  using(var p=new Pen(sub,Math.Max(1,P(1)))){g.DrawEllipse(p,Px(new Rectangle(35,76,10,10)));g.DrawLine(p,P(43),P(84),P(47),P(88));}
  var entries=VisibleEntries();bool searching=search.TextLength>0;
  for(int i=0;i<entries.Count;i++){var item=entries[i];Rectangle tile=Tile(i);if(i==hover||i==selected)Rounded(g,tile,13,Color.FromArgb(248,251,255));int cx=tile.X+tile.Width/2;int top=tile.Y+Math.Max(1,(tile.Height-(searching?83:72))/2);
   Rectangle icon=new Rectangle(cx-25,top,50,50);Rounded(g,icon,13,Color.FromArgb(244,249,254));
   Bitmap bitmap;if(images.TryGetValue(item.File,out bitmap)){g.DrawImage(bitmap,Px(new Rectangle(cx-21,top+4,42,42)));}else{Rounded(g,new Rectangle(cx-13,top+12,26,26),5,Color.FromArgb(172,192,211));}
   TextAt(g,item.Label,labelFont,new Rectangle(tile.X+3,top+53,tile.Width-6,18),ink);
   if(searching)TextAt(g,item.Group,smallFont,new Rectangle(tile.X+3,top+70,tile.Width-6,13),sub);
  }
  if(entries.Count==0)TextAt(g,message.Length>0?message:"没有找到应用",hintFont,new Rectangle(25,120,w-50,h-162),sub);
  else if(message.Length>0)TextAt(g,message,smallFont,new Rectangle(22,h-38,w-44,28),sub);
  else if(Pages>1){TextAt(g,"‹",titleFont,PrevBox,sub);TextAt(g,"›",titleFont,NextBox,sub);for(int i=0;i<Pages;i++){var dot=Dot(i);int size=i==page?18:6;Rounded(g,new Rectangle(dot.X+(dot.Width-size)/2,h-23,size,6),3,i==page?Color.FromArgb(73,100,120):Color.FromArgb(163,179,192));}}
  if(!search.Visible)TextAt(g,search.TextLength==0?"搜索全部分类":search.Text,hintFont,new Rectangle(58,69,w-88,25),search.TextLength==0?SystemColors.GrayText:ink,true);
 }
 protected override void OnShown(EventArgs e){base.OnShown(e);shown=true;Mark("Shown");lastLeft=Down(1);lastRight=Down(2);input.Start();if(profile){var timer=new System.Windows.Forms.Timer{Interval=650};timer.Tick+=delegate{timer.Stop();timer.Dispose();Close();};timer.Start();}}
 protected override void OnDeactivate(EventArgs e){base.OnDeactivate(e);if(shown&&!busy&&!profile)Close();}
 static bool Down(int key){return (GetAsyncKeyState(key)&0x8000)!=0;}
 void CheckInput(){if(ended||closingMotion)return;if(handoff.WaitOne(0)){if(dragging)cancelDrag=true;else Close();return;}bool l=Down(1),r=Down(2);if(!armed){if(!l&&!r)armed=true;lastLeft=l;lastRight=r;return;}if(!busy&&((l&&!lastLeft)||(r&&!lastRight))&&!Bounds.Contains(Cursor.Position)&&!profile){Close();return;}lastLeft=l;lastRight=r;if(!busy&&Down(27))Close();}
 void Filter(){string q=search.Text.Trim();if(q.Length==0)filtered=all.ToList();else{if(global==null)global=Library.Global(all);filtered=global.Where(x=>x.Name.IndexOf(q,StringComparison.CurrentCultureIgnoreCase)>=0||x.Label.IndexOf(q,StringComparison.CurrentCultureIgnoreCase)>=0||x.Group.IndexOf(q,StringComparison.CurrentCultureIgnoreCase)>=0).ToList();}page=0;hover=-1;selected=-1;message="";RequestIcons();Invalidate();}
 void Change(int n){if(n<0||n>=Pages||n==page)return;page=n;hover=-1;selected=-1;RequestIcons();Invalidate();}
 void RequestIcons(){if(!IsHandleCreated||ended)return;var entries=VisibleEntries();
  var keep=new HashSet<string>(entries.Select(x=>x.File),StringComparer.OrdinalIgnoreCase);
  foreach(string file in images.Keys.Where(x=>!keep.Contains(x)).ToArray()){images[file].Dispose();images.Remove(file);}
  dirty=true;
  lock(iconLock){iconRequest=entries.Where(x=>!images.ContainsKey(x.File)).ToList();requestGeneration=++generation;if(iconWorker==null){iconWorker=new Thread(IconLoop){IsBackground=true,Name="FolderIconSTA"};iconWorker.SetApartmentState(ApartmentState.STA);iconWorker.Start();}}iconSignal.Set();}
 [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
 static void BuildMissingIcon(Entry e){Library.Get(e,true);}
 static Bitmap LoadBitmap(Entry e){string p=Library.CachePathFor(e);if(!File.Exists(p))BuildMissingIcon(e);if(File.Exists(p))using(var st=File.OpenRead(p))using(var source=Image.FromStream(st))return new Bitmap(source);try{using(var ico=Icon.ExtractAssociatedIcon(e.File)){return ico==null?null:ico.ToBitmap();}}catch{return null;}}
 void IconLoop(){while(!ended){iconSignal.WaitOne();if(ended)return;List<Entry> req;int gen;lock(iconLock){req=iconRequest;gen=requestGeneration;iconRequest=null;}if(req==null)continue;foreach(var e in req){if(ended||gen!=Volatile.Read(ref generation))break;Bitmap b=null;try{b=LoadBitmap(new Entry(e.File,e.GroupHome,e.Group));if(b==null)continue;var image=b;string file=e.File;BeginInvoke(new Action(delegate{if(ended||gen!=generation){image.Dispose();return;}Bitmap prior;if(images.TryGetValue(file,out prior)){image.Dispose();return;}images.Add(file,image);dirty=true;if(!moving)Invalidate();}));b=null;}catch{if(b!=null)b.Dispose();}}}}
 Rectangle Dot(int i){return new Rectangle((w-Pages*20-8)/2+i*20+(i>page?8:0),h-31,i==page?28:20,22);}
 int Hit(Point pt){if(Pages>1)for(int i=0;i<Pages;i++)if(Dot(i).Contains(pt))return -6-i;if(ManageBox.Contains(pt))return -2;if(CloseBox.Contains(pt))return -3;if(Pages>1&&PrevBox.Contains(pt))return -4;if(Pages>1&&NextBox.Contains(pt))return -5;var list=VisibleEntries();for(int i=0;i<list.Count;i++)if(Tile(i).Contains(pt))return i;return -1;}
 protected override void OnMouseMove(MouseEventArgs e){if(moving)return;base.OnMouseMove(e);var pt=Dip(e.Location);int target=Hit(pt);if(target!=hover){hover=target;Cursor=target==-1?Cursors.Default:Cursors.Hand;tip.SetToolTip(this,target>=0?VisibleEntries()[target].Name:target==-2?"管理快捷方式":target==-3?"关闭 (Esc)":"");Invalidate();}if(pressed>=0&&e.Button==MouseButtons.Left&&!busy&&(Math.Abs(e.X-start.X)>=SystemInformation.DragSize.Width/2||Math.Abs(e.Y-start.Y)>=SystemInformation.DragSize.Height/2)){int index=pressed;pressed=-1;var list=VisibleEntries();if(index<list.Count)DragOut(list[index]);}}
 protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=-1;Invalidate();}
 protected override void OnMouseDown(MouseEventArgs e){if(closingMotion)return;if(moving){CompleteOpening();pressed=-1;return;}base.OnMouseDown(e);if(e.Button==MouseButtons.Left){pressed=Hit(Dip(e.Location));start=e.Location;Capture=true;}}
 protected override void OnMouseUp(MouseEventArgs e){if(closingMotion)return;base.OnMouseUp(e);if(e.Button!=MouseButtons.Left)return;int hit=Hit(Dip(e.Location)),prior=pressed;pressed=-1;Capture=false;if(hit!=prior||prior==-1)return;if(hit==-2)Open(folder);else if(hit==-3)Close();else if(hit==-4)Change(page-1);else if(hit==-5)Change(page+1);else if(hit<=-6)Change(-6-hit);else if(hit>=0){var list=VisibleEntries();if(hit<list.Count)Open(list[hit].File);}}
 protected override void OnMouseWheel(MouseEventArgs e){if(closingMotion)return;CompleteOpening();base.OnMouseWheel(e);Change(page+(e.Delta<0?1:-1));}
 protected override bool ProcessCmdKey(ref Message msg,Keys key){if(key==Keys.Escape){if(dragging)cancelDrag=true;else Close();return true;}if(key==(Keys.Control|Keys.F)){CompleteOpening();search.Focus();search.SelectAll();return true;}if(key==Keys.PageDown){Change(page+1);return true;}if(key==Keys.PageUp){Change(page-1);return true;}if(!search.Focused&&(key==Keys.Left||key==Keys.Right)){Change(page+(key==Keys.Right?1:-1));return true;}return base.ProcessCmdKey(ref msg,key);}
 protected override void OnKeyPress(KeyPressEventArgs e){if(closingMotion)return;CompleteOpening();base.OnKeyPress(e);if(!search.Focused&&!Char.IsControl(e.KeyChar)){search.Focus();search.Text=e.KeyChar.ToString();search.SelectionStart=search.TextLength;e.Handled=true;}}
 void Open(string filename){if(busy)return;busy=true;try{NativeLaunch.Open(filename,Handle);Close();}catch(Exception ex){message="打不开这个快捷方式";tip.SetToolTip(this,ex.Message);Invalidate();}finally{busy=false;}}
 void DragOut(Entry entry){ExportTicket t=null;bool committed=false,allowDrop=false;dragging=true;busy=true;cancelDrag=false;QueryContinueDragEventHandler check=null;
  try{string actual=entry.Folder,before=Library.Preview(actual);t=Exporter.Prepare(entry.File,actual);var data=new DataObject();data.SetData(DataFormats.FileDrop,true,new[]{t.Staged});data.SetData("Preferred DropEffect",new MemoryStream(BitConverter.GetBytes(1)));
   check=delegate(object sender,QueryContinueDragEventArgs e){if(e.EscapePressed||cancelDrag){allowDrop=false;e.Action=DragAction.Cancel;return;}if((e.KeyState&1)==0){allowDrop=t.Free&&DesktopDropPoint.IsBlank();e.Action=allowDrop?DragAction.Drop:DragAction.Cancel;}};
   Capture=false;QueryContinueDrag+=check;var result=DoDragDrop(data,DragDropEffects.Copy);committed=Exporter.Complete(t,allowDrop&&result==DragDropEffects.Copy);
   if(committed){Close();try{if(before!=Library.Preview(actual))Library.RefreshFold(actual);}catch{}}
  }catch(Exception ex){message=ex.Message;Invalidate();}
  finally{if(check!=null)QueryContinueDrag-=check;Exporter.Clean(t);dragging=false;busy=false;if(cancelDrag&&!committed)Close();}
 }
 const double RestAlpha=240.0/255;
 Point resting,pivot,travel;
 Bitmap surface;
 Rectangle frame;
 bool moving,closingMotion,allowClose,dirty=true;
 double fromScale,fromAlpha,fromShift,zoom=.72,alpha=.16,shift=1;
 readonly Stopwatch motionClock=new Stopwatch();
 readonly List<double> motionIntervals=new List<double>();
 double lastMotionTick;
 int motionFrames;
 [DllImport("user32.dll")] static extern bool PeekMessage(out NativeMessage msg,IntPtr window,uint min,uint max,uint flags);
 [StructLayout(LayoutKind.Sequential)] struct NativeMessage {
  public IntPtr window; public uint id; public IntPtr w,l; public uint time; public Point point; public uint extra;
 }
 void ApplyFrame(){
  int width=(int)Math.Round(Width*zoom),height=(int)Math.Round(Height*zoom);
  var next=new Rectangle((int)Math.Round(pivot.X*(1-zoom)),(int)Math.Round(pivot.Y*(1-zoom)),width,height);
  if(frame!=next){
   frame=next;
   using(var path=Round(frame,P(26*zoom)))Region=new Region(path);
  }
  var at=new Point(resting.X+(int)Math.Round(travel.X*shift),resting.Y+(int)Math.Round(travel.Y*shift));
  if(Location!=at)Location=at;
  Opacity=RestAlpha*alpha;
 }
 void StartMotion(bool close){
  if(closingMotion)return;
  moving=true;closingMotion=close;
  fromScale=zoom;fromAlpha=alpha;fromShift=shift;
  if(close){input.Stop();search.Visible=false;dirty=true;}
  motionFrames=0;motionIntervals.Clear();lastMotionTick=0;
  Mark(close?"CloseMotionStart":"OpenMotionStart");
  motionClock.Restart();
  Application.Idle-=AnimateIdle;
  Application.Idle+=AnimateIdle;
 }
 // Wait for the compositor only while animating. Yield to queued input between frames.
 void AnimateIdle(object sender,EventArgs args){
  NativeMessage msg;
  while(moving&&!ended&&!PeekMessage(out msg,IntPtr.Zero,0,0,0)){
   if(DwmFlush()!=0)Thread.Sleep(8);
   double elapsed=motionClock.Elapsed.TotalMilliseconds;
   if(elapsed-lastMotionTick<3){Thread.Sleep(1);continue;}
   if(profile)motionIntervals.Add(elapsed-lastMotionTick);
   lastMotionTick=elapsed;
   double progress=Math.Min(1,elapsed/(closingMotion?125:190));
   double ease=1-Math.Pow(1-progress,3);
   double fade=1-Math.Pow(1-Math.Min(1,elapsed/(closingMotion?105:145)),3);
   zoom=fromScale+((closingMotion?.94:1)-fromScale)*ease;
   alpha=fromAlpha+((closingMotion?0:1)-fromAlpha)*fade;
   shift=fromShift+((closingMotion?.45:0)-fromShift)*ease;
   ApplyFrame();Invalidate();Update();motionFrames++;
   if(progress>=1)FinishMotion();
  }
 }
 void FinishMotion(){
  Application.Idle-=AnimateIdle;moving=false;
  if(profile){
   string prefix=closingMotion?"CloseMotion":"OpenMotion";
   Mark(prefix+"End");
   marks.Add(prefix+"Frames="+motionFrames);
   marks.Add(prefix+"Intervals="+String.Join(",",motionIntervals.Select(v=>v.ToString("F1",CultureInfo.InvariantCulture))));
   marks.Add(prefix+"Icons="+images.Count);
   WriteProfile();
  }
  if(closingMotion){allowClose=true;Close();}
  else{search.Visible=true;SendMessage(search.Handle,0x1501,IntPtr.Zero,"搜索全部分类");}
 }
 void CompleteOpening(){
  if(!moving||closingMotion)return;
  zoom=alpha=1;shift=0;ApplyFrame();FinishMotion();Invalidate();
 }

 protected override void OnFormClosing(FormClosingEventArgs e){
  if(!allowClose&&shown&&e.CloseReason==CloseReason.UserClosing&&!ended&&!dragging){e.Cancel=true;if(!closingMotion){input.Stop();StartMotion(true);}return;}
  base.OnFormClosing(e);
 }
 protected override void OnFormClosed(FormClosedEventArgs e){ended=true;Application.Idle-=AnimateIdle;input.Stop();iconSignal.Set();foreach(var b in images.Values)b.Dispose();images.Clear();if(profile){Mark("Closed");WriteProfile();}base.OnFormClosed(e);}
 protected override void Dispose(bool disposing){if(disposing){if(surface!=null)surface.Dispose();input.Dispose();tip.Dispose();titleFont.Dispose();labelFont.Dispose();smallFont.Dispose();hintFont.Dispose();}base.Dispose(disposing);}
}
