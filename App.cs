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
using System.Web.Script.Serialization;
using System.Collections.Generic;
[assembly: AssemblyVersion("0.1.0.0")]
class App {
    static string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"RazZapret");
    static string data = Path.Combine(root,"engine");
    static string file = Path.Combine(root,"settings.json");
    static JavaScriptSerializer json = new JavaScriptSerializer();
    public class Options {
        public string profile="general.bat", version="2.0.0";
        public bool launch=true, update=false, test=true, close=false;
        public DateTime last=DateTime.UtcNow;
    }
    static Options opt=new Options();
    static Window win;
    static ComboBox profile;
    static bool busy;
    static System.Threading.Mutex mutexHandle;
    static T Find<T>(string name) where T:class { return win.FindName(name) as T; }
    static void Info(string s){ Find<TextBlock>("Info").Text=s; }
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
            String.Equals(p.MainModule.FileName,Path.Combine(data,@"bin\winws2.exe"),StringComparison.OrdinalIgnoreCase));
    }
    static void Status(){
        Find<TextBlock>("Status").Text=Running()==null?"○  Остановлен":"●  Zapret работает";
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
        var psi=new ProcessStartInfo("cmd.exe","/d /c \"\""+name+"\"\""){
            WorkingDirectory=data,UseShellExecute=false,CreateNoWindow=true};
        psi.EnvironmentVariables["NO_UPDATE_CHECK"]="1";
        using(var proc=Process.Start(psi)){
            await Task.Run(()=>proc.WaitForExit(10000));
        }
        await Task.Delay(1300);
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
        string best=opt.profile;
        int score=-1;
        var report=new List<string>();
        try{
            foreach(string name in profile.Items.Cast<string>().OrderByDescending(x=>x==opt.profile)){
                Info("Проверка "+name+" · "+(report.Count+1)+" / "+profile.Items.Count);
                try{await Start(name);}catch(Exception e){report.Add(e.Message);continue;}
                int n=(await Task.WhenAll(Probe("https://discord.com/"),Probe("https://www.youtube.com/"),Probe("https://i.ytimg.com/vi/dQw4w9WgXcQ/default.jpg"))).Sum();
                report.Add(name+"  "+n+"/3");
                if(n>score){score=n;best=name;}
            }
            File.WriteAllLines(Path.Combine(root,"results.txt"),report);
            if(score>0) profile.SelectedItem=best;
            opt.last=DateTime.UtcNow;
            Save();
            Info(score>0?best+" · "+score+"/3 HTTPS. Результаты в "+root:"Нет успешных ответов. Сохранён прежний профиль.");
        }finally{Stop();}
        await Start(opt.profile);
    }
    public class Asset {public string name, browser_download_url, digest;}
    public class Release {public string tag_name; public Asset[] assets;}
    class Client:WebClient {
        protected override WebRequest GetWebRequest(Uri uri){
            var req=base.GetWebRequest(uri);req.Timeout=20000;return req;
        }
    }
    static async Task<bool> Update(bool install,bool launcher){
        string repo=launcher?"ramslolx/razzapret":"Flowseal/zapret-discord-youtube";
        using(var web=new Client()){
            web.Headers["User-Agent"]="RazZapret/0.1";
            string raw=await Task.Run(()=>web.DownloadString("https://api.github.com/repos/"+repo+"/releases/latest"));
            var release=json.Deserialize<Release>(raw);
            string version=release.tag_name.TrimStart('v');
            if(new Version(version)<=new Version(launcher?"0.1":opt.version)) return false;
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

    static async Task Check(bool startup){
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
        if(startup&&opt.launch){
            if(opt.test&&(DateTime.UtcNow-opt.last).TotalDays>=7){await Compare();if(messages.Count>0)Info(msg);}
            else if(Running()==null)await Start(opt.profile);
            if(opt.close&&!pending&&messages.Count==0) win.Close();
        }
    }
    static void Edit(){
        var dialog=new Window{Title="Правила Zapret",Owner=win,Width=480,Height=510,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var stack=new StackPanel{Margin=new Thickness(18)};
        dialog.Content=stack;
        var boxes=new List<TextBox>();
        var paths=new List<string>();
        foreach(string name in new[]{"list-general-user","list-exclude-user","ipset-exclude-user"}){
            string path=Path.Combine(data,"lists",name+".txt");
            paths.Add(path);
            stack.Children.Add(new TextBlock{Text=new[]{"Дополнительные домены · по одному в строке","Исключить домены","Исключить IP или подсети"}[boxes.Count]});
            var box=new TextBox{Height=90,AcceptsReturn=true,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Text=File.Exists(path)?File.ReadAllText(path):""};
            boxes.Add(box);stack.Children.Add(box);
        }
        var row=new WrapPanel();
        stack.Children.Add(row);
        foreach(string group in new[]{"Discord discord.com discord.gg discordapp.com discordapp.net discord.media","YouTube youtube.com youtu.be googlevideo.com ytimg.com","Steam steampowered.com steamcommunity.com steamstatic.com"}){
            var parts=group.Split(' ');
            foreach(int index in new[]{0,1}){
                var btn=new Button{Content=(index==0?"+ ":"− ")+parts[0],Padding=new Thickness(5)};
                int target=index;
                btn.Click+=delegate{
                    for(int i=0;i<2;i++){
                        var lines=boxes[i].Text.Split('\r','\n').Except(parts.Skip(1),StringComparer.OrdinalIgnoreCase);
                        if(i==target)lines=lines.Concat(parts.Skip(1));
                        boxes[i].Text=String.Join(Environment.NewLine,lines.Where(x=>x.Length>0));
                    }
                };
                row.Children.Add(btn);
            }
        }
        stack.Children.Add(new TextBlock{Text="Наборы доменов дополняют правила BAT. Применение зависит от профиля.",TextWrapping=TextWrapping.Wrap});
        var save=new Button{Content="Сохранить и применить",Height=34};
        save.Click+=delegate{dialog.DialogResult=true;};
        stack.Children.Add(save);
        if(dialog.ShowDialog()==true)
            for(int i=0;i<3;i++)File.WriteAllText(paths[i],boxes[i].Text);
    }
    static async void Run(Func<Task> action){
        if(busy)return;
        busy=true;win.IsEnabled=false;
        try{await action();}
        catch(Exception ex){Info(ex.Message);}
        finally{busy=false;win.IsEnabled=true;}
    }
    static void Toggle(string name,bool value,Action<bool> set){
        var box=Find<CheckBox>(name);box.IsChecked=value;
        box.Click+=delegate{set(box.IsChecked==true);Save();};
    }
    [STAThread] static void Main(string[] args){
        bool first;
        using(var mutex=new System.Threading.Mutex(true,"RazZapret-01",out first)){
            mutexHandle=mutex;
            if(!first && !mutex.WaitOne(3000))return;
            try{
                ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
                win=(Window)XamlReader.Load(Resource("ui"));
                if(args.Contains("--check")){((FrameworkElement)win.Content).Measure(new Size(560,630));return;}
                Directory.CreateDirectory(root);
                using(var license=Resource("license"))
                using(var destination=File.Create(Path.Combine(root,"Flowseal-LICENSE.txt"))) license.CopyTo(destination);
                if(File.Exists(file))opt=json.Deserialize<Options>(File.ReadAllText(file));
                if(!Directory.Exists(data))Directory.Move(Extract(Resource("zap")),data);
                profile=Find<ComboBox>("Profile");
                profile.SelectionChanged+=delegate{if(profile.SelectedItem!=null){opt.profile=(string)profile.SelectedItem;Save();}};
                Profiles();Status();
                Toggle("AutoStart",opt.launch,x=>opt.launch=x);
                Toggle("AutoUpdate",opt.update,x=>opt.update=x);
                Toggle("AutoTest",opt.test,x=>opt.test=x);
                Toggle("AutoClose",opt.close,x=>opt.close=x);
                win.MouseLeftButtonDown+=delegate{win.DragMove();};
                win.Closing+=(s,e)=>{e.Cancel=busy&&Running()==null;};
                Find<Button>("CloseBtn").Click+=delegate{win.Close();};
                Find<Button>("StartBtn").Click+=delegate{Run(()=>Start(opt.profile));};
                Find<Button>("StopBtn").Click+=delegate{Stop();};
                Find<Button>("TestBtn").Click+=delegate{Run(Compare);};
                Find<Button>("UpdateBtn").Click+=delegate{Run(()=>Check(false));};
                Find<Button>("Sites").Click+=delegate{Run(async delegate{Edit();if(Running()!=null)await Start(opt.profile);});};
                Find<Button>("Settings").Click+=delegate{Run(async delegate{
                    var p=Process.Start(new ProcessStartInfo("cmd.exe","/d /c service.bat"){WorkingDirectory=data});
                    await Task.Run(()=>p.WaitForExit());Status();
                });};
                win.ContentRendered+=delegate{Run(()=>Check(true));};
                new Application().Run(win);
            }catch(Exception ex){
                if(args.Contains("--check"))throw;
                MessageBox.Show(ex.Message,"RazZapret");
            }
        }
    }
}



