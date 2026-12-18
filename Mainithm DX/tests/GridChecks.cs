using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace Mainithm
{
    internal sealed partial class MainWindow
    {
        internal static void CheckGridMotion(){
            using(var f=new MainWindow()){
                f.scanning=true;f.ShowInTaskbar=false;f.StartPosition=FormStartPosition.Manual;
                f.Location=new Point(SystemInformation.VirtualScreen.Left-6000,SystemInformation.VirtualScreen.Top);
                f.Show();Application.DoEvents();f.timer.Stop();
                f.Go(1);Application.DoEvents();
                foreach(int dpi in new[]{96,144,192}){
                    f.ApplyDpi(dpi,new Rectangle(0,0,3840,2160));
                    f.ClientSize=new Size(f.Px(1096),f.Px(738));
                    f.dark.Checked=dpi!=96;
                    Application.DoEvents();
                    f.grid.VerifyMotion();
                }
            }
            Console.WriteLine("PASS linked library pixel motion, edges, hit tests, columns and keyboard at 96/144/192 DPI");
        }

        sealed partial class SongGrid
        {
            void CheckPosition(bool ok,string label){
                if(!ok)throw new Exception("Linked library "+label+" at "+owner.density+" DPI, "+body+" / "+x+","+y);
            }
            static MouseEventArgs Press(Point p,int clicks){
                return new MouseEventArgs(MouseButtons.Left,clicks,p.X,p.Y,0);
            }
            void Key(Keys key){
                var e=new KeyEventArgs(key);
                OnKeyDown(e);FinishScroll();
                CheckPosition(e.Handled,"unhandled "+key);
            }
            internal void VerifyMotion(){
                var rows=new List<Row>();
                for(int i=0;i<2000;i++)rows.Add(new Row{
                    Cells=new[]{"ジングルベル  "+i,"70 / 10070","144","A000","本机曲目"},Kind=5});
                SetRows(rows);FitColumns();
                CheckPosition(Visible && maxY>0 && maxX==0 && body.Height>rowHeight*2,"initial layout");
                int original=widths[0];
                var point=new Point(original,headerHeight/2);
                OnMouseDown(Press(point,1));
                point.X+=X(113);
                OnMouseMove(Press(point,1));OnMouseUp(Press(point,1));
                CheckPosition(drag<0 && widths[0]==point.X && horizontal.Maximum==X(113),"drag column");
                DragTo(true,X(35));
                CheckPosition(x==X(35) && horizontal.Position==x,"horizontal thumb");
                Key(Keys.Right);
                CheckPosition(x==X(35)+X(60),"horizontal key");
                point.X=widths[0]-x;
                CheckPosition(Divider(point)==0 && Hit(point)==-1,"scrolled header");
                OnMouseDown(Press(point,2));OnMouseDoubleClick(Press(point,2));
                CheckPosition(x==0 && horizontal.Maximum==0 && widths[0]==original && Selected==null,"reset columns");

                // Use deterministic presentation times. No assumptions about DWM
                // availability or OS animation preferences on a build host.
                down.Move(rowHeight*1.8,maxY,0,1000,150);
                int last=0,partial=0;
                for(int t=8;t<=64;t+=8){
                    down.Sample(1000+t);Place(false);
                    CheckPosition(y>last && y-last<rowHeight && vertical.Position==y,"frame "+t);
                    if(y%rowHeight!=0)partial++;
                    last=y;
                    var clip=Rectangle.Intersect(body,BoundsOf(1));
                    point=PointToClient(PointToScreen(new Point(X(25),clip.Top+clip.Height/2)));
                    CheckPosition(clip.Height>0 && Hit(point)==1,"animated hit");
                }
                CheckPosition(partial>5,"pixel resolution");
                OnMouseDown(Press(point,1));OnMouseUp(Press(point,1));
                CheckPosition(Selected==rows[1] && y==last && !down.Running,"click during motion");
                var before=owner.song.SelectedItem;
                OnMouseDown(Press(point,2));OnMouseDoubleClick(Press(point,2));
                Key(Keys.Enter);
                CheckPosition(!owner.choose.Enabled && owner.song.SelectedItem==before,"blocked song activation");

                Key(Keys.End);
                CheckPosition(Selected==rows[Count-1] && y==maxY && BoundsOf(Count-1).Bottom==body.Bottom,"last song");
                Key(Keys.PageUp);
                CheckPosition(selected==Count-1-body.Height/rowHeight && BoundsOf(selected).Top>=body.Top,"page up");
                Key(Keys.Home);Key(Keys.Down);
                CheckPosition(Selected==rows[1] && y==0,"home/down");
                Key(Keys.Escape);CheckPosition(Selected==null,"clear selection");
                foreach(int sign in new[]{-1,1}){
                    int edge=sign<0?0:maxY;
                    down.Jump(edge);
                    down.Shift(sign*X(115),maxY,X(20),0,150);
                    down.Sample(90);Place(false);
                    int peak=(y-edge)*sign;
                    point=new Point(X(22),sign<0?body.Top:body.Bottom-1);
                    CheckPosition(peak>0 && peak<=X(20) && vertical.Position==edge && Hit(point)==-1,"edge gap");
                    using(var bmp=new Bitmap(Width,Height))DrawToBitmap(bmp,ClientRectangle);
                    down.Sample(160);Place(false);
                    CheckPosition((y-edge)*sign>0 && (y-edge)*sign<peak,"edge return");
                    down.Sample(300);Place(false);
                    CheckPosition(y==edge && !down.Running && Hit(point)==(sign<0?0:Count-1),"edge settle");
                }
                down.Jump(0);down.Move(-X(60),maxY,X(20),0,0);
                CheckPosition(!down.Running && down.Value==0,"reduced motion");
                Key(Keys.End);SetRows(new List<Row>{rows[7]});
                CheckPosition(Count==1 && y==0 && maxY==0 && Selected==null,"replace rows");
                Key(Keys.Down);
                CheckPosition(Selected==rows[7],"replacement song");
                down.Shift(-X(60),0,X(12),0,150);down.Sample(70);Place(false);
                CheckPosition(y<0 && y>=-X(12),"short list edge");
                SetRows(new List<Row>());
                Key(Keys.End);Key(Keys.Enter);
                CheckPosition(Count==0 && Selected==null && y==0 && !timer.Enabled && !down.Running,"empty list");
                using(var bmp=new Bitmap(Width,Height))DrawToBitmap(bmp,ClientRectangle);
            }
        }
    }
}
