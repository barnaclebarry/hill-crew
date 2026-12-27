using System;
using System.Numerics;
using System.IO;
using System.IO.Compression;
using System.Buffers.Binary;

namespace HillCrew.Foot.Studio;

// Small deterministic RGB output for the offline review. No engine libraries.
internal sealed class ProofFrame
{
    internal readonly int Width,Height;
    internal readonly byte[] Rgb;
    internal ProofFrame(int width,int height)
    {
        Width=width; Height=height;
        Rgb=new byte[3*width*height];
    }
    internal void Paint(int i,Vector3 color)
    {
        i*=3;
        Rgb[i++]=(byte)Math.Clamp((int)(color.X+.5f),0,255);
        Rgb[i++]=(byte)Math.Clamp((int)(color.Y+.5f),0,255);
        Rgb[i]=(byte)Math.Clamp((int)(color.Z+.5f),0,255);
    }

    internal ProofFrame Crop(int x,int y,int width,int height)
    {
        var result=new ProofFrame(width,height);
        for(int row=0;row<height;row++)
            Array.Copy(Rgb,3*((y+row)*Width+x),result.Rgb,3*row*width,3*width);
        return result;
    }

    internal void Paste(ProofFrame from,int x0,int y0,int factor=1)
    {
        int count=factor*factor;
        for(int y=0;y<from.Height/factor;y++)
        for(int x=0;x<from.Width/factor;x++)
        {
            var ink=Vector3.Zero;
            for(int j=0;j<factor;j++)
            for(int i=0;i<factor;i++)
            {
                int a=((y*factor+j)*from.Width+x*factor+i)*3;
                ink+=new Vector3(from.Rgb[a],from.Rgb[a+1],from.Rgb[a+2]);
            }
            Paint((y0+y)*Width+x0+x,ink/count);
        }
    }

    internal void Write(string dest)
    {
        using var output=File.Create(dest);
        output.Write(new byte[]{137,80,78,71,13,10,26,10});
        var header=new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(0,4),Width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4,4),Height);
        header[8]=8; header[9]=2;
        Chunk(output,"IHDR",header);
        using var encoded=new MemoryStream();
        using(var encoder=new ZLibStream(encoded,CompressionLevel.Fastest,true))
        {
            for(int i=0;i<Height;i++)
            {
                encoder.WriteByte(0);
                encoder.Write(Rgb.AsSpan(3*Width*i,3*Width));
            }
        }
        Chunk(output,"IDAT",encoded.ToArray());
        Chunk(output,"IEND",Array.Empty<byte>());
    }

    private static void Chunk(Stream output,string name,byte[] data)
    {
        static void Int(Stream stream,uint value)
        {
            Span<byte> bytes=stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(bytes,value);
            stream.Write(bytes);
        }
        Int(output,(uint)data.Length);
        uint sum=0xffffffff;
        void Bytes(byte[] items)
        {
            output.Write(items);
            foreach(byte b in items)
            {
                sum^=b;
                for(int k=0;k<8;++k) sum=(sum>>1)^((sum&1)!=0?0xedb88320u:0);
            }
        }
        Bytes(System.Text.Encoding.ASCII.GetBytes(name));
        Bytes(data);
        Int(output,~sum);
    }
}
