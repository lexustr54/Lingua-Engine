using Lingua.Core;
using System.Text;
using System.Text.Json;
using System.IO.Compression;
int pass=0,fail=0;
void Test(string name,Action run){try{run();Console.WriteLine("PASS "+name);pass++;}catch(Exception e){Console.WriteLine("FAIL "+name+" "+e);fail++;}}
void Assert(bool value,string message="assertion failed"){if(!value)throw new Exception(message);}
void Reject(Action a){try{a();}catch{return;}throw new Exception("expected rejection");}
byte[] Bytes(string s)=>Encoding.UTF8.GetBytes(s);
string Str(byte[] b)=>Encoding.UTF8.GetString(b);
ParsedDocument Parse(string file,string text,ScanSettings? opt=null)=>Adapters.Parse(file,Bytes(text),opt??new());
string Render(ParsedDocument d,string target)=>Str(d.Render(new Dictionary<string,string>{{d.Segments[0].Key,target}}));
void Temp(Action<string> action){string dir=Path.Combine(Path.GetTempPath(),"lingua-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);try{action(dir);}finally{Directory.Delete(dir,true);}}
void Fixture(string root){File.WriteAllText(Path.Combine(root,"lang.json"),"{\r\n  \"menu\": \"New Game\", \"name\": \"Hello, {player}!\", \"path\": \"abc.png\"\r\n}");}
Project ProjectAt(string root){var p=Scanner.Scan(root,new()).Project;p.Name="Test";p.Entries.First(x=>x.Source=="New Game").Target="Yeni Oyun";p.Entries.First(x=>x.Source=="Hello, {player}!").Target="Merhaba, {player}!";return p;}
if(args.Length==2&&args[0]=="--make-engine-demo"){EngineFixtures.Create(args[1]);return 0;}
Test("Unity TextAsset structured localization roundtrip",()=>{var data=EngineFixtures.Assets();var doc=Adapters.Parse("test.assets",data,new());Assert(doc.Segments.Count==2);var edit=new Dictionary<string,string>{{doc.Segments[0].Key,"Yeni Oyun"}};var after=doc.Render(edit);var reloaded=Adapters.Parse("test.assets",after,new());Assert(reloaded.Segments.Any(s=>s.Original=="Yeni Oyun"));Assert(reloaded.Segments.Any(s=>s.Original=="Hello {player}!"));});
Test("Unity disk-backed serialized patch apply and restore",()=>Temp(root=>{
    var path=Path.Combine(root,"resources.assets");File.WriteAllBytes(path,EngineFixtures.Assets());
    var before=DataIO.HashFile(path);var report=Scanner.Scan(root,new());
    Assert(report.Project.Entries.Count==2,string.Join(" / ",report.Notes));
    report.Project.Entries.First(x=>x.Source=="New Game").Target="Yeni Oyun";
    var m=Patcher.Build(report.Project,Path.Combine(root,"disk.lingua"));Assert(DataIO.HashFile(path)==before);
    var backup=Patcher.Apply(root,m);Assert(Scanner.Scan(root,new()).Project.Entries.Any(x=>x.Source=="Yeni Oyun"));Patcher.Restore(root,backup);Assert(DataIO.HashFile(path)==before);
}));
if(args.Length==1&&args[0]=="--large-unity-smoke")
{
    Test("Unity 2.59 GB serialized stream extraction and rewrite",()=>Temp(root=>{
        string path=Path.Combine(root,"resources.assets"),dest=Path.Combine(root,"rendered.assets");
        EngineFixtures.LargeAssets(path);Assert(new FileInfo(path).Length>int.MaxValue);
        var doc=UnityAdapter.ParseFile("resources.assets",path,new());Assert(doc.Segments.Count==2,string.Join(" / ",doc.Notes??Array.Empty<string>()));
        var map=new Dictionary<string,string>{{doc.Segments[0].Key,"Yeni Oyun"}};
        UnityAdapter.RenderFile(path,path,dest,new(),map);
        var reloaded=UnityAdapter.ParseFile("rendered.assets",dest,new());Assert(reloaded.Segments.Any(x=>x.Original=="Yeni Oyun"));
        using var f=new FileStream(dest,FileMode.Open,FileAccess.Read);var af=new AssetsTools.NET.AssetsFile();af.Read(new AssetsTools.NET.AssetsFileReader(f));var info=af.GetAssetInfo(1);
        Assert(info.ByteSize==2_594_344_000u);var b=new byte[10];f.Position=info.GetAbsoluteByteOffset(af);f.ReadExactly(b);Assert(Str(b)=="KEEP_START");
        b=new byte[8];f.Position=info.GetAbsoluteByteOffset(af)+info.ByteSize-8;f.ReadExactly(b);Assert(Str(b)=="KEEP_END");af.Close();
    }));
    Console.WriteLine($"Large Unity result: {pass} passed, {fail} failed");
    return fail==0?0:1;
}
Test("Unity bundle compressed rebuild and reread",()=>{var data=EngineFixtures.Bundle();var doc=Adapters.Parse("data.unity3d",data,new());Assert(doc.Segments.Count==2);var edit=new Dictionary<string,string>{{doc.Segments[0].Key,"Yeni Oyun"}};var after=doc.Render(edit);Assert(doc.Render(edit).SequenceEqual(after),"Unity output must be deterministic");var reloaded=Adapters.Parse("data.unity3d",after,new());Assert(reloaded.Segments.Any(s=>s.Original=="Yeni Oyun"));});
Test("Unity auto detection ignores managed documentation and supports patch backup",()=>Temp(root=>{EngineFixtures.Create(root);var game=Path.Combine(root,"UnityTest");var report=Scanner.Scan(game,new());Assert(report.Project.Settings.Engine==EngineProfile.Unity);Assert(report.Project.Entries.Count==2,string.Join(" / ",report.Notes));var path=Path.Combine(game,"Demo_Data","data.unity3d");var before=File.ReadAllBytes(path);report.Project.Entries.First(e=>e.Source=="New Game").Target="Yeni Oyun";var m=Patcher.Build(report.Project,Path.Combine(root,"test.lingua"));var backup=Patcher.Apply(game,m);Assert(Scanner.Scan(game,new()).Project.Entries.Any(e=>e.Source=="Yeni Oyun"));Patcher.Restore(game,backup);Assert(File.ReadAllBytes(path).SequenceEqual(before));}));
for(int ver=0;ver<=3;ver++){int v=ver;Test("Unreal LocRes v"+v+" roundtrip and shared string isolation",()=>{var doc=Adapters.Parse("test.locres",EngineFixtures.LocRes(v),new());Assert(doc.Segments.Count==2);var after=doc.Render(new Dictionary<string,string>{{doc.Segments[0].Key,"Kapıyı aç."}});var parsed=Adapters.Parse("test.locres",after,new());Assert(parsed.Segments[0].Original=="Kapıyı aç."&&parsed.Segments[1].Original=="Open the gate.");});}
Test("Unreal LocRes malformed rejects",()=>Reject(()=>Adapters.Parse("x.locres",EngineFixtures.LocRes(3)[..^2],new())));
Test("RenPy opt-in original say filters Python",()=>{var doc=Parse("script.rpy","label start:\n    e \"Hello!\"\n    python:\n        \"not dialogue\"\n    \"Welcome!\"\n",new(RenPyOriginal:true));Assert(doc.Segments.Select(s=>s.Original).SequenceEqual(new[]{"Hello!","Welcome!"}));});
Test("RenPy automatic scan includes Turkish translation template",()=>Temp(root=>{EngineFixtures.Create(root);var report=Scanner.Scan(Path.Combine(root,"RenPyTest"),new());Assert(report.Project.Settings.Engine==EngineProfile.RenPy);Assert(report.Project.Entries.Any(e=>e.Source=="New Game"),string.Join(" / ",report.Notes));}));
Test("I2 at delimiter QA",()=>Assert(Qa.Check("One@Two","Birİki").Length>0));
if(args.Length==3&&args[0]=="--offline-smoke")
{
    var model=new OfflineModel(args[2]);
    await model.DownloadAsync(new Progress<string>(Console.WriteLine),CancellationToken.None);
    Assert(model.IsReady);
    await using var translator=new OfflineTranslator(args[1],args[2]);
    var sources=new[]{"New Game","Hello, {player}!","Find %d crystals.","First line.\nSecond line.","Open the gate."};
    var result=await translator.TranslateMany(sources,CancellationToken.None);
    Assert(result.Length==sources.Length);
    for(int i=0;i<result.Length;i++){Assert(!string.IsNullOrWhiteSpace(result[i]));Assert(Qa.Check(sources[i],result[i]).Length==0);Assert(result[i].Length<Math.Max(90,sources[i].Length*5+30),"Unexpected runaway translation.");Console.WriteLine(sources[i]+" => "+result[i]);}
    Assert(result.Where((r,i)=>r!=sources[i]).Count()>=3,"Expected actual Turkish translations.");
    var mixed=await translator.TranslateDetailed(new[]{"Open the gate.",new string('X',20001),"Relief.","Bugün {w} şaşırtıcı değil mi?","We will {b}{i}go home{/i}{/b} now."},CancellationToken.None);
    Assert(mixed[0].Text.Length>0,"good row lost alongside invalid row");
    Assert(mixed[1].Text.Length==0&&mixed[1].Error!=null,"oversized row not isolated");
    Assert(mixed[2].Text=="Rahatlama.","punctuation glossary not preserved");
    Assert(mixed[3].AlreadyTurkish&&mixed[3].Text=="Bugün {w} şaşırtıcı değil mi?","existing Turkish changed");
    Assert(mixed[4].Text.Length>0&&Qa.Check("We will {b}{i}go home{/i}{/b} now.",mixed[4].Text).Length==0,"nested tags lost");
    var continued=await translator.TranslateMany(new[]{"New Game"},CancellationToken.None);
    Assert(continued[0].Length>0,"worker failed to continue after isolated error");
    Console.WriteLine("PASS local English-Turkish inference with protected placeholders, nested tags and isolated row failure");
    return 0;
}
Test("fresh executable includes all current changes instead of stale package",()=>Temp(root=>{
 Fixture(root);var p=ProjectAt(root);var one=p.Entries.First(e=>e.Source=="New Game");var two=p.Entries.First(e=>e.Source=="Hello, {player}!");two.Target="";
 var old=Patcher.Build(p,Path.Combine(root,"old.lingua"));Assert(old.Files.Sum(f=>f.Edits.Count)==1);
 two.Target="Merhaba, {player}!";one.Reviewed=true;
 Assert(Patcher.Summarize(p).Changed==2&&Patcher.Summarize(p,true).Changed==1&&Patcher.Summarize(p,true).ExcludedUnreviewed==1);
 var template=Path.Combine(root,"template.exe");File.WriteAllText(template,"dummy runner");
 string exe=Path.Combine(root,"fresh.exe");
 var fresh=SelfExtracting.BuildFromProject(template,p,exe);Assert(fresh.Files.Sum(f=>f.Edits.Count)==2);
 using(var stream=File.OpenRead(exe))File.WriteAllBytes(Path.Combine(root,"extracted.lingua"),SelfExtracting.Extract(stream));
 Assert(Patcher.Read(Path.Combine(root,"extracted.lingua")).Files.Sum(f=>f.Edits.Count)==2);
}));
Test("whole sentence protection preserves order and rejects missing tags",()=>{
 var mask=new WholeMaskedLine("Go {b}{i}home{/i}{/b} now.");Assert(mask.CanTry);
 Assert(mask.Restore(mask.Text.Replace("Go","Git").Replace("home","ev"))!=null);
 Assert(mask.Restore(mask.Text.Replace("LNGMASK001END",""))==null);
 Assert(mask.Restore(mask.Text.Replace("LNGMASK000END","LNGMASK001END"))==null);
});
Test("source Turkish protection does not misclassify English",()=>{Assert(SourceLanguage.LooksTurkish("Bugün {w} şaşırtıcı değil mi?"));Assert(!SourceLanguage.LooksTurkish("It was a quiet day."));Assert(!SourceLanguage.LooksTurkish("I saw a Turkish café."));});
Test("failed row status and manual correction",()=>{var e=new Entry{Source="Go home",TranslationError="Model başarısız"};Assert(e.Status=="Atlandı");e.Target="Eve git";Assert(e.Status=="Çevrildi"&&e.TranslationError=="");});
Test("offline protected fragments roundtrip",()=>{var line=new MaskedLine("  Hello {player}!\r\nFind %d crystals. <b>Go!</b> ");Assert(line.Parts.SequenceEqual(new[]{"Hello","Find","crystals.","Go!"}));var result=line.Restore(new[]{"Merhaba","Bul","kristal.","Git!"});Assert(result=="  Merhaba {player}!\r\nBul %d kristal. <b>Git!</b> ");Assert(Qa.Check("  Hello {player}!\r\nFind %d crystals. <b>Go!</b> ",result).Length==0);});
Test("offline rejects missing fragment translations",()=>Reject(()=>new MaskedLine("Hello {player}!").Restore(Array.Empty<string>())));
Test("offline rejects invalid language model",()=>Temp(root=>{string package=Path.Combine(root,"x.argosmodel");using(var zip=ZipFile.Open(package,ZipArchiveMode.Create)){using var w=new StreamWriter(zip.CreateEntry("wrong/metadata.json").Open());w.Write("{\"from_code\":\"tr\",\"to_code\":\"en\"}");}var model=new OfflineModel(Path.Combine(root,"model"));Reject(()=>model.InstallPackage(package));Assert(!model.IsReady);}));
if(args.Length==3&&args[0]=="--make-smoke-installer")
{
    Temp(root=>{Fixture(root);var patch=Path.Combine(root,"x.lingua");Patcher.Build(ProjectAt(root),patch);SelfExtracting.Build(args[1],patch,args[2]);});
    return 0;
}
Test("RPG Maker event and database filtering",()=>{var d=Parse("www/data/Map001.json","""{"displayName":"Town","events":[{"pages":[{"list":[{"code":401,"parameters":["Hello!"]},{"code":355,"parameters":["Run script"]},{"code":102,"parameters":[["Yes","No"],0]}]}]}]}""");Assert(d.Segments.Select(x=>x.Original).SequenceEqual(new[]{"Town","Hello!","Yes","No"}));});
Test("JSON preserves whitespace and escaped keys",()=>{var d=Parse("a.json","{\r\n \"a/b\": \"Hello\", \"id\": \"technical\"\r\n}");Assert(d.Segments.Count==1);Assert(d.Segments[0].Key=="$/a~1b");Assert(Render(d,"Türkçe")=="{\r\n \"a/b\": \"Türkçe\", \"id\": \"technical\"\r\n}");});
Test("JSON unicode char offsets",()=>{var d=Parse("a.json","{\"α\":\"日本語\",\"b\":\"Goodbye\"}");Assert(d.Segments.Count==2);var b=Str(d.Render(new Dictionary<string,string>{{d.Segments[1].Key,"Hoşça kal"}}));Assert(JsonDocument.Parse(b).RootElement.GetProperty("b").GetString()=="Hoşça kal");});
Test("JSON nested arrays",()=>{var d=Parse("a.json","{\"root\":[null,{\"name\":\"Hero\"},\"Sword\"]}");Assert(d.Segments[0].Key=="$/root/1/name");Assert(d.Segments[1].Key=="$/root/2");});
Test("JSON duplicate key refuses",()=>Reject(()=>Parse("a.json","{\"name\":\"One\",\"name\":\"Two\"}")));
Test("JSON malformed refuses",()=>Reject(()=>Parse("a.json","{\"name\":")));
Test("CSV quoted commas and CRLF",()=>{var d=Parse("a.csv","key,en\r\nhero,\"Hello, hero!\"\r\n");Assert(Render(d,"Merhaba, kahraman!")=="key,en\r\nhero,\"Merhaba, kahraman!\"\r\n");});
Test("CSV embedded quotes",()=>{var d=Parse("a.csv","key,en\n1,\"He said \"\"hello\"\"\"\n");Assert(d.Segments[0].Original=="He said \"hello\"");Assert(Render(d,"Dedi: \"merhaba\"").Contains("\"Dedi: \"\"merhaba\"\"\""));});
Test("CSV multi-line",()=>{var d=Parse("a.csv","id,en\r\n1,\"First\nSecond\"\r\n");Assert(d.Segments[0].Original=="First\nSecond");});
Test("CSV no recognized source column",()=>Reject(()=>Parse("a.csv","id,other\n1,Hello")));
Test("CSV custom separator",()=>{var d=Parse("a.tsv","id\tenglish\n1\tHello");Assert(Render(d,"Merhaba")=="id\tenglish\n1\tMerhaba");});
Test("INI key preservation",()=>{var d=Parse("a.ini","[Menu]\r\n  label = Settings\r\n");Assert(Render(d,"Ayarlar")=="[Menu]\r\n  label = Ayarlar\r\n");});
Test("XML escapes text",()=>{var d=Parse("a.xml","<root><label>Gold &amp; silver</label></root>");Assert(d.Segments[0].Original=="Gold & silver");Assert(Render(d,"Altın & gümüş")=="<root><label>Altın &amp; gümüş</label></root>");});
Test("XML rejects DTD",()=>Reject(()=>Parse("a.xml","<!DOCTYPE r SYSTEM 'http://localhost/evil'><r>test</r>")));
Test("PO singular translation",()=>{var d=Parse("a.po","msgid \"Hello\"\nmsgstr \"\"\n");Assert(d.Segments.Count==1);Assert(Render(d,"Merhaba")=="msgid \"Hello\"\nmsgstr \"Merhaba\"\n");});
Test("PO header and multiline",()=>{var d=Parse("a.po","msgid \"\"\nmsgstr \"\"\n\"Language: tr\\n\"\n\nmsgid \"\"\n\"Hello \"\n\"world\"\nmsgstr \"\"\n");Assert(d.Segments.Count==1&&d.Segments[0].Original=="Hello world");});
Test("RenPy string translation preserves script",()=>{var d=Parse("a.rpy","label start:\n    e \"Do not edit\"\ntranslate turkish strings:\n    old \"New Game\"\n    new \"New Game\"\n");Assert(d.Segments.Count==1);Assert(Render(d,"Yeni Oyun").Contains("new \"Yeni Oyun\""));});
Test("Plain text opt-in",()=>{Assert(Parse("a.txt","Hello").Segments.Count==0);Assert(Parse("a.txt","Hello",new(IncludePlainText:true)).Segments.Count==1);});
Test("QA tokens multiplicity",()=>Assert(Qa.Check("Hello {name} {name} %s","Merhaba {name} %s").Length>0));
Test("QA valid placeholders",()=>Assert(Qa.Check("Hello {name} <b>%d</b>","Merhaba {name} <b>%d</b>").Length==0));
Test("UTF-8 BOM preserved",()=>{var d=Adapters.Parse("a.json",new byte[]{239,187,191}.Concat(Bytes("{\"text\":\"Hello\"}")).ToArray(),new());Assert(d.Render(new Dictionary<string,string>{{d.Segments[0].Key,"Türkçe"}}).Take(3).SequenceEqual(new byte[]{239,187,191}));});
Test("legacy encoding rejects unsupported characters",()=>{var d=Adapters.Parse("a.ini",Bytes("name=Hello"),new(TextEncoding.Windows1252));Reject(()=>d.Render(new Dictionary<string,string>{{d.Segments[0].Key,"Türkçe Ğ"}}));});
Test("Windows 1254 round-trip",()=>{var d=Adapters.Parse("a.ini",Bytes("name=Hello"),new(TextEncoding.Windows1254));byte[] bytes=d.Render(new Dictionary<string,string>{{d.Segments[0].Key,"Çağrı"}});Assert(TextCodec.Decode(bytes,TextEncoding.Windows1254).Text=="name=Çağrı");});
Test("safe path traversal",()=>Temp(root=>{Reject(()=>Paths.Under(root,"../evil.json"));Reject(()=>Paths.Under(root,"C:/evil.json"));Reject(()=>Paths.Under(root,"x/../foo.json"));Reject(()=>Paths.Under(root,"CON.json"));Reject(()=>Paths.Under(root,"x/file.json:evil"));}));
Test("scan detects containers",()=>Temp(root=>{Fixture(root);File.WriteAllBytes(Path.Combine(root,"sample.pak"),new byte[]{1,2});var r=Scanner.Scan(root,new());Assert(r.Containers.Count==1&&r.Project.Entries.Count==2);}));
Test("patch only translation deltas",()=>Temp(root=>{Fixture(root);var p=ProjectAt(root);string package=Path.Combine(root,"translation.lingua");var manifest=Patcher.Build(p,package);Assert(manifest.Files.Count==1);using var z=ZipFile.OpenRead(package);Assert(z.Entries.Count==1);using var sr=new StreamReader(z.Entries[0].Open());var text=sr.ReadToEnd();Assert(!text.Contains("New Game")&&!text.Contains("Hello, {player}!"));}));
Test("patch builds without changing source",()=>Temp(root=>{Fixture(root);var p=ProjectAt(root);var path=Path.Combine(root,"lang.json");var before=File.ReadAllBytes(path);Patcher.Build(p,Path.Combine(root,"x.lingua"));Assert(File.ReadAllBytes(path).SequenceEqual(before));}));
Test("install + restore byte identical",()=>Temp(root=>{Fixture(root);var p=ProjectAt(root);var path=Path.Combine(root,"lang.json");var before=File.ReadAllBytes(path);var m=Patcher.Build(p,Path.Combine(root,"x.lingua"));var b=Patcher.Apply(root,m);Assert(File.ReadAllText(path).Contains("Yeni Oyun"));Patcher.Restore(root,b);Assert(File.ReadAllBytes(path).SequenceEqual(before));}));
Test("wrong version refused",()=>Temp(root=>{Fixture(root);var p=ProjectAt(root);var m=Patcher.Build(p,Path.Combine(root,"x.lingua"));File.AppendAllText(Path.Combine(root,"lang.json")," ");var before=File.ReadAllBytes(Path.Combine(root,"lang.json"));Reject(()=>Patcher.Apply(root,m));Assert(File.ReadAllBytes(Path.Combine(root,"lang.json")).SequenceEqual(before));}));
Test("edited target prevents restore",()=>Temp(root=>{Fixture(root);var m=Patcher.Build(ProjectAt(root),Path.Combine(root,"x.lingua"));var b=Patcher.Apply(root,m);File.AppendAllText(Path.Combine(root,"lang.json")," ");Reject(()=>Patcher.Restore(root,b));}));
Test("placeholder stops build",()=>Temp(root=>{Fixture(root);var p=ProjectAt(root);p.Entries.First(e=>e.Source.Contains("{player}")).Target="Merhaba";Reject(()=>Patcher.Build(p,Path.Combine(root,"x.lingua")));}));
Test("tampered patch target rejected",()=>Temp(root=>{Fixture(root);var m=Patcher.Build(ProjectAt(root),Path.Combine(root,"x.lingua"));m.Files[0].Edits[0]=m.Files[0].Edits[0] with {Target="Different"};Reject(()=>Patcher.Preview(root,m));}));
Test("CSV roundtrip",()=>Temp(root=>{Fixture(root);var p=ProjectAt(root);var f=Path.Combine(root,"x.csv");Exchange.Export(p,f);var fresh=Scanner.Scan(root,new()).Project;var result=Exchange.Import(fresh,f);Assert(result.Updated==2);Assert(fresh.Entries.Any(e=>e.Target=="Yeni Oyun"));}));
Test("translation memory skips ambiguity",()=>{var p=new Project{Entries=new(){new Entry{Source="Hello",Target="Merhaba"},new Entry{Source="Hello",Target="Selam"},new Entry{Source="Hello"}}};Assert(Exchange.Memory(p).Count==0);});
Test("translation memory fills duplicate",()=>{var p=new Project{Entries=new(){new Entry{Source="Hello",Target="Merhaba"},new Entry{Source="Hello"}}};Assert(Exchange.ApplyMemory(p,Exchange.Memory(p))==1);});
Test("self-extracting payload roundtrip",()=>Temp(root=>{Fixture(root);var p=ProjectAt(root);string pack=Path.Combine(root,"x.lingua"),templ=Path.Combine(root,"template.exe"),dest=Path.Combine(root,"patch.exe");Patcher.Build(p,pack);File.WriteAllBytes(templ,Bytes("MZ-demo"));SelfExtracting.Build(templ,pack,dest);using var s=File.OpenRead(dest);Assert(SelfExtracting.Extract(s).SequenceEqual(File.ReadAllBytes(pack)));}));
Test("project persistence roundtrip",()=>Temp(root=>{Fixture(root);var p=ProjectAt(root);p.Entries[0].Reviewed=true;var path=Path.Combine(root,"example.linguaproject");DataIO.Save(path,p);var result=DataIO.Load<Project>(path);Assert(result.Entries.Count==p.Entries.Count);Assert(result.Entries[0].Reviewed);}));
Console.WriteLine($"Results: {pass} passed, {fail} failed");return fail==0?0:1;
