namespace TraceKite.Desktop;

internal sealed partial record TriageWorkflow
{
    private static TriageWorkflow[] TrafficAndOperationsScenarios() =>
    [
        new("policy-slowdown", Firewall, "Politika kurulduktan sonra gecikme başladı", "Politika kurulumu, etkin blade ve kullanıcı trafiğini olay saatinde karşılaştır.",
        [
            new("install", "Etkin politika ve yükleme saatini doğrula", "Olay saatini, doğru gateway ve politika paketindeki son yükleme saatiyle karşılaştır.", "fw.policy.read",
                [Go("Yavaşlık yüklemeyle örtüşüyor", "difference"), Finish("Saat veya etkilenen cihaz farklı", "Trafik yükü ve diğer olayları incele. Politikayı neden olarak işaretlemeden önce zamanları hizala.")]),
            new("difference", "Etkilenen akışın hangi değişiklikten geçtiğini bul", "Yükleme öncesi ve sonrası kural, log hacmi, alan adı nesneleri ve kullanılan blade’leri akış bazında karşılaştır.", null,
                [Finish("Belirli kural veya denetim öne çıkıyor", "İlgili akış, kural ve ölçümü değişiklik sahibine ilet. Eşdeğer yükle doğrulama planı oluştur."), Finish("Belirli kapsam yok", "Paket işleme yolu ve CPU türünü aynı trafik oranında karşılaştır.")])
        ], ["max-power-policy-threshold", "max-power-policy-hit-efficiency", "max-power-policy-name-cost"]),

        new("firewall-path", Performance, "SecureXL kullanımı düşüyor veya Firewall Path artıyor", "Yük, işleme yolu ve değişen akışları karşılaştır.",
        [
            new("paths", "İki örnekte yol değişimini ve neden sayaçlarını incele", "Aynı cihaz ve bağlamda normal ve sorunlu aralık için sayaç artışını sınırla. İşleme yolu payını paket hacmiyle karşılaştır.", "max-power-path-violations",
                [Go("Yol payı veya neden sayaçları değişmiş", "flow"), Finish("Pay normal, toplam trafik arttı", "Paket ve oturum hızını ölç. Yalnızca toplam sayaç artışıyla hızlandırma arızası çıkarma.")], CompareSamples: true),
            new("flow", "Değişimi belirli trafik sınıfına daralt", "Artışın hangi uygulama, protokol, paket boyutu veya inceleme kapsamından geldiğini olay örneğiyle eşleştir.", null,
                [Finish("Belirli trafik sınıfında tekrarlanıyor", "Aynı sınıfın sağlıklı örneğini ve beklenen işleme yolunu cihaz sürümü için doğrula."), Finish("Trafik sınıfı belirsiz", "PPS, boyut ve blade kırılımını topla. Ham sayaçları ve iki örneğin süresini sakla.")])
        ], ["max-power-path-mix", "max-power-https-path", "max-power-fragmentation"]),

        new("fragment-overhead", "Paket yakalama ve debug", "Büyük paketler parçalanıyor veya yeniden iletiliyor", "IP parçalanması, TCP yeniden iletimi ve düşük MTU’yu ayrı doğrula.",
        [
            new("packets", "Giriş ve çıkış örneklerinde IP başlıklarını karşılaştır", "Aynı akışta paket boyutu, IP fragment bilgisi, MTU ve varsa ICMP hata paketini gözlemle.", null,
                [Go("Parçalanma veya MTU hatası görülüyor", "location"), Finish("Yalnız TCP yeniden iletimi var", "İlk kayıp noktasını ve kuyruk etkisini aynı bağlantı için karşılaştır.")]),
            new("location", "İlk parçalanma veya kayıp noktasını bul", "Her iki yönde gözlem noktasını ve tünel/etiket ek yükünü kaydet. Firewall yolundaki değişimi aynı pencereye hizala.", null,
                [Finish("İlk farklılık belirli bağlantıda", "Bağlantının etkin MTU’sunu ve hata paketinin dönüş yolunu doğrula."), Finish("Fark yalnız tek yakalama noktasında", "NIC offload ve yakalama noktasının temsilini karşı uç örneğiyle doğrula.")])
        ], ["max-power-fragmentation", "max-power-capture-fragments", "max-power-offload-tso"]),

        new("session-capacity", Firewall, "Yeni bağlantılar açılmıyor, mevcut bağlantılar sürüyor", "Oturum tablosu, yeni bağlantı hızı ve bellek baskısını karşılaştır.",
        [
            new("table", "Aktif ve tepe bağlantı sayısını oku", "Sorun anındaki bağlantı tablosunu olağan yükle karşılaştır. Cihaz bağlamını ve gerçekten başarısız olan yeni bağlantıları not et.", "workbook.performance-problems.f4",
                [Go("Tablo veya yeni oturum hızı baskı altında", "memory"), Finish("Bağlantı tablosu olağan", "Aynı akış için NAT eşlemesi, uygulama yanıtı ve kabul/düşüş kaydını kontrol et.")]),
            new("memory", "Bellek baskısı ile oturum artışını hizala", "Bellek ve swap örneğini aynı trafik penceresinde al. Yoğun segment ve normal trafik profiliyle farkı değerlendir.", "system.memory.read",
                [Finish("Bellek ve oturumlar birlikte baskı altında", "Oturum kaynağını, ömrünü ve artış hızını belirle. Kapasite kararını bu verilerle incele."), Finish("Bellek olağan, oturum hızı yüksek", "Bağlantı kurulma süresi ve Accept Template kullanımını aynı yükte karşılaştır.")])
        ], ["max-power-connection-capacity", "max-power-connection-top-talkers", "max-power-aggressive-aging"]),

        new("rate-limit-events", Firewall, "Yoğunlukta oran sınırlama olayları veya meşru bağlantı kayıpları görülüyor", "Koruma kayıtlarını genel kapasite sorunundan ayır.",
        [
            new("events", "Koruma olaylarıyla etkilenen hizmetleri karşılaştır", "Sorun saatinde yetkili akışların bağlantı sonucu, toplam oturum hızı ve koruma olaylarının zamanını kaydet.", null,
                [Go("Oran sınırlama olayıyla örtüşüyor", "settings"), Finish("Koruma kaydıyla ilişki yok", "Oturum tablosu, CPU ve NIC kayıplarını aynı dönemde karşılaştır.")]),
            new("settings", "Etkin koruma durumunu ve beklenen kapsamı doğrula", "Desteklenen sürümde salt okuma durumunu al. Etkilenen servis ve beklenen politika kapsamını güvenlik ekibiyle doğrula.", "max-power-dos-config",
                [Finish("Koruma ve servis kapsamı eşleşiyor", "Olay hacmini, meşru trafik örneğini ve servis etkisini ilgililere aktar."), Finish("Kapsam belirsiz veya durum okunamıyor", "Cihaz sürümünü ve politikadaki koruma durumunu üretici belgesine göre doğrula.")])
        ], ["max-power-dos-impact", "max-power-drop-templates"]),

        new("accept-rate", Firewall, "Yeni oturum açma hızı düştü", "Geçirilen trafik hızından ayrı olarak yeni bağlantı maliyetini ölç.",
        [
            new("templates", "Şablon sayaçlarını bağlantı hızıyla karşılaştır", "Normal ve sorunlu yükte bağlantı başlatma süresini ve desteklenen şablon sayaçlarını kaydet. Trafik karışımı değişimini not et.", "max-power-templates-count",
                [Go("Kullanım değişimi aynı akış tipinde görülüyor", "rules"), Finish("Şablon farkı belirgin değil", "Uçtaki SYN/yanıt gecikmesini, bağlantı tablosu ve kapasiteyi aynı aralıkta ölç.")]),
            new("rules", "İlgili akışın kural ve politika kapsamını doğrula", "Yükleme zamanı, log kapsamı ve işlenen kuralları sağlıklı örnekle karşılaştır.", null,
                [Finish("Politika farkı belirli akışları etkiliyor", "Farkı kural ve trafik örneğiyle belgele. Güncel sürümdeki uyumluluğu üretici rehberinden kontrol et."), Finish("Politika aynı", "Paket boyutu, TLS/uygulama kapsamı ve birim zamanda kurulan oturumları karşılaştır.")])
        ], ["max-power-session-rate", "max-power-accept-rulebase"]),

        new("nat-peak", Firewall, "NAT kullanan bağlantılar yoğun saatte hata veriyor", "NAT kapsamı ve kaynak sıkışmasını genel oturum baskısından ayır.",
        [
            new("scope", "Etkilenen NAT kuralını ve çevrilmiş adresi bul", "Bir çalışan ve bir başarısız bağlantıyı kural, adres, servis ve olay saatine göre karşılaştır.", null,
                [Go("Aynı NAT kuralı veya çeviri adresi öne çıkıyor", "capacity"), Finish("NAT dışındaki akışlar da etkileniyor", "Bağlantı tablosu, CPU ve ağ kaybını aynı zaman penceresinde incele.")]),
            new("capacity", "Oturum baskısı ve NAT davranışını karşılaştır", "Aynı aralıkta bağlantı tablosu büyüklüğünü, NAT hata kayıtlarını ve çevrilen adreslerin kullanımını karşılaştır.", "workbook.performance-problems.f4",
                [Finish("Tek çeviri grubunda yoğunlaşma var", "Etkilenen kuralın kapsamını, kapasitesini ve cihaz topolojisini birlikte belgeleyin."), Finish("Çeviri yoğunlaşması görülmüyor", "Çeviri öncesi/sonrası rotaları ve NAT kuralı kurulum hedefini doğrula.")])
        ], ["max-power-nat-cache", "max-power-nat-templates"]),

        new("idle-tcp-reset", Firewall, "TCP oturumu boşta kaldıktan sonra kopuyor", "Zaman aşımı, aktif RST ve ara cihaz durumunu ayrı değerlendir.",
        [
            new("observe", "Boşta kalma süresi ile kopmayı eşleştir", "Aynı servis için son veri ve ilk başarısız paket arasını ölç. RST/FIN, sessiz kayıp veya yeniden iletim olup olmadığına bak.", null,
                [Go("Benzer boşta kalma süresinde tekrarlanıyor", "origin"), Finish("Süreler tutarsız", "Failover, uç uygulama ve rota olaylarını aynı saatlerde ara.")]),
            new("origin", "Kapatmayı başlatan noktayı belirle", "İki yöndeki paket ve logları karşılaştır. Gateway, istemci, sunucu ve aradaki proxy’nin idle sürelerini belirle.", null,
                [Finish("Gateway veya ara cihaz zaman aşımıyla örtüşüyor", "İlgili servis süre aşımı ve uygulama keepalive beklentisini belgeleyip değişiklik etkisini değerlendir."), Finish("Uç uygulama kapatıyor", "Uç logu ve paket zamanını eşleştir. Uygulama tarafında oturum ömrünü doğrula.")])
        ], ["max-power-tcp-expiry", "max-power-tcp-state-logs"]),

        new("vpn-pmtu", Vpn, "VPN’de küçük paketler geçiyor, büyük aktarım takılıyor", "IPsec ek yükü ve yol MTU’sunu iki yönde sınırla.",
        [
            new("size", "Başarısızlığı paket boyutuna göre doğrula", "İki uçta aynı yön için küçük ve büyük yetkili test akışlarını karşılaştır. TCP retransmission, IP fragment ve ICMP MTU hatalarını kaydet.", null,
                [Go("Boyuta bağlı eşik görülüyor", "path"), Finish("Boyuttan bağımsız kayıp var", "Tünel durumu, eş seçicileri, rota ve IKE olaylarını incele.")]),
            new("path", "Tünel içi ve dışı yol MTU’sunu karşılaştır", "Ek başlıkları, en küçük yol MTU’sunu, SYN MSS değerlerini ve ICMP hata paketinin iki yöndeki teslimini doğrula.", null,
                [Finish("ICMP veya büyük paket belirli noktada kayboluyor", "Etkilenen segmenti ve iki yönde görülen boyut sınırını belgele. Uçlar ve WAN ekibiyle doğrula."), Finish("MTU işaretleri tutarlı", "Aynı boyuttaki akışta SND/worker yükü, uç cihaz ve kuyrukları karşılaştır.")])
        ], ["max-power-vpn-pmtud", "max-power-fragmentation"]),

        new("vpn-crypto-cpu", Vpn, "VPN yükünde tek çekirdek doluyor", "Şifreleme yükü ve firewall işleme kapasitesini ayrı ölç.",
        [
            new("cpu", "VPN yüküyle eş zamanlı CPU örneği al", "Eş ve tünel başına trafik hızını çekirdek kullanımıyla karşılaştır. Şifreleme, SND ve worker rollerini kaydet.", "system.cpu.read",
                [Go("VPN yüküyle bir CPU rolü doygun", "profile"), Finish("CPU doygunluğu yok", "Aynı tüneli küçük/büyük paket, tek/çok akış ve RTT açısından karşılaştır.")]),
            new("profile", "Cihazın desteklediği hızlandırma ve dağılımı doğrula", "Modeli, sürümü, etkin tünel tipini ve desteklenen kripto hızlandırmayı üretici belgesiyle eşleştir.", null,
                [Finish("Yük tek tünel veya akışta toplanmış", "Tek akış ile toplam tünel kapasitesini ayrı raporla ve eşdeğer yükle yeniden ölç."), Finish("Yük farklı tünellere yayılmış", "Şifreleme, trafik profili ve CPU dağılımını toplu kapasite değerlendirmesinde belgele.")])
        ], ["max-power-vpn-main-thread", "max-power-vpn-aes"]),

        new("vpn-flaps", Vpn, "VPN düzenli aralıklarla düşüp kuruluyor", "Yeniden anahtarlama, eş erişimi ve yerel ağ değişimini ayır.",
        [
            new("ike", "İki uçtaki IKE olaylarını zamanla hizala", "Aynı tünel eşinde yeniden deneme, tünel düşmesi ve ilk yeniden kurulum saatlerini al.", "vpn.ike.read",
                [Go("Düşüş belirli zaman aralığında tekrar ediyor", "peer"), Finish("Düşüş düzensiz veya birçok eşte", "Ortak uplink, yerel rota ve cihaz yükünü eş zamanlı incele.")]),
            new("peer", "Yeniden anahtarlama ve erişim olayını ayır", "Eşlerdeki süreler, liveness kayıtları ve varsa rota değişimini aynı olaya eşleştir.", null,
                [Finish("Yeniden anahtarlamayla örtüşüyor", "İki uçtan süre ve teklif uyumunu kanıtlarla denetle. Sonraki döngüyü aynı saat penceresinde izle."), Finish("Eş erişimi kesiliyor", "Tünel kurulmadan önceki dış yol ve ağ cihazı olaylarını doğrula.")])
        ], ["max-power-vpn-liveness", "vpn.tunnels"]),

        new("cluster-sync-loss", Cluster, "Failover sonrası açık oturumlar kopuyor", "Rol değişimi, sync aktarımı ve servis kapsamını ayır.",
        [
            new("links", "Sync arayüzlerini iki üyede doğrula", "İki üyede aynı saat için sync portu, VLAN ve link durumunu kaydet. Failover anındaki port olaylarıyla karşılaştır.", "cluster.interfaces",
                [Go("Sync yolu ve rolleri belirlendi", "history"), Finish("Sync bağlantısı tutarsız", "Her iki uçta VLAN, fiziksel hata ve kuyruk kanıtını topla. Üye durumlarını karşılaştır.")]),
            new("history", "Senkronizasyon ve etkilenen servisleri karşılaştır", "Failover öncesi sync sayaçları, PNOTE ve kopan akışları kaydet. İlgili servisin senkronizasyon kapsamını doğrula.", "cluster.ha.read",
                [Finish("Sync hatası olayla örtüşüyor", "Her iki üyeden farkı ve olay saatini kaydet. Sync yolu ve sürüm/Take uyumunu doğrula."), Finish("Hata belirgin değil, belirli servisler kopuyor", "Etkilenen servislerin durum paylaşımı ve yeniden bağlantı davranışını test kaydıyla incele.")])
        ], ["max-power-cluster-sync", "max-power-cluster-selective-sync", "cluster.sync"]),

        new("cluster-load-skew", Cluster, "Küme üyelerinde yük beklenenden dengesiz", "Kümenin çalışma modu, trafik dağılımı ve sync yükünü ölç.",
        [
            new("mode", "Üye rollerini ve çalışma modunu oku", "Her üyede rol, çalışma modu ve trafik rolünü beklenen tasarımla karşılaştır.", "cluster.state",
                [Go("Yük paylaşımı bekleniyor", "distribution"), Finish("Aktif/yedek tasarımı kullanılıyor", "Aktif üyenin CPU, paket hızı ve arayüz yükünü önceki sağlıklı döneme göre incele.")]),
            new("distribution", "Her üyenin işlediği trafiği ve sync yükünü ölç", "Eş zamanlı PPS, aktif oturum, tek ağır akış ve sync trafiğini ayrı karşılaştır.", null,
                [Finish("Trafik belirli üye veya yöne yığılıyor", "Trafiği hangi giriş ve akışların yönlendirdiğini belirle. Üye ve yol rollerini karşılaştır."), Finish("Sync yükü öne çıkıyor", "Sync hattı, paket kaybı ve bağlantı açma hızını iki üye için aralık bazında belgeleyin.")])
        ], ["max-power-cluster-ha-load", "max-power-cluster-sync"]),

        new("cluster-ccp-flap", Cluster, "ClusterXL üyeleri kısa aralıklarla rol değiştiriyor", "CCP kaybı, PNOTE, fiziksel geçiş ve yük sırasını doğrula.",
        [
            new("pnote", "PNOTE ve rol değişimini zaman çizelgesine al", "Her iki üye için ilk PNOTE, ilk port olayı ve rol değişimi saatini kaydet. Üye saatlerini hizala.", "cluster.pnotes",
                [Go("Küme iletişimi veya port sinyali öne çıkıyor", "ccp"), Finish("Başka bir alt sistem PNOTE üretiyor", "Önce o alt sistemin kaynak, süreç ve ilgili loglarını incele.")]),
            new("ccp", "CCP ve port kanıtını iki üyede karşılaştır", "Kimden kime giden iletişimin kesildiğini ve fiziksel linkin aynı anda değişip değişmediğini belirle.", "cluster.ha.read",
                [Finish("Bir üye veya arayüz önce etkileniyor", "O arayüzü, VLAN’ı ve CCP/PNOTE zamanlarını destek kaydına ekle."), Finish("Fiziksel belirti yok", "Her iki üyede CPU/paket hızı ile sürüm ve Jumbo Hotfix farkını karşılaştır.")])
        ], ["max-power-cluster-ccp", "max-power-cluster-sync"]),

        new("traffic-class-delay", Performance, "Sadece bir trafik sınıfı yoğun saatlerde yavaşlıyor", "Uygulama, QoS sınıfı ve gerçek çıkış kuyruğunu eşleştir.",
        [
            new("class", "Etkilenen sınıfı ve yönü belirle", "Aynı yönde çalışan ve yavaşlayan yetkili akışların işaretlemesini, servis kuralını ve egress portunu karşılaştır.", null,
                [Go("Yalnız belirli sınıf veya servis etkileniyor", "output"), Finish("Tüm sınıflarda yavaşlık var", "Toplam arayüz yükü, kuyruk ve CPU örneklerini incele.")]),
            new("output", "Sınıfa ait gözlem ile fiziksel kuyruk artışını karşılaştır", "Yoğun ve normal dönemde gecikme, kayıp, sınıf/drop sayaçları ve toplam çıkış kullanımını aynı zaman çizelgesine koy.", null,
                [Finish("Sınıf sayacı ve belirti eşleşiyor", "Kural kapsamını ve beklenen sınıf davranışını ağ ekibiyle doğrula."), Finish("Kayıp veya gecikme çıkışta sınıf ayrımı göstermiyor", "Upstream cihaz ve uygulama uçlarındaki aynı yön için örnek al.")])
        ], ["max-power-load-shape", "max-power-ring-bloat"]),

        new("ips-load", Blades, "IPS veya Threat Prevention etkin olduğunda CPU artıyor", "Koruma, trafik profili ve yükü aynı olay penceresinde eşleştir.",
        [
            new("counters", "Sayaç ve koruma olaylarına bak", "Söz konusu gateway’de IPS sayaçlarını, ilgili koruma adını, CPU’yu ve trafik hacmini aynı dönem için karşılaştır.", "blade.ips.read",
                [Go("Belirli koruma veya trafik grubu öne çıkıyor", "measure"), Finish("Sayaçlar olayla örtüşmüyor", "HTTPS, uygulama sınıflandırması ve ağ işleme yolu metriklerini aynı dönemde ayır.")]),
            new("measure", "Etkilenen trafik sınıfını açıkça tanımla", "Koruma olayı ile belirtiyi kaynak, hedef servis ve zamanla eşleştir. Normal trafik örneğini sakla.", null,
                [Finish("Aynı trafik türünde tekrarlanıyor", "Korumayı değiştirmeden önce etkiyi ve beklenen işleme yolunu üretici rehberiyle doğrula."), Finish("Artış trafik geneline paralel", "Paket başına maliyet ve hacim değişimini ayrı raporla.")])
        ], ["max-power-ips-scope", "max-power-threat-prevention"]),

        new("url-latency", Blades, "URL sınıflandırması yavaş veya kategori çıkmıyor", "Kategori çözümlemesi, veri güncelliği ve web uygulaması gecikmesini ayır.",
        [
            new("status", "Etkin blade ve güncelleme zamanını doğrula", "Gateway ve yönetimde URL Filtering durumunu, veri güncelleme zamanını ve ilgili politika kuralını karşılaştır.", "blade.enabled.read",
                [Go("Blade etkin, gecikme veya kategori hatası var", "timing"), Finish("Etkinlik ya da güncelleme tutarsız", "Uygulanan politika, gateway güncelleme hatası ve ad çözümlemesini olay saatine göre incele.")]),
            new("timing", "Karşılaştırılabilir web isteklerinin aşamalarını ölç", "DNS, TCP/TLS kurulumu ve ilk yanıt zamanını aynı kullanıcı ve gateway yolunda karşılaştır. Kategori ve olay bilgisini kaydet.", null,
                [Finish("Kategori aşamasıyla ilişki var", "Kategori sorgusu zamanını, politika eşleşmesini ve gateway bağlantısını birlikte belgeleyin."), Finish("DNS, TLS veya uzak uç başlatıyor", "İlk yavaş aşamayı uygulama, ağ veya HTTPS inceleme akışında daralt.")])
        ], ["max-power-url-category", "max-power-apcl-topology", "blade.url"]),

        new("https-inspection-latency", Blades, "HTTP normal, HTTPS trafiği yavaş", "TLS kurulumu, HTTPS Inspection ve uzak uygulama gecikmesini ayır.",
        [
            new("timing", "TLS kurulumunu ve ilk yanıtı ayrı ölç", "Aynı kullanıcı, hedef ve zaman penceresi için TCP bağlantısı, TLS el sıkışması ve ilk uygulama yanıtını karşılaştır.", null,
                [Go("TLS veya inceleme zamanı uzuyor", "inspection"), Finish("TLS normal, hedef yanıtı geç", "Uzak uç ve dönüş yolunu araştır. Uygulama zamanlamasını gateway ölçümüyle eşleştir.")]),
            new("inspection", "İnceleme kapsamı ve sistem yükünü doğrula", "Etkilenen trafiğin uygulanan HTTPS Inspection kuralını, TLS hatalarını ve aynı andaki CPU/işleme yolu sayaçlarını karşılaştır.", "system.cpu.read",
                [Finish("İnceleme maliyeti olayla örtüşüyor", "Kural, uygulama ve kaynak kullanımını kaydet. Beklenen işlem maliyetini ve sertifika zincirini doğrula."), Finish("İnceleme ve CPU olağan", "İstemci ve sunucu tarafındaki TLS olaylarını karşılaştır. Ağda yeniden iletim olup olmadığına bak.")])
        ], ["max-power-https-path", "max-power-blade-matrix"]),

        new("log-volume", Logs, "Log hacmi arttığında kayıtlar gecikiyor", "Sorunu gateway, log sunucusu veya SIEM tarafına daralt.",
        [
            new("stages", "Aynı olayın zamanını aktarım boyunca takip et", "Gateway olay zamanı, Check Point sunucu zamanı ve SIEM kabul zamanı arasında farkı ölç. Saat dilimi ve saat farkını not et.", null,
                [Go("Check Point sunucusuna kadar gecikme var", "storage"), Finish("Gecikme yalnız SIEM tarafında", "Log Exporter aktarım kaydını, SIEM kabul kuyruğunu ve aynı olayın zamanını karşılaştır.")]),
            new("storage", "Log sunucusunda disk ve kayıt yükünü karşılaştır", "Bu kontrolü log sunucusunda uygula. Boş alanı, artan log üretimini ve indeksleme/kuyruk zamanlarını eşleştir.", "system.disk.read",
                [Finish("Disk veya indeksleme yükü olayla örtüşüyor", "Yoğun kural ve kaynakların log hızını, saklama ve indeksleme planıyla karşılaştır."), Finish("Disk ve alıcı olağan", "Gateway log bağlantısını, rota ve aktarım olaylarını aynı saatlerde doğrula.")])
        ], ["max-power-url-logging", "max-power-disk-pressure", "logs.export"]),

        new("swap-growth", System, "Bellek azalıyor veya swap sürekli artıyor", "Önbellek büyümesini gerçek bellek baskısından ayır.",
        [
            new("memory", "Belleği iki zaman diliminde karşılaştır", "Kullanılabilir bellek, geri kazanılabilir cache ve swap trendini olay öncesi ve sırasıyla karşılaştır.", "system.memory.read",
                [Go("Kullanılabilir bellek düşüyor veya swap hareketli", "owner"), Finish("Önbellek artıyor, baskı bulgusu yok", "Aynı yükte ölçümü tekrarla ve gecikmenin NIC, CPU veya disk etkisini araştır.")]),
            new("owner", "Bellek artışını süreç ve oturum sayısına eşleştir", "Süreç belleği, aktif oturum, olay saati ve disk I/O örneklerini aynı aralığa hizala.", null,
                [Finish("Tek süreç büyüyor", "Süreç adı, sürüm ve büyüme hızını kaydet. Zaman serisiyle süreç sahibine veya desteğe ilet."), Finish("Oturumlarla birlikte büyüyor", "Yük profili, oturum ömrü ve mevcut kapasiteyi birlikte değerlendir.")])
        ], ["max-power-swap-pressure", "max-power-free-summary"]),

        new("disk-growth", System, "Disk hızla doluyor veya yazma gecikiyor", "Doğru dosya sistemini ve büyümeye neden olan veriyi belirle.",
        [
            new("volume", "Sorunlu dosya sistemini bul", "Boş alan ve doluluğu dosya sistemi bazında karşılaştır. Log, yedek, indeks ve çalışma alanını ayrı değerlendir.", "system.disk.read",
                [Go("Bir bölüm hızlı doluyor", "growth"), Finish("Alan yeterli", "I/O beklemesi ve disk sağlık olaylarını aynı zaman aralığında kontrol et.")]),
            new("growth", "Büyüyen veriyi ve sahibi olan işlemi bul", "Sorunlu bölümde değişim saati ile saklama işi, log rotasyonu, yedek veya indekslemeyi eşleştir.", null,
                [Finish("Büyüme beklenen işten geliyor", "Saklama, aktarım ve rotasyon planını veri sahibiyle doğrula."), Finish("Büyüme beklenmeyen kaynaktan", "Süreç, dosya sahibi ve büyüme hızını kaydet. Temizlikten önce kanıtı koru.")])
        ], ["max-power-disk-pressure", "max-power-large-files"]),

        new("thermal-throttle", System, "Cihaz ısınıyor veya CPU frekansı düşüyor", "Donanım sensörlerini performans olayı ve yükle karşılaştır.",
        [
            new("sensors", "Sensör ve donanım geçmişini kontrol et", "Sıcaklık, fan, voltaj ve varsa CPU frekansını yoğun ve sağlıklı aralıkta karşılaştır.", "system.sensors",
                [Go("Sensör veya frekans olayı yükle eşleşiyor", "hardware"), Finish("Donanım sinyalleri olağan", "CPU rolü, aktif trafik ve elektrik/bakım olaylarını ayrı incele.")]),
            new("hardware", "Kasa ve ortam olayını doğrula", "Model için geçerli sensör aralıklarını, hava akışı ve alarm geçmişini kontrol et. Aynı model sağlıklı üye varsa karşılaştır.", null,
                [Finish("Kasa veya ortam farkı var", "Sensör zamanı, seri/model envanteri ve performans değişimini destek kaydına ekle."), Finish("Yalnız frekans değişiyor", "Beklenen güç yönetimi ve yük durumunu doğrula. Tek frekans örneğiyle donanım arızası çıkarma.")])
        ], ["max-power-hardware-sensors", "max-power-cpu-speed"]),

        new("post-change-regression", Performance, "Değişiklik sonrası performans hâlâ kötü", "Eşdeğer yükte yeniden ölç ve yeni darboğazın yerini belirle.",
        [
            new("baseline", "Önceki ve sonraki ölçümlerin koşullarını eşitle", "Aynı uç, yön, paket boyutu, akış sayısı ve ölçüm süresini kullan. Değişiklik saati ve uygulanan tek değişkeni yaz.", null,
                [Go("Ölçümler karşılaştırılabilir", "result"), Finish("Ölçüm profili farklı", "Sağlıklı örneğin koşullarını yeniden oluştur veya sonucu yeni bir başlangıç ölçümü olarak sakla.")]),
            new("result", "Gecikme, kayıp ve oturum hızını birlikte değerlendir", "Bir metriğin iyileşmesiyle diğerinin bozulup bozulmadığını ve sorunun başka atlamaya taşınıp taşınmadığını kontrol et.", null,
                [Finish("İyileşme tekrarlandı", "Başlangıç, son ölçüm ve yeni kapasite sınırını kaydet."), Finish("Belirti sürüyor veya yeni eşik oluştu", "Hangi ölçümün gerilediğini, olası ilk atlamayı ve değişiklik geri dönüş koşulunu belgeleyin.")])
        ], ["max-power-baseline", "max-power-retest-path"])
    ];
}
