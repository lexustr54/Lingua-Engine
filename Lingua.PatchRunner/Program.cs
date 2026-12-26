using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.IO;
using Microsoft.Win32;
using Lingua.Core;
namespace Lingua.PatchRunner;
internal static class Program
{
    [STAThread]
    private static void Main()
    {
        var app=new Application();string? temp=null;
        try
        {
            byte[] payload;using(var file=File.OpenRead(Environment.ProcessPath??throw new IOException("Kurucu yolu bulunamadı.")))payload=SelfExtracting.Extract(file);
            temp=Path.Combine(Path.GetTempPath(),"lingua-"+Guid.NewGuid().ToString("N")+".lingua");using(var f=new FileStream(temp,FileMode.CreateNew))f.Write(payload);
            var m=Patcher.Read(temp);
            if(Environment.GetCommandLineArgs().Contains("--validate-only",StringComparer.Ordinal)) { Environment.ExitCode=0;return; }
            app.Run(new Installer(m));
        }catch(Exception ex){if(Environment.GetCommandLineArgs().Contains("--validate-only",StringComparer.Ordinal))Environment.ExitCode=1;else MessageBox.Show(ex.Message,"Lingua • Yama kurucu",MessageBoxButton.OK,MessageBoxImage.Error);}
        finally{if(temp!=null)try{File.Delete(temp);}catch{}}
    }
}
internal sealed class Installer:Window
{
    private readonly PatchManifest manifest;
    private readonly TextBox folder,log;private readonly Button install,verify,choose,restore;private bool busy;
    private static readonly SolidColorBrush Bg=new(Color.FromRgb(15,22,29)),Panel=new(Color.FromRgb(26,36,47)),Fg=new(Color.FromRgb(231,240,244)),Accent=new(Color.FromRgb(105,218,192));
    public Installer(PatchManifest m)
    {
        manifest=m;Title="Lingua • Türkçe yama";Width=640;Height=510;MinWidth=550;MinHeight=440;WindowStartupLocation=WindowStartupLocation.CenterScreen;Background=Bg;Foreground=Fg;FontFamily=new FontFamily("Segoe UI");FontSize=14;
        Icon=new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/assets/lingua.ico"));
        var grid=new Grid{Margin=new Thickness(26)};foreach(var size in new[]{GridLength.Auto,GridLength.Auto,GridLength.Auto,new GridLength(1,GridUnitType.Star),GridLength.Auto})grid.RowDefinitions.Add(new(){Height=size});
        var header=new StackPanel{Margin=new Thickness(0,0,0,22)};header.Children.Add(new TextBlock{Text="LINGUA  /  YAMA KURULUMU",Foreground=Accent,FontSize=12,FontWeight=FontWeights.SemiBold});header.Children.Add(new TextBlock{Text=m.Name,FontSize=26,FontWeight=FontWeights.Bold,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,7,0,0)});header.Children.Add(new TextBlock{Text=$"{m.Author}    •    {m.Files.Count} dosya    •    {m.Files.Sum(x=>x.Edits.Count)} metin",Foreground=Brushes.LightGray,Margin=new Thickness(0,5,0,0)});grid.Children.Add(header);
        var line=new DockPanel{Margin=new Thickness(0,0,0,13)};choose=Button("Oyun klasörü seç",false);DockPanel.SetDock(choose,Dock.Right);choose.Margin=new Thickness(8,0,0,0);choose.Click+=(_,_)=>{var d=new OpenFolderDialog{Title="Hedef oyun klasörü"};if(d.ShowDialog(this)==true){folder.Text=d.FolderName;log.Text="Kurulumdan önce doğrula.";}};line.Children.Add(choose);
        folder=new TextBox{IsReadOnly=true,Background=Panel,Foreground=Fg,Padding=new Thickness(10),VerticalContentAlignment=VerticalAlignment.Center};line.Children.Add(folder);Grid.SetRow(line,1);grid.Children.Add(line);
        var note=new TextBlock{Text="Oyun kapalıyken kurulum yap. Orijinal dosyalar yedeklenir; uyumsuz sürümde değişiklik yapılmaz.",TextWrapping=TextWrapping.Wrap,Foreground=Brushes.LightGray,Margin=new Thickness(0,0,0,10)};Grid.SetRow(note,2);grid.Children.Add(note);
        log=new TextBox{IsReadOnly=true,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Background=Panel,Foreground=Fg,Padding=new Thickness(11),Text="Oyun klasörünü seçerek başla."};Grid.SetRow(log,3);grid.Children.Add(log);
        var buttons=new WrapPanel{Margin=new Thickness(0,15,0,0)};verify=Button("Doğrula",false);install=Button("Türkçe yamayı kur",true);restore=Button("Geri yükle",false);verify.Click+=async(_,_)=>await Run(false);install.Click+=async(_,_)=>await Run(true);restore.Click+=async(_,_)=>await Restore();buttons.Children.Add(verify);buttons.Children.Add(install);buttons.Children.Add(restore);Grid.SetRow(buttons,4);grid.Children.Add(buttons);Content=grid;
        Closing+=(_,e)=>{if(busy)e.Cancel=true;};
    }
    private Button Button(string label,bool primary)=>new(){Content=label,Padding=new Thickness(14,9,14,9),Margin=new Thickness(0,0,8,0),Background=primary?Accent:Panel,Foreground=primary?Bg:Fg,BorderBrush=primary?Accent:new SolidColorBrush(Color.FromRgb(55,72,82)),FontWeight=FontWeights.SemiBold};
    private void Busy(bool value){busy=value;foreach(var b in new[]{install,verify,choose,restore})b.IsEnabled=!value;}
    private async Task Run(bool apply)
    {
        if(!Directory.Exists(folder.Text)){log.Text="Geçerli bir oyun klasörü seç.";return;}
        var root=folder.Text;Busy(true);
        try{var plan=await Task.Run(()=>Patcher.Preview(root,manifest));log.Text="✓ Oyun sürümü doğrulandı.\n"+string.Join("\n",plan.Files.Select(f=>f.Path));if(apply&&MessageBox.Show(this,$"{plan.Files.Count} dosya değişecek. Yama kurulsun mu?","Onay",MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes){var backup=await Task.Run(()=>Patcher.Apply(root,manifest));log.Text="✓ Yama kuruldu.\nYedek: "+backup;}}
        catch(Exception e){log.Text="İşlem durduruldu.\n"+e.Message; }finally{Busy(false);}
    }
    private async Task Restore()
    {
        if(!Directory.Exists(folder.Text)){log.Text="Oyun klasörü seç.";return;}
        var root=folder.Text;var backup=Path.Combine(root,".lingua-backups",manifest.Id+".linguabackup");
        if(!File.Exists(backup)){log.Text="Bu yamaya ait yedek bulunamadı.";return;}
        if(MessageBox.Show(this,"Orijinal oyun metinlerini geri yükle?","Onay",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
        Busy(true);try{await Task.Run(()=>Patcher.Restore(root,backup));log.Text="✓ Orijinal dosyalar geri yüklendi.";}catch(Exception e){log.Text=e.Message;}finally{Busy(false);}
    }
}
