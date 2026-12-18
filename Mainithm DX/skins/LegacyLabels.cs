using System;
using System.Collections.Generic;

namespace Mainithm
{
    // Match stock labels by source release, page, layer and full value. Never
    // transliterate custom copy, artwork names or {song}/{artist} values.
    internal static class LegacyLabels
    {
        static readonly Dictionary<string,string> Old08=new Dictionary<string,string>
        {
            {"mai.0/status","招募可能！"}, {"mai.1/status","確認發起招募"},
            {"mai.2/status","等待中二準備"}, {"mai.3/status","已加入・確認開局"},
            {"mai.4/status","曲目未收録"}, {"mai.5/status","確認準備"},
            {"mai.6/status","已準備・再按 4 取消"},
            {"chu.1/action","決定・發起招募"}, {"chu.2/action","決定・取消招募"},
            {"chu.3/action","決定・開始"}, {"chu.3/status","對方已準備"},
            {"chu.4/title","舞萌聯機   按決定準備"},
            {"chu.5/message","等待舞萌房主開始"}, {"chu.5/header.title","已準備聯機"},
            {"chu.5/cancel.label","取消準備"},
            {"chu.6/action","無法發起招募"}, {"chu.6/status","無法招募"},
            {"chu.7/action","請稍候"}, {"chu.7/status","正在開始"},
            {"chu.8/message","是否和舞萌玩家一起挑戰這首樂曲？"},
            {"chu.8/header.title","舞萌發來聯機邀請"}, {"chu.8/accept.label","確認"},
            {"chu.9/title","已選擇招募樂曲"}, {"chu.9/action","決定・選擇難度"},
            {"chu.10/title","舞萌聯機"}, {"chu.10/song","暫無招募"},
            {"chu.10/action","等待舞萌發起招募"},
            {"chu.11/title","本機未找到樂曲"}, {"chu.11/action","左・返回選曲"},
            {"chu.12/action","ジャンル切替・選曲"}, {"chu.13/header.title","舞萌發來聯機邀請"}
        };
        static readonly Dictionary<string,string> Old07=new Dictionary<string,string>
        {
            {"mai.5/status","确认准备 / READY"}, {"mai.7/status","曲目不符 / CHECK SONG"},
            {"chu.12/action","ジャンル切替  ·  查看乐曲"}
        };
        internal static void Upgrade(Version source,string page,SkinLayer seed,SkinLayer layer)
        {
            if(source.Major!=0 || (source.Minor!=7 && source.Minor!=8)) return;
            string id=page+"/"+layer.Id;
            string old;
            if(source.Minor==8)
            {
                if(page=="chu.5" && layer.Id.StartsWith("cancel.",StringComparison.Ordinal) &&
                   layer.Name==seed.Name.Replace("取消准备","取消準備")) layer.Name=seed.Name;
                if(page=="chu.8" && layer.Id.StartsWith("accept.",StringComparison.Ordinal) &&
                   layer.Name==seed.Name.Replace("确认","確認")) layer.Name=seed.Name;
                if(layer.Kind!="text") return;
                if(page.StartsWith("mai.",StringComparison.Ordinal) && layer.Id=="title")
                    old="中二聯機";
                else if((page=="chu.1" || page=="chu.2" || page=="chu.3" || page=="chu.6" || page=="chu.7")
                        && (layer.Id=="badge" || layer.Id=="title"))
                    old=layer.Id=="title"?"舞萌聯機":"MATCHING";
                else if(!Old08.TryGetValue(id,out old)) return;
            }
            else if(!Old07.TryGetValue(id,out old)) return;
            if(layer.Text==old) layer.Text=seed.Text;
        }
    }
}
