using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using System.Text;
using System.IO;

namespace Lingua.Core;

public enum TextEncoding { Auto, Utf8, Windows1254, Windows1252, Utf16LE }
public enum EngineProfile { Auto, Unity, Unreal, RenPy, RPGMaker, Godot, Generic }
public sealed record ScanSettings(TextEncoding Encoding = TextEncoding.Auto, bool IncludePlainText = false, bool IncludeTechnical = false, string CsvColumns = "en,english,source,text,dialogue,dialog,description,message,original", EngineProfile Engine=EngineProfile.Auto,bool RenPyOriginal=false);
public sealed class Entry : INotifyPropertyChanged
{
    public string Key { get; set; } = "";
    public string File { get; set; } = "";
    public string Source { get; set; } = "";
    public string Context { get; set; } = "";
    public string Existing { get; set; } = "";
    private string target = "";
    private bool reviewed;
    private string translationError="";
    public string TranslationError {get=>translationError;set{value??="";if(translationError==value)return;translationError=value;Changed();Changed(nameof(Status));}}
    public string Target { get => target; set { value ??= ""; if(target == value) return; target=value; reviewed=false;TranslationError=""; Changed(); Changed(nameof(Reviewed)); Changed(nameof(Status)); Changed(nameof(Issues)); } }
    public bool Reviewed { get => reviewed; set { if(reviewed==value) return; reviewed=value; Changed(); Changed(nameof(Status)); } }
    [System.Text.Json.Serialization.JsonIgnore] public string Issues => string.Join(" • ", Qa.Check(Source, Target));
    [System.Text.Json.Serialization.JsonIgnore] public string Status => string.IsNullOrEmpty(Target) ? (TranslationError.Length>0?"Atlandı":"Eksik") : Issues.Length>0 ? "Kontrol" : Reviewed ? "Onaylı" : "Çevrildi";
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Changed([CallerMemberName] string? property = null) => PropertyChanged?.Invoke(this,new(property));
}
public sealed record SourceFile(string Path, string Hash, string Adapter, int EntryCount, TextEncoding Encoding);
public sealed class Project
{
    public int Version { get; set; } = 1;
    public string Name { get; set; } = "Yeni proje";
    public string Author { get; set; } = "";
    public string Root { get; set; } = "";
    public ScanSettings Settings { get; set; } = new();
    public List<SourceFile> Files { get; set; } = new();
    public List<Entry> Entries { get; set; } = new();
}
public sealed record ScanReport(Project Project, List<string> Notes, List<string> Containers);
public sealed record Segment(string Key, string Original, int Start, int Length, Func<string,string> Escape, string Context = "", string Existing = "");
public sealed record ParsedDocument(string Adapter, string Text, TextEncoding Encoding, bool Bom, IReadOnlyList<Segment> Segments,Func<IReadOnlyDictionary<string,string>,byte[]>? BinaryRender=null,IReadOnlyList<string>? Notes=null)
{
    public byte[] Render(IReadOnlyDictionary<string,string> replacements)
    {
        if(BinaryRender!=null)return BinaryRender(replacements);
        var known=Segments.ToDictionary(s=>s.Key,StringComparer.Ordinal);
        var edits=replacements.Select(pair => (Segment: known.TryGetValue(pair.Key,out var s)?s:throw new InvalidDataException("Metin anahtarı bulunamadı: "+pair.Key), Value:pair.Value)).OrderByDescending(x=>x.Segment.Start).ToList();
        var b=new StringBuilder(Text);
        int previous=Text.Length;
        foreach(var edit in edits)
        {
            var s=edit.Segment;
            if(s.Start<0 || s.Start+s.Length>previous || s.Start+s.Length>Text.Length) throw new InvalidDataException("Metin aralığı çakışıyor.");
            b.Remove(s.Start,s.Length); b.Insert(s.Start,s.Escape(edit.Value)); previous=s.Start;
        }
        return TextCodec.Encode(b.ToString(),Encoding,Bom);
    }
}
public static class DataIO
{
    public static readonly JsonSerializerOptions Json = new(){WriteIndented=true,PropertyNameCaseInsensitive=true,MaxDepth=128,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
    public static string Hash(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    public static string Hash(string s)=>Hash(Encoding.UTF8.GetBytes(s));
    public static string HashFile(string path){using var stream=File.OpenRead(path);return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();}
    public static void Save<T>(string file,T obj)
    {
        var full=Path.GetFullPath(file); Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var tmp=full+"."+Guid.NewGuid().ToString("N")+".tmp";
        try { File.WriteAllText(tmp,JsonSerializer.Serialize(obj,Json),new UTF8Encoding(false)); File.Move(tmp,full,true); }
        finally { if(File.Exists(tmp)) File.Delete(tmp); }
    }
    public static T Load<T>(string file)=>JsonSerializer.Deserialize<T>(File.ReadAllText(file),Json)??throw new InvalidDataException("Geçersiz JSON.");
}
public static class TextCodec
{
    static TextCodec()=>Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    public static (string Text,TextEncoding Encoding,bool Bom) Decode(byte[] data,TextEncoding requested)
    {
        if(data.AsSpan().StartsWith(new byte[]{0xEF,0xBB,0xBF})) return (new UTF8Encoding(false,true).GetString(data,3,data.Length-3),TextEncoding.Utf8,true);
        if(data.AsSpan().StartsWith(new byte[]{0xFF,0xFE})) return (new UnicodeEncoding(false,false,true).GetString(data,2,data.Length-2),TextEncoding.Utf16LE,true);
        if(data.AsSpan().StartsWith(new byte[]{0xFE,0xFF})) throw new InvalidDataException("UTF-16 BE henüz desteklenmiyor.");
        var enc=requested==TextEncoding.Auto?TextEncoding.Utf8:requested;
        string str=Get(enc).GetString(data);
        if(str.Contains('\0')) throw new InvalidDataException("İkili / desteklenmeyen kodlama.");
        return (str,enc,false);
    }
    private static Encoding Get(TextEncoding enc)=>enc switch{
        TextEncoding.Windows1254=>Encoding.GetEncoding(1254,EncoderFallback.ExceptionFallback,DecoderFallback.ExceptionFallback),
        TextEncoding.Windows1252=>Encoding.GetEncoding(1252,EncoderFallback.ExceptionFallback,DecoderFallback.ExceptionFallback),
        TextEncoding.Utf16LE=>new UnicodeEncoding(false,false,true),
        _=>new UTF8Encoding(false,true)
    };
    public static byte[] Encode(string text,TextEncoding enc,bool bom)
    {
        byte[] bytes=Get(enc).GetBytes(text);
        if(!bom) return bytes;
        byte[] prefix=enc==TextEncoding.Utf16LE?new byte[]{255,254}:new byte[]{239,187,191};
        return prefix.Concat(bytes).ToArray();
    }
}
public static partial class Qa
{
    // Exact multiplicity; case and positional formatting matter.
    internal static readonly Regex Protected=new(@"\{\{[^{}]+\}\}|\{[^{}\r\n]{1,100}\}|%(?:\d+\$)?[-+0# ]*\d*(?:\.\d+)?[diuoxXfFeEgGaAcspn%]|</?[A-Za-z][^<>\r\n]*>|\\(?:[nrt]|[A-Za-z]+\[\d+\])|\[[A-Za-z_][A-Za-z0-9_.]*\]|@",RegexOptions.Compiled);
    public static string[] Check(string source,string target)
    {
        if(string.IsNullOrEmpty(target)) return Array.Empty<string>();
        var issues=new List<string>();
        var a=Protected.Matches(source).Select(m=>m.Value).OrderBy(x=>x,StringComparer.Ordinal);
        var b=Protected.Matches(target).Select(m=>m.Value).OrderBy(x=>x,StringComparer.Ordinal);
        if(!a.SequenceEqual(b,StringComparer.Ordinal)) issues.Add("Yer tutucu / biçim etiketi uyuşmuyor");
        if(target.Contains('\0')||target.Contains('\uFFFD')) issues.Add("Geçersiz karakter");
        if(source.Count(c=>c=='\n')!=target.Count(c=>c=='\n')) issues.Add("Satır sayısı farklı");
        if(source.Trim()==source && target.Trim()!=target) issues.Add("Baş/son boşluk");
        return issues.ToArray();
    }
}
