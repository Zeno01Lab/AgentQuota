using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Obj=System.Collections.Generic.Dictionary<string,object>;

namespace AgentQuota
{
    internal sealed class ActiveProfile
    {
        internal string Folder,Org,Scope;
        static readonly Encoding Utf8=new UTF8Encoding(false,true);
        internal static string Hash(string text)
        {
            using(var sha=SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Utf8.GetBytes(text))).Replace("-","").ToLowerInvariant();
        }
        static Obj FileJson(string path,int maxBytes)
        {
            if(!File.Exists(path) || (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)return null;
            using(var stream=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            {
                if(stream.Length<2 || stream.Length>maxBytes)return null;
                using(var r=new StreamReader(stream,Utf8,true))return Data.Parse(r.ReadToEnd());
            }
        }
        internal static ActiveProfile FromSettings(Obj config,string directory)
        {
            var key=CliIdentity.Key.Create(Data.Get(config,"lastKnownAccountUuid") as string,Data.Get(config,"lastActiveOrgUuid") as string);
            return key==null?null:new ActiveProfile{Folder=directory,Org=key.Org,Scope=key.Scope};
        }
        internal static ActiveProfile Read(){bool ignored;return Read(out ignored);}
        internal static ActiveProfile Read(out bool noDesktop)
        {
            noDesktop=false;
            try
            {
                string home=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if(String.IsNullOrEmpty(home)||!Path.IsPathRooted(home)||home.StartsWith(@"\\"))return null;
                var choices=new[]{@"AppData\Local\Claude-Data\claude_pzs8sxrjxfjjc",
                    @"AppData\Local\Packages\Claude_pzs8sxrjxfjjc\LocalCache\Roaming\Claude",@"AppData\Roaming\Claude"};
                foreach(string rel in choices)
                {
                    var dir=Path.Combine(home,rel);
                    var file=Path.Combine(dir,"config.json");
                    try{File.GetAttributes(file);}
                    catch(FileNotFoundException){continue;}
                    catch(DirectoryNotFoundException){continue;}
                    if((File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)return null;
                    return FromSettings(FileJson(file,1024*1024),dir);
                }
                noDesktop=true;
            }
            catch(Exception){}
            return null;
        }
        internal Snapshot History(long now)
        {
            try{return FromHistory(FileJson(Path.Combine(Folder,"plan-usage-history.json"),1048576),Org,now);}
            catch(Exception){return null;}
        }
        internal static Snapshot FromHistory(Obj root,string org,long now)
        {
            if(Data.Number(root,"version")!=2 || String.IsNullOrEmpty(org))return null;
            var samples=Data.Get(root,"samples") as object[];
            if(samples==null||samples.Length>25000)return null;
            Obj last=null;long latest=0;
            foreach(var o in samples)
            {
                var row=o as Obj;
                if(!String.Equals(Data.Get(row,"org") as string,org,StringComparison.OrdinalIgnoreCase))continue;
                var ms=Data.Number(row,"t");
                if(!ms.HasValue || ms<(now-7*86400)*1000d || ms>(now+30)*1000d || ms<latest)continue;
                latest=(long)ms.Value;last=Data.Child(row,"u");
            }
            if(last==null)return null;
            var snap=new Snapshot{Source="桌面历史 · 无重置字段",Seen=latest/1000};
            foreach(var key in new[]{"fh","sd"})
            {
                var used=Data.Number(last,key);
                if(!used.HasValue||used<0||used>100)continue;
                if(now-snap.Seen>(key=="fh"?5*3600:7*86400))continue;
                snap.Items.Add(new Limit{Group=TeamUsage.History,Label=key=="fh"?TeamUsage.Session:TeamUsage.Week,
                    Left=100-used.Value});
            }
            return snap.Items.Count>0?snap:null;
        }
    }

    // One small, local, user-encrypted snapshot. No login tokens, organization IDs,
    // account names, page contents, raw responses, message text or usage timeline.
    internal static class TeamCache
    {
        internal static string DefaultFile
        {
            get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AgentQuota","claude-last-v4.bin");}
        }
        static byte[] Bind(string scope){return Encoding.UTF8.GetBytes("AgentQuota.v4/"+scope);}
        internal static bool Save(string path,string scope,Snapshot page)
        {
            if(page==null||page.Items.Count==0||page.Failed||!ClaudePlan.Windows(page.Plan))return false;
            return Store(path,scope,page);
        }
        // An empty, protected marker prevents a prior paid snapshot returning on restart.
        internal static bool Invalidate(string path,string scope){return Store(path,scope,null);}
        static bool Store(string path,string scope,Snapshot page)
        {
            if(String.IsNullOrEmpty(path)||String.IsNullOrEmpty(scope))return false;
            string token=null;
            try
            {
                object body=page==null?(object)new {version=4,empty=true}:new {version=4,plan=page.Plan,seen=page.Seen, windows=page.Items.Select(w=>new {
                    slot=Array.IndexOf(TeamUsage.Labels,w.Label),left=w.Left,reset=w.Reset,approx=w.Approximate}).ToArray() };
                var bytes=Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(body));
                var payload=ProtectedData.Protect(bytes,Bind(scope),DataProtectionScope.CurrentUser);
                var dir=Path.GetDirectoryName(path);
                Directory.CreateDirectory(dir);
                if((File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)return false;
                token=Path.Combine(dir,"team-"+Guid.NewGuid().ToString("N")+".tmp");
                File.WriteAllBytes(token,payload);
                if(File.Exists(path))File.Replace(token,path,null);
                else File.Move(token,path);
                token=null;return true;
            }
            catch(Exception){return false;}
            finally{if(token!=null)try{File.Delete(token);}catch(Exception){}}
        }
        internal static Snapshot Load(string path,string scope,long now)
        {
            try
            {
                if(String.IsNullOrEmpty(path)||String.IsNullOrEmpty(scope)||!File.Exists(path)||
                    new FileInfo(path).Length>32768||(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)return null;
                var bytes=ProtectedData.Unprotect(File.ReadAllBytes(path),Bind(scope),DataProtectionScope.CurrentUser);
                Obj obj=Data.Parse(Encoding.UTF8.GetString(bytes));
                var time=Data.Epoch(obj,"seen");
                var rows=Data.Get(obj,"windows") as object[];
                string plan=ClaudePlan.Name(Data.Get(obj,"plan") as string);
                if(Data.Number(obj,"version")!=4 || !ClaudePlan.Windows(plan) || !time.HasValue || time>now+30 || time<now-7*86400 ||
                   rows==null || rows.Length>TeamUsage.Labels.Length)return null;
                var page=new Snapshot{Plan=plan,Seen=time.Value,Source="桌面 "+plan+" · 上次读数"};
                foreach(var entry in rows)
                {
                    var row=entry as Obj;
                    var slot=Data.Number(row,"slot");var left=Data.Number(row,"left");var at=Data.Epoch(row,"reset");
                    if(!slot.HasValue || slot<0 || slot>=TeamUsage.Labels.Length || slot!=Math.Floor(slot.Value) ||
                       !left.HasValue || left<0 || left>100 || at>page.Seen+7*86400+3720)return null;
                    string label=TeamUsage.Labels[(int)slot.Value];
                    if(page.Items.Any(v=>v.Label==label))return null;
                    page.Items.Add(new Limit{Group=TeamUsage.Group,Label=label,Left=left,Reset=at,
                        Approximate=Object.Equals(true,Data.Get(row,"approx"))});
                }
                return page.Items.Count>0?page:null;
            }
            catch(Exception){return null;}
        }
    }

    internal sealed class DesktopReader
    {
        readonly string file;
        string lastScope,signature;
        Snapshot lastPage;
        long lastAge=-1;
        internal bool Saved;
        public DesktopReader(string cachePath){file=cachePath;}
        static Snapshot Missing(string detail){return Snapshot.Info("请打开桌面端 Usage",detail,true);}
        internal static Snapshot Last(Snapshot saved,long now)
        {
            if(saved==null)return Missing("Claude → Settings → Usage");
            if(saved.Seen>now+60 || saved.Seen<now-7*86400)return Missing("桌面读数已过期");
            if(saved.Items.Count==0)return saved;
            var output=new Snapshot{Plan=saved.Plan,Seen=saved.Seen,Source="桌面 "+saved.Plan+" · 上次读数",Failed=saved.Failed};
            foreach(var old in saved.Items)
            {
                var keep=new Limit{Label=old.Label,Group=TeamUsage.Group,Left=old.Left,
                    Reset=old.Reset,Approximate=old.Approximate};
                if(!old.Reset.HasValue && now-saved.Seen>(old.Label==TeamUsage.Session?18000:604800))keep.Left=null;
                output.Items.Add(keep);
            }
            return output;
        }
        internal Snapshot Resolve(string scope,DesktopPage live,long now,TimeZoneInfo zone)
        {
            if(String.IsNullOrEmpty(scope))return Missing("无法确认桌面工作区");
            if(scope!=lastScope)
            {
                lastScope=scope;signature=null;lastAge=-1;lastPage=TeamCache.Load(file,scope,now);
                Saved=lastPage!=null;
            }
            var parsed=TeamUsage.Parse(live.Lines.ToArray(),now,zone);
            if(lastPage!=null && lastPage.Items.Count>0 && ((parsed!=null && lastPage.Plan!=parsed.Plan) ||
                (parsed==null && (live.Status=="other-plan" || live.Status=="format" || live.Status=="usage"))))
            {
                TeamCache.Invalidate(file,scope);lastPage=null;Saved=false;signature=null;lastAge=-1;
            }
            if(parsed!=null)
            {
                var fingerprint=String.Join("|",live.Lines.Where(s=>!TeamUsage.PageAge(s).HasValue));
                long age=now-parsed.Seen;
                // Polling an unchanged view cannot make a stale sample newer.
                if(lastPage!=null && signature==fingerprint && age>=lastAge)
                {
                    parsed.Seen=Math.Min(lastPage.Seen,parsed.Seen);
                    foreach(var w in parsed.Items)
                    {
                        var last=lastPage.Items.Find(x=>x.Label==w.Label);
                        if(last!=null)w.Reset=last.Reset;
                    }
                }
                signature=fingerprint;lastAge=age;
                if(!parsed.Failed && (lastPage==null || lastPage.Seen!=parsed.Seen ||
                   lastPage.Items.Count!=parsed.Items.Count || parsed.Items.Any(v=>!lastPage.Items.Any(w=>
                   w.Label==v.Label && w.Left==v.Left && w.Reset==v.Reset && w.Approximate==v.Approximate)) || !Saved))
                    Saved=TeamCache.Save(file,scope,parsed);
                lastPage=parsed;
                if(!Saved && file!=null)parsed.Source+=" · 仅本次";
                return parsed;
            }
            signature=null;lastAge=-1;
            if(live.Status=="other-plan"||live.Status=="format"||live.Status=="usage")
            {
                lastPage=null;Saved=false;
                string found=TeamUsage.PlanOf(live.Lines);
                if(found!=""){lastPage=ClaudePlan.Empty(found);lastPage.Seen=now;return lastPage;}
                return Missing("无法识别套餐或用量页格式");
            }
            return Last(lastPage,now);
        }
        internal long LastRequest;
        internal bool RefreshRequested,RefreshUnavailable;
        internal string VerifiedScope {get;private set;}
        internal bool NoDesktop {get;private set;}
        internal static bool Due(bool enabled,long now,long last,long? pageAge,bool goodPage)
        {
            return enabled && goodPage && pageAge.HasValue && pageAge>=300 &&
                (last==0 || now-last>=300 || now<last-300);
        }
        public Snapshot Read(bool autoRefresh=false)
        {
            VerifiedScope=null;NoDesktop=false;
            RefreshRequested=RefreshUnavailable=false;
            try
            {
                bool none;
                var pre=ActiveProfile.Read(out none);
                NoDesktop=none;
                if(pre==null)return Missing(none?"未检测到 Claude Desktop":"未确认 Claude 桌面工作区");
                DesktopPage live=DesktopPage.Read();
                var now=Data.Now();
                var post=ActiveProfile.Read();
                if(post==null || pre.Scope!=post.Scope)return Missing("工作区切换中 · 等待重读");
                var view=Resolve(pre.Scope,live,now,TimeZoneInfo.Local);
                if(live.Status!="other-plan"&&live.Status!="format"&&view.Plan!="Free" &&
                    (live.Status!="usage"||view.Plan!=""))VerifiedScope=pre.Scope;
                long? age=live.Lines.Select(x=>TeamUsage.PageAge(x)).LastOrDefault(v=>v.HasValue);
                if(Due(autoRefresh,now,LastRequest,age,live.Status=="usage" && !view.Failed && view.Items.Count>0))
                {
                    LastRequest=now;
                    RefreshRequested=live.CanRefresh(true);
                    RefreshUnavailable=!RefreshRequested;
                }
                return view;
            }
            catch(Exception){VerifiedScope=null;return Missing("桌面端暂时不可读");}
        }
    }
}
