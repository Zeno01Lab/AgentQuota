using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

namespace AgentQuota
{
    // News is public context only. It never supplies account usage, a personal reset or a redemption.
    internal sealed class ResetStory
    {
        public string Product { get;set; }
        public string Kind { get;set; }
        public string Note { get;set; }
        public string Link { get;set; }
        public string Feed { get;set; }
        public long At { get;set; }
        public long Until { get;set; }
        public bool Current { get;set; }
        public bool SeenLive {get;set;}
        public string Timing {get;set;}
        public string InReplyTo {get;set;}
        public bool Observed {get;set;}
        public bool StartsNext {get;set;}
        internal ResetForecast Outlook;
        string cachedLink,cachedId;
        internal string Id
        {
            get
            {
                if(cachedId==null||cachedLink!=Link){cachedLink=Link;cachedId=NewsRules.Id(Link);}
                return Observed?"seen-"+cachedId:cachedId;
            }
        }
        internal bool Superseded;
        internal bool Holiday
        {
            get
            {
                if(Feed=="claude")return true;
                if(Product!="Claude"||Kind!="card"||At<NewsRules.PromoExpiry-4*86400||At>NewsRules.PromoExpiry+86400)return false;
                var s=Note.ToLowerInvariant();
                return new[]{"holiday","december 24","january 3","christmas","doubles","假期","翻倍","圣诞","1月3日"}.Any(s.Contains);
            }
        }
        internal bool Pending {get{return Kind=="hint"||Kind=="plan";}}
        internal bool ThirdParty {get{return Feed=="ann"||Feed=="forum"||Feed=="zh"||Feed=="en"||Feed=="gpt";}}
        internal string Badge {
            get{return Kind=="withdraw"?"预期撤回":Kind=="delay"?"时间待定":Kind=="hint"||ThirdParty?"未确认":Kind=="plan"?"公开预告":Kind=="card"?"重置卡":"重置报道";}
        }
        internal string Source {
            get{
                if(Observed)return Feed=="track"?"Reset Tracker":"codex-reset.com";
                if(Link.StartsWith("https://x.com/",StringComparison.Ordinal))return "X · @"+Link.Split('/')[3];
                if(Feed=="claude")return "Anthropic";
                if(Feed=="forum")return "OpenAI 社区";
                if(Feed=="ann")return "OpenAI 公告区";
                if(Feed=="gpt")return "GPT 新闻";
                return "Google 新闻";
            }
        }
        internal string When {
            get{return DateTimeOffset.FromUnixTimeSeconds(At).ToLocalTime().ToString("MM/dd HH:mm",CultureInfo.InvariantCulture);}
        }
        internal string DateNote(long now)
        {
            if(Until>0)
            {
                string t=DateTimeOffset.FromUnixTimeSeconds(Until).ToLocalTime().ToString("MM/dd HH:mm");
                return (now>Until?"已过时间 · ":Kind=="card"?"使用期限 · ":Timing=="at"?"预告时间 · ":Timing=="around"?"大约 · ":"预计最晚 · ")+t+" 本地";
            }
            if(Kind=="withdraw"||Kind=="delay")return "旧预测已停止，请看原帖";
            if(Kind=="hint"||ThirdParty)return "未经确认，不能据此判断到账";
            if(Kind=="plan")return "以原帖为准，未核实个人到账";
            if(Kind=="card")return "领取或使用条件见原帖";
            return "公开消息，请核对自己的额度";
        }
        internal bool Eligible(long now)
        {
            if(!Current || Superseded || At>now+120 || (Until>0&&Until<now))return false;
            if(now>NewsRules.PromoExpiry&&Holiday)return false;
            if(Until>0&&(Kind=="plan"||Kind=="card"))return At>=now-7*86400 && Until<=now+3*86400;
            return At>=now-((Kind=="hint"||Kind=="plan")?86400:43200);
        }
        internal int Rank(long now)
        {
            if(!Eligible(now))return 0;
            if(Kind=="withdraw"||Kind=="delay")return 8;
            if(Kind=="plan")return Product=="Claude"?5:7;
            if(Kind=="card"&&Until>0)return 4;
            return Kind=="hint"?(Product=="Claude"?3:6):2;
        }
    }
    internal static class NewsRules
    {
        internal const string PromoUrl="https://support.claude.com/en/articles/19096155-holiday-2026-usage-promotion";
        internal static readonly long PromoExpiry=new DateTimeOffset(2026,12,25,7,59,0,TimeSpan.Zero).ToUnixTimeSeconds();
        static readonly Regex XLink=new Regex(@"^https://(?:www\.)?(?:twitter\.com|x\.com)/(thsottiaux|OpenAI|OpenAIDevs|ChatGPTapp|ChatGPT|andrewambition|claudeai|ClaudeDevs|lydiahallie|AnthropicAI|bcherny|sama)/status/([0-9]{15,22})(?:[?#][^\s\\]*)?$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        internal static string Safe(string link)
        {
            if(String.IsNullOrEmpty(link)||link.Length>2048||link.Any(c=>Char.IsControl(c)||Char.IsWhiteSpace(c)||c=='\\'))return null;
            var m=XLink.Match(link);
            if(m.Success)return "https://x.com/"+m.Groups[1].Value+"/status/"+m.Groups[2].Value;
            if(link==PromoUrl)return link;
            if(Regex.IsMatch(link,@"^https://community\.openai\.com/t/(?:[a-zA-Z0-9_%+-]+/)?\d{2,15}(?:/\d+)?/?$"))return link;
            if(Regex.IsMatch(link,@"^https://news\.google\.com/rss/articles/[a-zA-Z0-9_=-]+(?:\?oc=\d+)?$"))return link;
            if(Regex.IsMatch(link,@"^https://openai\.com/(?:index|news)/[a-zA-Z0-9-]+/?$"))return link;
            return null;
        }
        internal static string Id(string url)
        {
            var m=XLink.Match(url??"");
            if(m.Success)return "x"+m.Groups[2].Value;
            return "u"+ActiveProfile.Hash(url??"").Substring(0,30);
        }
        internal static string Clean(string text,int limit)
        {
            if(String.IsNullOrWhiteSpace(text))return "";
            string s=WebUtility.HtmlDecode(text.Substring(0,Math.Min(4096,text.Length)));
            s=Regex.Replace(s,@"<[^>]{0,400}>|https?://\S+|[\p{Cc}\p{Cf}\p{Cs}]", " ");
            s=Regex.Replace(s,@"\s+"," ").Trim();
            return s.Length<=limit?s:s.Substring(0,limit-1)+"…";
        }
        static bool Has(string text,string pattern)
        {
            return Regex.IsMatch(text,pattern,RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(90));
        }
        internal static string ProductOf(string text)
        {
            if(Has(text,@"codex"))return "Codex";
            if(Has(text,@"ChatGPT|(?<![a-z])GPT(?![a-z])|OpenAI"))return "ChatGPT";
            if(Has(text,@"claude|anthropic|克劳德"))return "Claude";
            return null;
        }
        internal static string Classify(string body,bool tibo,bool trusted,bool teased,string type)
        {
            string s=Clean(body,850);
            if(s.Length==0)return null;
            if(Has(s,@"(?:password|context window|factory|device|database|git |cache |settings |conversation |chat history|memory|two.factor|daily streak|api keys?|token count|download|billing cycle|sign[- ]in).{0,18}\breset|\breset.{0,24}(?:password|factory settings|cache files|api key|tokens? for login|chat history|your memory|my memory|memory settings|context window)|密码|密碼|恢复出厂|重置上下文|重置对话|重置记忆|重置配置|清除缓存|重置密钥"))return null;
            if(tibo&&trusted)
            {
                if(Has(s,@"\b(?:who says|what makes you (?:think|say)|why (?:do|would) you think).{0,50}\breset\b|\b(?:the )?occasional reset\b|\b(?:a while|too long) (?:since|without) (?:a |any )?resets?\b"))return "hint";
                if(Has(s,@"\b(?:pressed|pushed|hit) (?:the |my |that )?reset button\b")&&
                    !Has(s,@"\b(?:if|maybe|might|could|what if|tomorrow|should)\b|\?"))return "report";
                if(Has(s,@"\breset.{0,16}\b(?:the )?(?:database|device|password|settings|server|branch|timer|router|keyboard|context)\b|(?:daily|weekly) reset (?:schedule|time)"))return null;
                if(Has(s,@"(?:only|instead|just) (?:a |the )?(?:banked reset|reset (?:card|credit|voucher))|\bbanked reset.{0,24}(?:not|instead of) (?:a )?global"))return "card";
                if(Has(s,@"\b(?:no (?:global |codex |usage |limit |more )*resets?(?: tonight| today| tomorrow| this time| planned| coming| after all|[.!]|$)|(?:will not|won.t|not going to|not planning to|no plans to|not a) (?:\w+ ){0,3}reset\b|(?:cancel(?:led|ed|ling|ing)?|kidding|joking|joke|scratch).{0,32}\breset\b|reset\b.{0,24}(?:cancelled|canceled|not happening|just a joke|was a joke|called off))|取消重置|不会重置|今天不重置"))return "withdraw";
                if(Has(s,@"\b(?:delay(?:ed|ing)?|postpon(?:ed|ing)|push(?:ed|ing) back)\b.{0,28}\breset\b|\breset\b.{0,24}\b(?:delayed|postponed|pushed back)\b"))
                    return Has(s,@"\b(?:by|at|before|in|within)\s+\d|tomorrow|tonight")?"plan":"delay";
            }
            if(Has(s,@"\b(?:no|not|never|won.t|isn.t|aren.t|can.t|didn.t|haven.t|wasn.t|hasn.t|don.t|without) (?:\w+ ){0,6}resets?\b|no (?:new )?reset|no plans to|not happening|no (?:eta|promise)|not a promise|will not|won.t be|fake news|没有.{0,8}重置|不[会會再予].{0,5}重置|取消重置|没有计划|谣言已澄清|未宣布|辟谣|暂不重置|沒有.{0,6}重置"))return null;
            bool keyword=Has(s,@"\bresets?\b|\bresetting\b|重置|重設|重发额度|重发限额|额度回满|額度回滿|额度补偿|限额回满|全员回满|replenish(?:ed|ing)?|refill(?:ed|ing)?|back to 100\s*%|limits? (?:are )?(?:back|restored)");
            bool promo=Has(s,@"banked reset|reset (?:credit|token|card|voucher)|(?:free|one[- ]time) (?:limit |usage )?reset|reset.{0,22}(?:redeem|expire|claim by)|重置卡|重置券|重置机会|重置機會|免费重置|免費重置");
            if(!keyword && !promo && !(tibo&&(teased||type=="signal")))return null;
            if(Has(s,@"how (?:do|can|to|often|much)|\bwhen (?:does|do|will|can|is|are)|why (?:does|is|do|can)|reset (?:my|your) (?:account|password)|\bmy (?:weekly |daily |usage |rate |5.hour )?(?:limits?|quota|usage)\b|(?:weekly|daily) reset (?:time|schedule|day|explained)|every (?:5|five) hours|reset every|waiting for (?:a|the) reset|每天|每周几|怎么|如何|教程|为何|什么时候|什麼時候|为什么|可以重置吗|几点重置|额度重置了吗|重置了[吗嗎]|重置时间表|使用指南|重置规则|故障排查|报错排查|每隔|求重置|跪求|希望重置|希望能重置|上周回顾|复盘|昨日已|昨天已|已过期"))return null;
            if(!tibo&&Has(s,@"[?？]|please reset|feature request|bug report|quota exhausted|doesn.t reset|not resetting|failed to reset|重置失败|未重置|不重置|没重置|我的额度|体验报告|重置工具|监控插件"))return null;
            if(Has(s,@"when they reset|limits? explained|how limits? (?:work|reset)|when.{0,24}reset[?]|reset guide|使用攻略|重置方法"))return null;
            if(promo)return "card";
            bool upcoming=Has(s,@"\btomorrow\b|tonight|this weekend|later today|by (?:\d|end|eod|tonight|tomorrow)|(?:we.ll|we will|going to|will be|we.re|we are|i.ll|i will|time to) (?:\w+ ){0,4}reset|(?:reset|refill).{0,42}(?:land(?:s|ing)|coming|planned|scheduled|in \d+ (?:h|min)|will|next week|soon)|within (?:the next )?\d+ (?:hours?|minutes?)|(?:expected|about to|planning to) reset|预告|預告|即将|即將|准备重置|將.{0,12}重置|将.{0,12}重置|明天|今晚|今天.{0,9}(?:前|会)|提前重置|很快|传闻|爆料|可能.{0,12}重置|或将|又要重置|暗示|小道消息");
            bool done=Has(s,@"back to 100\s*%|reset (?:has )?(?:landed|complete|done|is live|rolled out)|limits (?:have been|are|were) reset|(?:we.ve|we have|just|already) reset|all reset|reset is done|已.{0,6}(?:重置|回满|恢复)|重置完(?:成|毕)|额度回满|額度回滿|重置到账|重置到賬");
            bool unsure=Has(s,@"\b(?:maybe|might|could|possibly|rumou?rs?|if we|should we|hypothetically)\b|[?？]|猜测|传闻|可能|据说|疑似|或许|暗示|玩笑|据传|小道消息|\b(?:or|either)\b.{0,32}reset|(?:reset|重置).{0,16}(?:或者|二选一)");
            if(Has(s,@"reset button|重置按钮|重置按鈕")&&!upcoming)return tibo||teased?"hint":null;
            if(done&&!Has(s,@"another (?:one|reset)|again tomorrow|reset again|明天.{0,5}再|再次预告"))
                return Has(s,@"\b(?:maybe|might|could|possibly|rumou?rs?|if we|hypothetically)\b|猜测|传闻|可能|据说|疑似|据传|小道消息")?"hint":"report";
            if(!upcoming&&Has(s,@"resets hit|resets? (?:are|is) more|when reset|[Hh]ow (?:to|they)|when they reset|when.{0,25}reset[?]|uses? (?:its|a) reset button"))return null;
            if(tibo&&((teased&&(!upcoming||unsure))||(type=="signal"&&!upcoming)))return "hint";
            if(upcoming||type=="signal"||type=="window"||type=="announcement")
                return trusted&&!unsure&&keyword?"plan":"hint";
            if(type=="confirmed")return "report";
            if(tibo&&keyword&&unsure)return "hint";
            if(tibo&&(teased||type=="ambiguous"||Has(s,@"burn (?:those |your )?tokens?|use (?:up )?(?:your )?tokens?")))return "hint";
            if(Has(s,@"\b(?:paid users|paid plans|all (?:users|plans|tiers)|everyone|global|everyone.s|all codex|again|leak|rumou?r|extra reset)\b|全体|全员|全部用户|所有用户|用户.{0,6}重置|又重置|额外重置|大规模重置|全局重置|预热|提前|补偿|疑似|传出|据传|据说"))return "hint";
            return null;
        }
        internal static bool NextRound(string s)
        {
            return Has(s,@"all done|all reset|back to 100|just reset|reset (?:landed|done|complete)")&&
                Has(s,@"another (?:one|reset)|again tomorrow|reset again|tomorrow.{0,32}reset");
        }
        internal static string RelativeDay(string s)
        {
            if(Has(s,@"\btomorrow\b"))return "tomorrow";
            if(Has(s,@"\btonight\b"))return "tonight";
            if(Has(s,@"\b(?:later today|by eod)\b"))return "today";
            return "";
        }
        // Only interpret explicit time zones. A bare clock is never treated as local user time.
        static readonly Regex Zoned=new Regex(
            @"\b(?:(today|tomorrow|tonight)(?:\s*,)?\s+)?(?:(by|before|at|around|about)\s+)?(?:(?:about|around)\s+)?(?:(\d{1,2})(?::(\d{2}))?\s*(am|pm)|(midnight|noon)|(\d{1,2}):(\d{2}))\s*(PST|PDT|PT|EST|EDT|ET|UTC|GMT)\b",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(80));
        internal static long Deadline(string text,long at)
        {
            string style;
            return Deadline(text,at,out style);
        }
        internal static long Deadline(string text,long at,out string style)
        {
            style="";
            var s=Clean(text,850).ToLowerInvariant().Replace("a.m.","am").Replace("p.m.","pm");
            var m=Regex.Match(s,@"\b(in|within|over)(?: the next)?\s+(\d{1,3}|an?|one|two|three|four|five|six|twelve)\s*(hours?|hrs?|h|minutes?|mins?|m)\b");
            if(m.Success)
            {
                int n;
                if(!Int32.TryParse(m.Groups[2].Value,out n))
                {
                    n=Array.IndexOf(new[]{"","one","two","three","four","five","six"},m.Groups[2].Value);
                    if(n<0)n=m.Groups[2].Value=="twelve"?12:1;
                }
                long seconds=n*(m.Groups[3].Value.StartsWith("h")?3600:60);
                if(seconds>0&&seconds<=86400){style=m.Groups[1].Value=="in"?"at":"by";return at+seconds;}
            }
            var all=Zoned.Matches(s);
            if(all.Count!=1)return 0;
            m=all[0];
            string zone=m.Groups[9].Value;
            int h,min=0;
            if(m.Groups[6].Success)h=m.Groups[6].Value=="midnight"?0:12;
            else if(m.Groups[7].Success)
            {
                h=Int32.Parse(m.Groups[7].Value);min=Int32.Parse(m.Groups[8].Value);
                if(h>23||min>59)return 0;
            }
            else
            {
                h=Int32.Parse(m.Groups[3].Value);
                if(m.Groups[4].Success)min=Int32.Parse(m.Groups[4].Value);
                if(h<1||h>12||min>59)return 0;
                h=h%12+(m.Groups[5].Value=="pm"?12:0);
            }
            try
            {
                var region=zone.StartsWith("p")?TimeZoneInfo.FindSystemTimeZoneById("Pacific Standard Time"):
                    zone.StartsWith("e")?TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time"):TimeZoneInfo.Utc;
                string day=m.Groups[1].Value;
                if(day==""&&Regex.IsMatch(s,@"\btomorrow\b")&&!Regex.IsMatch(s,@"\b(today|tonight)\b"))day="tomorrow";
                if(day==""&&Regex.IsMatch(s,@"\b(monday|tuesday|wednesday|thursday|friday|saturday|sunday|next week|next month)\b"))return 0;
                // 'by midnight' means the coming end of day. 'Tomorrow midnight' is ambiguous.
                if(m.Groups[6].Value=="midnight"&&day=="tomorrow")return 0;
                var wall=TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(at),region).Date
                    .AddDays(day=="tomorrow"||m.Groups[6].Value=="midnight"?1:0).AddHours(h).AddMinutes(min);
                if(region.IsInvalidTime(wall)||region.IsAmbiguousTime(wall))return 0;
                var off=region.GetUtcOffset(wall);
                if(zone=="pst"&&off.TotalHours!=-8||zone=="pdt"&&off.TotalHours!=-7||
                    zone=="est"&&off.TotalHours!=-5||zone=="edt"&&off.TotalHours!=-4)return 0;
                long when=new DateTimeOffset(wall,off).ToUnixTimeSeconds();
                if(when<=at)return 0;
                string prep=m.Groups[2].Value;
                style=prep=="by"||prep=="before"?"by":prep=="around"||prep=="about"?"around":"at";
                return when;
            }
            catch(Exception){return 0;}
        }
        internal static long Time(string value)
        {
            DateTimeOffset stamp;
            if(String.IsNullOrWhiteSpace(value)||value.Length>100 ||
                !Has(value,@"(?:Z|[+-]\d\d:?\d\d|GMT|UTC)$"))return 0;
            return DateTimeOffset.TryParse(value,CultureInfo.InvariantCulture,DateTimeStyles.AllowWhiteSpaces,out stamp)?stamp.ToUnixTimeSeconds():0;
        }
        internal static string Summary(string text,string kind,string localized)
        {
            if(kind=="withdraw")return "后续帖否认或取消重置，已停止原预测";
            if(kind=="delay")return "重置时间可能推迟，暂不沿用原预测";
            if(kind=="hint"&&Has(text,@"reset button|重置按钮"))return "提到重置按钮，未承诺重置或给出时间";
            if(kind=="report"&&Has(text,@"back to 100%"))return "发帖称额度已回满，需核对个人用量";
            if(kind=="report"&&Has(text,@"reset landed"))return "发帖称重置已落地，个人到账以账户为准";
            if(kind=="plan"&&Has(text,@"reset landing tomorrow"))return "帖文预告次日重置，请核对适用范围";
            return Clean(String.IsNullOrWhiteSpace(localized)?text:localized,180);
        }
    }
}
