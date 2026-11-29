# TraceKite sorun giderme kataloğu

[English](README.en.md) · [Ana sayfa](../README.md)

[CheckMates vakaları](checkmates.json) uygulamayla gelen 10 vaka içerir. [İkinci revizyon](guide-packs/TraceKite-Rehberler-r2.json) uygulamadaki **Rehber Paketi Seç** ile yüklenebilen 12 vakalık koleksiyondur.

[Üretici kataloğu](troubleshooting.json) 74 kayıt ve 24 çalıştırılabilir Gaia Clish sorgusu içerir. Kaynak sürümü, üretici belgesinin yayımlandığı sürümü gösterir.

[Çalışma kitabı kataloğu](workbook-commands.json), `Check Point Komutlar-ek.xlsx` dosyasının 26 sekmesindeki komut sütunlarından 664 kayıt içerir. Sekme, hücre adresi ve kullanıcının bildirdiği R81’e kadarki test kapsamı katalog verisinde saklanır. 66 kayıt etkileşimli SSH oturumundan doğrudan çalıştırılabilir. Bunların 12’si Clish, 54’ü Expert sorgusudur. Komut metni bulunan diğer kayıtlar, parametreleri düzenlemek için bir terminal taslağına alınabilir. Giriş bilgisi, menü ve gezinme hücreleri ile yapıştırılmış cihaz çıktıları kaynak dosyada kalır. Hedef bilgileri yer tutucularla gösterilir.

Çalışma kitabı SHA-256 değeri `31a4f87d4bef4c2e4fe3b4d4d0e1adcb4035f7953cc46e4106e13081f0607b86`.

## Max Power performans kapsamı

[Max Power kataloğu](max-power.json), Timothy C. Hall’un *Max Power: Check Point Firewall Performance Optimization* kitabının 2015 baskısından derlenen 152 Türkçe kayıt içerir. 54 kayıt rehber, 39 kayıt değişiklik değerlendirmesi, 17 kayıt tarihî referans ve 10 kayıt komşu cihaz veya Windows iş akışıdır. 26 tanılama komutu terminalde hazırlanabilir. Üretici belgelerinden denetlenen altı salt okuma sorgusu, uygun Clish veya Expert kabuğundaki SSH oturumundan çalıştırılabilir. Mevcut komutlar yeniden eklenmek yerine ilgili kayda bağlanır.

Kaynak PDF 346 sayfadır. Kapaklar, ön bölüm, 10 bölüm ve CLI indeksi incelendi. Basılı ana metin 1–318, PDF içinde 28–345 aralığıdır. İki numaralama da katalog verisinde izlenir. Sorun Giderme ekranı kayıtları ilgili konu altında gösterir. PDF’nin SHA-256 değeri `7e92525b4d8d725a51ef05bdd8e7130784731628dcfa0be2732198cce0577521`.

| Kitap bölümü ve sayfaları | İncelenen başlıklar |
|---|---|
| 1 · s. 1–18 | Başlangıç ölçümü, atlama envanteri, gecikme ve kayıp, RX sayaçları, izleme |
| 2 · s. 19–32 | Sürücü, hız, duplex, carrier, NIC hata ve pause sayaçları, bonding |
| 3 · s. 33–54 | STP ve Cisco komşuları, çift varsayılan çıkış, asimetri, ICMP Redirect, ARP kapasitesi |
| 4 · s. 55–104 | Blade, CPU, bellek, disk, geçmiş ölçüm, politika, TCP timeout ve ClusterXL |
| 5 · s. 105–158 | RX-DRP, ring ve bufferbloat, IRQ/SND/worker, çekirdek tablosu, VPN/PMTUD ve VLAN |
| 6 · s. 159–228 | SecureXL işlem yolu, IPS/App Control/URLF/Threat Prevention iş yükü, TLS, fragment ve debug |
| 7 · s. 229–264 | Oturum hızı, Accept/NAT/Drop şablonları, NAT cache, Aggressive Aging ve DoS dayanıklılığı |
| 8 · s. 265–280 | Multi-Queue, desteklenen NIC, kuyruk dağılımı, tarihî HyperSPECT ve SMT |
| 9 · s. 281–298 | Arayüz, worker ve daemon affinity, otomatik denge, kalıcılık ve geri dönüş |
| 10 · s. 299–300 | Aynı koşullarda yeniden ölçüm ve ağ boyunca yeni darboğazın belirlenmesi |
| CLI dizini · s. 301–318 | Gaia/Linux, Check Point, paket filtresi, Multi-Queue, affinity ve Cisco IOS örnekleri |

R77 dönemindeki sabit çekirdek oranları ve eşikler tarihî bağlamıyla sunulur. Güncel cihazlarda model, sürüm, Jumbo Hotfix, VSX/Scalable Platform bağlamı ve yerel ölçümler belirleyicidir. Üretici kaynağı bulunan kayıtlarda **Üretici Belgesi** düğmesi ilgili sayfayı açar. [CoreXL Dynamic Balancing](https://sc1.checkpoint.com/documents/R82.20/WebAdminGuides/EN/CP_R82.20_PerformanceTuning_AdminGuide/Content/Topics-PTG/CoreXL-Dynamic-Balancing.htm) · [SecureXL sayaçları](https://sc1.checkpoint.com/documents/R82.20/WebAdminGuides/EN/CP_R82.20_PerformanceTuning_AdminGuide/Content/Topics-PTG/CLI/fwaccel-stats.htm) · [Multi-Queue](https://sc1.checkpoint.com/documents/R82.20/WebAdminGuides/EN/CP_R82.20_PerformanceTuning_AdminGuide/Content/Topics-PTG/Multi-Queue.htm)

| Alan | Örnek içerik |
|---|---|
| Sistem ve performans | Sürüm, uptime, WatchDog, CPU, bellek, disk, donanım ve sensörler |
| Ağ, ClusterXL, firewall | Arayüzler, rota, DNS, üye durumu, PNOTE, HA sayaçları ve etkin politika |
| VPN, NAT, log, Software Blades | IKE istatistikleri, log bağlantısı, blade ve IPS durumu. Tünel, NAT ve merkezi log tanılama rehberleri. |
| Paket, debug, destek | FW Monitor, kernel debug, CPInfo, Gaia yedek durumu ve yedek listesi |
| Yönetim ve platformlar | Management API, MDS, Gaia API, VSX, VSNext, Maestro ve ElasticXL |
| Sürüm belgeleri | R77.10, R77.20, R77.30, R80.10–R80.40, R81–R81.20, R82–R82.20 |

R77 ailesi girdileri üreticinin tarihî destek ve geçiş belgeleridir. Sürüm kılavuzları ve konu bazlı rehberler kapsanan komut ailelerine erişim sağlar.

Üretici girdilerinde benzersiz kimlik, kategori, başlık, açıklama, kaynak sürümü ve birincil belge bağlantısı kullanılır. Yürütülebilen üretici girdileri `GaiaReadOperation` ile tanımlanır. Çalışma kitabı kayıtları, komut `GaiaSessionQuery` içindeki onaylı salt okuma dizelerinden biriyle eşleşirse yürütülebilir. Sürüm, Jumbo Hotfix, cihaz rolü ve topoloji komut desteğini etkileyebilir.
