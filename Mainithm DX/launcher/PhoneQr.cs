using System;
using System.Text;
using System.Drawing;
using System.Collections.Generic;
namespace Mainithm
{
    // QR Model 2, Version 4-L. A single 80-byte data block accommodates
    // the IPv4 address and the player fragment or admin path. Never contact a QR service.
    internal static class PhoneQr
    {
        const int N=33;
        static void Bits(List<bool> bits,int v,int n){
            for(int i=n-1;i>=0;i--) bits.Add(((v>>i)&1)!=0);
        }
        static int Mul(int x,int y){
            int v=0;
            while(y!=0){
                if((y&1)!=0)v^=x;
                y>>=1;x<<=1;if(x>=256)x^=0x11d;
            }
            return v;
        }
        static byte[] Block(string url){
            var bytes=Encoding.UTF8.GetBytes(url);
            if(bytes.Length>78)throw new ArgumentException("手机地址过长");
            var bits=new List<bool>();
            Bits(bits,4,4);Bits(bits,bytes.Length,8);
            foreach(var b in bytes)Bits(bits,b,8);
            Bits(bits,0,4);
            int pad=236;
            while(bits.Count<640){Bits(bits,pad,8);pad^=236^17;}
            var data=new byte[100];
            for(int i=0;i<640;i++)if(bits[i])data[i/8]|=(byte)(128>>(i%8));
            var poly=new int[21];poly[0]=1;
            for(int i=0,r=1;i<20;i++,r=Mul(2,r))
                for(int j=i+1;j>0;j--)poly[j]^=Mul(poly[j-1],r);
            for(int i=0;i<80;i++){
                int factor=data[i]^data[80];
                for(int j=0;j<20;j++)data[80+j]=(byte)((j==19?0:data[81+j])^Mul(poly[j+1],factor));
            }
            return data;
        }
        static void Mark(int[,] a,int x,int y,int r){
            for(int i=-r;i<=r;i++)for(int j=-r;j<=r;j++){
                int t=Math.Max(Math.Abs(i),Math.Abs(j));
                if(x+i>=0&&x+i<N&&y+j>=0&&y+j<N)
                    a[x+i,y+j]=(r==4?t!=2&&t!=4:t!=1)?1:0;
            }
        }
        static int Format(int mask)
        {
            // Level L has the two-bit indicator 01. Append a 10-bit BCH check.
            int data=8|mask,check=data;
            for(int i=0;i<10;i++)check=(check<<1)^((check>>9)*0x537);
            return ((data<<10)|check)^0x5412;
        }
        static bool Mask(int m,int x,int y)
        {
            switch(m)
            {
                case 0:return (x+y)%2==0;
                case 1:return y%2==0;
                case 2:return x%3==0;
                case 3:return (x+y)%3==0;
                case 4:return (x/3+y/2)%2==0;
                case 5:return (x*y)%2+(x*y)%3==0;
                case 6:return ((x*y)%2+(x*y)%3)%2==0;
                default:return ((x+y)%2+(x*y)%3)%2==0;
            }
        }
        // Older phone readers may lock onto a spurious finder when both
        // axes approximate the 1:1:3:1:1 ratio, even without a quiet zone.
        // Prefer an equivalent mask that has only the three true finders.
        static int Run(int[,] a,int x,int y,int dx,int dy,int bit)
        {
            int n=0;
            while(x>=0 && x<N && y>=0 && y<N && a[x,y]==bit){x+=dx;y+=dy;n++;}
            return n;
        }
        static int CandidateCenter(int[,] a,int x,int y,int dx,int dy)
        {
            int before=Run(a,x-dx,y-dy,-dx,-dy,1),after=Run(a,x,y,dx,dy,1);
            int mid=before+after;
            if(mid<2)return -1;
            int left=Run(a,x-(before+1)*dx,y-(before+1)*dy,-dx,-dy,0);
            int right=Run(a,x+after*dx,y+after*dy,dx,dy,0);
            int lo=Run(a,x-(before+left+1)*dx,y-(before+left+1)*dy,-dx,-dy,1);
            int hi=Run(a,x+(after+right)*dx,y+(after+right)*dy,dx,dy,1);
            int sum=lo+left+mid+right+hi;
            if(Math.Abs(lo*14-2*sum)>=sum || Math.Abs(hi*14-2*sum)>=sum ||
               Math.Abs(left*14-2*sum)>=sum || Math.Abs(right*14-2*sum)>=sum ||
               Math.Abs(mid*14-6*sum)>=3*sum)return -1;
            return (dx==1?x:y)-before+mid/2;
        }
        static int ExtraFinders(int[,] a)
        {
            int count=0;
            for(int y=0;y<N;y++)for(int x=2;x<N-2;x++)
            {
                if(a[x,y]==0 || a[x-1,y]!=0)continue;
                int cx=CandidateCenter(a,x,y,1,0);
                if(cx<0)continue;
                int cy=CandidateCenter(a,cx,y,0,1);
                if(cy>=0 && !(cx==3 && (cy==3 || cy==N-4) || cx==N-4 && cy==3))
                    count+=CandidateCenter(a,cx,cy,1,0)==cx ? 4 : 1;
            }
            return count;
        }
        static int Penalty(int[,] a)
        {
            int score=ExtraFinders(a)*2000,dark=0;
            for(int axis=0;axis<2;axis++)for(int i=0;i<N;i++)
            {
                int last=-1,length=0,window=0;
                for(int j=0;j<N;j++)
                {
                    int bit=axis==0?a[i,j]:a[j,i];
                    length=bit==last?length+1:1;
                    last=bit;
                    if(length==5)score+=3;
                    else if(length>5)score++;
                    // Discourage finder-pattern lookalikes under either polarity
                    // of the adjacent quiet stretch: 00001011101 or 10111010000.
                    window=((window<<1)|bit)&2047;
                    if(j>=10 && (window==0x05d || window==0x5d0))score+=40;
                    if(axis!=0)continue;
                    dark+=bit;
                    if(i>0 && j>0 && bit==a[i-1,j] && bit==a[i,j-1] && bit==a[i-1,j-1])score+=3;
                }
            }
            return score+10*(Math.Abs(20*dark-10*N*N)/(N*N));
        }
        static int[,] Matrix(byte[] b){
            int best=int.MaxValue;
            int[,] result=null;
            for(int mask=0;mask<8;mask++)
            {
                int[,] candidate=Candidate(b,mask);
                int score=Penalty(candidate);
                if(score<best){best=score;result=candidate;}
            }
            return result;
        }
        static int[,] Candidate(byte[] b,int mask){
            var a=new int[N,N];
            for(int x=0;x<N;x++)for(int y=0;y<N;y++)a[x,y]=-1;
            for(int i=0;i<N;i++)a[6,i]=a[i,6]=(i+1)%2;
            Mark(a,3,3,4);Mark(a,N-4,3,4);Mark(a,3,N-4,4);Mark(a,26,26,2);
            int format=Format(mask);
            for(int i=0;i<15;i++){
                int f=(format>>i)&1;
                if(i<8)a[8,i<6?i:i+1]=f;else a[i==8?7:14-i,8]=f;
                if(i<8)a[N-1-i,8]=f;else a[8,N-15+i]=f;
            }
            a[8,N-8]=1;
            int k=0;bool up=true;
            for(int x=N-1;x>0;x-=2){
                if(x==6)x=5;
                for(int t=0;t<N;t++)for(int i=x;i>=x-1;i--){
                    int j=up?N-1-t:t;
                    if(a[i,j]>=0)continue;
                    int v=k<800?(b[k/8]>>(7-k%8))&1:0;
                    a[i,j]=v^(Mask(mask,i,j)?1:0);k++;
                }
                up=!up;
            }
            if(k!=807)throw new InvalidOperationException("二维码尺寸无效");
            return a;
        }
        internal static Bitmap Draw(string url){
            var a=Matrix(Block(url));
            var img=new Bitmap((N+8)*8,(N+8)*8);
            using(var g=Graphics.FromImage(img)){
                g.Clear(Color.White);
                for(int x=0;x<N;x++)for(int y=0;y<N;y++)
                    if(a[x,y]==1)g.FillRectangle(Brushes.Black,(x+4)*8,(y+4)*8,8,8);
            }
            return img;
        }
    }
}
