using System.IO.Compression;
using System.Text.Json;
using System.Text;
using System.Text.RegularExpressions;

namespace Lingua.Core;

public static class Paths
{
    public static string Relative(string root,string path)=>Path.GetRelativePath(root,path).Replace('\\','/');
    public static string Under(string root,string relative)
    {
        if(string.IsNullOrWhiteSpace(relative)||relative.Length>1024||relative.Contains('\\')||relative.Contains(':')||relative.StartsWith('/')||relative.Split('/').Any(p=>p is "" or "." or ".."||p.EndsWith(' ')||p.EndsWith('.')||p.Any(c=>c<' '||"<>|\"?*".Contains(c))||Regex.IsMatch(p,@"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)",RegexOptions.IgnoreCase)))
            throw new InvalidDataException("Güvensiz dosya yolu: "+relative);
        var basePath=Path.GetFullPath(root);var full=Path.GetFullPath(Path.Combine(basePath,relative.Replace('/',Path.DirectorySeparatorChar)));
        if(!full.StartsWith(Path.TrimEndingDirectorySeparator(basePath)+Path.DirectorySeparatorChar,OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal))throw new InvalidDataException("Dosya oyun klasörü dışında.");
        // Refuse links/junctions in root and every existing path component. No reparse traversal.
        for(var dir=new DirectoryInfo(basePath);dir!=null;dir=dir.Parent)
            if(dir.Exists&&(dir.Attributes&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("Bağlantılı klasör desteklenmiyor: "+dir.FullName);
        string cursor=basePath;
        foreach(string component in relative.Split('/'))
        {
            cursor=Path.Combine(cursor,component);
            try{if((File.GetAttributes(cursor)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("Bağlantılı dosya desteklenmiyor: "+cursor);}catch(FileNotFoundException){}catch(DirectoryNotFoundException){}
        }
        return full;
    }
}
public static class Scanner
{
    public const long FileLimit=16*1024*1024;public static long Limit(string path)=>UnityAdapter.IsSerializedPath(path)?UnityAdapter.MaxSerializedBytes:UnityAdapter.Supports(path)?UnityAdapter.MaxBytes:UnrealLocres.Supports(path)?64*1024*1024:FileLimit;public const int EntryLimit=250_000;
    private static readonly HashSet<string> SkipDirs=new(new[]{".git",".vs","node_modules",".lingua-backups","bin","obj","__pycache__","Binaries","Engine","Movies","Videos","Textures","Audio","Music","Saves","SaveGames","Logs"},StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> Containers=new(new[]{".pak",".utoc",".ucas",".locres",".assets",".unity3d",".bundle",".pck",".rpa",".rpgmvp",".rgssad",".rgss3a",".win",".uasset"},StringComparer.OrdinalIgnoreCase);
    public static ScanReport Scan(string root, ScanSettings settings,CancellationToken cancel=default,IProgress<string>? progress=null)
    {
        root=Path.GetFullPath(root);if(!Directory.Exists(root))throw new DirectoryNotFoundException(root);
        // Validate root independently even for empty directories.
        _=Paths.Under(root,"lingua-probe");
        if(settings.Engine==EngineProfile.Auto)settings=settings with{Engine=Engines.Detect(root)};
        var project=new Project{Name=new DirectoryInfo(root).Name,Root=root,Settings=settings};
        var notes=new List<string>();var containers=new List<string>();var dirs=new Stack<string>();dirs.Push(root);int scanned=0;
        while(dirs.Count>0)
        {
            cancel.ThrowIfCancellationRequested();var dir=dirs.Pop();
            IEnumerable<string> children;
            try{children=Directory.GetFileSystemEntries(dir).OrderBy(x=>Path.GetFileName(x).Equals("resources.assets",StringComparison.OrdinalIgnoreCase)?0:1);}catch(Exception e)when(e is IOException or UnauthorizedAccessException){notes.Add(dir+": "+e.Message);continue;}
            foreach(var child in children)
            {
                cancel.ThrowIfCancellationRequested();
                if(++scanned>100_000){notes.Add("100.000 dosya/klasör sınırına ulaşıldı.");return new(project,notes,containers);}
                try
                {
                    var attr=File.GetAttributes(child);if((attr&FileAttributes.ReparsePoint)!=0)continue;
                    if((attr&FileAttributes.Directory)!=0){if(!SkipDirs.Contains(Path.GetFileName(child))&&!Engines.TechnicalDirectory(Path.GetFileName(child)))dirs.Push(child);continue;}
                    var rel=Paths.Relative(root,child);
                    bool unity=UnityAdapter.Supports(rel),unreal=UnrealLocres.Supports(rel);
                    // Ignore middleware API documentation and other engine implementation files.
                    if(rel.EndsWith(".xml",StringComparison.OrdinalIgnoreCase)&&Path.GetFileName(rel).StartsWith("UnityEngine.",StringComparison.OrdinalIgnoreCase))continue;
                    bool renpyTarget=settings.Engine==EngineProfile.RenPy&&rel.EndsWith(".rpy",StringComparison.OrdinalIgnoreCase)&&Regex.IsMatch(rel,@"(?:^|/)tl/(?:turkish|tr)/",RegexOptions.IgnoreCase);
                    if(!Engines.EnglishFile(rel)&&!renpyTarget)continue;
                    if((unity&&settings.Engine!=EngineProfile.Unity&&settings.Engine!=EngineProfile.Generic)||(unreal&&settings.Engine!=EngineProfile.Unreal&&settings.Engine!=EngineProfile.Generic)){if(containers.Count<500)containers.Add(rel);continue;}
                    if(Containers.Contains(Path.GetExtension(child))&&!unity&&!unreal){if(containers.Count<500)containers.Add(rel);continue;}
                    if(!Adapters.Supports(rel))continue;
                    if(settings.Engine==EngineProfile.Unity&&!unity&&!settings.IncludeTechnical&&!System.Text.RegularExpressions.Regex.IsMatch(rel,@"locali[sz]|language|dialog|subtitle|translation|strings|texts|(?:^|[/_.-])en(?:[/_.-]|$)",RegexOptions.IgnoreCase))continue;
                    if(Path.GetExtension(rel).Equals(".txt",StringComparison.OrdinalIgnoreCase)&&!settings.IncludePlainText)continue;
                    if(new FileInfo(child).Length>Limit(rel)){notes.Add(rel+": dosya boyut sınırı ("+Limit(rel)/1048576+" MiB).");continue;}
                    if(unity||unreal)progress?.Report(rel+" • paket okunuyor");
                    bool streamed=UnityAdapter.IsSerializedPath(rel);
                    var bytes=streamed?null:File.ReadAllBytes(child);
                    var parsed=streamed?UnityAdapter.ParseFile(rel,child,settings,cancel):Adapters.Parse(rel,bytes!,settings,child,cancel);
                    if(parsed.Notes!=null)foreach(var note in parsed.Notes.Take(25))if(notes.Count<1000)notes.Add(rel+": "+note);
                    if(parsed.Segments.Count==0){if(unity||unreal){if(containers.Count<500)containers.Add(rel);if(notes.Count<1000)notes.Add(rel+": güvenli çevrilebilir metin bulunamadı.");}continue;}
                    if(project.Entries.Count+parsed.Segments.Count>EntryLimit){notes.Add("250.000 metin sınırına ulaşıldı.");return new(project,notes,containers);}
                    project.Files.Add(new(rel,streamed?DataIO.HashFile(child):DataIO.Hash(bytes!),parsed.Adapter,parsed.Segments.Count,parsed.Encoding));
                    foreach(var seg in parsed.Segments)
                        project.Entries.Add(new Entry{Key=seg.Key,File=rel,Source=seg.Original,Context=seg.Context,Existing=seg.Existing,Target=seg.Existing});
                    if(scanned%10==0)progress?.Report(rel);
                }catch(Exception e) when(e is IOException || e is InvalidDataException || e is UnauthorizedAccessException || e is JsonException || e is ArgumentException || e is System.Xml.XmlException || e is InvalidOperationException || e is OverflowException || e is NotSupportedException || e is IndexOutOfRangeException || e is NullReferenceException)
                {if(notes.Count<1000)notes.Add(Paths.Relative(root,child)+": "+e.Message);if((UnityAdapter.Supports(child)||UnrealLocres.Supports(child))&&containers.Count<500)containers.Add(Paths.Relative(root,child));}
            }
        }
        project.Files.Sort((a,b)=>StringComparer.OrdinalIgnoreCase.Compare(a.Path,b.Path));
        project.Entries=project.Entries.OrderBy(e=>e.File,StringComparer.OrdinalIgnoreCase).ToList();
        return new(project,notes,containers);
    }
}
public sealed record PatchEdit(string Key,string SourceHash,string Target);
public sealed record PatchFile(string Path,string SourceHash,string ResultHash,TextEncoding Encoding,List<PatchEdit> Edits);
public sealed record PatchManifest(int Schema,string Id,string Name,string Author,string Created,ScanSettings Settings,List<PatchFile> Files);
public sealed record BackupFile(string Path,string OriginalHash,string PatchedHash,string ArchiveEntry);
public sealed record BackupManifest(int Schema,string PatchId,string Name,List<BackupFile> Files);
public sealed record PatchPlan(PatchManifest Manifest,List<PlannedFile> Files);
public sealed record PlannedFile(string Path,string BeforeHash,string AfterHash,long BeforeSize,long AfterSize);
public sealed record PatchSummary(int Files,int Changed,int Missing,int Unchanged,int ExcludedUnreviewed,int Invalid);
public static class Patcher
{
    private const int MaxManifest=64*1024*1024;
    private const long MaxTotal=64L*1024*1024*1024;
    private const int MaxFiles=10000;
    private sealed class DiskWorkspace:IDisposable
    {
        public string Root {get;}=Directory.CreateTempSubdirectory("lingua-stage-").FullName;
        public string Next()=>Path.Combine(Root,Guid.NewGuid().ToString("N"));
        public void Dispose(){try{Directory.Delete(Root,true);}catch{}}
    }
    private sealed record StagedFile(PlannedFile Info,string Before,string After);
    private static long CheckSize(string physical,string rel)
    {
        if(!File.Exists(physical))throw new FileNotFoundException("Hedef dosya bulunamadı: "+physical);
        long length=new FileInfo(physical).Length;
        if(length>Scanner.Limit(rel))throw new InvalidDataException("Dosya boyut sınırı: "+rel);
        return length;
    }
    private static void CheckTotal(ref long total,PlannedFile file)
    {if((total+=file.BeforeSize+file.AfterSize)>MaxTotal)throw new InvalidDataException("Toplam veri sınırı: 64 GiB.");}
    // Copy a stable byte-for-byte snapshot. All subsequent rendering is on temporary files.
    private static string Snapshot(string physical,string rel,string expected,DiskWorkspace work)
    {
        CheckSize(physical,rel);string snap=work.Next();File.Copy(physical,snap);
        CheckSize(snap,rel);
        if(DataIO.HashFile(snap)!=expected)throw new InvalidDataException("Kaynak değişmiş / sürüm uyuşmuyor: "+rel);
        return snap;
    }
    private static void CheckEdits(List<PatchEdit> edits)
    {
        if(edits==null||edits.Count==0||edits.Count>Scanner.EntryLimit||edits.Any(e=>e==null||string.IsNullOrEmpty(e.Key)||string.IsNullOrEmpty(e.Target)||e.Target.Length>100000||e.SourceHash==null||e.SourceHash.Length!=64)||edits.Select(e=>e.Key).Distinct(StringComparer.Ordinal).Count()!=edits.Count)
            throw new InvalidDataException("Geçersiz yama metin listesi.");
    }
    private static Dictionary<string,string> ValidateEdits(ParsedDocument doc,List<PatchEdit> edits)
    {
        CheckEdits(edits);var original=doc.Segments.ToDictionary(s=>s.Key,StringComparer.Ordinal);var map=new Dictionary<string,string>();
        foreach(var edit in edits)
        {
            if(!original.TryGetValue(edit.Key,out var seg)||DataIO.Hash(seg.Original)!=edit.SourceHash)throw new InvalidDataException("Metin eşleşmiyor: "+edit.Key);
            var issues=Qa.Check(seg.Original,edit.Target);if(issues.Length>0)throw new InvalidDataException(edit.Key+": "+string.Join(", ",issues));
            map.Add(edit.Key,edit.Target);
        }
        return map;
    }
    private static StagedFile PrepareFile(string root,string rel,string beforeHash,ScanSettings settings,List<PatchEdit> edits,DiskWorkspace work)
    {
        var physical=Paths.Under(root,rel);
        var before=Snapshot(physical,rel,beforeHash,work);
        var output=work.Next();
        if(UnityAdapter.IsSerializedPath(rel))
        {
            var doc=UnityAdapter.ParseFile(rel,before,settings,originalPhysical:physical);
            UnityAdapter.RenderFile(before,physical,output,settings,ValidateEdits(doc,edits));
        }
        else
        {
            var doc=Adapters.Parse(rel,File.ReadAllBytes(before),settings,physical);
            File.WriteAllBytes(output,doc.Render(ValidateEdits(doc,edits)));
        }
        var info=new PlannedFile(rel,beforeHash,DataIO.HashFile(output),CheckSize(before,rel),CheckSize(output,rel));
        return new(info,before,output);
    }
    private static bool HasChange(Entry e)=>!string.IsNullOrEmpty(e.Target)&&(e.Existing.Length==0||e.Target!=e.Existing)&&e.Target!=e.Source;
    public static PatchSummary Summarize(Project project,bool reviewedOnly=false)
    {
        var changes=project.Entries.Where(HasChange).ToList();
        var selected=changes.Where(e=>!reviewedOnly||e.Reviewed).ToList();
        return new(selected.Select(e=>e.File).Distinct(StringComparer.OrdinalIgnoreCase).Count(),selected.Count,
            project.Entries.Count(e=>string.IsNullOrEmpty(e.Target)),project.Entries.Count(e=>e.Target.Length>0&&!HasChange(e)),
            changes.Count-selected.Count,selected.Count(e=>e.Issues.Length>0));
    }
    public static PatchManifest Build(Project project,string destination,bool reviewedOnly=false)
    {
        var changed=project.Entries.Where(e=>HasChange(e)&&(!reviewedOnly||e.Reviewed)).GroupBy(e=>e.File,StringComparer.OrdinalIgnoreCase).ToList();
        if(changed.Count==0)throw new InvalidOperationException("Yamaya eklenecek çeviri yok.");
        var files=new List<PatchFile>();long total=0;
        foreach(var group in changed)
        {
            using var work=new DiskWorkspace();
            var file=project.Files.Single(f=>f.Path.Equals(group.Key,StringComparison.OrdinalIgnoreCase));
            var edits=group.Select(e=>new PatchEdit(e.Key,DataIO.Hash(e.Source),e.Target)).ToList();
            var staged=PrepareFile(project.Root,file.Path,file.Hash,project.Settings with{Encoding=file.Encoding},edits,work);
            CheckTotal(ref total,staged.Info);
            if(staged.Info.AfterHash!=file.Hash)files.Add(new(file.Path,file.Hash,staged.Info.AfterHash,file.Encoding,edits));
        }
        if(files.Count==0)throw new InvalidOperationException("Değişen dosya yok.");
        var manifest=new PatchManifest(1,Guid.NewGuid().ToString("N"),project.Name,project.Author,DateTimeOffset.UtcNow.ToString("O"),project.Settings,files);
        WriteArchive(destination,zip=>WriteJson(zip,"manifest.json",manifest));
        return manifest;
    }
    public static PatchManifest Read(string package)
    {
        using var zip=ZipFile.OpenRead(package);if(zip.Entries.Count!=1||zip.Entries[0].FullName!="manifest.json")throw new InvalidDataException("Beklenmeyen yama arşivi.");
        var m=ReadJson<PatchManifest>(zip,"manifest.json");Validate(m);return m;
    }
    private static void Validate(PatchManifest m)
    {
        if(m.Schema!=1||m.Settings==null||m.Files==null||m.Files.Count==0||m.Files.Count>MaxFiles||!Guid.TryParseExact(m.Id,"N",out _))throw new InvalidDataException("Yama şeması geçersiz.");
        if(m.Files.Any(f=>f==null||f.Path==null||f.SourceHash==null||f.ResultHash==null||f.SourceHash.Length!=64||f.ResultHash.Length!=64||!Adapters.Supports(f.Path)||f.Path.StartsWith(".lingua-backups/",StringComparison.OrdinalIgnoreCase)))throw new InvalidDataException("Geçersiz dosya listesi.");
        if(m.Files.Select(f=>f.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=m.Files.Count)throw new InvalidDataException("Tekrarlanan dosya yolu.");
        foreach(var f in m.Files)CheckEdits(f.Edits);
        if(m.Files.Sum(f=>(long)f.Edits.Count)>Scanner.EntryLimit)throw new InvalidDataException("Yama metin sınırını aşıyor.");
    }
    private static List<StagedFile> Prepare(string root,PatchManifest manifest,DiskWorkspace work)
    {
        Validate(manifest);var plan=new List<StagedFile>();long total=0;
        foreach(var f in manifest.Files)
        {
            var staged=PrepareFile(root,f.Path,f.SourceHash,manifest.Settings with{Encoding=f.Encoding},f.Edits,work);
            if(staged.Info.AfterHash!=f.ResultHash)throw new InvalidDataException("Çıktı bütünlüğü uyuşmuyor: "+f.Path);
            CheckTotal(ref total,staged.Info);plan.Add(staged);
        }
        return plan;
    }
    public static PatchPlan Preview(string root,PatchManifest manifest)
    {
        using var work=new DiskWorkspace();
        return new(manifest,Prepare(root,manifest,work).Select(f=>f.Info).ToList());
    }
    public static string Apply(string root,PatchManifest manifest)
    {
        using var work=new DiskWorkspace();
        var plan=Prepare(root,manifest,work);var backup=Paths.Under(root,".lingua-backups/"+manifest.Id+".linguabackup");Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
        if(File.Exists(backup))throw new InvalidOperationException("Bu yamanın yedeği mevcut. Önce geri al veya yedeği sakla.");
        var entries=plan.Select((f,i)=>new BackupFile(f.Info.Path,f.Info.BeforeHash,f.Info.AfterHash,"original/"+i)).ToList();
        var bm=new BackupManifest(1,manifest.Id,manifest.Name,entries);
        WriteArchive(backup,z=>{WriteJson(z,"backup.json",bm);for(int i=0;i<plan.Count;i++){using var stream=z.CreateEntry(entries[i].ArchiveEntry,CompressionLevel.Fastest).Open();using var source=File.OpenRead(plan[i].Before);source.CopyTo(stream);}});
        Commit(root,plan);return backup;
    }
    public static BackupManifest InspectBackup(string file)
    { using var zip=ZipFile.OpenRead(file);return ReadJson<BackupManifest>(zip,"backup.json"); }
    public static void Restore(string root,string backup)
    {
        using var work=new DiskWorkspace();var plan=new List<StagedFile>();long total=0;
        using(var zip=ZipFile.OpenRead(backup))
        {
            var bm=ReadJson<BackupManifest>(zip,"backup.json");if(bm.Schema!=1||bm.Files==null||bm.Files.Count==0||bm.Files.Count>MaxFiles||bm.Files.Select(f=>f.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=bm.Files.Count)throw new InvalidDataException("Geçersiz yedek.");
            foreach(var f in bm.Files)
            {
                if(!Adapters.Supports(f.Path)||f.Path.StartsWith(".lingua-backups/",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Yedek yolu geçersiz.");
                var before=Snapshot(Paths.Under(root,f.Path),f.Path,f.PatchedHash,work);
                var archive=zip.GetEntry(f.ArchiveEntry)??throw new InvalidDataException("Yedek eksik.");
                var after=work.Next();long limit=Scanner.Limit(f.Path);
                if(archive.Length<0||archive.Length>limit)throw new InvalidDataException("Yedek boyut sınırı.");
                using(var stream=archive.Open())using(var destination=new FileStream(after,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    byte[] buffer=new byte[1024*1024];long copied=0;int n;
                    while((n=stream.Read(buffer,0,buffer.Length))>0){if((copied+=n)>limit)throw new InvalidDataException("Yedek boyut sınırı.");destination.Write(buffer,0,n);}
                    if(copied!=archive.Length)throw new InvalidDataException("Yedek boyutu uyuşmuyor.");
                }
                if(DataIO.HashFile(after)!=f.OriginalHash)throw new InvalidDataException("Yedek bütünlüğü bozuk: "+f.Path);
                var info=new PlannedFile(f.Path,f.PatchedHash,f.OriginalHash,CheckSize(before,f.Path),CheckSize(after,f.Path));
                CheckTotal(ref total,info);plan.Add(new(info,before,after));
            }
        }
        Commit(root,plan);
    }
    private static void Commit(string root,List<StagedFile> files)
    {
        var staged=new List<(StagedFile File,string Temp)>();var completed=new List<StagedFile>();
        try
        {
            foreach(var f in files)
            {
                string full=Paths.Under(root,f.Info.Path);if(DataIO.HashFile(full)!=f.Info.BeforeHash)throw new InvalidDataException("Dosya işlem sırasında değişti: "+f.Info.Path);
                string temp=full+".lingua-"+Guid.NewGuid().ToString("N")+".tmp";
                staged.Add((f,temp));CopyDurable(f.After,temp);
                if(DataIO.HashFile(temp)!=f.Info.AfterHash)throw new InvalidDataException("Hazırlanan dosya bütünlüğü uyuşmuyor: "+f.Info.Path);
            }
            foreach(var s in staged)
            {
                string full=Paths.Under(root,s.File.Info.Path);if(DataIO.HashFile(full)!=s.File.Info.BeforeHash)throw new InvalidDataException("Dosya işlem sırasında değişti: "+s.File.Info.Path);
                File.Move(s.Temp,full,true);completed.Add(s.File);
            }
        }
        catch(Exception original)
        {
            var failures=new List<string>();
            foreach(var f in completed.AsEnumerable().Reverse())
            {
                try
                {
                    string full=Paths.Under(root,f.Info.Path);if(DataIO.HashFile(full)!=f.Info.AfterHash)throw new IOException("Dosya sonradan değişti.");
                    string temp=full+".rollback-"+Guid.NewGuid().ToString("N");
                    try{CopyDurable(f.Before,temp);if(DataIO.HashFile(temp)!=f.Info.BeforeHash)throw new IOException("Geri alma verisi bozuk.");File.Move(temp,full,true);}finally{if(File.Exists(temp))File.Delete(temp);}
                }
                catch(Exception e){failures.Add(f.Info.Path+": "+e.Message);}
            }
            if(failures.Count>0)throw new IOException(original.Message+"\nOtomatik geri alma tamamlanamadı; yedeği koruyun:\n"+string.Join("\n",failures),original);
            throw;
        }
        finally{foreach(var s in staged)try{if(File.Exists(s.Temp))File.Delete(s.Temp);}catch{}}
    }
    private static void CopyDurable(string source,string destination)
    {
        using var input=File.OpenRead(source);using var output=new FileStream(destination,FileMode.CreateNew,FileAccess.Write,FileShare.None,1024*1024);
        input.CopyTo(output,1024*1024);output.Flush(true);
    }
    private static void WriteArchive(string path,Action<ZipArchive> write)
    {
        path=Path.GetFullPath(path);Directory.CreateDirectory(Path.GetDirectoryName(path)!);var tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{using(var zip=ZipFile.Open(tmp,ZipArchiveMode.Create))write(zip);File.Move(tmp,path,true);}finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
    private static void WriteJson<T>(ZipArchive z,string name,T value)
    {using var s=z.CreateEntry(name,CompressionLevel.Optimal).Open();var bytes=JsonSerializer.SerializeToUtf8Bytes(value,DataIO.Json);if(bytes.Length>MaxManifest)throw new InvalidDataException("Manifest boyut sınırı.");s.Write(bytes);}
    private static T ReadJson<T>(ZipArchive z,string name)=>JsonSerializer.Deserialize<T>(ReadBounded(z.GetEntry(name)??throw new InvalidDataException("Manifest eksik."),MaxManifest),DataIO.Json)??throw new InvalidDataException("Manifest geçersiz.");
    private static byte[] ReadBounded(ZipArchiveEntry e,int limit)
    {
        if(e.Length<0||e.Length>limit)throw new InvalidDataException("Arşiv boyut sınırı.");using var stream=e.Open();using var memory=new MemoryStream();
        byte[] buffer=new byte[81920];int n;while((n=stream.Read(buffer,0,buffer.Length))>0){if(memory.Length+n>limit)throw new InvalidDataException("Arşiv boyut sınırı.");memory.Write(buffer,0,n);}return memory.ToArray();
    }
}
