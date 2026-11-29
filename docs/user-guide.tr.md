# TraceKite 1.0 kullanım kılavuzu

[English](user-guide.en.md) · [Ana sayfa](../README.md)

## Windows kurulumu

Windows x64 üzerinde .NET 10 Desktop Runtime kurulu olmalıdır. Tam arayüz için Microsoft Edge WebView2 Runtime gerekir. WebView2 kullanılamıyorsa temel uyumluluk ekranı açılır. [Microsoft .NET indirmeleri](https://dotnet.microsoft.com/download/dotnet/10.0) · [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/)

1. GitHub Release varlıklarından Windows ZIP’ini ve aynı sürümün SHA-256 dosyasını alın.
2. PowerShell’de iki dosyanın bulunduğu klasörden şu kontrolü çalıştırın.

```powershell
$zip = '.\TraceKite-1.0-Windows.zip'
$expected = (Get-Content -LiteralPath "$zip.sha256" -Raw).Trim()
$actual = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash
if ($actual -ne $expected) { throw 'SHA-256 eşleşmedi.' }
```

3. ZIP’i yazılabilir bir klasöre çıkarıp içindeki `TraceKite\TraceKite.exe` dosyasını açın. **Hakkında** ekranından sürümü kontrol edin.
4. Sağ üstte **Türkçe / English** seçimini yapın. Cihaz bağlantısı olmadan **Cihazlar → Örnek Sorgu** ile başlayabilirsiniz.

## Cihaza bağlanma

**Cihazlar → Yeni Profil** ile adres, port ve SSH kullanıcısını kaydedin. Bir doğrulama yöntemi seçin.

| Yöntem | İşlem |
| --- | --- |
| SSH parolası | Bağlantı formuna parolayı yazın. Kullanıcı anahtarı zorunlu değildir. İlk bağlantıda gösterilen sunucu parmak izini güvenilir bir kanaldan karşılaştırın ve eşleşirse onaylayın. |
| SSH anahtarı | OpenSSH biçimindeki cihaz açık anahtarını profile ekleyin. Kullanıcı anahtarını Windows kullanıcı klasöründeki `.ssh` dizininde tutun. Şifreli anahtarın parolasını bağlantı sırasında girin. |

**Bağlan**, Gaia Clish terminalini açar. **Expert’e Geç** ile cihazın parola istemini başlatın ve Expert parolasını terminale girin. **Clish’e Dön** ile kabuğu değiştirin. Ctrl+C çalışan komutu durdurur. **Oturumu Kaydet**, açık veya son kapanan oturumun metnini dışa aktarır.

## Sorun giderme ve çıktı kaydı

1. **Sorun Giderme** ekranında `MTU`, `VLAN`, `Multi-Queue` veya `oturum kopması` gibi bir belirti arayın.
2. İlgili akışı açın. **Kontrolü Çalıştır** veya **Kendi Ölçümümle İlerle** ile devam edin.
3. Gözlemlediğiniz sonucu seçin. Uygulama sonraki kontrolü veya önerilen işlemi gösterir.
4. **Komut Kayıtları** üzerinden bir çıktıyı veya listedeki tüm kayıtları dışa aktarın. Uygulama açıkken son 100 komut kaydı tutulur.

[![VPN yol MTU’su kontrolü ve bulgu seçenekleri](media/vpn-mtu-tr.png)](media/vpn-mtu-tr.png)

*Örnek çalışma. Büyük VPN aktarımında görülen sorun için yol MTU’su kontrol ediliyor.*

**Komut ve rehberler** alanını konuyla ve Clish/Expert kabuğuyla filtreleyebilirsiniz. Doğrudan katalog sorgularının sınırı 40 saniye ve 128 KiB’dir. [Katalog kapsamı ve kaynakları](../catalog/README.md)

## Dosyalar, PCAP ve model inceleme

- **Dosyalar ve PCAP** bölümünde cihazdaki tam yolu yazın. Uygun hesaba sahip olduğunuzda SCP veya SFTP ile yükleyin ya da indirin. Yerel veya cihazdaki bir PCAP/PCAPNG dosyasını açabilir ve IP, port veya protokolle filtreleyebilirsiniz. İnceleyici en fazla 128 MiB ve ilk 50.000 paketi işler.
- **Modele Sor**, terminal metnini veya komut çıktısını **Model İnceleme** alanına alır. Gönderilecek metni düzenleyin, hedef model adresini doğrulayın ve **Modele Gönder** düğmesine basın. Bağlam en fazla 24.000 karakterdir.

[![Örnek TCP SYN paketinin listesi ve seçilen paketin ayrıntıları](media/files-pcap-tr.png)](media/files-pcap-tr.png)

## Güncelleme ve geri dönüş

1. Dışa aktarılmamış çıktıları kaydedip SSH oturumunu kapatın.
2. **Güncellemeler** ekranında aynı pakete ait **SHA-256 Dosyası Seç** ve **Windows Paketi Seç** işlemlerini tamamlayın.
3. Bekleyen sürümü kontrol edin ve **TraceKite’ı Yeniden Başlat** seçeneğini kullanın. Mevcut klasördeki ana kısayol geçerlidir.
4. Gerektiğinde **Önceki Kuruluma Dön** seçeneğini kullanıp uygulamayı yeniden başlatın. Yeni sürüm açılmazsa ana klasörde `TraceKite.exe --skip-update` ile başlangıç sürümünü açabilirsiniz.

**Rehber Paketi Seç**, daha yeni bir vaka paketi revizyonunu yükler. Yeni vakalar ilgili akışlarda görünür. Profil, sürüm geçmişi ve dil seçimi `%LOCALAPPDATA%\TraceKite` altında tutulur.

### 2.3 önizlemesinden geçiş

1.0’ı geçici bir klasöre çıkarın ve mevcut TraceKite klasöründe 2.3 uygulamasını kapatın. Aşağıdaki örnekte yolları kendi klasörlerinizle değiştirin. Geçişten sonra önceki kısayolu açın.

```powershell
& ".\gecici\TraceKite\TraceKite.exe" --migrate-preview "C:\Yol\MevcutTraceKite" ".\TraceKite-1.0-Windows.zip" ".\TraceKite-1.0-Windows.zip.sha256"
```
