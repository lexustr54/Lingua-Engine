using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;
using AssetsTools.NET;
using AssetsTools.NET.Extra;

namespace Lingua.Core;

/// <summary>Unity serialized files and UnityFS bundles. Only recognized localization
/// TextAssets and I2 text entries are edited. All other assets remain untouched.</summary>
public static class UnityAdapter
{
    public const string Name="Unity • paket yerelleştirme";
    public const long MaxBytes=1280L*1024*1024; // compressed bundles
    public const long MaxSerializedBytes=16L*1024*1024*1024;
    private const int MaxText=32*1024*1024;
    private static readonly UTF8Encoding Utf8=new(false,true);
    public static bool Supports(string path)=>new[]{".assets",".unity3d",".bundle",".assetbundle"}.Contains(Path.GetExtension(path),StringComparer.OrdinalIgnoreCase);
    private static bool IsBundle(byte[] bytes)=>bytes.AsSpan().StartsWith("UnityFS\0"u8);
    private static bool IsLanguageName(string name)=>Regex.IsMatch(name,@"(?:locali[sz]|language|dialog|subtitle|translation|strings|texts|i2languages|\benglish\b|(?:^|[_/.-])en(?:$|[_/.-]))",RegexOptions.IgnoreCase);
    private static bool Safe(Exception ex)=>ex is not (OutOfMemoryException or StackOverflowException or OperationCanceledException);
    public static ParsedDocument Parse(string path,byte[] bytes,ScanSettings settings,string? physical=null,CancellationToken cancel=default)
    {
        Result result;
        try{result=Run(path,bytes,settings,physical,null,cancel);}
        catch(Exception ex)when(Safe(ex)){throw new InvalidDataException("Unity paketi okunamadı: "+ex.Message,ex);}
        if(result.Segments.Count==0&&result.Notes.Count>0)throw new InvalidDataException(string.Join(" • ",result.Notes.Take(4)));
        return new(Name,"",TextEncoding.Utf8,false,result.Segments,map=>Run(path,bytes,settings,physical,map,CancellationToken.None).Output??throw new InvalidDataException("Unity çıktısı oluşturulamadı."),result.Notes);
    }
    // Serialized assets are random-access files: read their metadata and only the
    // individual TextAsset/MonoBehaviour blobs. Never allocate the whole archive.
    public static bool IsSerializedPath(string path)=>Path.GetExtension(path).Equals(".assets",StringComparison.OrdinalIgnoreCase);
    public static ParsedDocument ParseFile(string path,string physical,ScanSettings settings,CancellationToken cancel=default,string? originalPhysical=null)
    {
        Result result;
        try{result=RunSerializedFile(physical,originalPhysical??physical,settings,null,null,cancel);}
        catch(Exception ex)when(Safe(ex)){throw new InvalidDataException("Unity dosyası okunamadı: "+ex.Message,ex);}
        if(result.Segments.Count==0&&result.Notes.Count>0)throw new InvalidDataException(string.Join(" • ",result.Notes.Take(4)));
        return new(Name,"",TextEncoding.Utf8,false,result.Segments,_=>throw new InvalidOperationException("Büyük Unity dosyası için disk tabanlı render kullanın."),result.Notes);
    }
    public static void RenderFile(string physical,string originalPhysical,string destination,ScanSettings settings,IReadOnlyDictionary<string,string> changes)
        =>RunSerializedFile(physical,originalPhysical,settings,changes,destination,CancellationToken.None);
    private static Result RunSerializedFile(string physical,string originalPhysical,ScanSettings settings,IReadOnlyDictionary<string,string>? changes,string? destination,CancellationToken token)
    {
        var manager=new AssetsManager();var output=new List<Segment>();var notes=new List<string>();var applied=new HashSet<string>(StringComparer.Ordinal);var found=new HashSet<string>(StringComparer.Ordinal);
        try
        {
            bool classData=LoadSchema(manager,originalPhysical,notes);
            using var source=new FileStream(physical,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.RandomAccess);
            if(source.Length>MaxSerializedBytes)throw new InvalidDataException("Unity serialized dosya sınırı: 16 GiB.");
            if(!AssetsFile.IsAssetsFile(new AssetsFileReader(source),0,source.Length))throw new InvalidDataException("Desteklenmeyen serialized assets başlığı.");
            source.Position=0;
            // The original logical path keeps Managed assembly resolution local to the game.
            var inst=manager.LoadAssetsFile(source,originalPhysical,false);
            Process(inst,"a",manager,classData,settings,changes,output,applied,found,notes,token);
            if(changes==null)return new(output,notes,null);
            EnsureApplied(changes,applied);
            using(var writer=new AssetsFileWriter(destination!))inst.file.Write(writer);
            if(new FileInfo(destination!).Length>MaxSerializedBytes)throw new InvalidDataException("Unity çıktı boyut sınırı.");
            return new(output,notes,null);
        }
        finally{manager.MonoTempGenerator?.Dispose();manager.UnloadAll(true);}
    }
    private static bool LoadSchema(AssetsManager manager,string actual,List<string> notes)
    {
        bool classData=false;
        using var classStream=typeof(UnityAdapter).Assembly.GetManifestResourceStream("Lingua.UnityClassData");
        if(classStream!=null){try{manager.LoadClassPackage(classStream);classData=true;}catch(Exception ex)when(Safe(ex)){notes.Add("Unity tip veritabanı yüklenemedi: "+ex.Message);}}
        else
        {
            var data=Path.Combine(AppContext.BaseDirectory,"UnityData","classdata.tpk");
            if(File.Exists(data)){manager.LoadClassPackage(data);classData=true;}
        }
        var managed=FindManaged(actual);
        if(managed!=null&&classData)manager.MonoTempGenerator=new SafeMonoGenerator(managed);
        return classData;
    }
    private sealed record Result(List<Segment> Segments,List<string> Notes,byte[]? Output);
    private static Result Run(string path,byte[] bytes,ScanSettings settings,string? physical,IReadOnlyDictionary<string,string>? changes,CancellationToken token)
    {
        if(bytes.LongLength>MaxBytes)throw new InvalidDataException("Unity paket sınırı: 1280 MiB.");
        var manager=new AssetsManager();var output=new List<Segment>();var notes=new List<string>();var applied=new HashSet<string>(StringComparer.Ordinal);var found=new HashSet<string>(StringComparer.Ordinal);
        string actual=physical??Path.Combine(Path.GetTempPath(),Path.GetFileName(path));
        try
        {
            bool classData=LoadSchema(manager,actual,notes);
            using var source=new MemoryStream(bytes,false);
            bool bundled=IsBundle(bytes);
            if(bundled)
            {
                // Read block info before any full LZMA decompression. Prevent oversized archives.
                using var probe=new MemoryStream(bytes,false);
                var header=new AssetBundleFile();header.Read(new AssetsFileReader(probe));
                var expanded=header.BlockAndDirInfo.BlockInfos.Sum(b=>(long)b.DecompressedSize);
                if(expanded>3L*1024*1024*1024)throw new InvalidDataException("Unity açılmış paket sınırı: 3 GiB.");
                var bundle=manager.LoadBundleFile(source,actual,true);
                if(bundle.file.BlockAndDirInfo.DirectoryInfos.Count>20000)throw new InvalidDataException("Unity paket giriş sınırı.");
                // Register bundle members without loading arbitrary external files.
                var instances=new List<(int Index,AssetsFileInstance Instance)>();
                for(int i=0;i<bundle.file.BlockAndDirInfo.DirectoryInfos.Count;i++)
                {
                    token.ThrowIfCancellationRequested();
                    if(!bundle.file.IsAssetsFile(i))continue;
                    var name=bundle.file.BlockAndDirInfo.DirectoryInfos[i].Name;
                    if(Path.IsPathRooted(name)||name.Contains("..")||name.Contains(':')||name.Contains('\\')){notes.Add("Güvensiz paket üye adı atlandı.");continue;}
                    try{var instance=manager.LoadAssetsFileFromBundle(bundle,i,false);if(instance!=null)instances.Add((i,instance));}
                    catch(Exception ex)when(Safe(ex)){if(notes.Count<20)notes.Add(name+": "+ex.Message);}
                }
                foreach(var pair in instances)
                {
                    token.ThrowIfCancellationRequested();
                    if(Process(pair.Instance,"b"+pair.Index,manager,classData,settings,changes,output,applied,found,notes,token))
                        bundle.file.BlockAndDirInfo.DirectoryInfos[pair.Index].SetNewData(pair.Instance.file);
                }
                if(changes==null)return new(output,notes,null);
                EnsureApplied(changes,applied);
                if(applied.Count==0)return new(output,notes,bytes);
                // Write to a temporary file, then deterministic LZ4 recompression. No source writes.
                string temp=Path.Combine(Path.GetTempPath(),"lingua-unity-"+Guid.NewGuid().ToString("N"));
                string packed=temp+".packed";
                try
                {
                    using(var writer=new AssetsFileWriter(temp))bundle.file.Write(writer);
                    var rebuilt=new AssetBundleFile();
                    try{rebuilt.Read(new AssetsFileReader(File.OpenRead(temp)));using var writer=new AssetsFileWriter(packed);rebuilt.Pack(writer,AssetBundleCompressionType.LZ4);}
                    finally{rebuilt.Close();}
                    if(new FileInfo(packed).Length>MaxBytes)throw new InvalidDataException("Unity çıktı boyutu sınırı.");
                    return new(output,notes,File.ReadAllBytes(packed));
                }
                finally{if(File.Exists(temp))File.Delete(temp);if(File.Exists(packed))File.Delete(packed);}
            }
            else
            {
                if(!AssetsFile.IsAssetsFile(new AssetsFileReader(source),0,source.Length))throw new InvalidDataException("Desteklenmeyen Unity dosya başlığı. UnityFS veya serialized assets bekleniyor.");
                source.Position=0;var inst=manager.LoadAssetsFile(source,actual,false);
                Process(inst,"a",manager,classData,settings,changes,output,applied,found,notes,token);
                if(changes==null)return new(output,notes,null);
                EnsureApplied(changes,applied);
                using var memory=new MemoryStream();using(var writer=new AssetsFileWriter(memory))inst.file.Write(writer);
                var rendered=memory.ToArray();if(rendered.LongLength>MaxBytes)throw new InvalidDataException("Unity çıktı boyutu sınırı.");
                return new(output,notes,rendered);
            }
        }
        finally{manager.MonoTempGenerator?.Dispose();manager.UnloadAll(true);}
    }
    private static void EnsureApplied(IReadOnlyDictionary<string,string> changes,HashSet<string> applied)
    {
        if(changes.Count!=applied.Count||changes.Keys.Any(k=>!applied.Contains(k)))throw new InvalidDataException("Unity'de çeviri anahtarı kayıp veya güvenli düzenleme yapılamadı. Hiçbir dosya değiştirilmedi.");
    }
    private static string? FindManaged(string physical)
    {
        var d=new DirectoryInfo(Path.GetDirectoryName(physical)!);
        for(int i=0;i<4&&d!=null;i++,d=d.Parent)
        {
            var path=Path.Combine(d.FullName,"Managed");
            if(!Directory.Exists(path))continue;
            try{_ = Paths.Under(path,"probe.dll");return path;}catch{return null;}
        }
        return null;
    }
    private sealed class SafeMonoGenerator(string path):IMonoBehaviourTemplateGenerator
    {
        private readonly MonoCecilTempGenerator generator=new(path);
        public AssetTypeTemplateField GetTemplateField(AssetTypeTemplateField baseField,string assemblyName,string nameSpace,string className,UnityVersion unityVersion)
        {
            string name=assemblyName.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)?assemblyName:assemblyName+".dll";
            if(name!=Path.GetFileName(name)||name.Contains(':')||name.Contains('\\')||name.Contains('/'))return null!;
            try{_ = Paths.Under(path,name);}catch{return null!;}
            return generator.GetTemplateField(baseField,assemblyName,nameSpace,className,unityVersion);
        }
        public void Dispose()=>generator.Dispose();
    }
    private static byte[] Raw(AssetsFileInstance inst,AssetFileInfo info)
    {
        if(info.ByteSize>MaxText)throw new InvalidDataException("Yerelleştirme varlığı 32 MiB sınırını aşıyor.");
        long offset=info.GetAbsoluteByteOffset(inst.file);
        var r=inst.file.Reader;
        if(offset<0||offset+info.ByteSize>r.BaseStream.Length)throw new InvalidDataException("Unity varlık aralığı geçersiz.");
        r.Position=offset;var data=r.ReadBytes((int)info.ByteSize);
        if(data.Length!=info.ByteSize)throw new EndOfStreamException();
        return data;
    }
    private static bool Process(AssetsFileInstance inst,string prefix,AssetsManager manager,bool classData,ScanSettings settings,IReadOnlyDictionary<string,string>? changes,List<Segment> output,HashSet<string> applied,HashSet<string> found,List<string> notes,CancellationToken token)
    {
        bool dirty=false;
        if(inst.file.Header.Endianness){notes.Add("Big-endian Unity dosyası henüz desteklenmiyor.");return false;}
        if(classData)try{manager.LoadClassDatabaseFromPackage(inst.file.Metadata.UnityVersion);}catch(Exception ex)when(Safe(ex)){notes.Add("Unity sınıf şeması: "+ex.Message);}
        var file=inst.file;
        var textNames=new List<string>();bool diagnostic=changes==null&&file.Reader.BaseStream.Length>UnityAdapter.MaxBytes;
        foreach(var info in file.GetAssetsOfType(AssetClassID.TextAsset))
        {
            token.ThrowIfCancellationRequested();
            if(info.ByteSize<8||info.ByteSize>MaxText)continue;
            var root=prefix+"/"+info.PathId.ToString(System.Globalization.CultureInfo.InvariantCulture)+"/text/";
            if(changes!=null&&!changes.Keys.Any(k=>k.StartsWith(root,StringComparison.Ordinal)))continue;
            try
            {
                var raw=Raw(inst,info);int pos=0;
                byte[] nameBytes=ReadAligned(raw,ref pos);string name=Utf8.GetString(nameBytes);
                if(diagnostic&&textNames.Count<80)textNames.Add(name.Length>140?name[..140]:name);
                int scriptStart=pos;byte[] script=ReadAligned(raw,ref pos);
                var document=TextDocument(name,script,settings);
                if(document==null)continue;
                var map=new Dictionary<string,string>();
                foreach(var seg in document.Segments)
                {
                    string key=root+seg.Key;
                    if(!found.Add(key))throw new InvalidDataException("Unity anahtarı tekrarı.");
                    if(changes==null)output.Add(seg with{Key=key,Context=$"Unity TextAsset • {name} • {seg.Context}"});
                    else if(changes.TryGetValue(key,out var value)){map.Add(seg.Key,value);applied.Add(key);}
                }
                if(map.Count>0)
                {
                    byte[] translated=document.Render(map);using var m=new MemoryStream();
                    m.Write(raw,0,scriptStart);using(var w=new BinaryWriter(m,Encoding.UTF8,true)){w.Write(translated.Length);w.Write(translated);while(m.Position%4!=0)w.Write((byte)0);}
                    m.Write(raw,pos,raw.Length-pos);
                    info.SetNewData(m.ToArray());dirty=true;
                }
            }
            catch(Exception ex)when(Safe(ex)){if(changes!=null)throw new InvalidDataException("Unity TextAsset düzenleme başarısız: "+root,ex);if(notes.Count<30)notes.Add("TextAsset "+info.PathId+": "+ex.Message);}
        }
        // I2 stores an English column and a list of term IDs, sometimes in a MonoBehaviour.
        // Read only a likely language table, not arbitrary scripts or object names.
        foreach(var info in file.GetAssetsOfType(AssetClassID.MonoBehaviour))
        {
            token.ThrowIfCancellationRequested();
            if(info.ByteSize<128||info.ByteSize>MaxText)continue;
            string root=prefix+"/"+info.PathId.ToString(System.Globalization.CultureInfo.InvariantCulture)+"/i2/";
            if(changes!=null&&!changes.Keys.Any(k=>k.StartsWith(root,StringComparison.Ordinal)))continue;
            try
            {
                var raw=Raw(inst,info);
                if(raw.AsSpan().IndexOf("English"u8)<0&&raw.AsSpan().IndexOf("english"u8)<0&&raw.AsSpan().IndexOf("I2Languages"u8)<0)continue;
                if(!file.Metadata.TypeTreeEnabled&&!classData){if(notes.Count<30)notes.Add("I2: tip şeması eksik (classdata.tpk).");continue;}
                var bf=manager.GetBaseField(inst,info);
                var tables=FindI2(bf).ToList();
                if(tables.Count==0){if(notes.Count<30)notes.Add("I2 adayı "+info.PathId+": dil tablosu şeması bulunamadı.");continue;}
                // Refuse mismatched Mono schemas rather than mutating a partial serialization.
                if(!bf.WriteToByteArray().AsSpan().SequenceEqual(raw)){if(notes.Count<30)notes.Add("I2 "+info.PathId+": şema birebir yeniden serileşmedi; güvenlik için atlandı.");continue;}
                bool edit=false;
                for(int t=0;t<tables.Count;t++)
                {
                    var terms=ArrayField(tables[t]["mTerms"]);var langs=ArrayField(tables[t]["mLanguages"]);
                    if(terms==null||langs==null)continue;
                    int en=langs.Children.FindIndex(x=>StringValue(x["Code"]).Equals("en",StringComparison.OrdinalIgnoreCase)||StringValue(x["Code"]).StartsWith("en-",StringComparison.OrdinalIgnoreCase)||StringValue(x["Name"]).Equals("English",StringComparison.OrdinalIgnoreCase));
                    if(en<0){if(notes.Count<30)notes.Add("I2 tablosu "+info.PathId+": İngilizce dil yuvası bulunamadı.");continue;}
                    for(int i=0;i<terms.Children.Count;i++)
                    {
                        var term=terms.Children[i];var key=StringValue(term["Term"]);var type=term["TermType"];if(string.IsNullOrEmpty(key)||(!type.IsDummy&&type.AsInt!=0))continue;
                        var values=ArrayField(term["Languages"]);if(values==null||en>=values.Children.Count)continue;
                        var valueField=values.Children[en];string original=StringValue(valueField);
                        if(!Adapters.IsText(original,"text",settings))continue;
                        string id=root+t+"/"+i+"/"+Adapters.Pointer(key);
                        if(!found.Add(id))throw new InvalidDataException("I2 anahtarı tekrarı.");
                        if(changes==null)output.Add(new(id,original,0,0,x=>x,"Unity I2 • "+key+" • English dil yuvası"));
                        else if(changes.TryGetValue(id,out string? value)){valueField.AsString=value;applied.Add(id);edit=true;}
                    }
                }
                if(edit){info.SetNewData(bf);dirty=true;}
            }
            catch(Exception ex)when(Safe(ex)){if(changes!=null)throw new InvalidDataException("Unity I2 düzenleme başarısız: "+root,ex);if(notes.Count<30)notes.Add("I2 "+info.PathId+": "+ex.Message);}
        }
        if(diagnostic)notes.Add("Büyük Unity varlık dizini: "+file.GetAssetsOfType(AssetClassID.TextAsset).Count+" TextAsset, "+file.GetAssetsOfType(AssetClassID.MonoBehaviour).Count+" MonoBehaviour. TextAsset adları: "+string.Join(", ",textNames));
        if(output.Count>Scanner.EntryLimit)throw new InvalidDataException("Unity metin sınırı.");
        return dirty;
    }
    private static byte[] ReadAligned(byte[] raw,ref int pos)
    {
        if(pos<0||pos>raw.Length-4)throw new InvalidDataException("Unity dizge uzunluğu yok.");
        int n=BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(pos,4));pos+=4;
        if(n<0||n>raw.Length-pos||n>MaxText)throw new InvalidDataException("Geçersiz Unity dizgesi.");
        byte[] data=raw.AsSpan(pos,n).ToArray();pos=checked((pos+n+3)&~3);
        if(pos>raw.Length)throw new InvalidDataException("Unity dizge hizalaması geçersiz.");
        return data;
    }
    private static ParsedDocument? TextDocument(string name,byte[] data,ScanSettings settings)
    {
        if(!IsLanguageName(name)&&!settings.IncludeTechnical)return null;
        if(data.Length==0||data.Length>MaxText)return null;
        var (text,_,_)=TextCodec.Decode(data,TextEncoding.Auto);
        var trim=text.TrimStart();
        string extension=Path.GetExtension(name).ToLowerInvariant();
        if(extension is not (".json" or ".csv" or ".tsv" or ".xml" or ".txt" or ".po" or ".ini"))
        {
            if(trim.StartsWith('{')||trim.StartsWith('['))extension=".json";
            else if(trim.StartsWith("<",StringComparison.Ordinal))extension=".xml";
            else if(Regex.IsMatch(text.Split('\n')[0],@"(?:^|[,;\t])\s*(?:en|english|source|text|dialogue)\s*(?:[,;\t]|$)",RegexOptions.IgnoreCase))extension=".csv";
            else if(settings.IncludePlainText)extension=".txt";
            else return null;
        }
        return Adapters.Parse("localization"+extension,data,settings with{Encoding=TextEncoding.Auto,IncludePlainText=settings.IncludePlainText||extension==".txt"});
    }
    private static string StringValue(AssetTypeValueField f)=>f==null||f.IsDummy||f.TemplateField.ValueType!=AssetValueType.String?"":f.AsString;
    private static AssetTypeValueField? ArrayField(AssetTypeValueField f)=>f==null||f.IsDummy?null:!f["Array"].IsDummy?f["Array"]:null;
    private static IEnumerable<AssetTypeValueField> FindI2(AssetTypeValueField field,int depth=0)
    {
        if(depth>12||field.IsDummy)yield break;
        if(ArrayField(field["mTerms"])!=null&&ArrayField(field["mLanguages"])!=null){yield return field;yield break;}
        foreach(var child in field.Children)
        {
            if(child.Children.Count==0||child.Children.Count>10000)continue;
            foreach(var v in FindI2(child,depth+1))yield return v;
        }
    }
}
