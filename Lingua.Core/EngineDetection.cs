namespace Lingua.Core;

public static class Engines
{
    public static EngineProfile Detect(string root)
    {
        // Use structural engine markers only; do not execute any game binaries.
        var pending=new Queue<(string Path,int Depth)>();pending.Enqueue((root,0));int seen=0;
        var scores=new Dictionary<EngineProfile,int>();
        void Score(EngineProfile engine,int points)=>scores[engine]=scores.GetValueOrDefault(engine)+points;
        while(pending.Count>0&&seen<12000)
        {
            var (path,depth)=pending.Dequeue();
            string[] entries;try{entries=Directory.GetFileSystemEntries(path);}catch{continue;}
            foreach(var entry in entries)
            {
                if(++seen>12000)break;
                try
                {
                    var attr=File.GetAttributes(entry);if((attr&FileAttributes.ReparsePoint)!=0)continue;
                    string name=Path.GetFileName(entry).ToLowerInvariant();
                    if((attr&FileAttributes.Directory)!=0)
                    {
                        if(name.EndsWith("_data")&&Directory.Exists(Path.Combine(entry,"Managed")))Score(EngineProfile.Unity,25);
                        if(name=="renpy"&&Directory.Exists(Path.Combine(root,"game")))Score(EngineProfile.RenPy,25);
                        if(name=="paks"&&path.EndsWith("Content",StringComparison.OrdinalIgnoreCase))Score(EngineProfile.Unreal,20);
                        if(depth<3&&!TechnicalDirectory(name))pending.Enqueue((entry,depth+1));
                        continue;
                    }
                    if(name=="unityplayer.dll"||name=="globalgamemanagers"||name=="data.unity3d")Score(EngineProfile.Unity,12);
                    if(name=="game.rpgproject"||name=="game.rmmzproject"||name=="rpg_core.js"||name=="rmmz_core.js")Score(EngineProfile.RPGMaker,15);
                    if(name=="project.godot")Score(EngineProfile.Godot,20);
                    if(name.EndsWith(".pck"))Score(EngineProfile.Godot,3);
                    if(name.EndsWith(".rpa")||name.EndsWith(".rpy")||name.EndsWith(".rpyc"))Score(EngineProfile.RenPy,3);
                    if(name.EndsWith(".locres")||name.EndsWith(".utoc")||name.EndsWith(".pak"))Score(EngineProfile.Unreal,3);
                    if(name.EndsWith(".assets")||name.EndsWith(".unity3d"))Score(EngineProfile.Unity,2);
                }catch(IOException){}catch(UnauthorizedAccessException){}
            }
        }
        if(scores.Count==0)return EngineProfile.Generic;
        var sorted=scores.OrderByDescending(x=>x.Value).ToArray();
        return sorted.Length>1&&sorted[0].Value==sorted[1].Value?EngineProfile.Generic:sorted[0].Key;
    }
    public static string Label(EngineProfile e)=>e switch{EngineProfile.Auto=>"Otomatik algılama",EngineProfile.Unity=>"Unity",EngineProfile.Unreal=>"Unreal Engine",EngineProfile.RenPy=>"Ren’Py",EngineProfile.RPGMaker=>"RPG Maker",EngineProfile.Godot=>"Godot",_=>"Genel / açık metin"};
    public static bool TechnicalDirectory(string name)=>new[]{"Managed","MonoBleedingEdge","il2cpp_data","Plugins","Engine","Binaries","Redist","_CommonRedist","Documentation","Docs","lib","renpy","python-packages","site-packages","node_modules","__pycache__","SaveGames","Saves","logs","shadercache"}.Contains(name,StringComparer.OrdinalIgnoreCase);
    public static bool EnglishFile(string rel)
    {
        var parts=rel.Replace('\\','/').Split('/');
        var locales=new HashSet<string>(new[]{"de","fr","es","it","pt","pt-br","ru","ja","ko","zh","zh-cn","zh-tw","pl","tr","ar","nl","sv","uk","cs","hu","th","vi","fi","da","no","turkish","german","french","spanish","russian","japanese","chinese","korean","polish","italian","portuguese"},StringComparer.OrdinalIgnoreCase);
        return !parts.Take(parts.Length-1).Any(locales.Contains)&&!locales.Contains(Path.GetFileNameWithoutExtension(parts.Last()));
    }
}
