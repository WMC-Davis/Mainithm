using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace Mainithm
{
    internal sealed class Song
    {
        internal readonly string Title;
        internal readonly int A, B, Chu;
        internal readonly string Audio;
        internal bool Blocked { get {return Audio=="cut";} }
        internal string Advice {
            get {
                if(Blocked) return "音源不同，无法拼机";
                if(Audio=="trial") return "临时拼机，未核对音源";
                if(Audio=="missing") return "本机音频文件不全，请核对机台";
                if(Audio=="review") return "剪辑待核验，建议先试播";
                if(Audio=="range") return "两端起点差异较大，可能不同步";
                string label=Audio=="tail"?"主体匹配，尾段长度不同":"主体匹配";
                return label;
            }
        }
        Song(string line,string verdict)
        {
            var f = line.Split('\t');
            var ids = f[1].Split(',');
            Title=f[0]; A=int.Parse(ids[0]); B=int.Parse(ids[ids.Length-1]); Chu=int.Parse(f[2]);
            var fields=verdict.Split('\t');
            if(fields.Length!=4 || fields[0]!=f[1] || fields[1]!=f[2] ||
                !new[]{"cut","ok","tail","review","missing","range"}.Contains(fields[2]))
                throw new InvalidDataException("曲库与音频复核表不匹配");
            Audio=fields[2];
            // The last column is historical measurement data, never a playback offset.
            int measured=int.Parse(fields[3]);
            if(Math.Abs((long)measured)>2000 || measured!=0 && Audio!="ok" && Audio!="tail") throw new InvalidDataException("无效的音频复核记录");
        }
        // The approved manifest never changes. Network sessions replace the
        // visible list in one assignment, leaving active readers untouched.
        internal static readonly Song[] BuiltIn = Load().ToArray();
        static volatile List<Song> live = new List<Song>(BuiltIn);
        internal static List<Song> List { get { return live; } }
        internal static void SetLive(Song[] allowed)
        {
            live = new List<Song>(allowed ?? BuiltIn);
        }
        internal Song(string title,int first,int last,int chu,Song source)
        {
            Title=title; A=first; B=last; Chu=chu;
            Audio=source==null ? "trial" : source.Audio;
        }
        static List<Song> Load()
        {
            var lines = Encoding.UTF8.GetString(Package.Resource("songs.tsv")).Split('\n');
            var rows=lines.Where(l=>l.Trim().Length>0).ToArray();
            var audio=Encoding.UTF8.GetString(Package.Resource("audio.tsv")).Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);
            if(audio.Length!=rows.Length)throw new InvalidDataException("音频复核表有缺行");
            return rows.Select((l,i)=>new Song(l.Trim(),audio[i])).ToList();
        }
        internal static string SearchKey(string text)
        {
            return text.Trim().Normalize(NormalizationForm.FormKC).ToLowerInvariant().Replace('ø','o');
        }
        internal static Song ByTitle(string text)
        {
            string wanted=text.Trim();
            var snapshot=List;
            var direct=snapshot.Where(x=>string.Equals(x.Title,wanted,StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
            if(direct.Count!=0) return direct.Count==1 ? direct[0] : null;
            // Aliases are for typed input only. Never use them for ID routing.
            string key=SearchKey(wanted);
            var hits=snapshot.Where(x=>SearchKey(x.Title)==key).Take(2).ToList();
            return hits.Count==1 ? hits[0] : null;
        }
        internal static Song Find(int id) { return List.Find(x=>x.A==id || x.B==id); }
        internal static Song FromChu(int id) { return List.Find(x=>x.Chu==id); }
        public override string ToString() { return Title; }
    }

    internal static class Package
    {
        internal static byte[] Resource(string name)
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            using (var ms = new MemoryStream()) { s.CopyTo(ms); return ms.ToArray(); }
        }
        static string Hash(Stream s)
        {
            using(var sha=SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(s)).Replace("-","");
        }
        static string Hash(string file) { using(var s=File.OpenRead(file)) return Hash(s); }
        static string Name(bool mai) { return mai ? "Mainithm.Mai.dll" : "Mainithm.Chu.dll"; }
        static string[] AllowedChu = {
            "CC56FAD0CB0918561B28A12B8F3724416B7290640E767544955E7373FE1DFE41",
            "071F8397B4E41EDA0AE986106C756A8277C3A33D0639F7CD49A86854D041DED2",
            "43B0E88A98C2F23F0ADD4E8CCF5C8D50F96D2534F4FF6B34DB3F62C21FFFD1D8",
            "0897640A4C991FB6FB4F1CEFA17EB2A5C8156DDB1D04BBCDD5A7E19B517E3326"
        };
        static string[] Loaders = {
            "13C630767E9B03C00B8F18EA592B174ED60D86A159E74989469E0249425C1F72",
            "28BB723D5B47C4320B74CE9E45693455C318349ED046BC6F4B25B82C27ADBA3D"
        };
        internal static string Folder(string input,bool mai)
        {
            if(string.IsNullOrWhiteSpace(input)) throw new IOException("请选择游戏目录");
            var dir=Path.GetFullPath(input.Trim().Trim('"'));
            if(File.Exists(dir)) dir=Path.GetDirectoryName(dir);
            if(File.Exists(Path.Combine(dir,mai?"Sinmai.exe":"chusanApp.exe"))) return dir;
            return Path.Combine(dir,mai?"Package":"bin");
        }
        internal static void Validate(string root,bool mai)
        {
            if(mai)
            {
                if(!File.Exists(Path.Combine(root,"Sinmai.exe")) ||
                   !File.Exists(Path.Combine(root,@"MelonLoader\net35\MelonLoader.dll")) ||
                   !File.Exists(Path.Combine(root,@"MelonLoader\net35\0Harmony.dll")))
                    throw new IOException("请选含 Sinmai.exe 和 MelonLoader/net35 的 Package");
                if(Hash(Path.Combine(root,@"Sinmai_Data\Managed\Assembly-CSharp.dll")) !=
                    "DC0E46A4133D4EE4781BA6DEB2FE30063DD3F82EE91C31A5A8A7E61E644D9446")
                    throw new IOException("舞萌程序集不匹配，当前仅支持已核对的 1.70");
            }
            else
            {
                if(!File.Exists(Path.Combine(root,"chusanApp.exe"))) throw new IOException("请选择含 chusanApp.exe 的 bin");
                if(!AllowedChu.Contains(Hash(Path.Combine(root,"chusanApp.exe"))))
                    throw new IOException("中二 EXE 指纹不匹配，已停止安装");
                string loader=Path.Combine(root,"winhttp.dll");
                if(!File.Exists(loader) || !File.Exists(Path.Combine(root,"AppleChu.toml")) || !Loaders.Contains(Hash(loader)))
                    throw new IOException("需要已核对的 AppleChu 2.50 覆盖包环境。仅有 segatools 无法加载此 Mod");
            }
        }
        internal static string Install(string input,bool mai,bool remove)
        {
            string root=Folder(input,mai);
            if(Process.GetProcessesByName(mai?"Sinmai":"chusanApp").Length!=0)
                throw new IOException("请先退出本机游戏");
            if(!remove) Validate(root,mai);
            var folder=Path.Combine(root,mai?"Mods":"mods");
            var file=Path.Combine(folder,Name(mai));
            byte[] data=Resource(Name(mai));
            if(File.Exists(file))
            {
                string existing=Hash(file);
                if(existing!=Hash(new MemoryStream(data)))
                {
                    string old=mai?"5A553DA5225CB2200AE367AF8BF6D430EF866FE1CED5125793D432F9D41C67AC":
                        "D4C24A2A501746433E5F3CBD0794F0D924930CDBE47EBC429498086CAA4C46A4";
                    string prev=mai?"9D2549EA29F3D40CC8693E7192EFB145F990242475B34FF7A18B47EC653C5EA2":
                        "51D781C378AAB6D98559D2D03C8E59CD9BB00DC78AA01FE5FF63ED2E3AD982BF";
                    string v4=mai?"D5AA64EAECA98256BFB522436173AF49DEA9CEBB763B2BE65D4C0E2E17151FED":
                        "B5EFFF0D0D7478D3B2F0B0DA91FCBB5BEDB399A51C0CCB4D763C30EBE22E8E78";
                    string v5=mai?"1E6D31364FA551C433B238B428F89106D78282F1030D257001CB87AA16FB24E7":
                        "18154F0FA0336FAC1CEF6E7F1BFC771C8BB67A7D96BF39634C582A15F411ECF8";
                    string v6=mai?"C0C012CB097643ACA5C77ECB5277F0A978F27EBE10DE3380F8E27ECABF396BD4":
                        "63F3415F511DEC3537F15FC8E9E883901A03012C18C8D35B805FAA86B572BC82";
                    string v7=mai?"72310FC06416B595B6EB9F32FBCDA36101FB5351F24D21CE1E6453554306A99C":
                        "66D4862DA1DB813346120F4A9F098192CF130B7C83A1DEF5A524BE790647BF16";
                    string v8=mai?"4DA0A6E39936FCD372AB8C7913E099E52DC232FCD177A2C10945F28AE764FE4F":
                        "56E59692152CA4BC8E25D0C81008640160AA448F71D19C1F39E937EF72A73322";
                    string v161=mai?"F7AF94A97E325DC1A9A97B90A10736868DDE127E960D3719224216B466A2350C":
                        "F8F003EB6DA6FF1AAD6E00965657BF3780CAC6EC7DB53253DCA78D282A4EFCA4";
                    string v160=mai?"6514C0C038FE8111C7EF719214C8B4ABB512298B39401257DE74307D3039F02B":
                        "2AB7CFB2559A9E27720663B6F648A3EC0F40DC5A7695AE76A6AA99C466FF1800";
                    string v150=mai?"A46123A5FD3584D3984A0901668F63D0F4A76A7F78B96731C52CE7C300C9267F":
                        "308EEBFB4B49D23A4EFDAD379A9F5A0F3688E3A19819CE820196C0019FAD57E2";
                    string v142=mai?"0E88A8F851CE8D23D0FDE09BB8F8CBF634E758336F3008675ACAD89DC3CA5834":
                        "833E84EA8C0536999A5A94842530A80934F30F3D69A55F972501FBE6201D15E2";
                    string v141=mai?"864687F07CABEF7A4C7D09B237CA6CF4B64D40DC9399086591189A1D32D246AD":
                        "738D26E3AA6BD48D3D9B5B22E9F9E6AFEFFCB7B16D3F7EC193F21AEE89E370D0";
                    string v14=mai?"D1B8A81A96431D7B8F6E0824AA26F42E359CE8E9DA5D7543CB67DAE086074D2E":
                        "329DC41B1EEC209079DBC7B8005371A9C24C9C9A975E292EE8504D53C1AEDAE3";
                    string v13=mai?"EB27938031372BDD03DAAE380E35A9FD90CF3A25F0E0016EB5C700549C7E9F33":
                        "B27DAB332E0ACE0D35C5860CE10D8A8F3D7D5E049F1F799C6F2AB27CD4EE73AC";
                    string v121=mai?"B13BC6CFDF242E51A14581BC9249E772AEE8658B526CE180CA3327256CFFFC63":
                        "E62DFCAD90734FCCCFD468D208CC44B03D6156283BFC66D3C50A8E63E33664FD";
                    string v12=mai?"7720E4C310184B66A18ED6D822010B1B76A9E93CE145AF16AF419E206D8F6017":
                        "F8EDA756D1D104F160854CC64C536BCAA0F82EB6B0CC9BC350B0796A8F18B3B0";
                    string v11=mai?"4DB40435632259C3CCE32F0B580BF74F0374BE85C0747932C208100F085FA597":
                        "CE02453B96B330F0D99EB9C9F491F7F798C8BD02C6A317DC0E148D457185D978";
                    string v10=mai?"E016E87BE66686FE64686A1AA46F51C5D754361436921721A9D7EB73B28277FC":
                        "C0D0E56926BC54D1F2548A148B012C9FEA8608D11E198E88D6A6E10DD45C3AC8";
                    string v9=mai?"BEBDF0BF3D8D8BACDFAB0B6730CFA665EFC0516992321D0938C413F3A756B2D6":
                        "E3AB8FC4DC1DFEE15CE660D845478D51D055A09BD88282A7CDF228950513775C";
                    if(remove || (existing!=old && existing!=prev && existing!=v4 && existing!=v5 && existing!=v6 && existing!=v7 && existing!=v8 && existing!=v9 && existing!=v10 && existing!=v11 && existing!=v12 && existing!=v121 && existing!=v13 && existing!=v14 && existing!=v141 && existing!=v142 && existing!=v150 && existing!=v160 && existing!=v161)) throw new IOException("同名 DLL 内容不同，为保留原文件，请先移走它");
                    string tmp=file+"."+Guid.NewGuid().ToString("N");
                    try { File.WriteAllBytes(tmp,data); File.Replace(tmp,file,tmp+(existing==v161?".v0161.bak":existing==v160?".v0160.bak":existing==v150?".v0150.bak":existing==v142?".v0142.bak":existing==v141?".v0141.bak":existing==v14?".v0140.bak":existing==v13?".v0130.bak":existing==v121?".v0121.bak":existing==v12?".v0120.bak":existing==v11?".v0110.bak":existing==v10?".v0100.bak":existing==v9?".v090.bak":existing==v8?".v080.bak":existing==v7?".v070.bak":existing==v6?".v060.bak":existing==v5?".v050.bak":existing==v4?".v040.bak":existing==prev?".v030.bak":".v020.bak")); }
                    finally { if(File.Exists(tmp)) File.Delete(tmp); }
                    return file;
                }
                if(remove) File.Delete(file);
            }
            else if(!remove)
            {
                Directory.CreateDirectory(folder);
                string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
                try { File.WriteAllBytes(temp,data); File.Move(temp,file); }
                finally { if(File.Exists(temp)) File.Delete(temp); }
            }
            return file;
        }
        internal static string DefaultStart(string dir,bool mai)
        {
            foreach(string s in new[]{"启动.bat","start.bat","start.cmd"})
                if(File.Exists(Path.Combine(dir,s))) return Path.Combine(dir,s);
            return "";
        }
    }
}
