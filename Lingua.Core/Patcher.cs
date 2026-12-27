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
    public const long FileLimit=16*1024*1024;public static long Limit(string path)=>UnityAdapter.Supports(path)?UnityAdapter.MaxBytes:UnrealLocres.Supports(path)?64*1024*1024:FileLimit;public const int EntryLimit=250_000;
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
            try{children=Directory.GetFileSystemEntries(dir);}catch(Exception e)when(e is IOException or UnauthorizedAccessException){notes.Add(dir+": "+e.Message);continue;}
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
                    var bytes=File.ReadAllBytes(child);
                    var parsed=Adapters.Parse(rel,bytes,settings,child,cancel);
                    if(parsed.Notes!=null)foreach(var note in parsed.Notes.Take(25))if(notes.Count<1000)notes.Add(rel+": "+note);
                    if(parsed.Segments.Count==0){if(unity||unreal){if(containers.Count<500)containers.Add(rel);if(notes.Count<1000)notes.Add(rel+": güvenli çevrilebilir metin bulunamadı.");}continue;}
                    if(project.Entries.Count+parsed.Segments.Count>EntryLimit){notes.Add("250.000 metin sınırına ulaşıldı.");return new(project,notes,containers);}
                    project.Files.Add(new(rel,DataIO.Hash(bytes),parsed.Adapter,parsed.Segments.Count,parsed.Encoding));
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
public sealed record PlannedFile(string Path,byte[] Before,byte[] After);
public static class Patcher
{
    private const int MaxManifest=64*1024*1024;
    private const long MaxTotal=3L*1024*1024*1024;
    private const int MaxFiles=10000;
    private static byte[] ReadFile(string path)
    {
        if(!File.Exists(path))throw new FileNotFoundException("Hedef dosya bulunamadı: "+path);
        if(new FileInfo(path).Length>Scanner.Limit(path))throw new InvalidDataException("Dosya boyut sınırı: "+path);
        return File.ReadAllBytes(path);
    }
    private static void CheckEdits(List<PatchEdit> edits)
    {
        if(edits==null||edits.Count==0||edits.Count>Scanner.EntryLimit||edits.Any(e=>e==null||string.IsNullOrEmpty(e.Key)||string.IsNullOrEmpty(e.Target)||e.Target.Length>100000||e.SourceHash==null||e.SourceHash.Length!=64)||edits.Select(e=>e.Key).Distinct(StringComparer.Ordinal).Count()!=edits.Count)
            throw new InvalidDataException("Geçersiz yama metin listesi.");
    }
    private static byte[] Render(ParsedDocument doc,List<PatchEdit> edits,string path)
    {
        CheckEdits(edits);var original=doc.Segments.ToDictionary(s=>s.Key,StringComparer.Ordinal);var map=new Dictionary<string,string>();
        foreach(var edit in edits)
        {
            if(!original.TryGetValue(edit.Key,out var seg)||DataIO.Hash(seg.Original)!=edit.SourceHash)throw new InvalidDataException("Metin eşleşmiyor: "+edit.Key);
            var issues=Qa.Check(seg.Original,edit.Target);if(issues.Length>0)throw new InvalidDataException(edit.Key+": "+string.Join(", ",issues));
            map.Add(edit.Key,edit.Target);
        }
        var after=doc.Render(map);
        if(after.LongLength>Scanner.Limit(path))throw new InvalidDataException("Çıktı boyut sınırını aşıyor.");
        return after;
    }
    public static PatchManifest Build(Project project,string destination,bool reviewedOnly=false)
    {
        var changed=project.Entries.Where(e=>!string.IsNullOrEmpty(e.Target)&&(e.Existing.Length==0||e.Target!=e.Existing)&&e.Target!=e.Source&&(!reviewedOnly||e.Reviewed)).GroupBy(e=>e.File,StringComparer.OrdinalIgnoreCase).ToList();
        if(changed.Count==0)throw new InvalidOperationException("Yamaya eklenecek çeviri yok.");
        var files=new List<PatchFile>();long total=0;
        foreach(var group in changed)
        {
            var file=project.Files.Single(f=>f.Path.Equals(group.Key,StringComparison.OrdinalIgnoreCase));
            var bytes=ReadFile(Paths.Under(project.Root,file.Path));if(DataIO.Hash(bytes)!=file.Hash)throw new InvalidDataException("Kaynak değişmiş: "+file.Path+". Yeniden tara.");
            var options=project.Settings with{Encoding=file.Encoding};var doc=Adapters.Parse(file.Path,bytes,options,Paths.Under(project.Root,file.Path));
            var edits=group.Select(e=>new PatchEdit(e.Key,DataIO.Hash(e.Source),e.Target)).ToList();var after=Render(doc,edits,file.Path);
            if((total+=bytes.LongLength+after.LongLength)>MaxTotal)throw new InvalidDataException("Yama toplam veri sınırını aşıyor.");
            if(DataIO.Hash(after)!=file.Hash)files.Add(new(file.Path,file.Hash,DataIO.Hash(after),file.Encoding,edits));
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
    public static PatchPlan Preview(string root,PatchManifest manifest)
    {
        Validate(manifest);var plan=new List<PlannedFile>();long total=0;
        foreach(var f in manifest.Files)
        {
            var path=Paths.Under(root,f.Path);var before=ReadFile(path);if(DataIO.Hash(before)!=f.SourceHash)throw new InvalidDataException("Sürüm uyuşmuyor veya yama zaten kurulu: "+f.Path);
            var doc=Adapters.Parse(f.Path,before,manifest.Settings with{Encoding=f.Encoding},path);var after=Render(doc,f.Edits,f.Path);
            if(DataIO.Hash(after)!=f.ResultHash)throw new InvalidDataException("Çıktı bütünlüğü uyuşmuyor: "+f.Path);
            if((total+=before.LongLength+after.LongLength)>MaxTotal)throw new InvalidDataException("Toplam veri sınırı aşıldı.");
            plan.Add(new(f.Path,before,after));
        }
        return new(manifest,plan);
    }
    public static string Apply(string root,PatchManifest manifest)
    {
        var plan=Preview(root,manifest);var backup=Paths.Under(root,".lingua-backups/"+manifest.Id+".linguabackup");Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
        if(File.Exists(backup))throw new InvalidOperationException("Bu yamanın yedeği mevcut. Önce geri al veya yedeği sakla.");
        var entries=plan.Files.Select((f,i)=>new BackupFile(f.Path,DataIO.Hash(f.Before),DataIO.Hash(f.After),"original/"+i)).ToList();
        var bm=new BackupManifest(1,manifest.Id,manifest.Name,entries);
        WriteArchive(backup,z=>{WriteJson(z,"backup.json",bm);for(int i=0;i<plan.Files.Count;i++){using var stream=z.CreateEntry(entries[i].ArchiveEntry,CompressionLevel.Optimal).Open();stream.Write(plan.Files[i].Before);}});
        Commit(root,plan.Files);return backup;
    }
    public static BackupManifest InspectBackup(string file)
    { using var zip=ZipFile.OpenRead(file);return ReadJson<BackupManifest>(zip,"backup.json"); }
    public static void Restore(string root,string backup)
    {
        var plan=new List<PlannedFile>();long total=0;
        using(var zip=ZipFile.OpenRead(backup))
        {
            var bm=ReadJson<BackupManifest>(zip,"backup.json");if(bm.Schema!=1||bm.Files==null||bm.Files.Count==0||bm.Files.Count>MaxFiles||bm.Files.Select(f=>f.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=bm.Files.Count)throw new InvalidDataException("Geçersiz yedek.");
            foreach(var f in bm.Files)
            {
                if(!Adapters.Supports(f.Path)||f.Path.StartsWith(".lingua-backups/",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Yedek yolu geçersiz.");
                var before=ReadFile(Paths.Under(root,f.Path));
                if(DataIO.Hash(before)!=f.PatchedHash)throw new InvalidDataException("Dosya yama sonrası değiştirilmiş: "+f.Path+". Geri alma durduruldu.");
                var archive=zip.GetEntry(f.ArchiveEntry)??throw new InvalidDataException("Yedek eksik.");
                var after=ReadBounded(archive,checked((int)Scanner.Limit(f.Path)));if(DataIO.Hash(after)!=f.OriginalHash)throw new InvalidDataException("Yedek bütünlüğü bozuk: "+f.Path);
                if((total+=before.LongLength+after.LongLength)>MaxTotal)throw new InvalidDataException("Yedek boyut sınırı.");
                plan.Add(new(f.Path,before,after));
            }
        }
        Commit(root,plan); // archive intentionally retained
    }
    private static void Commit(string root,List<PlannedFile> files)
    {
        var staged=new List<(PlannedFile File,string Temp)>();var completed=new List<PlannedFile>();
        try
        {
            foreach(var f in files)
            {
                string full=Paths.Under(root,f.Path);if(DataIO.Hash(ReadFile(full))!=DataIO.Hash(f.Before))throw new InvalidDataException("Dosya işlem sırasında değişti: "+f.Path);
                string temp=full+".lingua-"+Guid.NewGuid().ToString("N")+".tmp";using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){stream.Write(f.After);stream.Flush(true);}
                staged.Add((f,temp));
            }
            foreach(var s in staged)
            {
                string full=Paths.Under(root,s.File.Path);if(DataIO.Hash(ReadFile(full))!=DataIO.Hash(s.File.Before))throw new InvalidDataException("Dosya işlem sırasında değişti: "+s.File.Path);
                File.Move(s.Temp,full,true);completed.Add(s.File);
            }
        }
        catch(Exception original)
        {
            var failures=new List<string>();
            foreach(var f in completed.AsEnumerable().Reverse())
            {
                try{string full=Paths.Under(root,f.Path);if(DataIO.Hash(ReadFile(full))!=DataIO.Hash(f.After))throw new IOException("Dosya sonradan değişti.");string temp=full+".rollback-"+Guid.NewGuid().ToString("N");try{File.WriteAllBytes(temp,f.Before);File.Move(temp,full,true);}finally{if(File.Exists(temp))File.Delete(temp);}}
                catch(Exception e){failures.Add(f.Path+": "+e.Message);}
            }
            if(failures.Count>0)throw new IOException(original.Message+"\nOtomatik geri alma tamamlanamadı; yedeği koruyun:\n"+string.Join("\n",failures),original);
            throw;
        }
        finally{foreach(var s in staged)try{if(File.Exists(s.Temp))File.Delete(s.Temp);}catch{}}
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
