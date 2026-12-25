using System;
using System.IO;
using System.Linq;
using System.IO.MemoryMappedFiles;
using System.Threading;
using System.Web.Script.Serialization;
using Obj=System.Collections.Generic.Dictionary<string,object>;

namespace AgentQuota
{
    // Only a running viewer holds this transient Windows mapping. No log or file.
    internal sealed class Exchange : IDisposable
    {
        internal const string Channel=@"Local\AgentQuota_v71_";
        internal static string ChannelFor(string scope)
        {
            if(scope==null||scope.Length!=64||scope.Any(c=>!Uri.IsHexDigit(c)))throw new InvalidDataException();
            return Channel+scope;
        }
        readonly Mutex gate;
        readonly MemoryMappedFile data;

        internal Exchange(bool host,string name)
        {
            gate=new Mutex(false,name+"_gate");
            try {
                data=host? MemoryMappedFile.CreateOrOpen(name,4096):
                           MemoryMappedFile.OpenExisting(name,MemoryMappedFileRights.ReadWrite);
            } catch {gate.Dispose();throw;}
        }
        public void Dispose() { data.Dispose();gate.Dispose(); }
        bool Enter()
        {
            try {return gate.WaitOne(90);}
            catch (AbandonedMutexException) {return true;}
        }
        // Only the expected durations and numeric fields may leave the handler.
        internal static string Filter(Obj input)
        {
            var limits=Data.Child(input,"rate_limits");
            var safe=new Obj();
            foreach(var key in new[]{"five_hour","seven_day"})
            {
                var r=Data.Child(limits,key);
                double? used=Data.Number(r,"used_percentage");
                long? reset=Data.Epoch(r,"resets_at");
                if (used.HasValue && used.Value>=0 && used.Value<=100 && (Data.Get(r,"resets_at")==null || reset.HasValue))
                    safe[key]=new Obj {{"used_percentage",used.Value},{"resets_at",reset}};
            }
            return safe.Count>0?new JavaScriptSerializer().Serialize(safe):"";
        }
        internal void Put(string safe,long when)
        {
            if (String.IsNullOrEmpty(safe) || safe.Length>500 || !Enter()) return;
            try {
                using(var stream=data.CreateViewStream())
                {
                    var r=new BinaryReader(stream);
                    long priorTime=r.ReadInt64();
                    if(priorTime>0 && (priorTime>when || r.ReadString()==safe)) return;
                    var w=new BinaryWriter(stream);
                    stream.Position=0;
                    w.Write((long)0);
                    w.Write(safe);
                    stream.Position=0;
                    w.Write(when);
                    w.Flush();
                }
            } finally {gate.ReleaseMutex();}
        }
        internal Snapshot Read()
        {
            if(!Enter()) return null;
            try {
                using(var stream=data.CreateViewStream())
                {
                    var r=new BinaryReader(stream);
                    var seen=r.ReadInt64();
                    if(seen<=0 || seen>Data.Now()+60) return null;
                    return Data.Claude(Data.Parse(r.ReadString()),seen);
                }
            } finally {gate.ReleaseMutex();}
        }
        internal void Clear()
        {
            if(!Enter()) return;
            try { using(var stream=data.CreateViewStream()) {var b=new byte[4096]; stream.Write(b,0,b.Length);} }
            finally {gate.ReleaseMutex();}
        }
    }

    internal static class QuotaLine
    {
        public static void Main(string[] args)
        {
            if (!Console.IsInputRedirected) return;
            try
            {
                var input=new char[1048577];
                int count=Console.In.ReadBlock(input,0,input.Length);
                if(count>=input.Length) return;
                string safe=Exchange.Filter(Data.Parse(new string(input,0,count)));
                if(safe.Length==0) return;
                var sample=Data.Claude(Data.Parse(safe),Data.Now());
                var labels=sample.Items.ConvertAll(v=>(v.Label=="5 小时"?"5h ":"7d ")+v.Remaining(Data.Now()));
                Console.WriteLine("Claude left  "+string.Join("  ",labels));
                Guid testId;
                string channel;
                if(args.Length==2 && args[0]=="--fixture" && Guid.TryParse(args[1],out testId))
                    channel=@"Local\QuotaPreviewTest_"+testId.ToString("N");
                else
                {
                    if(args.Length!=0)return;
                    var account=CliIdentity.Current();
                    if(account==null)return;
                    channel=Exchange.ChannelFor(account.Scope);
                }
                using(var link=new Exchange(false,channel)) link.Put(safe,Data.Now());
            }
            catch(Exception) { /* Optional. Never interrupt a session or log raw status input. */ }
        }
    }
}
