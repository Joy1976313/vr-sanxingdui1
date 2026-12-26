using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
class LiveView : Form {
 [StructLayout(LayoutKind.Sequential)] struct R { public int l,t,r,b; public R(int x,int y,int w,int h){l=x;t=y;r=x+w;b=y+h;} }
 [StructLayout(LayoutKind.Sequential)] struct Props { public uint flags; public R dst,src; public byte opacity; public int visible,client; }
 delegate bool Visitor(IntPtr h, IntPtr data);
 [DllImport("dwmapi.dll")] static extern int DwmRegisterThumbnail(IntPtr d,IntPtr s,out IntPtr t);
 [DllImport("dwmapi.dll")] static extern int DwmUnregisterThumbnail(IntPtr t);
 [DllImport("dwmapi.dll")] static extern int DwmUpdateThumbnailProperties(IntPtr t,ref Props p);
 [DllImport("dwmapi.dll")] static extern int DwmQueryThumbnailSourceSize(IntPtr t,out Size s);
 [DllImport("user32.dll")] static extern bool EnumWindows(Visitor v,IntPtr data);
 [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
 [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h,StringBuilder s,int n);
 [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
 [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
 [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr v);
 [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h,IntPtr z,int x,int y,int w,int ht,int flags);
 [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h,int id,uint mods,uint key);
 [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h,int id);
 IntPtr src,thumb; bool game,hidden,drag; int mode=0,adjust=0,percent=24,tick; Point offset;
 Timer timer=new Timer(); string status="正在连接游戏…"; ContextMenuStrip menu=new ContextMenuStrip();
 internal static IntPtr testSource;
 public bool linked; public Rectangle crop;
 protected override bool ShowWithoutActivation {get{return true;}}
 protected override CreateParams CreateParams {get{var p=base.CreateParams;p.ExStyle|=0x08000000;return p;}}
 public LiveView(){
  Text="神树之约 · 答辩实时画面"; FormBorderStyle=FormBorderStyle.None; TopMost=true; StartPosition=FormStartPosition.Manual;
  DoubleBuffered=true;BackColor=Color.FromArgb(15,25,29);ForeColor=Color.Ivory;
  foreach(var s in Screen.AllScreens){var target=s;menu.Items.Add("移到屏幕 "+s.DeviceName.Replace(@"\\.\DISPLAY","")+(s.Primary?"（主屏）":"")+"   "+s.Bounds.Width+" × "+s.Bounds.Height,null,delegate {Place(target);});}
  menu.Items.Add("-");
  foreach(int i in new[]{18,24,32,42}){int n=i;menu.Items.Add("宽度 "+n+"%",null,delegate {percent=n;Place(Screen.FromControl(this));});}
  menu.Items.Add("-");
  for(int i=0;i<3;i++){int n=i;menu.Items.Add(new[]{"只看左眼","只看右眼","显示整幅画面（单屏模式）"}[n],null,delegate{mode=n;RefreshSource();});}
  menu.Items.Add("多裁顶部 5 像素",null,delegate{adjust+=5;RefreshSource();});
  menu.Items.Add("少裁顶部 5 像素",null,delegate{adjust-=5;RefreshSource();});
  menu.Items.Add("重新连接",null,delegate{Disconnect();RefreshSource();});
  menu.Items.Add("隐藏 / 显示    Ctrl+Alt+V",null,delegate{Toggle();});
  menu.Items.Add("退出小窗",null,delegate{Close();});
  ContextMenuStrip=menu;Place(Screen.PrimaryScreen);
  Shown+=delegate{
   if(!RegisterHotKey(Handle,1,0x4003,(uint)Keys.V))menu.Items[menu.Items.Count-2].Enabled=false;
   RegisterHotKey(Handle,2,0x4003,(uint)Keys.M);
   RefreshSource();timer.Interval=500;timer.Tick+=delegate{RefreshSource();};timer.Start();
  };
  FormClosed+=delegate{timer.Stop();Disconnect();UnregisterHotKey(Handle,1);UnregisterHotKey(Handle,2);};
  MouseDown+=delegate(object o,MouseEventArgs e){if(e.Button==MouseButtons.Left){drag=true;offset=e.Location;Capture=true;}};
  MouseMove+=delegate{if(drag)Location=new Point(Cursor.Position.X-offset.X,Cursor.Position.Y-offset.Y);};
  MouseUp+=delegate{drag=false;Capture=false;};
  MouseCaptureChanged+=delegate{if(!Capture)drag=false;};
 }
 void Place(Screen screen){var b=screen.WorkingArea;int w=Math.Max(235,b.Width*percent/100);Bounds=new Rectangle(b.Right-w-22,b.Top+22,w,w*3/4);if(IsHandleCreated)RefreshSource();}
 void Toggle(){hidden=!hidden;if(hidden)Hide();else{Show();RefreshSource();}}
 protected override void WndProc(ref Message m){
  if(m.Msg==0x312){if(m.WParam.ToInt32()==1)Toggle();else{var a=Screen.AllScreens;int n=Array.FindIndex(a,s=>s.DeviceName==Screen.FromControl(this).DeviceName);Place(a[(n+1)%a.Length]);}return;}
  base.WndProc(ref m);
 }
 void Disconnect(){if(thumb!=IntPtr.Zero)DwmUnregisterThumbnail(thumb);thumb=src=IntPtr.Zero;linked=false;}
 IntPtr Locate(){
  if(testSource!=IntPtr.Zero){game=true;return testSource;}
  IntPtr result=IntPtr.Zero;
  EnumWindows(delegate(IntPtr h,IntPtr unused){
    if(!IsWindowVisible(h)||IsIconic(h))return true;
    var name=new StringBuilder(256);GetWindowText(h,name,256);string title=name.ToString().Trim();
    if(title!="Game"&&title!="test1")return true;
    int id;GetWindowThreadProcessId(h,out id);
    try{using(var p=Process.GetProcessById(id)){
      if(title=="Game"&&p.ProcessName=="Unity")game=true;
      else if(title=="test1"&&p.ProcessName=="test1")game=false;else return true;
      result=h;return false;
    }}catch{return true;}
  },IntPtr.Zero);return result;
 }
 void WaitFor(string text){Disconnect();status=text;Invalidate();}
 void RefreshSource(){
  if(hidden)return;
  if(++tick%2==0&&!menu.Visible)SetWindowPos(Handle,new IntPtr(-1),0,0,0,0,0x13);
  if(src!=IntPtr.Zero&&(!IsWindowVisible(src)||IsIconic(src)))Disconnect();
  if(src==IntPtr.Zero){
   src=Locate();
   if(src==IntPtr.Zero){WaitFor("等待独立 Game 窗口\n请打开游戏并保持窗口未最小化");return;}
   if(DwmRegisterThumbnail(Handle,src,out thumb)!=0){WaitFor("无法连接游戏窗口");return;}
  }
  Size size;if(DwmQueryThumbnailSourceSize(thumb,out size)!=0){WaitFor("正在重新连接");return;}
  int top=Math.Max(0,(game?(int)(76*GetDpiForWindow(src)/144.0):0)+adjust);
  int w=mode==2?size.Width:size.Width/2,h=size.Height-top;
  if(w<16||h<16){WaitFor("游戏窗口过小");return;}
  int x=mode==1?size.Width-w:0;crop=new Rectangle(x,top,w,h);
  int height=(int)Math.Min(Screen.FromControl(this).WorkingArea.Height*.68,(Width-4)*(double)h/w+4);
  if(Height!=height)Height=height;
  int dw=Math.Min(Width-4,(int)Math.Round((Height-4)*(double)w/h)),dh=Height-4;
  var p=new Props{flags=31,src=new R(x,top,w,h),dst=new R((Width-dw)/2,2,dw,dh),opacity=255,visible=1,client=0};
  if(DwmUpdateThumbnailProperties(thumb,ref p)!=0){WaitFor("正在重新连接");return;}
  if(!linked){linked=true;Invalidate();}
 }
 protected override void OnPaint(PaintEventArgs e){
  base.OnPaint(e);var g=e.Graphics;
  using(var pen=new Pen(Color.FromArgb(196,164,98),2))g.DrawRectangle(pen,1,1,Width-2,Height-2);
  if(linked)return;
  using(var f=new Font("Microsoft YaHei UI",11))using(var fmt=new StringFormat{Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center}){
   g.DrawString("神树之约    /    现场演示",f,Brushes.Wheat,new RectangleF(4,12,Width-8,Height/3),fmt);
   g.DrawString(status,f,Brushes.WhiteSmoke,ClientRectangle,fmt);
   g.DrawString("拖动移动  ·  右键设置",f,Brushes.LightGray,new RectangleF(4,Height*2/3,Width-8,Height/3-12),fmt);
  }
 }
 [STAThread] static void Main(string[] args){
  SetProcessDpiAwarenessContext(new IntPtr(-4));Application.EnableVisualStyles();
  bool first;using(var mutex=new System.Threading.Mutex(true,"SanxingduiLiveViewLocalV1",out first)){
   if(!first)return;
   Application.Run(new LiveView());
  }
 }
}
