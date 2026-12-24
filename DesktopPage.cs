using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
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
                if(!TeamUsage.In(Lines[0],"Your usage limits Team","Plan usage limits Team","你的使用限额 Team","你的用量限额 Team","使用量上限 Team"))return false;
                var buttons=settings.FindAll(TreeScope.Descendants,ExactButton);
                if(buttons.Count!=1)return false;
                var el=buttons[0];
                if(!el.Current.IsEnabled||el.Current.ControlType!=ControlType.Button)return false;
                var next=TreeWalker.ControlViewWalker.GetNextSibling(el);
                if(next==null||next.Current.ControlType!=ControlType.Text||!SafePair(el.Current.Name,Clean(next.Current.Name)))return false;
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
            @"^(?:Your usage limits(?:\s+Team)?|Team|Plan usage limits(?:\s+Team)?|Current session|Weekly limits|All models|Fable(?: only)?|Sonnet(?: only)?|Opus(?: only)?|Resets (?:in |at |on )?[\w ,.:\-]{1,49}|[0-9]{1,3}(?:\.[0-9]{1,2})?\s*%\s*used|Last updated\s*:?\s*[\w :.]{1,38}|Usage we.re covering for you|Extra usage|Usage credits|Limit resets|No usage yet|Session starts when you send a message|你的使用限额(?:\s*Team)?|你的用量限额(?:\s*Team)?|使用量上限(?:\s*Team)?|当前会话|本次会话|每周限额|每周限制|所有模型|全部模型|(?:已用|已使用)\s*\d{1,3}(?:\.\d+)?\s*%|(?:上次更新|最后更新|更新于)[\w :：.]{1,39}|[\w :：,.]{1,32}重置|重置(?:时间)?[：: \w,\.]{1,32})$",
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
                bool active=false,finished=false;
                foreach(AutomationElement el in texts)
                {
                    string s=Clean(el.Cached.Name);
                    if(s.Length==0)continue;
                    if(Regex.IsMatch(s,@"^(Your|Plan) usage limits\s+(?:Pro|Max|Ultra|Enterprise|Free)\b",RegexOptions.IgnoreCase))
                    {output.Lines.Clear();output.Status="other-plan";return output;}
                    if(!Allowed.IsMatch(s))continue;
                    if(Regex.IsMatch(s,@"^(?:(?:Your|Plan) usage limits|你的使用限额|你的用量限额|使用量上限)",RegexOptions.IgnoreCase)) active=true;
                    if(!active)continue;
                    if(Regex.IsMatch(s,@"^(Usage we.re covering for you|Extra usage|Usage credits|Limit resets)$",RegexOptions.IgnoreCase)) finished=true;
                    if(finished && !Regex.IsMatch(s,@"^(Last updated|上次更新|最后更新|更新于)",RegexOptions.IgnoreCase))continue;
                    if(output.Lines.Count>=64){output.Lines.Clear();output.Status="format";return output;}
                    output.Lines.Add(s);
                }
            }
            if(output.Lines.Count>0) output.Status="usage";
            return output;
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
