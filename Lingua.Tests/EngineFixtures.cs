using System.Buffers.Binary;
using System.Text;
using Lingua.Core;
using AssetsTools.NET;

internal static class EngineFixtures
{
    private static void Z(BinaryWriter w,string s){w.Write(Encoding.UTF8.GetBytes(s));w.Write((byte)0);}
    private static void Align(BinaryWriter w,int n){while(w.BaseStream.Position%n!=0)w.Write((byte)0);}
    private static void Big(BinaryWriter w,uint n){Span<byte> b=stackalloc byte[4];BinaryPrimitives.WriteUInt32BigEndian(b,n);w.Write(b);}
    private static void Big(BinaryWriter w,long n){Span<byte> b=stackalloc byte[8];BinaryPrimitives.WriteInt64BigEndian(b,n);w.Write(b);}
    private static void Big(BinaryWriter w,ushort n){Span<byte> b=stackalloc byte[2];BinaryPrimitives.WriteUInt16BigEndian(b,n);w.Write(b);}
    private static byte[] TextAsset(string name,string text)
    {
        using var m=new MemoryStream();using var w=new BinaryWriter(m);
        foreach(var s in new[]{name,text}){var bytes=Encoding.UTF8.GetBytes(s);w.Write(bytes.Length);w.Write(bytes);Align(w,4);}return m.ToArray();
    }
    public static byte[] Assets()
    {
        var data1=TextAsset("localization_en.json","{\"menu\":\"New Game\",\"dialogue\":\"Hello {player}!\"}");
        var data2=TextAsset("shader_config","{\"message\":\"Do not modify asset\"}");
        using var m=new MemoryStream();using var w=new BinaryWriter(m);
        w.Write(new byte[20]);Z(w,"2019.4.40f1");w.Write(19u);w.Write(false);w.Write(1);
        w.Write(49);w.Write(false);w.Write((short)-1);w.Write(new byte[16]);
        w.Write(2);Align(w,4);
        w.Write(1L);w.Write(0u);w.Write((uint)data1.Length);w.Write(0);
        w.Write(2L);w.Write((uint)data1.Length);w.Write((uint)data2.Length);w.Write(0);
        w.Write(0);w.Write(0);w.Write((byte)0);
        int meta=(int)m.Position-20;Align(w,16);int start=(int)m.Position;w.Write(data1);w.Write(data2);
        uint end=(uint)m.Length;m.Position=0;Big(w,(uint)meta);Big(w,end);Big(w,17u);Big(w,(uint)start);w.Write(false);w.Write(new byte[3]);
        return m.ToArray();
    }
    // A real serialized file larger than 2 GiB: an unrelated bulk blob and
    // localization asset at a >Int32.MaxValue offset. No copyrighted game data.
    public static long LargeAssets(string path)
    {
        var text=TextAsset("localization_en.json","{\"menu\":\"New Game\",\"dialogue\":\"Hello {player}!\"}");
        const uint bulk=2_594_344_000u;
        using var m=new FileStream(path,FileMode.CreateNew,FileAccess.ReadWrite);
        using var w=new BinaryWriter(m);
        w.Write(new byte[20]);Z(w,"2019.4.40f1");w.Write(19u);w.Write(false);w.Write(1);
        w.Write(49);w.Write(false);w.Write((short)-1);w.Write(new byte[16]);
        w.Write(2);Align(w,4);
        w.Write(1L);w.Write(0u);w.Write(bulk);w.Write(0);
        w.Write(2L);w.Write(bulk);w.Write((uint)text.Length);w.Write(0);
        w.Write(0);w.Write(0);w.Write((byte)0);
        int meta=(int)m.Position-20;Align(w,16);long start=m.Position;
        w.Write("KEEP_START"u8);
        m.Position=start+bulk-8;w.Write("KEEP_END"u8);w.Write(text);
        uint end=(uint)m.Length;m.Position=0;Big(w,(uint)meta);Big(w,end);Big(w,17u);Big(w,(uint)start);w.Write(false);w.Write(new byte[3]);
        return start;
    }
    public static byte[] Bundle()
    {
        byte[] assets=Assets(),resource="LINGUA TEST RESOURCE - KEEP UNCHANGED"u8.ToArray();
        using var info=new MemoryStream();using var iw=new BinaryWriter(info);
        iw.Write(new byte[16]);Big(iw,1u);Big(iw,(uint)(assets.Length+resource.Length));Big(iw,(uint)(assets.Length+resource.Length));Big(iw,(ushort)0);
        Big(iw,2u);Big(iw,0L);Big(iw,(long)assets.Length);Big(iw,4u);Z(iw,"sharedassets0.assets");
        Big(iw,(long)assets.Length);Big(iw,(long)resource.Length);Big(iw,0u);Z(iw,"test.resource");
        using var m=new MemoryStream();using var w=new BinaryWriter(m);
        Z(w,"UnityFS");Big(w,6u);Z(w,"5.x.x");Z(w,"2019.4.40f1");
        long offset=m.Position;Big(w,0L);Big(w,(uint)info.Length);Big(w,(uint)info.Length);Big(w,0x40u);
        w.Write(info.ToArray());w.Write(assets);w.Write(resource);long size=m.Length;m.Position=offset;Big(w,size);
        return m.ToArray();
    }
    public static byte[] LocRes(int v)
    {
        using var m=new MemoryStream();using var w=new BinaryWriter(m);
        void FString(string x){w.Write(x.Length+1);w.Write(Encoding.ASCII.GetBytes(x));w.Write((byte)0);}
        long tableOffset=0;
        if(v>0){w.Write(Convert.FromHexString("0E147475674A03FC4A15909DC3377F1B"));w.Write((byte)v);tableOffset=m.Position;w.Write(0L);}
        if(v>=2)w.Write(2u);
        w.Write(1u);if(v>=2)w.Write(0x12345u);FString("Test");w.Write(2u);
        for(int i=0;i<2;i++){if(v>=2)w.Write((uint)i+100);FString("Key"+i);w.Write((uint)i+200);if(v==0)FString("Open the gate.");else w.Write(0);}
        if(v>=1){long pos=m.Position;w.Write(1);FString("Open the gate.");if(v>=2)w.Write(2);m.Position=tableOffset;w.Write(pos);}
        return m.ToArray();
    }
    public static void Create(string root)
    {
        var unity=Path.Combine(root,"UnityTest");Directory.CreateDirectory(Path.Combine(unity,"Demo_Data","Managed"));
        File.WriteAllText(Path.Combine(unity,"Demo_Data","Managed","UnityEngine.CoreModule.xml"),"<doc><member>Developer documentation only</member></doc>");
        File.WriteAllBytes(Path.Combine(unity,"Demo_Data","data.unity3d"),Bundle());
        var ue=Path.Combine(root,"UnrealTest","Content","Localization","Game","en");Directory.CreateDirectory(ue);File.WriteAllBytes(Path.Combine(ue,"Game.locres"),LocRes(3));
        var rp=Path.Combine(root,"RenPyTest","game","tl","turkish");Directory.CreateDirectory(rp);
        File.WriteAllText(Path.Combine(rp,"script.rpy"),"translate turkish strings:\n    old \"New Game\"\n    new \"New Game\"\n");
        File.WriteAllText(Path.Combine(root,"README.txt"),"Synthetic, original test fixtures. Select UnityTest, UnrealTest or RenPyTest separately. No actual game assets or executables.");
    }
}
