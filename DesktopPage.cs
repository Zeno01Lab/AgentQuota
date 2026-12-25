using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Automation;

namespace AgentQuota
{
    // No input injection, clipboard, cookies, process memory or screenshots.
    // The only live surface this observer targets is the packaged Claude Settings dialog.
    internal sealed class DesktopPage
    {
        public readonly List<string> Lines=new List<string>();
        public string Status="desktop-closed";
        AutomationElement settings;
        static readonly Condition ExactButton=new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button),
            Named("Refresh","刷新"));
        internal static bool SafePair(string name,string next)
        {
            return (name=="Refresh" || name=="刷新") && next!=null && TeamUsage.PageAge(next).HasValue;
        }
        // Optional refresh is available only on this exact dialog. Never navigate,
        // send keys or click a screen position. "Reset" and every other verb fail.
        internal bool CanRefresh(bool invoke)
        {
            try
            {
                if(settings==null||Status!="usage"||Lines.Count==0)return false;
                if(!ClaudePlan.Windows(TeamUsage.PlanOf(Lines)))return false;
                var buttons=settings.FindAll(TreeScope.Descendants,ExactButton);
                if(buttons.Count!=1)return false;
                var el=buttons[0];
                if(!el.Current.IsEnabled||el.Current.ControlType!=ControlType.Button)return false;
                var next=TreeWalker.ControlViewWalker.GetNextSibling(el);
                if(next==null||next.Current.ControlType!=ControlType.Text||!SafePair(el.Current.Name,Clean(next.Current.Name)))return false;
                if(TeamUsage.BareTitle(Lines[0]) && (Lines.Count<2 || settings.FindFirst(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.NameProperty,Lines[1]))==null))return false;
                if(settings.FindFirst(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.NameProperty,Lines[0]))==null)return false;
                object pattern;
                if(!el.TryGetCurrentPattern(InvokePattern.Pattern,out pattern)||!(pattern is InvokePattern))return false;
                if(invoke)
                {
                    if(!SafePair(el.Current.Name,Clean(next.Current.Name))||!el.Current.IsEnabled)return false;
                    ((InvokePattern)pattern).Invoke();
                }
                return true;
            }
            catch(Exception){return false;}
        }
        static readonly Regex Allowed=new Regex(
            @"^(?:Current session|Weekly limits|All models|Fable(?: only)?|Sonnet(?: only)?|Opus(?: only)?|Resets (?:in |at |on )?[\w ,.:\-]{1,49}|[0-9]{1,3}(?:\.[0-9]{1,2})?\s*%\s*used|Last updated\s*:?\s*[\w :.]{1,38}|Usage we.re covering for you|Extra usage|Usage credits|Limit resets|Spend limit|Spending limits|额外用量|用量积分|支出上限|No usage yet|Session starts when you send a message|当前会话|本次会话|每周限额|每周限制|所有模型|全部模型|(?:已用|已使用)\s*\d{1,3}(?:\.\d+)?\s*%|(?:上次更新|最后更新|更新于)[\w :：.]{1,39}|[\w :：,.]{1,32}重置|重置(?:时间)?[：: \w,\.]{1,32})$",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static string Clean(string s)
        {
            if(String.IsNullOrWhiteSpace(s) || s.Length>100)return "";
            return Regex.Replace(s.Trim(),@"[\s\u200b\u200e\u200f\u202f]+"," ");
        }
        public static bool OfficialPath(string exe)
        {
            if(String.IsNullOrWhiteSpace(exe))return false;
            var basePath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"WindowsApps")+@"\";
            return exe.StartsWith(basePath,StringComparison.OrdinalIgnoreCase) &&
                Regex.IsMatch(exe.Substring(basePath.Length),@"^Claude_[\d.]+_(?:x64|x86|arm64|neutral)__pzs8sxrjxfjjc\\app\\Claude\.exe$",
                    RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        }
        static Condition Named(string en,string zh)
        {
            return new OrCondition(new PropertyCondition(AutomationElement.NameProperty,en),
                                   new PropertyCondition(AutomationElement.NameProperty,zh));
        }
        static DesktopPage Observe(IntPtr h)
        {
            var output=new DesktopPage {Status="settings-closed"};
            var root=AutomationElement.FromHandle(h);
            if(root==null)return output;
            var dialog=root.FindFirst(TreeScope.Descendants,new AndCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Window),Named("Settings","设置")));
            if(dialog==null)return output;
            output.Status="usage-closed";
            if(dialog.FindFirst(TreeScope.Descendants,new AndCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Text),
                new OrCondition(Named("Usage","用量"),Named("使用情况","使用量"))))==null)return output;
            output.settings=dialog;
            var cache=new CacheRequest {TreeScope=TreeScope.Element,AutomationElementMode=AutomationElementMode.None};
            cache.Add(AutomationElement.NameProperty);
            using(cache.Activate())
            {
                var texts=dialog.FindAll(TreeScope.Descendants,new OrCondition(
                    new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Text),
                    new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button),
                    new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Header),
                    new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.HeaderItem)));
                output.Collect(texts.Cast<AutomationElement>().Select(el=>el.Cached.Name));
            }
            return output;
        }
        // Keep only recognized quota tokens. A separate plan badge must immediately follow
        // its title. Do not scan arbitrary labels for a later reference to a different plan.
        internal void Collect(IEnumerable<string> labels)
        {
            bool active=false,finished=false,needPlan=false;
            Lines.Clear();Status="usage-closed";
            foreach(string raw in labels)
            {
                string s=Clean(raw);
                if(s.Length==0)continue;
                if(TeamUsage.IsTitle(s))
                {
                    if(active){Lines.Clear();Status="format";return;}
                    active=true;needPlan=TeamUsage.BareTitle(s);
                    if(!needPlan && TeamUsage.PlanOf(new[]{s})==""){Status="other-plan";return;}
                    Lines.Add(s);Status="usage";continue;
                }
                if(!active)continue;
                if(needPlan)
                {
                    if(ClaudePlan.Name(s)==""){Lines.Clear();Status="other-plan";return;}
                    Lines.Add(s);needPlan=false;continue;
                }
                if(!finished && ClaudePlan.Name(s)!=""){Lines.Clear();Status="format";return;}
                if(!Allowed.IsMatch(s))continue;
                if(Regex.IsMatch(s,@"^(Usage we.re covering for you|Extra usage|Usage credits|Limit resets|Spend limit|Spending limits|额外用量|用量积分|支出上限)$",RegexOptions.IgnoreCase))finished=true;
                if(finished && !Regex.IsMatch(s,@"^(Last updated|上次更新|最后更新|更新于)",RegexOptions.IgnoreCase))continue;
                if(Lines.Count>=64){Lines.Clear();Status="format";return;}
                Lines.Add(s);
            }
            if(needPlan){Lines.Clear();Status="other-plan";}
        }
        internal static DesktopPage Read()
        {
            var output=new DesktopPage();
            foreach(var proc in Process.GetProcessesByName("claude"))
            using(proc)
            {
                try
                {
                    var h=proc.MainWindowHandle;
                    if(h==IntPtr.Zero || !OfficialPath(proc.MainModule.FileName)) continue;
                    output=Observe(h);
                    if(output.Status=="usage")return output;
                }
                catch(Exception){ output.Status="not-readable"; }
            }
            return output;
        }
    }
}
