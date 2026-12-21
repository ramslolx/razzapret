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
[assembly: AssemblyVersion("0.1.2.0")]
class App {
    static string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"RazZapret");
    static string data = Path.Combine(root,"engine");
    static string file = Path.Combine(root,"settings.json");
    static JavaScriptSerializer json = new JavaScriptSerializer();
    public class Options {
        public string profile="general.bat", version="2.0.0";
        public bool ready=false;
        public bool launch=true, update=false, test=true, close=false;
        public DateTime last=DateTime.UtcNow;
    }
    static Options opt=new Options();
    static Window win;
    static ComboBox profile;
    static bool busy,allowClose;
    static System.Threading.Mutex mutexHandle;
    static T Find<T>(string name) where T:class { return win.FindName(name) as T; }
    static void Info(string s){Find<TextBlock>("Detail").Text=s; Find<TextBlock>("Info").Text=s; }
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
    static Process Running(){
        return Process.GetProcessesByName("winws2").FirstOrDefault(p=>
            String.Equals(EnginePath(p),Path.Combine(data,@"bin\winws2.exe"),StringComparison.OrdinalIgnoreCase));
    }
    static void Status(){
        bool active=Running()!=null;
        Find<TextBlock>("Status").Text=active?"Zapret работает":"Остановлен";
        var color=active?Color.FromRgb(57,233,151):Color.FromRgb(255,67,86);
        foreach(var id in new[]{"Light","Halo"})
            Find<System.Windows.Shapes.Ellipse>(id).Fill=new SolidColorBrush(color);
        Find<TextBlock>("VersionLabel").Text="Zapret  "+opt.version;
    }
    static void Stop(){
        var p=Running();
        if(p!=null){p.Kill();p.WaitForExit();}
        Status();
    }
    static void Profiles(){
        profile.ItemsSource=Directory.GetFiles(data,"general*.bat").Select(x=>Path.GetFileName(x)).OrderBy(x=>x).ToArray();
        profile.SelectedItem=opt.profile;
        if(profile.SelectedIndex<0) profile.SelectedItem="general.bat";
    }
    static async Task Start(string name){
        if(!Directory.GetFiles(data,"general*.bat").Contains(Path.Combine(data,name)) ||
           name.IndexOfAny("&|<>^%!\"".ToCharArray())>=0) throw new Exception("Проверьте выбранный BAT");
        Stop();
        if(Outside())throw new Exception("Уже работает другая копия Zapret. Открой «Старые версии и кэш».");
        var psi=new ProcessStartInfo("cmd.exe","/d /c \"\""+name+"\"\""){
            WorkingDirectory=data,UseShellExecute=false,CreateNoWindow=true};
        psi.EnvironmentVariables["NO_UPDATE_CHECK"]="1";
        using(var proc=Process.Start(psi)){
            await Task.Run(()=>proc.WaitForExit(10000));
        }
        await Task.Delay(1500);
        for(int i=0;i<6 && Running()==null;i++)await Task.Delay(250);
        Status();
        if(Running()==null) throw new Exception("Не удалось запустить "+name+". Откройте диагностику в меню Zapret.");
    }
    static async Task<int> Probe(string url){
        try{
            var req=(HttpWebRequest)WebRequest.Create(url);
            req.KeepAlive=false;
            req.AllowAutoRedirect=false;
            var task=req.GetResponseAsync();
            if(await Task.WhenAny(task,Task.Delay(4000))!=task){req.Abort();return 0;}
            using(var response=(HttpWebResponse)await task) return (int)response.StatusCode<400?1:0;
        }catch{return 0;}
    }
    static async Task Compare(){
        if(Outside())throw new Exception("Закрой другую копию Zapret перед сравнением.");
        string best=opt.profile;
        int score=-1;
        var report=new List<string>();
        try{
            foreach(string name in profile.Items.Cast<string>().OrderByDescending(x=>x==opt.profile)){
                Find<ProgressBar>("Progress").Value=40+60*report.Count/profile.Items.Count;
                Info("Проверка "+name+" · "+(report.Count+1)+" / "+profile.Items.Count);
                try{await Start(name);}catch(Exception e){report.Add(e.Message);continue;}
                int n=(await Task.WhenAll(Probe("https://discord.com/"),Probe("https://www.youtube.com/"),Probe("https://i.ytimg.com/vi/dQw4w9WgXcQ/default.jpg"))).Sum();
                report.Add(name+"  "+n+"/3");
                if(n>score){score=n;best=name;}
            }
            File.WriteAllLines(Path.Combine(root,"results.txt"),report);
            if(score<0)throw new Exception("Ни один BAT не запустился. Проверь службу и драйвер через меню Zapret → 12.");
            if(score>0) profile.SelectedItem=best;
            opt.last=DateTime.UtcNow;
            Save();
            Info(score>0?best+" · "+score+"/3 HTTPS. Результаты в "+root:"Нет успешных ответов. Сохранён прежний профиль.");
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
        public Asset[] assets {get;set;}
    }
    class Client:WebClient {
        protected override WebRequest GetWebRequest(Uri uri){
            var req=base.GetWebRequest(uri);req.Timeout=20000;return req;
        }
    }
    static async Task<bool> Update(bool install,bool launcher){
        string repo=launcher?"ramslolx/razzapret":"Flowseal/zapret-discord-youtube";
        using(var web=new Client()){
            web.Headers["User-Agent"]="RazZapret/0.1.2";
            string raw=await Task.Run(()=>web.DownloadString("https://api.github.com/repos/"+repo+"/releases/latest"));
            var release=json.Deserialize<Release>(raw);
            string version=release.tag_name.TrimStart('v');
            if(new Version(version)<=new Version(launcher?"0.1.2":opt.version)) return false;
            if(!install)return true;
            var asset=release.assets.Single(a=>launcher?a.name=="RazZapret.exe":a.name.EndsWith(".zip"));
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
            string next=Extract(new MemoryStream(bytes));
            foreach(string sub in new[]{"lists","utils"}){
                foreach(string item in Directory.GetFiles(Path.Combine(data,sub),sub=="lists"?"*-user.txt":"*.enabled"))
                    File.Copy(item,Path.Combine(next,sub,Path.GetFileName(item)),true);
            }
            bool active=Running()!=null;
            Stop();
            string old=data+Guid.NewGuid();
            Directory.Move(data,old);
            try{Directory.Move(next,data);}
            catch{Directory.Move(old,data);throw;}
            opt.version=version;Profiles();Save();Status();
            if(active)await Start(opt.profile);
            return false;
        }
    }

    static async Task Check(bool startup,bool allowLaunch=true){
        bool pending=false;
        var messages=new List<string>();
        foreach(bool launcher in new[]{false,true}){
            string title=launcher?"RazZapret":"Zapret";
            Info("Проверяем "+title+"…");
            try{
                if(await Update(!startup||opt.update,launcher)){pending=true;messages.Add(title+" — доступно обновление");}
            }catch(WebException e){
                var r=e.Response as HttpWebResponse;
                if(!launcher||r==null||r.StatusCode!=HttpStatusCode.NotFound)messages.Add(title+" — нет связи с GitHub");
            }catch(Exception e){messages.Add(title+" — "+e.Message);}
        }
        string msg=messages.Count==0?"Установлены актуальные версии":String.Join("\n",messages);
        Info(msg);
        if(startup&&opt.launch&&allowLaunch){
            if(opt.test&&(DateTime.UtcNow-opt.last).TotalDays>=7){await Compare();if(messages.Count>0)Info(msg);}
            else if(Running()==null)await Start(opt.profile);
            if(opt.close&&!pending&&messages.Count==0){allowClose=true;win.Close();}
        }
    }

    static void Page(string name){
        foreach(var id in new[]{"Setup","Home","Rules","Picker"})
            Find<FrameworkElement>(id).Visibility=id==name?Visibility.Visible:Visibility.Collapsed;
        var page=Find<FrameworkElement>(name);
        var slide=new TranslateTransform();
        page.RenderTransform=slide;
        slide.BeginAnimation(TranslateTransform.YProperty,new DoubleAnimation(18,0,TimeSpan.FromMilliseconds(330)){
            EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut}});
        page.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(0,1,TimeSpan.FromMilliseconds(300)));
    }
    static void Pulse(FrameworkElement element,double from,double to){
        var scale=new ScaleTransform();
        element.RenderTransform=scale;
        var animation=new DoubleAnimation(from,to,TimeSpan.FromSeconds(.88)){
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
        win.Height=Math.Min(win.Height,SystemParameters.WorkArea.Height);
        var rotation=new RotateTransform();
        Find<FrameworkElement>("Spinner").RenderTransform=rotation;
        rotation.BeginAnimation(RotateTransform.AngleProperty,new DoubleAnimation(0,360,TimeSpan.FromSeconds(1.25)){
            RepeatBehavior=RepeatBehavior.Forever});
        Pulse(Find<FrameworkElement>("SplashLogo"),.84,1.05);
        Pulse(Find<FrameworkElement>("Halo"),.62,1);
    }
    static Button Btn(string id){return Find<Button>(id);}
    static void Editor(){
        var boxes=new[]{"Domains","Exceptions","Ips"}.Select(Find<TextBox>).ToArray();
        var paths=new[]{"list-general-user","list-exclude-user","ipset-exclude-user"}
            .Select(x=>Path.Combine(data,"lists",x+".txt")).ToArray();
        string[] selected=null;
        foreach(var group in new[]{"Discord discord.com discord.gg discordapp.com discordapp.net discord.media","YouTube youtube.com youtu.be googlevideo.com ytimg.com","Steam steampowered.com steamcommunity.com steamstatic.com"}){
            var parts=group.Split(' ');
            var b=new Button{Content=parts[0]};

            var panel=Find<System.Windows.Controls.Primitives.UniformGrid>("Groups");
            panel.Children.Add(b);
            b.Click+=delegate{
                selected=parts.Skip(1).ToArray();
                foreach(Button item in panel.Children)item.ClearValue(Control.BackgroundProperty);
                b.Background=System.Windows.Media.Brushes.DarkSlateGray;
            };
            if(selected==null)b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        foreach(var id in new[]{"Include","Exclude"}){
            Btn(id).Click+=delegate{
                for(int i=0;i<2;i++){
                    var lines=boxes[i].Text.Split('\r','\n').Select(x=>x.Trim()).Except(selected,StringComparer.OrdinalIgnoreCase);
                    if(i==(id=="Include"?0:1))lines=lines.Concat(selected);
                    boxes[i].Text=String.Join(Environment.NewLine,lines.Where(x=>x.Length>0));
                }
            };
        }
        Btn("Sites").Click+=delegate{Run(async delegate{
            for(int i=0;i<3;i++)boxes[i].Text=File.Exists(paths[i])?File.ReadAllText(paths[i]):"";
            Page("Rules");await Task.Yield();
        });};
        Btn("Back").Click+=delegate{Page("Home");};
        Btn("Apply").Click+=delegate{Run(async delegate{
            Page("Home");
            for(int i=0;i<3;i++)File.WriteAllText(paths[i],boxes[i].Text);
            if(Running()!=null)await Start(opt.profile);
            Info("Правила сохранены.");
        });};
        Btn("CancelPick").Click+=delegate{Page("Home");};
        Btn("Choose").Click+=delegate{
            var list=Find<StackPanel>("Choices");
            list.Children.Clear();
            foreach(string name in profile.Items){
                var b=new Button{Content=name};
                b.Click+=delegate{profile.SelectedItem=name;Page("Home");};
                list.Children.Add(b);
            }
            Page("Picker");
        };
    }
    static TaskCompletionSource<bool> answer;
    static async Task<bool> Ask(string title,string detail,string action){
        Find<TextBlock>("TitleText").Text=title;
        Find<TextBlock>("Detail").Text=detail;
        Btn("Yes").Content=action;
        Btn("Yes").Background=new SolidColorBrush(action=="Повторить"?Color.FromRgb(57,233,151):Color.FromRgb(255,76,94));
        answer=new TaskCompletionSource<bool>();
        Find<FrameworkElement>("Answers").Visibility=Visibility.Visible;
        bool result=await answer.Task;
        answer=null;
        Find<FrameworkElement>("Answers").Visibility=Visibility.Collapsed;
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
    static async Task RemoveOld(string dir,string[] approved){
        if(!Old(dir)||!Plain(Path.Combine(dir,"bin")))throw new IOException("Папка изменилась. Выполни поиск ещё раз.");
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
        if(!Old(dir))throw new IOException("Папка изменилась. Повтори поиск.");
        Recycle(dir);
        if(Directory.Exists(dir))throw new IOException("Windows не переместила папку в корзину.");
    }
    static async Task CleanFolder(string dir){
        var approved=new[]{"zapret"}.Concat(driverServices).Where(n=>Owns(n,dir)).ToArray();
        string extra=approved.Length==0?"":"\nСлужбы этой копии для остановки и удаления: "+String.Join(", ",approved)+".";
        bool resume=approved.Any(n=>n!="zapret") && Running()!=null;
        if(resume)extra+="\nДля выгрузки драйвера текущий профиль будет временно остановлен.";
        if(!await Ask("Найдена другая копия Zapret",dir+extra+"\n\nОстановить её и переместить всю папку с настройками в корзину?","В корзину"))return;
        if(resume)Stop();
        while(Directory.Exists(dir)){
            Find<TextBlock>("TitleText").Text="Отключаем старую версию";
            string error=null;
            try{await RemoveOld(dir,approved);break;}
            catch(Exception e){error=e.Message;}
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
    static async Task Setup(bool first){
        Page("Setup");
        Find<TextBlock>("TitleText").Text="Ищем Zapret на компьютере";
        Find<TextBlock>("Detail").Text="Проверяем запущенные процессы и папки установки";
        var bar=Find<ProgressBar>("Progress");
        bar.Value=5;
        try{
            await Task.Delay(1100);
            var folders=await Task.Run(()=>Scan());
            bar.Value=20;
            foreach(string dir in folders)await CleanFolder(dir);
            bar.Value=35;
            string roaming=Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var cache=(from app in new[]{"discord","discordcanary","discordptb"}
                       from sub in new[]{"Cache","Code Cache","GPUCache"}
                       let dir=Path.Combine(roaming,app,sub)
                       where Plain(dir) select dir).ToArray();
            string summary=folders.Any()?"Проверено папок: "+folders.Count()+". В корзине: "+folders.Count(d=>!Directory.Exists(d))+".":"Других папок Zapret не найдено.";
            Info(summary);
            if(cache.Length>0){
                if(await Ask("Очистить кэш Discord?",summary+"\n\nЗакрой Discord. В корзину отправятся только найденные папки Cache, Code Cache и GPUCache ("+cache.Length+").","Очистить")){
                    foreach(string dir in cache)if(Plain(dir))Recycle(dir);
                }
            }else{
                Find<TextBlock>("Detail").Text=summary+"\nКэш Discord не найден.";
                await Task.Delay(1200);
            }
            if(first){
                if(Outside()){
                    Find<TextBlock>("TitleText").Text="Другая копия уже работает";
                    Find<TextBlock>("Detail").Text="Закрой запущенный Zapret для проверки BAT. Затем открой «Старые версии и кэш».";
                    await Task.Delay(2600);
                    throw new Exception(Find<TextBlock>("Detail").Text);
                }
                Find<TextBlock>("TitleText").Text="Подбираем профиль";
                await Compare();
                if(!opt.launch)Stop();
                opt.ready=true;Save();
            }
            bar.Value=100;
        }finally{Page("Home");}
    }
    static bool Outside(){
        return Engines().Any(p=>!String.Equals(EnginePath(p),Path.Combine(data,@"bin\winws2.exe"),StringComparison.OrdinalIgnoreCase));
    }
    static async void Run(Func<Task> action){
        if(busy)return;
        busy=true;Find<FrameworkElement>("Home").IsEnabled=false;
        try{await action();}
        catch(Exception ex){Info(ex.Message);}
        finally{busy=false;Find<FrameworkElement>("Home").IsEnabled=true;}
    }
    static void Toggle(string name,bool value,Action<bool> set){
        var box=Find<CheckBox>(name);box.IsChecked=value;
        box.Click+=delegate{set(box.IsChecked==true);Save();};
    }
    [STAThread] static void Main(string[] args){
        bool first;
        using(var mutex=new System.Threading.Mutex(true,"RazZapret-01",out first)){
            mutexHandle=mutex;
            try{if(!first && !mutex.WaitOne(3000))return;}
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
                if(!Directory.Exists(data))Directory.Move(Extract(Resource("zap")),data);
                profile=Find<ComboBox>("Profile");
                profile.SelectionChanged+=delegate{if(profile.SelectedItem!=null){opt.profile=(string)profile.SelectedItem;Btn("Choose").Content=opt.profile+"   ▾";Save();}};
                Profiles();Status();
                Toggle("AutoStart",opt.launch,x=>opt.launch=x);
                Toggle("AutoUpdate",opt.update,x=>opt.update=x);
                Toggle("AutoTest",opt.test,x=>opt.test=x);
                Toggle("AutoClose",opt.close,x=>opt.close=x);

                win.Closing+=(s,e)=>{e.Cancel=busy&&answer==null&&!allowClose;};
                Find<Button>("CloseBtn").Click+=delegate{win.Close();};
                Find<Button>("StartBtn").Click+=delegate{Run(async delegate{Info("Запускаем "+opt.profile+"…");await Start(opt.profile);Info("Активен "+opt.profile);});};
                Find<Button>("StopBtn").Click+=delegate{Run(async delegate{Stop();Info("Zapret остановлен");await Task.Yield();});};
                Find<Button>("TestBtn").Click+=delegate{Run(Compare);};
                Find<Button>("UpdateBtn").Click+=delegate{Run(()=>Check(false));};
                Editor();
                Btn("Yes").Click+=delegate{if(answer!=null)answer.TrySetResult(true);};
                Btn("No").Click+=delegate{if(answer!=null)answer.TrySetResult(false);};
                Btn("Clean").Click+=delegate{Run(()=>Setup(!opt.ready));};
                Find<Button>("Settings").Click+=delegate{Run(async delegate{
                    var p=Process.Start(new ProcessStartInfo("cmd.exe","/d /c service.bat"){WorkingDirectory=data});
                    await Task.Run(()=>p.WaitForExit());Status();
                });};
                win.ContentRendered+=delegate{Run(async delegate{
                    if(!opt.ready){
                        string error=null;
                        try{await Setup(true);}catch(Exception e){error=e.Message;}
                        if(error!=null){
                            await Check(true,false);
                            Info(error);
                            return;
                        }
                    }
                    Page("Home");
                    await Check(true);
                });};
                new Application().Run(win);
            }catch(Exception ex){
                if(args.Contains("--check"))throw;
                MessageBox.Show(ex.Message,"RazZapret");
            }
        }
    }
}



