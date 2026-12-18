using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Mainithm
{
    internal sealed partial class MainWindow
    {
        ChoicePopup choices;
        void CloseChoices(){
            if(choices!=null)choices.Close();
        }
        void ShowQueueMenu(Button manage,Action call,Action offerSong,Action skipSong,Action finishGame){
            bool open=choices!=null && choices.AnchorControl==manage;
            CloseChoices();
            if(open || !manage.Enabled || !manage.Visible)return;
            viewport.FinishScroll();
            manage.Focus();
            choices=new ChoicePopup(this,manage,new[]{call,offerSong,skipSong,finishGame});
            choices.Populate(false);
            manage.Invalidate();
        }
        void PrepareControlStyles(){
            tip.SetToolTip(dark,"深色模式");
            LocationChanged+=delegate{CloseChoices();};
            Resize+=delegate{CloseChoices();};
            Deactivate+=delegate{CloseChoices();};
            motionTimer.Tick+=AdvanceMotion;
            PrepareTrim();
        }
        void ReleaseControlStyles(){
            EndThemeTransition();
            themeTimer.Dispose();
            CloseChoices();
            motionTimer.Dispose();
        }

        // Preserve the real numeric editor, range checks, arrow keys and wheel.
        // Replace just the tiny system spinner with a pair of larger targets.
        void PrepareTrim(){
            var edit=trim.Controls.OfType<TextBox>().First();
            Control spinner=trim.Controls.Cast<Control>().First(c=>c!=edit);
            spinner.Hide();
            trim.TextAlign=HorizontalAlignment.Center;
            var minus=new Step(this,false);
            var plus=new Step(this,true);
            trim.Controls.AddRange(new Control[]{minus,plus});
            minus.BringToFront();plus.BringToFront();
            var frame=new TrimEdit(this);
            if(edit.IsHandleCreated)frame.AssignHandle(edit.Handle);
            EventHandler arrange=delegate{
                int w=trim.ClientSize.Width,h=trim.ClientSize.Height;
                int side=frame.Inset;
                spinner.Hide();
                minus.SetBounds(0,0,side,h);plus.SetBounds(w-side,0,side,h);
                edit.SetBounds(side,Math.Max(0,(h-edit.Height)/2),Math.Max(1,w-2*side),edit.Height);
            };
            edit.HandleCreated+=delegate{frame.AssignHandle(edit.Handle);arrange(null,null);};
            trim.Resize+=arrange;trim.FontChanged+=arrange;trim.HandleCreated+=arrange;
            arrange(null,null);
        }
        // UpDownBase repositions its inner editor after Layout on handle
        // creation and font changes. Keep it between the two step buttons.
        sealed class TrimEdit : NativeWindow
        {
            readonly MainWindow owner;
            internal TrimEdit(MainWindow owner){this.owner=owner;}
            internal int Inset {get{return Math.Min(owner.Px(25),Math.Max(1,(owner.trim.ClientSize.Width-owner.Px(47))/2));}}
            protected override void WndProc(ref Message m){
                if(m.Msg==0x46 && m.LParam!=IntPtr.Zero){ // WM_WINDOWPOSCHANGING
                    int offset=2*IntPtr.Size;
                    Marshal.WriteInt32(m.LParam,offset,Inset);
                    Marshal.WriteInt32(m.LParam,offset+8,Math.Max(1,owner.trim.ClientSize.Width-2*Inset));
                }
                base.WndProc(ref m);
            }
        }
        sealed class Step : Control
        {
            readonly MainWindow owner;
            readonly bool plus;
            readonly Timer repeat=new Timer();
            bool over;
            internal Step(MainWindow owner,bool plus){
                this.owner=owner;this.plus=plus;
                SetStyle(ControlStyles.Selectable,false);
                DoubleBuffered=true;TabStop=false;Cursor=Cursors.Hand;
                AccessibleRole=AccessibleRole.PushButton;
                AccessibleName=plus?"增加补偿":"减少补偿";
                owner.tip.SetToolTip(this,AccessibleName+" 1 ms，按住 Shift 调整 10 ms");
                repeat.Tick+=delegate{
                    repeat.Interval=72;
                    if(over && Capture)Change();
                };
            }
            protected override void Dispose(bool disposing){
                if(disposing)repeat.Dispose();
                base.Dispose(disposing);
            }
            void Change(){
                var field=owner.trim;
                decimal step=(ModifierKeys & Keys.Shift)!=0?10:1;
                field.Value=Math.Max(field.Minimum,Math.Min(field.Maximum,field.Value+(plus?step:-step)));
            }
            protected override void OnMouseDown(MouseEventArgs e){
                base.OnMouseDown(e);
                if(e.Button!=MouseButtons.Left)return;
                owner.trim.Focus();Capture=true;Change();repeat.Interval=425;repeat.Start();Invalidate();
            }
            protected override void OnMouseCaptureChanged(EventArgs e){
                if(!Capture)repeat.Stop();
                Invalidate();base.OnMouseCaptureChanged(e);
            }
            protected override void OnMouseEnter(EventArgs e){over=true;Invalidate();base.OnMouseEnter(e);}
            protected override void OnMouseLeave(EventArgs e){over=false;Invalidate();base.OnMouseLeave(e);}
            protected override void OnPaint(PaintEventArgs e){
                var g=e.Graphics;var p=owner.palette;
                g.SmoothingMode=SmoothingMode.AntiAlias;
                g.Clear(p.Field);
                bool active=Enabled && over;
                Solid(g,active?p.Tint:p.Soft,new Rectangle(0,0,Width-1,Height-1),owner.Px(6),Color.Empty);
                float x=Width*.5f,y=Height*.5f,r=Math.Min(x,y)*.43f;
                using(var pen=new Pen(active?p.Lemon:Enabled?p.Ink:p.Track,Math.Max(1.5f,owner.Px(2)*.8f))){
                    pen.StartCap=pen.EndCap=LineCap.Round;
                    g.DrawLine(pen,x-r,y,x+r,y);
                    if(plus)g.DrawLine(pen,x,y-r,x,y+r);
                }
            }
        }

        // Keep the WinForms model and native edit child (IME, paste, caret).
        // The selection face and list window are completely drawn here. In
        // particular, do not let a native hot/pressed arrow paint over ours.
        sealed class ChoiceFrame : NativeWindow
        {
            const int ShowList=0x14f,IsDropped=0x157;
            [StructLayout(LayoutKind.Sequential)]
            struct NativeRect {public int Left,Top,Right,Bottom;}
            [StructLayout(LayoutKind.Sequential)]
            struct ComboInfo {
                public int Size;
                public NativeRect Item,Button;
                public int ButtonState;
                public IntPtr Combo,Edit,List;
            }
            [DllImport("user32.dll")]static extern bool GetComboBoxInfo(IntPtr handle,ref ComboInfo info);
            internal static IntPtr Editor(ComboBox field,out Rectangle bounds){
                bounds=Rectangle.Empty;
                var info=new ComboInfo{Size=Marshal.SizeOf(typeof(ComboInfo))};
                if(!field.IsHandleCreated || field.DropDownStyle!=ComboBoxStyle.DropDown ||
                   !GetComboBoxInfo(field.Handle,ref info) || info.Edit==IntPtr.Zero)return IntPtr.Zero;
                var item=info.Item;
                bounds=Rectangle.FromLTRB(item.Left,item.Top,item.Right,item.Bottom);
                return info.Edit;
            }
            readonly MainWindow owner;
            readonly ComboBox field;
            internal ChoiceFrame(MainWindow owner,ComboBox field){
                this.owner=owner;this.field=field;
                if(field==owner.ip)owner.SetHint(field,String.Empty);
                field.HandleDestroyed+=Hide;
                field.Leave+=Hide;field.VisibleChanged+=Hide;field.EnabledChanged+=Hide;
                field.Enter+=delegate{field.Invalidate();};
                field.TextChanged+=delegate{field.Invalidate();};
                field.KeyDown+=delegate(object sender,KeyEventArgs e){
                    if((e.KeyCode==Keys.F4 && !e.Alt) || (e.Alt && (e.KeyCode==Keys.Down || e.KeyCode==Keys.Up))){
                        Toggle();e.SuppressKeyPress=true;
                    }
                };
                if(field==owner.song)field.TextUpdate+=delegate{
                    if(!field.ContainsFocus)return;
                    if(field.Text.Trim().Length==0)Hide(null,null);
                    else Open(true);
                };
            }
            bool Opened {get{return owner.choices!=null && owner.choices.Combo==field;}}
            void Hide(object sender,EventArgs args){
                if(Opened)owner.CloseChoices();
                field.Invalidate();
            }
            void Toggle(){if(Opened)owner.CloseChoices();else Open(false);}
            void Open(bool search){
                if(!field.Enabled || !field.Visible || field.Items.Count==0)return;
                if(!Opened){
                    owner.CloseChoices();
                    owner.viewport.FinishScroll();
                    field.Focus();
                    owner.choices=new ChoicePopup(owner,field);
                }
                owner.choices.Populate(search);
                field.Invalidate();
            }
            protected override void WndProc(ref Message m){
                if(owner.ready && !field.IsDisposed){
                    switch(m.Msg){
                        case 0x201:case 0x203: // mouse / double click
                            if(field==owner.mode){
                                owner.PickMode((short)m.LParam.ToInt64(),field.Width);
                                return;
                            }
                            if(field.DropDownStyle==ComboBoxStyle.DropDown && field.Items.Count==0){
                                // A remote host address has no drop-down; its
                                // right padding works like the end of the edit.
                                if(field.Focus())field.Select(field.Text.Length,0);
                                return;
                            }
                            Toggle();return;
                        case ShowList:
                            if(m.WParam!=IntPtr.Zero)Open(false);else Hide(null,null);
                            m.Result=new IntPtr(1);return;
                        case IsDropped:
                            m.Result=Opened?new IntPtr(1):IntPtr.Zero;return;
                        case 0x200:case 0x2a3: // no native hot tracking
                            return;
                        case 0xf: // WM_PAINT
                            if(field.IsHandleCreated && field.Width>0 && field.Height>0){
                                PaintData paint;
                                IntPtr dc=BeginPaint(Handle,out paint);
                                try{
                                    if(dc!=IntPtr.Zero)using(var g=Graphics.FromHdc(dc))owner.DrawChoice(g,field);
                                }finally{EndPaint(Handle,ref paint);}
                                return;
                            }
                            break;
                        case 0x317:case 0x318: // WM_PRINT, WM_PRINTCLIENT
                            base.WndProc(ref m);
                            if(m.WParam!=IntPtr.Zero && field.Width>0 && field.Height>0)
                                using(var g=Graphics.FromHdc(m.WParam))owner.DrawChoice(g,field);
                            return;
                    }
                }
                base.WndProc(ref m);
            }
        }
        // Native cues and disabled combo edits use fixed system colours.
        // While editing, keep text, IME, clipboard and caret entirely native.
        void SetHint(Control field,string text){
            if(text.Length!=0)field.AccessibleDescription=text;
            var hint=new HintFrame(this,field,text);
            field.HandleCreated+=delegate{hint.Attach();};
            if(field.IsHandleCreated)hint.Attach();
            field.GotFocus+=delegate{field.Invalidate(true);};
            field.LostFocus+=delegate{field.Invalidate(true);};
            field.EnabledChanged+=delegate{field.Invalidate(true);};
            field.TextChanged+=delegate{if(field.Text.Length==0)field.Invalidate(true);};
        }
        sealed class HintFrame : NativeWindow {
            readonly MainWindow owner;
            readonly Control field;
            readonly string hint;
            internal HintFrame(MainWindow owner,Control field,string hint){
                this.owner=owner;this.field=field;this.hint=hint;
            }
            internal void Attach(){
                // A ComboBox owns a separate EDIT window, recreated together
                // with the combo. The placeholder must paint inside that HWND.
                var combo=field as ComboBox;
                Rectangle edit;
                IntPtr target=combo==null?field.Handle:ChoiceFrame.Editor(combo,out edit);
                if(Handle==target)return;
                if(Handle!=IntPtr.Zero)ReleaseHandle();
                if(target!=IntPtr.Zero)AssignHandle(target);
            }
            protected override void WndProc(ref Message m){
                bool print=(m.Msg==0x317 || m.Msg==0x318) && m.WParam!=IntPtr.Zero;
                if((m.Msg==0xf || print) && !field.IsDisposed &&
                   ((field is ComboBox && !field.Enabled) || (!field.ContainsFocus && field.Text.Length==0))){
                    var paint=new PaintData();
                    IntPtr dc=print?m.WParam:BeginPaint(Handle,out paint);
                    try{
                        if(dc!=IntPtr.Zero)using(var g=Graphics.FromHdc(dc)){
                            Rectangle bounds=field.ClientRectangle,edit;
                            var combo=field as ComboBox;
                            if(combo!=null && ChoiceFrame.Editor(combo,out edit)==Handle)bounds.Size=edit.Size;
                            using(var b=new SolidBrush(field.BackColor))g.FillRectangle(b,bounds);
                            Caption(g,field.Text.Length==0?hint:field.Text,field.Font,bounds,owner.palette.Quiet,false);
                        }
                    }finally{if(!print)EndPaint(Handle,ref paint);}
                    return;
                }
                base.WndProc(ref m);
            }
        }
        [StructLayout(LayoutKind.Sequential)]
        struct PaintData {
            public IntPtr Dc;
            public int Erase,Left,Top,Right,Bottom,Restore,Incremental;
            public long Pad1,Pad2,Pad3,Pad4;
        }
        [DllImport("user32.dll")]static extern IntPtr BeginPaint(IntPtr handle,out PaintData data);
        [DllImport("user32.dll")]static extern bool EndPaint(IntPtr handle,ref PaintData data);

        // Non-activating so that typing into an editable field continues to
        // work. The filter exists only for the lifetime of the visible list.
        sealed partial class ChoicePopup : Form,IMessageFilter
        {
            readonly MainWindow owner;
            internal readonly Control AnchorControl;
            internal readonly ComboBox Combo;
            static readonly string[] queueLabels={"叫下一位","发送选曲确认","跳过下一首","结束本局"};
            readonly Action[] commands;
            readonly List<int> rows=new List<int>();
            readonly Axis scroll=new Axis();
            readonly FrameTimer coast;
            int inset,rowHeight,visibleRows,highlight,drag=-1;
            int Offset {get{return (int)Math.Round(scroll.Value);}}
            int First {get{return Math.Max(0,Math.Min(Last,Offset/rowHeight));}}
            int Px(int n){return owner.Px(n);}
            int Last {get{return rows.Count-visibleRows;}}
            int Count {get{return commands!=null?commands.Length:Combo.Items.Count;}}
            int Selected {get{return commands!=null?-1:Combo.SelectedIndex;}}
            string LabelAt(int index){return commands!=null?queueLabels[index]:Combo.GetItemText(Combo.Items[index]);}
            internal ChoicePopup(MainWindow owner,Control anchor,Action[] actions=null){
                this.owner=owner;AnchorControl=anchor;Combo=anchor as ComboBox;commands=actions;
                coast=owner.CreateFrameTimer();
                coast.Tick+=delegate{
                    scroll.Sample(owner.motionTime.Elapsed.TotalMilliseconds);
                    UpdateHighlight();
                    if(!scroll.Running)coast.Stop();
                };
                FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;
                StartPosition=FormStartPosition.Manual;AutoScaleMode=AutoScaleMode.None;
                DoubleBuffered=true;Cursor=Cursors.Hand;
                AccessibleRole=commands==null?AccessibleRole.List:AccessibleRole.MenuPopup;
                AccessibleName=anchor.AccessibleName;
                BackColor=owner.palette.Card;
                if(owner.Opacity==0)Opacity=0;
                if(commands!=null){
                    anchor.Leave+=Dismiss;
                    anchor.VisibleChanged+=Dismiss;
                    anchor.EnabledChanged+=Dismiss;
                }
            }
            void Dismiss(object sender,EventArgs e){Close();}
            protected override bool ShowWithoutActivation {get{return true;}}
            protected override CreateParams CreateParams {
                get{var cp=base.CreateParams;cp.ExStyle|=0x08000080;cp.ClassStyle|=0x20000;return cp;}
            }
            protected override void WndProc(ref Message m){
                // ShowWithoutActivation covers opening. On a later click the
                // default activation would make the owner dismiss this list
                // before MouseDown reaches the chosen row. Keep the click.
                const int WM_MOUSEACTIVATE=0x21,WM_POINTERACTIVATE=0x24b;
                if(m.Msg==WM_MOUSEACTIVATE || m.Msg==WM_POINTERACTIVATE){
                    m.Result=new IntPtr(3); // MA_NOACTIVATE / PA_NOACTIVATE
                    return;
                }
                base.WndProc(ref m);
            }
            internal void Populate(bool search){
                string term=search?Song.SearchKey(Combo.Text):"";
                rows.Clear();
                int selected=-1,current=Selected,countAll=Count;
                for(int i=0;i<countAll;i++){
                    if(search && !Song.SearchKey(LabelAt(i)).Contains(term))continue;
                    if(i==current)selected=rows.Count;
                    rows.Add(i);
                }
                if(rows.Count==0){Close();return;}
                highlight=Math.Max(0,selected);
                inset=Px(5);rowHeight=Px(36);
                Control origin=commands==null?AnchorControl.Parent:AnchorControl;
                Rectangle box=origin.RectangleToScreen(origin.ClientRectangle);
                Rectangle work=Screen.FromRectangle(box).WorkingArea;
                int below=work.Bottom-box.Bottom,above=box.Top-work.Top;
                int count=commands==null?Math.Min(rows.Count,Math.Max(1,Math.Min(9,Combo.MaxDropDownItems))):rows.Count;
                int margin=Px(5);
                bool down=below>=count*rowHeight+2*inset+margin || below>=above;
                visibleRows=Math.Max(1,Math.Min(count,((down?below:above)-2*inset-margin)/rowHeight));
                coast.Stop();scroll.Jump(Math.Max(0,Math.Min(Last,highlight-visibleRows/2))*rowHeight);
                int h=visibleRows*rowHeight+2*inset;
                int w=Math.Min(work.Width,Math.Max(box.Width,Px(commands==null?152:190)));
                int x=Math.Max(work.Left,Math.Min(work.Right-w,commands==null?box.X:box.Right-w));
                int y=down?box.Bottom+margin:box.Top-margin-h;
                Bounds=new Rectangle(x,Math.Max(work.Top,Math.Min(work.Bottom-h,y)),w,h);
                using(var border=Round(new Rectangle(0,0,Width,Height),Px(10)))Region=new Region(border);
                if(!Visible){
                    Show(owner);
                    if(IsDisposed)return;
                    Application.AddMessageFilter(this);
                    owner.Animate(AnchorControl,true,4);
                }
                Invalidate();
            }
            protected override void Dispose(bool disposing){
                if(disposing){
                    coast.Dispose();
                    Application.RemoveMessageFilter(this);
                    if(commands!=null){
                        AnchorControl.Leave-=Dismiss;
                        AnchorControl.VisibleChanged-=Dismiss;
                        AnchorControl.EnabledChanged-=Dismiss;
                    }
                    if(owner.choices==this)owner.choices=null;
                    if(!AnchorControl.IsDisposed){
                        owner.Animate(AnchorControl,false,4);
                        AnchorControl.Invalidate();
                    }
                }
                base.Dispose(disposing);
            }
            void SelectRow(int row){
                if(row<0 || row>=rows.Count)return;
                int index=rows[row];
                Close();
                if(AnchorControl.IsDisposed || !AnchorControl.Enabled || index>=Count)return;
                if(commands!=null)commands[index]();
                else{
                    Combo.SelectedIndex=index;
                    if(Combo.DropDownStyle==ComboBoxStyle.DropDown)Combo.SelectAll();
                }
            }
            int IndexAt(int y){
                int pixel=y-inset+Offset;
                return y<inset || y>=Height-inset || pixel<0 || pixel>=rows.Count*rowHeight?-1:pixel/rowHeight;
            }
            Rectangle Thumb {
                get {
                    int total=Height-inset*2;
                    int size=Math.Max(Px(18),total*visibleRows/rows.Count);
                    double fraction=Math.Max(0,Math.Min(1,Offset/(double)Math.Max(1,Last*rowHeight)));
                    return new Rectangle(Width-Px(9),inset+(int)Math.Round((total-size)*fraction),Px(4),size);
                }
            }
            void ScrollTo(int offset){
                coast.Stop();scroll.Jump(Math.Max(0,Math.Min(Last,offset))*rowHeight);
                UpdateHighlight();
            }
            void UpdateHighlight(){
                highlight=Math.Max(First,Math.Min(First+visibleRows-1,highlight));
                Invalidate();
            }
            void Wheel(int delta){
                int lines=SystemInformation.MouseWheelScrollLines;
                if(delta==0 || Last<=0 || lines==0 || drag>=0)return;
                int step=lines<0?visibleRows:Math.Min(lines,visibleRows);
                int before=Offset;
                scroll.Wheel(delta,-delta*(double)step*rowHeight/120,Last*rowHeight,Px(10),
                    owner.motionTime.Elapsed.TotalMilliseconds,owner.MotionEnabled,owner.BeginWheelInput());
                if(before!=Offset)UpdateHighlight();
                if(scroll.Running)coast.Start();else coast.Stop();
            }
            protected override void OnMouseMove(MouseEventArgs e){
                if(drag>=0 && Capture){
                    int space=Height-2*inset-Thumb.Height;
                    ScrollTo((int)Math.Round((e.Y-drag-inset)*(double)Last/Math.Max(1,space)));
                }else if(Last==0 || e.X<Width-Px(13)){
                    int row=IndexAt(e.Y);
                    if(row>=0 && highlight!=row){highlight=row;Invalidate();}
                }
            }
            protected override void OnMouseDown(MouseEventArgs e){
                if(e.Button!=MouseButtons.Left)return;
                if(Last>0 && e.X>=Width-Px(13)){
                    var thumb=Thumb;
                    if(e.Y<thumb.Y || e.Y>=thumb.Bottom)ScrollTo(First+(e.Y<thumb.Y?-visibleRows:visibleRows));
                    else {coast.Stop();scroll.Jump(Offset);drag=e.Y-thumb.Y;Capture=true;}
                }else SelectRow(IndexAt(e.Y));
            }
            protected override void OnMouseUp(MouseEventArgs e){Capture=false;drag=-1;}
            protected override void OnMouseCaptureChanged(EventArgs e){if(!Capture)drag=-1;base.OnMouseCaptureChanged(e);}
            public bool PreFilterMessage(ref Message m){
                if(IsDisposed || !Visible)return false;
                switch(m.Msg){
                    case 0x201:case 0x204:case 0x207:case 0xa1:case 0xa4:
                        if(m.HWnd!=Handle && m.HWnd!=AnchorControl.Handle)Close();
                        return false;
                    case 0x20a:
                        Wheel((short)(m.WParam.ToInt64()>>16));return true;
                    case 0x100:case 0x104:
                        Keys key=(Keys)m.WParam.ToInt32();
                        if(key==Keys.Tab){Close();return false;}
                        if(key==Keys.Escape || (key==Keys.F4 && m.Msg==0x100) || (m.Msg==0x104 && (key==Keys.Up || key==Keys.Down))){
                            Close();return true;
                        }
                        if(key==Keys.Enter){SelectRow(highlight);return true;}
                        if(key==Keys.Up || key==Keys.Down || key==Keys.PageDown || key==Keys.PageUp){
                            int distance=key==Keys.Up?-1:key==Keys.Down?1:key==Keys.PageDown?visibleRows:-visibleRows;
                            highlight=Math.Max(0,Math.Min(rows.Count-1,highlight+distance));
                            ScrollTo(Math.Min(highlight,Math.Max(First,highlight-visibleRows+1)));
                            return true;
                        }
                        break;
                }
                return false;
            }
            protected override void OnPaint(PaintEventArgs e){
                var g=e.Graphics;var p=owner.palette;
                g.SmoothingMode=SmoothingMode.AntiAlias;
                Solid(g,p.Card,new Rectangle(0,0,Width-1,Height-1),Px(10),p.Line);
                var saved=g.Save();
                g.SetClip(new Rectangle(inset,inset,Width-2*inset,Height-2*inset),CombineMode.Intersect);
                int offset=Offset;
                for(int i=First;i<rows.Count && i*rowHeight-offset<visibleRows*rowHeight;i++){
                    if(i>=rows.Count || rows[i]>=Count)continue;
                    bool selected=rows[i]==Selected;
                    int y=inset+i*rowHeight-offset,w=Width-2*inset-(Last>0?Px(9):0);
                    if(i==highlight || selected)
                        Solid(g,selected?p.Tint:p.Soft,new Rectangle(inset,y+1,w,rowHeight-2),Px(7),Color.Empty);
                    bool action=commands!=null,last=action && i==rows.Count-1;
                    Color ink=last?p.Warn:selected?p.Lemon:p.Ink;
                    if(action){
                        int center=y+rowHeight/2;
                        if(last)using(var line=new Pen(p.Line))g.DrawLine(line,inset+Px(9),y,inset+w-Px(9),y);
                        DrawMenuIcon(g,inset+Px(18),center,i,last?p.Warn:p.Quiet);
                    }
                    var area=new Rectangle(inset+Px(action?38:9),y,w-Px(action?48:35),rowHeight);
                    TextRenderer.DrawText(g,LabelAt(rows[i]),AnchorControl.Font,area,ink,
                        TextFormatFlags.PreserveGraphicsClipping|TextFormatFlags.NoPadding|TextFormatFlags.SingleLine|
                        TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
                    if(selected){
                        int x=inset+w-Px(19),cy=y+rowHeight/2;
                        using(var mark=new Pen(p.Accent,Math.Max(1.5f,Px(2)))){
                            mark.LineJoin=LineJoin.Round;mark.StartCap=mark.EndCap=LineCap.Round;
                            g.DrawLines(mark,new[]{new Point(x-Px(5),cy),new Point(x-Px(1),cy+Px(4)),new Point(x+Px(6),cy-Px(4))});
                        }
                    }
                }
                g.Restore(saved);
                if(Last>0)Solid(g,p.Track,Thumb,Px(3),Color.Empty);
            }
            void DrawMenuIcon(Graphics g,int x,int y,int index,Color tone){
                var save=g.Save();
                g.TranslateTransform(x,y);g.ScaleTransform(owner.density/96f,owner.density/96f);
                using(var pen=new Pen(tone,1.55f)){
                    pen.StartCap=pen.EndCap=LineCap.Round;pen.LineJoin=LineJoin.Round;
                    switch(index){
                        case 0:
                            g.DrawEllipse(pen,-5,-7,6,6);g.DrawArc(pen,-8,2,12,10,185,170);
                            g.DrawLine(pen,4,0,8,0);g.DrawLine(pen,6,-2,6,2);break;
                        case 1:
                            g.DrawPolygon(pen,new[]{new Point(-7,-2),new Point(7,-7),new Point(2,7),new Point(-1,1)});
                            g.DrawLine(pen,-1,1,7,-7);break;
                        case 2:
                            g.DrawPolygon(pen,new[]{new Point(-6,-6),new Point(3,0),new Point(-6,6)});
                            g.DrawLine(pen,6,-6,6,6);break;
                        default:
                            using(var box=Round(new Rectangle(-6,-6,12,12),3))g.DrawPath(pen,box);
                            break;
                    }
                }
                g.Restore(save);
            }
        }

    }
}
