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
[assembly: AssemblyVersion("0.1.4.0")]
class App {
    static string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"RazZapret");
    static string data = Path.Combine(root,"engine");
    static string file = Path.Combine(root,"settings.json");
    static JavaScriptSerializer json = new JavaScriptSerializer();
    public class Options {
        public string profile="general.bat", version="2.0.0";
        public bool ready=false, shortcutAsked=false;
        public bool launch=true, update=false, test=true, close=false;
        public DateTime last=DateTime.UtcNow;
    }
    static Options opt=new Options();
    static Window win;
    static ComboBox profile;
    static bool busy;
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
    static string BackgroundProfile(string source){
        // START /MIN creates a separate console for every profile. /B shares the hidden host.
        var launch=new System.Text.RegularExpressions.Regex(
            @"(?im)^[ \t]*start[ \t]+""[^""\r\n]*""[ \t]+/min[ \t]+(?=""%BIN%winws2?\.exe"")");
        if(launch.Matches(source).Count!=1)
            throw new InvalidDataException("Неизвестный формат запуска BAT. Проверь обновления RazZapret.");
        return launch.Replace(source,"start \"\" /b ");
    }
    static async Task RunProfile(string script){
        string temp=Path.Combine(data,"rz-"+Guid.NewGuid().ToString("N")+".cmd");
        try{
            File.WriteAllText(temp,script,new System.Text.UTF8Encoding(false));
            var psi=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"cmd.exe"),
                "/d /q /c "+Path.GetFileName(temp)){
                WorkingDirectory=data,UseShellExecute=false,CreateNoWindow=true,
                WindowStyle=ProcessWindowStyle.Hidden};
            psi.EnvironmentVariables["NO_UPDATE_CHECK"]="1";
            using(var proc=Process.Start(psi)){
                if(!await Task.Run(()=>proc.WaitForExit(15000))){
                    if(!proc.HasExited)proc.Kill();
                    proc.WaitForExit();
                    throw new TimeoutException("Запуск BAT занял слишком много времени. Проверь службы Zapret.");
                }
                if(proc.ExitCode!=0)throw new IOException("Ошибка запуска BAT, код "+proc.ExitCode+".");
            }
        }finally{File.Delete(temp);}
    }
    static async Task Start(string name){
        if(!Directory.GetFiles(data,"general*.bat").Contains(Path.Combine(data,name)) ||
           name.IndexOfAny("&|<>^%!\"".ToCharArray())>=0) throw new Exception("Проверьте выбранный BAT");
        string script=BackgroundProfile(File.ReadAllText(Path.Combine(data,name)));
        if(Outside())throw new Exception("Уже работает другая копия Zapret. Открой «Старые версии и кэш».");
        Stop();
        await RunProfile(script);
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
                Progress(45+50.0*report.Count/profile.Items.Count);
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
        bool active=Running()!=null;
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
        }catch(Exception e){failure=e;}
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
    static bool updateAvailable;
    static async Task<bool> Update(bool install,bool launcher){
        string repo=launcher?"ramslolx/razzapret":"Flowseal/zapret-discord-youtube";
        using(var web=new Client()){
            web.Headers["User-Agent"]="RazZapret/0.1.4";
            string raw=await Task.Run(()=>web.DownloadString("https://api.github.com/repos/"+repo+"/releases/latest"));
            var release=json.Deserialize<Release>(raw);
            string version=release.tag_name.TrimStart('v');
            if(new Version(version)<=new Version(launcher?"0.1.4":opt.version)) return false;
            if(!install)return true;
            Btn("UpdateBtn").Content="Обновляем…";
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
            string next=await Task.Run(()=>Extract(new MemoryStream(bytes)));
            await ReplaceEngine(next,version);
            return false;
        }
    }

    static async Task Check(bool startup,bool allowLaunch=true){
        bool install=startup?opt.update:updateAvailable;
        Btn("UpdateBtn").Content="Проверяем…";
        bool pending=false;
        var messages=new List<string>();
        foreach(bool launcher in new[]{false,true}){
            string title=launcher?"RazZapret":"Zapret";
            Info("Проверяем "+title+"…");
            try{
                if(await Update(install,launcher)){pending=true;messages.Add(title+" — доступно обновление");}
            }catch(WebException e){
                var r=e.Response as HttpWebResponse;
                if(!launcher||r==null||r.StatusCode!=HttpStatusCode.NotFound)messages.Add(title+" — нет связи с GitHub");
            }catch(Exception e){messages.Add(title+" — "+e.Message);}
        }
        updateAvailable=pending;
        Btn("UpdateBtn").Content=pending?"Установить обновления":"Проверить обновления";
        string msg=messages.Count==0?"Установлены актуальные версии":String.Join("\n",messages);
        Info(msg);
        if(startup&&opt.launch&&allowLaunch){
            if(opt.test&&(DateTime.UtcNow-opt.last).TotalDays>=7){await Compare();if(messages.Count>0)Info(msg);}
            else if(Running()==null)await Start(opt.profile);
            if(!pending&&messages.Count==0)ScheduleClose();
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
        foreach(var id in new[]{"Setup","Home","Rules","Picker"})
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
        Pulse(Find<FrameworkElement>("Halo"),.62,1);
    }
    static Button Btn(string id){return Find<Button>(id);}
    static readonly string[] ruleFiles={"list-general-user.txt","list-exclude-user.txt","ipset-exclude-user.txt"};
    static readonly string[] samples={"domain.example.abc","domain.example.abc","203.0.113.113/32"};
    static readonly string[][] sets={
        new[]{"Discord","discord.com","discord.gg","discordapp.com","discordapp.net","discord.media"},
        new[]{"YouTube","youtube.com","youtu.be","googlevideo.com","ytimg.com"},
        new[]{"Steam","steampowered.com","steamcommunity.com","steamstatic.com"}
    };
    static readonly string[] modes={"Авто","Через Zapret","В обход"};
    static readonly List<string>[] rules=ruleFiles.Select(x=>new List<string>()).ToArray();
    static readonly List<string>[] notes=ruleFiles.Select(x=>new List<string>()).ToArray();
    static string RulePath(int index){return Path.Combine(data,"lists",ruleFiles[index]);}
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
        Find<TextBlock>("RuleHelp").Text="«Авто» использует правила текущего BAT. IP можно добавить в обход.";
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
    static void Assign(IEnumerable<string> hosts,int target){
        foreach(string host in hosts){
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
                remove.Click+=delegate{rules[index].Remove(item);DrawRules();};
                DockPanel.SetDock(remove,Dock.Right);
                row.Children.Add(remove);
                var mode=Label(index==0?"Через Zapret":"В обход");
                mode.Foreground=Paint(index==0?"#52E4A1":"#FF919B");
                DockPanel.SetDock(mode,Dock.Right);
                row.Children.Add(mode);
                row.Children.Add(Label(item));
                custom.Children.Add(row);
            }
        }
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
            help.Text="Введи ссылку или домен, например example.org. Для IP выбери «В обход Zapret».";
            address.Focus();
            return;
        }
        Assign(new[]{host},target);
        address.Clear();
        DrawRules();
        help.Text=host+" · "+modes[Math.Min(2,target+1)]+". Нажми «Сохранить правила».";
    }
    static void Editor(){
        var address=Find<TextBox>("Address");
        address.TextChanged+=delegate{Find<TextBlock>("Hint").Visibility=address.Text.Length==0?Visibility.Visible:Visibility.Collapsed;};
        address.KeyDown+=(s,e)=>{if(e.Key==System.Windows.Input.Key.Enter){AddSite(0);e.Handled=true;}};
        Btn("Include").Click+=delegate{AddSite(0);};
        Btn("Exclude").Click+=delegate{AddSite(1);};
        Btn("Sites").Click+=delegate{
            try{LoadRules();Page("Rules");}catch(Exception e){Info(e.Message);}
        };
        Btn("Back").Click+=delegate{Page("Home");};
        Btn("Apply").Click+=delegate{
            if(!String.IsNullOrWhiteSpace(address.Text)){
                Find<TextBlock>("RuleHelp").Text="Сначала выбери «Через Zapret» или «В обход Zapret» для введённого адреса.";
                return;
            }
            Run(async delegate{
                Page("Home");
                SaveRules();
                if(Running()!=null)await Start(opt.profile);
                Info("Правила сохранены.");
            });
        };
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
    static async Task ClearCache(string[] cache,string summary){
        if(cache.Length==0){
            Info(summary+"\nКэш Discord не найден.");
            await Task.Delay(1500);
            return;
        }
        if(!await Ask("Очистить кэш Discord?",summary+
            "\nЗакрой Discord через значок в трее. Переместим в корзину только Cache, Code Cache и GPUCache. Найдено папок: "+cache.Length+".","Очистить"))return;
        var pending=cache.ToList();
        do{
            Find<TextBlock>("TitleText").Text="Очищаем кэш Discord";
            foreach(var dir in pending.ToArray()){
                Info(Path.GetFileName(Path.GetDirectoryName(dir))+"  ·  "+Path.GetFileName(dir));
                await Task.Delay(140);
                if(RecycleCache(dir))pending.Remove(dir);
            }
            if(pending.Count==0){Info("Кэш Discord очищен.");await Task.Delay(900);return;}
        }while(await Ask("Кэш пока занят",
            "Закрой Discord полностью через значок в трее и нажми «Повторить». Можно пропустить и продолжить настройку.\n"+
            String.Join(", ",pending.Select(p=>Path.GetFileName(Path.GetDirectoryName(p))+" / "+Path.GetFileName(p))),"Повторить"));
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
            catch(Exception e){result=e.Message;}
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
        if(keepOpen||busy||!opt.close||Running()==null){
            Stay();
            Status();
            return;
        }
        if(--remaining==0){
            closeTimer.Stop();
            win.Close();
            return;
        }
        Btn("Stay").Content="Окно закроется через "+remaining+" с   ·   Оставить открытым";
    }
    static void ScheduleClose(){
        if(keepOpen||!opt.close)return;
        remaining=8;
        Btn("Stay").Content="Окно закроется через 8 с   ·   Оставить открытым";
        Btn("Stay").Visibility=Visibility.Visible;
        closeTimer.Start();
    }
    static void StartupControls(){
        closeTimer.Tick+=CloseTick;
        Btn("Stay").Click+=delegate{Stay();};
        win.PreviewMouseDown+=delegate{Stay();};
        win.PreviewKeyDown+=delegate{Stay();};
        win.Closed+=delegate{closeTimer.Stop();};
        Btn("Shortcut").Click+=delegate{
            try{Info(DesktopShortcut());}
            catch(Exception e){Info(e.Message);}
        };
    }
    static async Task Setup(bool first){
        Page("Setup");
        Progress(2);
        if(!first)Find<FrameworkElement>("Prompt").Opacity=0;
        try{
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
            Progress(35);
            Find<TextBlock>("Step").Text=first?"02   /   03     •     ОЧИСТКА":"02   /   02     •     ОЧИСТКА";
            string roaming=Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var cache=(from app in new[]{"discord","discordcanary","discordptb"}
                       from sub in new[]{"Cache","Code Cache","GPUCache"}
                       let dir=Path.Combine(roaming,app,sub)
                       where Plain(dir) select dir).ToArray();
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
                await Prompt("03   /   03     •     ПОДКЛЮЧЕНИЕ","Подбираем профиль","Проверяем доступ к Discord и YouTube. Это может занять несколько минут.");
                await Task.Delay(1700);
                await Compare();
                if(!opt.launch)Stop();
                opt.ready=true;Save();
            }
            Progress(100);
            await Prompt("ГОТОВО",first?"Профиль выбран":"Проверка завершена",first?opt.profile:Find<TextBlock>("Info").Text);
            await Task.Delay(1750);
            Find<FrameworkElement>("Setup").BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(1,0,TimeSpan.FromMilliseconds(430)));
            await Task.Delay(450);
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

                win.Closing+=(s,e)=>{e.Cancel=busy&&answer==null;};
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
                StartupControls();
                keepOpen=!opt.ready||!opt.shortcutAsked;
                if(opt.ready&&opt.shortcutAsked)Find<FrameworkElement>("Setup").Visibility=Visibility.Collapsed;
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
                    else{
                        if(!opt.shortcutAsked){
                            Page("Setup");
                            try{await OfferShortcut();}
                            finally{Page("Home");}
                        }else Page("Home");
                    }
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



