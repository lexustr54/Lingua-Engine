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
    public async Task<string[]> TranslateMany(IReadOnlyList<string> sources,CancellationToken token)
    {
        await gate.WaitAsync(token);
        try
        {
            await Start(token);
            var lines=sources.Select(s=>new MaskedLine(s)).ToList();var all=lines.SelectMany(s=>s.Parts).ToList();var translated=new List<string>();
            foreach(var chunk in all.Chunk(64))
            {
                token.ThrowIfCancellationRequested();int id=++sequence;
                using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);timeout.CancelAfter(TimeSpan.FromMinutes(4));
                var request=JsonSerializer.Serialize(new {id,texts=chunk});
                await process!.StandardInput.WriteLineAsync(request.AsMemory(),timeout.Token);await process.StandardInput.FlushAsync(timeout.Token);
                string? response=await process.StandardOutput.ReadLineAsync(timeout.Token);
                if(response==null)throw new IOException("Çeviri motoru kapandı. "+ErrorText());
                using var doc=JsonDocument.Parse(response);var r=doc.RootElement;
                if(r.TryGetProperty("error",out var error))throw new InvalidDataException(error.GetString());
                if(r.GetProperty("id").GetInt32()!=id)throw new InvalidDataException("Çeviri yanıtı eşleşmedi.");
                var outputs=r.GetProperty("translations").EnumerateArray().Select(x=>x.GetString()??"").ToArray();
                if(outputs.Length!=chunk.Length)throw new InvalidDataException("Çeviri yanıtı eksik.");translated.AddRange(outputs);
            }
            int cursor=0;var result=new string[lines.Count];
            for(int i=0;i<lines.Count;i++){var count=lines[i].Parts.Count;result[i]=lines[i].Restore(translated.GetRange(cursor,count));cursor+=count;}
            return result;
        }
        catch{Stop();throw;}
        finally{gate.Release();}
    }
    public ValueTask DisposeAsync(){Stop();gate.Dispose();return ValueTask.CompletedTask;}
}
