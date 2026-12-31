namespace ATF;

// A no-reference screen for very soft enlargements, not a reconstruction
// of the source resolution. Work on native pixels, never on gallery thumbnails.
public sealed record BackdropQuality(string State,int Width=0,int Height=0,int Regions=0,
    int Samples=0,int Edge=0,int SoftRegions=0,int SharpRegions=0)
{
    public bool Rejected=>State is "soft" or "undersized";
    public static readonly BackdropQuality Unknown=new("unknown");
    public BackdropQuality WithAdvertisedSize(int width,int height)=>
        Width>0&&Height>0&&width>=1280&&width*4L>=Width*7L&&height*4L>=Height*7L
            ?this with { State="undersized" }:this;

    public static bool CanMeasure(int width,int height)=>width>=1280&&height>=320&&width<=16384&&height<=16384
        &&width*(long)height<=24000000&&ImageCache.WideEnough(width,height)&&width<=height*8L;

    // Peak change / total contrast of a seven-pixel edge, in thousandths.
    // A crisp step concentrates its contrast in a few pixels. For a blown-up
    // source even the sharper edges in most regions have low concentration.
    public static BackdropQuality Measure(ReadOnlySpan<byte> luma,int width,int height,CancellationToken ct=default)
    {
        ct.ThrowIfCancellationRequested();
        if(!CanMeasure(width,height)||luma.Length!=width*height)return Unknown;
        int regions=0,soft=0,sharp=0,samples=0,center=0,centerSharp=0;
        int step=Math.Max(2,width/840);
        Span<int> scores=stackalloc int[70];
        Span<int> histogram=stackalloc int[1001];
        for(int row=0;row<7;row++)for(int col=0;col<10;col++){
            ct.ThrowIfCancellationRequested();
            // Leave out borders and most bottom captions. Each informative
            // tile votes once so a title or an unusually busy corner can't win.
            int left=width*(4+col*9)/100,right=width*(13+col*9)/100;
            int top=height*(8+row*11)/100,bottom=height*(19+row*11)/100;
            int count=0;
            histogram.Clear();
            for(int axis=0;axis<2;axis++){
                int s=axis==0?1:width,t=axis==0?width:1;
                int v0=axis==0?top:left,v1=axis==0?bottom:right;
                int u0=axis==0?left:top,u1=axis==0?right:bottom;
                for(int v=v0;v<v1;v+=step)for(int u=u0,k=v*t+u0*s;u<u1;u++,k+=s){
                    int d=luma[k+s]-luma[k],peak=Math.Abs(d);
                    // Skip weak noise and JPEG block boundaries.
                    if(peak<7||u%8==7||peak<Math.Abs(luma[k]-luma[k-s])||peak<=Math.Abs(luma[k+2*s]-luma[k+s]))continue;
                    int inner=luma[k+2*s]-luma[k-s];
                    if(Math.Abs(inner)<23||d*inner<=0)continue;
                    int span=Math.Max(Math.Abs(inner),Math.Max(Math.Abs(luma[k+3*s]-luma[k-2*s]),Math.Abs(luma[k+4*s]-luma[k-3*s])));
                    if(span<45)continue;
                    histogram[Math.Min(1000,(peak*1000+span/2)/span)]++;
                    count++;
                }
            }
            // Flat colour, smooth skies and empty backgrounds provide no
            // evidence. Use the 80th percentile rather than averaging them in.
            if(count<14)continue;
            int rank=(count-1)*4/5,value=0;
            while(value<1000&&(rank-=histogram[value])>=0)value++;
            samples+=count;
            scores[regions++]=value;
            if(value<=355)soft++;
            if(value>=460)sharp++;
            if(col is >=2 and <=7&&row is >=2 and <=5){
                center++;
                if(value>=460)centerSharp++;
            }
        }
        if(regions<7||samples<160)return new("inconclusive",width,height,regions,samples);
        scores[..regions].Sort();
        var median=scores[(regions-1)/2];
        // Be stricter about rejecting smaller art. Keep a sharp foreground
        // against a soft background even if it occupies only a few tiles.
        int limit=width>=2560?315:width>=1920?285:255;
        bool focus=center>=4&&centerSharp*3>=center;
        bool reject=!focus&&median<=limit&&soft*10>=regions*7;
        return new(reject?"soft":"normal",width,height,regions,samples,median,soft,sharp);
    }
}
