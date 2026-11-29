# TraceKite 1.0

**Türkçe** · [English](README.en.md) · [Tanıtım sayfası](docs/index.html)

TraceKite, Check Point Gaia için bağımsız bir Windows tanılama aracıdır. SSH terminalini, belirtiye göre sorun gidermeyi, komut kayıtlarını ve paket incelemeyi tek çalışma alanında birleştirir.

Bir Gaia güvenlik duvarında veya yönetim sunucusunda sorun yaşadığınızda önce belirtiyi seçin. TraceKite ilk kontrolü gösterir ve gördüğünüz bulguya göre sonraki adımı açar. Komut çıktısını ve oturum metnini kaydedebilir, incelemek istediğiniz PCAP dosyasını indirebilirsiniz.

[![Bağlı örnek Gaia cihazında rota sorgusu ve terminal oturumunu kaydetme düğmesi](docs/media/gaia-terminal-tr.png)](docs/media/gaia-terminal-tr.png)

*TraceKite 1.0 terminali. Görseller yerel bir örnek Gaia oturumundan alınmıştır.*

## Neler yapabilirsiniz?

- **Gaia terminali** — Parola veya SSH anahtarıyla bağlanın, Clish ve Expert arasında geçin ve oturumu metin olarak kaydedin.
- **Sorun giderme** — Yedi konu altında 52 yönlendirmeli akışı kullanın. Sonraki kontrolü bulguya göre seçin ve komut çıktısını ayrıca kaydedin.
- **Dosya ve PCAP** — SCP veya SFTP ile dosya aktarın. PCAP ve PCAPNG kayıtlarını yerel olarak inceleyin.
- **Model inceleme** — Seçtiğiniz ve gözden geçirdiğiniz çıktıyı yapılandırdığınız modele gönderin.
- **Türkçe ve İngilizce** — Sağ üstten dili değiştirin. Ana arayüz, Yardım, Hakkında ve yönlendirmeli akışlar iki dilde çalışır. Cihaz çıktısı ve katalog kaynakları özgün dilinde kalır.

| Örnek durum | TraceKite’ta ne yapılır? | Ekran |
| --- | --- | --- |
| Küçük VPN paketleri geçiyor, büyük aktarım takılıyor | İlgili belirtiyi ara, yol MTU’sunu kontrol et ve bulguya göre ilerle. | [VPN akışı](docs/media/vpn-mtu-tr.png) |
| Bir sorgunun kanıtı paylaşılacak | Tek bir komutun çıktısını **Komut Kayıtları** üzerinden dışa aktar. | [Komut kaydı](docs/media/command-records-tr.png) |
| Bir TCP bağlantısı paket kaydından incelenecek | PCAP’ı aç, bağlantıyı filtrele ve seçilen paketin ayrıntılarına bak. | [PCAP inceleyici](docs/media/files-pcap-tr.png) |
| Bir komut çıktısı yorumlanacak | Çıktıyı gözden geçir ve seçtiğin model uç noktasına gönder. | [Model İnceleme](docs/media/model-review-tr.png) |

## Başlangıç

1. GitHub’da **Releases → v1.0** bölümündeki `TraceKite-1.0-Windows.zip` ve eşleşen `.sha256` dosyasını alın.
2. [Kullanım kılavuzundaki](docs/user-guide.tr.md) adımlarla SHA-256 değerini doğrulayın. ZIP’i yazılabilir bir Windows klasörüne çıkarın.
3. `TraceKite.exe` dosyasını açın. **Cihazlar → Örnek Sorgu** cihaz erişimi gerektirmeden temel akışı gösterir.

Hazır paket Windows x64, .NET 10 Desktop Runtime ve tam arayüz için Microsoft Edge WebView2 Runtime kullanır. Kaynaktan derlemek için .NET 10 SDK gerekir.

## Belgeler

| Konu | Türkçe | English |
| --- | --- | --- |
| Kurulum, kullanım ve güncelleme | [Kullanım kılavuzu](docs/user-guide.tr.md) | [User guide](docs/user-guide.en.md) |
| Derleme, test ve GitHub Release | [Geliştirme ve yayın](docs/development-and-release.tr.md) | [Development and release](docs/development-and-release.en.md) |
| Katalog kaynakları ve kapsamı | [Katalog](catalog/README.md) | [Catalog](catalog/README.en.md) |
| Sürüm notları | [v1.0 sürüm notları](docs/releases/v1.0.md#türkçe) | [v1.0 release notes](docs/releases/v1.0.md#english) |
| Güvenlik ve üçüncü taraf bildirimleri | [Güvenlik](SECURITY.md#türkçe) · [Bildirimler](THIRD-PARTY-NOTICES.md#türkçe) | [Security](SECURITY.md#english) · [Notices](THIRD-PARTY-NOTICES.md#english) |

Yayımdaki doğrulama Windows üzerinde yerel derleme, WebView2 arayüzü, simüle edilmiş Gaia oturumu ve portable güncelleme testlerini kapsar. Komut desteği Gaia sürümüne, Jumbo Hotfix düzeyine, cihaz rolüne ve hesap yetkilerine bağlıdır.
