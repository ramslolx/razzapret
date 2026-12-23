using System;
using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

static class ExeFilter {
    [DllImport("iphlpapi.dll")]
    static extern uint GetExtendedTcpTable(IntPtr table,ref int length,bool sort,int family,int type,int reserved);
    [DllImport("iphlpapi.dll")]
    static extern uint GetExtendedUdpTable(IntPtr table,ref int length,bool sort,int family,int type,int reserved);

    static uint Read(bool tcp,IntPtr buffer,ref int size,int family){
        return tcp?GetExtendedTcpTable(buffer,ref size,false,family,5,0):
                   GetExtendedUdpTable(buffer,ref size,false,family,1,0);
    }
    static int Port(byte[] row,int offset){
        return row[offset]*256+row[offset+1];
    }
    static string Address(byte[] row,int offset,int width){
        return BitConverter.ToString(row,offset,width).Replace("-","");
    }
    // UDP ownership is local to the socket. Shared or ambiguous endpoints pass unchanged.
    public static bool Allowed(string request,HashSet<string> allowed){
        string[] fields=request.Split(' ');
        int local,remote;
        if(fields.Length!=5||!int.TryParse(fields[2],out local)||!int.TryParse(fields[4],out remote))return false;
        bool tcp=fields[0]=="T";
        if(!tcp&&fields[0]!="U")return false;
        bool v6=fields[1].Length==32;
        int family=v6?23:2,width=v6?16:4;
        int size=0;
        if(Read(tcp,IntPtr.Zero,ref size,family)!=122||size<4||size>67108864)return false;
        int stride=tcp?(v6?56:24):(v6?28:12);
        int start=tcp&&!v6?4:0,port=v6?20:start+4;
        int owner=0;
        IntPtr buffer=Marshal.AllocHGlobal(size);
        try{
            if(Read(tcp,buffer,ref size,family)!=0)return false;
            int count=Marshal.ReadInt32(buffer);
            if(count>(size-4)/stride)return false;
            var row=new byte[stride];
            for(int i=0;i<count;i++){
                Marshal.Copy(IntPtr.Add(buffer,4+i*stride),row,0,stride);
                if(Port(row,port)!=local)continue;
                string addr=Address(row,start,width);
                if(addr!=fields[1]&&(tcp||addr.Trim('0').Length!=0))continue;
                if(tcp&&(Port(row,v6?44:16)!=remote||Address(row,v6?24:12,width)!=fields[3]))continue;
                int pid=BitConverter.ToInt32(row,stride-4);
                if(pid<=0||owner!=0&&pid!=owner)return false;
                owner=pid;
            }
        }finally{Marshal.FreeHGlobal(buffer);}
        if(owner==0)return false;
        try{
            using(var process=Process.GetProcessById(owner))
                return allowed.Contains(process.MainModule.FileName);
        }catch(ArgumentException){return false;}
        catch(InvalidOperationException){return false;}
        catch(System.ComponentModel.Win32Exception){return false;}
    }
    public static string Prepare(string script,string luaPath){
        var names=new HashSet<string>();
        script=script.Replace("%YoutubeWSOptions%","").Replace("%YoutubeWSProfile%","");
        script=Regex.Replace(script,@"--lua-desync=(\w+)",match=>{
            names.Add(match.Groups[1].Value);
            return "--lua-desync=rz_"+match.Groups[1].Value;
        });
        if(names.Count==0||!script.Contains("winws2.exe")||script.Contains("--dpi-desync"))
            throw new InvalidDataException("Профиль не поддерживает выбор по EXE.");
        string source;
        using(var reader=new StreamReader(typeof(ExeFilter).Assembly.GetManifestResourceStream("owner.lua")))
            source=reader.ReadToEnd();
        File.WriteAllText(luaPath,source+"\n"+String.Join("\n",names.Select(n=>"rz_wrap('"+n+"')")),new System.Text.UTF8Encoding(false));
        int pos=script.LastIndexOf("--lua-init=",StringComparison.Ordinal);
        int end=script.IndexOf('\n',Math.Max(0,pos));
        if(pos<0||end<0||!script.Substring(pos,end-pos).TrimEnd().EndsWith("^"))
            throw new InvalidDataException("Неподдерживаемая инициализация Lua.");
        return script.Insert(end+1,"--lua-init=@\"%LUA%rz-owner.lua\" ^\r\n");
    }
    public static async Task Serve(StreamReader reader,StreamWriter writer,HashSet<string> paths){
        using(reader)using(writer){
            writer.NewLine="\n";
            string line;
            while((line=await reader.ReadLineAsync().ConfigureAwait(false))!=null){
                if(!line.StartsWith("RZ_OWNER "))continue;
                bool ok=Allowed(line.Substring(9),paths);
                writer.WriteLine(ok?"1":"0");
                writer.Flush();
            }
        }
    }
}
