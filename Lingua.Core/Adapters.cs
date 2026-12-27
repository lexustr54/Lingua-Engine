using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using System.Net;

namespace Lingua.Core;

public interface ITextAdapter
{
    string Name { get; }
    bool Supports(string path);
    List<Segment> Extract(string text, ScanSettings settings);
}
public static class Adapters
{
    private static readonly List<ITextAdapter> Items=new(){new RpgMakerAdapter(),new JsonAdapter(),new CsvAdapter(),new IniAdapter(),new XmlAdapter(),new PoAdapter(),new RenPyAdapter(),new PlainAdapter()};
    public static IReadOnlyList<ITextAdapter> All=>Items.AsReadOnly();
    public static ITextAdapter? Find(string path)=>Items.FirstOrDefault(x=>x.Supports(path));
    public static bool Supports(string path)=>UnityAdapter.Supports(path)||UnrealLocres.Supports(path)||Find(path)!=null;
    public static ParsedDocument Parse(string path,byte[] bytes,ScanSettings options,string? physical=null,CancellationToken cancel=default)
    {
        if(UnityAdapter.Supports(path))return UnityAdapter.Parse(path,bytes,options,physical,cancel);
        if(UnrealLocres.Supports(path))return UnrealLocres.Parse(path,bytes,options);
        var adapter=Find(path)??throw new InvalidDataException("Desteklenmeyen dosya: "+path);
        var (text,enc,bom)=TextCodec.Decode(bytes,options.Encoding);
        var segments=adapter.Extract(text,options);
        if(segments.Select(s=>s.Key).Distinct(StringComparer.Ordinal).Count()!=segments.Count) throw new InvalidDataException("Tekrarlanan metin anahtarı.");
        return new(adapter.Name,text,enc,bom,segments);
    }
    internal static bool IsText(string? val,string key,ScanSettings s)
    {
        if(string.IsNullOrWhiteSpace(val)||val.Length>100000||!val.Any(char.IsLetter)) return false;
        if(s.IncludeTechnical) return true;
        var k=key.ToLowerInvariant().Split('/').Last();
        if(Regex.IsMatch(k,@"^(id|guid|uuid|path|file|filename|url|uri|icon|texture|sprite|sound|audio|image|script|command|type|class|plugin|version|hash|asset|resource|key|font|fontface|language|locale|color|colour|extension|format|encoding|address|password|token|apikey|api_key|username|email|variable|switch|tileset|charactername|battlername|facename|parallaxname|animationname|bgm|bgs|se|me|note)$")) return false;
        if(Regex.IsMatch(val,@"^(?:[a-z]+://|[A-Za-z]:[\\/]|res://|user://|[\\/]|#[A-Fa-f0-9]{3,8}$|[a-f0-9]{32,}$|\w+[.](?:png|jpg|ogg|wav|mp3|mp4|dll|exe|json|xml|rpy|js|asset|unity3d|ttf|otf)$)",RegexOptions.IgnoreCase)) return false;
        if(Regex.IsMatch(val,@"^[a-z0-9]+(?:_[a-z0-9]+)+$",RegexOptions.IgnoreCase)) return false;
        return true;
    }
    internal static string Quote(string value)=>JsonSerializer.Serialize(value,DataIO.Json);
    internal static string Pointer(string s)=>s.Replace("~","~0").Replace("/","~1");
    internal static Regex Ext(string extension)=>new(Regex.Escape(extension)+"$",RegexOptions.IgnoreCase);
}
public sealed class JsonAdapter:ITextAdapter
{
    public string Name=>"JSON / RPG Maker";
    public bool Supports(string path)=>path.EndsWith(".json",StringComparison.OrdinalIgnoreCase);
    public List<Segment> Extract(string text,ScanSettings settings)
    {
        var output=new List<Segment>(); byte[] utf8=Encoding.UTF8.GetBytes(text);
        var r=new Utf8JsonReader(utf8,new JsonReaderOptions{AllowTrailingCommas=true,CommentHandling=JsonCommentHandling.Skip,MaxDepth=128});
        var stack=new Stack<Frame>(); int lastByte=0,lastChar=0;
        int CharAt(long b){int at=checked((int)b);lastChar+=Encoding.UTF8.GetCharCount(utf8,lastByte,at-lastByte);lastByte=at;return lastChar;}
        string NextPath()
        {
            if(stack.Count==0)return "$";
            var f=stack.Peek();
            string child=f.Object?f.Property??throw new InvalidDataException("Eksik JSON anahtarı"): (f.Index++).ToString();
            f.Property=null; return f.Path+"/"+Adapters.Pointer(child);
        }
        while(r.Read())
        {
            switch(r.TokenType)
            {
                case JsonTokenType.PropertyName:stack.Peek().Property=r.GetString();break;
                case JsonTokenType.StartObject:case JsonTokenType.StartArray:
                    stack.Push(new Frame(NextPath(),r.TokenType==JsonTokenType.StartObject));break;
                case JsonTokenType.EndArray:case JsonTokenType.EndObject:stack.Pop();break;
                case JsonTokenType.String:
                    var key=NextPath(); var value=r.GetString()??"";
                    int start=CharAt(r.TokenStartIndex),end=CharAt(r.BytesConsumed);
                    if(Adapters.IsText(value,key,settings)) output.Add(new(key,value,start,end-start,Adapters.Quote,key));
                    break;
                default:NextPath();break;
            }
        }
        if(stack.Count!=0)throw new InvalidDataException("JSON tamamlanmamış.");
        return output;
    }
    private sealed class Frame(string path,bool obj){public string Path=path;public bool Object=obj;public string? Property;public int Index;}
}
// RPG Maker MV/MZ unpacked database: expose human-facing fields and known dialogue commands.
public sealed class RpgMakerAdapter:ITextAdapter
{
    public string Name=>"RPG Maker MV / MZ";
    public bool Supports(string path)
    {
        string rel=path.Replace('\\','/');
        return rel.Contains("data/",StringComparison.OrdinalIgnoreCase)&&Regex.IsMatch(rel.Split('/').Last(),@"^(Map\d+|MapInfos|Actors|Classes|Skills|Items|Weapons|Armors|Enemies|Troops|States|CommonEvents|System)\.json$",RegexOptions.IgnoreCase);
    }
    public List<Segment> Extract(string text,ScanSettings settings)
    {
        var all=new JsonAdapter().Extract(text,settings);
        if(settings.IncludeTechnical)return all;
        using var document=JsonDocument.Parse(text,new JsonDocumentOptions{AllowTrailingCommas=true,CommentHandling=JsonCommentHandling.Skip,MaxDepth=128});
        var root=document.RootElement;var result=new List<Segment>();
        var fields=new HashSet<string>(new[]{"name","nickname","profile","description","message1","message2","message3","message4","gameTitle","currencyUnit","displayName"},StringComparer.OrdinalIgnoreCase);
        var arrays=new HashSet<string>(new[]{"terms","elements","skillTypes","weaponTypes","armorTypes","equipTypes"},StringComparer.OrdinalIgnoreCase);
        foreach(var segment in all)
        {
            var parts=segment.Key.Split('/').Skip(1).Select(x=>x.Replace("~1","/").Replace("~0","~")).ToArray();
            int param=Array.IndexOf(parts,"parameters");
            if(param>=0)
            {
                JsonElement node=root;bool ok=true;
                foreach(var key in parts.Take(param))
                {
                    if(node.ValueKind==JsonValueKind.Array&&int.TryParse(key,out int index)&&index>=0&&index<node.GetArrayLength())node=node[index];
                    else if(node.ValueKind==JsonValueKind.Object&&node.TryGetProperty(key,out var child))node=child;
                    else{ok=false;break;}
                }
                if(ok&&node.ValueKind==JsonValueKind.Object&&node.TryGetProperty("code",out var code)&&code.TryGetInt32(out var c)&&param+1<parts.Length)
                {
                    var first=parts[param+1];
                    if(((c==401||c==405)&&first=="0")||(c==102&&first=="0")||((c==320||c==324||c==325)&&first=="1"))
                        result.Add(segment with{Context=$"RPG Maker event {c} • {segment.Key}"});
                }
                continue;
            }
            if(parts.Length>0&&(fields.Contains(parts.Last())||parts.Any(arrays.Contains)))result.Add(segment);
        }
        return result;
    }
}
public sealed class CsvAdapter:ITextAdapter
{
    public string Name=>"CSV / TSV / Godot";
    public bool Supports(string path)=>path.EndsWith(".csv",StringComparison.OrdinalIgnoreCase)||path.EndsWith(".tsv",StringComparison.OrdinalIgnoreCase);
    public sealed record Cell(string Value,int Start,int Length,bool Quoted);
    public static List<List<Cell>> Read(string text,char separator)
    {
        var rows=new List<List<Cell>>();var row=new List<Cell>();int i=0;
        while(i<text.Length)
        {
            int start=i;var val=new StringBuilder();bool quoted=text[i]=='"';
            if(quoted)
            {
                i++;bool closed=false;
                while(i<text.Length){char c=text[i++];if(c=='"'){if(i<text.Length&&text[i]=='"'){i++;val.Append('"');}else{closed=true;break;}}else val.Append(c);}
                if(!closed)throw new InvalidDataException("Kapanmayan CSV tırnağı.");
                if(i<text.Length&&text[i]!=separator&&text[i]!='\r'&&text[i]!='\n')throw new InvalidDataException("CSV tırnağından sonra geçersiz karakter.");
            }else while(i<text.Length&&text[i]!=separator&&text[i]!='\r'&&text[i]!='\n')val.Append(text[i++]);
            row.Add(new(val.ToString(),start,i-start,quoted));
            if(i>=text.Length){rows.Add(row);break;}
            if(text[i]==separator){i++;if(i==text.Length){row.Add(new("",i,0,false));rows.Add(row);}continue;}
            if(text[i++]=='\r'&&i<text.Length&&text[i]=='\n')i++;
            rows.Add(row);row=new();
        }
        return rows;
    }
    public static char Detect(string text)
    {
        var head=text.Split('\n')[0];var options=new[]{',',';','\t'};
        return options.OrderByDescending(c=>head.Count(x=>x==c)).First();
    }
    public static string Quote(string val,char sep,bool force=false)=>force||val.Contains(sep)||val.Contains('"')||val.Contains('\r')||val.Contains('\n')?'"'+val.Replace("\"","\"\"")+'"':val;
    public List<Segment> Extract(string text,ScanSettings settings)
    {
        var sep=Detect(text);var rows=Read(text,sep);var result=new List<Segment>();
        if(rows.Count<2)return result;
        var selected=settings.CsvColumns.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var columns=rows[0].Select((cell,i)=>(cell,i)).Where(x=>selected.Contains(x.cell.Value.Trim())).ToList();
        if(columns.Count==0)throw new InvalidDataException("CSV kaynak sütunu bulunamadı (ayarlar: kaynak sütunları).");
        for(int i=1;i<rows.Count;i++)foreach(var col in columns)
        {
            if(rows[i].Count<=col.i)continue;var c=rows[i][col.i];
            if(Adapters.IsText(c.Value,col.cell.Value,settings))result.Add(new($"row/{i}/col/{col.i}",c.Value,c.Start,c.Length,v=>Quote(v,sep,c.Quoted),$"{col.cell.Value} · satır {i+1}"));
        }
        return result;
    }
}
public sealed class IniAdapter:ITextAdapter
{
    public string Name=>"INI / Properties / CFG";
    public bool Supports(string path)=>new[]{".ini",".properties",".cfg",".lang"}.Contains(Path.GetExtension(path),StringComparer.OrdinalIgnoreCase);
    public List<Segment> Extract(string text,ScanSettings settings)
    {
        var result=new List<Segment>();int i=0;
        foreach(Match m in Regex.Matches(text,@"(?m)^[ \t]*(?<key>[^#;=:\[\r\n][^=:\r\n]*?)[ \t]*[=:][ \t]*(?<value>[^\r\n]*)"))
        {
            var v=m.Groups["value"];string key=m.Groups["key"].Value.Trim();
            if(v.Value.EndsWith('\\'))continue; // continuations are not supported
            if(Adapters.IsText(v.Value,key,settings))result.Add(new($"line/{i}/{key}",v.Value,v.Index,v.Length,x=>x.Contains('\n')||x.Contains('\r')?throw new InvalidDataException("INI değerinde satır sonu olamaz."):x,key));
            i++;
        }
        return result;
    }
}
public sealed class XmlAdapter:ITextAdapter
{
    public string Name=>"XML / RESX";
    public bool Supports(string path)=>new[]{".xml",".resx"}.Contains(Path.GetExtension(path),StringComparer.OrdinalIgnoreCase);
    public List<Segment> Extract(string text,ScanSettings settings)
    {
        using(var reader=XmlReader.Create(new StringReader(text),new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=64*1024*1024}))_ = XDocument.Load(reader);
        var result=new List<Segment>();int index=0;
        // Only leaf text between matching tags: no attributes, CDATA, comments, mixed markup or DTDs.
        foreach(Match m in Regex.Matches(text,@"<!--[\s\S]*?-->|<!\[CDATA\[[\s\S]*?\]\]>|<(?<tag>[\w:.-]+)(?:\s+[^<>]*?)?>(?<value>[^<>]+)</\k<tag>\s*>"))
        {
            if(!m.Groups["tag"].Success)continue;
            var value=m.Groups["value"];string tag=m.Groups["tag"].Value;
            string decoded=WebUtility.HtmlDecode(value.Value);
            if(Adapters.IsText(decoded,tag,settings))result.Add(new($"leaf/{index}/{tag}",decoded,value.Index,value.Length,v=>System.Security.SecurityElement.Escape(v)??"",tag));
            index++;
        }
        return result;
    }
}
public sealed class PoAdapter:ITextAdapter
{
    public string Name=>"Gettext PO / Godot";
    public bool Supports(string path)=>path.EndsWith(".po",StringComparison.OrdinalIgnoreCase);
    private static readonly Regex Blocks=new(@"(?m)^msgid[ \t]+(?<id>""(?:\\.|[^""\\\r\n])*""(?:\r?\n""(?:\\.|[^""\\\r\n])*"")*)[ \t]*\r?\nmsgstr[ \t]+(?<str>""(?:\\.|[^""\\\r\n])*""(?:\r?\n""(?:\\.|[^""\\\r\n])*"")*)",RegexOptions.Compiled);
    public List<Segment> Extract(string text,ScanSettings settings)
    {
        var result=new List<Segment>();int i=0;
        foreach(Match m in Blocks.Matches(text))
        {
            string Decode(string block)=>string.Concat(Regex.Matches(block,@"""(?:\\.|[^""\\\r\n])*""").Select(x=>JsonSerializer.Deserialize<string>(x.Value)??""));
            var source=Decode(m.Groups["id"].Value);var value=m.Groups["str"];var existing=Decode(value.Value);
            if(!string.IsNullOrWhiteSpace(source))result.Add(new($"msg/{i}",source,value.Index,value.Length,Adapters.Quote,"Gettext msgid",existing));
            i++;
        }
        return result;
    }
}
public sealed class RenPyAdapter:ITextAdapter
{
    public string Name=>"Ren'Py translation strings";
    public bool Supports(string path)=>path.EndsWith(".rpy",StringComparison.OrdinalIgnoreCase);
    public List<Segment> Extract(string text,ScanSettings settings)
    {
        var result=new List<Segment>();int i=0;bool translateStrings=false;
        var lines=Regex.Matches(text,@"(?m)^[^\r\n]*");
        string? old=null;
        foreach(Match line in lines)
        {
            string s=line.Value;
            if(s.StartsWith("translate ")&&!char.IsWhiteSpace(s[0])){translateStrings=Regex.IsMatch(s,@"^translate\s+\w+\s+strings\s*:");old=null;continue;}
            if(s.Length>0&&!char.IsWhiteSpace(s[0])&&!s.StartsWith('#')){translateStrings=false;old=null;}
            if(!translateStrings)continue;
            var m=Regex.Match(s,@"^\s*(?<kind>old|new)\s+(?<value>""(?:\\.|[^""\\])*"")\s*(?:#.*)?$");
            if(!m.Success)continue;
            var value=m.Groups["value"];string textValue=JsonSerializer.Deserialize<string>(value.Value)??"";
            if(m.Groups["kind"].Value=="old"){old=textValue;continue;}
            if(!string.IsNullOrEmpty(old))result.Add(new($"string/{i++}",old,line.Index+value.Index,value.Length,Adapters.Quote,"Ren'Py strings",textValue==old?"":textValue));
            old=null;
        }
        if(settings.RenPyOriginal)
        {
            bool inLabel=false;int blockedIndent=-1;
            foreach(Match line in lines)
            {
                var s=line.Value;var trimmed=s.TrimStart();int indent=s.Length-trimmed.Length;
                if(trimmed.Length==0||trimmed.StartsWith('#'))continue;
                if(indent==0){inLabel=Regex.IsMatch(trimmed,@"^label\s+[A-Za-z_][A-Za-z0-9_]*(?:\([^)]*\))?\s*:");blockedIndent=-1;continue;}
                if(!inLabel)continue;
                if(blockedIndent>=0){if(indent>blockedIndent)continue;blockedIndent=-1;}
                if(Regex.IsMatch(trimmed,@"^(?:python|screen|init|transform|style|image)\b.*:\s*(?:#.*)?$")){blockedIndent=indent;continue;}
                // Say/narration statements in labels, excluding assignments, calls,
                // single-line Python and menu/control statements. Opt-in only.
                var m=Regex.Match(s,@"^\s*(?:(?<speaker>[A-Za-z_][A-Za-z0-9_]*)\s+)?(?<value>""(?:\\.|[^""\\])*"")\s*(?:#.*)?$");
                if(!m.Success)continue;
                var who=m.Groups["speaker"].Value;
                if(new[]{"return","jump","call","play","queue","stop","show","hide","scene","with","voice","image","define","default","python","window","pause","pass","label","extend","text"}.Contains(who,StringComparer.OrdinalIgnoreCase))continue;
                string val;try{val=JsonSerializer.Deserialize<string>(m.Groups["value"].Value)??"";}catch(JsonException){continue;}
                if(!Adapters.IsText(val,"text",settings))continue;
                var v=m.Groups["value"];result.Add(new("say/"+line.Index,val,line.Index+v.Index,v.Length,Adapters.Quote,"Ren’Py senaryo • "+(who.Length==0?"Anlatıcı":who)));
            }
        }
        return result;
    }
}
public sealed class PlainAdapter:ITextAdapter
{
    public string Name=>"Plain text";
    public bool Supports(string path)=>path.EndsWith(".txt",StringComparison.OrdinalIgnoreCase);
    public List<Segment> Extract(string text,ScanSettings settings)
    {
        var output=new List<Segment>();if(!settings.IncludePlainText)return output;
        int i=0;foreach(Match m in Regex.Matches(text,@"(?m)^[^\r\n]+"))
        { if(Adapters.IsText(m.Value,"text",settings)) output.Add(new($"line/{i}",m.Value,m.Index,m.Length,x=>x.Contains('\r')||x.Contains('\n')?throw new InvalidDataException("TXT satırı bölünemez."):x,$"Satır {i+1}"));i++; }
        return output;
    }
}
