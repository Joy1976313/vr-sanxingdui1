using System;
using System.Windows.Forms;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Net;
using System.Net.Sockets;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Collections.Generic;

namespace RelicCast {
static class Game {
 delegate bool Visit(IntPtr h, IntPtr state);
 [DllImport("user32.dll")] static extern bool EnumWindows(Visit f,IntPtr d);
 [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr h,Visit f,IntPtr d);
 [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
 [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h,StringBuilder b,int n);
 [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out int id);
 [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h,out RECT rect);
 [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
 [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h,IntPtr dc,uint flags);
 [StructLayout(LayoutKind.Sequential)] struct RECT { public int x,y,w,h; }
 static string Title(IntPtr h){var s=new StringBuilder(240);GetWindowText(h,s,240);return s.ToString();}
 static IntPtr Find(){
  IntPtr result=IntPtr.Zero;long area=0;
  EnumWindows(delegate(IntPtr root,IntPtr d){
   if(!IsWindowVisible(root)||IsIconic(root))return true;
   int pid;GetWindowThreadProcessId(root,out pid);
   try{using(var p=Process.GetProcessById(pid)){if(p.ProcessName!="Unity")return true;}}catch{return true;}
   EnumChildWindows(root,delegate(IntPtr h,IntPtr v){
    RECT r;
    if(IsWindowVisible(h)&&Title(h)=="UnityEditor.GameView"&&GetClientRect(h,out r)&&r.w*r.h>area){result=h;area=r.w*r.h;}
    return true;
   },IntPtr.Zero);return true;
  },IntPtr.Zero);
  return result;
 }
 public static IntPtr source;
 public static Bitmap Frame(int eye){
  var h=source;
  if(h==IntPtr.Zero||!IsWindowVisible(h)||Title(h)!="UnityEditor.GameView")h=source=Find();
  RECT r;
  if(h==IntPtr.Zero||!GetClientRect(h,out r)||r.w<180||r.h<120||r.w>8192||r.h>8192)throw new IOException("请选中 Unity 的 Game 标签，不要最小化。");
  using(var b=new Bitmap(r.w,r.h,PixelFormat.Format32bppRgb)){
   using(var g=Graphics.FromImage(b)){
    var dc=g.GetHdc();try{if(!PrintWindow(h,dc,3))throw new IOException("Game 窗口未就绪");}finally{g.ReleaseHdc(dc);}
   }
   if(Title(h)!="UnityEditor.GameView"||!IsWindowVisible(h))throw new IOException("等待 Game 视图");
   int top=(int)Math.Ceiling(23*GetDpiForWindow(h)/96.0);
   int w=eye==2?r.w:r.w/2,ht=r.h-top;
   double ratio=Math.Min(1,Math.Min(960.0/w,720.0/ht));
   var dst=new Bitmap((int)(w*ratio),(int)(ht*ratio),PixelFormat.Format24bppRgb);
   using(var g=Graphics.FromImage(dst)){
    g.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.Bilinear;
    g.DrawImage(b,new Rectangle(0,0,dst.Width,dst.Height),new Rectangle(eye==1?r.w-w:0,top,w,ht),GraphicsUnit.Pixel);
   }
   return dst;
  }
 }
}
static class Link {
 public const int Port=47826;
 public static bool Local(IPAddress ip){
  if(ip.AddressFamily!=AddressFamily.InterNetwork)return false;
  var b=ip.GetAddressBytes();return b[0]==127||b[0]==10||(b[0]==192&&b[1]==168)||(b[0]==172&&b[1]>=16&&b[1]<=31);
 }
 public static List<string> Addresses(){
  var a=new List<string>();
  foreach(var n in NetworkInterface.GetAllNetworkInterfaces())if(n.OperationalStatus==OperationalStatus.Up)
   foreach(var u in n.GetIPProperties().UnicastAddresses)if(Local(u.Address)&&!IPAddress.IsLoopback(u.Address))a.Add(u.Address.ToString());
  a.Add("127.0.0.1");return a;
 }
 public static X509Certificate2 Certificate(){
  using(var rsa=new RSACryptoServiceProvider(2048)){
   rsa.PersistKeyInCsp=false;
   var req=new CertificateRequest("CN=RelicCast",rsa,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
   using(var cert=req.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1),DateTimeOffset.Now.AddDays(2)))
    return new X509Certificate2(cert.Export(X509ContentType.Pfx));
  }
 }
 public static string Pin(X509Certificate cert){
  using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(cert.GetRawCertData()),0,10).Replace("-","");
 }
 public static SslStream Open(TcpClient c,X509Certificate2 cert,string pin){
  c.NoDelay=true;c.ReceiveTimeout=4500;c.SendTimeout=3500;
  if(cert!=null){
   var s=new SslStream(c.GetStream(),false);s.AuthenticateAsServer(cert,false,SslProtocols.Tls12,false);return s;
  }
  var t=new SslStream(c.GetStream(),false,delegate(object sender,X509Certificate x,X509Chain chain,SslPolicyErrors errors){return x!=null&&Pin(x)==pin;});
  t.AuthenticateAsClient("RelicCast",null,SslProtocols.Tls12,false);return t;
 }
 public static void Write(Stream s,Bitmap b){
  using(var m=new MemoryStream()){
   b.Save(m,ImageFormat.Jpeg);
   byte[] len=BitConverter.GetBytes((int)m.Length);
   s.Write(len,0,4);s.Write(m.GetBuffer(),0,(int)m.Length);
  }
 }
 public static byte[] Bytes(Stream s,int n){
  var b=new byte[n];int i=0;while(i<n){int count=s.Read(b,i,n-i);if(count==0)throw new EndOfStreamException();i+=count;}return b;
 }
 public static Bitmap Read(Stream s){
  int n=BitConverter.ToInt32(Bytes(s,4),0);if(n<=0||n>1500000)throw new IOException("无效帧");
  using(var m=new MemoryStream(Bytes(s,n)))using(var frame=new Bitmap(m)){
   if(frame.Width>960||frame.Height>720)throw new IOException("尺寸错误");return new Bitmap(frame);
  }
 }
}
class App : Form {
 [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr v);
 [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h,int id,uint mods,uint key);
 [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h,int id);
 readonly bool receiver;
 TextBox address=new TextBox(),code=new TextBox();
 ComboBox choices=new ComboBox();
 PictureBox display=new PictureBox();
 Label state=new Label();
 Button start=new Button();
 X509Certificate2 cert;
 volatile int eye,version;
 volatile bool busy;
 volatile TcpListener listener;
 volatile TcpClient client;
 string pin,secret,ip;
 int framePending;bool compact,drag;Point anchor;
 void Add(Control c,int x,int y,int w,int h,string title){
  Controls.Add(c);c.SetBounds(x,y,w,h);c.Text=title;
 }
 void Setup(){
  compact=false;TopMost=false;FormBorderStyle=FormBorderStyle.FixedSingle;ClientSize=new Size(530,433);
  foreach(Control c in Controls)c.Visible=true;
  display.Dock=DockStyle.None;display.SetBounds(18,177,494,238);
  Location=new Point(Screen.FromControl(this).WorkingArea.Left+48,Screen.FromControl(this).WorkingArea.Top+50);
 }
 void Float(Screen s,int pct){
  compact=true;FormBorderStyle=FormBorderStyle.None;
  foreach(Control c in Controls)if(c!=display)c.Visible=false;
  var a=s.WorkingArea;int w=Math.Max(240,a.Width*pct/100);
  double ratio=display.Image==null?.75:(double)display.Image.Height/display.Image.Width;
  Bounds=new Rectangle(a.Right-w-20,a.Top+20,w,Math.Min((int)(ratio*w),a.Height*2/3));
  display.Dock=DockStyle.Fill;TopMost=true;
 }
 protected override void WndProc(ref Message m){
  if(m.Msg==0x312&&receiver){
   if(m.WParam.ToInt32()==1){if(Visible)Hide();else Show();}
   else{var a=Screen.AllScreens;int i=Array.FindIndex(a,z=>z.DeviceName==Screen.FromControl(this).DeviceName);Float(a[(i+1)%a.Length],25);}
   return;
  }base.WndProc(ref m);
 }
 App(bool isReceiver){
  receiver=isReceiver;Text=receiver?"神树之约  |  PPT 端":"神树之约  |  游戏端";
  Font=new Font("Microsoft YaHei UI",10);BackColor=Color.FromArgb(19,36,40);ForeColor=Color.White;
  AutoScaleMode=AutoScaleMode.None;MaximizeBox=false;StartPosition=FormStartPosition.Manual;
  Add(new Label{ForeColor=Color.Wheat},18,12,500,26,receiver?"01   选择本机热点或局域网地址，点击开始接收":"02   输入 PPT 端显示的 IP 和配对码，确认预览后发送");
  choices.DropDownStyle=ComboBoxStyle.DropDownList;
  if(receiver){
   cert=Link.Certificate();pin=Link.Pin(cert);
   byte[] key=new byte[4];using(var rng=RandomNumberGenerator.Create())rng.GetBytes(key);
   secret=BitConverter.ToString(key).Replace("-","");
   choices.Items.AddRange(Link.Addresses().ToArray());choices.SelectedIndex=0;
   Add(choices,18,43,185,30,"");code.ReadOnly=true;
   Add(code,18,82,358,30,pin.Substring(0,5)+"-"+pin.Substring(5,5)+"-"+pin.Substring(10,5)+"-"+pin.Substring(15)+"-"+secret);
   var pop=new Button{BackColor=Color.DarkSlateGray};Add(pop,385,80,127,34,"置顶小窗");
   pop.Click+=delegate{Float(Screen.FromControl(this),25);};
   var menu=new ContextMenuStrip();
   foreach(var screen in Screen.AllScreens){var sc=screen;menu.Items.Add("移到 "+screen.DeviceName,null,delegate{Float(sc,25);});}
   foreach(int n in new[]{18,25,34,45}){int p=n;menu.Items.Add("宽度 "+p+"%",null,delegate{Float(Screen.FromControl(this),p);});}
   menu.Items.Add("返回设置",null,delegate{Setup();});menu.Items.Add("退出",null,delegate{Close();});
   display.ContextMenuStrip=menu;
   display.Paint+=delegate(object sender,PaintEventArgs e){if(compact&&display.Image==null)TextRenderer.DrawText(e.Graphics,"等待游戏端连接",Font,display.ClientRectangle,Color.Wheat,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);};
   display.MouseDoubleClick+=delegate{if(compact)Setup();else Float(Screen.FromControl(this),25);};
   display.MouseDown+=delegate(object o,MouseEventArgs e){if(compact&&e.Button==MouseButtons.Left){drag=true;anchor=e.Location;}};
   display.MouseMove+=delegate{if(drag&&compact)Location=new Point(Cursor.Position.X-anchor.X,Cursor.Position.Y-anchor.Y);};
   display.MouseUp+=delegate{drag=false;};
   Shown+=delegate{RegisterHotKey(Handle,1,0x4003,(uint)Keys.V);RegisterHotKey(Handle,2,0x4003,(uint)Keys.M);};
  }else{
   Add(address,18,43,185,30,"");
   choices.Items.AddRange(new string[]{"双目 · 左眼","双目 · 右眼","单屏 · 整幅"});choices.SelectedIndex=0;
   Add(choices,212,43,164,30,"");choices.SelectedIndexChanged+=delegate{eye=choices.SelectedIndex;};
   Add(code,18,82,494,30,"");
   Shown+=delegate{new System.Threading.Thread(Preview){IsBackground=true}.Start();};
  }
  code.Font=new Font("Consolas",10,FontStyle.Bold);
  Add(start,385,40,127,34,receiver?"开始接收":"开始发送");start.BackColor=Color.DarkSlateGray;
  Add(state,18,122,494,52,receiver?"配对码只给游戏端。收到画面后点击置顶小窗。":"本地预览中，尚未发送。请保持 Unity Game 标签可见。");
  Add(display,18,177,494,238,"");display.BackColor=Color.Black;display.SizeMode=PictureBoxSizeMode.Zoom;
  start.Click+=delegate{if(busy)Stop();else StartLink();};
  FormClosed+=delegate{Stop();if(receiver){UnregisterHotKey(Handle,1);UnregisterHotKey(Handle,2);cert.Dispose();}};
  Setup();
 }
 void Stop(){
  busy=false;version++;
  if(listener!=null)listener.Stop();if(client!=null)client.Close();
  start.Text=receiver?"开始接收":"开始发送";address.Enabled=code.Enabled=true;if(receiver)choices.Enabled=true;
  state.Text="已停止连接";if(receiver)UpdatePicture(null);
 }
 void UpdatePicture(Bitmap frame){var old=display.Image;display.Image=frame;if(old!=null)old.Dispose();}
 void ShowFrame(Bitmap b,int ver){
  if(Interlocked.Exchange(ref framePending,1)!=0){b.Dispose();return;}
  try{BeginInvoke((Action)delegate{Interlocked.Exchange(ref framePending,0);if(version==ver)UpdatePicture(b);else b.Dispose();});}
  catch{b.Dispose();Interlocked.Exchange(ref framePending,0);}
 }
 void Report(string msg,int ver){
  try{BeginInvoke((Action)delegate{if(version==ver){state.Text=msg;if(receiver&&compact)Text=msg;}});}catch(InvalidOperationException){}
 }
 void Preview(){
  while(!IsDisposed){
   int v=version;
   if(!busy)try{ShowFrame(Game.Frame(eye),v);Report("本地预览，尚未发送。请确认显示的是玩家视角。",v);}catch(Exception e){Report(e.Message,v);}
   System.Threading.Thread.Sleep(400);
  }
 }
 void StartLink(){
  ip=receiver?choices.Text:address.Text.Trim();IPAddress parse;
  if(!IPAddress.TryParse(ip,out parse)||!Link.Local(parse)){MessageBox.Show("请输入同一局域网内的 IPv4 地址");return;}
  if(!receiver){
   string str=code.Text.Replace("-","").Replace(" ","").ToUpperInvariant();
   if(str.Length!=28){MessageBox.Show("请完整输入 PPT 端配对码");return;}
   pin=str.Substring(0,20);secret=str.Substring(20);
  }
  int v=++version;
  if(receiver){
   try{listener=new TcpListener(parse,Link.Port);listener.Start(2);}
   catch(Exception e){MessageBox.Show(e.Message);return;}
   choices.Enabled=false;
  }else address.Enabled=code.Enabled=false;
  busy=true;start.Text="停止";state.Text=receiver?"正在等待游戏端连接":"正在连接";
  var host=ip;var hash=pin;var password=secret;var server=listener;
  new System.Threading.Thread(()=>Run(v,host,hash,password,server)){IsBackground=true}.Start();
 }
 void Run(int v,string host,string hash,string password,TcpListener server){
  while(v==version){
   try{
    using(var c=receiver?server.AcceptTcpClient():new TcpClient()){
     if(v!=version)return;client=c;
     if(!receiver){
      var connect=c.BeginConnect(IPAddress.Parse(host),Link.Port,null,null);
      using(var wait=connect.AsyncWaitHandle)if(!wait.WaitOne(3500))throw new IOException("对方未响应，请检查 IP 和防火墙");
      c.EndConnect(connect);
     }
     using(var stream=Link.Open(c,cert,hash)){
      if(receiver){
       if(Encoding.ASCII.GetString(Link.Bytes(stream,8))!=password)throw new IOException("配对码错误");
       stream.WriteByte(1);
      }else{
       var k=Encoding.ASCII.GetBytes(password);stream.Write(k,0,k.Length);
       if(stream.ReadByte()!=1)throw new IOException("请重新核对配对码");
      }
      Report(receiver?"已连接，双击画面进入小窗，右键调整大小。":"已连接，正在发送游戏画面。",v);
      int count=0;var watch=Stopwatch.StartNew();
      while(v==version){
       if(receiver){ShowFrame(Link.Read(stream),v);stream.WriteByte(1);}
       else{
        var startTime=watch.ElapsedMilliseconds;
        using(var frame=Game.Frame(eye)){Link.Write(stream,frame);ShowFrame((Bitmap)frame.Clone(),v);}
        if(stream.ReadByte()!=1)throw new IOException("接收端断开");
        int wait=50-(int)(watch.ElapsedMilliseconds-startTime);if(wait>0)System.Threading.Thread.Sleep(wait);
       }
       count++;
       if(watch.ElapsedMilliseconds>1500){Report((receiver?"接收":"发送")+"中   "+(count*1000/watch.ElapsedMilliseconds)+" FPS   "+host,v);count=0;watch.Restart();}
      }
     }
    }
   }catch(Exception e){
    if(v!=version)return;
    Report("等待重连  ·  "+e.Message,v);
    if(receiver)try{BeginInvoke((Action)delegate{if(v==version){UpdatePicture(null);if(compact){Text="等待重连";display.Refresh();}}});}catch{}
    System.Threading.Thread.Sleep(800);
   }
  }
 }
 [STAThread] static void Main(){
  SetProcessDpiAwarenessContext(new IntPtr(-4));Application.EnableVisualStyles();
  Application.Run(new App(Application.ExecutablePath.EndsWith("Slides.exe",StringComparison.OrdinalIgnoreCase)));
 }
}
}

