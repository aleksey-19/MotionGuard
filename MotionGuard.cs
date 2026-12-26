using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyVersion("1.2.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.2.0.0")]
[assembly: System.Reflection.AssemblyProduct("MotionGuard")]
namespace MotionGuard {
 public class Rule { public string Path; public bool Enable; }
 public class Verdict { public string State; public DateTime At; public string Info; }
 public class Settings { public bool Dark=false; public List<string> Ignored=new List<string>();public Dictionary<string,string> Ids=new Dictionary<string,string>();public bool Notify=true; public List<string> Excluded=new List<string>(); public List<string> Hidden=new List<string>(); public Dictionary<string,string> WindowKeys=new Dictionary<string,string>(); public Dictionary<string,string> Names=new Dictionary<string,string>();
  public List<Rule> Rules = new List<Rule>();
  public List<string> Roots = new List<string>();
  public Dictionary<string,Verdict> Cache = new Dictionary<string,Verdict>();
  public string MulPath = "";
  public bool Online = true;
  public bool FullExit=false;public bool ForceClose=false; public int WindowAction=1;public int Mode=0,DelayStart=2,DelayStop=5;
  public bool Paused = false;
 }
 public class Game { public string Title, Dir, SteamId; }
 public class Candidate { public string Key, Title, Path, SteamId,Hint; public int Pid; public long Started; }
 public class NetClient : WebClient {
  protected override WebRequest GetWebRequest(Uri uri) { var r=base.GetWebRequest(uri); r.Timeout=7000; var h=r as HttpWebRequest; if(h!=null)h.ReadWriteTimeout=7000; return r; }
 }
 static class Catalog {
  static string Field(string s,string k) { var m=Regex.Match(s,"\""+Regex.Escape(k)+"\"\\s+\"([^\"]*)\"",RegexOptions.IgnoreCase);return m.Success?m.Groups[1].Value:""; }
  public static string Full(string p) { try{return Path.GetFullPath(p).TrimEnd('\\','/');}catch{return "";}}
  public static bool Under(string path,string dir) {return !String.IsNullOrEmpty(dir)&&path.StartsWith(dir.TrimEnd('\\','/')+"\\",StringComparison.OrdinalIgnoreCase);}
  public static string SteamRoot() { try { using(var k=Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam")) { if(k!=null) {var p=Convert.ToString(k.GetValue("SteamPath","")); if(Directory.Exists(p))return Full(p);}} }catch{} return ""; }
  public static List<Game> Read() {
   var list=new List<Game>(); var steam=SteamRoot(); var libs=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
   if(steam!="") { libs.Add(steam); try { string t=File.ReadAllText(Path.Combine(steam,@"steamapps\libraryfolders.vdf")); foreach(Match m in Regex.Matches(t,"\"path\"\\s+\"([^\"]+)\""))libs.Add(Full(m.Groups[1].Value.Replace(@"\\",@"\"))); }catch{} }
   foreach(var lib in libs)try { foreach(var f in Directory.GetFiles(Path.Combine(lib,"steamapps"),"appmanifest_*.acf"))try {var t=File.ReadAllText(f);var id=Field(t,"appid");var name=Field(t,"name");var dir=Field(t,"installdir");if(id!=""&&name!=""&&dir!="")list.Add(new Game{Title=name,SteamId=id,Dir=Full(Path.Combine(lib,@"steamapps\common",dir))});}catch{} }catch{}
   try {var ep=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),@"Epic\EpicGamesLauncher\Data\Manifests"); foreach(var f in Directory.GetFiles(ep,"*.item"))try {var j=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(File.ReadAllText(f));if(j.ContainsKey("DisplayName")&&j.ContainsKey("InstallLocation"))list.Add(new Game{Title=Convert.ToString(j["DisplayName"]),Dir=Full(Convert.ToString(j["InstallLocation"]))});}catch{} }catch{}
   foreach(var hive in new[]{Registry.LocalMachine,Registry.CurrentUser})foreach(var sub in new[]{@"SOFTWARE\GOG.com\Games",@"SOFTWARE\WOW6432Node\GOG.com\Games"})try {using(var k=hive.OpenSubKey(sub)){if(k==null)continue;foreach(var n in k.GetSubKeyNames())using(var g=k.OpenSubKey(n)){if(g==null)continue;var t=Convert.ToString(g.GetValue("gameName",""));var p=Convert.ToString(g.GetValue("path",""));if(t!=""&&p!="")list.Add(new Game{Title=t,Dir=Full(p)});}}}catch{}
   return list.Where(g=>g.Dir!=""&&Directory.Exists(g.Dir)).OrderByDescending(g=>g.Dir.Length).ToList();
  }
  public static string FindMul(List<Game> games) {var g=games.FirstOrDefault(x=>x.SteamId=="3873150");if(g==null)return "";var p=Path.Combine(g.Dir,"Mulmiyac for 3D Motion Sickness.exe");return File.Exists(p)?p:"";}
  public static string Norm(string name) {return Regex.Replace((name??"").ToLowerInvariant(),"[^\\p{L}\\p{Nd}]","");}
  public static string Classify(string html) {
   var tags=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
   foreach(Match m in Regex.Matches(html,@"<a\b[^>]*class\s*=\s*[""'][^""']*\bapp_tag\b[^""']*[""'][^>]*>(.*?)</a>",RegexOptions.IgnoreCase|RegexOptions.Singleline)){
    var tag=WebUtility.HtmlDecode(Regex.Replace(m.Groups[1].Value,"<[^>]+>","")).Trim();if(tag!="")tags.Add(tag);
   }
   if(tags.Count==0)return "unknown";
   if(tags.Contains("Utilities")||tags.Contains("Software")||tags.Contains("Animation & Modeling")||tags.Contains("Video Production"))return "no";
   if(tags.Contains("First-Person")&&(tags.Contains("Third Person")||tags.Contains("Third-Person")||tags.Contains("Isometric")||tags.Contains("Top-Down")))return "yes";
   return tags.Contains("First-Person")?"yes":"no";
  }
  public static string MatchGame(string json,string query,string path){
   var r=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(json);
   var exact=new HashSet<string>();var extended=new HashSet<string>();
   string q=Norm(query);if(q.Length<3||!r.ContainsKey("items"))return "";
   foreach(var item in (System.Collections.IEnumerable)r["items"]){
    var d=item as Dictionary<string,object>;if(d==null||!d.ContainsKey("name")||!d.ContainsKey("id"))continue;
    if(d.ContainsKey("type")&&Convert.ToString(d["type"])!="app")continue;
    var n=Convert.ToString(d["name"]);var id=Convert.ToString(d["id"]);var full=Norm(n);
    if(full==q)exact.Add(id);
    else if(q.Length>=5&&full.StartsWith(q)&&!Regex.IsMatch(n,@"(?i)\b(dlc|soundtrack|demo|upgrade|pass|bundle|pack|expansion|artbook|playtest)\b")){
     bool folder=Path.GetDirectoryName(path).Split('\\').Any(x=>Norm(x).StartsWith(full));
     if(folder||Regex.Split(n,@"\s*:\s*|\s+[-–—]\s+").Any(x=>Norm(x)==q)&&Regex.IsMatch(q,@"\d$"))extended.Add(id);
    }
   }
   return exact.Count==1?exact.First():exact.Count==0&&extended.Count==1?extended.First():"";
  }  public static Verdict Lookup(Candidate c) {
   try {
    ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
    using(var w=new NetClient()) {
     w.Encoding=Encoding.UTF8;w.Headers[HttpRequestHeader.UserAgent]="MotionGuard/1.0 (Windows utility)";
     var id=c.SteamId;
     if(String.IsNullOrEmpty(id)) {
      var exe=Regex.Replace(Path.GetFileNameWithoutExtension(c.Path),@"(?i)([-_](win64|win32|shipping|x64|x86))+$","");
      var clean=Regex.Replace(c.Title,@"(?i)\s*(win64|shipping|64-bit)\s*$","").Trim();
      foreach(var query in new[]{clean,c.Hint??"",Regex.Replace(exe,@"(?<=[a-z])(?=[A-Z0-9])"," ").Replace('_',' ')}.Distinct(StringComparer.OrdinalIgnoreCase)){
       if(Norm(query).Length<3)continue;

       var json=w.DownloadString("https://store.steampowered.com/api/storesearch/?term="+Uri.EscapeDataString(query)+"&l=english&cc=US");
       id=MatchGame(json,query,c.Path);if(id!="")break;
      }
      if(String.IsNullOrEmpty(id))return new Verdict{State="unknown",At=DateTime.UtcNow,Info="Нет совпадения в Steam"};
     }
     if(id=="3873150"||!Regex.IsMatch(id,@"^\d+$"))return new Verdict{State="no",At=DateTime.UtcNow,Info="Не игра"};
     var html=w.DownloadString("https://store.steampowered.com/app/"+id+"/?l=english&cc=US");
     var state=Classify(html);
     return new Verdict{State=state=="unknown"?"error":state,At=DateTime.UtcNow,Info="Steam #"+id};
    }
   } catch(Exception e) {return new Verdict{State="error",At=DateTime.UtcNow,Info="Не удалось проверить Steam: "+e.GetType().Name};}
  }
 }
 sealed class Banner:Form {
  public Banner(){FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;TopMost=true;Opacity=.79;BackColor=Color.White;StartPosition=FormStartPosition.Manual;Font=new Font("Segoe UI",18,FontStyle.Bold);var t=TextRenderer.MeasureText("Программа работает",Font);ClientSize=new Size(t.Width+56,t.Height+36);}
  protected override bool ShowWithoutActivation{get{return true;}}
  protected override CreateParams CreateParams{get{var p=base.CreateParams;p.ExStyle|=0x080800A0;return p;}}
  protected override void OnPaint(PaintEventArgs e){using(var pen=new Pen(Color.Black,4))e.Graphics.DrawRectangle(pen,2,2,Width-4,Height-4);TextRenderer.DrawText(e.Graphics,"Программа работает",Font,ClientRectangle,Color.Black,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);}
  public void Display(Rectangle b){Location=new Point(b.Left+(b.Width-Width)/2,b.Top+(b.Height-Height)/2);if(!Visible)Show();}
 }
 sealed class Agent : ApplicationContext {
  const string MulName="Mulmiyac for 3D Motion Sickness";
  const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
  readonly string configDir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MotionGuardTest");
  readonly JavaScriptSerializer ser=new JavaScriptSerializer{MaxJsonLength=20000000};
  Settings cfg; List<Game> games=new List<Game>(); DateTime catalogAt=DateTime.MinValue;
  readonly Dictionary<int,Candidate> candidates=new Dictionary<int,Candidate>();
  readonly HashSet<string> pending=new HashSet<string>();
  readonly HashSet<string> active=new HashSet<string>();
  readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer{Interval=1500};
  NotifyIcon tray; Form form; Label status, last; ListBox roots; ToolStripMenuItem online;
  string info="Ожидание запуска игры"; string lastGame=""; bool exiting=false;  [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint id);
  [DllImport("user32.dll")]static extern bool DestroyIcon(IntPtr h);
  static Icon Logo(){
   using(var bmp=new Bitmap(64,64))using(var g=Graphics.FromImage(bmp)){
    g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
    using(var brush=new SolidBrush(Color.FromArgb(22,97,193)))g.FillPolygon(brush,new[]{new Point(32,1),new Point(60,11),new Point(57,40),new Point(48,52),new Point(32,63),new Point(16,52),new Point(7,40),new Point(4,11)});
    using(var pen=new Pen(Color.White,6))g.DrawLines(pen,new[]{new Point(16,40),new Point(16,20),new Point(32,34),new Point(48,20),new Point(48,40)});
    var handle=bmp.GetHicon();try{return (Icon)Icon.FromHandle(handle).Clone();}finally{DestroyIcon(handle);}
   }
  }
  public Agent() {
   cfg=Load();cfg.Mode=Math.Max(0,Math.Min(2,cfg.Mode));cfg.DelayStart=Math.Max(0,Math.Min(120,cfg.DelayStart));cfg.DelayStop=Math.Max(0,Math.Min(120,cfg.DelayStop)); if(cfg.Cache!=null)foreach(var k in cfg.Cache.Keys.ToArray())if(cfg.Cache[k].State=="unknown"&&(cfg.Cache[k].Info!="Нет совпадения в Steam"||cfg.Cache[k].At<DateTime.UtcNow.AddDays(-1)))cfg.Cache.Remove(k); if(cfg.Rules==null)cfg.Rules=new List<Rule>();if(cfg.Roots==null)cfg.Roots=new List<string>();if(cfg.Cache==null)cfg.Cache=new Dictionary<string,Verdict>();
   tray=new NotifyIcon{Icon=Logo(),Text="MotionGuard — ожидание игры",Visible=true};
   var menu=new ContextMenuStrip();menu.Items.Add("Настройки",null,(s,e)=>ShowSettings());menu.Items.Add("Пауза / Продолжить",null,(s,e)=>{cfg.Paused=!cfg.Paused;dirty=true;Log(cfg.Paused?"Пауза":"Продолжение");Save();UpdateStatus(cfg.Paused?"Пауза":"Наблюдение");});menu.Items.Add("Выход",null,(s,e)=>RequestQuit());tray.ContextMenuStrip=menu;tray.DoubleClick+=(s,e)=>ShowSettings();
   foldTimer.Tick+=(s,e)=>Fold();timer.Tick+=(s,e)=>TickSafe();ShowSettings();if(storageBlocked){MessageBox.Show("Не удалось прочитать настройки и резервную копию. Сохранение отключено. Подробности в журнале.");}StartEvents();timer.Start();
  }
  string FileAt(string name){return Path.Combine(configDir,name);}
  bool storageBlocked;
  void Log(string message){
   try{
    Directory.CreateDirectory(configDir);var path=FileAt("events.log");
    if(File.Exists(path)&&new FileInfo(path).Length>=512000)File.Replace(path,FileAtOrCreate(),null);
    File.AppendAllText(path,DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+"  "+message.Replace('\n',' ').Replace('\r',' ')+Environment.NewLine,Encoding.UTF8);
   }catch{}
  }
  string FileAtOrCreate(){var old=FileAt("previous.log");if(!File.Exists(old))File.WriteAllText(old,"");return old;}
  void Journal(){
   try{Log("Открыт журнал");Process.Start("notepad.exe","\""+FileAt("events.log")+"\"");}catch(Exception e){MessageBox.Show(e.Message);}
  }
  Settings ReadSettings(string p){
   var raw=File.ReadAllText(p);
   var data=ser.Deserialize<Settings>(raw);if(data!=null&&!raw.Contains("\"Mode\""))data.ForceClose=false;
   if(data==null||data.Names==null||data.Cache==null||data.Hidden==null||data.WindowKeys==null||data.Rules==null||data.Roots==null||!raw.Contains("\"Names\"")||!raw.Contains("\"Rules\"")||data.Cache.Values.Any(v=>v==null)||data.Rules.Any(r=>r==null||r.Path==null))throw new InvalidDataException();
   return data;
  }
  Settings Load(){
   string p=FileAt("settings.json"),bak=p+".bak";
   if(!File.Exists(p)&&!File.Exists(bak))return new Settings();
   try{return ReadSettings(p);}catch{
    try{
     var restored=ReadSettings(bak);
     if(File.Exists(p))File.Move(p,p+".bad-"+DateTime.Now.Ticks);
     File.Copy(bak,p);Log("Настройки восстановлены из резервной копии");return restored;
    }catch{storageBlocked=true;Log("Ошибка чтения настроек. Запись отключена");return new Settings();}
   }
  }
  void Save(){
   if(storageBlocked)return;
   try{
    Directory.CreateDirectory(configDir);string p=FileAt("settings.json"),tmp=p+".tmp";
    File.WriteAllText(tmp,ser.Serialize(cfg),Encoding.UTF8);ReadSettings(tmp);
    if(File.Exists(p))File.Replace(tmp,p,p+".bak");else{File.Move(tmp,p);File.Copy(p,p+".bak",true);}
   }catch(Exception e){Log("Ошибка сохранения "+e.Message);UpdateStatus("Ошибка сохранения "+e.Message);}
  }
  void RemoveRoot(string path,bool stop){
   if(!cfg.Roots.Remove(path))return;
   if(stop){
    if(!cfg.Excluded.Contains(path))cfg.Excluded.Add(path);
    foreach(var id in candidates.Keys.Where(i=>Catalog.Under(candidates[i].Path,path)).ToArray())candidates.Remove(id);
   }
   Log(stop?"Наблюдение за папкой остановлено":"Папка убрана, известные игры сохранены");Save();Fill();dirty=true;TickSafe();
  }
  void AskRemove(){
   var path=clickedFolder;clickedFolder=null;if(path==null)return;
   var result=MessageBox.Show(form,"Продолжать отслеживать уже известные игры из папки?\n"+path+"\n\nДа — оставить известные игры.\nНет — остановить наблюдение за всеми EXE в папке до её повторного добавления.\nФайлы на диске не удаляются.","Убрать папку",MessageBoxButtons.YesNoCancel,MessageBoxIcon.Question);
   if(result!=DialogResult.Cancel)RemoveRoot(path,result==DialogResult.No);
  }
  bool Excluded(string path){return cfg.Excluded.Any(d=>Catalog.Under(path,d));}
  delegate void EventProc(IntPtr hook,uint ev,IntPtr hwnd,int obj,int child,uint tid,uint time);
  [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint first,uint last,IntPtr module,EventProc fn,uint pid,uint tid,uint flags);
  [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
  EventProc callback;IntPtr focus,windowsHook;
  bool dirty=true,scanning,reading;
  DateTime nextScan,scanLimit;List<Win> snapshot=new List<Win>();string lastActive="";
  void StartEvents(){
   callback=(hook,ev,h,obj,child,tid,time)=>{if(obj==0&&child==0)dirty=true;};
   focus=SetWinEventHook(3,3,IntPtr.Zero,callback,0,0,2);
   windowsHook=SetWinEventHook(0x8001,0x8003,IntPtr.Zero,callback,0,0,2);
   Log(focus==IntPtr.Zero||windowsHook==IntPtr.Zero?"События окон недоступны, частая проверка":"Наблюдение за окнами включено");
  }
  void RefreshCatalog(){
   if(reading||DateTime.UtcNow<catalogAt)return;
   reading=true;catalogAt=DateTime.UtcNow.AddMinutes(5);
   Task.Run(()=>Catalog.Read()).ContinueWith(t=>{
    reading=false;if(exiting)return;
    if(t.IsFaulted){Log("Ошибка чтения библиотек "+t.Exception.GetBaseException().Message);return;}
    games=t.Result;dirty=true;Log("Записей в библиотеках "+games.Count);
   },TaskScheduler.FromCurrentSynchronizationContext());
  }
  void Scan(){
   if(scanning||DateTime.UtcNow<scanLimit||(!dirty&&DateTime.UtcNow<nextScan))return;
   scanning=true;scanLimit=DateTime.UtcNow.AddSeconds(1);dirty=false;nextScan=DateTime.UtcNow.AddSeconds(focus==IntPtr.Zero||windowsHook==IntPtr.Zero?2:15);
   var known=new Dictionary<string,string>(cfg.Names);var rootsCopy=cfg.Roots.ToArray();var catalog=games;
   Task.Run(()=>{
    var all=Windows();
    foreach(var w in all)try{
     if(w.File==""||w.Exe.Equals(MulName+".exe",StringComparison.OrdinalIgnoreCase))continue;
     var g=catalog.FirstOrDefault(x=>Catalog.Under(w.File,x.Dir));if(g!=null&&g.SteamId=="3873150")continue;
     var root=rootsCopy.Where(r=>Catalog.Under(w.File,r)).OrderByDescending(r=>r.Length).FirstOrDefault();
     string name;
     if(!known.TryGetValue(w.Key,out name)){
      if(g!=null)name=g.Title;
      else if(root!=null){
       name=FileVersionInfo.GetVersionInfo(w.File).ProductName;
       if(String.IsNullOrWhiteSpace(name)||Regex.IsMatch(name,@"^(Unity|Unreal Engine|UE[45]Game|Shipping|Game)$",RegexOptions.IgnoreCase)){
        name=w.File.Substring(root.Length+1).Split('\\')[0];if(name.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))name=Path.GetFileNameWithoutExtension(w.File);
       }
      }else continue;
     }
     using(var p=Process.GetProcessById(w.Id)){
      var start=Started(p);if(start!=0)w.Game=new Candidate{Key=w.Key,Title=name,Hint=SafeHint(w,name),Path=w.File,SteamId=g==null?null:g.SteamId,Pid=w.Id,Started=start};
     }
    }catch{}
    return all;
   }).ContinueWith(t=>{
    scanning=false;if(exiting||cfg.Paused)return;
    if(t.IsFaulted){Log("Ошибка обзора окон "+t.Exception.GetBaseException().Message);return;}
    snapshot=t.Result;bool changed=false;
    foreach(var w in snapshot){
     var c=w.Game;if(c==null||IsTarget(c.Path)||Excluded(c.Path)||candidates.ContainsKey(c.Pid)||!Alive(c.Pid,c.Started))continue; if(forgotten.ContainsKey(c.Key)&&forgotten[c.Key]==c.Started)continue;
     if(!cfg.Names.ContainsKey(c.Key)){
      if(!cfg.Roots.Any(r=>Catalog.Under(c.Path,r))&&!games.Any(g=>Catalog.Under(c.Path,g.Dir)))continue;
      cfg.Names[c.Key]=c.Title;if(Helper(c.Path)&&!cfg.Ignored.Contains(c.Key))cfg.Ignored.Add(c.Key);changed=true;
     }
     if(cfg.Ignored.Contains(c.Key))continue;c.Title=cfg.Names[c.Key];candidates[c.Pid]=c;Remember(c.Key);
     var rule=FindRule(c.Path);Log("Обнаружено "+w.Exe+" • "+(rule!=null?(rule.Enable?"включать вручную":"пропускать вручную"):cfg.Cache.ContainsKey(c.Key)?"локальная база":"новая игра"));
    }
    if(changed){Save();Fill();}
    TickSafe();
   },TaskScheduler.FromCurrentSynchronizationContext());
  }
  void TrackWindows(ref Rectangle bounds){
   if(cfg.Paused||cfg.WindowKeys.Count==0)return;
   foreach(var w in snapshot){
    if(w.File!=""&&(IsTarget(w.File)||Excluded(w.File))||cfg.Ignored.Contains(w.Key)||!cfg.WindowKeys.ContainsKey(w.Key))continue;
    uint id;GetWindowThreadProcessId(w.Handle,out id);if(id!=w.Id||!IsWindowVisible(w.Handle))continue;
    var rule=FindRule(w.Key);if(rule!=null&&rule.Enable){active.Add(cfg.Names[w.Key]);bounds=Screen.FromHandle(w.Handle).Bounds;}
   }
  }
  static long Started(Process p){try{return p.StartTime.ToUniversalTime().Ticks;}catch{return 0;}}
  static string ProcPath(Process p){try{return Catalog.Full(p.MainModule.FileName);}catch{return "";}}
  static bool Alive(int pid,long started){try{using(var p=Process.GetProcessById(pid))return !p.HasExited&&started!=0&&Started(p)==started;}catch{return false;}}
  Rule FindRule(string p){return cfg.Rules.FirstOrDefault(x=>String.Equals(x.Path,p,StringComparison.OrdinalIgnoreCase));}
  Banner banner=new Banner();
  ListView table=new ListView{Dock=DockStyle.Fill,View=View.Details,FullRowSelect=true,HideSelection=false,MultiSelect=true};
  readonly List<string> recent=new List<string>();
  void Remember(string key){
   recent.Remove(key);recent.Insert(0,key);RefreshLast();
  }
  void RefreshLast(){
   var k=recent.FirstOrDefault(x=>cfg.Names.ContainsKey(x)&&!cfg.Ignored.Contains(x)&&!cfg.Hidden.Contains(x));
   lastGame=k==null?"":cfg.Names[k];
   if(last!=null)last.Text="Последняя игра: "+(lastGame==""?"—":lastGame);
  }
  Dictionary<string,DateTime> retry=new Dictionary<string,DateTime>();
  delegate bool EnumProc(IntPtr h,IntPtr data);
  [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc fn,IntPtr data);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h,StringBuilder s,int n);
  readonly int self=Process.GetCurrentProcess().Id;
  class Win {
   public Candidate Game;public IntPtr Handle;public int Id;public string Title,Exe,File;
   public string Key{get{return File!=""?File.ToLowerInvariant():"@window-"+Uri.EscapeDataString(Exe+"|"+Title).ToLowerInvariant();}}
   public override string ToString(){return Title+"    •    "+Exe+"    (PID "+Id+")";}
  }
  Win ReadWin(IntPtr h){
   uint id;GetWindowThreadProcessId(h,out id);if(id==0||id==self||!IsWindowVisible(h))return null;
   var buf=new StringBuilder(1024);GetWindowText(h,buf,1024);var title=buf.ToString().Trim();
   string file="",exe="";try{using(var p=Process.GetProcessById((int)id)){file=ProcPath(p);exe=p.ProcessName+".exe";}}catch{}
   if(title==""&&file=="")return null;
   return new Win{Handle=h,Id=(int)id,Title=title==""?exe:title,Exe=exe,File=file};
  }
  List<Win> Windows(){
   var list=new List<Win>();EnumWindows((h,d)=>{try{var w=ReadWin(h);if(w!=null)list.Add(w);}catch{}return true;},IntPtr.Zero);return list;
  }
  void Register(Win w,bool yes){
   var k=w.Key;InvalidateResult(k);cfg.Names[k]=w.Title;cfg.Rules.RemoveAll(r=>String.Equals(r.Path,k,StringComparison.OrdinalIgnoreCase));
   cfg.Rules.Add(new Rule{Path=k,Enable=yes});cfg.WindowKeys[k]=w.Exe;snapshot.RemoveAll(x=>x.Handle==w.Handle);snapshot.Add(w);dirty=true;Log("Окно "+w.Exe+(yes?" • включать":" • пропускать"));Remember(k);Save();Reveal(k);
   foreach(ListViewItem i in table.Items)if((string)i.Tag==k){i.Selected=true;i.EnsureVisible();}
   TickSafe();
  }
  void ConfirmWin(Win w){
   if(w==null){MessageBox.Show("Окно не найдено. Выберите игру из списка открытых окон.");return;}
   var now=ReadWin(w.Handle);if(now==null||now.Id!=w.Id){MessageBox.Show("Окно уже закрыто.");return;}
   var reply=MessageBox.Show(form,"Включать надпись при запуске этой игры?\n\n"+w.Title+"\n"+(w.File==""?"Путь недоступен. Совпадение по заголовку и имени процесса.":w.File)+"\n\nДа — включать. Нет — пропускать.","Запомнить окно",MessageBoxButtons.YesNoCancel,MessageBoxIcon.Question);
   if(reply!=DialogResult.Cancel)Register(w,reply==DialogResult.Yes);
  }
  void Pick(){
   using(var dlg=new Form{Text="Выберите окно игры",ClientSize=new Size(700,390),StartPosition=FormStartPosition.CenterParent,Font=form.Font,Padding=new Padding(12)}){
    var list=new ListBox{Dock=DockStyle.Fill,HorizontalScrollbar=true};
    var footer=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=44};
    Action refresh=()=>{list.Items.Clear();foreach(var w in Windows().OrderBy(x=>x.Title))list.Items.Add(w);};
    Action choose=()=>{if(list.SelectedItem!=null)dlg.DialogResult=DialogResult.OK;};
    AddButton(footer,"Выбрать",choose);AddButton(footer,"Обновить",refresh);
    list.DoubleClick+=(s,e)=>choose();dlg.Controls.Add(list);dlg.Controls.Add(footer);refresh();
    if(dlg.ShowDialog(form)==DialogResult.OK)ConfirmWin((Win)list.SelectedItem);
   }
  }
  void Capture(){
   form.Hide();var delay=new System.Windows.Forms.Timer{Interval=5000};
   delay.Tick+=(s,e)=>{delay.Stop();delay.Dispose();var w=ReadWin(GetForegroundWindow());ShowSettings();ConfirmWin(w);};delay.Start();
  }
  readonly int sessionId=Process.GetCurrentProcess().SessionId;Process owned;
  DateTime due,stopDue,deadline,closeSent,requestedAt;
  bool session,attempted,waiting,stopAsked,ownedForce;
  string expected="",feedback="";
  bool shuttingDown;
  void Report(string s){if(feedback!=s){feedback=s;Log(s);}}
  static bool Same(string a,string b){return String.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
  bool IsTarget(string file){return cfg.Mode==2&&Same(file,cfg.MulPath)||Same(Path.GetFileNameWithoutExtension(file),MulName);}
  Process Existing(string path,out bool uncertain){
   uncertain=false; Process found=null;
   foreach(var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(path))){
    try{
     if(p.SessionId!=sessionId){p.Dispose();continue;}
     string file=ProcPath(p);
     if(file=="")uncertain=true;
     if(found==null&&Same(path,file)){found=p;continue;}
    }catch{uncertain=true;}
    p.Dispose();
   }
   return found;
  }
  [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr hwnd,int cmd);
  [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
  [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd,int index);
  readonly System.Windows.Forms.Timer foldTimer=new System.Windows.Forms.Timer{Interval=200};
  DateTime foldUntil;
  IntPtr stableWindow;
  void BeginFold(){
   foldTimer.Stop();stableWindow=IntPtr.Zero;
   if(owned==null||cfg.WindowAction==0||!Same(Path.GetFileNameWithoutExtension(expected),MulName)||shuttingDown||!session)return;
   foldUntil=DateTime.UtcNow.AddSeconds(15);foldTimer.Start();
  }
  void Fold(){
   try{
    if(owned==null||owned.HasExited||!session||shuttingDown||stopAsked||cfg.Paused||cfg.WindowAction==0||DateTime.UtcNow>=foldUntil){foldTimer.Stop();return;}
    owned.Refresh();var h=owned.MainWindowHandle;
    if(h==IntPtr.Zero||!IsWindowVisible(h)||IsIconic(h))return;
    if((GetWindowLong(h,-16)&0x00C00000)!=0x00C00000)return;
    var title=owned.MainWindowTitle;
    if(title.IndexOf("Mulmiyac",StringComparison.OrdinalIgnoreCase)<0)return;
    if(stableWindow!=h){stableWindow=h;return;}
    uint pid;GetWindowThreadProcessId(h,out pid);
    if(pid!=owned.Id||!Same(ProcPath(owned),expected))return;
    foldTimer.Stop();
    if(cfg.WindowAction==2)Log(owned.CloseMainWindow()?"Mulmiyac • отправлено закрытие окна для трея":"Mulmiyac • окно не приняло закрытие");
    else Log(ShowWindowAsync(h,7)?"Mulmiyac • отправлено сворачивание":"Mulmiyac • не удалось свернуть");
   }catch(Exception e){foldTimer.Stop();Log("Ошибка сворачивания "+e.Message);}
  }  void StartTarget(DateTime now){
   attempted=true;ownedForce=cfg.ForceClose;
   try{
    expected=cfg.Mode==1?Catalog.FindMul(games):cfg.MulPath;
    if(!File.Exists(expected)||!Same(Path.GetExtension(expected),".exe")||Same(Application.ExecutablePath,expected)){
     Report(cfg.Mode==1?"Mulmiyac не найден в Steam. Выберите EXE.":"Проверьте путь к EXE");return;
    }
    bool uncertain;
    using(var existing=Existing(expected,out uncertain)){
     if(existing!=null||uncertain){Report(existing!=null?"Уже открыто вручную":"Невозможно проверить процесс");return;}
    }
    requestedAt=DateTime.UtcNow;
    if(cfg.Mode==1){
     var steam=Path.Combine(Catalog.SteamRoot(),"steam.exe");
     if(!File.Exists(steam)){Report("Steam.exe не найден");return;}
     using(var launcher=Process.Start(new ProcessStartInfo(steam,"-applaunch 3873150"){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(steam)})){}
     waiting=true;deadline=now.AddSeconds(60);Report("Ожидание Mulmiyac в Steam");
    }else{
     owned=Process.Start(new ProcessStartInfo(expected){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(expected)});
     if(owned==null)throw new InvalidOperationException();BeginFold();
     Report("Запущено • "+Path.GetFileName(expected));
    }
   }catch(Exception e){Report("Ошибка запуска • "+e.Message);}
  }
  bool FullExitEnabled(){return cfg.FullExit&&Same(Path.GetFileNameWithoutExtension(expected),MulName);}
  void StopOwned(DateTime now){
   if(owned==null)return;
   try{
    if(owned.HasExited){owned.Dispose();owned=null;return;}
    if(!stopAsked){
     stopAsked=true;closeSent=now;foldTimer.Stop();owned.Refresh();
     bool sent=owned.CloseMainWindow();if(FullExitEnabled()&&!sent)closeSent=now.AddSeconds(-2);
     Report(sent?"Запрошено закрытие":"Нет доступного окна для закрытия");
    }
    if((now-closeSent).TotalSeconds>=(FullExitEnabled()?2:8)){
     if((FullExitEnabled()||ownedForce)&&!owned.HasExited&&Same(ProcPath(owned),expected)){owned.Kill();Report("Процесс завершён принудительно");}
     else if(!owned.HasExited)Report("Закройте приложение вручную");
    }
   }catch(Exception e){Report("Ошибка закрытия • "+e.Message);}
  }
  void Drive(bool wanted,DateTime now){
   if(waiting){
    bool uncertain;var p=Existing(expected,out uncertain);
    if(p!=null){
     if(Started(p)>=requestedAt.AddMilliseconds(-150).Ticks&&!uncertain){owned=p;BeginFold();Report("Mulmiyac запущен");}
     else{p.Dispose();Report("Запуск не подтверждён");}
     waiting=false;
    }else if(now>=deadline){waiting=false;Report("Steam не запустил Mulmiyac за 60 с");}
   }
   if(owned!=null&&owned.HasExited){
    owned.Dispose();owned=null;
    if(stopAsked){Report("Приложение закрыто");attempted=false;}
    else Report("Приложение завершилось");
    stopAsked=false;
   }
   if(wanted){
    if(!session){if(stopAsked&&owned!=null){stopAsked=false;Report("Закрытие отменено • игра запущена");}session=true;due=now.AddSeconds(cfg.DelayStart);attempted=owned!=null||waiting;stopDue=DateTime.MinValue;if(!attempted)Report("Ожидание запуска");}
    if(!attempted&&owned==null&&!waiting&&now>=due){
     if(cfg.Mode==1&&reading&&now<due.AddSeconds(15))return;
     StartTarget(now);
    }
   }else{
    if(session){session=false;attempted=false;stopDue=now.AddSeconds(cfg.DelayStop);}
    if(owned!=null&&(shuttingDown||now>=stopDue))StopOwned(now);
    if(owned==null&&!waiting)feedback="";
   }
  }
  string StartupCommand(){return "\""+Application.ExecutablePath+"\" --tray";}
  bool StartupEnabled(){
   try{using(var key=Registry.CurrentUser.OpenSubKey(RunKey))return key!=null&&Same(Convert.ToString(key.GetValue("MotionGuard21","")),StartupCommand());}catch{return false;}
  }
  void SetStartup(bool on){
   using(var key=Registry.CurrentUser.CreateSubKey(RunKey)){
    if(on)key.SetValue("MotionGuard21",StartupCommand(),RegistryValueKind.String);
    else if(Same(Convert.ToString(key.GetValue("MotionGuard21","")),StartupCommand()))key.DeleteValue("MotionGuard21",false);
   }
   if(StartupEnabled()!=on)throw new IOException("Windows не сохранила настройку автозапуска.");
  }

  void Options(){
   using(var d=new Form{Text="Запуск и завершение",Icon=form.Icon,Font=form.Font,ClientSize=new Size(570,516),FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,StartPosition=FormStartPosition.CenterParent}){
    var mode=new ComboBox{Left=20,Top=43,Width=530,DropDownStyle=ComboBoxStyle.DropDownList};
    mode.Items.AddRange(new object[]{"Тестовая надпись","Mulmiyac через Steam","Запуск выбранного EXE"});mode.SelectedIndex=cfg.Mode;
    var file=new TextBox{Left=20,Top=88,Width=415,ReadOnly=true,Text=cfg.MulPath};
    var browse=new Button{Left=445,Top=84,Width=105,Height=33,Text="Выбрать…"};
    browse.Click+=(s,e)=>{using(var dlg=new OpenFileDialog{Title="Выберите программу для запуска",Filter="Приложения (*.exe)|*.exe",FileName=file.Text})if(dlg.ShowDialog(d)==DialogResult.OK)file.Text=dlg.FileName;};
    var start=new NumericUpDown{Left=20,Top=160,Width=230,Maximum=120,Value=cfg.DelayStart};
    var stop=new NumericUpDown{Left=300,Top=160,Width=250,Maximum=120,Value=cfg.DelayStop};
    var fold=new ComboBox{Left=20,Top=331,Width=530,DropDownStyle=ComboBoxStyle.DropDownList};
    fold.Items.AddRange(new object[]{"Оставить окно без изменений","Свернуть окно","В трей через × (если крестик не завершает Mulmiyac)"});
    fold.SelectedIndex=Math.Max(0,Math.Min(2,cfg.WindowAction));
    d.Controls.Add(new Label{Left=20,Top=303,Width=530,Text="Окно Mulmiyac после автоматического запуска"});
    d.Controls.Add(fold);
    var force=new ComboBox{Left=20,Top=219,Width=530,DropDownStyle=ComboBoxStyle.DropDownList};
    force.Items.AddRange(new object[]{"Запросить обычное закрытие","Завершить процесс, если он не закрылся за 8 секунд","Полностью закрыть Mulmiyac, включая трей"});
    force.SelectedIndex=cfg.FullExit?2:cfg.ForceClose?1:0;
    d.Controls.Add(new Label{Left=20,Top=193,Width=530,Text="После выхода из последней подходящей игры"});
    var note=new Label{Left=20,Top=251,Width=530,Height=51};    var auto=new CheckBox{Left=20,Top=378,AutoSize=true,Text="Запускать MotionGuard в трее при входе в Windows",Checked=StartupEnabled()};
    var hint=new Label{Left=20,Top=412,Width=530,Height=44,Text="Для автозапуска оставьте MotionGuard в постоянной папке."};
    var ok=new Button{Left=300,Top=460,Width=122,Height=36,Text="Сохранить"};
    var cancel=new Button{Left=432,Top=460,Width=118,Height=36,Text="Отмена",DialogResult=DialogResult.Cancel};
    d.Controls.AddRange(new Control[]{new Label{Text="Режим работы",Left=20,Top=13,Width=450},mode,file,browse,new Label{Left=20,Top=131,Width=260,Text="Задержка запуска, с"},new Label{Left=300,Top=131,Width=250,Text="Задержка закрытия, с"},start,stop,force,note,auto,hint,ok,cancel});
    d.CancelButton=cancel;d.AcceptButton=ok;
    Action refresh=()=>{fold.Enabled=mode.SelectedIndex>0;file.Enabled=browse.Enabled=mode.SelectedIndex==2;start.Enabled=stop.Enabled=force.Enabled=mode.SelectedIndex>0;
     note.Text=mode.SelectedIndex==0?"Тестовая надпись исчезнет после выхода из игры.":force.SelectedIndex==2?"Только для Mulmiyac. Процесс в трее завершается принудительно. Несохранённые изменения могут потеряться.":force.SelectedIndex==1?"Принудительное завершение может привести к потере изменений.":"Если приложение свернётся в трей, оно может остаться запущенным.";};    mode.SelectedIndexChanged+=(s,e)=>refresh();force.SelectedIndexChanged+=(s,e)=>refresh();refresh();
    ok.Click+=(s,e)=>{
     if(mode.SelectedIndex==2&&(!File.Exists(file.Text)||!Same(Path.GetExtension(file.Text),".exe")||Same(file.Text,Application.ExecutablePath))){MessageBox.Show(d,"Выберите существующий EXE другой программы.");return;}
     if((waiting||owned!=null)&&(mode.SelectedIndex!=cfg.Mode||!Same(file.Text,cfg.MulPath))){MessageBox.Show(d,"Сначала закройте запущенную программу и дождитесь завершения запуска.");return;}
     if(mode.SelectedIndex==2&&force.SelectedIndex==2&&!Same(Path.GetFileNameWithoutExtension(file.Text),MulName)){MessageBox.Show(d,"Для этого режима выберите оригинальный EXE Mulmiyac.");return;}
     try{if(auto.Checked!=StartupEnabled())SetStartup(auto.Checked);}catch(Exception err){MessageBox.Show(d,err.Message);return;}
     cfg.WindowAction=fold.SelectedIndex;cfg.Mode=mode.SelectedIndex;cfg.MulPath=file.Text;cfg.DelayStart=(int)start.Value;cfg.DelayStop=(int)stop.Value;cfg.ForceClose=force.SelectedIndex==1;cfg.FullExit=force.SelectedIndex==2;
     if(owned==null&&!waiting){session=false;attempted=false;}else ownedForce=cfg.ForceClose;
     Save();Log("Режим • "+mode.Text);form.Text="MotionGuard 1.2  •  "+mode.Text;d.DialogResult=DialogResult.OK;
    };
    Colors(d);d.ShowDialog(form);
   }
  }
  void RequestQuit(){
   if(shuttingDown)return;
   if(owned==null&&!waiting){Quit();return;}
   shuttingDown=true;form.Hide();Drive(false,DateTime.UtcNow);
  }
  void FinishQuit(){
   Drive(false,DateTime.UtcNow);
   if(!waiting&&(owned==null||stopAsked&&(DateTime.UtcNow-closeSent).TotalSeconds>9))Quit();
  }
  void TickSafe(){try{Tick();}catch(Exception e){Log(e.Message);UpdateStatus(e.Message);}}
  void Tick(){if(shuttingDown){FinishQuit();return;}
   foreach(var id in candidates.Keys.ToArray())if(!Alive(id,candidates[id].Started)){Log("Завершено "+Path.GetFileName(candidates[id].Path));candidates.Remove(id);}
   if(!cfg.Paused){RefreshCatalog();Scan();}
   active.Clear();Rectangle bounds=Screen.PrimaryScreen.Bounds;
   if(!cfg.Paused)foreach(var c in candidates.Values){
    if(IsTarget(c.Path)||cfg.Ignored.Contains(c.Key))continue;    var r=FindRule(c.Path);Verdict v;
    if(r==null&&!cfg.Cache.TryGetValue(c.Key,out v)){
     if(cfg.Online&&pending.Count==0&&(!retry.ContainsKey(c.Key)||retry[c.Key]<DateTime.UtcNow))Query(c,false);






     continue;

    }
    if(r==null&&cfg.Cache[c.Key].State=="unknown"&&cfg.Notify&&!cfg.Hidden.Contains(c.Key)&&notified.Add(c.Key))tray.ShowBalloonTip(6000,"Игра не распознана",c.Title+" — выберите решение через правую кнопку мыши в списке.",ToolTipIcon.Info);    if(r!=null?r.Enable:cfg.Cache[c.Key].State=="yes"){
     active.Add(c.Title);try{using(var p=Process.GetProcessById(c.Pid))bounds=Screen.FromHandle(p.MainWindowHandle).Bounds;}catch{}
    }
   }
   TrackWindows(ref bounds);var nowActive=String.Join(", ",active.OrderBy(x=>x));if(nowActive!=lastActive){Log(nowActive==""?"Нет активных игр":"Активные игры • "+nowActive);lastActive=nowActive;}if(active.Count>0&&cfg.Mode==0)banner.Display(bounds);else banner.Hide();Drive(cfg.Mode!=0&&active.Count>0,DateTime.UtcNow);
   UpdateStatus(feedback!=""?feedback:cfg.Paused?"Пауза":active.Count>0?"Включено • "+String.Join(", ",active):pending.Count>0?"Проверка тегов Steam…":"Ожидание игры от первого лица");
  }
  void Quit(){exiting=true;foldTimer.Dispose();timer.Stop();UnhookWinEvent(focus);UnhookWinEvent(windowsHook);Log("Выход");folders.Dispose();addMenu.Dispose();folderMenu.Dispose();rowMenu.Dispose();banner.Dispose();tray.Dispose();form.Dispose();ExitThread();}
  ComboBox filter=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=155};
  Dictionary<string,long> forgotten=new Dictionary<string,long>();
  HashSet<string> notified=new HashSet<string>();
  Dictionary<string,int> revisions=new Dictionary<string,int>();
  int VersionOf(string k){return revisions.ContainsKey(k)?revisions[k]:0;}
  void InvalidateResult(string k){revisions[k]=VersionOf(k)+1;retry.Remove(k);notified.Remove(k);}
  static bool Helper(string path){
   return Regex.IsMatch(Path.GetFileNameWithoutExtension(path),@"(?i)(launcher|unins\d*|crashreportclient(?:-win64-shipping)?|crashhandler(?:64)?|updater|easyanticheat(?:_eos)?_setup|redist|^setup|^install|^unitycrashhandler(?:32|64)?)$");
  }
  void Forget(string k){
   InvalidateResult(k);
   foreach(var c in candidates.Values.Where(x=>x.Key==k).ToArray()){forgotten[k]=c.Started;candidates.Remove(c.Pid);}
   cfg.Rules.RemoveAll(r=>r.Path==k);cfg.Cache.Remove(k);cfg.WindowKeys.Remove(k);
   cfg.Hidden.Remove(k);cfg.Ignored.Remove(k);cfg.Names.Remove(k);cfg.Ids.Remove(k);recent.Remove(k);
   Save();Fill();TickSafe();
  }
  void Ignore(string k,bool value){
   if(value){if(!cfg.Ignored.Contains(k))cfg.Ignored.Add(k);cfg.Hidden.Remove(k);recent.Remove(k);}
   else cfg.Ignored.Remove(k);
   InvalidateResult(k);dirty=true;Save();Fill();TickSafe();
  }
  string Ask(string title,string label,string initial){
   using(var d=new Form{Text=title,Font=form.Font,ClientSize=new Size(470,135),StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false}){
    var input=new TextBox{Left=12,Top=43,Width=446,Text=initial,MaxLength=150};
    var ok=new Button{Text="Сохранить",Left=230,Top=88,Width=110,Height=32,DialogResult=DialogResult.OK};
    var cancel=new Button{Text="Отмена",Left=348,Top=88,Width=110,Height=32,DialogResult=DialogResult.Cancel};
    d.Controls.AddRange(new Control[]{new Label{Text=label,Left=12,Top=12,Width=450,Height=28},input,ok,cancel});d.AcceptButton=ok;d.CancelButton=cancel;
    return d.ShowDialog(form)==DialogResult.OK?input.Text.Trim():null;
   }
  }
  void Rename(string k,string title){
   if(String.IsNullOrWhiteSpace(title))return;
   InvalidateResult(k);cfg.Names[k]=title;foreach(var c in candidates.Values.Where(x=>x.Key==k))c.Title=title;
   Save();Fill();
  }
  void Recheck(string k){
   if(!cfg.Online){MessageBox.Show("Включите проверку Steam в настройках.");return;}
   if(pending.Contains(k))return;
   var g=games.FirstOrDefault(x=>Catalog.Under(k,x.Dir));
   var c=new Candidate{Title=cfg.Names[k],Path=k,Key=k,SteamId=g==null?null:g.SteamId};
   InvalidateResult(k);Query(c,true);
  }
  void Query(Candidate c,bool manual){
   var k=c.Key;int version=VersionOf(k);
   c=new Candidate{Key=k,Title=c.Title,Path=c.Path,Hint=c.Hint,SteamId=cfg.Ids.ContainsKey(k)?cfg.Ids[k]:c.SteamId};
   pending.Add(k);Log("Запрос Steam • "+c.Title);Fill();
   Task.Run(()=>Catalog.Lookup(c)).ContinueWith(t=>{
    if(exiting)return;pending.Remove(k);
    if(!cfg.Names.ContainsKey(k)||version!=VersionOf(k)){Fill();return;}
    var v=t.IsFaulted?new Verdict{State="error",Info="Ошибка запроса"}:t.Result;
    Log(c.Title+" • "+v.State+" • "+v.Info);
    if(v.State=="error")retry[k]=DateTime.UtcNow.AddMinutes(10);
    else if(!manual||v.State!="unknown"||!cfg.Cache.ContainsKey(k)){
     cfg.Cache[k]=v;
     if(manual&&(v.State=="yes"||v.State=="no"))cfg.Rules.RemoveAll(r=>r.Path==k);
     Save();
    }
    Fill();TickSafe();
    if(manual)MessageBox.Show(form,c.Title+"\n"+(v.State=="yes"?"Включать":v.State=="no"?"Пропускать":"Решение не изменено")+"\n"+v.Info,"Проверка Steam");
   },TaskScheduler.FromCurrentSynchronizationContext());
  }
  void GameAction(int n){
   var k=Selected();if(k==null||!cfg.Names.ContainsKey(k))return;
   if(n==5)Rename(k,Ask("Переименовать","Название игры для списка и поиска в Steam",cfg.Names[k]));
   if(n==6)Recheck(k);
   if(n==7){
    string id=Ask("Привязка Steam","AppID или ссылка Steam. Очистите поле для отвязки.",cfg.Ids.ContainsKey(k)?cfg.Ids[k]:"");
    if(id==null)return;
    var m=Regex.Match(id,@"^(?:https?://store\.steampowered\.com/app/)?([1-9]\d{0,9})(?:/.*)?$");
    if(id!=""&&!m.Success){MessageBox.Show("Не удалось прочитать AppID.");return;}
    if(id=="")cfg.Ids.Remove(k);else cfg.Ids[k]=m.Groups[1].Value;
    Save();Recheck(k);
   }
   if(n==8)Ignore(k,!cfg.Ignored.Contains(k));
   if(n==9&&MessageBox.Show(form,"Удалить запись «"+cfg.Names[k]+"» и её правила? Файлы игры останутся на диске. При следующем запуске игра может появиться снова.","Удалить из базы",MessageBoxButtons.YesNo,MessageBoxIcon.Question)==DialogResult.Yes)Forget(k);
   if(n==10)try{Process.Start("explorer.exe","/select,\""+k+"\"");}catch(Exception e){MessageBox.Show(e.Message);}
  }
  static string SafeHint(Win w,string name){
   var title=Regex.Replace(w.Title,@"\s+[\[\(]?(?:v?\d+\.\d+.*|DirectX.*|DX1[12].*|64-bit.*)$","",RegexOptions.IgnoreCase).Trim();
   var n=Catalog.Norm(name);
   if(n.Length<4||title.Length>75||!Catalog.Norm(title).StartsWith(n)||!Regex.IsMatch(title,@"^[\p{L}\d .:™®'_-]+$"))return "";
   return Path.GetDirectoryName(w.File).Split('\\').Any(x=>Catalog.Norm(x).StartsWith(Catalog.Norm(title)))?title:"";
  }  TextBox search=new TextBox{Width=194};
  CheckBox hiddenView=new CheckBox{AutoSize=true,Margin=new Padding(8,7,5,0)};
    readonly ContextMenuStrip rowMenu=new ContextMenuStrip();
  readonly ContextMenuStrip folderMenu=new ContextMenuStrip();
  string clickedFolder;
  bool PrepareFolder(Point point){
   int i=roots.IndexFromPoint(point);
   clickedFolder=null;
   if(i<0||i>=roots.Items.Count||!roots.GetItemRectangle(i).Contains(point))return false;
   roots.SelectedIndex=i;clickedFolder=(string)roots.Items[i];return true;
  }
  class RowSort:System.Collections.IComparer{
   public int Column,Direction=1;
   public int Compare(object x,object y){return Direction*String.Compare(((ListViewItem)x).SubItems[Column].Text,((ListViewItem)y).SubItems[Column].Text,StringComparison.CurrentCultureIgnoreCase);}
  }
  void SetupMenu(){
   var sort=new RowSort();
   table.ColumnClick+=(s,e)=>{sort.Direction=sort.Column==e.Column?-sort.Direction:1;sort.Column=e.Column;table.ListViewItemSorter=sort;table.Sort();};
   rowMenu.Items.Add("Включать",null,(s,e)=>Decide(1));
   rowMenu.Items.Add("Пропускать",null,(s,e)=>Decide(0));
   rowMenu.Items.Add("Сбросить решение",null,(s,e)=>Decide(-1));
   rowMenu.Items.Add(new ToolStripSeparator());
   rowMenu.Items.Add("Скрыть",null,(s,e)=>ToggleHidden());
   foreach(var label in new[]{"Переименовать","Определить автоматически","Привязать к Steam","Игнорировать","Удалить из базы","Открыть расположение файла"}){int index=rowMenu.Items.Count;rowMenu.Items.Add(label,null,(s,e)=>GameAction(index));}   table.MouseUp+=(s,e)=>{if(e.Button==MouseButtons.Right&&PrepareMenu(table.GetItemAt(e.X,e.Y)))rowMenu.Show(table,e.Location);};
  }
  bool PrepareMenu(ListViewItem item){
   if(item==null)return false;
   if(!item.Selected){table.SelectedItems.Clear();item.Selected=true;}
   item.Focused=true;
   int count=table.SelectedItems.Count;
   for(int n=0;n<3;n++)rowMenu.Items[n].Enabled=count==1;
   rowMenu.Items[4].Text=(hiddenView.Checked?"Вернуть":"Скрыть")+(count>1?" ("+count+")":"");
   var key=(string)item.Tag;bool ignored=cfg.Ignored.Contains(key);
   for(int i=5;i<=10;i++)rowMenu.Items[i].Enabled=count==1;
   rowMenu.Items[8].Text=ignored?"Вернуть в список":"Игнорировать";
   if(ignored){foreach(int n in new[]{0,1,2,4,6,7})rowMenu.Items[n].Enabled=false;}
   else rowMenu.Items[4].Enabled=true;
   if(key.StartsWith("@window-"))foreach(int n in new[]{2,6,7,10})rowMenu.Items[n].Enabled=false;
   if(pending.Contains(key)){rowMenu.Items[6].Enabled=false;rowMenu.Items[7].Enabled=false;}
   return true;
  }
  Label total=new Label{AutoSize=true,Margin=new Padding(8,8,0,0)};
  void ToggleHidden(){
   var keys=table.SelectedItems.Cast<ListViewItem>().Select(i=>(string)i.Tag).ToArray();
   if(keys.Length==0)return;
   var set=new HashSet<string>(cfg.Hidden);
   if(hiddenView.Checked)set.ExceptWith(keys);else set.UnionWith(keys);
   cfg.Hidden=set.ToList();Save();Fill();
  }
  void Reveal(string k){
   dirty=true;cfg.Ignored.Remove(k);cfg.Hidden.Remove(k);forgotten.Remove(k);filter.SelectedIndex=0;Save();
   hiddenView.Checked=false;search.Clear();Fill();table.SelectedItems.Clear();
  }  void Fill(){
   if(form==null)return;RefreshLast();var sel=new HashSet<string>(table.SelectedItems.Cast<ListViewItem>().Select(i=>(string)i.Tag));var hidden=new HashSet<string>(cfg.Hidden);string q=search.Text.Trim();table.BeginUpdate();table.Items.Clear();
   foreach(var kv in cfg.Names.OrderBy(x=>x.Value)){
    bool ignored=cfg.Ignored.Contains(kv.Key);if(ignored!=(filter.SelectedIndex==4)||(!ignored&&hidden.Contains(kv.Key)!=hiddenView.Checked))continue;
    if(q!=""&&(kv.Value+" "+kv.Key+" "+(cfg.WindowKeys.ContainsKey(kv.Key)?cfg.WindowKeys[kv.Key]:"")).IndexOf(q,StringComparison.OrdinalIgnoreCase)<0)continue;
    var r=FindRule(kv.Key);Verdict v;cfg.Cache.TryGetValue(kv.Key,out v);
    int state=r!=null?(r.Enable?1:2):v==null?3:v.State=="yes"?1:v.State=="no"?2:3;if(filter.SelectedIndex>0&&filter.SelectedIndex<4&&state!=filter.SelectedIndex)continue;    var row=new ListViewItem(new[]{kv.Value,cfg.WindowKeys.ContainsKey(kv.Key)?cfg.WindowKeys[kv.Key]:Path.GetFileName(kv.Key),r!=null?(r.Enable?"Да":"Нет"):v==null?"—":v.State=="yes"?"Да":v.State=="no"?"Нет":"Неизвестно",r!=null?"Вручную":v!=null?v.Info:retry.ContainsKey(kv.Key)?"Steam недоступен / нет тегов":"Нет данных",kv.Key});if(ignored)row.SubItems[2].Text="Игнор";if(pending.Contains(kv.Key))row.SubItems[3].Text="Проверка…";row.ToolTipText=kv.Value+Environment.NewLine+kv.Key;row.Tag=kv.Key;table.Items.Add(row);if(sel.Contains(kv.Key))row.Selected=true;
   }table.EndUpdate();Counts();hiddenView.Text="Скрытые ("+hidden.Count+")";roots.Items.Clear();roots.Items.AddRange(cfg.Roots.ToArray());
  }
  string Selected(){return table.SelectedItems.Count==0?null:(string)table.SelectedItems[0].Tag;}
  void Decide(int value){if(table.SelectedItems.Count>1){MessageBox.Show("Для изменения правила выберите одну игру.");return;}var k=Selected();if(k==null){MessageBox.Show("Выберите игру в таблице.");return;}if(cfg.Ignored.Contains(k)||value<0&&k.StartsWith("@window-"))return;InvalidateResult(k);cfg.Rules.RemoveAll(r=>r.Path==k);if(value>=0)cfg.Rules.Add(new Rule{Path=k,Enable=value==1});else {cfg.WindowKeys.Remove(k);if(k.StartsWith("@window-")){cfg.Names.Remove(k);cfg.Hidden.Remove(k);}cfg.Cache.Remove(k);retry.Remove(k);}Save();Fill();TickSafe();}
  Button pause,add; Label empty;Form folders;MenuStrip top;ToolStripMenuItem theme;
  ContextMenuStrip addMenu=new ContextMenuStrip();
  Color Bg,Paper,Ink,Muted,Line,SelectedColor,Accent;
  Color Hex(string v){return ColorTranslator.FromHtml("#"+v);}
  void Colors(Control root){
   root.BackColor=Bg;root.ForeColor=Ink;
   foreach(Control ctrl in root.Controls){
    if(ctrl is MenuStrip)continue;
    if(ctrl is Panel)Colors(ctrl);
    else {ctrl.BackColor=ctrl==table||ctrl==roots||ctrl==search||ctrl==filter?Paper:Bg;ctrl.ForeColor=Ink;}
   }
  }
  void PaintTheme(){
   bool dark=cfg.Dark;Bg=Hex(dark?"161C26":"F2F5F9");Paper=Hex(dark?"202936":"FFFFFF");Ink=Hex(dark?"EFF4FA":"192839");Muted=Hex(dark?"B0BFD1":"526479");Line=Hex(dark?"344052":"E1E7EF");SelectedColor=Hex(dark?"304968":"DCEBFF");Accent=Hex(dark?"5AD8B9":"00765E");
   Colors(form);Colors(folders);top.BackColor=Paper;top.ForeColor=Ink;
   foreach(ToolStripItem item in top.Items){item.ForeColor=Ink;item.BackColor=Paper;}
   last.ForeColor=total.ForeColor=empty.ForeColor=Muted;empty.BackColor=Paper;
   status.ForeColor=cfg.Paused?Muted:Accent;
   pause.FlatAppearance.BorderColor=Line;pause.BackColor=Paper;
   add.BackColor=Hex("1661C1");add.ForeColor=Color.White;add.FlatAppearance.BorderSize=0;
   table.Invalidate();form.Invalidate(true);
  }
  void Folders(){
   folders.StartPosition=FormStartPosition.CenterParent;folders.ShowDialog(form);
  }
  void ResizeColumns(){
   int width=Math.Max(570,table.Width-SystemInformation.VerticalScrollBarWidth-6);
   int decision=120,source=Math.Max(155,width/4),game=(width-decision-source)*53/100;
   int[] sizes={game,width-game-source-decision,decision,source};
   for(int i=0;i<4;i++)if(table.Columns[i].Width>sizes[i])table.Columns[i].Width=sizes[i];for(int i=0;i<4;i++)if(table.Columns[i].Width<sizes[i])table.Columns[i].Width=sizes[i];
  }
  void DrawCell(Graphics g,Rectangle rect,string value,Color bg,Color ink,Font font){
   using(var brush=new SolidBrush(bg))g.FillRectangle(brush,rect);
   using(var pen=new Pen(Line))g.DrawLine(pen,rect.Left,rect.Bottom-1,rect.Right,rect.Bottom-1);
   rect.Inflate(-10,0);
   TextRenderer.DrawText(g,value,font,rect,ink,TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
  }
  void StyleTable(){
   table.BorderStyle=BorderStyle.None;table.ShowItemToolTips=true;table.OwnerDraw=true;
   table.SmallImageList=new ImageList{ImageSize=new Size(1,36)};
   var strong=new Font(form.Font,FontStyle.Bold);
   table.DrawColumnHeader+=(s,e)=>DrawCell(e.Graphics,e.Bounds,e.Header.Text,Paper,Muted,strong);
   table.DrawItem+=(s,e)=>{if(table.View!=View.Details)e.DrawDefault=true;};
   table.DrawSubItem+=(s,e)=>{
    var text=e.SubItem.Text;Color color=e.ColumnIndex==0?Ink:Muted;
    if(e.ColumnIndex==2){if(text=="Да"){text="Включать";color=Accent;}else if(text=="Нет")text="Пропускать";else if(text=="Неизвестно"||text=="—"){text="Нет данных";color=cfg.Dark?Hex("FFC472"):Hex("965000");}}
    DrawCell(e.Graphics,e.Bounds,text,e.Item.Selected?SelectedColor:Paper,color,form.Font);
   };
   table.Resize+=(s,e)=>{if(table.IsHandleCreated&&!exiting)table.BeginInvoke(new Action(()=>{if(!exiting)ResizeColumns();}));};
  }
  void Counts(){
   int yes=0,no=0,unknown=0;
   foreach(var k in cfg.Names.Keys){
    if(cfg.Ignored.Contains(k)||cfg.Hidden.Contains(k))continue;
    var rule=FindRule(k);Verdict v;cfg.Cache.TryGetValue(k,out v);
    string state=rule!=null?(rule.Enable?"yes":"no"):v==null?"unknown":v.State;
    if(state=="yes")yes++;else if(state=="no")no++;else unknown++;
   }
   total.Text="Показано "+table.Items.Count+"     •     В основном списке "+(yes+no+unknown)+"     •     Включать "+yes+"     •     Пропускать "+no+"     •     Нет данных "+unknown;
   empty.Text=cfg.Names.Count==0?"Запустите игру или нажмите «Добавить»":"Нет игр по выбранным условиям";
   empty.Visible=table.Items.Count==0;
  }
  Button ActionButton(string caption){
   return new Button{Text=caption,FlatStyle=FlatStyle.Flat,Dock=DockStyle.Fill,Cursor=Cursors.Hand,Margin=new Padding(5,3,0,3)};
  }
  void ShowSettings(){
   if(form!=null){form.Show();form.WindowState=FormWindowState.Normal;form.Activate();return;}
   form=new Form{Text="MotionGuard 1.2  •  "+new[]{"Тестовая надпись","Mulmiyac через Steam","Запуск выбранного EXE"}[cfg.Mode],Icon=tray.Icon,Font=new Font("Segoe UI",10),ClientSize=new Size(930,580),MinimumSize=new Size(795,460),StartPosition=FormStartPosition.CenterScreen,KeyPreview=true};
   form.FormClosing+=(s,e)=>{if(!exiting&&e.CloseReason==CloseReason.UserClosing){e.Cancel=true;form.Hide();}};
   var box=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(20,12,20,6),ColumnCount=1,RowCount=4};
   foreach(int h in new[]{74,52,0,36})box.RowStyles.Add(new RowStyle(h==0?SizeType.Percent:SizeType.Absolute,h==0?100:h));
   form.Controls.Add(box);
   top=new MenuStrip{Dock=DockStyle.Top,Font=form.Font,GripStyle=ToolStripGripStyle.Hidden,Padding=new Padding(14,5,12,5)};
   var header=top;
      var settings=new ToolStripMenuItem("Настройки");
   online=new ToolStripMenuItem("Проверять новые игры в Steam"){Checked=cfg.Online,CheckOnClick=true};
   online.CheckedChanged+=(s,e)=>{cfg.Online=online.Checked;Save();};
   settings.DropDownItems.Add("Запуск и завершение…",null,(s,e)=>Options());settings.DropDownItems.Add(new ToolStripSeparator());settings.DropDownItems.Add(online);var notify=new ToolStripMenuItem("Сообщать о неопознанных играх"){Checked=cfg.Notify,CheckOnClick=true};notify.CheckedChanged+=(s,e)=>{cfg.Notify=notify.Checked;Save();};settings.DropDownItems.Add(notify);
   theme=new ToolStripMenuItem("Тёмная тема"){CheckOnClick=true,Checked=cfg.Dark};
   theme.CheckedChanged+=(s,e)=>{cfg.Dark=theme.Checked;PaintTheme();Save();};
   settings.DropDownItems.Add(theme);settings.DropDownItems.Add("Игровые папки…",null,(s,e)=>Folders());
   settings.DropDownItems.Add(new ToolStripSeparator());
   settings.DropDownItems.Add("В трей",null,(s,e)=>form.Hide());
   var tools=new ToolStripMenuItem("Инструменты");
   tools.DropDownItems.Add("Журнал событий",null,(s,e)=>Journal());
   tools.DropDownItems.Add("Обновить библиотеки",null,(s,e)=>{catalogAt=DateTime.MinValue;dirty=true;RefreshCatalog();});
   header.Items.Add(settings);header.Items.Add(tools);header.Items.Add("Выход",null,(s,e)=>RequestQuit());form.MainMenuStrip=header;form.Controls.Add(header);
   var head=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=2,Margin=Padding.Empty};
   head.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));head.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,142));
   head.RowStyles.Add(new RowStyle(SizeType.Absolute,38));head.RowStyles.Add(new RowStyle(SizeType.Percent,100));box.Controls.Add(head);
   status=new Label{Dock=DockStyle.Fill,Text=info,Font=new Font("Segoe UI",15,FontStyle.Bold),AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft};
   last=new Label{Dock=DockStyle.Fill,AutoEllipsis=true};
   head.Controls.Add(status,0,0);head.Controls.Add(last,0,1);
   pause=ActionButton(cfg.Paused?"Продолжить":"Пауза");pause.Margin=new Padding(5,12,0,24);
   head.Controls.Add(pause,1,0);head.SetRowSpan(pause,2);pause.Click+=(s,e)=>tray.ContextMenuStrip.Items[1].PerformClick();
   var filters=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=5,RowCount=1,Margin=Padding.Empty};
   foreach(int w in new[]{62,0,176,145,145})filters.ColumnStyles.Add(new ColumnStyle(w==0?SizeType.Percent:SizeType.Absolute,w==0?100:w));
   box.Controls.Add(filters);
      filter.Items.AddRange(new object[]{"Все игры","Включённые","Отключённые","Неопределённые","Игнорируемые"});filter.SelectedIndex=0;filter.SelectedIndexChanged+=(s,e)=>{hiddenView.Enabled=filter.SelectedIndex!=4;if(!hiddenView.Enabled)hiddenView.Checked=false;Fill();};   
   search.Dock=filter.Dock=DockStyle.Fill;search.Margin=filter.Margin=new Padding(3,9,8,3);
   hiddenView.Margin=new Padding(6,11,0,0);
   add=ActionButton("+  Добавить  ▾");add.Margin=new Padding(5,3,0,10);
   filters.Controls.AddRange(new Control[]{new Label{Text="Поиск",AutoSize=true,Margin=new Padding(3,12,2,0)},search,filter,hiddenView,add});
   search.TextChanged+=(s,e)=>Fill();hiddenView.CheckedChanged+=(s,e)=>Fill();
   addMenu.Items.Add("Выбрать EXE…",null,(s,e)=>AddExe());
   addMenu.Items.Add("Выбрать открытое окно…",null,(s,e)=>Pick());
   addMenu.Items.Add("Захватить окно через 5 секунд",null,(s,e)=>Capture());
   addMenu.Items.Add(new ToolStripSeparator());addMenu.Items.Add("Добавить игровую папку…",null,(s,e)=>AddRoot());
   add.Click+=(s,e)=>addMenu.Show(add,new Point(0,add.Height));
   SetupMenu();foreach(var t in new[]{"Игра","Процесс","Решение","Источник"})table.Columns.Add(t);
   var panel=new Panel{Dock=DockStyle.Fill,Margin=Padding.Empty};box.Controls.Add(panel);panel.Controls.Add(table);
   empty=new Label{Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleCenter};
   table.Controls.Add(empty);empty.BringToFront();StyleTable();
   total.Dock=DockStyle.Fill;total.AutoSize=false;total.Margin=new Padding(2,8,0,0);box.Controls.Add(total);
   folders=new Form{Text="Игровые папки",Font=form.Font,ClientSize=new Size(640,340),MinimumSize=new Size(470,270),Padding=new Padding(15),ShowInTaskbar=false};
   roots=new ListBox{Dock=DockStyle.Fill,HorizontalScrollbar=true,IntegralHeight=false};
   var actions=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=46,Padding=new Padding(0,6,0,0)};
   AddButton(actions,"Добавить папку",AddRoot);AddButton(actions,"Готово",()=>folders.Hide());
   folders.Controls.Add(roots);folders.Controls.Add(actions);
   folders.Controls.Add(new Label{Dock=DockStyle.Top,Height=40,Text="Дополнительные папки с играми. Для удаления нажмите ПКМ по строке."});
   folderMenu.Items.Add("Убрать папку",null,(s,e)=>AskRemove());
   roots.MouseUp+=(s,e)=>{if(e.Button==MouseButtons.Right&&PrepareFolder(e.Location))folderMenu.Show(roots,e.Location);};
   form.KeyDown+=(s,e)=>{if(e.Control&&e.KeyCode==Keys.F){search.Focus();search.SelectAll();e.SuppressKeyPress=true;}};
   PaintTheme();Fill();if(!Environment.GetCommandLineArgs().Contains("--tray"))form.Show();else {var handle=form.Handle;}ResizeColumns();
  }
  void AddExe(){using(var d=new OpenFileDialog{Filter="Приложения|*.exe"})if(d.ShowDialog()==DialogResult.OK){var k=d.FileName.ToLowerInvariant();if(!cfg.Names.ContainsKey(k))cfg.Names[k]=FileVersionInfo.GetVersionInfo(k).ProductName??Path.GetFileNameWithoutExtension(k);Save();Reveal(k);foreach(ListViewItem i in table.Items)if((string)i.Tag==k){i.Selected=true;i.EnsureVisible();}}}
  void AddRoot(){using(var d=new FolderBrowserDialog())if(d.ShowDialog()==DialogResult.OK){var p=Catalog.Full(d.SelectedPath);if(p.Length>3&&!cfg.Roots.Contains(p)){cfg.Excluded.RemoveAll(x=>String.Equals(x,p,StringComparison.OrdinalIgnoreCase));cfg.Roots.Add(p);dirty=true;Save();Fill();}}}





























  void UpdateStatus(string s){info=s;if(status!=null){status.Text=s;status.ForeColor=cfg.Paused?Muted:Accent;pause.Text=cfg.Paused?"Продолжить":"Пауза";}if(last!=null)last.Text=String.IsNullOrEmpty(lastGame)?"Последняя игра: —":"Последняя игра: "+lastGame; if(tray!=null)try{tray.Text=("MotionGuard — "+s).Substring(0,Math.Min(63,("MotionGuard — "+s).Length));}catch{}}
  void AddButton(FlowLayoutPanel p,string label,Action action){var b=new Button{Text=label,AutoSize=true,Height=30};b.Click+=(s,e)=>action();p.Controls.Add(b);}
  public void HideSettings(){if(form!=null)form.Hide();}
 }
 static class Program {
  [STAThread] static void Main(string[] args){
   if(args.Contains("--self-test")){string yes="<a class=\"app_tag\">First-Person</a>";string third="<a class=\"app_tag\">Third Person</a>";string util="<a class=\"app_tag\">Utilities</a>";if(Catalog.Classify(yes)!="yes"||Catalog.Classify(third)!="no"||Catalog.Classify(yes+third)!="yes"||Catalog.Classify(yes+util)!="no"||Catalog.Classify("")!="unknown"||!Catalog.Under(@"C:\Games\Example\game.exe",@"C:\Games\Example")||Catalog.Under(@"C:\Games\Examples\game.exe",@"C:\Games\Example")||Catalog.Norm("Game: Test!")!="gametest")Environment.Exit(1);return;}
   bool created;using(var mutex=new Mutex(true,@"Local\MotionGuard.Test",out created)){if(!created){if(args.Contains("--tray"))return;MessageBox.Show("MotionGuard уже работает в системном трее.");return;}Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);var a=new Agent();if(args.Contains("--tray"))a.HideSettings();Application.Run(a);}
  }
 }
}