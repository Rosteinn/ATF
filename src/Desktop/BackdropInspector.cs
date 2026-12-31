using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace ATF.Desktop;

internal static class BackdropInspector
{
    // Called only by a background task after the header and decode budget
    // have been checked. No GDI objects cross the worker boundary.
    public static BackdropQuality Inspect(byte[] bytes,int width,int height,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if(!BackdropQuality.CanMeasure(width,height))return BackdropQuality.Unknown;
        try{
            using var stream=new MemoryStream(bytes,false);
            using var bitmap=new Bitmap(stream,false);
            if(bitmap.Width!=width||bitmap.Height!=height)return BackdropQuality.Unknown;
            var row=new byte[width*3];
            var gray=new byte[width*height];
            var bits=bitmap.LockBits(new Rectangle(0,0,width,height),ImageLockMode.ReadOnly,PixelFormat.Format24bppRgb);
            try{
                for(int y=0;y<height;y++){
                    if(y%64==0)ct.ThrowIfCancellationRequested();
                    Marshal.Copy(bits.Scan0+y*bits.Stride,row,0,row.Length);
                    for(int x=0;x<width;x++)
                        gray[y*width+x]=(byte)((row[x*3+2]*77+row[x*3+1]*150+row[x*3]*29+128)>>8);
                }
            }finally{bitmap.UnlockBits(bits);}
            return BackdropQuality.Measure(gray,width,height,ct);
        }catch(Exception e)when(e is ArgumentException or ExternalException or OutOfMemoryException){
            // GDI+ also reports unsupported image formats as OutOfMemory.
            return BackdropQuality.Unknown;
        }
    }
}
