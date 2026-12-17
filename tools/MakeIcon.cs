using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Collections.Generic;
using System.IO;

static class MakeIcon
{
    // Store just the icon sizes used by the shell in the executable.
    static byte[] Layer(Bitmap artwork,int size)
    {
        using (var b=new Bitmap(size,size,PixelFormat.Format32bppArgb))
        using (var g=Graphics.FromImage(b))
        using (var ms=new MemoryStream())
        {
            g.InterpolationMode=InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode=PixelOffsetMode.HighQuality;
            g.CompositingMode=CompositingMode.SourceCopy;
            g.DrawImage(artwork,new Rectangle(0,0,size,size),0,0,artwork.Width,artwork.Height,GraphicsUnit.Pixel);
            b.Save(ms,ImageFormat.Png);
            return ms.ToArray();
        }
    }
    static void Main(string[] args)
    {
        int[] sizes = {16,20,24,32,40,48,64,128};
        var layers = new List<byte[]>();
        using (var artwork=new Bitmap(args[1]))
        using (var writer=new BinaryWriter(File.Create(args[0])))
        {
            writer.Write((ushort)0); writer.Write((ushort)1); writer.Write((ushort)sizes.Length);
            int offset=6+16*sizes.Length;
            foreach (int n in sizes)
            {
                var layer=Layer(artwork,n); layers.Add(layer);
                writer.Write((byte)n); writer.Write((byte)n); writer.Write((ushort)0);
                writer.Write((ushort)1); writer.Write((ushort)32);
                writer.Write(layer.Length); writer.Write(offset); offset+=layer.Length;
            }
            foreach(var layer in layers) writer.Write(layer);
        }
    }
}
