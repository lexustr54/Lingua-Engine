# Lingua Engine — Türkçe Yama Stüdyosu (v0.3.2)

Windows 10/11 için yerel, C# / .NET 10 / WPF tabanlı oyun yerelleştirme uygulaması. Üyelik, API anahtarı ve internet zorunlu değildir. Bu bir motor başına adaptör kullanan geliştirici önizlemesidir; tüm oyun motorlarının şifreli/özel paket biçimlerini açan evrensel bir unpacker değildir.

## Kur ve çalıştır
1. **Windows test ZIP:** Tüm dosyaları aynı klasöre çıkar ve Lingua.exe dosyasını aç. Python veya .NET kurman gerekmez. Kaynaktan derlemek istersen Windows x64 üzerinde [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) ve Python 3.12 x64 kurulu olmalı.
2. Yalnızca kaynak paketinde `BUILD_WINDOWS.bat` çalıştır. Önce çekirdek testleri, sonra self-contained stüdyo ve tek dosyalı yama kurucu derlenir. Kurucu şablonu eklenmiş örnek yama ile çalıştırılarak smoke test edilir.
3. `CALISTIR.bat` veya `portable/Lingua.exe` dosyasını aç. Derlenmiş uygulamayı kullanmak için SDK gerekmez.
4. Dilersen Inno Setup ile `Lingua.iss` derleyerek stüdyoya kurulum paketi oluştur.

## 0.3.2 motor çalışma alanları
- Sol menüde otomatik algılama ve Unity, Unreal, Ren’Py, RPG Maker, Godot ve genel metin profilleri. Motor tespiti dosya/klasör işaretlerine dayanır; yanlışsa manuel seç.
- Unity FS ve serialized .assets: AssetsTools.NET 3.0.4, tanınan yerelleştirme TextAsset'leri (JSON/CSV/XML/PO/TXT gibi) ve şeması birebir doğrulanabilen I2 LanguageSource tabloları. I2 mevcut İngilizce dil yuvası Türkçe ile değiştirilir, diğer diller korunur. Font atlası otomatik değiştirilmez. IL2CPP özel MonoBehaviour şemaları, Addressables hash/katalog güncellemeleri ve özel ikili formatlar desteklenmez.
- Unreal: standart **açılmış** .locres v0–v3 düzenleme; namespace, anahtar ve kaynak hash korunur. .pak/.utoc/.ucas açma/şifre çözme yok.
- Ren’Py: mevcut çeviri string blokları; isteğe bağlı deneysel açık label diyalogları. .rpa/.rpyc decompile edilmez. RPG Maker açık MV/MZ JSON ve Godot açık CSV/PO sürer.
- Managed ve motor SDK belgeleri, loglar ve belirgin diğer dil klasörleri atlanır. Bir oyun farklı adlandırma kullanıyorsa teknik alan seçeneğini sadece kontrollü olarak aç.
- Test ZIP içinde `examples/EngineFixtures` bağımsız sentetik dosyalar: UnityTest, UnrealTest, RenPyTest. Her birini ayrı klasör olarak seç. Uygulama oyun çalıştırmaz; gerçek oyun sürümü ve oyun içi font/Türkçe görüntü testi ayrıca gerekli.
- Unity serialized .assets dosyaları disk üzerinden 16 GiB sınırına kadar okunur/yazılır (Unity biçiminin kendi sınırları geçerlidir); UnityFS için 1280 MiB sıkıştırılmış ve 3 GiB açılmış sınır; yama/geri yükleme toplam 64 GiB. Temp diskte orijinal ve çıktı kopyalarına, oyun diskinde yedek ve kurulum kopyasına yetecek alan bırak. İşlem belleği ve disk alanı gerekir. Orijinal dosyaları ve oyun kayıtlarını ayrıca yedekle.

## Çevrimdışı otomatik çeviri
- Çeviri yardımı bölümünden **Modeli indir ve kur**: Argos İngilizce → Türkçe 1.5 modeli bir defa resmi sunucudan indirilir. Alternatif olarak güvenilen .argosmodel dosyası içe aktarılabilir. Model ağırlıkları ZIP içine dahil değildir.
- CTranslate2 ve SentencePiece yerel CPU üzerinde çalışır; Ollama, LLM, API anahtarı veya abonelik gerekmez. Bu klasik makine çevirisidir (öğrenilmiş sinir ağı kullanır); desteklenen çeviri yönü EN → TR.
- Seçili metni veya tüm eksikleri çevir. Mevcut çeviriler korunur, taslaklar onaysız kalır ve Ctrl+S ile kaydedilir. Durdurulabilir. Her satır ayrı doğrulanır; kalite/biçim sorunları yeniden denenir ve Atlandı filtresinde nedenleri görünür. Daha önce Türkçeye çevrilmiş olduğu güçlü biçimde anlaşılan kaynaklar korunur (dil tespiti sezgiseldir). Çok uzun metinleri daha kısa parçalara bölmek gerekebilir.
- Yer tutucular ve satır sonları korunur. Oyuna özgü bağlam, terimler ve dilbilgisi insan kontrolü gerektirir.
- [Argos model kaynağı](https://www.argosopentech.com/), [CTranslate2](https://github.com/OpenNMT/CTranslate2), [SentencePiece](https://github.com/google/sentencepiece); taşınabilir çalışma ortamının lisansları kendi dosyalarıyla birlikte gelir.

## Çeviri kalitesi ve gerçek oyun testi

> **Önemli:** Otomatik çeviri kapsamı, çeviri doğruluğu ile aynı şey değildir.

- Kullanıcı tarafından gerçekleştirilen gerçek bir Ren’Py oyun testinde 40 dosyada 5.506 metin bulundu. Toplu çeviri yaklaşık **%98 tamamlanma** gösterdi; bu çalıştırmada 91 metin atlandı. Oluşturulan Türkçe yama oyun içinde başarıyla çalıştı.
- Çevrimdışı İngilizce → Türkçe motoru tek tek cümleleri çevirir; karakter ilişkileri, önceki ve sonraki diyaloglar, deyimler, mecazi anlatımlar ve anlatım bağlamını her zaman anlayamaz. Bu nedenle bazı cümleler garip, karışık veya anlamca hatalı olabilir.
- Yüksek kapsama rağmen profesyonel düzeyde çeviri veya her oyun için %100 sonuç garanti edilmez. Yayımlamadan önce taslakları kontrol et; atlananları yeniden dene ve oyunda test et.
- Bu sürümde biçim etiketlerini koruma, satır bazında yeniden deneme ve güncel projeden EXE oluşturma iyileştirildi.

**English — Translation quality:** In a user-tested Ren’Py game, Lingua detected 5,506 text entries across 40 files; batch translation reached approximately 98% completion, with 91 entries skipped in that run. The generated Turkish patch worked in-game. This is translation coverage, not an accuracy score. The offline English-to-Turkish engine does not reliably understand narrative context, idioms or surrounding dialogue, so some translations may be awkward, confusing or incorrect. Human review is recommended. Results vary by game and format.

## Çalışma akışı
- **Proje ve tarama:** Önce oyun klasörünü seç. Demo oyunu seçeneği izole örnek oluşturur. Tarama yalnızca okur; teknik alan filtreleri ve kodlama seçilebilir.
- **Çeviri stüdyosu:** Kaynak ve Türkçe metni yan yana gör; dosya, durum veya metinle filtrele. Çeviriyi onayla, CSV dışarı/içeri aktar, projeni kaydet.
- **Çeviri yardımı:** Benzer değil, birebir eşleşen güvenilir çevirileri hafızadan doldur. Ollama seçeneği tamamen isteğe bağlıdır; yalnızca 127.0.0.1:11434'e bağlanır. Ollama çalıştır, mevcut modelleri seç; taslakları kontrol et.
- **Yama merkezi:** Şema, benzersiz dosya yolları, orijinal SHA-256, hedef SHA-256 ve çeviri değişikliklerini içeren sıkıştırılmış `.lingua` oluştur. Yama kaynak oyun dosyalarını **içermez**.
- **Güncel projeden EXE oluştur:** Son kaydedilen eski paketi kullanmaz; güncel çevirilerden yeni paket oluşturur. Onay penceresinde değişen metin, dosya, eksik ve filtre nedeniyle dışlanan metin sayılarını kontrol et. Yalnızca onaylı çeviriler seçiliyse taslaklar dahil edilmez. Mevcut bir .lingua paketini EXE yapmak için ayrı düğmeyi kullan (derlenmiş PatchRunner şablonu gerekli). Kurucu dosyayı kendi içinde taşır. İmzasız EXE'lerde SmartScreen uyarısı görülebilir; yayın öncesi kendi test bilgisayarında test et.
- Yama kurmadan önce oyunu kapat ve doğru sürümü seç. Ön doğrulama tüm dosyalar için başarılı olmadan değiştirme yapılmaz. Orijinal veri `.lingua-backups` içinde tutulur. Geri yükleme sırasında değişen dosyalar korunur.

## Desteklenen biçimler
| Biçim | v0.3.2 |
|---|---|
| JSON | Değer dizgeleri, biçimi ve anahtarları koruyan aralık-temelli düzenleme |
| RPG Maker MV/MZ | Açık data JSON; bilinen diyalog/karakter/veritabanı alanları, seçenekler |
| CSV/TSV | Kaynak sütunları ayarlanabilir; virgül/noktalı virgül/tab, tırnak ve satır sonları |
| INI/CFG/properties/lang | Basit tek satırlı değerler |
| XML/RESX | Sadece basit yaprak eleman metni; DTD devre dışı |
| PO | Tekil msgid/msgstr, çok satırlı JSON uyumlu dizgeler; çoğul çeviriler atlanır |
| Ren'Py | Mevcut `translate ... strings:` bloklarındaki old/new çiftleri; genel senaryo otomatik değiştirilmez |
| TXT | İsteğe bağlı satır-temelli çeviri |
| Unity/Unreal/Godot/diğer motorlar | UnityFS/TextAsset ve doğrulanan I2; açık Unreal .locres v0–3; .pak/.utoc/.ucas/.pck/.rpa yalnızca tespit edilir. |

## Güvenli tasarım ve sınırlar
- SHA-256 orijinal sürüm eşleşmesi zorunlu; yalnızca tanınan metin uzantıları ve doğrulanmış göreli yollar.
- Sembolik bağlantı/junction ve yol geçişi engellenir. Dosyaları önce hazırlar, sonra değiştirir; hata durumunda geri almaya çalışır. Elektrik kesintisi veya eşzamanlı başka uygulama değişikliklerine karşı tam ACID garantisi yoktur; bağımsız yedek kalır.
- Biçim yer tutucuları (`{player}`, `%d`, etiketler, kaçış dizileri) ve satır sayısı denetlenir. Dilbilgisi, metin genişliği, font atlası ve oyun içi render ayrı manuel QA gerektirir.
- UTF-8/UTF-8 BOM, UTF-16 LE ve açıkça seçilen Windows-1254/1252. Türkçe karakteri kodlayamayan eski formatlar hata verir; sessizce karakter kaybetmez.
- 16 MiB açık metin, 64 MiB LocRes, 16 GiB serialized Unity dosyası (UnityFS 1280 MiB), 250.000 metin ve 64 GiB toplam yama verisi sınırları. Çok büyük arşivler için adaptör geliştirilmelidir.
- Oyun kurulum kaynaklarına yalnızca kullanıcı tarafından seçilen ve doğrulanan yama kurulumu sırasında yazılır. Çeviri projesi kaynak metin içerir; herkese dağıtmadan önce hakları kontrol et. Yama dosyasını yalnızca dağıtım hakkına sahip olduğun çeviriler için kullan.
- CSV içe aktarında kaynak ve anahtar eşleşmesi zorunludur. Elektronik tabloya aktarırken metinlerin formül olarak çalışmamasını sağlamak üzere sütunları metin biçiminde içe aktar.
- Yeni oyun formatları için `ITextAdapter` yazılabilir; bu sürüm güvenilmeyen dış DLL eklentilerini otomatik yüklemez.

## Testler
`dotnet run --project Lingua.Tests/Lingua.Tests.csproj -c Release`
Testler özgün geçici fikstürler kullanır, Windows oyun klasörlerine dokunmaz. Gerçek oyun üzerinde deneme kullanıcıya aittir.
