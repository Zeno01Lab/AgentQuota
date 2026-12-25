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
        internal string Plan {get;private set;}
        internal string Error {get;private set;}
        internal long Next {get;private set;}
        internal long Attempt {get;private set;}
        internal bool Busy {get{return pending!=null;}}
        internal int Starts {get;private set;}
        internal Snapshot Latest {get;private set;}
        int failures;
        Readers pending;
        Snapshot spendHint;

        internal void Bind(bool enabled,string verifiedScope,string plan="")
        {
            string scope=enabled?verifiedScope:null;
            if(!enabled || scope==null)plan="";
            if(enabled==Enabled && Scope==scope)
            {
                if(Plan==plan)return;
                // The first status reply can arrive after the query has started.
                // Complete still validates its response against the newly known plan.
                if(enabled && String.IsNullOrEmpty(Plan) && (Latest==null||Latest.Plan==plan))
                { Plan=plan;return; }
            }
            if(pending!=null){pending.Dispose();pending=null;}
            Enabled=enabled;Scope=scope;Plan=plan;Latest=null;spendHint=null;failures=0;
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
            spendHint=null;
            if(result==null || result.Failed || result.Items.Count==0 || result.Source!=TeamProbe.Source ||
                result.Seen>now+30 || result.Seen<Attempt-30 || !ClaudePlan.Windows(result.Plan) || (Plan!=""&&result.Plan!=Plan))
            {
                // Never reuse a query after a failed identity check.
                Latest=null;
                if(result!=null && result.Failed && result.Plan=="Enterprise" && Plan==result.Plan &&
                   result.Items.Count==0 && result.Seen>=Attempt-30 && result.Seen<=now+30)
                    spendHint=result;
                Error=result!=null && result.Message!=""?result.Message:result!=null&&Plan!=""&&result.Plan!=Plan?"套餐不一致":"CLI 暂不可用";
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
            if(Enabled && spendHint!=null && desktop.Items.Count==0 && (desktop.Plan=="" || desktop.Plan==spendHint.Plan) &&
               now>=spendHint.Seen-30 && now-spendHint.Seen<=900)return spendHint;
            if(!Enabled||Latest==null||Latest.Seen>now+30 || now-Latest.Seen>604800)return desktop;
            if(desktop.Plan!="" && Latest.Plan!=desktop.Plan && !desktop.Source.Contains("上次读数"))return desktop;
            if(desktop.Items.Count>0 && !desktop.Failed && desktop.Seen>Latest.Seen && desktop.Seen<=now+30)
                return desktop;
            return Latest;
        }
        public void Dispose(){Bind(false,null);}
    }
}
