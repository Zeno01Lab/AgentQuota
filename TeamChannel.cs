using System;

namespace AgentQuota
{
    // Owned by the UI dispatcher. Each query has its own Readers instance so an
    // opt-out can stop it without interfering with Codex or the CLI status row.
    internal sealed class TeamChannel : IDisposable
    {
        internal const int Interval=300,Minimum=60;
        internal bool Enabled {get;private set;}
        internal string Scope {get;private set;}
        internal string Error {get;private set;}
        internal long Next {get;private set;}
        internal long Attempt {get;private set;}
        internal bool Busy {get{return pending!=null;}}
        internal int Starts {get;private set;}
        internal Snapshot Latest {get;private set;}
        int failures;
        Readers pending;

        internal void Bind(bool enabled,string verifiedScope)
        {
            string scope=enabled?verifiedScope:null;
            if(enabled==Enabled && Scope==scope)return;
            if(pending!=null){pending.Dispose();pending=null;}
            Enabled=enabled;Scope=scope;Latest=null;failures=0;
            Error=enabled&&String.IsNullOrEmpty(scope)?"未确认桌面工作区":"";
            // Keep the minimum request spacing even if quickly toggled off and on.
            Next=Attempt==0?0:Attempt+Minimum;
        }

        internal Readers Begin(long now,bool manual)
        {
            if(!Enabled||Busy||String.IsNullOrEmpty(Scope))return null;
            bool rollback=Attempt>now+60;
            if(!rollback && ((Attempt>0 && now<Attempt+Minimum) || (!manual&&now<Next)))return null;
            if(rollback)Latest=null;
            Attempt=now;Starts++;
            pending=new Readers();
            return pending;
        }
        internal bool Complete(Readers token,Snapshot result,long now)
        {
            if(token==null || token!=pending || !Enabled)return false;
            token.Dispose();pending=null;
            if(result==null || result.Failed || result.Items.Count==0 || result.Source!=TeamProbe.Source ||
                result.Seen>now+30 || result.Seen<Attempt-30)
            {
                // Never reuse a query after a failed identity check.
                Latest=null;
                Error=result!=null && result.Message!=""?result.Message:"CLI 暂不可用";
                failures=Math.Min(failures+1,3);
                Next=now+Math.Min(900,Interval*(1<<(failures-1)));
            }
            else
            {
                Latest=result;Error="";failures=0;Next=now+Interval;
                foreach(var limit in result.Items)
                    if(limit.Reset.HasValue && limit.Reset.Value>now)
                        Next=Math.Min(Next,Math.Max(now+Minimum,limit.Reset.Value+3));
            }
            return true;
        }
        internal Snapshot Choose(Snapshot desktop,long now)
        {
            if(!Enabled||Latest==null||Latest.Seen>now+30 || now-Latest.Seen>604800)return desktop;
            if(desktop.Items.Count>0 && !desktop.Failed && desktop.Seen>Latest.Seen && desktop.Seen<=now+30)
                return desktop;
            return Latest;
        }
        public void Dispose(){Bind(false,null);}
    }
}
