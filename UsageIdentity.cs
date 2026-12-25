using System;
using System.IO;
using System.Text;
using System.Security.Cryptography;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace AgentQuota
{
    // Local-only identity binding. Deserialization ignores all unrelated CLI fields.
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
        internal sealed class Key
        {
            public string Org,Scope;
            internal static Key Create(string user,string organization)
            {
                Guid a,b;
                if(!Guid.TryParseExact(user,"D",out a)||!Guid.TryParseExact(organization,"D",out b)||
                    a==Guid.Empty||b==Guid.Empty)return null;
                string pair="desktop-usage-v3|"+a.ToString("D")+"|"+b.ToString("D");
                using(var hash=SHA256.Create())
                {
                    var bytes=hash.ComputeHash(Encoding.UTF8.GetBytes(pair));
                    return new Key {Org=b.ToString("D"),Scope=BitConverter.ToString(bytes).Replace("-","").ToLowerInvariant()};
                }
            }
        }
        internal static Key Parse(Stream json)
        {
            var raw=(CliIdentity)new DataContractJsonSerializer(typeof(CliIdentity)).ReadObject(json);
            if(raw==null||raw.Account==null)return null;
            return Key.Create(raw.Account.User,raw.Account.Org);
        }
        internal static string ScopeFrom(Stream json)
        {
            var key=Parse(json);
            return key==null?null:key.Scope;
        }
        internal static Key Current()
        {
            try
            {
                if(!String.IsNullOrEmpty(Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR")))return null;
                var home=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if(String.IsNullOrEmpty(home)||!Path.IsPathRooted(home)||home.StartsWith(@"\\"))return null;
                var file=Path.Combine(home,".claude.json");
                if(File.Exists(Path.Combine(home,".claude",".claude.json")) ||
                   (File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)return null;
                using(var s=File.Open(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                    return s.Length>2 && s.Length<=8388608 ?Parse(s):null;
            }
            catch(Exception){return null;}
        }
    }
}
