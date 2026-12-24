using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
using Obj=System.Collections.Generic.Dictionary<string,object>;

namespace AgentQuota
{
    // Only the two identity fields of Claude Code's non-secret account metadata
    // are deserialized. No credential files, browser sessions or user prompts.
    [DataContract]
    internal sealed class CliIdentity
    {
        [DataMember(Name="oauthAccount")] internal Identifiers Account {get;set;}
        [DataContract]
        internal sealed class Identifiers
        {
            [DataMember(Name="accountUuid")] internal string User {get;set;}
            [DataMember(Name="organizationUuid")] internal string Org {get;set;}
        }
        internal static string ScopeFrom(Stream json)
        {
            var profile=(CliIdentity)new DataContractJsonSerializer(typeof(CliIdentity)).ReadObject(json);
            if(profile==null || profile.Account==null)return null;
            var active=ActiveProfile.FromSettings(new Obj {
                {"lastActiveOrgUuid",profile.Account.Org},{"lastKnownAccountUuid",profile.Account.User}
            },"");
            return active==null?null:active.Scope;
        }
        internal static bool Matches(string expected)
        {
            try
            {
                if(String.IsNullOrWhiteSpace(expected))return false;
                var home=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if(String.IsNullOrEmpty(home)||!Path.IsPathRooted(home)||home.StartsWith(@"\\"))return false;
                var file=Path.Combine(home,".claude.json");
                if(File.Exists(Path.Combine(home,".claude",".claude.json")) ||
                    (File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)return false;
                using(var s=File.Open(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                    return s.Length>2 && s.Length<=8388608 && ScopeFrom(s)==expected;
            }
            catch(Exception){return false;}
        }
    }

    // Ask Windows to validate the signed file locally. No trust prompts or downloads.
    internal static class ClaudeBinary
    {
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct FileInfo
        {
            public uint Size;
            [MarshalAs(UnmanagedType.LPWStr)]public string Path;
            public IntPtr Handle,Subject;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct TrustInfo
        {
            public uint Size;
            public IntPtr Policy,Sip;
            public uint Ui,Revocation,Choice;
            public IntPtr File;
            public uint Action;
            public IntPtr Data,Url;
            public uint Flags,Context;
            public IntPtr Settings;
        }
        [DllImport("wintrust.dll",ExactSpelling=true)]
        static extern int WinVerifyTrust(IntPtr window,ref Guid action,ref TrustInfo info);
        internal static bool Signed(string path)
        {
            try
            {
                if(String.IsNullOrEmpty(path)||!Path.IsPathRooted(path)||path.StartsWith(@"\\")||
                    (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)return false;
                var id=new Guid("00aac56b-cd44-11d0-8cc2-00c04fc295ee");
                var file=new FileInfo{Path=path,Size=(uint)Marshal.SizeOf(typeof(FileInfo))};
                IntPtr mem=Marshal.AllocHGlobal((int)file.Size);
                try
                {
                    Marshal.StructureToPtr(file,mem,false);
                    try
                    {
                        var check=new TrustInfo{File=mem,Size=(uint)Marshal.SizeOf(typeof(TrustInfo)),
                            Ui=2,Choice=1,Flags=0x1000}; // WTD_UI_NONE, WTD_CHOICE_FILE, cache-only retrieval
                        if(WinVerifyTrust(new IntPtr(-1),ref id,ref check)!=0)return false;
                    }
                    finally{Marshal.DestroyStructure(mem,typeof(FileInfo));}
                }
                finally{Marshal.FreeHGlobal(mem);}
                using(var signer=X509Certificate.CreateFromSignedFile(path))
                using(var cert=new X509Certificate2(signer))
                    return cert.GetNameInfo(X509NameType.SimpleName,false)=="Anthropic, PBC";
            }
            catch(Exception){return false;}
        }
    }

    internal static class TeamProbe
    {
        internal const string Source="Claude Code · 同账号 Team";
        internal const string Args="-p --safe-mode --restricted --strict-mcp-config --no-chrome --no-session-persistence --tools \"\" --input-format stream-json --output-format stream-json --verbose";
        // A single SDK control frame. No user turn, no inference and no interactive fallback.
        internal const string Request=@"{""type"":""control_request"",""request_id"":""widget-usage"",""request"":{""subtype"":""get_usage"",""skip_behaviors"":true}}";
        internal static void Prepare(ProcessStartInfo child)
        {
            var env=child.EnvironmentVariables;
            foreach(string name in new[]{"ANTHROPIC_API_KEY","ANTHROPIC_AUTH_TOKEN","CLAUDE_CODE_OAUTH_TOKEN",
                    "CLAUDE_CODE_OAUTH_TOKEN_FILE_DESCRIPTOR","CLAUDE_CODE_API_KEY_FILE_DESCRIPTOR",
                    "CLAUDECODE","NODE_OPTIONS","BUN_OPTIONS"})env.Remove(name);
            // Never route a subscription probe through an alternate endpoint, profile or cloud provider.
            foreach(string name in new[]{"ANTHROPIC_BASE_URL","CLAUDE_CONFIG_DIR","CLAUDE_CODE_USE_BEDROCK",
                    "CLAUDE_CODE_USE_VERTEX","CLAUDE_CODE_USE_FOUNDRY","CLAUDE_CODE_USE_GATEWAY",
                    "CLAUDE_CODE_SIMPLE","CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC"})
                if(!String.IsNullOrEmpty(env[name]))throw new NotSupportedException();
        }
        internal static bool AcceptLogin(Obj status,ActiveProfile profile)
        {
            Guid org;
            return profile!=null && Object.Equals(Data.Get(status,"loggedIn"),true) &&
                Object.Equals(Data.Get(status,"authMethod"),"claude.ai") &&
                Object.Equals(Data.Get(status,"apiProvider"),"firstParty") &&
                Object.Equals(Data.Get(status,"subscriptionType"),"team") &&
                Data.Get(status,"apiKeySource")==null &&
                Guid.TryParseExact(Data.Get(status,"orgId") as string,"D",out org) && org.ToString("D")==profile.Org;
        }
        static string Model(string name)
        {
            if(TeamUsage.In(name,"Fable","Claude Fable"))return TeamUsage.Fable;
            if(TeamUsage.In(name,"Sonnet","Claude Sonnet"))return TeamUsage.Sonnet;
            if(TeamUsage.In(name,"Opus","Claude Opus"))return TeamUsage.Opus;
            return null;
        }
        static long? When(Obj entry,long now,bool session)
        {
            long? value=Data.Epoch(entry,"resets_at");
            string iso=Data.Get(entry,"resets_at") as string;
            if(iso!=null)
            {
                DateTimeOffset stamp;
                if(iso.Length>45||!Regex.IsMatch(iso,@"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(?:\.\d{1,7})?(?:Z|[+-]\d\d:\d\d)$")||
                    !DateTimeOffset.TryParse(iso,CultureInfo.InvariantCulture,DateTimeStyles.None,out stamp))return null;
                value=stamp.ToUnixTimeSeconds();
            }
            if(!value.HasValue || value<now-604800 || value>now+(session?6*3600:7*86400+3720))return null;
            return value;
        }
        static void Add(Snapshot dest,Obj entry,string label,string percent)
        {
            if(label==null || entry==null)return;
            var used=Data.Number(entry,percent);
            if(!used.HasValue||used<0||used>100)return;
            long? reset=When(entry,dest.Seen,label==TeamUsage.Session);
            if(!reset.HasValue&&Data.Get(entry,"resets_at")!=null)return;
            if(dest.Items.Any(w=>w.Label==label))throw new InvalidDataException();
            dest.Items.Add(new Limit{Group=TeamUsage.Group,Label=label,Left=100-used.Value,Reset=reset});
        }
        internal static Snapshot Error(string reason)
        {
            return Snapshot.Info(reason,Source,true);
        }
        internal static Snapshot Decode(Obj frame,long now)
        {
            var response=Data.Child(frame,"response");
            if(!Object.Equals(Data.Get(frame,"type"),"control_response") ||
               !Object.Equals(Data.Get(response,"request_id"),"widget-usage"))return null;
            if(!Object.Equals(Data.Get(response,"subtype"),"success"))return Error("CLI 暂不支持用量查询");
            var body=Data.Child(response,"response");
            if(!Object.Equals(Data.Get(body,"subscription_type"),"team"))return Error("未确认 Team 登录");
            var limits=Data.Child(body,"rate_limits");
            if(!Object.Equals(Data.Get(body,"rate_limits_available"),true)||limits==null)
                return Error("CLI 未返回额度");
            var result=new Snapshot{Seen=now,Source=Source};
            try
            {
                var rows=Data.Get(limits,"limits") as object[];
                if(rows!=null && rows.Length>0)
                {
                    if(rows.Length>64)return Error("CLI 额度格式变化");
                    foreach(var raw in rows)
                    {
                        var entry=raw as Obj;
                        string kind=Data.Get(entry,"kind") as string;
                        string label=kind=="session"?TeamUsage.Session:kind=="weekly_all"?TeamUsage.Week:
                            kind=="weekly_scoped"?Model(Data.Get(Data.Child(Data.Child(entry,"scope"),"model"),"display_name") as string):null;
                        Add(result,entry,label,"percent");
                    }
                }
                else
                {
                    string[] legacy={"five_hour","seven_day","seven_day_fable","seven_day_sonnet","seven_day_opus"};
                    for(int i=0;i<legacy.Length;i++)Add(result,Data.Child(limits,legacy[i]),TeamUsage.Labels[i],"utilization");
                }
            }
            catch(InvalidDataException){return Error("CLI 返回重复窗口");}
            result.Items.Sort((a,b)=>Array.IndexOf(TeamUsage.Labels,a.Label).CompareTo(Array.IndexOf(TeamUsage.Labels,b.Label)));
            if(!result.Items.Any(x=>x.Label==TeamUsage.Session||x.Label==TeamUsage.Week))
                return Error("CLI 缺少主要额度");
            return result;
        }
    }

    internal sealed partial class Readers
    {
        internal Snapshot ReadTeam(string expected)
        {
            try
            {
                var pre=ActiveProfile.Read();
                if(pre==null||expected!=pre.Scope||!CliIdentity.Matches(expected))return TeamProbe.Error("请核对账号与 Team");
                string path=Locate(false);
                if(path==null)return TeamProbe.Error("未找到 Claude Code");
                // Hold the current executable against replacement while checking it and spawning both commands.
                using(var locked=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read))
                {
                    if(!ClaudeBinary.Signed(path))return TeamProbe.Error("未确认 CLI 签名");
                    bool valid=Execute(path,"--safe-mode auth status --json",p=>{
                        p.StandardInput.Close();
                        string raw=p.StandardOutput.ReadToEnd();
                        return raw.Length<65536 && TeamProbe.AcceptLogin(Data.Parse(raw),pre);
                    },true);
                    if(!valid||!CliIdentity.Matches(expected))return TeamProbe.Error("需登录相同 Team");
                    var current=ActiveProfile.Read();
                    if(current==null||current.Scope!=expected)return TeamProbe.Error("工作区已变化");
                    var data=Execute(path,TeamProbe.Args,p=>{
                        Write(p,TeamProbe.Request);
                        for(int i=0;i<24;i++)
                        {
                            var raw=p.StandardOutput.ReadLine();
                            if(raw==null||raw.Length>1048576)break;
                            var parsed=TeamProbe.Decode(Data.Parse(raw),Data.Now());
                            if(parsed!=null)return parsed;
                        }
                        return TeamProbe.Error("CLI 未完成查询");
                    },true);
                    var post=ActiveProfile.Read();
                    if(post==null||post.Scope!=expected||!CliIdentity.Matches(expected))
                        return TeamProbe.Error("账号或工作区已变化");
                    return data;
                }
            }
            catch(NotSupportedException){return TeamProbe.Error("CLI 环境不适用");}
            catch(Exception){return TeamProbe.Error("CLI 查询失败");}
        }
    }
}
