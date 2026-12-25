using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Runtime.InteropServices;
using System.Reflection;
using System.Web.Script.Serialization;
using Microsoft.Win32;
using System.Windows;
using Forms=System.Windows.Forms;

namespace AgentQuota
{
    internal enum LoginState { Off, On, Blocked, Conflict, Error }
    // A single shortcut in this user's ordinary Startup folder. No service, scheduled
    // task, elevated token, Run key or background script. Never take over other entries.
    internal sealed class LoginShortcut
    {
        public const string LinkName="AgentQuota.lnk";
        internal readonly string FileName,Exe;
        readonly bool checkWindows;
        internal LoginShortcut():this(Environment.GetFolderPath(Environment.SpecialFolder.Startup),
            Assembly.GetExecutingAssembly().Location,true) {}
        internal LoginShortcut(string folder,string exe,bool verify=false)
        {
            if(!Path.IsPathRooted(folder)||!Path.IsPathRooted(exe))throw new ArgumentException();
            FileName=Path.Combine(folder,LinkName);Exe=Path.GetFullPath(exe);checkWindows=verify;
        }
        bool WindowsDisabled()
        {
            if(!checkWindows)return false;
            // Observe Explorer policy only. Disabled entries must be enabled by the user in Settings.
            var flag=Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder",
                LinkName,null) as byte[];
            return flag!=null && flag.Length>0 && (flag[0]==3 || flag[0]==7);
        }
        bool Link(bool create)
        {
            object shell=null,shortcut=null;
            try
            {
                shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true));
                shortcut=((dynamic)shell).CreateShortcut(FileName);
                dynamic item=shortcut;
                if(create)
                {
                    item.TargetPath=Exe;item.Arguments="--login";
                    item.WorkingDirectory=Path.GetDirectoryName(Exe);
                    item.Description="Agent 额度悬浮球";
                    item.IconLocation=Exe+",0";
                    item.WindowStyle=1;
                    item.Save();
                }
                return String.Equals((string)item.TargetPath,Exe,StringComparison.OrdinalIgnoreCase)
                    && ((string)item.Arguments??"")=="--login";
            }
            finally
            {
                if(shortcut!=null && Marshal.IsComObject(shortcut))Marshal.FinalReleaseComObject(shortcut);
                if(shell!=null && Marshal.IsComObject(shell))Marshal.FinalReleaseComObject(shell);
            }
        }
        public LoginState State()
        {
            try
            {
                if(!File.Exists(FileName))return LoginState.Off;
                if((File.GetAttributes(FileName)&FileAttributes.ReparsePoint)!=0 || !Link(false))return LoginState.Conflict;
                return WindowsDisabled()?LoginState.Blocked:LoginState.On;
            }
            catch(Exception){return LoginState.Error;}
        }
        public LoginState Set(bool enabled)
        {
            try
            {
                LoginState was=State();
                if(enabled && was==LoginState.Off)
                {
                    if(!File.Exists(Exe))return LoginState.Error;
                    Directory.CreateDirectory(Path.GetDirectoryName(FileName));
                    if(File.Exists(FileName))return State();
                    Link(true);
                }
                else if(!enabled && (was==LoginState.On||was==LoginState.Blocked) && Link(false))
                    File.Delete(FileName);
                return State();
            }
            catch(Exception){return LoginState.Error;}
        }
    }

    internal sealed class Preferences
    {
        public string Monitor="";
        public double X=1.0,Y=0.12;
        public bool AutoPage=true,OpenPanel=false,TeamSync=false,NewsEnabled=true,ShowClaude=true;
        internal static string PathName
        {
            get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AgentQuota","widget-v4.json");}
        }
        internal static Preferences Read(string path)
        {
            try
            {
                if(File.Exists(path) && new FileInfo(path).Length<=4096 && (File.GetAttributes(path)&FileAttributes.ReparsePoint)==0)
                {
                    var obj=Data.Parse(File.ReadAllText(path,Encoding.UTF8));
                    double x=Data.Number(obj,"x")??1,y=Data.Number(obj,"y")??.12;
                    string screen=Data.Get(obj,"screen") as string??"";
                    if(x>=0&&x<=1&&y>=0&&y<=1&&screen.Length<=64)
                        return new Preferences{X=x,Y=y,Monitor=screen,AutoPage=!Object.Equals(Data.Get(obj,"refresh"),false),
                            OpenPanel=Object.Equals(Data.Get(obj,"panel"),true),
                            ShowClaude=!Object.Equals(Data.Get(obj,"showClaude"),false),
                            TeamSync=Object.Equals(Data.Get(obj,"teamSync"),true),
                            NewsEnabled=!obj.ContainsKey("resetNews")||Object.Equals(Data.Get(obj,"resetNews"),true)};
                }
            }
            catch(Exception){}
            return new Preferences();
        }
        internal bool Write(string path)
        {
            string tmp=null;
            try
            {
                string folder=Path.GetDirectoryName(path);
                Directory.CreateDirectory(folder);
                if((File.GetAttributes(folder)&FileAttributes.ReparsePoint)!=0)return false;
                if(File.Exists(path)&&(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)return false;
                var text=new JavaScriptSerializer().Serialize(new {screen=Monitor,x=X,y=Y,refresh=AutoPage,panel=OpenPanel,teamSync=TeamSync,resetNews=NewsEnabled,showClaude=ShowClaude});
                tmp=Path.Combine(folder,"position-"+Guid.NewGuid().ToString("N")+".tmp");
                File.WriteAllText(tmp,text,new UTF8Encoding(false));
                if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
                tmp=null;
                return true;
            }
            catch(Exception){return false;}
            finally{if(tmp!=null)try{File.Delete(tmp);}catch(Exception){}}
        }
    }

    // All monitor coordinates below are device pixels. Only dimensions start in WPF DIPs.
    internal static class Placement
    {
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(System.Drawing.Point point,uint flags);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor,int mode,out uint x,out uint y);
        internal static double Scale(Forms.Screen display)
        {
            try
            {
                var r=display.Bounds;
                var h=MonitorFromPoint(new System.Drawing.Point(r.Left+r.Width/2,r.Top+r.Height/2),2);
                uint x,y;
                if(GetDpiForMonitor(h,0,out x,out y)==0 && x>=72&&x<=768)return x/96d;
            }
            catch(Exception){}
            return 1;
        }
        internal static Forms.Screen Display(string id)
        {
            return Forms.Screen.AllScreens.FirstOrDefault(d=>d.DeviceName==id)??Forms.Screen.PrimaryScreen;
        }
        static double Clip(double n,double hi){return Math.Max(0,Math.Min(hi,n));}
        public static Rect Area(Forms.Screen screen)
        {
            var r=screen.WorkingArea;return new Rect(r.X,r.Y,r.Width,r.Height);
        }
        public static Rect Bounds(Rect work,double scale,double width,double height,double x,double y)
        {
            double w=Math.Min(work.Width,Math.Round(width*scale)),h=Math.Min(work.Height,Math.Round(height*scale));
            return new Rect(work.X+Math.Round(Clip(x,1)*(work.Width-w)),work.Y+Math.Round(Clip(y,1)*(work.Height-h)),w,h);
        }
        public static Point Fraction(Rect work,Rect window,double scale)
        {
            double dx=work.Width-window.Width,dy=work.Height-window.Height;
            double x=Clip(window.X-work.X,dx),y=Clip(window.Y-work.Y,dy);
            double snap=14*scale;
            return new Point(x<=snap?0:dx-x<=snap?1:x/dx,y<=snap?0:dy-y<=snap?1:y/dy);
        }
    }
}
