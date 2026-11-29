# TraceKite geliştirme ve yayın kılavuzu

[English](development-and-release.en.md) · [Ana sayfa](../README.md)

## Derle ve doğrula

Windows x64 üzerinde PowerShell 7 ve `global.json` ile uyumlu .NET 10 SDK kullanın. Arayüz testleri için Microsoft Edge WebView2 Runtime ve etkileşimli Windows oturumu gerekir.

```powershell
dotnet restore TraceKite.slnx --locked-mode
dotnet build TraceKite.slnx -c Release --no-restore
dotnet run --project src/TraceKite.Desktop -c Release --no-build
```

```powershell
dotnet run --project tests/TraceKite.Checks -c Release --no-build -- .test-artifacts/checks
dotnet run --project tests/TraceKite.Checks -c Release --no-build -- --workbench-ui .test-artifacts/workbench
```

Depodaki Windows iş akışı bağımlılıkları kilitli modda geri yükler, derler, ZIP üretir ve portable güncelleme kontrollerini çalıştırır. WebView2 görselleri ve etkileşimli kontroller yerel test komutundan alınır.

## Proje yapısı

| Dizin | Sorumluluk |
| --- | --- |
| `src/TraceKite.Desktop` | WPF pencere kabuğu, WebView2 çalışma alanı, Türkçe/İngilizce arayüz ve güncelleme |
| `src/TraceKite.Application` | Gaia sürüm ayrıştırma, katalog, PCAP/PCAPNG okuma ve kullanım senaryoları |
| `src/TraceKite.Domain` | Cihaz profilleri ve sorgu veri modelleri |
| `src/TraceKite.Infrastructure` | SSH, SCP/SFTP, yerel depolama ve model istemcisi |
| `catalog`, `tests` | Sürümle gelen katalog verisi ve yerel testler |

## Windows Release varlıklarını üret

Çözümü Release yapılandırmasıyla derledikten sonra aşağıdaki betiği çalıştırın. Betik sürüm numarasını çalıştırılabilir dosyadan okur. ZIP kökünde `TraceKite/` dizinini oluşturur ve SHA-256 dosyasını yanına yazar.

```powershell
pwsh -File ./tools/New-TraceKiteRelease.ps1 -BuildDirectory ./src/TraceKite.Desktop/bin/Release/net10.0-windows -OutputDirectory ./artifacts/release
```

Üretilen ZIP’in güncelleme ve geri dönüş yolunu kontrol edin.

```powershell
dotnet run --project tests/TraceKite.Checks -c Release --no-build -- --portable-update .test-artifacts/updates ./artifacts/release/TraceKite-1.0-Windows.zip ./catalog/guide-packs/TraceKite-Rehberler-r2.json
```

## GitHub’a ekle

1. `TraceKite-1.0-Source.zip` içindeki `TraceKite` klasörünü açın. İlk aktarım için GitHub’da sahibi ve görünürlüğü seçilmiş boş bir depo oluşturun.
2. Aşağıdaki komutları çıkarılmış kaynak klasöründe çalıştırın. `GITHUB_OWNER` değerini kendi hesap veya organizasyon adınızla değiştirin.

```powershell
git init -b main
git add .
git status --short
git commit -m "Initial TraceKite 1.0 release"
git remote add origin https://github.com/GITHUB_OWNER/TraceKite.git
git push -u origin main
```

3. **Releases → Draft a new release** ekranında `main` üzerindeki doğrulanmış commit’e `v1.0` etiketini verin. Başlığı **TraceKite 1.0** yapın ve [iki dilli sürüm notlarını](releases/v1.0.md) ekleyin.
4. `TraceKite-1.0-Windows.zip`, eşleşen `TraceKite-1.0-Windows.zip.sha256` ve isteğe bağlı `TraceKite-Rehberler-r2.json` dosyalarını Release varlığı olarak yükleyin. Son yayımdan önce sürüm, commit ve dosya adlarını karşılaştırın. [GitHub kaynak aktarımı](https://docs.github.com/en/migrations/importing-source-code/using-the-command-line-to-import-source-code/adding-locally-hosted-code-to-github) · [GitHub Release yönetimi](https://docs.github.com/en/repositories/releasing-projects-on-github/managing-releases-in-a-repository)

Kaynak arşivi derleme için gerekli katalogları ve bağımlılık bildirimlerini içerir. Depo sahibi TraceKite proje lisansını ve görünürlüğü belirler. [Üçüncü taraf bildirimleri](../THIRD-PARTY-NOTICES.md#türkçe)

## GitHub Pages tanıtım sayfası

1. Kaynak arşivinin tamamını `main` dalına yükleyin. Türkçe giriş dosyası `docs/index.html`, İngilizce sayfa `docs/index.en.html` ve ekran görüntüleri `docs/media/` altındadır.
2. Depoda **Settings → Pages → Deploy from a branch** seçin. Dal olarak `main`, klasör olarak `/docs` seçip kaydedin.
3. Pages ekranındaki site adresini açın. Dil bağlantısını ve yayımlanan `v1.0` Windows ZIP’i ile SHA-256 dosyasına giden düğmeleri kontrol edin. [GitHub Pages yayın ayarları](https://docs.github.com/en/pages/getting-started-with-github-pages/configuring-a-publishing-source-for-your-github-pages-site)

Standart `github.io` adresinde bağlantılar deponun adresinden oluşturulur. Özel alan adı kullanıyorsanız veya Release varlıkları başka bir depodaysa iki HTML dosyasındaki `data-repository=""` değerine `SAHIP/DEPO` yazın. Site iki dilde iş akışlarını gösterir. Gerçek cihaz verileri yerine yerel test oturumundaki örnek görüntüler kullanılır.
