using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using MelonLoader;

namespace Mainithm.Maimai
{
    // Load once on this cabinet. Looking up the side card must not wait for a
    // LAN round trip or borrow a previous song's rejection.
    internal static class TrackPolicy
    {
        static readonly Dictionary<int,int> Slots=new Dictionary<int,int>();
        static int revision;
        static Bridge source;
        static HashSet<int> available;
        internal static void Sync(Bridge pipe)
        {
            if(!ReferenceEquals(source,pipe)){
                source=pipe;revision=0;available=null;
            }
            if(pipe==null)return;
            bool changed;
            var ids=pipe.ReadAvailability(ref revision,out changed);
            if(changed) available=ids==null?null:new HashSet<int>(ids);
        }
        static TrackPolicy()
        {
            try
            {
                using(var file=typeof(TrackPolicy).Assembly.GetManifestResourceStream("Mainithm.TrackPolicy.tsv"))
                using(var input=new StreamReader(file,Encoding.UTF8))
                {
                    string row;
                    while((row=input.ReadLine())!=null) {
                        string[] f=row.Split('\t');
                        if(f.Length!=4) throw new InvalidDataException("Track policy");
                        foreach(string id in f[0].Split(',')) Slots.Add(Int32.Parse(id),f[2]=="cut"?8:1);
                    }
                }
            }
            catch(Exception e) {
                Slots.Clear();
                MelonLogger.Warning("[Mainithm] Missing track policy: "+e.Message);
            }
        }
        internal static int Slot(int id)
        {
            int result;
            if(id<=0)return 4;
            // Never let a temporary opt-in restore a known incompatible cut.
            bool known=Slots.TryGetValue(id,out result);
            if(known && result==8)return 8;
            return (available!=null?available.Contains(id):known)?1:4;
        }
        internal static bool CanOffer(int id){return Slot(id)==1;}
    }
}
