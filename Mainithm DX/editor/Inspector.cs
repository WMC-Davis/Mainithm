using System;
using System.Drawing;
using System.Drawing.Text;
using System.Linq;
using System.Windows.Forms;
using System.Globalization;

namespace Mainithm
{
    internal sealed partial class Editor
    {
        readonly Panel props=new Panel{AutoScroll=true};
        readonly NumericUpDown[] num=new NumericUpDown[10];
        readonly TextBox layerName=new TextBox(),content=new TextBox(),tint=new TextBox(),border=new TextBox();
        readonly Button fillChip=new Button(),edgeChip=new Button();
        readonly ComboBox kindBox=new ComboBox(),face=new ComboBox(),align=new ComboBox();
        readonly CheckBox heavy=new CheckBox{Text="粗体"},outline=new CheckBox{Text="外描边"};
        Label section,tip;
        Button gameFont;
        readonly Panel options=new Panel();
        void TitleAt(Control p,string title,int y){
            Lab(p,title,12,y,254,28,Accent).Font=bold;
        }
        void Input(Control p,TextBox t,int x,int y,int width,int max=128){
            t.ForeColor=Light;t.BackColor=Tile;t.BorderStyle=BorderStyle.FixedSingle;t.MaxLength=max;
            Put(p,t,x,y,width,25);
        }
        void Drop(Control p,ComboBox c,int x,int y,int w,string[] items,bool typed=false){
            c.DropDownStyle=typed?ComboBoxStyle.DropDown:ComboBoxStyle.DropDownList;
            c.ForeColor=Light;c.BackColor=Tile;c.FlatStyle=FlatStyle.Flat;
            c.Items.AddRange(items);Put(p,c,x,y,w,25);
        }
        void ValueAt(Control p,int i,string label,int x,int y,int min,int max,int width=120)
        {
            var a=num[i]=new NumericUpDown{Minimum=min,Maximum=max,BackColor=Tile,ForeColor=Light,
                BorderStyle=BorderStyle.FixedSingle,TextAlign=HorizontalAlignment.Left};
            int lw=label.Length>2?53:label.Length>1?42:26;
            Lab(p,label,x,y,lw,23,Muted);
            Put(p,a,x+lw,y,width-lw,24);
            a.ValueChanged+=delegate{
                if(syncing)return;
                int v=(int)a.Value;
                if(i<3){
                    Remember("p"+i);
                    if(i==0)Page.X=v; if(i==1)Page.Y=v; if(i==2)Page.Scale=v;
                    Changed();return;
                }
                Change("v"+i,delegate(SkinLayer l){
                    switch(i){case 3:l.X=v;break;case 4:l.Y=v;break;case 5:l.W=v;break;case 6:l.H=v;break;
                        case 7:l.Radius=v;break;case 8:l.Stroke=v;break;case 9:l.Size=v;break;}
                });
            };
        }
        void BuildInspector()
        {
            right.Controls.Add(props);props.Dock=DockStyle.Fill;
            TitleAt(props,"场景位置   /   中心坐标",8);
            ValueAt(props,0,"X",12,42,0,1920);
            ValueAt(props,1,"Y",142,42,0,1080);
            ValueAt(props,2,"缩放 %",12,75,25,200);
            Btn(props,"恢复本页内置",142,72,119,ResetPage);
            section=Lab(props,"图层属性",12,111,248,28,Accent);section.Font=bold;
            Put(props,options,0,143,269,455);
            var p=options;
            Input(p,layerName,12,1,149);
            Drop(p,kindBox,169,1,92,names);
            layerName.TextChanged+=delegate{Change("name",l=>l.Name=layerName.Text);layers.Invalidate();};
            kindBox.SelectedIndexChanged+=delegate{
                if(syncing || Layer==null || kindBox.SelectedIndex<0)return;
                string kind=kinds[kindBox.SelectedIndex];
                if(kind=="jacket" && Page.Id.StartsWith("mai.")){ReadProperties();return;}
                if(kind=="image" && Layer.Image==""){Try(ReplaceImage);ReadProperties();return;}
                Change(null,delegate(SkinLayer l){l.Kind=kind;
                    if(kind=="icon")l.Text="link";
                    if(kind=="text" && l.Text=="")l.Text="文字";
                    if(l.Size<1)l.Size=24;
                    if(kind=="line" && l.Stroke==0)l.Stroke=2;});
                ReadProperties();
            };
            ValueAt(p,3,"X",12,35,-4096,4096); ValueAt(p,4,"Y",142,35,-4096,4096);
            ValueAt(p,5,"宽",12,67,1,4096); ValueAt(p,6,"高",142,67,1,4096);
            ValueAt(p,7,"圆角",12,99,0,2048);ValueAt(p,8,"描边",142,99,0,256);
            ColorInput(tint,fillChip,"填充",131,false);ColorInput(border,edgeChip,"边框",164,true);
            content.Multiline=true;content.ScrollBars=ScrollBars.Vertical;
            content.ForeColor=Light;content.BackColor=Tile;content.BorderStyle=BorderStyle.FixedSingle;content.MaxLength=2048;
            Put(p,content,12,199,249,50);
            content.TextChanged+=delegate{Change("text",l=>l.Text=content.Text);};
            Drop(p,face,12,258,249,new string[0],true);face.DropDownWidth=Px(315);
            face.MaxLength=128;
            using(var available=new InstalledFontCollection())
                face.Items.AddRange(new[]{GameFonts.Maru,GameFonts.Rodin,GameFonts.Kaku}
                    .Concat(available.Families.Select(f=>GameFonts.Canonical(f.Name))).Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
            face.TextChanged+=delegate{Change("font",l=>l.Font=face.Text);};
            ValueAt(p,9,"字号",12,290,1,512,119);
            Drop(p,align,142,290,119,new[]{"左对齐","居中","右对齐"});
            align.SelectedIndexChanged+=delegate{if(align.SelectedIndex>=0)Change(null,l=>l.Align=new[]{"left","center","right"}[align.SelectedIndex]);};
            Put(p,heavy,12,320,72,28);
            Put(p,outline,89,320,95,28);
            outline.CheckedChanged+=delegate{
                Change(null,l=>{if(outline.Checked)l.More["effect"]="outline";else l.More.Remove("effect");});
            };
            heavy.CheckedChanged+=delegate{Change(null,l=>l.More["bold"]=heavy.Checked?"1":"0");};
            Btn(p,"换图",194,319,67,ReplaceImage);
            gameFont=Btn(p,"默认简体",12,356,79,delegate{
                var preset=originals.Find(Page.Id).Layers.Find(l=>l.Id==Layer.Id && l.Kind=="text");
                Change(null,l=>l.Font=preset==null?GameFonts.DefaultFor(Page.Id):preset.Font);
                ReadProperties();
            });
            Btn(p,"水平居中",97,356,79,delegate{Change(null,l=>l.X=(Page.Width-l.W)/2);ReadProperties();});
            Btn(p,"垂直居中",182,356,79,delegate{Change(null,l=>l.Y=(Page.Height-l.H)/2);ReadProperties();});
            tip=Lab(p,"",12,393,251,60,Muted);
            TitleAt(props,"预览样本   /   仅本机",600);
            Btn(props,"曲名与曲师",12,633,119,SampleText);
            Btn(props,"载入曲绘",142,633,119,SampleCover);
            Lab(props,"截图和预览样本不随元素包导出",12,669,253,30,Muted);
        }
        static Color Parse(string s){
            if(s.Length==7)s="#FF"+s.Substring(1);
            uint c;
            return s.Length==9 && uint.TryParse(s.Substring(1),NumberStyles.HexNumber,CultureInfo.InvariantCulture,out c)?
                Color.FromArgb(unchecked((int)c)):Color.Transparent;
        }
        void ColorInput(TextBox t,Button chip,string label,int y,bool edge){
            Lab(options,label,12,y,42,25,Muted);
            Input(options,t,54,y,147,9);
            t.TextChanged+=delegate{
                string s=t.Text;
                if(syncing || (s.Length!=7 && s.Length!=9) || s[0]!='#' || !s.Skip(1).All(Uri.IsHexDigit)) return;
                Change(edge?"edge":"fill",delegate(SkinLayer l){if(edge)l.Border=s;else l.Color=s;});
                Swatch(chip,s);
            };
            t.Leave+=delegate{if(!syncing && Layer!=null)t.Text=edge?Layer.Border:Layer.Color;};
            SetButton(options,chip,"",208,y-1,53,25,delegate{
                using(var d=new ColorDialog{FullOpen=true,Color=Parse(t.Text)})if(d.ShowDialog(this)==DialogResult.OK)
                    t.Text="#FF"+(d.Color.ToArgb()&0xffffff).ToString("X6");
            });
        }
        static void Swatch(Button b,string hex){
            var c=Parse(hex);b.BackColor=c.A==0?Tile:Color.FromArgb(255,c);b.Text=c.A==0?"透明":"";
            b.FlatAppearance.BorderSize=1;b.FlatAppearance.BorderColor=Muted;
        }
        void ReadProperties(){
            syncing=true;
            try{
                var p=Page;
                num[0].Maximum=p.ScreenW;num[1].Maximum=p.ScreenH;
                SkinLayer l=Layer??new SkinLayer();
                int[] values={p.X,p.Y,p.Scale,l.X,l.Y,l.W,l.H,l.Radius,l.Stroke,l.Size};
                for(int i=0;i<values.Length;i++)num[i].Value=Math.Max(num[i].Minimum,Math.Min(num[i].Maximum,values[i]));
                section.Text=Layer==null?"选择一个图层":l.Locked?"图层已锁定":"图层属性";
                options.Enabled=Layer!=null && !l.Locked;
                layerName.Text=l.Name;
                kindBox.SelectedIndex=Array.IndexOf(kinds,l.Kind);
                content.Text=l.Text;face.Text=l.Font;
                align.SelectedIndex=l.Align=="left"?0:l.Align=="right"?2:1;
                string b;
                heavy.Checked=!l.More.TryGetValue("bold",out b) || b!="0";
                tint.Text=l.Color;border.Text=l.Border;Swatch(fillChip,l.Color);Swatch(edgeChip,l.Border);
                bool txt=l.Kind=="text";
                outline.Checked=l.More.TryGetValue("effect",out b) && b=="outline";
                gameFont.Enabled=face.Enabled=heavy.Enabled=outline.Enabled=num[9].Enabled=txt;
                align.Enabled=txt || l.Kind=="gradient";content.Enabled=txt || l.Kind=="icon";
                tip.Text=txt?(p.Id.StartsWith("mai.")?"“默认简体”恢复舞萌字体。边框色和描边宽度控制外描边":"{song} 绑定曲名，{artist} 绑定曲师。关闭外描边后使用投影"):
                    l.Kind=="icon"?"图标名称可填 link、players、check、speaker、left 或 right":
                    l.Kind=="gradient"?"填充和边框分别指定两端颜色。右对齐使用纵向渐变":
                    "颜色格式 #AARRGGBB，前两位控制不透明度。00 透明，FF 不透明";
                left.Controls["vis"].Text=l.Visible?"隐藏":"显示";
                left.Controls["lock"].Text=l.Locked?"解锁":"锁定";
            }finally{syncing=false;}
        }
        void Change(string group,Action<SkinLayer> action){
            if(syncing || Layer==null || Layer.Locked)return;
            Remember(group);action(Layer);Changed();
        }
    }
}
