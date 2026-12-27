using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
namespace Lingua.Core;

public static class SelfExtracting
{
    private static readonly byte[] Magic=Encoding.ASCII.GetBytes("LINGUAPATCH-0001");
    private const long MaxPackage=64L*1024*1024;
    public static void Build(string template,string patch,string output)
    {
        _=Patcher.Read(patch);var payload=File.ReadAllBytes(patch);if(payload.LongLength>MaxPackage)throw new InvalidDataException("Yama paketi sınırı.");
        if(Path.GetFullPath(template).Equals(Path.GetFullPath(output),StringComparison.OrdinalIgnoreCase))throw new IOException("Kurucu şablonunun üzerine yazılamaz.");
        if(Path.GetFullPath(patch).Equals(Path.GetFullPath(output),StringComparison.OrdinalIgnoreCase))throw new IOException("Yama paketinin üzerine yazılamaz.");
        using(var original=File.OpenRead(template)){if(HasFooter(original))throw new InvalidDataException("Şablon zaten yama içeriyor.");}
        var full=Path.GetFullPath(output);Directory.CreateDirectory(Path.GetDirectoryName(full)!);var tmp=full+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            using(var dst=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {using(var src=File.OpenRead(template))src.CopyTo(dst);dst.Write(payload);dst.Write(SHA256.HashData(payload));Span<byte> size=stackalloc byte[8];BinaryPrimitives.WriteInt64LittleEndian(size,payload.LongLength);dst.Write(size);dst.Write(Magic);dst.Flush(true);}
            using(var verify=File.OpenRead(tmp)){var extracted=Extract(verify);if(!payload.AsSpan().SequenceEqual(extracted))throw new InvalidDataException("Kurucu doğrulaması başarısız.");}
            File.Move(tmp,full,true);
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
    public static PatchManifest BuildFromProject(string template,Project project,string output,bool reviewedOnly=false)
    {
        var work=Directory.CreateTempSubdirectory("lingua-fresh-patch-");
        try
        {
            string package=Path.Combine(work.FullName,"current.lingua");
            var manifest=Patcher.Build(project,package,reviewedOnly);
            Build(template,package,output);
            return manifest;
        }
        finally{work.Delete(true);}
    }
    private static bool HasFooter(Stream stream)
    {if(stream.Length<Magic.Length+40)return false;stream.Seek(-Magic.Length,SeekOrigin.End);byte[] marker=new byte[Magic.Length];stream.ReadExactly(marker);return marker.AsSpan().SequenceEqual(Magic);}
    public static byte[] Extract(Stream stream)
    {
        if(!HasFooter(stream))throw new InvalidDataException("Bu kurucuya yama eklenmemiş.");
        stream.Seek(-Magic.Length-8,SeekOrigin.End);Span<byte> nb=stackalloc byte[8];stream.ReadExactly(nb);long n=BinaryPrimitives.ReadInt64LittleEndian(nb);
        if(n<=0||n>MaxPackage||n>stream.Length-Magic.Length-40)throw new InvalidDataException("Kurucu yama boyutu hatalı.");
        stream.Seek(-Magic.Length-40,SeekOrigin.End);byte[] hash=new byte[32];stream.ReadExactly(hash);
        stream.Seek(-Magic.Length-40-n,SeekOrigin.End);byte[] payload=new byte[(int)n];stream.ReadExactly(payload);
        if(!CryptographicOperations.FixedTimeEquals(SHA256.HashData(payload),hash))throw new InvalidDataException("Kurucu yaması bozulmuş.");
        return payload;
    }
}
