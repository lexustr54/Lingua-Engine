using System.Buffers.Binary;
using System.Text;

namespace Lingua.Core;

/// <summary>Standard Unreal Engine LocRes v0-v3 (unpacked). The original
/// namespace/key/source hashes are preserved; only localized strings change.</summary>
public static class UnrealLocres
{
    public const string Name="Unreal • LocRes";
    private static readonly byte[] Magic=Convert.FromHexString("0E147475674A03FC4A15909DC3377F1B");
    private static readonly UTF8Encoding Utf8=new(false,true);
    private static readonly UnicodeEncoding Utf16=new(false,false,true);
    public static bool Supports(string path)=>path.EndsWith(".locres",StringComparison.OrdinalIgnoreCase);
    private sealed record Item(string Key,string Value,int At,int End,int StringIndex);
    public static ParsedDocument Parse(string path,byte[] data,ScanSettings settings)
    {
        using var stream=new MemoryStream(data,false);using var reader=new BinaryReader(stream);
        int version=0;long table=-1;int offsetPosition=-1;
        if(data.AsSpan().StartsWith(Magic))
        {
            stream.Position=16;version=reader.ReadByte();
            if(version>3)throw new InvalidDataException("Özel / desteklenmeyen LocRes sürümü.");
            if(version>=1){offsetPosition=(int)stream.Position;table=reader.ReadInt64();if(table<0||table>=data.Length)throw new InvalidDataException("LocRes dizge tablosu geçersiz.");}
        }
        uint expected=version>=2?ReadCount(reader):0;
        uint nsCount=ReadCount(reader);var items=new List<Item>();var keys=new HashSet<string>(StringComparer.Ordinal);
        for(uint n=0;n<nsCount;n++)
        {
            if(version>=2)reader.ReadUInt32();
            string ns=ReadString(reader);uint count=ReadCount(reader);
            if((long)items.Count+count>Scanner.EntryLimit)throw new InvalidDataException("LocRes metin sınırı.");
            for(uint j=0;j<count;j++)
            {
                if(version>=2)reader.ReadUInt32();
                string rawKey=ReadString(reader);
                string key=Adapters.Pointer(ns)+"/"+Adapters.Pointer(rawKey);
                if(!keys.Add(key))throw new InvalidDataException("LocRes anahtarı tekrarı.");
                reader.ReadUInt32(); // preserve source-string hash
                int at=checked((int)stream.Position);
                if(version==0){string value=ReadString(reader);items.Add(new(key,value,at,(int)stream.Position,-1));}
                else {int index=reader.ReadInt32();items.Add(new(key,"",at,(int)stream.Position,index));}
            }
        }
        if(version>=2&&expected!=items.Count)throw new InvalidDataException("LocRes metin sayısı uyuşmuyor.");
        var strs=new List<string>();
        if(version>=1)
        {
            if(stream.Position!=table)throw new InvalidDataException("LocRes tablo konumu uyuşmuyor; özel sürüm olabilir.");
            uint total=ReadCount(reader);for(int i=0;i<total;i++){strs.Add(ReadString(reader));if(version>=2)reader.ReadInt32();}
            for(int i=0;i<items.Count;i++)
            {
                var item=items[i];if(item.StringIndex<0||item.StringIndex>=strs.Count)throw new InvalidDataException("LocRes dizge endeksi hatalı.");
                items[i]=item with{Value=strs[item.StringIndex]};
            }
        }
        if(stream.Position!=data.Length)throw new InvalidDataException("LocRes dosya sonu uyuşmuyor.");
        var segments=items.Where(i=>Adapters.IsText(i.Value,"text",settings)).Select(i=>new Segment(i.Key,i.Value,0,0,x=>x,"Unreal LocRes • "+i.Key)).ToList();
        byte[] Render(IReadOnlyDictionary<string,string> replacements)
        {
            if(replacements.Count==0)return data;
            var allowed=segments.Select(s=>s.Key).ToHashSet(StringComparer.Ordinal);if(replacements.Keys.Any(k=>!allowed.Contains(k)))throw new InvalidDataException("LocRes anahtarı bulunamadı.");
            using var dest=new MemoryStream();using var w=new BinaryWriter(dest,Encoding.UTF8,true);
            if(version==0)
            {
                int previous=0;foreach(var i in items){if(!replacements.TryGetValue(i.Key,out var value))continue;dest.Write(data,previous,i.At-previous);WriteString(w,value);previous=i.End;}
                dest.Write(data,previous,data.Length-previous);return dest.ToArray();
            }
            byte[] keyBytes=data.AsSpan(0,checked((int)table)).ToArray();
            var list=new List<string>(strs);var lookup=new Dictionary<string,int>(StringComparer.Ordinal);
            for(int i=0;i<list.Count;i++)lookup.TryAdd(list[i],i);
            var indices=new List<int>(items.Count);
            foreach(var i in items)
            {
                int index=i.StringIndex;
                if(replacements.TryGetValue(i.Key,out string? value))
                {
                    if(!lookup.TryGetValue(value,out index)){index=list.Count;list.Add(value);lookup.Add(value,index);}
                    BinaryPrimitives.WriteInt32LittleEndian(keyBytes.AsSpan(i.At,4),index);
                }
                indices.Add(index);
            }
            BinaryPrimitives.WriteInt64LittleEndian(keyBytes.AsSpan(offsetPosition,8),keyBytes.Length);
            dest.Write(keyBytes);w.Write(list.Count);var refs=new int[list.Count];foreach(int idx in indices)refs[idx]++;
            for(int i=0;i<list.Count;i++){WriteString(w,list[i]);if(version>=2)w.Write(refs[i]);}
            return dest.ToArray();
        }
        return new(Name+" v"+version,"",TextEncoding.Utf8,false,segments,Render);
    }
    private static uint ReadCount(BinaryReader r)
    {uint n=r.ReadUInt32();if(n>Scanner.EntryLimit)throw new InvalidDataException("LocRes sayaç sınırı.");return n;}
    private static string ReadString(BinaryReader r)
    {
        int n=r.ReadInt32();if(n==0)return "";
        if(n==int.MinValue||Math.Abs(n)>100001)throw new InvalidDataException("LocRes dizge uzunluğu geçersiz.");
        int bytes=checked(n<0?-n*2:n);if(bytes>r.BaseStream.Length-r.BaseStream.Position)throw new EndOfStreamException();
        var data=r.ReadBytes(bytes);
        if(n<0){if(data[^1]!=0||data[^2]!=0)throw new InvalidDataException("LocRes UTF-16 sonlandırıcı eksik.");return Utf16.GetString(data,0,data.Length-2);}
        if(data[^1]!=0)throw new InvalidDataException("LocRes ANSI sonlandırıcı eksik.");
        // ASCII is typical; legacy non-ASCII ANSI uses the Windows code page.
        try{return Utf8.GetString(data,0,data.Length-1);}catch(DecoderFallbackException){return Encoding.Latin1.GetString(data,0,data.Length-1);}
    }
    private static void WriteString(BinaryWriter w,string s)
    {
        if(s.Contains('\0'))throw new InvalidDataException("LocRes NUL dizge.");
        if(s.All(c=>c<=127)){w.Write(s.Length+1);w.Write(Encoding.ASCII.GetBytes(s));w.Write((byte)0);}
        else {w.Write(-(s.Length+1));w.Write(Utf16.GetBytes(s));w.Write((ushort)0);}
    }
}
