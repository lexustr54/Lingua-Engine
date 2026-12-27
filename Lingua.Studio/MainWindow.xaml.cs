using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using System.IO;
using System.Diagnostics;
using System.ComponentModel;
using Lingua.Core;

namespace Lingua.Studio;

public partial class MainWindow : Window
{
    private Project project=new();
    private EngineProfile profile=EngineProfile.Auto;
    private string? projectPath;
    private string? lastPackage;
    private ICollectionView? view;
    private Entry? selected;
    private bool loading,dirty,ready,busy;
    private CancellationTokenSource? cancel;
    private readonly LocalTranslator translator=new();
    private readonly System.Windows.Threading.DispatcherTimer statsTimer=new(){Interval=TimeSpan.FromMilliseconds(300)};
    private readonly string storage=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LinguaEngine");
    public MainWindow()
    {
        InitializeComponent();
        EncodingBox.ItemsSource=Enum.GetValues<TextEncoding>();EncodingBox.SelectedItem=TextEncoding.Auto;
        statsTimer.Tick+=(_,_)=>{statsTimer.Stop();UpdateStats();};
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Save,(_,_)=>Save_Click(this,new RoutedEventArgs())));
        InputBindings.Add(new KeyBinding(ApplicationCommands.Save,Key.S,ModifierKeys.Control));
        UpdateOfflineStatus();ready=true;BindProject(new(),null);Show(StudioPage,"Çeviri stüdyosu",StudioNav);
    }
    private void Show(FrameworkElement p,string name,Button nav)
    {
        foreach(var page in new FrameworkElement[]{StudioPage,ProjectPage,PatchPage,AiPage})page.Visibility=page==p?Visibility.Visible:Visibility.Collapsed;
        foreach(var b in new[]{StudioNav,ProjectNav,PatchNav,AiNav,UnityNav,UnrealNav,RenPyNav,RpgNav,GodotNav,GenericNav})
        {b.Background=b==nav?new SolidColorBrush(Color.FromRgb(36,68,69)):Brushes.Transparent;b.BorderBrush=b==nav?new SolidColorBrush(Color.FromRgb(61,101,100)):Brushes.Transparent;}
        PageTitle.Text=name;
        if(SystemParameters.ClientAreaAnimation)
        {
            p.BeginAnimation(OpacityProperty,new DoubleAnimation(.35,1,new Duration(TimeSpan.FromMilliseconds(180))));
            var movement=new TranslateTransform(0,8);p.RenderTransform=movement;movement.BeginAnimation(TranslateTransform.YProperty,new DoubleAnimation(8,0,new Duration(TimeSpan.FromMilliseconds(210))){EasingFunction=new QuadraticEase{EasingMode=EasingMode.EaseOut}});
        }
    }
    private void ShowStudio_Click(object s,RoutedEventArgs e)=>Show(StudioPage,"Çeviri stüdyosu",StudioNav);
    private void ShowProject_Click(object s,RoutedEventArgs e){if(busy)return;SelectProfile(EngineProfile.Auto);}
    private void EngineNav_Click(object s,RoutedEventArgs e)
    {
        if(busy)return;if(s is Button b&&Enum.TryParse<EngineProfile>(b.Tag?.ToString(),out var p))SelectProfile(p);
    }
    internal void SelectProfile(EngineProfile p)
    {
        profile=p;EngineTitle.Text=Engines.Label(p);
        EngineDescription.Text=p switch{
            EngineProfile.Unity=>"UnityFS, .assets, TextAsset ve şeması doğrulanabilen I2 dil tabloları. İngilizce yuva çevrilir.",
            EngineProfile.Unreal=>"Açılmış standart .locres v0–v3 ve metin dosyaları. Şifreli .pak / IoStore arşivleri yalnızca tespit edilir.",
            EngineProfile.RenPy=>"Açık .rpy çeviri blokları, istersen deneysel senaryo metinleri. .rpa ve .rpyc paketleri yalnızca tespit edilir.",
            EngineProfile.RPGMaker=>"MV/MZ açık JSON veritabanı ve olay diyalogları. Şifreli eski paketler açılmaz.",
            EngineProfile.Godot=>"Açık CSV/TSV, PO, JSON ve metinler. .pck paketleri yalnızca tespit edilir.",
            EngineProfile.Generic=>"Açık metin ve tanınan bağımsız yerelleştirme kaynakları.",
            _=>"Klasörü seçerek oyun motorunu otomatik tanı, yalnızca uygun kaynakları tara."
        };
        string? image=p switch{EngineProfile.Unity=>"unity",EngineProfile.Unreal=>"unrealengine",EngineProfile.RenPy=>"renpy",EngineProfile.Godot=>"godotengine",_=>null};
        EngineLogo.Visibility=image!=null?Visibility.Visible:Visibility.Collapsed;EngineSymbol.Visibility=image==null?Visibility.Visible:Visibility.Collapsed;
        EngineSymbol.Text=p==EngineProfile.RPGMaker?"▦":p==EngineProfile.Generic?"≡":"⌕";
        if(image!=null)EngineLogo.Source=new BitmapImage(new Uri("pack://application:,,,/assets/"+image+".png"));
        RenPyScriptBox.Visibility=p is EngineProfile.RenPy or EngineProfile.Auto?Visibility.Visible:Visibility.Collapsed;
        EngineDetected.Text=p==EngineProfile.Auto?(project.Files.Count>0?"Son tarama: "+Engines.Label(project.Settings.Engine):"Motor henüz algılanmadı"):"Seçili motor: "+Engines.Label(p);
        Button nav=p switch{EngineProfile.Unity=>UnityNav,EngineProfile.Unreal=>UnrealNav,EngineProfile.RenPy=>RenPyNav,EngineProfile.RPGMaker=>RpgNav,EngineProfile.Godot=>GodotNav,EngineProfile.Generic=>GenericNav,_=>ProjectNav};
        Show(ProjectPage,p==EngineProfile.Auto?"Otomatik tarama":Engines.Label(p)+" çalışma alanı",nav);
    }
    private void ShowPatch_Click(object s,RoutedEventArgs e)=>Show(PatchPage,"Yama merkezi",PatchNav);
    private void ShowAi_Click(object s,RoutedEventArgs e){UpdateOfflineStatus();Show(AiPage,"Çeviri yardımı",AiNav);}
    private void Status(string message)=>StatusText.Text=message;
    private void Fail(Exception ex)
    {Status("İşlem tamamlanmadı: "+ex.Message);MessageBox.Show(this,ex.Message,"Lingua Engine",MessageBoxButton.OK,MessageBoxImage.Error);}
    private bool Ask(string msg,string title="Lingua Engine")=>MessageBox.Show(this,msg,title,MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes;
    private bool CanChange()=>!dirty||Ask("Kaydedilmemiş çeviri değişiklikleri var. Kaydetmeden devam edilsin mi?");
    private void BindProject(Project p,string? path)
    {
        loading=true;project=p;projectPath=path;lastPackage=null;dirty=false;selected=null;
        NameText.Text=p.Name;AuthorText.Text=p.Author;RootText.Text=p.Root;EncodingBox.SelectedItem=p.Settings.Encoding;PlainBox.IsChecked=p.Settings.IncludePlainText;TechnicalBox.IsChecked=p.Settings.IncludeTechnical;RenPyScriptBox.IsChecked=p.Settings.RenPyOriginal;ColumnsText.Text=p.Settings.CsvColumns;
        EntriesGrid.ItemsSource=p.Entries;view=CollectionViewSource.GetDefaultView(p.Entries);view.Filter=Filter;
        FileFilter.ItemsSource=new[]{"Tüm dosyalar"}.Concat(p.Files.Select(f=>f.Path)).ToList();FileFilter.SelectedIndex=0;StatusFilter.SelectedIndex=0;Search.Text="";
        ResetEditor();loading=false;UpdateStats();RefreshFilter();
        ProjectSubtitle.Text=p.Entries.Count==0?"Bir oyun klasörü seçerek başla.":$"{p.Name}  •  {Engines.Label(p.Settings.Engine)}  •  {p.Files.Count:N0} dosya  •  Türkçe";
        if(p.Entries.Count>0)SelectEntry(p.Entries[0]);
    }
    private void ResetEditor()
    { loading=true;SourceText.Text="";TargetText.Text="";TargetText.IsEnabled=false;Reviewed.IsEnabled=false;Reviewed.IsChecked=false;ContextText.Text="Metin seç";QaText.Text="Çeviri kontrolü";loading=false; }
    private void Grid_SelectionChanged(object s,SelectionChangedEventArgs e)
    {
        if(loading)return;
        selected=EntriesGrid.SelectedItem as Entry;
        if(selected==null){ResetEditor();return;}
        ShowSelected();
    }
    private void ShowSelected()
    {
        if(selected==null)return;
        loading=true;SourceText.Text=selected.Source;TargetText.Text=selected.Target;Reviewed.IsChecked=selected.Reviewed;TargetText.IsEnabled=!busy;Reviewed.IsEnabled=!busy;ContextText.Text=selected.File+"  ·  "+selected.Context;loading=false;UpdateQa();
    }
    private void Target_Changed(object s,TextChangedEventArgs e)
    {
        if(loading||busy||selected==null)return;
        selected.Target=TargetText.Text;Reviewed.IsChecked=selected.Reviewed;dirty=true;UpdateQa();ScheduleStats();
    }
    private void Reviewed_Click(object s,RoutedEventArgs e)
    {
        if(selected==null)return;
        if(Reviewed.IsChecked==true&&(selected.Target.Length==0||selected.Issues.Length>0)){Reviewed.IsChecked=false;Status("Onaylamak için çeviri ve temiz kontrol gerekli.");return;}
        selected.Reviewed=Reviewed.IsChecked==true;dirty=true;ScheduleStats();
    }
    private void UpdateQa()
    {
        if(selected==null)return;
        QaText.Text=selected.Target.Length==0?(selected.TranslationError.Length>0?"⚠  "+selected.TranslationError:"○  Henüz çevrilmedi"):selected.Issues.Length==0?"✓  Biçim kontrolü başarılı":"⚠  "+selected.Issues;
        QaText.Foreground=new SolidColorBrush((selected.Issues.Length>0||selected.TranslationError.Length>0)?Color.FromRgb(245,190,117):Color.FromRgb(105,218,192));
    }
    private void ScheduleStats(){statsTimer.Stop();statsTimer.Start();}
    private void UpdateStats()
    {
        var all=project.Entries;int done=0,reviewed=0,issues=0;
        foreach(var entry in all){if(entry.Target.Length>0){done++;if(entry.Issues.Length>0)issues++;}if(entry.Reviewed)reviewed++;if(entry.Target.Length==0&&entry.TranslationError.Length>0)issues++;}
        double percent=all.Count==0?0:100.0*done/all.Count;
        Progress.Value=percent;ProgressText.Text=$"{percent:F0}%";TotalText.Text=all.Count.ToString("N0");ApprovedText.Text=reviewed.ToString("N0");IssueText.Text=issues.ToString("N0");
    }
    private bool Filter(object item)
    {
        if(item is not Entry e)return false;
        var file=FileFilter.SelectedItem as string;if(file!=null&&file!="Tüm dosyalar"&&e.File!=file)return false;
        var state=(StatusFilter.SelectedItem as ComboBoxItem)?.Content?.ToString();if(state!=null&&state!="Tüm durumlar"&&e.Status!=state&&!(state=="Eksik"&&e.Target.Length==0))return false;
        var s=Search.Text.Trim();return s.Length==0||new[]{e.Source,e.Target,e.File,e.Context,e.Key}.Any(v=>v.Contains(s,StringComparison.CurrentCultureIgnoreCase));
    }
    private void Filter_Changed(object s,RoutedEventArgs e){if(ready&&!loading)RefreshFilter();}
    private void RefreshFilter(){view?.Refresh();ShownText.Text=$"{view?.Cast<object>().Count()??0:N0} gösterilen metin";}
    private void SelectEntry(Entry e){EntriesGrid.SelectedItem=e;EntriesGrid.ScrollIntoView(e);}
    private void Next_Click(object s,RoutedEventArgs e)
    {
        if(project.Entries.Count==0)return;
        var list=view?.Cast<Entry>().ToList()??new();int i=selected==null?-1:list.IndexOf(selected);
        var next=list.Skip(i+1).Concat(list.Take(Math.Max(0,i+1))).FirstOrDefault(x=>x.Target.Length==0);
        if(next!=null)SelectEntry(next);else Status("Bu görünümde eksik metin kalmadı.");
    }
    private void CopySource_Click(object s,RoutedEventArgs e){if(busy||selected==null)return;TargetText.Text=selected.Source;}
    private void ApproveNext_Click(object s,RoutedEventArgs e){if(busy||selected==null)return;if(selected.Target.Length==0||selected.Issues.Length>0){Status("Önce çeviriyi ve biçim uyarılarını kontrol et.");return;}selected.Reviewed=true;Reviewed.IsChecked=true;dirty=true;ScheduleStats();Next_Click(s,e);}
    private void New_Click(object s,RoutedEventArgs e){if(busy||!CanChange())return;BindProject(new(),null);ShowProject_Click(s,e);}
    private void Open_Click(object s,RoutedEventArgs e)
    {
        if(busy||!CanChange())return;var dlg=new OpenFileDialog{Filter="Lingua projesi|*.linguaproject",Title="Proje aç"};if(dlg.ShowDialog(this)!=true)return;
        try{var p=DataIO.Load<Project>(dlg.FileName);if(p.Version!=1||p.Entries==null||p.Files==null||p.Settings==null||p.Entries.Count>Scanner.EntryLimit)throw new InvalidDataException("Proje biçimi desteklenmiyor.");BindProject(p,dlg.FileName);ShowStudio_Click(s,e);Status("Proje açıldı.");}catch(Exception ex){Fail(ex);}
    }
    private void ReadMetadata(){project.Name=string.IsNullOrWhiteSpace(NameText.Text)?"Türkçe yama":NameText.Text.Trim();project.Author=AuthorText.Text.Trim();}
    private void Save_Click(object s,RoutedEventArgs e)
    {
        if(busy)return;
        ReadMetadata();if(projectPath==null){var dlg=new SaveFileDialog{Filter="Lingua projesi|*.linguaproject",FileName=SafeName(project.Name)+".linguaproject"};if(dlg.ShowDialog(this)!=true)return;projectPath=dlg.FileName;}
        try{DataIO.Save(projectPath,project);dirty=false;Status("Proje kaydedildi: "+projectPath);}catch(Exception ex){Fail(ex);}
    }
    private static string SafeName(string name)=>string.Concat(name.Select(c=>Path.GetInvalidFileNameChars().Contains(c)?'_':c));
    private string? Folder(string title,string? initial=null)
    {var d=new OpenFolderDialog{Title=title,InitialDirectory=Directory.Exists(initial)?initial:null};return d.ShowDialog(this)==true?d.FolderName:null;}
    private async void ChooseFolder_Click(object s,RoutedEventArgs e)
    {if(busy)return;var root=Folder("Oyun klasörünü seç",RootText.Text);if(root==null)return;RootText.Text=root;NameText.Text=new DirectoryInfo(root).Name;Begin();try{EngineDetected.Text="Motor algılanıyor…";var actual=await Task.Run(()=>Engines.Detect(root));EngineDetected.Text="Algılanan motor: "+Engines.Label(actual);Status(EngineDetected.Text);}catch(Exception ex){Status(ex.Message);}finally{End();}}
    private void Demo_Click(object s,RoutedEventArgs e)
    {
        if(busy||!CanChange())return;
        try{var root=Path.Combine(storage,"Demo-"+DateTime.Now.ToString("yyyyMMdd-HHmmssfff"));Directory.CreateDirectory(Path.Combine(root,"localization"));File.WriteAllText(Path.Combine(root,"localization","en.json"),"""
        {
          "menu": {"newGame":"New Game","continue":"Continue","settings":"Settings","exit":"Exit"},
          "dialogue": ["Welcome, {player}!","The moon is rising.","Find %d crystals.","We should go now.\nStay close."],
          "quests": {"title":"A quiet morning","description":"Talk to the keeper."},
          "texture":"ui/menu.png"
        }
        """);File.WriteAllText(Path.Combine(root,"localization","dialog.csv"),"key,en\r\na01,Good morning!\r\na02,\"Wait, {player}!\"\r\na03,Open the gate.\r\n");RootText.Text=root;NameText.Text="Lingua Demo";profile=EngineProfile.Auto;Scan_Click(s,e);}
        catch(Exception ex){Fail(ex);}
    }
    private void Begin(){busy=true;cancel=new();ScanButton.IsEnabled=false;EntriesGrid.IsEnabled=false;TargetText.IsEnabled=false;Reviewed.IsEnabled=false;Mouse.OverrideCursor=Cursors.Wait;}
    private void End(){busy=false;cancel?.Dispose();cancel=null;ScanButton.IsEnabled=true;EntriesGrid.IsEnabled=true;TargetText.IsEnabled=selected!=null;Reviewed.IsEnabled=selected!=null;Mouse.OverrideCursor=null;}
    private void Cancel_Click(object s,RoutedEventArgs e){cancel?.Cancel();Status("İptal isteniyor…");}
    private async void Scan_Click(object s,RoutedEventArgs e)
    {
        if(busy)return;if(!Directory.Exists(RootText.Text)){Status("Önce oyun klasörünü seç.");return;}
        if(dirty&&!Ask("Yeniden tarama mevcut eşleşen çevirileri korur. Devam edilsin mi?"))return;
        string root=RootText.Text,name=NameText.Text,author=AuthorText.Text;var settings=new ScanSettings((TextEncoding)(EncodingBox.SelectedItem??TextEncoding.Auto),PlainBox.IsChecked==true,TechnicalBox.IsChecked==true,ColumnsText.Text,profile,RenPyScriptBox.IsChecked==true);
        var old=project;var oldPath=projectPath;Begin();ScanProgress.Visibility=Visibility.Visible;ScanProgress.IsIndeterminate=true;Status("Motor ve oyun metinleri taranıyor…");
        try
        {
            var progress=new System.Progress<string>(x=>Status("Taranıyor: "+x));
            var report=await Task.Run(()=>Scanner.Scan(root,settings,cancel!.Token,progress));
            report.Project.Name=name;report.Project.Author=author;
            if(old.Root.Equals(root,StringComparison.OrdinalIgnoreCase))
            {
                var existing=old.Entries.ToDictionary(x=>(x.File,x.Key,x.Source));
                foreach(var item in report.Project.Entries)if(existing.TryGetValue((item.File,item.Key,item.Source),out var prev)&&prev.Target.Length>0){item.Target=prev.Target;item.Reviewed=prev.Reviewed;}
            }
            BindProject(report.Project,old.Root.Equals(root,StringComparison.OrdinalIgnoreCase)?oldPath:null);dirty=true;
            EngineDetected.Text="Algılanan / seçilen motor: "+Engines.Label(report.Project.Settings.Engine);
            ReportText.Text=$"{Engines.Label(report.Project.Settings.Engine)} · {report.Project.Entries.Count:N0} metin · {report.Project.Files.Count:N0} dosya\n\nDOSYALAR\n"+string.Join("\n",report.Project.Files.Select(f=>$"{f.Path} · {f.Adapter} · {f.EntryCount}"))+"\n\nATLANAN / UYARILAR\n"+(report.Notes.Count==0?"Yok":string.Join("\n",report.Notes))+"\n\nATLANAN PAKETLER (desteklenmeyen veya metinsiz)\n"+(report.Containers.Count==0?"Yok":string.Join("\n",report.Containers));
            Status($"Tarama tamamlandı: {project.Entries.Count:N0} metin. {report.Containers.Count} paket atlandı.");
            if(project.Entries.Count>0)ShowStudio_Click(s,e);
        }catch(OperationCanceledException){Status("Tarama iptal edildi.");}catch(Exception ex){Fail(ex);}finally{ScanProgress.IsIndeterminate=false;ScanProgress.Visibility=Visibility.Collapsed;End();}
    }
    private void Export_Click(object s,RoutedEventArgs e)
    {
        if(busy||project.Entries.Count==0)return;var d=new SaveFileDialog{Filter="CSV çalışma tablosu|*.csv",FileName=SafeName(project.Name)+".csv"};if(d.ShowDialog(this)!=true)return;
        try{Exchange.Export(project,d.FileName);Status("CSV kaydedildi.");}catch(Exception ex){Fail(ex);}
    }
    private void Import_Click(object s,RoutedEventArgs e)
    {
        if(busy||project.Entries.Count==0)return;var d=new OpenFileDialog{Filter="CSV çalışma tablosu|*.csv"};if(d.ShowDialog(this)!=true)return;
        try{bool overwrite=Ask("Mevcut çevirilerin üzerine yazılsın mı? Hayır: yalnızca boş alanlar doldurulur.");var result=Exchange.Import(project,d.FileName,overwrite);dirty=true;RefreshFilter();ShowSelected();UpdateStats();Status($"{result.Updated} güncellendi · {result.Skipped} atlandı.");}catch(Exception ex){Fail(ex);}
    }
    private bool ConfirmPatchContents(out bool only)
    {
        only=OnlyReviewed.IsChecked==true;
        if(project.Entries.Count==0){Status("Önce bir proje tara.");return false;}
        ReadMetadata();
        var summary=Patcher.Summarize(project,only);
        if(summary.Invalid>0){Status($"{summary.Invalid} çeviride biçim uyarısı var.");StatusFilter.SelectedIndex=4;Show(StudioPage,"Çeviri stüdyosu",StudioNav);MessageBox.Show(this,"Yama oluşturulmadı. Yer tutucu ve biçim uyarılarını düzelt.");return false;}
        if(summary.Changed==0){MessageBox.Show(this,"Yamaya eklenecek farklı çeviri yok. Yalnızca onaylı seçeneğini ve çeviri durumunu kontrol et.");return false;}
        return Ask($"Güncel proje: {project.Name}\n\nYamaya eklenecek: {summary.Changed:N0} metin • {summary.Files:N0} dosya\nEksik: {summary.Missing:N0}\nAynı / zaten mevcut: {summary.Unchanged:N0}\nOnay filtresi nedeniyle dışarıda: {summary.ExcludedUnreviewed:N0}\n\nSeçim: "+(only?"Yalnızca onaylı metinler.":"Onaylı ve biçim kontrolünden geçen onaysız taslaklar.")+"\n\nBu içerikle yeni yama oluşturulsun mu?");
    }
    private async void Build_Click(object s,RoutedEventArgs e)
    {
        if(busy||!ConfirmPatchContents(out bool only))return;
        var d=new SaveFileDialog{Filter="Lingua yama paketi|*.lingua",FileName=SafeName(project.Name)+"-TR.lingua"};if(d.ShowDialog(this)!=true)return;
        Begin();Status("Güncel projeden yama oluşturuluyor…");
        try{var manifest=await Task.Run(()=>Patcher.Build(project,d.FileName,only));lastPackage=d.FileName;PatchReport.Text=$"Yama hazır: {manifest.Name}\n{manifest.Files.Count} dosya · {manifest.Files.Sum(f=>f.Edits.Count)} çeviri\n{lastPackage}";ShowPatch_Click(s,e);Status("Yama oluşturuldu. Oyun dosyalarına dokunulmadı.");}
        catch(Exception ex){Fail(ex);}finally{End();}
    }
    private string? Package()
    {var d=new OpenFileDialog{Filter="Lingua yama paketi|*.lingua",InitialDirectory=lastPackage!=null?Path.GetDirectoryName(lastPackage):null};return d.ShowDialog(this)==true?d.FileName:null;}
    private async void Verify_Click(object s,RoutedEventArgs e)=>await Install(false);
    private async void Install_Click(object s,RoutedEventArgs e)=>await Install(true);
    private async Task Install(bool apply)
    {
        if(busy)return;string? pack=Package();if(pack==null)return;string? root=Folder("Hedef oyun klasörü",project.Root);if(root==null)return;
        Begin();
        try
        {
            var m=await Task.Run(()=>Patcher.Read(pack));var plan=await Task.Run(()=>Patcher.Preview(root,m));
            PatchReport.Text=$"Doğrulandı: {m.Name}\n{plan.Files.Count} dosya · {m.Files.Sum(f=>f.Edits.Count)} metin\n"+string.Join("\n",plan.Files.Select(f=>f.Path));
            if(apply&&Ask($"'{m.Name}' yamasını şu klasöre kur?\n{root}\n\n{plan.Files.Count} dosya değişecek. Özgün dosyalar yedeklenecek.")){var backup=await Task.Run(()=>Patcher.Apply(root,m));PatchReport.Text+="\n\nKuruldu. Yedek: "+backup;Status("Yama kuruldu.");}
            else Status("Ön doğrulama başarılı. Dosyalar değiştirilmedi.");
        }catch(Exception ex){Fail(ex);}finally{End();}
    }
    private async void Restore_Click(object s,RoutedEventArgs e)
    {
        if(busy)return;string? root=Folder("Oyun klasörü",project.Root);if(root==null)return;var d=new OpenFileDialog{Filter="Lingua yedeği|*.linguabackup",InitialDirectory=Path.Combine(root,".lingua-backups")};if(d.ShowDialog(this)!=true)return;
        Begin();try{var m=await Task.Run(()=>Patcher.InspectBackup(d.FileName));if(!Ask($"{m.Name} yamasının {m.Files.Count} dosyası geri yüklensin mi?"))return;await Task.Run(()=>Patcher.Restore(root,d.FileName));Status("Orijinal dosyalar geri yüklendi. Yedek saklandı.");PatchReport.Text="Geri yükleme tamamlandı.";}catch(Exception ex){Fail(ex);}finally{End();}
    }
    private void Memory_Click(object s,RoutedEventArgs e){if(busy)return;int n=Exchange.ApplyMemory(project,Exchange.Memory(project));dirty|=n>0;RefreshFilter();ShowSelected();UpdateStats();Status($"{n} tekrar çevirisi dolduruldu.");}
    private void MemoryExport_Click(object s,RoutedEventArgs e)
    {if(busy)return;var d=new SaveFileDialog{Filter="Çeviri hafızası|*.linguamemory",FileName="turkish.linguamemory"};if(d.ShowDialog(this)==true)try{DataIO.Save(d.FileName,Exchange.Memory(project));Status("Hafıza kaydedildi.");}catch(Exception ex){Fail(ex);}}
    private void MemoryImport_Click(object s,RoutedEventArgs e)
    {if(busy)return;var d=new OpenFileDialog{Filter="Çeviri hafızası|*.linguamemory"};if(d.ShowDialog(this)==true)try{int n=Exchange.ApplyMemory(project,DataIO.Load<Dictionary<string,string>>(d.FileName));dirty|=n>0;RefreshFilter();ShowSelected();UpdateStats();Status($"{n} çeviri aktarıldı.");}catch(Exception ex){Fail(ex);}}
    private OfflineModel Offline=>new(Path.Combine(storage,"offline-models","en-tr"));
    private OfflineTranslator NewOffline()=>new(Path.Combine(AppContext.BaseDirectory,"OfflineEngine"),Offline.ModelPath);
    private void UpdateOfflineStatus()
    {
        if(OfflineStatus==null)return;
        bool runtime=File.Exists(Path.Combine(AppContext.BaseDirectory,"OfflineEngine","python.exe"))&&File.Exists(Path.Combine(AppContext.BaseDirectory,"OfflineEngine","translate_worker.py"));
        OfflineStatus.Text=!runtime?"Çalışma ortamı eksik — tam Windows ZIP paketini çıkar.":Offline.IsReady?"✓ İngilizce–Türkçe modeli hazır":"İlk kullanım — İngilizce–Türkçe modeli kurulmalı";
    }
    private bool OfflineReady()
    {
        UpdateOfflineStatus();
        if(Offline.IsReady&&File.Exists(Path.Combine(AppContext.BaseDirectory,"OfflineEngine","python.exe"))&&File.Exists(Path.Combine(AppContext.BaseDirectory,"OfflineEngine","translate_worker.py")))return true;
        ShowAi_Click(this,new());Status("Önce çevrimdışı çeviri motorunu hazırla.");return false;
    }
    private async void OfflineInstall_Click(object s,RoutedEventArgs e)
    {
        if(busy)return;
        if(Offline.IsReady){UpdateOfflineStatus();Status("Model zaten kurulu.");return;}
        if(!Ask("İngilizce–Türkçe modelini resmi Argos sunucusundan (argos-net.com) bir kez indir ve yerel olarak kur? Metinlerin gönderilmez."))return;
        await SetupOffline(null);
    }
    private async void OfflineImport_Click(object s,RoutedEventArgs e)
    {
        if(busy)return;
        if(Offline.IsReady){Status("Model zaten kurulu.");return;}
        var d=new OpenFileDialog{Filter="Argos çeviri modeli|*.argosmodel",Title="Güvenilen İngilizce–Türkçe modelini seç"};
        if(d.ShowDialog(this)==true)await SetupOffline(d.FileName);
    }
    private async Task SetupOffline(string? package)
    {
        Begin();OfflineProgress.IsIndeterminate=true;
        try
        {
            var progress=new System.Progress<string>(x=>{OfflineReport.Text=x;Status(x);});
            if(package==null)await Offline.DownloadAsync(progress,cancel!.Token);
            else await Task.Run(()=>Offline.InstallPackage(package,cancel!.Token));
            await using var engine=NewOffline();
            var result=await engine.TranslateMany(new[]{"New Game"},cancel!.Token);
            OfflineReport.Text="Model doğrulandı. Örnek: New Game → "+result[0];Status("Çevrimdışı model hazır.");
        }
        catch(OperationCanceledException){Status("Model kurulumu durduruldu.");}
        catch(Exception ex){Fail(ex);}
        finally{OfflineProgress.IsIndeterminate=false;UpdateOfflineStatus();End();}
    }
    private async void OfflineOne_Click(object s,RoutedEventArgs e)
    {
        if(busy||selected==null||!OfflineReady())return;
        var item=selected;if(item.Target.Length>0&&!Ask("Mevcut çeviri makine çevirisi taslağıyla değiştirilsin mi?"))return;
        Begin();OfflineProgress.IsIndeterminate=true;Status("Yerel makine çevirisi…");
        try
        {
            await using var engine=NewOffline();var result=(await engine.TranslateDetailed(new[]{item.Source},cancel!.Token))[0];
            if(string.IsNullOrWhiteSpace(result.Text)||Qa.Check(item.Source,result.Text).Length>0){item.TranslationError=result.Error??"Çeviri biçim kontrolünü geçemedi.";dirty=true;ShowSelected();UpdateStats();Status(item.TranslationError);return;}
            item.Target=result.Text;item.TranslationError="";item.Reviewed=false;dirty=true;ShowSelected();UpdateStats();Status(result.AlreadyTurkish?"Kaynak metin Türkçe görünüyor; değişmeden korundu.":"Taslak hazır. Türkçe karşılığı ve bağlamı kontrol et.");
        }
        catch(OperationCanceledException){Status("Çeviri iptal edildi.");}
        catch(Exception ex){Fail(ex);}
        finally{OfflineProgress.IsIndeterminate=false;End();}
    }
    private async void OfflineBatch_Click(object s,RoutedEventArgs e)
    {
        if(busy||!OfflineReady())return;
        var items=project.Entries.Where(x=>string.IsNullOrEmpty(x.Target)).ToList();
        if(items.Count==0){Status("Eksik çeviri yok.");return;}
        if(!Ask($"{items.Count:N0} eksik metin İngilizce–Türkçe motoruyla çevrilsin mi? Mevcut çeviriler korunacak. Sonuçlar onaysız taslaktır."))return;
        Begin();OfflineProgress.Value=0;int done=0,skipped=0,kept=0;
        var clock=Stopwatch.StartNew();long lastStats=0;var failures=new Dictionary<string,int>();
        void Report(string phase)
        {
            string line=$"{done+skipped:N0}/{items.Count:N0} • {done:N0} hazır ({kept:N0} zaten Türkçe) • {skipped:N0} atlandı";
            OfflineReport.Text=line+" • "+phase;Status(OfflineReport.Text);
            OfflineProgress.Value=100.0*(done+skipped)/items.Count;
            if(clock.ElapsedMilliseconds-lastStats>=750){UpdateStats();lastStats=clock.ElapsedMilliseconds;}
        }
        Report("Yerel motor başlatılıyor…");
        try
        {
            await using var engine=NewOffline();
            // Only reuse explicitly reviewed translations across runs. Fresh valid drafts
            // can be reused for duplicate source strings within this batch.
            var memory=project.Entries.Where(x=>x.Reviewed&&x.Target.Length>0&&x.Issues.Length==0)
                .GroupBy(x=>x.Source,StringComparer.Ordinal).Where(g=>g.Select(x=>x.Target).Distinct().Count()==1)
                .ToDictionary(g=>g.Key,g=>new OfflineOutcome(g.First().Target),StringComparer.Ordinal);
            foreach(var chunk in items.Chunk(12))
            {
                cancel!.Token.ThrowIfCancellationRequested();
                foreach(var item in chunk)if(SourceLanguage.LooksTurkish(item.Source))memory[item.Source]=new(item.Source,AlreadyTurkish:true);
                var missing=chunk.Select(x=>x.Source).Distinct().Where(x=>!memory.ContainsKey(x)).ToArray();
                Report("Çevriliyor… "+chunk[0].File);
                if(missing.Length>0)
                {
                    var values=await engine.TranslateDetailed(missing,cancel.Token);
                    for(int i=0;i<missing.Length;i++)memory[missing[i]]=values[i];
                }
                foreach(var item in chunk)
                {
                    if(memory.TryGetValue(item.Source,out var value)&&!string.IsNullOrWhiteSpace(value.Text)&&Qa.Check(item.Source,value.Text).Length==0)
                    {
                        item.Target=value.Text;item.TranslationError="";item.Reviewed=false;done++;if(value.AlreadyTurkish)kept++;dirty=true;
                    }
                    else
                    {
                        string reason=value?.Error??"Biçim kontrolü başarısız veya model boş yanıt verdi.";
                        item.TranslationError=reason;failures[reason]=failures.GetValueOrDefault(reason)+1;skipped++;dirty=true;
                    }
                }
                Report("İlerliyor");
                // Yield to WPF even when a chunk consists only of memory hits.
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
            }
            Report("Tamamlandı. Ctrl+S ile kaydet.");
            if(failures.Count>0)OfflineReport.Text+="\n"+string.Join("\n",failures.OrderByDescending(p=>p.Value).Take(5).Select(p=>$"{p.Value:N0} · {p.Key}"))+"\nAtlanan satırları Çeviri stüdyosu > Atlandı filtresinde bulabilirsin.";
        }
        catch(OperationCanceledException){OfflineReport.Text=$"Durduruldu. {done:N0} taslak projede kaldı; Ctrl+S ile kaydet.";Status(OfflineReport.Text);}
        catch(Exception ex){OfflineReport.Text=$"İşlem durdu. {done:N0} taslak korundu. {ex.Message}";Fail(ex);}
        finally{ShowSelected();UpdateStats();RefreshFilter();End();}
    }
    private bool WantAi(){if(AllowAi.IsChecked!=true){ShowAi_Click(this,new());Status("Önce yerel Ollama iznini aç.");return false;}translator.Model=ModelBox.Text;return true;}
    private async void Models_Click(object s,RoutedEventArgs e)
    {if(busy||!WantAi())return;Begin();try{var models=await translator.Models(cancel!.Token);ModelBox.ItemsSource=models;if(models.Length>0)ModelBox.SelectedIndex=0;AiReport.Text=$"{models.Length} yerel model bulundu.";}catch(Exception ex){Fail(ex);}finally{End();}}
    private async void TranslateOne_Click(object s,RoutedEventArgs e)
    {if(busy||selected==null||!WantAi())return;var item=selected;if(item.Target.Length>0&&!Ask("Mevcut çeviri yerel model taslağıyla değiştirilsin mi?"))return;Begin();try{item.Target=await translator.Translate(item.Source,cancel!.Token);dirty=true;ShowSelected();UpdateStats();Status("Taslak hazır. Çeviriyi kontrol et.");}catch(OperationCanceledException){Status("Çeviri iptal edildi.");}catch(Exception ex){Fail(ex);}finally{End();}}
    private async void TranslateBatch_Click(object s,RoutedEventArgs e)
    {
        if(busy||!WantAi())return;var items=project.Entries.Where(x=>x.Target.Length==0).ToList();if(items.Count==0){Status("Eksik çeviri yok.");return;}
        if(!Ask($"{items.Count} metin sırayla yerel Ollama modeline gönderilsin mi? İstediğin zaman durdurabilirsin."))return;
        Begin();int done=0;try{var memory=Exchange.Memory(project);foreach(var item in items){cancel!.Token.ThrowIfCancellationRequested();if(memory.TryGetValue(item.Source,out var t))item.Target=t;else{item.Target=await translator.Translate(item.Source,cancel.Token);if(item.Issues.Length==0&&item.Target.Length>0)memory[item.Source]=item.Target;}done++;dirty=true;AiReport.Text=$"{done:N0}/{items.Count:N0} taslak • {item.File}";Status(AiReport.Text);if(done%20==0)UpdateStats();}}catch(OperationCanceledException){Status($"Durduruldu: {done} taslak saklandı.");}catch(Exception ex){Fail(ex);}finally{ShowSelected();UpdateStats();RefreshFilter();End();}
    }
    private string? InstallerTemplate()
    {
        var runner=Path.Combine(AppContext.BaseDirectory,"PatchRunner","LinguaPatchRunner.exe");
        if(File.Exists(runner))return runner;
        MessageBox.Show(this,"Yama EXE şablonu bulunamadı. Tam Windows ZIP paketini çıkar.");return null;
    }
    private async void MakeInstaller_Click(object s,RoutedEventArgs e)
    {
        if(busy||!ConfirmPatchContents(out bool only))return;
        var runner=InstallerTemplate();if(runner==null)return;
        var d=new SaveFileDialog{Filter="Windows yama kurucu|*.exe",FileName=SafeName(project.Name)+"-TR-Setup.exe"};if(d.ShowDialog(this)!=true)return;
        Begin();Status("Güncel projeden yeni yama EXE'si oluşturuluyor…");
        try
        {
            // Do not reuse lastPackage: it may represent only one earlier translation.
            var manifest=await Task.Run(()=>SelfExtracting.BuildFromProject(runner,project,d.FileName,only));
            PatchReport.Text=$"Kurulum EXE'si hazır: {manifest.Name}\n{manifest.Files.Count:N0} dosya · {manifest.Files.Sum(f=>f.Edits.Count):N0} metin\n{d.FileName}\nİmzasız programlarda Windows SmartScreen uyarısı görülebilir.";
            ShowPatch_Click(s,e);Status("Güncel proje ile yama EXE'si hazır.");
        }catch(Exception ex){Fail(ex);}finally{End();}
    }
    private async void MakeExistingInstaller_Click(object s,RoutedEventArgs e)
    {
        if(busy)return;string? pack=Package();if(pack==null)return;
        var runner=InstallerTemplate();if(runner==null)return;
        try
        {
            var m=Patcher.Read(pack);
            if(!Ask($"Seçilen mevcut paket: {m.Name}\n{m.Files.Count:N0} dosya · {m.Files.Sum(f=>f.Edits.Count):N0} metin\nBu paket güncel projeyi otomatik kullanmaz. Devam edilsin mi?"))return;
            var d=new SaveFileDialog{Filter="Windows yama kurucu|*.exe",FileName=SafeName(Path.GetFileNameWithoutExtension(pack))+"-Setup.exe"};if(d.ShowDialog(this)!=true)return;
            Begin();try{await Task.Run(()=>SelfExtracting.Build(runner,pack,d.FileName));PatchReport.Text=$"Kurulum EXE'si: {d.FileName}\n{m.Files.Count:N0} dosya · {m.Files.Sum(f=>f.Edits.Count):N0} metin";ShowPatch_Click(s,e);Status("Seçili paketten EXE hazır.");}finally{End();}
        }catch(Exception ex){Fail(ex);}
    }
    private void Window_Closing(object? s,CancelEventArgs e){if(busy){e.Cancel=true;cancel?.Cancel();Status("Önce çalışan işlem bitmeli.");return;}if(!CanChange())e.Cancel=true;}
}
