using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Lingua.Core;

/// <summary>Only the explicitly requested setup downloads the official model.
/// The worker itself communicates solely over redirected local process pipes.</summary>
public sealed class OfflineModel
{
    public static readonly Uri OfficialModel=new("https://argos-net.com/v1/translate-en_tr-1_5.argosmodel");
    public const long MaxDownload=512L*1024*1024;
    private const long MaxExpanded=1024L*1024*1024;
    public string ModelPath {get;}
    private static readonly HttpClient Client=new(new HttpClientHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromMinutes(10)};
    public OfflineModel(string modelPath)=>ModelPath=Path.GetFullPath(modelPath);
    public bool IsReady {get {try{Validate(ModelPath);return true;}catch{return false;}}}
    private static void Validate(string root)
    {
        if(!Directory.Exists(root))throw new InvalidDataException("İngilizce–Türkçe modeli bulunamadı.");
        // Older CTranslate2 packages need not include optional config.json.
        foreach(var required in new[]{"sentencepiece.model","model/model.bin"})if(!File.Exists(Path.Combine(root,required)))throw new InvalidDataException("Modelde eksik dosya: "+required+"; bulunan: "+string.Join(", ",Directory.EnumerateFiles(root,"*",SearchOption.AllDirectories).Take(24).Select(f=>Path.GetRelativePath(root,f))));
        var meta=Path.Combine(root,"metadata.json");if(!File.Exists(meta)||new FileInfo(meta).Length>1024*1024)throw new InvalidDataException("Model metadata dosyası geçersiz.");
        using var json=JsonDocument.Parse(File.ReadAllText(meta));var r=json.RootElement;
        if(r.GetProperty("from_code").GetString()!="en"||r.GetProperty("to_code").GetString()!="tr")throw new InvalidDataException("Bu paket İngilizce–Türkçe modeli değil.");
    }
    public async Task DownloadAsync(IProgress<string>? progress,CancellationToken token)
    {
        if(IsReady)return;
        string parent=Path.GetDirectoryName(ModelPath)!;Directory.CreateDirectory(parent);
        string path=Path.Combine(parent,"download-"+Guid.NewGuid().ToString("N")+".argosmodel");
        try
        {
            // Only official HTTPS host, no user text or credentials.
            using var response=await Client.GetAsync(OfficialModel,HttpCompletionOption.ResponseHeadersRead,token);
            response.EnsureSuccessStatusCode();long? total=response.Content.Headers.ContentLength;
            if(total>MaxDownload)throw new InvalidDataException("Model indirme boyutu sınırını aşıyor.");
            await using(var src=await response.Content.ReadAsStreamAsync(token))
            await using(var dst=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None,81920,true))
            {
                byte[] buffer=new byte[81920];long count=0;int read;long previous=-1000000;
                while((read=await src.ReadAsync(buffer,token))>0)
                {
                    count+=read;if(count>MaxDownload)throw new InvalidDataException("Model indirme boyutu sınırını aşıyor.");
                    await dst.WriteAsync(buffer.AsMemory(0,read),token);
                    if(count-previous>=1000000){previous=count;progress?.Report(total>0?$"Model indiriliyor: {100.0*count/total.Value:F0}%":$"Model indiriliyor: {count/1048576.0:F1} MB");}
                }
                if(total.HasValue&&count!=total.Value)throw new EndOfStreamException("Model indirmesi eksik.");
            }
            progress?.Report("Model denetleniyor ve çıkarılıyor…");await Task.Run(()=>InstallPackage(path,token),token);
        }
        finally{if(File.Exists(path))File.Delete(path);}
    }
    public void InstallPackage(string package,CancellationToken token=default)
    {
        if(IsReady)return;
        if(!File.Exists(package)||new FileInfo(package).Length>MaxDownload)throw new InvalidDataException("Model paketi eksik veya çok büyük.");
        string parent=Path.GetDirectoryName(ModelPath)!;Directory.CreateDirectory(parent);
        string stage=Path.Combine(parent,"stage-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(stage);
        try
        {
            using(var zip=ZipFile.OpenRead(package))
            {
                if(zip.Entries.Count>5000)throw new InvalidDataException("Model paketi çok fazla dosya içeriyor.");
                var meta=zip.Entries.Where(e=>e.FullName.EndsWith("/metadata.json",StringComparison.Ordinal)||e.FullName=="metadata.json").ToList();
                if(meta.Count!=1)throw new InvalidDataException("Tek model metadata dosyası bekleniyor.");
                string prefix=meta[0].FullName[..^"metadata.json".Length];long total=0;
                var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach(var entry in zip.Entries)
                {
                    token.ThrowIfCancellationRequested();
                    if(!entry.FullName.StartsWith(prefix,StringComparison.Ordinal)||entry.FullName.EndsWith('/'))continue;
                    string rel=entry.FullName[prefix.Length..];
                    // A local inference package has data only. Never extract code or unrelated assets.
                    if(rel!="metadata.json"&&rel!="sentencepiece.model"&&!rel.StartsWith("model/",StringComparison.Ordinal))continue;
                    if(!seen.Add(rel))throw new InvalidDataException("Tekrarlanan model yolu.");
                    if(rel.Contains('\\')||rel.Contains(':')||rel.StartsWith('/')||rel.Split('/').Any(p=>p is "" or "." or ".."||p.EndsWith('.')||p.EndsWith(' ')||p.Any(c=>c<' '||"<>|\"?*".Contains(c))||Regex.IsMatch(p,@"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)",RegexOptions.IgnoreCase)))throw new InvalidDataException("Güvensiz model dosya yolu.");
                    if(((entry.ExternalAttributes>>16)&0xF000)==0xA000)throw new InvalidDataException("Model arşivinde bağlantı bulundu.");
                    if(entry.Length<0||entry.Length>MaxExpanded||total+entry.Length>MaxExpanded)throw new InvalidDataException("Model çıkarma sınırı.");
                    string file=Path.GetFullPath(Path.Combine(stage,rel.Replace('/',Path.DirectorySeparatorChar)));
                    if(!file.StartsWith(stage+Path.DirectorySeparatorChar,OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal))throw new InvalidDataException("Model dosyası hedef dışında.");
                    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                    using var src=entry.Open();using var dst=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                    byte[] buffer=new byte[81920];int n;long count=0;while((n=src.Read(buffer))>0){token.ThrowIfCancellationRequested();count+=n;if(count>entry.Length||total+count>MaxExpanded)throw new InvalidDataException("Model arşivi boyutu uyuşmuyor.");dst.Write(buffer,0,n);}if(count!=entry.Length)throw new InvalidDataException("Model dosyası eksik.");total+=count;
                }
            }
            Validate(stage);
            if(Directory.Exists(ModelPath))throw new IOException("Eksik bir model klasörü var. Adını değiştirip tekrar dene: "+ModelPath);
            Directory.Move(stage,ModelPath);
        }
        finally{if(Directory.Exists(stage))Directory.Delete(stage,true);}
    }
}

/// <summary>Keep placeholders, markup, escapes, newlines and surrounding whitespace byte-for-byte.
/// Translate only natural-language fragments, not control tokens.</summary>
public sealed class MaskedLine
{
    private readonly List<(string Text,int Index)> pieces=new();
    public List<string> Parts {get;}=new();
    public MaskedLine(string input)
    {
        int last=0;
        foreach(Match match in Qa.Protected.Matches(input))
        {
            Add(input[last..match.Index]);pieces.Add((match.Value,-1));last=match.Index+match.Length;
        }
        Add(input[last..]);
    }
    private void Add(string value)
    {
        if(value.Length==0)return;
        var matches=Regex.Matches(value,@"[^\r\n]+|\r\n|[\r\n]");
        foreach(Match match in matches)
        {
            var s=match.Value;if(!s.Any(char.IsLetter)){pieces.Add((s,-1));continue;}
            int start=0,end=s.Length;while(start<end&&char.IsWhiteSpace(s[start]))start++;while(end>start&&char.IsWhiteSpace(s[end-1]))end--;
            if(start>0)pieces.Add((s[..start],-1));pieces.Add(("",Parts.Count));Parts.Add(s[start..end]);if(end<s.Length)pieces.Add((s[end..],-1));
        }
    }
    public string Restore(IReadOnlyList<string> translated)
    {
        if(translated.Count!=Parts.Count||translated.Any(string.IsNullOrWhiteSpace))throw new InvalidDataException("Eksik makine çevirisi.");
        var b=new StringBuilder();foreach(var piece in pieces)b.Append(piece.Index<0?piece.Text:translated[piece.Index].Trim());return b.ToString();
    }
}

/// <summary>Conservative language protection; not a full language identifier.
/// Strongly Turkish sources are kept unchanged rather than sent to an EN→TR model.</summary>
public static class SourceLanguage
{
    private static readonly HashSet<string> Turkish=new("bugün dün yarın değil mi mı mu mü için çok daha ama şimdi sonra önce böyle çünkü nasıl neden kadar benim senin bizim sizin onun bunu şunu bunu bir ve ile olan oldu var yok evet hayır".Split(' '),StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> English=new("the a an is are was were you your he she it they this that have has not do did of to in on with and but".Split(' '),StringComparer.OrdinalIgnoreCase);
    public static bool LooksTurkish(string source)
    {
        string text=Qa.Protected.Replace(source," ");
        var words=Regex.Matches(text,@"\p{L}+").Select(m=>m.Value.ToLowerInvariant()).ToArray();
        int tr=words.Count(Turkish.Contains),en=words.Count(English.Contains);
        return en<=1&&((tr>=2&&text.Any(c=>"çğıöşüÇĞİÖŞÜ".Contains(c)))||tr>=3);
    }
    public static bool ClearlyUnchangedEnglish(string source,string target)
    {
        if(!source.Equals(target,StringComparison.OrdinalIgnoreCase)||LooksTurkish(source))return false;
        string text=Qa.Protected.Replace(source," ");
        return Regex.Matches(text,@"\p{L}+").Select(m=>m.Value).Any(English.Contains);
    }
}
/// <summary>First try translation with the whole sentence, leaving control tokens
/// as numbered reversible sentinels. Reject lost/reordered tokens and fall back
/// to individual natural language pieces.</summary>
public sealed class WholeMaskedLine
{
    private readonly string source;
    private readonly List<(string Marker,string Value)> tokens=new();
    public string Text {get;}
    private readonly string leading,trailing;
    public bool CanTry {get;}
    public WholeMaskedLine(string source)
    {
        this.source=source;
        leading=source[..(source.Length-source.TrimStart().Length)];trailing=source[source.TrimEnd().Length..];
        if(source.Contains("LNGMASK",StringComparison.OrdinalIgnoreCase)||source.Contains('\n')||source.Contains('\r')||string.IsNullOrWhiteSpace(source)){Text=source;return;}
        var body=source.Trim();
        Text=Qa.Protected.Replace(body,m=>{string key="LNGMASK"+tokens.Count.ToString("D3")+"END";tokens.Add((key,m.Value));return key;});
        CanTry=tokens.Count>0&&tokens.Count<=32&&Qa.Protected.Replace(body,"").Any(char.IsLetter);
    }
    public string? Restore(string? translated)
    {
        if(!CanTry||string.IsNullOrWhiteSpace(translated))return null;
        string result=translated.Trim();int last=-1;
        foreach(var token in tokens)
        {
            int i=result.IndexOf(token.Marker,StringComparison.Ordinal);
            if(i<=last||i<0||result.IndexOf(token.Marker,i+token.Marker.Length,StringComparison.Ordinal)>=0)return null;
            last=i;
        }
        foreach(var token in tokens)result=result.Replace(token.Marker,token.Value,StringComparison.Ordinal);
        if(result.Contains("LNGMASK",StringComparison.OrdinalIgnoreCase))return null;
        result=leading+result+trailing;
        var originalTags=Qa.Protected.Matches(source).Select(m=>m.Value);
        var resultTags=Qa.Protected.Matches(result).Select(m=>m.Value);
        return originalTags.SequenceEqual(resultTags,StringComparer.Ordinal)&&Qa.Check(source,result).Length==0?result:null;
    }
}
public sealed record OfflineOutcome(string Text,string? Error=null,bool AlreadyTurkish=false);
public sealed class OfflineTranslator : IAsyncDisposable
{
    private readonly string python,script,model;
    private Process? process;
    private int sequence;
    private readonly SemaphoreSlim gate=new(1,1);
    private readonly StringBuilder errors=new();
    public OfflineTranslator(string runtimeFolder,string modelFolder)
    {
        python=Path.Combine(runtimeFolder,"python.exe");script=Path.Combine(runtimeFolder,"translate_worker.py");model=modelFolder;
    }
    public bool RuntimeReady=>File.Exists(python)&&File.Exists(script);
    private async Task Start(CancellationToken token)
    {
        if(process?.HasExited==false)return;
        Stop();if(!RuntimeReady)throw new FileNotFoundException("Çevrimdışı çeviri çalışma ortamı eksik. Tam Windows ZIP paketini çıkar.");
        if(!new OfflineModel(model).IsReady)throw new InvalidOperationException("Önce İngilizce–Türkçe modelini kur.");
        var info=new ProcessStartInfo(python){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardInputEncoding=new UTF8Encoding(false),StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8,WorkingDirectory=Path.GetDirectoryName(script)!};
        info.ArgumentList.Add("-u");info.ArgumentList.Add("-I");info.ArgumentList.Add(script);info.ArgumentList.Add(model);info.Environment["PYTHONUTF8"]="1";
        // No external Python sites or injected code; the bundled interpreter uses its own _pth.
        info.Environment.Remove("PYTHONPATH");info.Environment.Remove("PYTHONHOME");
        lock(errors)errors.Clear();process=new Process{StartInfo=info};
        process.ErrorDataReceived+=(_,e)=>{if(e.Data!=null)lock(errors){if(errors.Length<4096)errors.AppendLine(e.Data);}};
        if(!process.Start())throw new IOException("Yerel çeviri motoru başlatılamadı.");
        process.BeginErrorReadLine();
        using var wait=CancellationTokenSource.CreateLinkedTokenSource(token);wait.CancelAfter(TimeSpan.FromSeconds(90));
        string? line=await process.StandardOutput.ReadLineAsync(wait.Token);
        if(line==null)throw new IOException("Çeviri motoru kapandı. "+ErrorText());
        using var ready=JsonDocument.Parse(line);
        if(!ready.RootElement.TryGetProperty("ready",out var ok)||!ok.GetBoolean())throw new IOException("Yerel motor başlatılamadı: "+(ready.RootElement.TryGetProperty("error",out var error)?error.GetString():ErrorText()));
    }
    private string ErrorText(){lock(errors)return errors.ToString();}
    private void Stop(){if(process==null)return;try{if(!process.HasExited)process.Kill(entireProcessTree:true);}catch{}finally{process.Dispose();process=null;}}
    private async Task<OfflineOutcome[]> TranslateParts(IReadOnlyList<string> all,CancellationToken token)
    {
        var translated=new List<OfflineOutcome>();
        foreach(var chunk in all.Chunk(24))
        {
            token.ThrowIfCancellationRequested();int id=++sequence;
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);timeout.CancelAfter(TimeSpan.FromSeconds(100));
            var request=JsonSerializer.Serialize(new {id,texts=chunk});
            await process!.StandardInput.WriteLineAsync(request.AsMemory(),timeout.Token);await process.StandardInput.FlushAsync(timeout.Token);
            string? response;
            try{response=await process.StandardOutput.ReadLineAsync(timeout.Token);}
            catch(OperationCanceledException)when(!token.IsCancellationRequested){throw new TimeoutException("Yerel motor 100 saniye içinde yanıt vermedi. Tamamlanan taslaklar korunuyor; tekrar başlatabilirsiniz.");}
            if(response==null)throw new IOException("Çeviri motoru kapandı. "+ErrorText());
            using var doc=JsonDocument.Parse(response);var r=doc.RootElement;
            if(r.TryGetProperty("error",out var error))throw new InvalidDataException(error.GetString());
            if(r.GetProperty("id").GetInt32()!=id)throw new InvalidDataException("Çeviri yanıtı eşleşmedi.");
            var values=r.GetProperty("translations").EnumerateArray().Select(x=>x.ValueKind==JsonValueKind.String?x.GetString()??"":"").ToArray();
            var reasons=r.TryGetProperty("errors",out var err)?err.EnumerateArray().Select(x=>x.ValueKind==JsonValueKind.String?x.GetString():null).ToArray():new string?[values.Length];
            if(values.Length!=chunk.Length||reasons.Length!=chunk.Length)throw new InvalidDataException("Çeviri yanıtı eksik.");
            for(int i=0;i<values.Length;i++)translated.Add(new(values[i],reasons[i]));
        }
        return translated.ToArray();
    }
    public async Task<OfflineOutcome[]> TranslateDetailed(IReadOnlyList<string> sources,CancellationToken token)
    {
        await gate.WaitAsync(token);
        try
        {
            await Start(token);
            var results=new OfflineOutcome[sources.Count];
            var whole=new List<(int Index,WholeMaskedLine Line)>();
            var plain=new List<(int Index,MaskedLine Line)>();
            for(int i=0;i<sources.Count;i++)
            {
                if(SourceLanguage.LooksTurkish(sources[i])){results[i]=new(sources[i],AlreadyTurkish:true);continue;}
                var candidate=new WholeMaskedLine(sources[i]);
                if(candidate.CanTry)whole.Add((i,candidate));else plain.Add((i,new(sources[i])));
            }
            var full=await TranslateParts(whole.Select(x=>x.Line.Text).ToArray(),token);
            for(int i=0;i<full.Length;i++)
            {
                var (index,line)=whole[i];var output=line.Restore(full[i].Text);
                if(output!=null&&!SourceLanguage.ClearlyUnchangedEnglish(sources[index],output))results[index]=new(output);
                else plain.Add((index,new(sources[index])));
            }
            var translated=await TranslateParts(plain.SelectMany(x=>x.Line.Parts).ToArray(),token);
            int cursor=0;
            foreach(var (index,line) in plain)
            {
                int count=line.Parts.Count;
                var fragments=translated.AsSpan(cursor,count).ToArray();cursor+=count;
                var failure=fragments.FirstOrDefault(x=>string.IsNullOrWhiteSpace(x.Text));
                if(failure!=null){results[index]=new("",failure.Error??"Model bir metin parçasını çeviremedi.");continue;}
                try
                {
                    string output=line.Restore(fragments.Select(x=>x.Text).ToArray());
                    var issues=Qa.Check(sources[index],output);
                    results[index]=issues.Length>0?new("",string.Join(" • ",issues)):SourceLanguage.ClearlyUnchangedEnglish(sources[index],output)?new("","Metin İngilizce olarak kaldı."):new(output);
                }
                catch(InvalidDataException ex){results[index]=new("",ex.Message);}
            }
            return results;
        }
        catch{Stop();throw;}
        finally{gate.Release();}
    }
    public async Task<string[]> TranslateMany(IReadOnlyList<string> sources,CancellationToken token)
        =>(await TranslateDetailed(sources,token)).Select(x=>x.Text).ToArray();
    public ValueTask DisposeAsync(){Stop();gate.Dispose();return ValueTask.CompletedTask;}
}
