using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace Mainithm
{
    // One password for the desktop and its admin page. Nothing from this
    // file is copied into the game profile, the pairing link or the ZIP.
    internal sealed class AdminSettings
    {
        sealed class Options {
            public int Format=1;
            public bool Enabled=false,RequireCode=false,AllowQueue=true,AllowJump=true,KeepAlive=true;
            public int DetailFlags=0,AccessRevision=0,Generation=0;
            public string Adapter="",Salt="",Verifier="",Mai="",Chu="";
        }
        volatile Options options;
        readonly object edit=new object();
        readonly string path;
        static readonly byte[] Purpose=Encoding.UTF8.GetBytes("Mainithm/Admin/v1");
        internal int Generation {get{return options.Generation;}}
        internal int AccessRevision {get{return options.AccessRevision;}}
        internal int ReadAccess(out bool code,out bool jump,out bool queue){
            var o=options;
            code=o.Enabled && o.RequireCode;jump=!o.Enabled || o.AllowJump;queue=!o.Enabled || o.AllowQueue;
            return o.AccessRevision;
        }
        internal bool Enabled {get{return options.Enabled;}}
        internal bool HasPassword {get{return options.Verifier!="";}}
        internal bool RequireCode {get{var o=options;return o.Enabled && o.RequireCode;}}
        internal bool AllowJump {get{var o=options;return !o.Enabled || o.AllowJump;}}
        internal bool AllowQueue {get{var o=options;return !o.Enabled || o.AllowQueue;}}
        internal bool KeepAlive {get{return options.KeepAlive;}}
        internal string Adapter {get{return options.Adapter;}}
        internal int DetailFlags {get{return options.DetailFlags;}}
        internal string PlayerKey(bool mai){return mai?options.Mai:options.Chu;}
        internal static byte[] Bytes(int count){
            var b=new byte[count];
            using(var rng=RandomNumberGenerator.Create())rng.GetBytes(b);
            return b;
        }
        internal static string Secret(){
            return Convert.ToBase64String(Bytes(24)).Replace('/','_').Replace('+','-');
        }
        internal AdminSettings(string folder){
            path=folder==null?null:Path.Combine(folder,"Cabinet.dat");
            if(path==null || !File.Exists(path)){
                options=new Options{Mai=Secret(),Chu=Secret()};
                if(path!=null)Save(options);
                return;
            }
            try{
                byte[] plain=ProtectedData.Unprotect(File.ReadAllBytes(path),Purpose,DataProtectionScope.CurrentUser);
                var v=new JavaScriptSerializer().Deserialize<Options>(Encoding.UTF8.GetString(plain));
                if(v==null || v.Format!=1 || v.Mai.Length!=32 || v.Chu.Length!=32 ||
                    (v.Enabled && v.Verifier.Length==0) || v.DetailFlags<0 || v.DetailFlags>3)
                    throw new InvalidDataException();
                options=v;
            }catch(Exception e){
                throw new InvalidDataException("无法读取本机管理设置。请使用原 Windows 账户，确认 Cabinet.dat 可读取",e);
            }
        }
        void Save(Options value){
            if(path!=null){
                byte[] data=Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(value));
                string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
                try{
                    File.WriteAllBytes(temp,ProtectedData.Protect(data,Purpose,DataProtectionScope.CurrentUser));
                    if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);
                }finally{if(File.Exists(temp))File.Delete(temp);}
            }
            options=value;
        }
        void Update(Action<Options> mutation){
            lock(edit){
                var js=new JavaScriptSerializer();
                var next=js.Deserialize<Options>(js.Serialize(options));
                mutation(next);Save(next);
            }
        }
        static byte[] Derive(string secret,byte[] salt){
            using(var hash=new Rfc2898DeriveBytes(secret,salt,210000,HashAlgorithmName.SHA256))
                return hash.GetBytes(32);
        }
        internal bool Verify(string password){
            var o=options;
            if(String.IsNullOrEmpty(password) || password.Length>128 || o.Verifier=="")return false;
            byte[] expected=Convert.FromBase64String(o.Verifier),actual=Derive(password,Convert.FromBase64String(o.Salt));
            if(expected.Length!=actual.Length)return false;
            int diff=0;
            for(int i=0;i<actual.Length;i++)diff|=actual[i]^expected[i];
            var current=options;
            return diff==0 && o.Salt==current.Salt && o.Verifier==current.Verifier;
        }
        internal void SetPassword(string oldPassword,string newPassword){
            if(String.IsNullOrWhiteSpace(newPassword) || newPassword.Length<8 || newPassword.Length>128)
                throw new ArgumentException("请设置 8 至 128 个字符的管理员密码");
            lock(edit){
                if(HasPassword && !Verify(oldPassword))throw new ArgumentException("原管理员密码不正确");
                byte[] salt=Bytes(24),digest=Derive(newPassword,salt);
                Update(o=>{o.Salt=Convert.ToBase64String(salt);o.Verifier=Convert.ToBase64String(digest);o.Generation++;});
            }
        }
        internal void SetEnabled(bool enabled,string password){
            lock(edit){
                if(!HasPassword || !Verify(password))throw new ArgumentException("请先设置并确认管理员密码");
                Update(o=>{o.Enabled=enabled;o.Generation++;});
            }
        }
        internal void SetDetails(int flags){Update(o=>o.DetailFlags=flags&3);}
        internal void SetStartup(bool keepAlive,string adapter){
            if(KeepAlive!=keepAlive || Adapter!=adapter)Update(o=>{o.KeepAlive=keepAlive;o.Adapter=adapter??"";});
        }
        internal bool SetAccess(int revision,bool requireCode,bool allowJump,bool allowQueue){
            lock(edit){
                if(!Enabled || revision!=AccessRevision)return false;
                Update(o=>{o.RequireCode=requireCode;o.AllowJump=allowJump;o.AllowQueue=allowQueue;o.AccessRevision++;});
                return true;
            }
        }
        internal void ToggleAccess(int index){
            Update(o=>{
                if(index==0)o.RequireCode=!o.RequireCode;
                else if(index==1)o.AllowJump=!o.AllowJump;
                else if(index==2)o.AllowQueue=!o.AllowQueue;
                else throw new ArgumentOutOfRangeException("index");
                o.AccessRevision++;
            });
        }
        internal void Rotate(bool mai){
            Update(o=>{if(mai)o.Mai=Secret();else o.Chu=Secret();});
        }
    }
}
