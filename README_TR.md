# t'Custos

**Windows 11 için Swift kod analizi ve kalite çalışma alanı — Önizleme 0.1.1**

t'Custos, Swift kaynak kodlarını yerel bilgisayarınızda incelemek, kod kalitesi bulgularını görmek, Swift Package testlerini çalıştırmak ve analiz raporları üretmek için tasarlanmış bir Windows masaüstü uygulamasıdır.

## Proje ekleme

Ana ekrandaki **Proje ekle** alanından şu yöntemlerden birini kullanın:

- **Klasör seç:** Swift projenizin kök klasörünü açın.
- **ZIP içe aktar:** Proje arşivini güvenli şekilde uygulamanın yerel proje alanına çıkarın.
- **Swift dosyaları ekle:** Bir veya birden fazla .swift dosyası seçin.
- **Sürükle ve bırak:** Windows Gezgini'nden klasör, ZIP veya Swift dosyalarını proje alanına bırakın.

Eklenen projeler varsayılan olarak %LOCALAPPDATA%\t'Custos\ImportedProjects altında tutulur. Önceki SwiftCore Studio sürümünde oluşturulan kullanıcı verileri, ilk açılışta yeni t'Custos klasörüne çakışan dosyalar ezilmeden taşınır.

## Analiz, test ve raporlar

1. Projeyi ekledikten sonra **Analizi başlat** düğmesine basın.
2. Bulgu listesinden önem seviyesini, açıklamayı, dosya konumunu ve önerileri inceleyin.
3. Package.swift bulunan projelerde derleme veya test komutu çalıştırılmadan önce açık onay verin. Swift Package manifestleri ve eklentileri kod çalıştırabilir.
4. **Raporlar** bölümünden HTML veya JSON çıktısı oluşturun.

Raporlar %LOCALAPPDATA%\t'Custos\Reports klasörüne kaydedilir.

## Platform sınırları

Windows sürümü Swift kaynak kodu analizi ve Windows üzerinde desteklenen Swift Package derleme/test iş akışları içindir. iOS uygulaması derlemeleri, iOS Simulator üzerinde XCTest ve fiziksel iOS cihaz testleri için macOS ve Xcode gerekir.

Uygulama henüz dijital olarak imzalanmamıştır. Kurumsal dağıtım öncesinde güvenilir bir kod imzalama sertifikası kullanılmalıdır.

## Güvenlik

Yalnızca güvendiğiniz Swift Package projelerini derleyin veya test edin. Package.swift dosyaları ve Swift Package eklentileri derleme/test sırasında kod çalıştırabilir. ZIP içe aktarma, hedef klasör dışına yazma ve aşırı boyutlu arşivlere karşı kontroller içerir.

## Geliştirme ve paketleme

Windows x64 kurulum paketi, .NET 10, Windows App SDK ve Inno Setup 6 kullanılarak GitHub Actions üzerinden oluşturulur. Sonuç t'Custos-Setup.exe adıyla yayımlanır.
