using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Obj=System.Collections.Generic.Dictionary<string,object>;

namespace AgentQuota
{
    internal sealed class ClaudeLogin
    {
        public readonly string Mode;
        public string Plan="",Scope;
        public ClaudeLogin(string mode){Mode=mode;}
        internal static bool HasPlan(string mode)
        {
            return ClaudePlan.Personal(mode)||mode=="Team · 用量待核对"||mode=="Enterprise · 用量待核对";
        }
        internal static ClaudeLogin From(Obj status,string mode,CliIdentity.Key key)
        {
            var result=new ClaudeLogin(mode);
            if(!HasPlan(mode))return result;
            result.Plan=ClaudePlan.Name(Data.Get(status,"subscriptionType") as string);
            if(key!=null && TeamProbe.AcceptLogin(status,new ActiveProfile{Org=key.Org,Scope=key.Scope}))
                result.Scope=key.Scope;
            return result;
        }
        internal string Target(string desktop,bool noDesktop)
        {
            if(!String.IsNullOrEmpty(desktop))return desktop;
            return noDesktop && !String.IsNullOrEmpty(Scope) && ClaudePlan.Windows(Plan)?"cli/"+Scope:null;
        }
        // Select a whole snapshot. Never splice windows from different identities,
        // different plans or different observation times into one balance.
        internal Snapshot Choose(Snapshot primary,Snapshot line,string desktop,bool noDesktop,long now)
        {
            string target=Target(desktop,noDesktop);
            bool verified=SameAs(target);
            bool conflict=primary.Plan!=""&&primary.Plan!=Plan;
            if(verified && conflict && primary.Source.Contains("上次读数"))primary=ClaudePlan.Empty(Plan);
            if(verified && ClaudePlan.Personal(Plan) && line!=null && line.Plan==Plan &&
               (primary.Plan==""||primary.Plan==Plan) && line.Source=="Claude Code 状态行" &&
               line.Items.Count>0 && !line.Stale(now) && line.Seen<=now+30 &&
               (primary.Items.Count==0||primary.Failed||primary.Seen<line.Seen) &&
               line.Items.Any(x=>x.Left.HasValue&&!x.Expired(now)))
            {
                var result=new Snapshot{Plan=Plan,Source=line.Source,Seen=line.Seen};
                foreach(var item in line.Items)
                    if(item.Label==TeamUsage.Session||item.Label==TeamUsage.Week)
                        result.Items.Add(new Limit{Label=item.Label,Group=TeamUsage.Group,Left=item.Left,Reset=item.Reset});
                if(result.Items.Count>0)return result;
            }
            if(primary.Items.Count==0 && primary.Plan=="")
            {
                if(noDesktop && (Mode=="API Key" || Mode=="Console"))
                    return Snapshot.Info(Mode,"API 计费不提供订阅额度，可在设置隐藏");
                if(noDesktop && Mode=="Free")return ClaudePlan.Empty("Free");
                if(Plan!="" && (noDesktop||verified))
                {
                    var hint=Snapshot.Info("等待用量","打开 Usage 或启用 Claude 后台同步");
                    hint.Plan=Plan;
                    if(noDesktop)hint.Source="可开启 Claude 后台同步，或运行 /usage";
                    return hint;
                }
            }
            return primary;
        }
        internal bool SameAs(string target)
        {
            return !String.IsNullOrEmpty(Scope)&&(target==Scope || target=="cli/"+Scope);
        }
    }

    internal sealed partial class Readers : IDisposable
    {
        readonly object sync=new object();
        bool disposed;
        readonly List<Process> running=new List<Process>();
        public void Dispose()
        {
            lock(sync)
            {
                disposed=true;
                foreach(var p in running) Stop(p);
            }
        }
        static void Stop(Process proc)
        {
            try { if(!proc.HasExited) proc.Kill(); } catch(Exception) {}
        }
        // Respect an explicit, absolute local executable. Never invoke a .cmd or
        // PowerShell shim. PATH is used only to locate known installation layouts.
        static bool Local(string value)
        {
            if(String.IsNullOrWhiteSpace(value)||value.Length>1024||value.Length<3||
                !Char.IsLetter(value[0])||value[1]!=':'||(value[2]!='\\'&&value[2]!='/')||
                value.IndexOfAny(Path.GetInvalidPathChars())>=0||value.IndexOf(':',2)>=0)return false;
            try
            {
                var info=new DriveInfo(value.Substring(0,1));
                return info.DriveType==DriveType.Fixed;
            }
            catch(Exception){return false;}
        }
        static string Native(string folder,string name)
        {
            if(!Local(folder))return null;
            try
            {
                var full=Path.GetFullPath(Path.Combine(folder,name));
                if(!File.Exists(full)||(File.GetAttributes(full)&FileAttributes.ReparsePoint)!=0)return null;
                return full;
            }
            catch(Exception){return null;}
        }
        internal static string LocateCodex(string home,string roaming,string programFiles,string configured,string prefix,string search)
        {
            if(!String.IsNullOrWhiteSpace(configured))
            {
                if(!Local(configured))return null;
                try
                {
                    if(!String.Equals(Path.GetFileName(configured),"codex.exe",StringComparison.OrdinalIgnoreCase))return null;
                    return Native(Path.GetDirectoryName(configured),"codex.exe");
                }
                catch(Exception){return null;}
            }
            string direct=Native(home,@".local\bin\codex.exe")??Native(home,@".codex\bin\codex.exe");
            if(direct!=null)return direct;
            const string vendor=@"node_modules\@openai\codex\node_modules\@openai\codex-win32-x64\vendor\x86_64-pc-windows-msvc\";
            var folders=new[]{prefix,Path.Combine(roaming,"npm"),Path.Combine(programFiles,"nodejs")}
                .Concat((search??"").Split(';').Where(s=>!String.IsNullOrWhiteSpace(s)).Select(s=>s.Trim().Trim('"')))
                .Where(Local).Distinct(StringComparer.OrdinalIgnoreCase);
            foreach(var folder in folders)
            {
                try
                {
                    if(String.Equals(Path.GetFullPath(folder).TrimEnd('\\'),Path.GetFullPath(Environment.CurrentDirectory).TrimEnd('\\'),StringComparison.OrdinalIgnoreCase))continue;
                    if(Native(folder,"codex.cmd")==null)continue;
                    var file=Native(folder,vendor+@"bin\codex.exe")??Native(folder,vendor+@"codex\codex.exe");
                    if(file!=null)return file;
                }
                catch(Exception){}
            }
            string apps=Path.Combine(programFiles,"WindowsApps")+@"\";
            foreach(var folder in folders)
            {
                try
                {
                    string full=Path.GetFullPath(folder);
                    if(full.StartsWith(apps,StringComparison.OrdinalIgnoreCase) &&
                        System.Text.RegularExpressions.Regex.IsMatch(full.Substring(apps.Length),
                        @"^OpenAI\.Codex_[\d.]+_x64__[A-Za-z0-9]+\\app\\resources\\?$",System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                    {
                        var file=Native(full,"codex.exe");
                        if(file!=null)return file;
                    }
                }
                catch(Exception){}
            }
            return null;
        }
        static string Locate(bool codex)
        {
            string root=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string roaming=Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if(!codex)
                return new[]{Path.Combine(root,@".local\bin\claude.exe"),
                    Path.Combine(root,@".claude\local\claude.exe")}.FirstOrDefault(File.Exists);
            return LocateCodex(root,roaming,Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetEnvironmentVariable("AGENTQUOTA_CODEX_EXE"),Environment.GetEnvironmentVariable("NPM_CONFIG_PREFIX"),
                Environment.GetEnvironmentVariable("PATH"));
        }
        // Call only known native executables. No shell, model turn, login or reset operation.
        T Execute<T>(string path,string args,Func<Process,T> read,bool teamQuery=false)
        {
            var psi=new ProcessStartInfo(path,args) {
                UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Path.GetTempPath(),
                StandardOutputEncoding=new UTF8Encoding(false),
                RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true
            };
            psi.EnvironmentVariables["DISABLE_AUTOUPDATER"]="1";
            psi.EnvironmentVariables["DISABLE_TELEMETRY"]="1";
            psi.EnvironmentVariables["DISABLE_ERROR_REPORTING"]="1";
            if(teamQuery)TeamProbe.Prepare(psi);
            var proc=new Process { StartInfo=psi };
            using(proc)
            {
                lock(sync)
                {
                    if (disposed) throw new OperationCanceledException();
                    proc.Start(); running.Add(proc);
                }
                using (var watchdog=new Timer(x=>Stop(proc),null,16000,Timeout.Infinite))
                try
                {
                    proc.ErrorDataReceived+=(s,e)=>{};
                    proc.BeginErrorReadLine();
                    return read(proc);
                }
                finally
                {
                    try {proc.StandardInput.Close();} catch(Exception) {}
                    try {if (!proc.WaitForExit(1800)) { Stop(proc);proc.WaitForExit(1200); }} catch(Exception){}
                    lock(sync) running.Remove(proc);
                }
            }
        }
        static void Write(Process p,string line)
        {
            byte[] bytes=Encoding.UTF8.GetBytes(line+"\n");
            Stream stdin=p.StandardInput.BaseStream;
            stdin.Write(bytes,0,bytes.Length);
            stdin.Flush();
        }
        static Obj Receive(Process p,int id)
        {
            for(int i=0;i<128;i++)
            {
                var raw=p.StandardOutput.ReadLine();
                if(raw==null || raw.Length>1048576) throw new IOException();
                var data=Data.Parse(raw);
                if(data.ContainsKey("method") && data.ContainsKey("id")) throw new InvalidDataException();
                if(Data.Number(data,"id")!=id) continue;
                if(data.ContainsKey("error") || Data.Child(data,"result")==null) throw new IOException();
                return Data.Child(data,"result");
            }
            throw new InvalidDataException();
        }
        public Snapshot ReadCodex()
        {
            try
            {
                var path=Locate(true);
                if(path==null) return Snapshot.Info("未定位 CLI","检查 Codex 路径");
                return Execute(path,"app-server --listen stdio:// -c analytics.enabled=false",p=>{
                    Write(p,@"{""id"":1,""method"":""initialize"",""params"":{""clientInfo"":{""name"":""agent_quota"",""title"":""Agent Quota"",""version"":""7.1.0""}}}");
                    Receive(p,1);
                    Write(p,@"{""method"":""initialized"",""params"":{}}");
                    Write(p,@"{""id"":2,""method"":""account/rateLimits/read""}");
                    return Data.Codex(Receive(p,2), Data.Now());
                });
            }
            catch (Exception) {return Snapshot.Info("额度读取失败","请检查网络或 CLI 登录",true);}
        }
        public string ReadClaudeMode(){return ReadClaudeLogin().Mode;}
        public ClaudeLogin ReadClaudeLogin()
        {
            try
            {
                var path=Locate(false);
                if(path==null)return new ClaudeLogin("未定位 CLI");
                return Execute(path,"auth status --json",p=>{
                    p.StandardInput.Close();
                    var raw=p.StandardOutput.ReadToEnd();
                    if(raw.Length>65536)return new ClaudeLogin("登录状态未知");
                    var status=Data.Parse(raw);
                    var mode=Data.ClaudeMode(status);
                    return ClaudeLogin.From(status,mode,ClaudeLogin.HasPlan(mode)?CliIdentity.Current():null);
                });
            }
            catch(Exception){return new ClaudeLogin("登录状态未知");}
        }
        public static Snapshot ShowClaude(string mode,Exchange link)
        {
            if (mode=="API Key" || mode=="Console")
                return Snapshot.Info(mode,"仅限独立命令行，桌面订阅单独识别。");
            if (mode=="Team · 用量待核对" || mode=="Enterprise · 用量待核对")
                return Snapshot.Info(mode,"命令行的组织用量请在对应工作区或 /usage 核对");
            if (mode=="Free")return ClaudePlan.Empty(mode);
            if (ClaudePlan.Personal(mode))
            {
                try
                {
                    var sample=link==null?null:link.Read();
                    if(sample!=null)
                    {
                        sample.Plan=mode;
                        foreach(var v in sample.Items)if(v.Label=="7 天")v.Label=TeamUsage.Week;
                        return sample;
                    }
                }
                catch(Exception){}
                return Snapshot.Info(mode+" · 已登录","可查看 /usage 或接入状态行");
            }
            if (mode!="subscription")
                return Snapshot.Info(mode,"未确认命令行登录。桌面端请查看对应工作区。");
            if (link==null) return Snapshot.Info("快照通道不可用","用 /usage 核对");
            try { return link.Read() ?? Snapshot.Info("等候订阅快照","需状态行接入并收到响应"); }
            catch(Exception) { return Snapshot.Info("等候订阅快照","用 /usage 核对"); }
        }
    }
}
