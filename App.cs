using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Linq;
using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Web.Script.Serialization;
using System.Collections.Generic;
[assembly: AssemblyVersion("0.4.6.0")]
class App {
    static string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"RazZapret");
    static string data = Path.Combine(root,"engine");
    static string file = Path.Combine(root,"settings.json");
    static JavaScriptSerializer json = new JavaScriptSerializer();
    public class Preset {
        public string name,bat;
        public string[][] lists;
    }
    public class Options {
        public List<Preset> saved=new List<Preset>();
        public Dictionary<string,string[]> appDomains=new Dictionary<string,string[]>();
        public Dictionary<string,string> protocols=new Dictionary<string,string>();
        public string logSid,logName;
        public bool strictExe=false;
        public bool vpn=false,loginConfigured=false;
        public string activeBat;
        public long activeSince;
        public string profile="general.bat", version="2.0.0";
        public List<string> selectedExe=new List<string>();
        public List<string> manualDomains=new List<string>();
        public List<string> shortcuts=new List<string>();
        public bool removed=false;
        public bool githubInitialized=false;
        public bool ready=false, shortcutAsked=false;
        public bool launch=true, update=true, betaZapret=false, betaLauncher=false, test=true, close=false;
        public DateTime last=DateTime.UtcNow;
    }
    static Options opt=new Options();
    static Window win;
    static ComboBox profile;
    static bool busy;
    static System.Threading.Mutex mutexHandle;
    static T Find<T>(string name) where T:class { return win.FindName(name) as T; }
    static void Info(string s){Find<TextBlock>("Info").Foreground=Paint(updateAvailable&&s.Contains("доступно обновление")?"#39E997":"#B8B8BF");Find<TextBlock>("Detail").Text=s; Find<TextBlock>("Info").Text=s; }
    static string logDir=Path.Combine(root,"Logs");
    static string logFile {get{return Path.Combine(logDir,ValidLog(opt.logName)?opt.logName:"RazZapret.txt");}}
    static bool ValidLog(string name){
        return name!=null&&System.Text.RegularExpressions.Regex.IsMatch(name,@"\ARazZapret-[0-9.]+-[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}-[0-9]{2}-[0-9]{2}\.[0-9]{3}Z\.txt\z");
    }
    static string Stamp(DateTime now){return now.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'",System.Globalization.CultureInfo.InvariantCulture);}
    static string NewLogName(){
        var now=DateTime.UtcNow;
        while(true){
            string stamp=Stamp(now);
            string name="RazZapret-"+LauncherTag+"-"+stamp.Substring(0,11)+stamp.Substring(11).Replace(':','-')+".txt";
            string path=Path.Combine(logDir,name);
            if(!File.Exists(path)&&!File.Exists(path+".old"))return name;
            now=now.AddMilliseconds(1);
        }
    }
    static string SessionInfo(){
        return " RazZapret "+LauncherTag+" Windows "+Environment.OSVersion.Version+" cores="+Environment.ProcessorCount+" vpnPause="+opt.vpn+" autoUpdate="+opt.update;
    }
    static string LogUser(){using(var id=System.Security.Principal.WindowsIdentity.GetCurrent())return id.User.Value;}
    static bool recording;
    static string logError="";
    static void Log(string value){
        if(!recording)return;
        try{
            Directory.CreateDirectory(logDir);
            var info=new FileInfo(logFile);
            if(info.Exists&&info.Length>=4194304){
                File.Delete(logFile+".old");
                File.Move(logFile,logFile+".old");
            }
            File.AppendAllText(logFile,Stamp(DateTime.UtcNow)+" "+value+Environment.NewLine);
        }catch(Exception err){
            recording=false;
            logError="Запись прервана: "+err.GetType().Name+". Нажми «Остановить запись» и проверь место на диске.";
            if(win!=null)win.Dispatcher.BeginInvoke(new Action(LogView));
        }
    }
    static void LogFailure(Exception error,[System.Runtime.CompilerServices.CallerMemberName]string operation=""){
        if(!recording)return;
        var cause=error.GetBaseException();
        var network=cause as WebException;
        Log("Ошибка "+operation+" / "+cause.GetType().Name+" 0x"+cause.HResult.ToString("X8")+(network==null?"":" "+network.Status));
    }
    static void LogView(){
        bool exists=File.Exists(logFile)||File.Exists(logFile+".old");
        bool enabled=opt.logSid==LogUser();
        Btn("LogEnabled").Content=enabled?"Остановить запись":"Начать запись";
        Btn("LogEnabled").Foreground=Paint(enabled?"#FF7582":"#39E997");
        Find<StackPanel>("LogPanel").Visibility=enabled||exists||logError!=""?Visibility.Visible:Visibility.Collapsed;
        Find<TextBlock>("LogState").Text=logError!=""?logError:recording?"● Идёт запись":"Запись остановлена";
        Find<TextBlock>("LogPath").Text=logFile;
        Btn("LogDelete").IsEnabled=exists&&!enabled;
        Btn("LogCopy").IsEnabled=exists;
    }
    static void DeleteLog(){
        if(recording)return;
        File.Delete(logFile+".old");
        File.Delete(logFile);
        logError="";
        LogView();
    }
    static void SetupLog(){
        recording=opt.logSid==LogUser();
        logError="";
        if(recording&&!ValidLog(opt.logName)){
            opt.logName=NewLogName();
            try{Save();}catch(Exception err){
                recording=false;
                logError="Не удалось продолжить запись: "+err.GetType().Name;
            }
        }
        if(recording)Log((File.Exists(logFile)?"RESUME":"START")+SessionInfo());
        LogView();
        Btn("LogEnabled").Click+=delegate{
            string previous=opt.logSid,previousName=opt.logName;
            bool next=previous!=LogUser();
            opt.logSid=next?LogUser():null;
            if(next)opt.logName=NewLogName();
            try{Save();}
            catch(Exception err){
                opt.logSid=previous;
                opt.logName=previousName;
                LogFailure(err);
                MessageBox.Show(win,"Настройка журнала не сохранена. Проверь доступ к папке и место на диске.");
                LogView();
                return;
            }
            logError="";
            if(!next)Log("STOP");
            recording=next;
            if(next){Log("START"+SessionInfo());Log("Активный BAT="+BatLabel(Active()));}
            LogView();
        };
        Find<TextBlock>("LogPath").MouseLeftButtonUp+=delegate{
            try{OpenFromDesktop(logDir,root);}catch(Exception err){LogFailure(err);MessageBox.Show(win,err.Message);}
        };
        Btn("LogCopy").Click+=delegate{
            try{Clipboard.SetText(logFile);Find<TextBlock>("LogState").Text=recording?"● Идёт запись · Путь скопирован":"Запись остановлена · Путь скопирован";}catch(Exception err){LogFailure(err);MessageBox.Show(win,err.Message);}
        };
        Btn("LogDelete").Click+=delegate{
            if(MessageBox.Show(win,"Удалить журнал и его предыдущую часть?","RazZapret",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
            try{DeleteLog();}catch(Exception err){MessageBox.Show(win,err.Message);}
        };
        win.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent,new RoutedEventHandler(delegate(object sender,RoutedEventArgs e){
            var control=e.OriginalSource as FrameworkElement;
            if(!recording||control==null||control.Name==""||control.Name.StartsWith("Log")||control!=win.FindName(control.Name))return;
            var check=control as CheckBox;
            Log("Действие: "+control.Name+(check==null?"":" = "+check.IsChecked));
        }),true);
    }
    static void Save(){
        File.WriteAllText(file+".tmp",json.Serialize(opt));
        if(File.Exists(file)) File.Replace(file+".tmp",file,null);
        else File.Move(file+".tmp",file);
    }
    static Stream Resource(string name){return Assembly.GetExecutingAssembly().GetManifestResourceStream(name);}
    static string Extract(Stream stream){
        string stage=Path.Combine(root,Guid.NewGuid().ToString());
        using(var archive=new ZipArchive(stream)) archive.ExtractToDirectory(stage);
        string folder=Directory.GetDirectories(stage).Single();
        foreach(string name in new[]{"general.bat","service.bat",@"bin\winws2.exe"})
            if(!File.Exists(Path.Combine(folder,name))) throw new IOException("Несовместимый архив Zapret");
        return folder;
    }
    // Retain a handle: after the process disappears from enumeration it is too late to open it.
    static Process watched;
    static long watchedStart;
    static string watchedBat, recoveryBat;
    static DateTime lastRecovery=DateTime.MinValue;
    static bool recovering;
    static string BatLabel(string bat){
        return String.IsNullOrEmpty(bat)?"не определён":Path.GetFileName(bat).Replace("\r"," ").Replace("\n"," ");
    }
    static string ExitDetail(Process process){
        try{
            int code=process.ExitCode;
            return "код="+code+" (0x"+code.ToString("X8")+")";
        }catch(Exception e){return "код недоступен: "+e.GetType().Name;}
    }
    static void AttachEngine(string bat){
        if(watched!=null)return;
        var p=Running();
        if(p==null)return;
        try{
            var handle=p.Handle;
            watchedStart=p.StartTime.ToUniversalTime().Ticks;
            watchedBat=BatLabel(bat);
            watched=p;
            Log("Наблюдение winws2 PID="+p.Id+" BAT="+watchedBat);
        }catch(Exception e){p.Dispose();LogFailure(e);}
    }
    static void ReleaseEngine(){
        if(watched!=null)watched.Dispose();
        watched=null;watchedBat=null;watchedStart=0;
    }
    static bool EngineExited(){
        if(watched==null)return false;
        try{return watched.HasExited;}catch(Exception e){LogFailure(e);return false;}
    }
    static bool CanRecover(bool crash,bool managed,bool stopping,double elapsed){
        return crash&&managed&&!stopping&&elapsed>=120;
    }
    static void LostEngine(){
        bool exited=EngineExited();
        string reason=exited?ExitDetail(watched):"код недоступен: процесс не найден";
        string bat=watchedBat??BatLabel(opt.activeBat);
        bool crash=false;
        try{crash=exited&&watched.ExitCode!=0;}catch(Exception e){LogFailure(e);}
        Log("Внеплановая остановка winws2 BAT="+bat+" "+reason);
        bool owned=exited&&bat==opt.activeBat&&watchedStart!=0&&watchedStart==opt.activeSince;
        if(CanRecover(crash,owned,paused||exitRequested||opt.removed||comparing||recovering||restarting,
            (DateTime.UtcNow-lastRecovery).TotalSeconds)) recoveryBat=bat;
        ReleaseEngine();
        EndMonitoring();
        filtering=false;
        Info("Движок остановился · "+reason);
    }
    static async Task RecoverEngine(){
        string bat=recoveryBat;
        recoveryBat=null;
        if(bat==null||exitRequested||opt.removed||paused||IsRunning())return;
        if(Hold()){paused=true;return;}
        recovering=true;
        lastRecovery=DateTime.UtcNow;
        try{
            Log("Повторный запуск после сбоя BAT="+BatLabel(bat));
            await Start(bat);
            if(IsRunning())Info("Профиль восстановлен · "+bat);
        }finally{recovering=false;}
    }
    static bool IsRunning(){
        if(watched!=null)return !EngineExited();
        using(var process=Running())return process!=null;
    }
    static Process Running(){
        Process match=null;
        foreach(var p in Process.GetProcessesByName("winws2")){
            if(match==null&&String.Equals(EnginePath(p),Path.Combine(data,@"bin\winws2.exe"),StringComparison.OrdinalIgnoreCase))match=p;
            else p.Dispose();
        }
        return match;
    }
    static int lastScore;
    static bool comparing;
    static int displayed=-1;
    static bool paused;
    static double phase,speed;
    static readonly SolidColorBrush tint=new SolidColorBrush(Color.FromRgb(255,67,86));
    static readonly TranslateTransform drift=new TranslateTransform();
    static readonly RotateTransform tilt=new RotateTransform(-22);
    static readonly ScaleTransform scalePlanet=new ScaleTransform();
    static void PlanetClock(){
        Find<Grid>("Planet").RenderTransform=drift;
        Find<Grid>("Sphere").RenderTransform=scalePlanet;
        Find<System.Windows.Shapes.Ellipse>("Light").Fill=tint;
        foreach(var layer in new[]{"Band","FrontBand"})Find<Grid>(layer).RenderTransform=tilt;
        var rings=new[]{"Orbit","Orbit2","FrontOrbit","FrontOrbit2"}.Select(Find<System.Windows.Shapes.Ellipse>).ToArray();
        foreach(var ring in rings)ring.Stroke=tint;
        var clock=Stopwatch.StartNew();
        double last=0;
        var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(20)};
        timer.Tick+=delegate{
            double t=clock.Elapsed.TotalSeconds,dt=Math.Min(.06,t-last);last=t;
            if(!Find<Grid>("Planet").IsVisible||win.WindowState==WindowState.Minimized)return;
            double target=displayed==2?1.45:displayed==1?1:0;
            speed+=(target-speed)*(1-Math.Exp(-dt*5));
            if(speed<.002&&target==0)speed=0;
            phase+=dt*speed;
            drift.Y=4*Math.Sin(phase*1.4);
            tilt.Angle=-22+8*Math.Sin(phase*.87);
            scalePlanet.ScaleX=scalePlanet.ScaleY=.99+.05*Math.Sin(phase*1.9);
            for(int i=0;i<rings.Length;i++)rings[i].StrokeDashOffset=i%2==0?-52*phase/1.55:60*phase/2.1;
        };
        win.Closed+=delegate{timer.Stop();};
        var planet=Find<Grid>("Planet");
        planet.IsVisibleChanged+=delegate{if(planet.IsVisible)timer.Start();else timer.Stop();};
        if(planet.IsVisible)timer.Start();
    }
    static string Active(){
        using(var p=Running()){
            if(p==null)return null;
            try{return opt.activeSince==p.StartTime.ToUniversalTime().Ticks?opt.activeBat:null;}catch{return null;}
        }
    }
    static bool offline,checkingNetwork,youtubeUnavailable;
    static int networkGeneration;
    static bool monitoringNetwork;
    static int PollSeconds(bool connected){return connected?60:5;}
    static void EndMonitoring(){
        networkGeneration++;
        closeAfterRecovery=false;
        misses=0;everOnline=false;
        monitoringNetwork=false;
        offline=checkingNetwork=youtubeUnavailable=false;
    }
    static string StatusCaption(bool active,bool checking){
        if(checking)return "Идёт проверка BAT";
        if(active&&checkingNetwork)return "Проверяем подключение…";
        if(active&&offline)return "Zapret недоступен";
        return active?"Zapret работает":"Zapret отключён";
    }
    static void Status(){
        bool active=IsRunning();
        if(!active&&!monitoringNetwork&&!restarting&&EngineExited()){
            Log("Движок завершился BAT="+watchedBat+" "+ExitDetail(watched));
            ReleaseEngine();
        }
        bool failed=active&&!comparing&&offline;
        var hint=Find<TextBlock>("ConnectionHint");
        hint.Text=failed?"Проверьте подключение к интернету":"YouTube не ответил. Интернет доступен.";
        hint.Visibility=active&&!comparing&&(failed||youtubeUnavailable)?Visibility.Visible:Visibility.Collapsed;
        int state=comparing||(active&&checkingNetwork)?2:active&&!failed?1:0;
        var button=Btn("StartBtn");
        button.Content=opt.removed?"Установить Zapret":paused?"Отменить возврат":active?"Отключить":"Запустить";
        button.Background=Paint(active?"#FF5265":"#39E997");
        Find<TextBlock>("VersionLabel").Text=opt.removed?"Zapret удалён":paused?"Пауза при VPN":"Zapret  "+opt.version;
        Find<TextBlock>("Status").Text=StatusCaption(active,comparing);
        string bat=active?Active():opt.profile;
        var label=Find<TextBlock>("Protocol");
        string protocol=null;
        bool checkedBefore=bat!=null && opt.protocols.TryGetValue(bat,out protocol);
        label.Text=opt.removed?"":bat==null?"BAT неизвестен":
            (active?"":"Выбран · ")+bat+"   ·   "+(checkedBefore?"Тест BAT · "+protocol:"Протоколы не проверены");
        label.Foreground=Paint(bat!=null&&!checkedBefore?"#FFC93C":"#D0D0DC");
        if(!active&&monitoringNetwork&&!restarting)LostEngine();
        if(displayed==state)return;
        Log("Состояние: "+StatusCaption(active,comparing)+(paused?" (пауза VPN)":""));
        displayed=state;
        var color=state==2?Color.FromRgb(255,201,60):state==1?Color.FromRgb(57,233,151):Color.FromRgb(255,67,86);
        var anim=new ColorAnimationUsingKeyFrames();
        anim.KeyFrames.Add(new LinearColorKeyFrame(tint.Color,TimeSpan.Zero));
        anim.KeyFrames.Add(new EasingColorKeyFrame(color,TimeSpan.FromMilliseconds(620),new SineEase{EasingMode=EasingMode.EaseInOut}));
        if(state==0){
            anim.Completed+=delegate{
                if(displayed==0)tint.BeginAnimation(SolidColorBrush.ColorProperty,new ColorAnimation(color,Color.FromRgb(212,49,71),TimeSpan.FromSeconds(2.2)){
                    AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever,EasingFunction=new SineEase{EasingMode=EasingMode.EaseInOut}});
            };
        }
        tint.BeginAnimation(SolidColorBrush.ColorProperty,anim);
        var halo=Find<System.Windows.Shapes.Ellipse>("Halo");
        var old=halo.Fill as RadialGradientBrush;
        var glow=new RadialGradientBrush(color,Color.FromArgb(0,color.R,color.G,color.B));
        if(old!=null)glow.GradientStops[0].BeginAnimation(GradientStop.ColorProperty,new ColorAnimation(old.GradientStops[0].Color,color,TimeSpan.FromSeconds(.62)));
        halo.Fill=glow;
    }
    static void Stop(){
        recoveryBat=null;
        if(EngineExited())Log("Движок уже завершился BAT="+watchedBat+" "+ExitDetail(watched));
        using(var p=Running()){
            if(p!=null){
                try{p.Kill();if(!p.WaitForExit(5000))throw new IOException("Движок не завершился за 5 секунд.");}
                catch(InvalidOperationException){if(!p.HasExited)throw;}
                Log("Плановая остановка winws2 BAT="+(watchedBat??BatLabel(opt.activeBat))+" "+ExitDetail(p));
            }
        }
        ReleaseEngine();
        EndMonitoring();
        ownerReader=null;
        filtering=false;
        if(!restarting)Status();
    }
    static bool restarting;
    static void RestoreResults(){
        string report=Path.Combine(root,"results.txt");
        if(opt.protocols.Count>0||opt.last==default(DateTime)||!File.Exists(report))return;
        try{
            if(Math.Abs((File.GetLastWriteTimeUtc(report)-opt.last.ToUniversalTime()).TotalSeconds)>60)return;
            foreach(string line in File.ReadLines(report)){
                var fields=line.Split(new[]{" · "},StringSplitOptions.None);
                if(fields.Length!=3||!fields[1].StartsWith("TCP "))continue;
                int end=fields[0].LastIndexOf("  ",StringComparison.Ordinal);
                if(end<1)continue;
                string name=fields[0].Substring(0,end);
                if(profile.Items.Contains(name))opt.protocols[name]=fields[1];
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    static void Profiles(){
        profile.ItemsSource=Directory.GetFiles(data,"general*.bat").Select(x=>Path.GetFileName(x)).OrderBy(x=>x).ToArray();
        RestoreResults();
        profile.SelectedItem=opt.profile;
        if(profile.SelectedIndex<0) profile.SelectedItem="general.bat";
    }
    static string BackgroundProfile(string source){
        // START /MIN creates a separate console for every profile. /B shares the hidden host.
        var launch=new System.Text.RegularExpressions.Regex(
            @"(?im)^[ \t]*start[ \t]+""[^""\r\n]*""[ \t]+/min[ \t]+(?=""%BIN%winws2?\.exe"")");
        if(launch.Matches(source).Count!=1)
            throw new InvalidDataException("Неизвестный формат запуска BAT. Проверь обновления RazZapret.");
        source=System.Text.RegularExpressions.Regex.Replace(source,@"(?im)^[ \t]*call service\.bat check_updates[ \t]*\r?$","");
        return launch.Replace(source,"start \"\" /b ");
    }
    static Task RunProfile(string script){return LaunchProfile(script,null);}
    static bool filtering;
    static Task ownerReader;
    static async Task LaunchProfile(string script,HashSet<string> allowed){
        string temp=Path.Combine(data,"rz-"+Guid.NewGuid().ToString("N")+".cmd");
        try{
            File.WriteAllText(temp,script,new System.Text.UTF8Encoding(false));
            var psi=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"cmd.exe"),
                "/d /q /c "+Path.GetFileName(temp)){
                WorkingDirectory=data,UseShellExecute=false,CreateNoWindow=true,
                WindowStyle=ProcessWindowStyle.Hidden};
            psi.EnvironmentVariables["NO_UPDATE_CHECK"]="1";
            psi.RedirectStandardInput=psi.RedirectStandardOutput=allowed!=null;
            using(var proc=Process.Start(psi)){
                if(allowed!=null){
                    var output=proc.StandardOutput;
                    var input=proc.StandardInput;
                    ownerReader=Task.Run(()=>ExeFilter.Serve(output,input,allowed)).ContinueWith(task=>{
                        if(task.IsFaulted)win.Dispatcher.BeginInvoke(new Action(()=>Info("Сбой проверки EXE. Перезапусти профиль.")));
                    });
                }
                if(!await Task.Run(()=>proc.WaitForExit(15000))){
                    if(!proc.HasExited)proc.Kill();
                    proc.WaitForExit();
                    Log("Тайм-аут BAT 15000 мс: "+ExitDetail(proc));
                    throw new TimeoutException("Запуск BAT занял слишком много времени. Проверь службы Zapret.");
                }
                Log("Командный процесс BAT: "+ExitDetail(proc));
                if(proc.ExitCode!=0)throw new IOException("Ошибка запуска BAT, код "+proc.ExitCode+".");
            }
        }finally{File.Delete(temp);}
    }
    static async Task Start(string name){

        if(Hold())throw new IOException("VPN включён. Отключи VPN или отключи паузу в настройках.");
        if(!Directory.GetFiles(data,"general*.bat").Contains(Path.Combine(data,name)) ||
           name.IndexOfAny("&|<>^%!\"".ToCharArray())>=0) throw new Exception("Проверьте выбранный BAT");
        Log("Запуск BAT="+BatLabel(name)+" сравнение="+comparing);
        string script=BackgroundProfile(File.ReadAllText(Path.Combine(data,name)));
        if(Outside())throw new Exception("Уже работает другая копия Zapret. Открой «Старые версии и кэш».");
        HashSet<string> allowed=null;
        if(opt.selectedExe.Count>0){
            allowed=new HashSet<string>(opt.selectedExe.Where(path=>opt.shortcuts.Contains(path)&&LocalExe(path)),StringComparer.OrdinalIgnoreCase);
            if(allowed.Count==0)throw new IOException("Выбранные EXE недоступны.");
            script=ExeFilter.Prepare(script,Path.Combine(data,"lua","rz-owner.lua"),opt.strictExe);
        }
        restarting=true;
        try{Stop();}finally{restarting=false;}
        var launch=LaunchProfile(script,allowed);
        while(!launch.IsCompleted&&watched==null){
            AttachEngine(name);
            if(watched==null)await Task.WhenAny(launch,Task.Delay(100));
        }
        try{await launch;}catch{
            if(EngineExited())Log("Сбой winws2 при запуске BAT="+watchedBat+" "+ExitDetail(watched));
            ReleaseEngine();
            throw;
        }
        filtering=allowed!=null;
        for(int i=0;i<30;i++){
            AttachEngine(name);
            if(EngineExited()){
                string detail=ExitDetail(watched);
                Log("Сбой winws2 при запуске BAT="+watchedBat+" "+detail);
                ReleaseEngine();filtering=false;
                throw new IOException("Движок завершился при запуске: "+detail);
            }
            if(i>=15&&IsRunning())break;
            await Task.Delay(100);
        }
        if(!IsRunning()){
            ReleaseEngine();filtering=false;
            Log("winws2 не обнаружен после BAT="+name+"; код завершения недоступен");
            throw new Exception("Не удалось запустить "+name+". Откройте диагностику в меню Zapret.");
        }
        if(filtering&&ownerReader.IsCompleted){Stop();throw new IOException("Сбой связи с фильтром EXE.");}
        using(var current=Running()){
            if(current==null)throw new IOException("Движок завершился во время запуска.");
            try{opt.activeSince=current.StartTime.ToUniversalTime().Ticks;}
            catch(InvalidOperationException){throw new IOException("Движок завершился во время запуска.");}
            opt.activeBat=name;
            Log("Запуск успешен BAT="+name+" PID="+current.Id+" фильтр EXE="+filtering);
        }
        if(!comparing)Save();
        refresh=false;
        if(!comparing)await BeginMonitoring();
        Status();
    }
    static async Task<double> DownloadSample(){
        string url="https://proof.ovh.net/files/1Mb.dat";
        int limit=1048576;
        int timeout=8000;
        var request=(HttpWebRequest)WebRequest.Create(url);
        request.UserAgent="RazZapret/0.4.6";
        request.AllowAutoRedirect=false;
        request.CachePolicy=new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
        request.KeepAlive=false;
        var download=Task.Run(async delegate{
            try{
                using(var response=(HttpWebResponse)await request.GetResponseAsync())
                using(var stream=response.GetResponseStream()){
                    if(response.StatusCode!=HttpStatusCode.OK)return 0d;
                    if(!response.ContentType.StartsWith("application/octet-stream",StringComparison.OrdinalIgnoreCase))return 0d;
                    var buffer=new byte[Math.Min(limit,32768)];
                    var watch=Stopwatch.StartNew();
                    int total=0;
                    while(total<limit){
                        int read=await stream.ReadAsync(buffer,0,Math.Min(limit-total,buffer.Length));
                        if(read==0)break;
                        total+=read;
                    }
                    if(total!=limit)return 0d;
                    return total*8d/Math.Max(.001,watch.Elapsed.TotalSeconds)/1000000d;
                }
            }catch(WebException){return 0d;}
             catch(IOException){return 0d;}
             catch(ObjectDisposedException){return 0d;}
        });
        if(await Task.WhenAny(download,Task.Delay(timeout))==download)return await download;
        request.Abort();
        return 0;
    }
    static bool closeAfterRecovery;
    static int misses;
    static bool everOnline;
    static string NetworkError(Exception e){
        var web=e as WebException;
        string why=e.GetType().Name;
        if(web!=null){
            var response=web.Response as HttpWebResponse;
            if(response!=null){using(response)return "HTTP "+(int)response.StatusCode;}
            switch(web.Status){
                case WebExceptionStatus.Timeout:why="тайм-аут";break;
                case WebExceptionStatus.NameResolutionFailure:why="DNS: имя не разрешено";break;
                case WebExceptionStatus.ProxyNameResolutionFailure:why="DNS прокси";break;
                case WebExceptionStatus.ConnectFailure:why="нет подключения TCP";break;
                case WebExceptionStatus.TrustFailure:why="сертификат TLS";break;
                case WebExceptionStatus.SecureChannelFailure:why="ошибка TLS";break;
                default:why=web.Status.ToString();break;
            }
        }
        var socket=e.GetBaseException() as System.Net.Sockets.SocketException;
        return why+(socket!=null?" "+socket.SocketErrorCode:"")+" 0x"+e.HResult.ToString("X8");
    }
    static async Task<string> CheckEndpoint(string url,bool youtube){
        int timeout=youtube?3000:1800;
        var req=(HttpWebRequest)WebRequest.Create(url);
        req.AllowAutoRedirect=false;
        req.UserAgent="RazZapret/0.4.6";
        req.KeepAlive=false;
        req.CachePolicy=new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
        var task=Task.Run(async delegate{
            try{
                using(var response=(HttpWebResponse)await req.GetResponseAsync()){
                    int code=(int)response.StatusCode;
                    if(!youtube)return code==204?"OK":"HTTP "+code+" вместо 204";
                    if(code!=200)return "HTTP "+code;
                    using(var stream=response.GetResponseStream()){
                        byte[] bytes=new byte[4096];
                        int n=0;
                        while(n<bytes.Length){
                            int read=await stream.ReadAsync(bytes,n,bytes.Length-n);
                            if(read==0)break;
                            n+=read;
                            string prefix=System.Text.Encoding.UTF8.GetString(bytes,0,n);
                            if(prefix.Contains("YouTube")&&prefix.Contains("User-agent:"))return "OK";
                        }
                        return n==0?"HTTP 200: пустой ответ":"HTTP 200: неожиданный robots.txt";
                    }
                }
            }catch(Exception e){return NetworkError(e);}
        });
        if(await Task.WhenAny(task,Task.Delay(timeout))==task)return await task;
        System.Threading.ThreadPool.QueueUserWorkItem(_=>req.Abort());
        return "тайм-аут "+timeout+" мс";
    }
    static void ApplyConnection(bool youtube,bool online,bool first){
        if(first){misses=0;everOnline=false;}
        misses=online?0:Math.Min(3,misses+1);
        if(online)everOnline=true;
        offline=!online&&misses>=(everOnline?2:3);
        checkingNetwork=!online&&!everOnline&&!offline;
        if(online||offline)youtubeUnavailable=online&&!youtube;
    }
    static Task BeginMonitoring(){
        EndMonitoring();
        AttachEngine(Active());
        monitoringNetwork=true;
        checkingNetwork=true;
        Status();
        return RefreshConnection(networkGeneration,true);
    }
    static async Task RefreshConnection(int generation,bool first){
        var watch=Stopwatch.StartNew();
        string yt="нет результата",google="пропуск",other="пропуск";
        try{
            yt=await CheckEndpoint("https://www.youtube.com/robots.txt",true);
            if(generation!=networkGeneration)return;
            if(yt!="OK"){
                var fallback=await Task.WhenAll(CheckEndpoint("https://www.gstatic.com/generate_204",false),
                    CheckEndpoint("https://connectivitycheck.platform.hicloud.com/generate_204",false));
                google=fallback[0];other=fallback[1];
            }
        }catch(Exception ex){LogFailure(ex);}
        if(generation!=networkGeneration)return;
        if(!IsRunning()){LostEngine();Status();return;}
        bool youtube=yt=="OK",online=youtube||google=="OK"||other=="OK";
        ApplyConnection(youtube,online,first);
        if(online&&closeAfterRecovery){closeAfterRecovery=false;ScheduleClose();}
        Log("Сеть BAT="+(watchedBat??BatLabel(opt.activeBat))+" YouTube="+yt+" gstatic="+google+" HiCloud="+other+
            " интернет="+online+" сбоев подряд="+misses+" время="+watch.ElapsedMilliseconds+" мс интервал="+PollSeconds(online)+" с");
        Status();
        int delay=Math.Max(1000,PollSeconds(online)*1000-(int)watch.ElapsedMilliseconds);
        ScheduleNetworkCheck(generation,delay);
    }
    static async void ScheduleNetworkCheck(int generation,int delay){
        await Task.Delay(delay);
        if(generation!=networkGeneration)return;
        if(!IsRunning()){LostEngine();Status();return;}
        await RefreshConnection(generation,false);
    }
    static async Task<int> Probe(string url){
        try{
            var req=(HttpWebRequest)WebRequest.Create(url);
            req.UserAgent="RazZapret/0.4.6";
            req.KeepAlive=false;
            req.AllowAutoRedirect=false;
            var task=req.GetResponseAsync();
            if(await Task.WhenAny(task,Task.Delay(4000))!=task){req.Abort();return 0;}
            using(var response=(HttpWebResponse)await task) return (int)response.StatusCode<400?1:0;
        }catch{return 0;}
    }
    static async Task Compare(){
        if(opt.selectedExe.Count>0)throw new IOException("Для сравнения BAT временно сними выбор EXE. Запросы проверки выполняет сам лаунчер.");
        if(Hold())throw new IOException("Отключи VPN перед сравнением BAT.");
        if(Outside())throw new Exception("Закрой другую копию Zapret перед сравнением.");
        comparing=true;
        try{Status();await CompareCore();}
        finally{comparing=false;Status();Save();}
        if(IsRunning())await BeginMonitoring();
    }
    static async Task CompareCore(){
        long fastest=Int64.MaxValue;
        string best=opt.profile;
        int score=-1;
        var report=new List<string>();
        try{
            foreach(string name in profile.Items.Cast<string>().OrderByDescending(x=>x==opt.profile)){
                if(Hold()){paused=true;throw new IOException("Сравнение приостановлено из-за VPN. После отключения вернём выбранный BAT.");}
                Progress(45+50.0*report.Count/profile.Items.Count);
                Info("Проверка "+name+" · "+(report.Count+1)+" / "+profile.Items.Count);
                try{await Start(name);}catch(Exception e){LogFailure(e);report.Add(e.Message);continue;}
                var watch=Stopwatch.StartNew();
                var udp=CheckUdp();
                int n=(await Task.WhenAll(Probe("https://github.com/"),Probe("https://discord.com/"),Probe("https://www.youtube.com/"),Probe("https://i.ytimg.com/vi/dQw4w9WgXcQ/default.jpg"))).Sum();
                long ms=watch.ElapsedMilliseconds;
                bool received=await udp;
                opt.protocols[name]=ProtocolLabel(n,received);
                Status();
                report.Add(name+"  "+n+"/4 HTTPS · "+opt.protocols[name]+" · "+ms+" мс");
                int points=n+(received?1:0);
                if(points>score||(points==score&&ms<fastest)){score=points;best=name;fastest=ms;}
            }
            File.WriteAllLines(Path.Combine(root,"results.txt"),report);
            if(score<0)throw new Exception("Ни один BAT не запустился. Проверь службу и драйвер через меню Zapret → 12.");
            lastScore=score;
            if(score>0){profile.SelectedItem=best;opt.profile=best;}
            opt.last=DateTime.UtcNow;
            Save();
            Info(score>0?best+" · "+score+"/5 проверок. Результаты в "+root:"Нет успешных ответов. Сохранён прежний профиль.");
        }finally{Stop();}
        await Start(opt.profile);
    }
    public class Asset {
        public string name {get;set;}
        public string browser_download_url {get;set;}
        public string digest {get;set;}
    }
    public class Release {
        public string tag_name {get;set;}
        public bool prerelease {get;set;}
        public bool draft {get;set;}
        public Asset[] assets {get;set;}
    }
    class Client:WebClient {
        protected override WebRequest GetWebRequest(Uri uri){
            var req=base.GetWebRequest(uri);req.Timeout=uri.Host=="api.github.com"?8000:20000;return req;
        }
    }
    static void Migrate(string current,string next){
        if(!File.Exists(Path.Combine(next,opt.profile)))
            throw new IOException("В этой версии нет "+opt.profile+". Выбери другой BAT перед обновлением.");
        string utils=Path.Combine(next,"utils");
        Directory.CreateDirectory(utils);
        Directory.CreateDirectory(Path.Combine(next,"lists"));
        // Some switches are disabled by the absence of a file.
        foreach(string flag in new[]{"game_filter.enabled","youtube_ws.enabled","check_updates.enabled"}){
            if(!File.Exists(Path.Combine(current,"utils",flag)))File.Delete(Path.Combine(utils,flag));
        }
        foreach(string pattern in new[]{@"lists\*-user.txt",@"utils\*.enabled",@"bin\ACTIVE_*.bin",
                                       @"utils\targets.txt",@"lists\ipset-all.txt",@"lists\ipset-all.txt.backup"}){
            string sub=Path.GetDirectoryName(pattern);
            string source=Path.Combine(current,sub);
            if(!Directory.Exists(source))continue;
            foreach(string item in Directory.GetFiles(source,Path.GetFileName(pattern)))
                File.Copy(item,Path.Combine(next,sub,Path.GetFileName(item)),true);
        }
    }
    static async Task ReplaceEngine(string next,string version){
        Migrate(data,next);
        string previous=opt.version;
        string backup=data+"-"+Guid.NewGuid();
        bool active=IsRunning();
        Stop();
        Exception failure=null;
        bool moved=false,installed=false;
        try{
            if(!Engines().Any()){
                foreach(string driver in driverServices)await StopService(driver,data);
            }
            Directory.Move(data,backup);
            moved=true;
            Directory.Move(next,data);
            installed=true;
            opt.version=version;
            Profiles();
            if(active)await Start(opt.profile);
            Save();
            Status();
        }catch(Exception e){LogFailure(e);failure=e;}
        if(failure==null)return;
        if(installed){
            Stop();
            if(!Engines().Any()){
                foreach(string driver in driverServices)await StopService(driver,data);
            }
            Directory.Move(data,next);
        }
        if(moved)Directory.Move(backup,data);
        opt.version=previous;
        Profiles();Save();Status();
        if(active)await Start(opt.profile);
        throw new IOException("Обновление отменено. "+failure.Message);
    }
    const string LauncherTag="0.4.6";
    // Compare the numeric version first, then alpha < beta < rc < stable.
    static Version Rank(string tag){
        var m=System.Text.RegularExpressions.Regex.Match(tag??"",
            @"(?i)^v?(\d+)\.(\d+)(?:\.(\d+))?(?:[-.]?(alpha|beta|pre|rc)[.-]?(\d{0,6}))?$");
        int major,minor,patch;
        if(!m.Success||!int.TryParse(m.Groups[1].Value,out major)||!int.TryParse(m.Groups[2].Value,out minor)||
           !int.TryParse(m.Groups[3].Success?m.Groups[3].Value:"0",out patch))return null;
        string stage=m.Groups[4].Value.ToLowerInvariant();
        int weight=stage==""?3:stage=="rc"?2:stage=="alpha"?0:1;
        return new Version(major,minor,patch,weight*1000000+int.Parse("0"+m.Groups[5].Value));
    }
    static bool Matches(Asset asset,bool launcher){
        return asset!=null && asset.name!=null && (launcher?asset.name=="RazZapret.exe":asset.name.EndsWith(".zip",StringComparison.OrdinalIgnoreCase));
    }
    static Release Candidate(Release[] releases,bool launcher,bool beta,string installed){
        var current=Rank(installed);
        if(current==null)throw new InvalidDataException("Неизвестная версия "+installed);
        return releases.Where(r=>r!=null&&!r.draft&&r.assets!=null&&r.assets.Count(a=>Matches(a,launcher))==1)
            .Select(r=>new {release=r,rank=Rank(r.tag_name)})
            .Where(x=>x.rank!=null&&x.rank>current&&(beta||(!x.release.prerelease&&x.rank.Revision==3000000)))
            .OrderByDescending(x=>x.rank).ThenBy(x=>x.release.prerelease)
            .Select(x=>x.release).FirstOrDefault();
    }
    static bool updateAvailable;
    static async Task<bool> Update(bool install,bool launcher){
        string repo=launcher?"ramslolx/razzapret":"Flowseal/zapret-discord-youtube";
        using(var web=new Client()){
            web.Headers["User-Agent"]="RazZapret/0.4.6";
            bool beta=launcher?opt.betaLauncher:opt.betaZapret;
            string url="https://api.github.com/repos/"+repo+(beta?"/releases?per_page=30":"/releases/latest");
            string raw=null;
            try{raw=await Task.Run(()=>web.DownloadString(url));}
            catch(WebException e){
                if(e.Response is HttpWebResponse && ((HttpWebResponse)e.Response).StatusCode==HttpStatusCode.NotFound && !beta)return false;
                if(e.Response!=null)throw;
            }
            if(raw==null){
                Info("Ждём сеть и повторяем запрос к GitHub…");
                await Task.Delay(2500);
                web.Headers["User-Agent"]="RazZapret/0.4.6";
                raw=await Task.Run(()=>web.DownloadString(url));
            }
            var releases=beta?json.Deserialize<Release[]>(raw):new[]{json.Deserialize<Release>(raw)};
            var release=Candidate(releases,launcher,beta,launcher?LauncherTag:opt.version);
            if(release==null)return false;
            if(!install)return true;
            Btn("UpdateBtn").Content="Обновляем…";
            var asset=release.assets.Single(a=>Matches(a,launcher));
            if(!asset.browser_download_url.StartsWith("https://github.com/"+repo+"/releases/download/",StringComparison.OrdinalIgnoreCase)) throw new Exception("Неизвестный источник");
            byte[] bytes=await Task.Run(()=>web.DownloadData(asset.browser_download_url));
            using(var sha=SHA256.Create()){
                string hash=BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
                if(asset.digest!="sha256:"+hash)throw new Exception("Ошибка SHA-256");
            }
            if(launcher){
                string exe=Assembly.GetExecutingAssembly().Location;
                File.WriteAllBytes(exe+".new",bytes);
                string backup=exe+"."+Guid.NewGuid()+".bak";
                File.Move(exe,backup);
                try{File.Move(exe+".new",exe);}
                catch{File.Move(backup,exe);throw;}
                mutexHandle.ReleaseMutex();
                Process.Start(exe);
                Environment.Exit(0);
            }
            string next=await Task.Run(()=>Extract(new MemoryStream(bytes)));
            await ReplaceEngine(next,release.tag_name.TrimStart('v'));
            return false;
        }
    }

    static bool login,refresh;
    static async Task Check(bool startup,bool allowLaunch=true){
        var messages=new List<string>();
        bool launch=startup&&(opt.launch||login)&&allowLaunch;
        if(Hold()){
            paused=paused||launch||IsRunning();
            if(IsRunning())Stop();
            Status();launch=false;
        }else if(launch||(refresh&&IsRunning())){
            if(!IsRunning()||refresh){
                Info("Запускаем "+opt.profile+"…");
                try{await Start(opt.profile);}
                catch(Exception e){LogFailure(e);launch=false;messages.Add(e.Message);}
            }
        }
        if(startup&&!monitoringNetwork&&IsRunning())await BeginMonitoring();
        bool install=startup?opt.update:updateAvailable;
        Btn("UpdateBtn").Content="Проверяем…";
        bool pending=false;
        foreach(bool launcher in new[]{false,true}){
            if(opt.removed&&!launcher)continue;
            string title=launcher?"RazZapret":"Zapret";
            Info("Проверяем "+title+"…");
            try{
                if(await Update(install,launcher)){pending=true;messages.Add(title+" — доступно обновление");}
            }catch(WebException e){
                var r=e.Response as HttpWebResponse;
                messages.Add(title+(r==null?" — нет связи с GitHub. Проверь профиль и правила сайтов.":" — GitHub HTTP "+(int)r.StatusCode));
            }catch(Exception e){LogFailure(e);messages.Add(title+" — "+e.Message);}
        }
        updateAvailable=pending;
        if(pending)Btn("UpdateBtn").Foreground=Paint("#39E997");
        else Btn("UpdateBtn").ClearValue(Control.ForegroundProperty);
        Btn("UpdateBtn").Content=pending?"Установить обновления":"Проверить обновления";
        string msg=messages.Count==0?"Установлены актуальные версии":String.Join("\n",messages);
        Info(msg);
        if(launch){
            if(IsRunning()&&!offline&&!checkingNetwork&&opt.selectedExe.Count==0&&opt.test&&(DateTime.UtcNow-opt.last).TotalDays>=7){await Compare();if(messages.Count>0)Info(msg);}

            if(IsRunning()&&!pending&&messages.Count==0){
                if(offline||checkingNetwork)closeAfterRecovery=true;
                else ScheduleClose();
            }
        }
    }

    static void Reveal(FrameworkElement element,int duration,double offset){
        var slide=new TranslateTransform();
        element.RenderTransform=slide;
        var easing=new CubicEase{EasingMode=EasingMode.EaseOut};
        slide.BeginAnimation(TranslateTransform.YProperty,new DoubleAnimation(offset,0,TimeSpan.FromMilliseconds(duration)){EasingFunction=easing});
        element.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(0,1,TimeSpan.FromMilliseconds(duration*.85)){
            EasingFunction=new SineEase{EasingMode=EasingMode.EaseInOut}});
    }
    static void Page(string name){
        foreach(var id in new[]{"Setup","Home","Rules","Picker","Library","Network"})
            Find<FrameworkElement>(id).Visibility=id==name?Visibility.Visible:Visibility.Collapsed;
        Find<ScrollViewer>("Viewport").ScrollToTop();
        Reveal(Find<FrameworkElement>(name),name=="Setup"?1050:600,20);
    }
    static void Progress(double value){
        var bar=Find<ProgressBar>("Progress");
        bar.BeginAnimation(ProgressBar.ValueProperty,new DoubleAnimation(bar.Value,value,TimeSpan.FromMilliseconds(850)){
            EasingFunction=new SineEase{EasingMode=EasingMode.EaseInOut}});
    }
    static async Task Prompt(string step,string title,string detail){
        var block=Find<FrameworkElement>("Prompt");
        block.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(block.Opacity,0,TimeSpan.FromMilliseconds(240)));
        await Task.Delay(250);
        if(step!=null)Find<TextBlock>("Step").Text=step;
        Find<TextBlock>("TitleText").Text=title;
        Find<TextBlock>("Detail").Text=detail;
        block.Opacity=1;
        Reveal(block,680,12);
    }
    static void Pulse(FrameworkElement element,double from,double to){
        var scale=new ScaleTransform();
        element.RenderTransform=scale;
        var animation=new DoubleAnimation(from,to,TimeSpan.FromSeconds(1.65)){
            AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever,EasingFunction=new SineEase()};
        scale.BeginAnimation(ScaleTransform.ScaleXProperty,animation);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty,animation);
    }
    static void Layout(){
        bool wide=win.ActualWidth>=985;
        var home=Find<Grid>("Home");
        home.ColumnDefinitions[1].Width=wide?new GridLength(1,GridUnitType.Star):new GridLength(0);
        var preferences=Find<FrameworkElement>("Preferences");
        Grid.SetColumn(preferences,wide?1:0);
        Grid.SetRow(preferences,wide?0:1);
    }
    static void Maximize(){
        win.WindowState=win.WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;
    }
    static void WindowSetup(){
        using(var stream=Resource("logo")){
            var frames=new System.Windows.Media.Imaging.IconBitmapDecoder(stream,
                System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat,
                System.Windows.Media.Imaging.BitmapCacheOption.OnLoad).Frames;
            var logo=frames.OrderByDescending(f=>f.PixelWidth).First();
            win.Icon=logo;
            Find<Image>("Mark").Source=logo;
            Find<Image>("SplashLogo").Source=logo;
        }
        Find<FrameworkElement>("Header").MouseLeftButtonDown+=(s,e)=>{
            if(e.ClickCount==2)Maximize();
            else if(win.WindowState==WindowState.Normal)win.DragMove();
        };
        Btn("MinBtn").Click+=delegate{win.WindowState=WindowState.Minimized;};
        Btn("MaxBtn").Click+=delegate{Maximize();};
        win.StateChanged+=delegate{Btn("MaxBtn").Content=win.WindowState==WindowState.Maximized?"❐":"□";};
        win.SizeChanged+=delegate{Layout();};
        PlanetClock();ScrollSetup();
        win.Height=Math.Min(win.Height,SystemParameters.WorkArea.Height);
        var rotation=new RotateTransform();
        Find<FrameworkElement>("Spinner").RenderTransform=rotation;
        rotation.BeginAnimation(RotateTransform.AngleProperty,new DoubleAnimation(0,360,TimeSpan.FromSeconds(2.6)){
            RepeatBehavior=RepeatBehavior.Forever});
        Pulse(Find<FrameworkElement>("SplashLogo"),.95,1.04);
        var ripple=Find<FrameworkElement>("Ripple");
        var scale=new ScaleTransform();
        ripple.RenderTransform=scale;
        var expand=new DoubleAnimation(.91,1.36,TimeSpan.FromSeconds(2.7)){
            RepeatBehavior=RepeatBehavior.Forever,EasingFunction=new SineEase{EasingMode=EasingMode.EaseOut}};
        scale.BeginAnimation(ScaleTransform.ScaleXProperty,expand);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty,expand);
        ripple.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(.65,0,TimeSpan.FromSeconds(2.7)){
            RepeatBehavior=RepeatBehavior.Forever});
        foreach(var id in new[]{"Vpn","AutoStart","WindowsStart","AutoUpdate","BetaZapret","BetaLauncher","AutoTest","AutoClose"}){
            var box=Find<CheckBox>(id);
            box.ToolTip=new ToolTip{Content=new TextBlock{Text=(string)box.ToolTip,MaxWidth=315,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(6)}};
            ToolTipService.SetInitialShowDelay(box,230);ToolTipService.SetShowDuration(box,30000);
        }
    }
    static Button Btn(string id){return Find<Button>(id);}
    static readonly string[] ruleFiles={"list-general-user.txt","list-exclude-user.txt","ipset-exclude-user.txt"};
    static readonly string[] samples={"domain.example.abc","domain.example.abc","203.0.113.113/32"};
    static readonly string[][] sets={
        new[]{"Discord","discord.com","discord.gg","discordapp.com","discordapp.net","discord.media"},
        new[]{"YouTube","youtube.com","youtu.be","googlevideo.com","ytimg.com"},
        new[]{"GitHub","github.com","api.github.com","githubusercontent.com","release-assets.githubusercontent.com","objects.githubusercontent.com","githubassets.com"},
        new[]{"Steam","steampowered.com","steamcommunity.com","steamstatic.com"}
    };
    static readonly string[] modes={"Авто","Через Zapret","Без Zapret"};
    static readonly List<string>[] rules=ruleFiles.Select(x=>new List<string>()).ToArray();
    static readonly List<string>[] notes=ruleFiles.Select(x=>new List<string>()).ToArray();
    static string RulePath(int index){return Path.Combine(data,"lists",ruleFiles[index]);}
    static bool InitGitHub(){
        if(opt.githubInitialized)return false;
        LoadRules();
        var hosts=sets.Single(group=>group[0]=="GitHub").Skip(1);
        bool changed=false;
        foreach(var host in hosts){
            if(rules[1].Any(x=>host.Equals(x,StringComparison.OrdinalIgnoreCase)||host.EndsWith("."+x,StringComparison.OrdinalIgnoreCase)))continue;
            if(!rules[0].Contains(host,StringComparer.OrdinalIgnoreCase)){rules[0].Add(host);changed=true;}
        }
        if(changed)SaveRules();
        opt.githubInitialized=true;Save();
        return changed;
    }
    static void LoadRules(){
        for(int i=0;i<rules.Length;i++){
            rules[i].Clear();
            notes[i].Clear();
            if(!File.Exists(RulePath(i)))continue;
            foreach(string raw in File.ReadAllLines(RulePath(i))){
                string line=raw.Trim();
                if(line.Length==0||line==samples[i])continue;
                if(line.StartsWith("#")||line.StartsWith(";"))notes[i].Add(raw);
                else if(!rules[i].Contains(line,StringComparer.OrdinalIgnoreCase))rules[i].Add(line);
            }
        }
        Find<TextBox>("Address").Clear();
        Find<TextBlock>("RuleHelp").Text="«Авто» использует правила текущего BAT. Для IP доступен режим «Без Zapret».";
        DrawRules();
    }
    static void SaveRules(){
        for(int i=0;i<rules.Length;i++){
            string path=RulePath(i);
            var contents=notes[i].Concat(rules[i].DefaultIfEmpty(samples[i]));
            File.WriteAllLines(path+".new",contents);
            if(File.Exists(path))File.Replace(path+".new",path,null);
            else File.Move(path+".new",path);
        }
    }
    static void Assign(IEnumerable<string> hosts,int target,bool manual=true){
        foreach(string host in hosts){
            if(manual){
                opt.manualDomains.RemoveAll(x=>String.Equals(x,host,StringComparison.OrdinalIgnoreCase));
                if(target>=0)opt.manualDomains.Add(host);
            }
            foreach(var list in rules)list.RemoveAll(s=>String.Equals(s,host,StringComparison.OrdinalIgnoreCase));
            if(target>=0)rules[target].Add(host);
        }
    }
    static Brush Paint(string hex){return (Brush)new BrushConverter().ConvertFromString(hex);}
    static Button Choice(string label,bool selected,int mode){
        var b=new Button{Content=label,FontSize=13,Padding=new Thickness(9,7,9,7),Margin=new Thickness(2)};
        if(selected){
            b.Background=Paint(new[]{"#40414C","#155137","#5A2732"}[mode]);
            b.Foreground=Paint(new[]{"#FFFFFF","#75F6B1","#FFA7AF"}[mode]);
        }
        return b;
    }
    static TextBlock Label(string text){
        return new TextBlock{Text=text,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(6,0,4,0),
            TextTrimming=TextTrimming.CharacterEllipsis,ToolTip=text};
    }
    static void DrawRules(){
        DrawApps();
        var presets=Find<StackPanel>("Presets");
        var custom=Find<StackPanel>("CustomRules");
        presets.Children.Clear();
        custom.Children.Clear();
        var grouped=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var set in sets){
            var names=set.Skip(1).ToArray();
            int state=-1;
            for(int i=0;i<2;i++){
                if(names.All(x=>rules[i].Contains(x,StringComparer.OrdinalIgnoreCase)))state=i;
            }
            bool mixed=names.Any(x=>rules[0].Concat(rules[1]).Contains(x,StringComparer.OrdinalIgnoreCase));
            if(state>=0)grouped.UnionWith(names);
            var row=new DockPanel{Margin=new Thickness(0,3,0,3)};
            var buttons=new StackPanel{Orientation=Orientation.Horizontal};
            DockPanel.SetDock(buttons,Dock.Right);
            row.Children.Add(buttons);
            var title=Label(set[0]);
            title.ToolTip=String.Join(", ",names);
            title.FontWeight=FontWeights.SemiBold;
            row.Children.Add(title);
            for(int i=0;i<3;i++){
                int target=i-1;
                var b=Choice(modes[i],target==state&&(state>=0||!mixed),i);
                b.Click+=delegate{
                    Assign(names,target);
                    DrawRules();
                    Find<TextBlock>("RuleHelp").Text=set[0]+" · "+modes[target+1]+". Нажми «Сохранить правила».";
                };
                buttons.Children.Add(b);
            }
            presets.Children.Add(row);
        }
        for(int i=0;i<3;i++){
            int index=i;
            foreach(string item in rules[index].Where(x=>!grouped.Contains(x))){
                var row=new DockPanel{Margin=new Thickness(0,1,0,1)};
                var remove=Choice("×",false,0);
                remove.ToolTip="Удалить правило";
                remove.Click+=delegate{Assign(new[]{item},-1);DrawRules();};
                DockPanel.SetDock(remove,Dock.Right);
                row.Children.Add(remove);
                var mode=Label(index==0?"Через Zapret":"Без Zapret");
                mode.Foreground=Paint(index==0?"#52E4A1":"#FF919B");
                DockPanel.SetDock(mode,Dock.Right);
                row.Children.Add(mode);
                row.Children.Add(Label(item));
                custom.Children.Add(row);
            }
        }
        Btn("ToggleRules").Visibility=custom.Children.Count>0?Visibility.Visible:Visibility.Collapsed;
        Find<TextBlock>("Count").Text=custom.Children.Count>0?"Свои правила · "+custom.Children.Count:"";
    }
    static string Normalize(string input,ref int target){
        string text=input.Trim();
        if(text.Length==0||text.Any(Char.IsWhiteSpace))return null;
        string[] pair=text.Split('/');
        IPAddress ip;
        if(IPAddress.TryParse(pair[0],out ip)){
            if(target==0||pair.Length>2)return null;
            int bits;
            target=2;
            if(pair.Length==1)return ip.ToString();
            if(!Int32.TryParse(pair[1],out bits)||bits<0||bits>ip.GetAddressBytes().Length*8)return null;
            return ip+"/"+bits;
        }
        Uri url;
        if(!text.Contains("://"))text="https://"+text;
        if(!Uri.TryCreate(text,UriKind.Absolute,out url)||url.HostNameType!=UriHostNameType.Dns||
            (url.Scheme!="http"&&url.Scheme!="https")||url.UserInfo.Length!=0)return null;
        string host=url.IdnHost.TrimEnd('.').ToLowerInvariant();
        if(!host.Contains(".")||host=="domain.example.abc"||host.Contains("_"))return null;
        return host;
    }
    static void AddSite(int target){
        var address=Find<TextBox>("Address");
        string host=Normalize(address.Text,ref target);
        var help=Find<TextBlock>("RuleHelp");
        if(host==null){
            help.Text="Введи ссылку или домен, например example.org. Для IP выбери «Без Zapret».";
            address.Focus();
            return;
        }
        Assign(new[]{host},target);
        address.Clear();
        DrawRules();
        help.Text=host+" · "+modes[Math.Min(2,target+1)]+". Нажми «Сохранить правила».";
    }
    static bool LocalExe(string path){
        return !String.IsNullOrWhiteSpace(path)&&System.Text.RegularExpressions.Regex.IsMatch(path,@"^[a-zA-Z]:\\")&&
            String.Equals(Path.GetExtension(path),".exe",StringComparison.OrdinalIgnoreCase)&&File.Exists(path);
    }
    const string Phasmo="steam://rungameid/739630";
    static bool SteamGame(string path){
        return System.Text.RegularExpressions.Regex.IsMatch(path??"",@"\Asteam://rungameid/[1-9][0-9]{0,18}\z");
    }
    static string AppName(string path){
        if(path==Phasmo)return "Phasmophobia";
        return SteamGame(path)?"Steam · "+path.Substring(path.LastIndexOf('/')+1):Path.GetFileNameWithoutExtension(path);
    }
    static string ResolveApp(string path){
        if(!System.Text.RegularExpressions.Regex.IsMatch(path,@"^[a-zA-Z]:\\")||!File.Exists(path))
            throw new IOException("Выбери файл на этом компьютере.");
        if(path.EndsWith(".url",StringComparison.OrdinalIgnoreCase)){
            if(new FileInfo(path).Length>65536)throw new IOException("Слишком большой ярлык.");
            foreach(string line in File.ReadLines(path)){
                if(!line.StartsWith("URL=",StringComparison.OrdinalIgnoreCase))continue;
                string uri=line.Substring(4).Trim().ToLowerInvariant();
                if(SteamGame(uri))return uri;
                break;
            }
            throw new IOException("Поддерживаются только ярлыки игр Steam с адресом steam://rungameid/номер.");
        }
        if(path.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase)){
            dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true));
            dynamic link=shell.CreateShortcut(path);
            if(!String.IsNullOrWhiteSpace((string)link.Arguments))
                throw new IOException("Ярлык содержит параметры. Выбери EXE самой программы или ярлык игры Steam (.url).");
            path=(string)link.TargetPath;
        }
        if(!LocalExe(path))throw new IOException("Не найден локальный EXE. Выбери файл программы в папке установки.");
        return path;
    }
    static void LaunchShortcut(string path){
        bool game=SteamGame(path);
        if(!game&&!LocalExe(path))throw new IOException("Файл не найден. Удали ярлык и выбери EXE заново.");
        OpenFromDesktop(path,game?"":Path.GetDirectoryName(path));
    }
    static void OpenFromDesktop(string path,string directory){
        // Use the desktop shell so applications do not inherit the administrator token of the launcher.
        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application",true));
        dynamic windows=shell.Windows();
        object location=0,empty=Type.Missing;
        int handle;
        dynamic desktop=windows.FindWindowSW(ref location,ref empty,8,out handle,1);
        if(desktop==null)throw new IOException("Открой Проводник и повтори запуск.");
        desktop.Document.Application.ShellExecute(path,"",directory,"open",1);
    }
    static string TelegramLink(string address){
        Uri uri;
        if(!System.Text.RegularExpressions.Regex.IsMatch(address,@"\A(?:[a-zA-Z0-9.-]+|\[[0-9a-fA-F:]+\]):[0-9]{1,5}\z")||
            !Uri.TryCreate("socks5://"+address,UriKind.Absolute,out uri)||uri.Port<1||uri.HostNameType==UriHostNameType.Unknown)
            throw new ArgumentException("Нужен адрес SOCKS5 в формате сервер:порт, без логина и пароля.");
        return "tg://socks?server="+Uri.EscapeDataString(uri.DnsSafeHost)+"&port="+uri.Port;
    }
    static void TelegramSetup(){
        string value=Microsoft.VisualBasic.Interaction.InputBox(
            "Укажи свой действующий SOCKS5 (сервер:порт). Лаунчер Windows не создаёт прокси. Используй только доверенный сервер. Если нужны логин и пароль, введи их в самом Telegram.",
            "Telegram · SOCKS5").Trim();
        if(value.Length>0)OpenFromDesktop(TelegramLink(value),"");
    }
    static string[] AppHosts(string path){
        string[] saved;
        if(opt.appDomains.TryGetValue(path,out saved))return saved;
        if(SteamGame(path))return new string[0];
        string exe=Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
        if(exe.StartsWith("discord"))return sets[0].Skip(1).ToArray();
        if(exe.StartsWith("steam"))return sets[3].Skip(1).ToArray();
        if(exe=="telegram")return new[]{"telegram.org","t.me","telegram.me","telesco.pe"};
        if(exe=="spotify")return new[]{"spotify.com","scdn.co","spotifycdn.com"};
        if(exe=="githubdesktop")return sets[2].Skip(1).ToArray();
        return new string[0];
    }
    static void ConfigureApp(string path){
        var hosts=AppHosts(path);
        string text=Microsoft.VisualBasic.Interaction.InputBox(
            "Укажи домены через пробел или запятую. Режим применяется ко всем программам, которые используют эти сайты.",
            AppName(path)+" · Домены",String.Join(" ",hosts));
        if(String.IsNullOrWhiteSpace(text))return;
        var domains=new List<string>();
        foreach(var token in System.Text.RegularExpressions.Regex.Split(text.Trim(),@"[\s,;]+")){
            int target=0;
            string host=Normalize(token,ref target);
            if(host==null){MessageBox.Show(win,"Проверь домен "+token);return;}
            if(!domains.Contains(host))domains.Add(host);
        }
        RemoveUnused(path,hosts.Except(domains,StringComparer.OrdinalIgnoreCase));
        opt.appDomains[path]=domains.ToArray();
        Save();DrawRules();
        Find<TextBlock>("RuleHelp").Text="Выбери режим у приложения, затем нажми «Сохранить правила».";
    }
    static void RemoveUnused(string path,IEnumerable<string> domains){
        var keep=new HashSet<string>(opt.manualDomains,StringComparer.OrdinalIgnoreCase);
        foreach(var other in opt.shortcuts.Where(p=>p!=path))keep.UnionWith(AppHosts(other));
        Assign(domains.Where(host=>!keep.Contains(host)),-1,false);
    }
    static List<string> pendingExe=new List<string>();
    static void LaunchApp(string path){
        if(busy)return;
        if(opt.removed||SteamGame(path)){
            LaunchShortcut(path);
            return;
        }
        bool selected=pendingExe.Contains(path);
        if(!selected){
            var choice=MessageBox.Show(win,
                "Включить «По EXE» для "+AppName(path)+" и сохранить правила?\n\n"+
                "Да — применить правила и запустить профиль для выбранных программ.\n"+
                "Нет — просто открыть приложение.",
                "Запуск приложения",MessageBoxButton.YesNoCancel,MessageBoxImage.Question);
            if(choice==MessageBoxResult.Cancel)return;
            if(choice==MessageBoxResult.No){LaunchShortcut(path);return;}
            pendingExe.Add(path);
            DrawApps();
        }
        Run(async delegate{
            Page("Home");
            bool changed=!opt.selectedExe.SequenceEqual(pendingExe)||opt.strictExe!=StrictSelection();
            if(changed)SaveSelection();
            if(changed||!filtering||!IsRunning())await Start(opt.profile);
            LaunchShortcut(path);
            Info("Профиль запущен. Подключение проверяй в приложении.");
        });
    }
    static bool StrictSelection(){
        return Find<CheckBox>("StrictExe").IsChecked==true;
    }
    static void SaveSelection(){
        SaveRules();
        var previous=opt.selectedExe;
        bool strictBefore=opt.strictExe;
        opt.strictExe=StrictSelection();
        opt.selectedExe=pendingExe.ToList();
        try{Save();}
        catch{opt.selectedExe=previous;opt.strictExe=strictBefore;throw;}
    }
    static void DrawApps(){
        var list=Find<StackPanel>("Apps");
        list.Children.Clear();
        if(opt.shortcuts.Count==0)list.Children.Add(Label("Здесь появятся твои приложения и игры."));
        foreach(string path in opt.shortcuts){
            var row=new DockPanel{Margin=new Thickness(0,2,0,2)};
            var remove=Choice("×",false,0);
            remove.ToolTip="Убрать ярлык из RazZapret. Файл останется на ПК.";
            remove.Click+=delegate{
                var hosts=AppHosts(path);
                var previous=rules.Select(group=>group.ToArray()).ToArray();
                string[] custom;
                bool hadCustom=opt.appDomains.TryGetValue(path,out custom);
                bool last=opt.selectedExe.Count==1&&opt.selectedExe.Contains(path);
                if(last&&MessageBox.Show(win,"Это последний выбранный EXE. После удаления вернётся общий режим BAT. Продолжить?","RazZapret",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
                bool selectedBefore=opt.selectedExe.Remove(path);
                int position=opt.shortcuts.IndexOf(path);
                try{
                    RemoveUnused(path,hosts);
                    opt.shortcuts.Remove(path);
                    opt.appDomains.Remove(path);
                    if(!opt.removed)SaveRules();
                    Save();
                }catch(Exception e){LogFailure(e);
                    if(!opt.shortcuts.Contains(path))opt.shortcuts.Insert(position,path);
                    if(hadCustom)opt.appDomains[path]=custom;
                    if(selectedBefore)opt.selectedExe.Add(path);
                    for(int i=0;i<rules.Length;i++)rules[i]=previous[i].ToList();
                    MessageBox.Show(win,e.Message);
                    return;
                }
                pendingExe.Remove(path);
                DrawRules();
                if(!opt.removed&&IsRunning())Run(()=>Start(opt.profile));
            };
            var start=Choice(!opt.removed&&pendingExe.Contains(path)&&!opt.selectedExe.Contains(path)?"Сохранить и запустить":"Запустить",false,1);
            start.Click+=delegate{try{LaunchApp(path);}catch(Exception e){LogFailure(e);MessageBox.Show(win,e.Message,"RazZapret");}};
            foreach(var button in new[]{remove,start}){DockPanel.SetDock(button,Dock.Right);row.Children.Add(button);}
            var title=Label(AppName(path));
            title.FontWeight=FontWeights.SemiBold;
            title.TextTrimming=TextTrimming.CharacterEllipsis;
            title.ToolTip=path;
            var details=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
            details.Children.Add(title);
            var count=AppHosts(path).Length;
            bool dirty=pendingExe.Contains(path)!=opt.selectedExe.Contains(path);
            string state=SteamGame(path)?"Steam":"EXE";
            if(!opt.removed&&!SteamGame(path)){
                state=pendingExe.Contains(path)?"По EXE · выбран":"По EXE выключено";
                if(dirty)state="Изменения не сохранены";
            }
            var hint=Label(state+(count==0?"  ·  Без доменов":"  ·  Доменов: "+count));
            hint.Foreground=Paint(dirty?"#FFCB65":pendingExe.Contains(path)?"#68E9BA":"#B0B0BD");hint.FontSize=12;
            details.Children.Add(hint);
            row.Children.Add(details);
            list.Children.Add(row);
            if(opt.removed)continue;
            var domains=AppHosts(path);
            var actions=new WrapPanel{Margin=new Thickness(0,4,0,12)};
            var edit=Choice("Домены",false,0);
            edit.ToolTip=domains.Length==0?"Указать сайты":String.Join(", ",domains);
            edit.Click+=delegate{try{ConfigureApp(path);}catch(Exception e){LogFailure(e);MessageBox.Show(win,e.Message);}};
            actions.Children.Add(edit);
            if(!SteamGame(path)&&(LocalExe(path)||pendingExe.Contains(path))){
                var selectedExe=Choice(pendingExe.Contains(path)?"✓ По EXE":"По EXE",pendingExe.Contains(path),1);
                selectedExe.ToolTip="Добавить прямые подключения этой программы. Сохрани правила.";
                selectedExe.Click+=delegate{
                    if(!pendingExe.Remove(path))pendingExe.Add(path);
                    DrawApps();
                    Find<TextBlock>("RuleHelp").Text="Выбрано EXE: "+pendingExe.Count+". Нажми «Сохранить правила».";
                };
                actions.Children.Add(selectedExe);
            }
            if(AppName(path).Equals("Telegram",StringComparison.OrdinalIgnoreCase)){
                var proxy=Choice("SOCKS5 ↗",false,0);
                proxy.ToolTip="Открыть настройку своего прокси в Telegram. Для прямых подключений одних доменов недостаточно.";
                proxy.Click+=delegate{try{TelegramSetup();}catch(Exception e){LogFailure(e);MessageBox.Show(win,e.Message,"Telegram");}};
                actions.Children.Add(proxy);
            }
            if(domains.Length==0){list.Children.Add(actions);continue;}
            for(int i=0;i<3;i++){
                int mode=i-1;
                bool selected=domains.Length>0&&domains.All(host=>mode<0?
                    !rules[0].Contains(host)&&!rules[1].Contains(host):rules[mode].Contains(host));
                var choice=Choice(modes[i],selected,i);
                choice.Click+=delegate{
                    Assign(domains,mode,false);
                    DrawRules();
                    Find<TextBlock>("RuleHelp").Text="Режим выбран. Нажми «Сохранить правила».";
                };
                actions.Children.Add(choice);
            }
            list.Children.Add(actions);
        }
    }
    static void AddShortcut(){
        var dialog=new Microsoft.Win32.OpenFileDialog{Title="Добавить программу или игру Steam",Filter="Программы и ярлыки|*.exe;*.url;*.lnk|Игры Steam|*.url|Программы|*.exe",DereferenceLinks=false,CheckFileExists=true};
        if(dialog.ShowDialog(win)==true)RegisterApp(ResolveApp(dialog.FileName));
    }
    static void RegisterApp(string path){
        if(AppName(path).Equals("Phasmophobia",StringComparison.OrdinalIgnoreCase)&&opt.shortcuts.Any(p=>AppName(p).Equals("Phasmophobia",StringComparison.OrdinalIgnoreCase))){
            MessageBox.Show(win,"Phasmophobia уже есть в списке.");return;
        }
        if(opt.shortcuts.Contains(path,StringComparer.OrdinalIgnoreCase)){MessageBox.Show(win,"Этот ярлык уже добавлен.");return;}
        opt.shortcuts.Insert(0,path);
        try{
            Save();
            if(!opt.removed&&LocalExe(path)&&MessageBox.Show(win,
                "Выбрать "+AppName(path)+" для режима «По EXE»? Для применения нажми «Сохранить правила».",
                "Добавление приложения",MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes)
                pendingExe.Add(path);
            DrawApps();Find<ScrollViewer>("AppsScroll").ScrollToTop();}catch(Exception e){LogFailure(e);opt.shortcuts.Remove(path);MessageBox.Show(win,e.Message);}
    }
    static void ScrollSetup(){
        var view=Find<ScrollViewer>("Viewport");
        double target=0;
        var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(15)};
        timer.Tick+=delegate{
            target=Math.Min(target,view.ScrollableHeight);
            double diff=target-view.VerticalOffset;
            if(Math.Abs(diff)<1.5){timer.Stop();view.ScrollToVerticalOffset(target);}
            else view.ScrollToVerticalOffset(view.VerticalOffset+diff*.32);
        };
        view.AddHandler(UIElement.MouseWheelEvent,new System.Windows.Input.MouseWheelEventHandler((sender,e)=>{
            if(view.ScrollableHeight<=0)return;
            if(!timer.IsEnabled)target=view.VerticalOffset;
            target=Math.Max(0,Math.Min(view.ScrollableHeight,target-e.Delta*.76));
            timer.Start();e.Handled=true;
        }));
        view.PreviewMouseDown+=delegate{timer.Stop();};
        win.Closed+=delegate{timer.Stop();};
    }
    [System.Runtime.InteropServices.DllImport("iphlpapi.dll")]
    static extern uint GetBestInterface(uint address,out uint index);
    static string routeSummary="Нет маршрута";
    static bool VpnOnline(){
        var available=System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
            .Where(n=>n.OperationalStatus==System.Net.NetworkInformation.OperationalStatus.Up&&n.Supports(System.Net.NetworkInformation.NetworkInterfaceComponent.IPv4));
        var routes=new List<string>();
        int tunnels=0;
        var interfaces=new Dictionary<int,System.Net.NetworkInformation.NetworkInterface>();
        foreach(var n in available){
            try{interfaces[n.GetIPProperties().GetIPv4Properties().Index]=n;}
            catch(System.Net.NetworkInformation.NetworkInformationException){continue;}
        }
        // Local route lookups only. Ignore virtual LANs and inactive fallback routes.
        foreach(var ip in new[]{"1.1.1.1","52.0.0.1","142.250.0.1","208.67.222.222"}){
            uint index;
            System.Net.NetworkInformation.NetworkInterface adapter;
            if(GetBestInterface(BitConverter.ToUInt32(IPAddress.Parse(ip).GetAddressBytes(),0),out index)!=0||
               !interfaces.TryGetValue((int)index,out adapter))continue;
            routes.Add(adapter.Name);
            string label=adapter.Name+" "+adapter.Description;
            if(label.IndexOf("Radmin",StringComparison.OrdinalIgnoreCase)>=0)continue;
            if(adapter.NetworkInterfaceType==System.Net.NetworkInformation.NetworkInterfaceType.Ppp||
                System.Text.RegularExpressions.Regex.IsMatch(label,@"(?i)vpn|wireguard|wintun|tailscale|tap-windows|tun2socks|amnezia|outline|clash|sing-?box"))tunnels++;
        }
        routeSummary=routes.Count==0?"Нет маршрута IPv4":String.Join(", ",routes.Distinct());
        return tunnels>=3;
    }
    static bool Hold(){return opt.vpn&&VpnOnline();}
    static async Task WatchVpn(){
        if(opt.removed)return;
        if(Hold()){
            if(IsRunning()){Log("Автопауза при VPN");paused=true;Stop();Info("VPN подключён. Zapret на паузе.");}
        }else if(paused){
            paused=false;
            Log("Возобновление после паузы");
            try{await Start(opt.profile);}
            catch{paused=Hold();if(!paused&&!win.IsVisible)ShowLauncher();throw;}
            Info("Профиль снова включён · "+opt.profile);
        }
        Status();
    }
    static string ProtocolLabel(int https,bool udp){
        return (https>0?"TCP ✓":"TCP —")+"   "+(udp?"UDP ✓":"UDP —");
    }
    static async Task<bool> CheckUdp(){
        try{
            var lookup=Dns.GetHostAddressesAsync("stun.l.google.com");
            if(await Task.WhenAny(lookup,Task.Delay(2000))!=lookup)return false;
            var ip=(await lookup).First(x=>x.AddressFamily==System.Net.Sockets.AddressFamily.InterNetwork);
            using(var socket=new System.Net.Sockets.UdpClient()){
                socket.Connect(ip,19302);
                byte[] request=new byte[20]{0,1,0,0,33,18,164,66,0,0,0,0,0,0,0,0,0,0,0,0};
                Array.Copy(Guid.NewGuid().ToByteArray(),0,request,8,12);
                await socket.SendAsync(request,request.Length);
                var read=socket.ReceiveAsync();
                if(await Task.WhenAny(read,Task.Delay(2200))!=read)return false;
                byte[] reply=(await read).Buffer;
                return reply.Length>=20&&reply[0]==1&&reply[1]==1&&reply.Skip(4).Take(16).SequenceEqual(request.Skip(4));
            }
        }catch{return false;}
    }
    static readonly List<string> reportLines=new List<string>();
    static void NetworkRow(string name,string detail,bool? ok){
        reportLines.Add(name+" · "+detail);
        var panel=new StackPanel();
        panel.Children.Add(new TextBlock{Text=name,FontSize=15,FontWeight=FontWeights.SemiBold});
        panel.Children.Add(new TextBlock{Text=detail,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,5,0,0),
            Foreground=Paint(ok==true?"#61EDB4":ok==false?"#FFCA42":"#BDBDCB")});
        Find<StackPanel>("NetRows").Children.Add(new Border{Child=panel,Padding=new Thickness(16,12,16,12),
            Background=Paint("#19191F"),CornerRadius=new CornerRadius(14),Margin=new Thickness(0,3,0,3)});
    }
    static async Task Diagnostics(){
        Page("Network");
        Find<StackPanel>("NetRows").Children.Clear();
        var summary=Find<TextBlock>("NetSummary");
        summary.Text="Проверяем подключение…";
        reportLines.Clear();
        foreach(string id in new[]{"NetBack","NetAgain","NetCopy"})Btn(id).IsEnabled=false;
        try{
            bool vpn=VpnOnline();
            NetworkRow("Маршрут IPv4",routeSummary+(vpn?" · VPN активен":" · основной VPN не обнаружен"),null);
            NetworkRow("Профиль",Active()??"Активный BAT не определён",null);
            var udp=CheckUdp();
            var checks=new[]{"api.github.com","discord.com","www.youtube.com"}.Select(async host=>{
                try{
                    var dns=Dns.GetHostAddressesAsync(host);
                    if(await Task.WhenAny(dns,Task.Delay(3500))!=dns)return "DNS · время ожидания истекло";
                    await dns;
                    var watch=Stopwatch.StartNew();
                    int result=await Probe("https://"+host+"/");
                    return result==1?"DNS ✓   HTTPS ✓   "+watch.ElapsedMilliseconds+" мс":"DNS ✓   HTTPS · нет успешного ответа";
                }catch{return "Ошибка DNS";}
            }).ToArray();
            string[] results=await Task.WhenAll(checks);
            var ytResult=await CheckEndpoint("https://www.youtube.com/robots.txt",true);
            NetworkRow("Проверка данных YouTube",ytResult,ytResult=="OK");
            Log("Диагностика YouTube="+ytResult);
            int i=0;
            foreach(string host in new[]{"api.github.com","discord.com","www.youtube.com"}){
                string result=results[i++];Log("Диагностика "+host+" "+result);NetworkRow(host,result,result.Contains("HTTPS ✓"));
            }
            bool received=await udp;
            Log("Диагностика UDP STUN="+received);
            NetworkRow("UDP · STUN",received?"Получен ответ stun.l.google.com":"Ответ не получен. Проверь подключение и повтори тест.",received);
            summary.Text="Измеряем скорость загрузки…";
            double speed=await DownloadSample();
            NetworkRow("Скорость сети",speed>0?"Загрузка ≈ "+speed.ToString("0.0")+" Мбит/с · OVH, 1 МиБ":"Не удалось измерить скорость загрузки. Повтори проверку.",speed>0);
            string bat=Active();
            if(bat!=null){opt.protocols[bat]=ProtocolLabel(results.Count(r=>r.Contains("HTTPS ✓")),received);Save();}
            summary.Text="Проверка завершена · "+DateTime.Now.ToString("HH:mm")+"   ·   Для проверки голоса зайди в канал Discord.";
        }catch(Exception e){LogFailure(e);summary.Text=e.Message;}
        finally{foreach(string id in new[]{"NetBack","NetAgain","NetCopy"})Btn(id).IsEnabled=true;}
    }
    static void DrawSaved(){
        var list=Find<StackPanel>("PresetList");list.Children.Clear();
        foreach(var p in opt.saved){
            var row=new DockPanel();
            var del=Choice("Удалить",false,2);DockPanel.SetDock(del,Dock.Right);row.Children.Add(del);
            del.Click+=delegate{
                if(MessageBox.Show(win,"Удалить профиль «"+p.name+"»?","Профили",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
                opt.saved.Remove(p);Save();DrawSaved();
            };
            var use=new Button{Content=p.name+"  ·  "+p.bat};
            use.Click+=delegate{
                if(!profile.Items.Contains(p.bat)){MessageBox.Show(win,"Нет BAT "+p.bat);return;}
                if(MessageBox.Show(win,"Заменить правила и выбрать "+p.bat+"?","Загрузить профиль",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
                Page("Home");Run(async delegate{
                    LoadRules();
                    for(int i=0;i<rules.Length;i++){rules[i].Clear();rules[i].AddRange(p.lists[i]);}
                    SaveRules();profile.SelectedItem=p.bat;
                    if(IsRunning())await Start(opt.profile);
                    Info("Загружен профиль «"+p.name+"».");
                });
            };
            row.Children.Add(use);list.Children.Add(row);
        }
    }
    static void Library(){
        Btn("Saved").Click+=delegate{DrawSaved();Page("Library");};
        Btn("ExitLibrary").Click+=delegate{Page("Home");};
        Btn("SavePreset").Click+=delegate{
            var input=Find<TextBox>("PresetName");
            string name=input.Text.Trim();
            if(name.Length==0){input.Focus();return;}
            try{
                var old=opt.saved.FirstOrDefault(x=>String.Equals(x.name,name,StringComparison.OrdinalIgnoreCase));
                if(old!=null&&MessageBox.Show(win,"Заменить профиль?","Профили",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
                LoadRules();
                if(old!=null)opt.saved.Remove(old);
                opt.saved.Add(new Preset{name=name,bat=opt.profile,lists=rules.Select(x=>x.ToArray()).ToArray()});
                Save();DrawSaved();input.Clear();
            }catch(Exception e){LogFailure(e);MessageBox.Show(win,e.Message);}
        };
    }
    static void Editor(){
        Btn("CacheSites").Click+=delegate{
            try{
                var hosts=rules.Take(2).SelectMany(group=>group).Concat(opt.shortcuts.SelectMany(AppHosts))
                    .Where(host=>System.Text.RegularExpressions.Regex.IsMatch(host,@"^[a-zA-Z0-9.-]+$")&&host.Contains("."))
                    .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(host=>host).ToArray();
                if(hosts.Length==0){MessageBox.Show(win,"Нет выбранных доменов.");return;}
                Clipboard.SetText(String.Join(Environment.NewLine,hosts));
                MessageBox.Show(win,"Домены скопированы. В Chrome или Edge открой расширение RazZapret из browser-cache.zip, вставь список и подтверди очистку.");
            }catch(Exception e){LogFailure(e);MessageBox.Show(win,e.Message);}
        };
        Btn("ToggleRules").Click+=delegate{
            var view=Find<ScrollViewer>("RulesScroll");
            bool expand=!Double.IsInfinity(view.MaxHeight);
            view.MaxHeight=expand?Double.PositiveInfinity:137;
            view.ScrollToTop();
            Btn("ToggleRules").Content=expand?"Свернуть список":"Полный список";
        };
        Btn("AddApp").Click+=delegate{try{AddShortcut();}catch(Exception e){LogFailure(e);MessageBox.Show(win,e.Message);}};
        var address=Find<TextBox>("Address");
        address.TextChanged+=delegate{Find<TextBlock>("Hint").Visibility=address.Text.Length==0?Visibility.Visible:Visibility.Collapsed;};
        address.KeyDown+=(s,e)=>{if(e.Key==System.Windows.Input.Key.Enter){AddSite(0);e.Handled=true;}};
        Btn("Include").Click+=delegate{AddSite(0);};
        Btn("Exclude").Click+=delegate{AddSite(1);};
        Btn("Sites").Click+=delegate{
            pendingExe=opt.selectedExe.ToList();
            Find<CheckBox>("StrictExe").IsChecked=opt.strictExe;
            try{if(opt.removed)DrawApps();else LoadRules();Page("Rules");}catch(Exception e){LogFailure(e);Info(e.Message);}
        };
        Btn("Back").Click+=delegate{Page("Home");};
        Btn("Apply").Click+=delegate{
            if(!String.IsNullOrWhiteSpace(address.Text)){
                Find<TextBlock>("RuleHelp").Text="Сначала выбери «Через Zapret» или «Без Zapret» для введённого адреса.";
                return;
            }
            Run(async delegate{
                Page("Home");
                SaveSelection();
                if(IsRunning())await Start(opt.profile);
                Info("Правила сохранены.");
            });
        };
        Btn("CancelPick").Click+=delegate{Page("Home");};
        Btn("Choose").Click+=delegate{
            var list=Find<StackPanel>("Choices");
            list.Children.Clear();
            string active=Active();
            Find<TextBlock>("PickerTitle").Text=active!=null?"Работает · "+active:IsRunning()?"Текущий BAT неизвестен":"Zapret остановлен";
            foreach(string name in profile.Items){
                var b=new Button{Content=name+(name==active?"   ✓ Работает":name==opt.profile?"   · Выбран":"")};
                if(name==active)b.Foreground=Paint("#52E4A1");
                b.Click+=delegate{Page("Home");Run(async delegate{
                    bool running=IsRunning();
                    if(running&&name!=Active())await Start(name);
                    profile.SelectedItem=name;
                    Info((running?"Активен ":"Выбран ")+name);
                });};
                list.Children.Add(b);
            }
            Page("Picker");
        };
    }
    static TaskCompletionSource<bool> answer;
    static async Task<bool> Ask(string title,string detail,string action){
        await Prompt(null,title,detail);
        Btn("Yes").Content=action;
        Btn("Yes").Background=new SolidColorBrush(action=="Повторить"||action=="Создать ярлык"?Color.FromRgb(57,233,151):Color.FromRgb(255,76,94));
        answer=new TaskCompletionSource<bool>();
        Find<FrameworkElement>("Answers").Visibility=Visibility.Visible;
        Reveal(Find<FrameworkElement>("Answers"),640,14);
        bool result=await answer.Task;
        answer=null;
        var buttons=Find<FrameworkElement>("Answers");
        buttons.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(1,0,TimeSpan.FromMilliseconds(210)));
        await Task.Delay(220);
        buttons.Visibility=Visibility.Hidden;
        return result;
    }
    static bool Plain(string path){
        for(var d=new DirectoryInfo(path);d!=null;d=d.Parent)
            if(!d.Exists||(d.Attributes&FileAttributes.ReparsePoint)!=0)return false;
        return true;
    }
    static bool Old(string path){
        return Plain(path)&&!path.StartsWith(root,StringComparison.OrdinalIgnoreCase)
            &&File.Exists(Path.Combine(path,"service.bat"))&&File.Exists(Path.Combine(path,"general.bat"))
            &&new[]{"winws","winws2"}.Any(n=>File.Exists(Path.Combine(path,"bin",n+".exe")));
    }
    static IEnumerable<Process> Engines(){
        return Process.GetProcessesByName("winws").Concat(Process.GetProcessesByName("winws2"));
    }
    static string EnginePath(Process p){
        try{return p.MainModule.FileName;}catch{return "";}
    }
    static readonly string[] driverServices={"WinDivert","WinDivert14"};
    static string ServiceFolder(string name="zapret"){
        var command=Microsoft.Win32.Registry.GetValue(
            @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\"+name,"ImagePath",null) as string;
        return BinaryFolder(name,command);
    }
    static string BinaryFolder(string name,string command){
        if(String.IsNullOrWhiteSpace(command))return null;
        string path=command.Trim();
        if(path.StartsWith("\"")){
            int end=path.IndexOf('"',1);
            if(end<0)return null;
            path=path.Substring(1,end-1);
        }else if(name=="zapret"){
            int end=path.IndexOf(".exe ",StringComparison.OrdinalIgnoreCase);
            if(end>=0)path=path.Substring(0,end+4);
        }
        if(path.StartsWith(@"\??\")||path.StartsWith(@"\\?\"))path=path.Substring(4);
        if(!System.Text.RegularExpressions.Regex.IsMatch(path,@"^[A-Za-z]:\\"))return null;
        string pattern=name=="zapret"?@"\\bin\\winws2?\.exe$":@"\\bin\\WinDivert(32|64)?\.sys$";
        if(!System.Text.RegularExpressions.Regex.IsMatch(path,pattern,System.Text.RegularExpressions.RegexOptions.IgnoreCase))return null;
        return Path.GetDirectoryName(Path.GetDirectoryName(Path.GetFullPath(path)));
    }
    static bool Owns(string name,string dir){
        return String.Equals(ServiceFolder(name),dir,StringComparison.OrdinalIgnoreCase);
    }
    static async Task ServiceCommand(string name,string action){
        var psi=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"sc.exe"),action+" "+name){
            UseShellExecute=false,CreateNoWindow=true};
        using(var process=Process.Start(psi)){
            if(!await Task.Run(()=>process.WaitForExit(10000)))
                throw new IOException("Windows не ответила на запрос к "+name+".");
            int code=process.ExitCode;
            if(code==0||code==1060||code==1062||code==1072)return;
            throw new IOException(name+" ("+code+") — "+new System.ComponentModel.Win32Exception(code).Message);
        }
    }
    static async Task StopService(string name,string dir){
        if(!Owns(name,dir))return;
        Info("Останавливаем "+name+"…");
        using(var service=new System.ServiceProcess.ServiceController(name)){
            bool requested=false;
            for(int i=0;i<48;i++){
                if(!Owns(name,dir))return;
                try{
                    service.Refresh();
                    var state=service.Status;
                    if(state==System.ServiceProcess.ServiceControllerStatus.Stopped)return;
                    if(!requested && state!=System.ServiceProcess.ServiceControllerStatus.StopPending){
                        await ServiceCommand(name,"stop");
                        requested=true;
                    }
                }catch(InvalidOperationException ex){
                    var error=ex.InnerException as System.ComponentModel.Win32Exception;
                    if(error!=null && error.NativeErrorCode==1060)return;
                    if(error==null || error.NativeErrorCode!=1072)throw;
                }
                if(!requested && Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\"+name,"DeleteFlag",null)!=null){
                    await ServiceCommand(name,"stop");
                    requested=true;
                }
                await Task.Delay(250);
            }
        }
        throw new IOException(name+" всё ещё занят. Закрой программы, использующие WinDivert, или перезагрузи ПК.");
    }
    [System.Runtime.InteropServices.DllImport("kernel32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode,SetLastError=true)]
    static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(
        string path,uint access,uint sharing,IntPtr security,uint disposition,uint flags,IntPtr template);
    static string LockedItem(string dir){
        // Request DELETE access without changing the file. Detect open handles that deny sharing.
        var queue=new Stack<string>();
        queue.Push(dir);
        while(queue.Count>0){
            string path=queue.Pop();
            var attributes=File.GetAttributes(path);
            if((attributes&FileAttributes.ReparsePoint)!=0)
                throw new IOException("В папке обнаружена ссылка. Проверь её вручную: "+path);
            using(var h=CreateFile(path,0x10000,7,IntPtr.Zero,3,0x02000000,IntPtr.Zero)){
                if(h.IsInvalid)return path;
            }
            if((attributes&FileAttributes.Directory)!=0)
                foreach(string child in Directory.EnumerateFileSystemEntries(path))queue.Push(child);
        }
        return null;
    }
    static bool OwnEngine(string dir){
        return String.Equals(dir,Path.Combine(root,"engine"),StringComparison.OrdinalIgnoreCase)
            &&Plain(dir)&&Plain(Path.Combine(dir,"bin"))&&File.Exists(Path.Combine(dir,"general.bat"))
            &&File.Exists(Path.Combine(dir,@"bin\winws2.exe"));
    }
    static void EngineUI(){
        foreach(var id in new[]{"Saved","Settings","Choose","TestBtn","Clean","RemoveEngine","AutoStart","AutoTest","WindowsStart","AutoClose"})
            Find<FrameworkElement>(id).IsEnabled=!opt.removed;
        Btn("StartBtn").Content=opt.removed?"Установить Zapret":"▶    Запустить";
        Find<FrameworkElement>("NetworkRules").Visibility=opt.removed?Visibility.Collapsed:Visibility.Visible;
        Btn("Apply").Visibility=opt.removed?Visibility.Collapsed:Visibility.Visible;
        Btn("Back").Content=opt.removed?"Назад":"Отмена";
        if(opt.removed)Btn("Choose").Content="Нет профиля";
        Find<CheckBox>("AutoClose").IsEnabled=!opt.removed&&!opt.vpn;
        displayed=-1;Status();
    }
    static void Restore(){
        if(Directory.Exists(data))throw new IOException("Папка движка уже существует. Проверь её перед установкой.");
        Directory.Move(Extract(Resource("zap")),data);
        opt.removed=false;opt.version="2.0.0";opt.githubInitialized=false;
        Profiles();InitGitHub();Save();EngineUI();
        Info("Zapret установлен. Выбери BAT и нажми «Запустить».");
    }
    static void TrashFile(string path){
        if(!File.Exists(path))return;
        if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException("Пропущена ссылка: "+path);
        Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path,Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
            Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin,Microsoft.VisualBasic.FileIO.UICancelOption.ThrowException);
        if(File.Exists(path))throw new IOException("Не удалось убрать "+path);
    }
    static void RemoveDesktopLink(string exe){
        var link=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),"RazZapret.lnk");
        if(!File.Exists(link))return;
        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true));
        string target=shell.CreateShortcut(link).TargetPath;
        if(String.Equals(target,exe,StringComparison.OrdinalIgnoreCase)||String.Equals(target,Installed,StringComparison.OrdinalIgnoreCase))TrashFile(link);
    }
    // Only the calling launcher may be recycled. Never pass paths as shell code.
    const string FinishRemoval=@"$ErrorActionPreference='Stop'
Add-Type -AssemblyName Microsoft.VisualBasic
Add-Type -AssemblyName PresentationFramework
$p=[Diagnostics.Process]::GetProcessById([int]$env:RZ_PARENT)
$file=$p.MainModule.FileName
if ($file -ne $env:RZ_EXE -or [IO.Path]::GetExtension($file) -ne '.exe') {exit 2}
function Fingerprint {
  if ([IO.File]::GetAttributes($file) -band [IO.FileAttributes]::ReparsePoint) {throw 'Файл заменён ссылкой.'}
  $sha=[Security.Cryptography.SHA256]::Create()
  try { [BitConverter]::ToString($sha.ComputeHash([IO.File]::ReadAllBytes($file))) } finally { $sha.Dispose() }
}
$hash=Fingerprint
[Console]::WriteLine('ready')
if ([Console]::ReadLine() -ne 'commit') {exit}
try {
  if (!$p.WaitForExit(30000)) {throw 'Лаунчер ещё работает.'}
  if (![IO.File]::Exists($file)) {exit}
  if ((Fingerprint) -ne $hash) {throw 'Файл изменился.'}
  [Microsoft.VisualBasic.FileIO.FileSystem]::DeleteFile($file,'OnlyErrorDialogs','SendToRecycleBin','ThrowException')
} catch { [Windows.MessageBox]::Show(('Не удалось отправить в корзину: '+$file+[Environment]::NewLine+$_.Exception.Message),'RazZapret') | Out-Null }";
    static async Task<Process> PrepareRemoval(){
        var psi=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe"),
            "-NoLogo -NoProfile -STA -Command \""+FinishRemoval+"\""){
            WorkingDirectory=Environment.SystemDirectory,UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardInput=true,RedirectStandardOutput=true
        };
        psi.EnvironmentVariables["RZ_PARENT"]=Process.GetCurrentProcess().Id.ToString();
        psi.EnvironmentVariables["RZ_EXE"]=Assembly.GetExecutingAssembly().Location;
        var helper=Process.Start(psi);
        try{
            var ready=helper.StandardOutput.ReadLineAsync();
            if(await Task.WhenAny(ready,Task.Delay(12000))!=ready||await ready!="ready")
                throw new IOException("Windows не подготовила удаление EXE. Закрой лаунчер и удали файл вручную: "+Assembly.GetExecutingAssembly().Location);
            return helper;
        }catch{helper.StandardInput.Close();helper.Dispose();throw;}
    }
    static async Task Uninstall(bool all){
        string exe=Assembly.GetExecutingAssembly().Location;
        string title=all?"Удалить лаунчер и Zapret?":"Удалить только Zapret?";
        string details="Остановим встроенный Zapret, отключим его автозапуск и удалим движок вместе с BAT и правилами сайтов.\n\n"+
            (all?"Также удалим настройки, список ярлыков, ярлык на рабочем столе, установленную копию лаунчера и текущий файл:\n"+exe:
            "Лаунчер и ярлыки останутся. Вернуть движок можно кнопкой «Установить Zapret».")+
            "\n\nДругие установки и приложения на ПК останутся. Продолжить?";
        if(MessageBox.Show(win,details,title,MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        if(!Plain(root))throw new IOException("Проверь папку RazZapret.");
        if(Directory.Exists(data)&&!OwnEngine(data))throw new IOException("Не удалось подтвердить папку движка.");
        if(Registered(true))Register(false);
        Find<CheckBox>("WindowsStart").IsChecked=false;
        if(Directory.Exists(data)){
            var services=new[]{"zapret"}.Concat(driverServices).Where(n=>Owns(n,data)).ToArray();
            await RemoveOld(data,services,true);
        }
        paused=false;opt.removed=true;opt.launch=false;opt.ready=true;
        EngineUI();Save();
        Info("Zapret удалён. Лаунчер и ярлыки сохранены.");
        if(!all)return;
        using(var helper=await PrepareRemoval()){
            using(var input=helper.StandardInput){
                RemoveDesktopLink(exe);
                if(!String.Equals(exe,Installed,StringComparison.OrdinalIgnoreCase))TrashFile(Installed);
                foreach(var name in new[]{"results.txt","Flowseal-LICENSE.txt","settings.json"})TrashFile(Path.Combine(root,name));
                foreach(var dir in Directory.GetDirectories(root)){
                    Guid id;
                    if(!Guid.TryParseExact(Path.GetFileName(dir),"D",out id)||!Plain(dir))continue;
                    try{if(!Directory.EnumerateFileSystemEntries(dir).Any())Directory.Delete(dir,false);}
                    catch(IOException){}catch(UnauthorizedAccessException){}
                }
                input.WriteLine("commit");
            }
        }
        busy=false;
        Application.Current.Shutdown();
    }
    static async Task RemoveOld(string dir,string[] approved,bool installed=false){
        if(!(installed?OwnEngine(dir):Old(dir))||!Plain(Path.Combine(dir,"bin")))throw new IOException("Папка изменилась. Выполни поиск ещё раз.");
        if(Assembly.GetExecutingAssembly().Location.StartsWith(dir+@"\",StringComparison.OrdinalIgnoreCase))
            throw new IOException("Перенеси RazZapret.exe из старой папки и запусти снова.");
        if(Environment.CurrentDirectory.StartsWith(dir+@"\",StringComparison.OrdinalIgnoreCase)||
           String.Equals(Environment.CurrentDirectory,dir,StringComparison.OrdinalIgnoreCase))
            Environment.CurrentDirectory=root;
        foreach(string name in new[]{"zapret"}.Concat(driverServices))
            if(Owns(name,dir)&&!approved.Contains(name))throw new IOException("Список служб изменился. Повтори поиск.");
        if(approved.Contains("zapret"))await StopService("zapret",dir);
        foreach(var p in Engines()){
            using(p){
                if(!new[]{"winws.exe","winws2.exe"}.Any(n=>String.Equals(EnginePath(p),Path.Combine(dir,"bin",n),StringComparison.OrdinalIgnoreCase)))continue;
                try{
                    p.Kill();
                    if(!await Task.Run(()=>p.WaitForExit(5000)))throw new IOException("Процесс Zapret всё ещё работает.");
                }catch(InvalidOperationException){if(!p.HasExited)throw;}
            }
        }
        foreach(string name in approved.Where(n=>n!="zapret")){
            if(Owns(name,dir)&&Engines().Any())
                throw new IOException("Другая копия Zapret может использовать "+name+". Сначала останови её.");
            await StopService(name,dir);
        }
        Info("Проверяем, освободила ли Windows папку…");
        string locked=null;
        for(int i=0;i<8;i++){
            locked=await Task.Run(()=>LockedItem(dir));
            if(locked==null)break;
            await Task.Delay(400);
        }
        if(locked!=null)throw new IOException("Windows удерживает "+locked+"\nЗакрой связанные окна и программы. Если файл занят после остановки драйвера, перезагрузи ПК.");
        foreach(string name in approved){
            if(Owns(name,dir))await ServiceCommand(name,"delete");
        }
        if(!(installed?OwnEngine(dir):Old(dir)))throw new IOException("Папка изменилась. Повтори поиск.");
        Recycle(dir);
        if(Directory.Exists(dir))throw new IOException("Windows не переместила папку в корзину.");
    }
    static async Task CleanFolder(string dir){
        var approved=new[]{"zapret"}.Concat(driverServices).Where(n=>Owns(n,dir)).ToArray();
        string extra=approved.Length==0?"":"\nСлужбы этой копии для остановки и удаления: "+String.Join(", ",approved)+".";
        bool resume=approved.Any(n=>n!="zapret") && IsRunning();
        if(resume)extra+="\nДля выгрузки драйвера текущий профиль будет временно остановлен.";
        if(!await Ask("Найдена другая копия Zapret",dir+extra+"\n\nОстановить её и переместить всю папку с настройками в корзину?","В корзину"))return;
        if(resume)Stop();
        while(Directory.Exists(dir)){
            Find<TextBlock>("TitleText").Text="Отключаем старую версию";
            string error=null;
            try{await RemoveOld(dir,approved);break;}
            catch(Exception e){LogFailure(e);error=e.Message;}
            if(!await Ask("Папка осталась на месте",error+"\n\n"+dir,"Повторить"))break;
        }
        if(resume)await Start(opt.profile);
    }
    static IEnumerable<string> Scan(){
        var user=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var folders=new List<string>();
        foreach(var name in new[]{"zapret"}.Concat(driverServices)){
            string folder=ServiceFolder(name);
            if(folder!=null)folders.Add(folder);
        }
        foreach(var parent in new[]{user,Path.Combine(user,"Downloads"),Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),Path.GetPathRoot(user)}){
            try{folders.AddRange(Directory.GetDirectories(parent,"*zapret*"));}catch(UnauthorizedAccessException){}catch(IOException){}
        }
        foreach(var p in Engines()){
            string exe=EnginePath(p);
            if(exe.Length>0)folders.Add(Path.GetDirectoryName(Path.GetDirectoryName(exe)));
        }
        return folders.Distinct(StringComparer.OrdinalIgnoreCase).Where(Old).ToArray();
    }
    static void Recycle(string dir){
        Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(dir,
            Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
            Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin,
            Microsoft.VisualBasic.FileIO.UICancelOption.ThrowException);
    }
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential,CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
    struct ShellOperation {
        public IntPtr owner;
        public uint operation;
        public string source;
        public string destination;
        public ushort flags;
        public bool aborted;
        public IntPtr mappings;
        public string title;
    }
    [System.Runtime.InteropServices.DllImport("shell32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
    static extern int SHFileOperation(ref ShellOperation operation);

    static bool RecycleCache(string dir){
        try{
            if(!Directory.Exists(dir))return true;
            if(!Plain(dir)||LockedItem(dir)!=null)return false;
            // Keep shell error dialogs out of the wizard. Report failures in our own retry screen.
            const ushort silent=4, noConfirmation=16, allowUndo=64, noErrorUI=1024;
            var move=new ShellOperation{
                operation=3,source=dir+"\0\0",flags=silent|noConfirmation|allowUndo|noErrorUI};
            return SHFileOperation(ref move)==0&&!move.aborted&&!Directory.Exists(dir);
        }catch(IOException){return false;}
        catch(UnauthorizedAccessException){return false;}
    }
    static IEnumerable<string> AppCacheFolders(){
        var roaming=Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var apps=new HashSet<string>(opt.shortcuts.Select(AppName),StringComparer.OrdinalIgnoreCase);
        var roots=new List<string>();
        foreach(var name in new[]{"discord","discordcanary","discordptb","GitHub Desktop","Spotify","Slack","Code","Teams"}){
            string exe=name=="GitHub Desktop"?"GitHubDesktop":name;
            if(name.StartsWith("discord")||apps.Contains(exe))roots.Add(Path.Combine(roaming,name));
        }
        if(apps.Contains("Steam"))roots.Add(Path.Combine(local,@"Steam\htmlcache"));
        if(apps.Contains("Spotify"))roots.Add(Path.Combine(local,@"Spotify\Browser"));
        foreach(var folder in roots)
            foreach(var sub in new[]{"Cache","Code Cache","GPUCache"}){
                string dir=Path.Combine(folder,sub);
                if(Plain(dir))yield return dir;
            }
    }
    static async Task ClearCache(string[] cache,string summary){
        if(cache.Length==0){
            Result(true,"Кэш приложений отсутствует");Info(summary+"\nКэш приложений не найден.");
            await Task.Delay(1500);
            return;
        }
        if(!await Ask("Очистить кэш приложений?",summary+
            "\n"+String.Join(", ",cache.Select(path=>Path.GetFileName(Path.GetDirectoryName(path))).Distinct())+"\nЗакрой эти приложения. Переместим в корзину только Cache, Code Cache и GPUCache. Найдено папок: "+cache.Length+".","Очистить")){Result(null,"Очистка кэша пропущена");return;}
        var pending=cache.ToList();
        do{
            Find<TextBlock>("TitleText").Text="Очищаем кэш приложений";
            foreach(var dir in pending.ToArray()){
                Info(Path.GetFileName(Path.GetDirectoryName(dir))+"  ·  "+Path.GetFileName(dir));
                await Task.Delay(140);
                if(RecycleCache(dir))pending.Remove(dir);
            }
            if(pending.Count==0){Result(true,"Кэш приложений очищен");Info("Кэш приложений очищен.");await Task.Delay(900);return;}
        }while(await Ask("Кэш пока занят",
            "Закрой приложения полностью и нажми «Повторить». Можно пропустить и продолжить настройку.\n"+
            String.Join(", ",pending.Select(p=>Path.GetFileName(Path.GetDirectoryName(p))+" / "+Path.GetFileName(p))),"Повторить"));
        Result(false,"Не удалось очистить папок — "+pending.Count);
        Info("Пропущено папок кэша: "+pending.Count+".");
    }
    static string MakeShortcut(string desktop,string exe){
        if(!Directory.Exists(desktop))throw new DirectoryNotFoundException("Рабочий стол недоступен.");
        string link=Path.Combine(desktop,"RazZapret.lnk");
        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true));
        dynamic shortcut=shell.CreateShortcut(link);
        try{
            if(File.Exists(link)){
                if(String.Equals((string)shortcut.TargetPath,exe,StringComparison.OrdinalIgnoreCase))
                    return "Ярлык RazZapret уже есть на рабочем столе.";
                throw new IOException("Ярлык RazZapret уже указывает на другой файл. Переименуй старый ярлык и повтори.");
            }
            shortcut.TargetPath=exe;
            shortcut.WorkingDirectory=Path.GetDirectoryName(exe);
            shortcut.IconLocation=exe+",0";
            shortcut.Description="RazZapret";
            shortcut.Save();
            if(!File.Exists(link))throw new IOException("Windows не сохранила ярлык.");
            return "Ярлык RazZapret создан на рабочем столе.";
        }finally{
            System.Runtime.InteropServices.Marshal.FinalReleaseComObject((object)shortcut);
            System.Runtime.InteropServices.Marshal.FinalReleaseComObject((object)shell);
        }
    }
    static string DesktopShortcut(){
        return MakeShortcut(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                            Assembly.GetExecutingAssembly().Location);
    }
    static async Task OfferShortcut(){
        if(opt.shortcutAsked)return;
        Find<TextBlock>("Step").Text="БЫСТРЫЙ ЗАПУСК";
        bool create=await Ask("Добавить ярлык на рабочий стол?",
            "Открывай RazZapret с рабочего стола. Ярлык будет вести к текущему файлу программы.","Создать ярлык");
        if(create){
            string result;
            try{result=DesktopShortcut();}
            catch(Exception e){LogFailure(e);result=e.Message;}
            await Prompt(null,"Ярлык RazZapret",result);
            await Task.Delay(2300);
        }
        opt.shortcutAsked=true;
        Save();
    }
    static bool keepOpen;
    static readonly System.Windows.Threading.DispatcherTimer closeTimer=
        new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
    static int remaining;
    static void Stay(){
        keepOpen=true;
        closeTimer.Stop();
        Btn("Stay").Visibility=Visibility.Collapsed;
    }
    static void CloseTick(object sender,EventArgs args){
        if(keepOpen||busy||offline||checkingNetwork||!opt.close||!IsRunning()){
            Stay();
            Status();
            return;
        }
        if(--remaining==0){
            closeTimer.Stop();
            win.Close();
            return;
        }
        Btn("Stay").Content="Zapret останется в фоне · закрытие окна через "+remaining+" с · Отменить";
    }
    static void ScheduleClose(){
        if(keepOpen||!opt.close||opt.vpn)return;
        remaining=8;
        Btn("Stay").Content="Zapret останется в фоне · закрытие окна через 8 с · Отменить";
        Btn("Stay").Visibility=Visibility.Visible;
        closeTimer.Start();
    }
    // Only the explicit Windows switch registers a task. Never execute a Downloads path at logon.
    static string UserSid {get{return System.Security.Principal.WindowsIdentity.GetCurrent().User.Value;}}
    static string TaskName {get{return "RazZapret-"+UserSid;}}
    static string Installed {get{return Path.Combine(root,"RazZapret.exe");}}
    static dynamic Scheduler(){
        dynamic service=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
        service.Connect();
        return service;
    }
    static void SyncInstalled(){
        string exe=Assembly.GetExecutingAssembly().Location;
        if(String.Equals(exe,Installed,StringComparison.OrdinalIgnoreCase))return;
        if(!Plain(root))throw new IOException("Проверь папку установки RazZapret.");
        if(File.Exists(Installed)){
            var ver=FileVersionInfo.GetVersionInfo(Installed);
            if(new Version(ver.FileVersion)>Assembly.GetExecutingAssembly().GetName().Version)
                throw new IOException("В Program Files уже есть более новая версия RazZapret.");
            if(File.ReadAllBytes(exe).SequenceEqual(File.ReadAllBytes(Installed)))return;
        }
        string temp=Installed+"."+Guid.NewGuid()+".tmp";
        File.Copy(exe,temp);
        if(File.Exists(Installed))File.Replace(temp,Installed,null);
        else File.Move(temp,Installed);
    }
    static bool Registered(bool includeDisabled=false){
        dynamic folder=Scheduler().GetFolder("\\");
        try{
            dynamic task=folder.GetTask(TaskName);
            return (includeDisabled||task.Enabled) && task.Definition.Actions[1].Path==Installed && task.Definition.Actions[1].Arguments=="--login";
        }catch(System.Runtime.InteropServices.COMException ex){
            if(ex.ErrorCode==unchecked((int)0x80070002))return false;
            throw;
        }catch(FileNotFoundException){return false;}
    }
    static void Register(bool enable){
        dynamic service=Scheduler();
        dynamic folder=service.GetFolder("\\");
        if(!enable){folder.DeleteTask(TaskName,0);return;}
        SyncInstalled();
        dynamic def=service.NewTask(0);
        def.RegistrationInfo.Description="RazZapret — включить выбранный профиль при входе в Windows";
        def.Principal.UserId=UserSid;
        def.Principal.LogonType=3;
        def.Principal.RunLevel=1;
        def.Settings.DisallowStartIfOnBatteries=false;
        def.Settings.StopIfGoingOnBatteries=false;
        def.Settings.ExecutionTimeLimit="PT0S";
        def.Settings.StartWhenAvailable=true;
        dynamic trigger=def.Triggers.Create(9);
        trigger.UserId=UserSid;
        trigger.Delay="PT5S";
        dynamic action=def.Actions.Create(0);
        action.Path=Installed;
        action.WorkingDirectory=root;
        action.Arguments="--login";
        folder.RegisterTaskDefinition(TaskName,def,6,UserSid,null,3,null);
    }
    static void LoginControl(){
        var box=Find<CheckBox>("WindowsStart");
        try{
            box.IsChecked=Registered();
            if(!opt.loginConfigured&&!opt.removed){
                if(box.IsChecked!=true)Register(true);
                box.IsChecked=Registered();opt.loginConfigured=box.IsChecked==true;Save();
            }
            if(box.IsChecked==true)SyncInstalled();
        }catch(Exception e){LogFailure(e);box.IsChecked=null;loginWarning=e.Message;}
        box.Click+=delegate{
            bool enable=box.IsChecked==true;
            try{
                Register(enable);
                opt.loginConfigured=true;Save();
                box.IsChecked=Registered();
                if(box.IsChecked!=enable)throw new IOException("Планировщик не подтвердил изменение.");
                Info(enable?"Zapret включится через 5 секунд после входа в Windows.":"Запуск с Windows выключен.");
            }catch(Exception e){LogFailure(e);
                try{box.IsChecked=Registered();}catch{box.IsChecked=null;}
                Info("Планировщик Windows — "+e.Message);
            }
        };
    }
    static string loginWarning;
    static void StartupControls(){
        closeTimer.Tick+=CloseTick;
        Btn("Stay").Click+=delegate{Stay();};
        win.PreviewMouseDown+=delegate{Stay();};
        win.PreviewKeyDown+=delegate{Stay();};
        win.Closed+=delegate{closeTimer.Stop();};
        Btn("Shortcut").Click+=delegate{
            try{Info(DesktopShortcut());}
            catch(Exception e){LogFailure(e);Info(e.Message);}
        };
    }
    static void Result(bool? ok,string title){
        var line=new TextBlock{Text=(ok==true?"✓  ":ok==false?"✕  ":"–  ")+title,
            Foreground=Paint(ok==true?"#50E5A4":ok==false?"#FF7483":"#C0C0CE"),
            Margin=new Thickness(0,2,0,2),TextWrapping=TextWrapping.Wrap};
        Find<StackPanel>("Results").Children.Add(line);
    }
    static async Task Setup(bool first){
        Exception failure=null;
        try{await SetupCore(first);}catch(Exception ex){LogFailure(ex);failure=ex;}
        if(failure!=null){
            Result(false,failure.Message);
            await Task.Delay(2200);
        }
        Page("Home");
        if(failure!=null)throw failure;
    }
    static async Task SetupCore(bool first){
        Find<StackPanel>("Results").Children.Clear();
        Page("Setup");
        Progress(2);
        if(!first)Find<FrameworkElement>("Prompt").Opacity=0;
        {
            if(first){
                Reveal(Find<FrameworkElement>("Prompt"),1250,24);
                Find<TextBlock>("Step").Text="ПЕРВЫЙ ЗАПУСК";
                Find<TextBlock>("TitleText").Text="Добро пожаловать в RazZapret";
                Info("Проверим старые установки и подберём профиль для твоего подключения.");
                await Task.Delay(2350);
                await OfferShortcut();
            }
            Progress(10);
            await Prompt(first?"01   /   03     •     ПРОВЕРКА":"01   /   02     •     ПРОВЕРКА","Ищем другие копии Zapret","Проверяем папки, процессы и службы Windows");
            var folders=await Task.Run(()=>Scan());
            await Task.Delay(1200);
            Progress(23);
            foreach(string dir in folders)await CleanFolder(dir);
            int left=folders.Count(Directory.Exists);
            Result(left==0,left==0?"Других установок не найдено":"Осталось папок Zapret — "+left);
            bool outside=Outside();
            Result(!outside,outside?"Запущена другая копия":"Других запущенных копий нет");
            Progress(35);
            Find<TextBlock>("Step").Text=first?"02   /   03     •     ОЧИСТКА":"02   /   02     •     ОЧИСТКА";
            var cache=AppCacheFolders().ToArray();
            string summary=folders.Any()?"Проверено папок: "+folders.Count()+". В корзине: "+folders.Count(d=>!Directory.Exists(d))+".":"Других папок Zapret не найдено.";
            if(cache.Length==0)await Prompt(null,"Проверка кэша",summary);
            await ClearCache(cache,summary);
            if(first){
                if(Outside()){
                    Find<TextBlock>("TitleText").Text="Другая копия уже работает";
                    Find<TextBlock>("Detail").Text="Закрой запущенный Zapret для проверки BAT. Затем открой «Старые версии и кэш».";
                    await Task.Delay(2600);
                    throw new Exception(Find<TextBlock>("Detail").Text);
                }
                await Prompt("03   /   03     •     ПОДКЛЮЧЕНИЕ","Подбираем профиль","Проверяем доступ к GitHub, Discord и YouTube. Это может занять несколько минут.");
                await Task.Delay(1700);
                if(Hold()){paused=opt.launch||login;opt.ready=true;Save();return;}
                await Compare();
                Result(lastScore>0,lastScore>0?"BAT проверен · "+opt.profile:"Нет ответов · оставлен прежний BAT");
                if(!opt.launch&&!login)Stop();
                opt.ready=true;Save();
            }
            Progress(100);
            await Prompt("ГОТОВО",first&&lastScore>0?"Профиль выбран":"Проверка завершена",first?opt.profile:Find<TextBlock>("Info").Text);
            await Task.Delay(1750);
            Find<FrameworkElement>("Setup").BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(1,0,TimeSpan.FromMilliseconds(430)));
            await Task.Delay(450);
        }
    }
    static bool Outside(){
        return Engines().Any(p=>!String.Equals(EnginePath(p),Path.Combine(data,@"bin\winws2.exe"),StringComparison.OrdinalIgnoreCase));
    }
    static async void Run(Func<Task> action){
        if(busy)return;
        busy=true;Find<FrameworkElement>("Home").IsEnabled=false;
        try{await action();}
        catch(Exception ex){LogFailure(ex);Info(ex.Message);}
        finally{busy=false;Find<FrameworkElement>("Home").IsEnabled=true;Status();}
    }
    static void ResetPending(){
        updateAvailable=false;
        Btn("UpdateBtn").ClearValue(Control.ForegroundProperty);
        Btn("UpdateBtn").Content="Проверить обновления";
        Info("Канал изменён. Проверь обновления заново.");
    }
    static void SetupBeta(){
        Toggle("BetaZapret",opt.betaZapret,x=>{opt.betaZapret=x;ResetPending();});
        Toggle("BetaLauncher",opt.betaLauncher,x=>{opt.betaLauncher=x;ResetPending();});
        var panel=Find<Border>("BetaPanel");
        var inner=Find<StackPanel>("BetaItems");
        var button=Btn("BetaButton");
        button.Click+=delegate{
            bool open=!panel.IsEnabled;
            panel.IsEnabled=open;
            button.Content=open?"Бета-версии   ▴":"Бета-версии   ▾";
            inner.Measure(new System.Windows.Size(Math.Max(1,button.ActualWidth-16),double.PositiveInfinity));
            double from=panel.ActualHeight;
            double target=open?inner.DesiredSize.Height:0;
            panel.BeginAnimation(FrameworkElement.HeightProperty,null);
            panel.Height=open?double.NaN:0;
            var slide=new DoubleAnimation(from,target,TimeSpan.FromMilliseconds(230)){
                FillBehavior=FillBehavior.Stop,EasingFunction=new CubicEase{EasingMode=EasingMode.EaseInOut}};
            panel.BeginAnimation(FrameworkElement.HeightProperty,slide);
            panel.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(panel.Opacity,open?1:0,TimeSpan.FromMilliseconds(190)));
        };
    }
    static void Toggle(string name,bool value,Action<bool> set){
        var box=Find<CheckBox>(name);box.IsChecked=value;
        box.Click+=delegate{set(box.IsChecked==true);Save();};
    }
    static bool exitRequested;
    static System.Windows.Forms.NotifyIcon tray;
    static void ShowLauncher(){
        Log("phase active");
        win.Show();
        if(win.WindowState==WindowState.Minimized)win.WindowState=WindowState.Normal;
        win.Activate();
        if(tray!=null)tray.Visible=false;
    }
    static void CloseLauncher(object sender,System.ComponentModel.CancelEventArgs e){
        if(exitRequested||answer!=null)return;
        if(opt.removed||!opt.ready){e.Cancel=busy;return;}
        if(!opt.vpn&&!filtering&&!IsRunning()){e.Cancel=busy;return;}
        e.Cancel=true;
        if(tray==null){
            tray=new System.Windows.Forms.NotifyIcon{
                Icon=System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location),
                Text="RazZapret",
                ContextMenuStrip=new System.Windows.Forms.ContextMenuStrip()
            };
            tray.MouseClick+=(source,click)=>{
                if(click.Button==System.Windows.Forms.MouseButtons.Left)ShowLauncher();
            };
            tray.ContextMenuStrip.Items.Add("Открыть",null,delegate{ShowLauncher();});
            tray.ContextMenuStrip.Items.Add("Выйти",null,delegate{
                if(busy){ShowLauncher();Info("Дождись завершения операции.");return;}
                if(filtering)Stop();
                exitRequested=true;
                win.Close();
            });
        }
        Log("phase tray");
        tray.Visible=true;
        win.Hide();
    }
    static void SetupTray(){
        var signal=new System.Threading.EventWaitHandle(false,System.Threading.EventResetMode.AutoReset,"RazZapret-ShowWindow");
        var wait=System.Threading.ThreadPool.RegisterWaitForSingleObject(signal,delegate{
            win.Dispatcher.BeginInvoke(new Action(ShowLauncher));
        },null,-1,false);
        win.Closing+=CloseLauncher;
        win.Closed+=delegate{
            Log("EXIT RazZapret");
            wait.Unregister(null);
            signal.Dispose();
            if(tray==null)return;
            tray.Visible=false;
            tray.ContextMenuStrip.Dispose();
            tray.Icon.Dispose();
            tray.Dispose();
        };
    }
    [STAThread] static void Main(string[] args){
        bool first;
        using(var mutex=new System.Threading.Mutex(true,"RazZapret-01",out first)){
            mutexHandle=mutex;
            try{
                if(!first&&!mutex.WaitOne(3000)){
                    System.Threading.EventWaitHandle signal;
                    if(!args.Contains("--login")&&System.Threading.EventWaitHandle.TryOpenExisting("RazZapret-ShowWindow",out signal))
                        using(signal)signal.Set();
                    return;
                }
            }
            catch(System.Threading.AbandonedMutexException){ /* Previous instance exited unexpectedly. */ }
            try{
                ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
                win=(Window)XamlReader.Load(Resource("ui"));
                WindowSetup();
                if(args.Contains("--check")){((FrameworkElement)win.Content).Measure(new Size(560,630));return;}
                Directory.CreateDirectory(root);
                using(var license=Resource("license"))
                using(var destination=File.Create(Path.Combine(root,"Flowseal-LICENSE.txt"))) license.CopyTo(destination);
                if(File.Exists(file))opt=json.Deserialize<Options>(File.ReadAllText(file));
                SetupLog();
                win.Dispatcher.UnhandledException+=delegate(object sender,System.Windows.Threading.DispatcherUnhandledExceptionEventArgs ev){LogFailure(ev.Exception,"UI");};
                if(!opt.removed&&!Directory.Exists(data))Directory.Move(Extract(Resource("zap")),data);
                profile=Find<ComboBox>("Profile");
                profile.SelectionChanged+=delegate{if(profile.SelectedItem!=null){opt.profile=(string)profile.SelectedItem;Btn("Choose").Content=opt.profile+"   ▾";Save();}};
                if(!opt.removed)Profiles();
                EngineUI();
                login=args.Contains("--login");
                refresh=!opt.removed&&InitGitHub();
                LoginControl();
                Toggle("AutoStart",opt.launch,x=>opt.launch=x);
                Toggle("AutoUpdate",opt.update,x=>opt.update=x);
                SetupBeta();
                Toggle("AutoTest",opt.test,x=>opt.test=x);
                Toggle("AutoClose",opt.close,x=>opt.close=x);

                SetupTray();
                Find<Button>("CloseBtn").Click+=delegate{win.Close();};
                Find<Button>("StartBtn").Click+=delegate{Run(async delegate{if(opt.removed){Restore();return;}if(paused){paused=false;Status();Info("Возврат отменён.");return;}if(IsRunning()){Stop();Info("Zapret остановлен");return;}Info("Запускаем "+opt.profile+"…");await Start(opt.profile);Info("Активен "+opt.profile);});};
                Find<Button>("TestBtn").Click+=delegate{Run(Compare);};
                Find<Button>("UpdateBtn").Click+=delegate{Run(()=>Check(false));};
                Editor();Library();
                Btn("NetBack").Click+=delegate{Page("Home");};
                Btn("NetAgain").Click+=delegate{Run(Diagnostics);};
                Btn("NetCopy").Click+=delegate{
                    try{Clipboard.SetText(String.Join(Environment.NewLine,reportLines));Find<TextBlock>("NetSummary").Text="Отчёт скопирован";}
                    catch(Exception e){LogFailure(e);Find<TextBlock>("NetSummary").Text=e.Message;}
                };
                Btn("Diagnostics").Click+=delegate{Run(Diagnostics);};
                Toggle("Vpn",opt.vpn,x=>{opt.vpn=x;Find<CheckBox>("AutoClose").IsEnabled=!x;Run(WatchVpn);});
                Find<CheckBox>("AutoClose").IsEnabled=!opt.vpn&&!opt.removed;
                Btn("Yes").Click+=delegate{if(answer!=null)answer.TrySetResult(true);};
                Btn("No").Click+=delegate{if(answer!=null)answer.TrySetResult(false);};
                Btn("Clean").Click+=delegate{Run(()=>Setup(!opt.ready));};
                Find<Button>("Settings").Click+=delegate{Run(async delegate{
                    var p=Process.Start(new ProcessStartInfo("cmd.exe","/d /c service.bat"){WorkingDirectory=data});
                    await Task.Run(()=>p.WaitForExit());Status();
                });};
                Btn("RemoveEngine").Click+=delegate{Run(()=>Uninstall(false));};
                Btn("RemoveAll").Click+=delegate{Run(()=>Uninstall(true));};
                StartupControls();
                keepOpen=!opt.ready||!opt.shortcutAsked;
                if(opt.ready&&opt.shortcutAsked)Find<FrameworkElement>("Setup").Visibility=Visibility.Collapsed;
                bool opened=false;
                var monitor=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};
                monitor.Tick+=delegate{if(!busy&&!opt.removed){if(monitoringNetwork&&EngineExited()){LostEngine();Status();}
                    if(recoveryBat!=null)Run(RecoverEngine);
                    else if(opt.vpn||paused)Run(WatchVpn);else Status();}};
                win.Closed+=delegate{monitor.Stop();EndMonitoring();ReleaseEngine();};
                win.ContentRendered+=delegate{
                    if(opened)return;
                    opened=true;
                    monitor.Start();
                    Run(async delegate{
                    if(opt.removed){Page("Home");await Check(false);return;}
                    if(!opt.ready){
                        string error=null;
                        try{await Setup(true);}catch(Exception e){LogFailure(e);error=e.Message;}
                        if(error!=null){
                            await Check(true,false);
                            Info(error);
                            return;
                        }
                    }
                    else{
                        if(!opt.shortcutAsked){
                            Page("Setup");
                            try{await OfferShortcut();}
                            finally{Page("Home");}
                        }else Page("Home");
                    }
                    await Check(true);
                    if(loginWarning!=null){Stay();Info(Find<TextBlock>("Info").Text+"\nПланировщик Windows — "+loginWarning);}
                });};
                new Application().Run(win);
            }catch(Exception ex){LogFailure(ex);
                if(args.Contains("--check"))throw;
                MessageBox.Show(ex.Message,"RazZapret");
            }
        }
    }
}
