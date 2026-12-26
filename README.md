# Lingua Engine — Türkçe Yama Stüdyosu (v0.2.0)

Windows 10/11 için yerel, C# / .NET 10 / WPF tabanlı oyun yerelleştirme uygulaması. Üyelik, API anahtarı ve internet zorunlu değildir. Bu bir ilk geliştirici önizlemesidir; tüm oyun motorlarının paket biçimlerini açan evrensel bir unpacker değildir.

## Kur ve çalıştır
1. **Windows test ZIP:** Tüm dosyaları aynı klasöre çıkar ve Lingua.exe dosyasını aç. Python veya .NET kurman gerekmez. Kaynaktan derlemek istersen Windows x64 üzerinde [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) ve Python 3.12 x64 kurulu olmalı.
2. Yalnızca kaynak paketinde `BUILD_WINDOWS.bat` çalıştır. Önce çekirdek testleri, sonra self-contained stüdyo ve tek dosyalı yama kurucu derlenir. Kurucu şablonu eklenmiş örnek yama ile çalıştırılarak smoke test edilir.
3. `CALISTIR.bat` veya `portable/Lingua.exe` dosyasını aç. Derlenmiş uygulamayı kullanmak için SDK gerekmez.
4. Dilersen Inno Setup ile `Lingua.iss` derleyerek stüdyoya kurulum paketi oluştur.

## Çevrimdışı otomatik çeviri (yeni)
- Çeviri yardımı bölümünden **Modeli indir ve kur**: Argos İngilizce → Türkçe 1.5 modeli bir defa resmi sunucudan indirilir. Alternatif olarak güvenilen .argosmodel dosyası içe aktarılabilir. Model ağırlıkları ZIP içine dahil değildir.
- CTranslate2 ve SentencePiece yerel CPU üzerinde çalışır; Ollama, LLM, API anahtarı veya abonelik gerekmez. Bu klasik makine çevirisidir (öğrenilmiş sinir ağı kullanır); desteklenen çeviri yönü EN → TR.
- Seçili metni veya tüm eksikleri çevir. Mevcut çeviriler korunur, taslaklar onaysız kalır ve Ctrl+S ile kaydedilir. Durdurulabilir; biçim denetiminden geçmeyen satırlar atlanır. Çok uzun metinleri daha kısa parçalara bölmek gerekebilir.
- Yer tutucular ve satır sonları korunur. Oyuna özgü bağlam, terimler ve dilbilgisi insan kontrolü gerektirir.
- [Argos model kaynağı](https://www.argosopentech.com/), [CTranslate2](https://github.com/OpenNMT/CTranslate2), [SentencePiece](https://github.com/google/sentencepiece); taşınabilir çalışma ortamının lisansları kendi dosyalarıyla birlikte gelir.

## Çalışma akışı
- **Proje ve tarama:** Önce oyun klasörünü seç. Demo oyunu seçeneği izole örnek oluşturur. Tarama yalnızca okur; teknik alan filtreleri ve kodlama seçilebilir.
- **Çeviri stüdyosu:** Kaynak ve Türkçe metni yan yana gör; dosya, durum veya metinle filtrele. Çeviriyi onayla, CSV dışarı/içeri aktar, projeni kaydet.
- **Çeviri yardımı:** Benzer değil, birebir eşleşen güvenilir çevirileri hafızadan doldur. Ollama seçeneği tamamen isteğe bağlıdır; yalnızca 127.0.0.1:11434'e bağlanır. Ollama çalıştır, mevcut modelleri seç; taslakları kontrol et.
- **Yama merkezi:** Şema, benzersiz dosya yolları, orijinal SHA-256, hedef SHA-256 ve çeviri değişikliklerini içeren sıkıştırılmış `.lingua` oluştur. Yama kaynak oyun dosyalarını **içermez**.
- Göndermek istediğin yamayı bağımsız EXE olarak oluştur (derlenmiş PatchRunner şablonu gerekli). Kurucu dosyayı kendi içinde taşır. İmzasız EXE'lerde SmartScreen uyarısı görülebilir; yayın öncesi kendi test bilgisayarında test et.
- Yama kurmadan önce oyunu kapat ve doğru sürümü seç. Ön doğrulama tüm dosyalar için başarılı olmadan değiştirme yapılmaz. Orijinal veri `.lingua-backups` içinde tutulur. Geri yükleme sırasında değişen dosyalar korunur.

## Desteklenen biçimler
| Biçim | v0.2.0 |
|---|---|
| JSON | Değer dizgeleri, biçimi ve anahtarları koruyan aralık-temelli düzenleme |
| RPG Maker MV/MZ | Açık data JSON; bilinen diyalog/karakter/veritabanı alanları, seçenekler |
| CSV/TSV | Kaynak sütunları ayarlanabilir; virgül/noktalı virgül/tab, tırnak ve satır sonları |
| INI/CFG/properties/lang | Basit tek satırlı değerler |
| XML/RESX | Sadece basit yaprak eleman metni; DTD devre dışı |
| PO | Tekil msgid/msgstr, çok satırlı JSON uyumlu dizgeler; çoğul çeviriler atlanır |
| Ren'Py | Mevcut `translate ... strings:` bloklarındaki old/new çiftleri; genel senaryo otomatik değiştirilmez |
| TXT | İsteğe bağlı satır-temelli çeviri |
| Unity/Unreal/Godot/diğer motorlar | Açık metin formatları desteklenir. .pak/.utoc/.ucas/.locres/.assets/.bundle/.pck/.rpa gibi ikili paketler yalnızca tespit edilir; şifreli veya paketlenmiş dosyalar otomatik olarak çıkarılmaz. |

## Güvenli tasarım ve sınırlar
- SHA-256 orijinal sürüm eşleşmesi zorunlu; yalnızca tanınan metin uzantıları ve doğrulanmış göreli yollar.
- Sembolik bağlantı/junction ve yol geçişi engellenir. Dosyaları önce hazırlar, sonra değiştirir; hata durumunda geri almaya çalışır. Elektrik kesintisi veya eşzamanlı başka uygulama değişikliklerine karşı tam ACID garantisi yoktur; bağımsız yedek kalır.
- Biçim yer tutucuları (`{player}`, `%d`, etiketler, kaçış dizileri) ve satır sayısı denetlenir. Dilbilgisi, metin genişliği, font atlası ve oyun içi render ayrı manuel QA gerektirir.
- UTF-8/UTF-8 BOM, UTF-16 LE ve açıkça seçilen Windows-1254/1252. Türkçe karakteri kodlayamayan eski formatlar hata verir; sessizce karakter kaybetmez.
- 16 MB dosya, 250.000 metin, 256 MB işlem verisi sınırları. Çok büyük arşivler için adaptör geliştirilmelidir.
- Oyun kurulum kaynaklarına yalnızca kullanıcı tarafından seçilen ve doğrulanan yama kurulumu sırasında yazılır. Çeviri projesi kaynak metin içerir; herkese dağıtmadan önce hakları kontrol et. Yama dosyasını yalnızca dağıtım hakkına sahip olduğun çeviriler için kullan.
- CSV içe aktarında kaynak ve anahtar eşleşmesi zorunludur. Elektronik tabloya aktarırken metinlerin formül olarak çalışmamasını sağlamak üzere sütunları metin biçiminde içe aktar.
- Yeni oyun formatları için `ITextAdapter` yazılabilir; bu sürüm güvenilmeyen dış DLL eklentilerini otomatik yüklemez.

## Testler
`dotnet run --project Lingua.Tests/Lingua.Tests.csproj -c Release`
Testler özgün geçici fikstürler kullanır, Windows oyun klasörlerine dokunmaz. Gerçek oyun üzerinde deneme kullanıcıya aittir.
