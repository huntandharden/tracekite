namespace TraceKite.Desktop;

internal sealed partial record TriageWorkflow
{
    private const string Network = "Ağ ve yönlendirme";
    private const string Nic = "Fiziksel ağ ve NIC";
    private const string Performance = "Performans ve QoS";
    private const string Firewall = "Firewall, bağlantı ve NAT";
    private const string Cluster = "ClusterXL ve HA";
    private const string System = "Sistem ve donanım";
    private const string Blades = "Blade ve kimlik";
    private const string Vpn = "VPN";
    private const string Logs = "Yönetim ve günlükler";

    private static TriageWorkflow[] SpecificScenarios() =>
    [
        new("link-speed", Nic, "Port beklenenden düşük hızda çalışıyor", "Fiziksel hız düşüşünü gerçek trafik kapasitesi sorunundan ayır.",
        [
            new("link", "İki uçtaki port hızını karşılaştır", "Gaia ve switch üzerinde anlaşılmış hız, duplex, varsa FEC ve optik modülü karşılaştır. Bond varsa arızalı fiziksel üyeyi belirle.", "network.if",
                [Go("Hız, duplex veya FEC farklı", "errors"), Finish("İki uçta da değerler beklenen gibi", "Tek akış ve toplam kapasiteyi ayrı ölç. Bond üzerindeki dağılımı ve bağlantının uç noktalarını kontrol et.")]),
            new("errors", "CRC ve fiziksel hataların artışını ölç", "Aynı aralıkta iki uçta CRC/FCS, carrier ve fiziksel port sayaçlarını karşılaştır. Son optik, kablo veya port değişikliğini not et.", null,
                [Finish("Fiziksel sayaçlar artıyor", "Sorunlu hattı ve karşı portu belgeleyip tek bileşen değişikliğiyle yeniden ölç."), Finish("Fiziksel sayaçlar sabit", "Port profili, modül uyumu ve hız anlaşması ayarlarını iki uçta birlikte incele.")])
        ], ["max-power-nic-link", "max-power-speed-duplex"]),

        new("link-flap", Nic, "Arayüz aralıklı olarak düşüp geliyor", "Olayın fiziksel portta mı, mantıksal arayüzde mi başladığını bul.",
        [
            new("events", "Port geçişlerini olay saatiyle eşleştir", "Son kesinti saatinde Gaia ve switch port loglarında carrier değişimini ara. Fiziksel portu, VLAN’ı ve bond üyeliğini kaydet.", "network.if",
                [Go("Fiziksel link geçişi var", "correlate"), Finish("Fiziksel link sabit", "Küme rolü, STP ve bond üye durumunu aynı saat aralığında incele.")]),
            new("correlate", "Geçişin görüldüğü ilk ucu belirle", "İki uçtaki log saatlerini eşitle. Optik sinyal ve hata örneklerini port olayından hemen önceki dönemle karşılaştır.", null,
                [Finish("Tek port önce bozuluyor", "İlk bozulan portun kablo, optik ve fiziksel sayaçlarını önceliklendir."), Finish("Birden çok port aynı anda düşüyor", "Ortak switch, güç veya bakım olayını cihaz açılış saatiyle eşleştir.")])
        ], ["max-power-carrier", "max-power-nic-errors"]),

        new("pause-frames", Nic, "Link açık ama Ethernet pause artıyor", "Alıcı baskısı, komşu kuyruk ve fiziksel hata kanıtını ayır.",
        [
            new("pause", "Pause yönünü ve kuyruk artışını karşılaştır", "İki uçta aynı yük aralığında RX/TX pause değişimini, CRC’yi ve arayüz drop sayılarını karşılaştır.", null,
                [Go("Pause artışı gecikmeyle örtüşüyor", "direction"), Finish("Pause artışı yok", "RX ring, switch çıkış kuyruğu ve uç cihaz yükü için aynı örneği karşılaştır.")]),
            new("direction", "Baskıyı başlatan alıcıyı bul", "Pause üreten taraftaki port ve kuyrukları, bağlantının iki yönünde paket hızıyla eşleştir.", null,
                [Finish("Darboğaz belirli alıcıda", "O alıcının kuyruk doluluğu ve işleme yükünü belgeleyip değişiklik öncesi yeniden örnekle."), Finish("Pause yayılıyor veya yön belirsiz", "Komşu atlamalarda kuyruk ve pause yönünü birlikte izle, ilk etkilenen atlamayı belirle.")])
        ], ["max-power-nic-errors", "max-power-flow-control"]),

        new("bond-imbalance", Nic, "Bond kapasitesi beklenenden düşük", "Üye kaybını portlar arası trafik dağılımından ayır.",
        [
            new("members", "Bond üyelerini ve karşı LAG’i doğrula", "İki uçta etkin üyeleri, anlaşma durumunu ve toplam kapasiteyi karşılaştır. Tek akış ölçümünü çok akışlı ölçümden ayır.", "network.if",
                [Finish("Bir üye etkin değil", "İlgili üyenin fiziksel linkini, karşı LAG üyeliğini ve iki uçtaki olay kayıtlarını doğrula."), Go("Tüm üyeler etkin", "hash")]),
            new("hash", "Yükün üyelere dağılımını ölç", "Aynı zaman aralığında üye başına bayt ve paket farkı al. Tek ağır akış ile benzer yöne giden çok akışı ayrı değerlendir.", null,
                [Finish("Bir üye tek veya az sayıda ağır akış taşıyor", "Uygulama kapasite ölçümüne akış sayısını ekle ve portların toplam kapasitesiyle ayrı raporla."), Finish("Dağılım dengeli", "Uç cihaz, VPN ve firewall işlem yolunu aynı yük altında karşılaştır.")])
        ], ["max-power-bonding", "max-power-load-shape"]),

        new("stp-events", Network, "Switch değişiminden sonra kısa kesintiler var", "STP yakınsamasını fiziksel link sorunundan ve rotadan ayır.",
        [
            new("topology", "Kesinti saatinde STP topolojisine bak", "İlgili VLAN’da kök bridge, değişen port rolü ve yeniden yakınsama zamanını switch kayıtlarında bul.", null,
                [Go("Kök veya port rolü değişiyor", "port"), Finish("Aynı anda STP olayı yok", "Link, bond ve rota değişimlerini aynı zaman damgasıyla doğrula.")]),
            new("port", "Değişikliği başlatan portu belirle", "İki komşuda aynı VLAN’ın BPDU ve topoloji bildirimlerini incele. Uplink, erişim portu ve native VLAN rolünü eşleştir.", null,
                [Finish("Değişiklik tek porttan başlıyor", "Port zincirini ve beklenen STP rolünü ağ ekibine olay saatleriyle aktar."), Finish("Değişiklik birden çok VLAN’da", "Ortak kök değişimini, switch yeniden başlamasını ve uplink olaylarını birlikte incele.")])
        ], ["max-power-stp-root", "max-power-stp-capture"]),

        new("route-oscillation", Network, "Varsayılan rota veya sonraki atlama değişiyor", "Yolun değiştiği anı bul ve geri dönüş yoluyla karşılaştır.",
        [
            new("route", "Rota seçimlerini iki zaman diliminde karşılaştır", "Normal durum ile kesinti anında hedefin en özel rotasını, varsayılan rotaları, metriği ve çıkış arayüzünü kaydet.", "network.routes",
                [Go("Sonraki atlama olay sırasında değişiyor", "neighbor"), Finish("Rota sabit", "Karşı uçta dönüş rotasını karşılaştır. Sabit yönlendirmede port veya uygulama davranışını incele.")]),
            new("neighbor", "Rota değişikliğiyle komşu olayını eşleştir", "Aynı saatte komşuluk, izleme ve port olaylarına bak. Eş maliyetli rotayı beklenmedik değişimden ayır.", null,
                [Finish("Komşuluk veya link olayla birlikte değişiyor", "Yönlendirme protokolü ve port kayıtlarını değişen sonraki atlamayla eşleştir."), Finish("Komşuluk sabit", "Statik rota önceliğini ve varsa bağlama özgü yol seçimini doğrula.")])
        ], ["max-power-route-consistency", "network.bgp", "network.ospf"]),

        new("asymmetric-path", Network, "Trafik tek yönde geçiyor veya ICMP Redirect görülüyor", "Aynı akışı iki yönde takip ederek asimetrik rotayı kanıtla.",
        [
            new("route", "Gidiş ve dönüş rotalarını çıkar", "İki uçta aynı test saati için sonraki atlamaları yaz. NAT varsa yönlere göre çevrilmiş adresi de kaydet.", "network.routes",
                [Go("Dönüş başka arayüz veya cihazdan geçiyor", "evidence"), Finish("Yönler aynı yolu izliyor", "İki noktadaki paket kaydını ve dönüş trafiğine uygulanan firewall/NAT kuralını karşılaştır.")]),
            new("evidence", "Dönüş paketinin son görüldüğü noktayı bul", "Sınırlı bir PCAP’te dönüş paketi ve varsa ICMP Redirect gönderen yönlendiriciyi gerçek akışla eşleştir.", null,
                [Finish("Dönüş durumsal geçişi atlıyor", "Rota, NAT ve firewall kayıtlarını aynı akış kimliğiyle belgeleyip beklenen simetriyi doğrula."), Finish("Dönüş farklı ancak tasarımla uyumlu", "Durum bilgisinin iki yolda da nasıl işlendiğini doğrula ve paketin kaybolduğu noktayı ölç.")])
        ], ["max-power-asymmetric", "max-power-path-hop-inventory"]),

        new("arp-capacity", Network, "Yeni IP’lere erişim yok, bilinen komşular çalışıyor", "ARP komşuluk kapasitesini VLAN ve Layer 2 erişiminden ayır.",
        [
            new("neighbors", "Komşuluk tablosunun doluluğunu ve hataları incele", "Olay anında aynı cihaz bağlamında ARP kayıtlarının miktarına, çözülemeyen komşulara ve overflow kayıtlarına bak.", null,
                [Go("Overflow veya doluluğa bağlı artış var", "scope"), Finish("Tek VLAN veya birkaç IP etkileniyor", "İki uçta ARP istek/yanıtını, VLAN ve IP sahipliğini karşılaştır.")]),
            new("scope", "Artışın kapsamını çıkar", "Arayüz ve VLAN bazında yeni komşuların hangi ağdan geldiğini belirle. Ani giriş artışı ile normal ağ büyümesini ayır.", null,
                [Finish("Bir segment baskın", "O segmentteki ağ ve komşuluk davranışını doğrula. Daha sonra cihaz ve sürüme uygun kapasiteyi değerlendir."), Finish("Artış ağ geneline yayılmış", "Mevcut doluluk, büyüme hızı ve cihaz kapasitesini birlikte belgeleyin.")])
        ], ["max-power-arp-occupancy", "max-power-arp-overflow", "max-power-arp-sizing"]),

        new("vlan-mismatch", Nic, "Sadece bir VLAN geçmiyor veya etiket hatası var", "Etiketli, native ve beklenmeyen çerçeveleri doğru noktada ayır.",
        [
            new("ports", "Fiziksel port ve VLAN nesnesini karşılaştır", "Beklenen VLAN kimliğini, fiziksel portu ve karşı trunk izinlerini yaz. Bond varsa her üyenin port profilini doğrula.", "network.if",
                [Go("VLAN eksik veya etiket uyuşmazlığı şüpheli", "tag"), Finish("Port ve VLAN eşleşiyor", "O VLAN’ın ARP, rota, MTU ve politika kanıtını ayrı incele.")]),
            new("tag", "Çerçevenin hangi etiketle ulaştığını doğrula", "Gerçek fiziksel girişte sınırlı örnek al. NIC VLAN offload’unun yakalama noktasındaki etiketi nasıl gösterebildiğini hesaba kat.", null,
                [Finish("Etiket yok veya farklı", "Access/trunk/native eşleşmesini ve hata veren üyenin profilini karşı tarafla karşılaştır."), Finish("Etiket doğru ve girişte görülüyor", "Mantıksal arayüzde rota ve kuralı karşılaştır. Bir sonraki gözlem noktasını doğrula.")])
        ], ["max-power-vlan-unknown", "max-power-capture-vlan", "max-power-capture-native"]),

        new("intermittent-peak", Performance, "Sorun aralıklı ve anlık kontroller temiz", "Olay öncesi ve sırasındaki CPU, NIC ve trafik örneklerini hizala.",
        [
            new("timeline", "Olayın zaman çizelgesini oluştur", "Başlangıç, bitiş, yön ve etkilenen uygulamaları belirle. CPView geçmişi veya saklanan performans örneklerinde aynı aralığı aç.", null,
                [Go("Ölçümde kısa bir pik bulundu", "align"), Finish("Olay aralığına veri düşmemiş", "Bir sonraki olay için kısa aralıklı CPU, paket hızı, port ve gecikme örnekleri planla.")]),
            new("align", "Gecikmeden önce yükselen metriği bul", "CPU türü, port kaybı, yeni oturum hızı ve değişiklik olaylarını aynı grafikte karşılaştır.", null,
                [Finish("Port/kuyruk artışı önce başlıyor", "Fiziksel ağ ve kuyruk akışına geç. Yoğun ve normal aralığın örneklerini kaydet."), Finish("CPU/politika artışı öne çıkıyor", "Çekirdek yükü, işlem yolu veya politika zamanlaması akışında olayı daralt.")])
        ], ["max-power-observability", "max-power-sar-timeline"]),

        new("single-flow", Performance, "Tek akış yavaş ama toplam throughput iyi", "Tek bağlantı sınırını genel cihaz kapasitesiyle karıştırmadan ölç.",
        [
            new("shape", "Tek akışı çok akışlı ölçümle karşılaştır", "Aynı uç ve yönde RTT, paket boyutu, yeniden iletim ve taşıma protokolünü kaydet. Uç cihazların CPU ve disk sınırını kontrol et.", null,
                [Go("Yalnız tek akışta sınır var", "core"), Finish("Çok akışlı toplam hız da düşük", "Paket hızı, SecureXL yolu ve NIC kaybını aynı trafik profili için ölç.")]),
            new("core", "Akışın CPU ve kuyruk dağılımını gözle", "Olay örneğinde CPU çekirdeği, worker ve NIC üyesini karşılaştır. Ölçüm zamanı boyunca aynı uçlar kullanılmalı.", "workbook.performance-problems.f9",
                [Finish("Bir çekirdek ya da üye doygun", "Akış başına ve toplam kapasiteyi ayrı raporla. O model ve sürümün desteklediği yük dağılımını doğrula."), Finish("Çekirdek ve üye doygun değil", "TCP pencere/RTT, retransmission ve uygulama uç noktasını incele.")])
        ], ["max-power-load-shape", "max-power-worker-skew"]),

        new("pps-bottleneck", Performance, "Mbps düşükken cihaz paket hızına takılıyor", "Bayt hacmi, paket hızı ve yeni oturum işini ayrı değerlendir.",
        [
            new("traffic", "Paket boyutu ve paket hızını ölç", "Aynı dönem için PPS, Mbps, ortalama paket boyutu ve yeni bağlantı hızını kaydet. Sorun anını normal örnekle karşılaştır.", null,
                [Go("Küçük paket/PPS piki var", "cpu"), Finish("Paket hızı normal", "Yeni bağlantı, blade veya disk yüküne ait zaman serisini kontrol et.")]),
            new("cpu", "PPS piki sırasında CPU türünü ayır", "Paket işleyen CPU’lar, SoftIRQ ve worker kullanımını aynı aralığa hizala.", "system.cpu.read",
                [Finish("SoftIRQ/SND baskısı var", "Kuyruk dağılımını ve NIC drop farkını al."), Finish("Worker veya kullanıcı alanı öne çıkıyor", "İşlem yolu, blade ve yeni oturum hızını karşılaştır.")])
        ], ["max-power-load-shape", "max-power-cpu-top", "max-power-corexl-model"]),

        new("rx-queue", Nic, "Multi-Queue açıkken RX düşüşü sürüyor", "Kuyruk etkinliği ile trafiğin gerçekten kuyruklara dağılıp dağılmadığını ayır.",
        [
            new("queues", "Etkilenen portun Multi-Queue durumunu doğrula", "Port, NIC sürücüsü, etkin kuyruk sayısı ve dağılımını kaydet. Çıktı kapsamını cihaz bağlamına göre doğrula.", "max-power-mq-current",
                [Go("Kuyruklar etkin", "drops"), Finish("Beklenen kuyruklar etkin değil", "Model ve sürüm desteğini, bağlı SND kaynaklarını ve port tanımını güncel üretici rehberinde doğrula.")]),
            new("drops", "RX sayaç artışını kuyruk yoğunluğuyla karşılaştır", "Aynı aralıkta iki ölçüm al. RX drop/overrun, çekirdek ve port başına yükü karşılaştır.", "workbook.performance-problems.f13",
                [Finish("Düşüş bir port veya kuyrukta yoğun", "Kuyruk başına trafiği, interrupt dağılımını ve driver sayaçlarını aynı dönemde incele."), Finish("Kayıp diğer portlarda da görülüyor", "Paket hızı, komşu cihaz kuyrukları ve eşzamanlı olayları karşılaştır.")], CompareSamples: true)
        ], ["max-power-mq-overview", "max-power-mq-drop-followup"]),

        new("queue-delay", Nic, "Yük altında gecikme büyüyor, kayıp düşük", "Bufferbloat ve geçici kuyruklanmayı normal RTT’den ayır.",
        [
            new("delay", "Boş ve yüklü bağlantının gecikmesini ölç", "Aynı ölçüm uçları arasında boş ve yüklü RTT, değişkenlik ve throughput’u kaydet. Yükün yönünü yaz.", null,
                [Go("Yük altında gecikme yükseliyor", "queue"), Finish("Yükle düzenli ilişki yok", "Uçtan uca gecikmeyi uygulama, DNS ve rota olayına göre ayrı ölç.")]),
            new("queue", "Gecikmenin başladığı kuyruğu belirle", "NIC ring, ilk switch çıkış kuyruğu ve WAN darboğazında aynı aralığa ait sayaçları karşılaştır.", null,
                [Finish("Kuyruk artışı belirli bir noktada", "Gecikme ve kaybı birlikte raporla. Kuyruk değişikliğini eşdeğer yükle ve dönüş planıyla değerlendir."), Finish("NIC ve switch kuyrukları artmıyor", "WAN yönü ve uygulama uçlarındaki kuyruk, CPU ve disk etkisini incele.")])
        ], ["max-power-ring-bloat", "max-power-all-rings"]),

        new("softirq-hot-core", Performance, "Bir CPU çekirdeğinde SoftIRQ yükü çok yüksek", "Interrupt yoğunluğunu firewall worker yükünden ayır.",
        [
            new("cpu", "Yoğun çekirdeğin yaptığı işi doğrula", "Olay aralığında çekirdek başına kullanıcı, sistem ve SoftIRQ payını karşılaştır.", "system.cpu.read",
                [Go("SoftIRQ veya SND belirgin", "interrupts"), Finish("Worker ya da süreç baskın", "CoreXL worker dağılımı veya ilgili blade ve daemon akışına geç.")]),
            new("interrupts", "Yükü NIC ve kuyruğa eşleştir", "Aralıklı IRQ/SoftIRQ farkını port ve kuyruklara bağla. Aynı anda RX sayaçlarının değişimini kaydet.", null,
                [Finish("Tek NIC veya kuyruk ağırlıklı", "Multi-Queue, sürücü ve geçerli affinity durumunu belgeleriyle doğrula."), Finish("Yük portlara yayılmış", "Toplam paket hızı ve fiziksel çekirdek kapasitesini önceki sağlıklı örnekle karşılaştır.")])
        ], ["max-power-irq-detail", "max-power-softirq", "max-power-corexl-model"]),

        new("worker-skew", Performance, "CoreXL worker yükleri dengesiz", "Ağır akış, dinamik dengeleme ve affinity durumunu ayrı değerlendir.",
        [
            new("workers", "Worker başına yük ve bağlantı dağılımını al", "Yoğun saatlerde bağlantı adediyle CPU yükünü birlikte karşılaştır. Birkaç büyük akışın etkisini kontrol et.", "workbook.performance-problems.f9",
                [Go("Aynı worker sürekli yüksek", "placement"), Finish("Yük farklı worker’lara kayıyor", "Kısa sıçramaları sürekli dengesizlikten ayır ve örnekleme aralığını uzat.")]),
            new("placement", "Geçerli dengeleme ve CPU atamasını incele", "Sürüm desteğine göre dengeleme durumu, fiziksel CPU kardeşleri ve elle atanmış worker/daemon çekirdeklerini karşılaştır.", null,
                [Finish("Yerleşim veya örtüşme aynı çekirdekte", "Çakışan rolleri ve fiziksel CPU topolojisini kaydet. Kalıcı değişiklikten önce aynı yükte karşılaştırma planla."), Finish("Dengesizlik belirli akışlarla ilişkili", "Akış başına kapasiteyi ayrı ölç ve desteklenen güncel ağır akış işleme seçeneklerini doğrula.")])
        ], ["max-power-worker-skew", "max-power-dynamic-balancing", "max-power-affinity-case"]),

        new("smt-capacity", Performance, "Çekirdek sayısı arttı ama kapasite artmadı", "Fiziksel çekirdek, mantıksal kardeş ve işleme dağılımını ayrı değerlendir.",
        [
            new("inventory", "Modeli ve CPU topolojisini kaydet", "Fiziksel işlemci, mantıksal kardeşler, SND/worker sayısı ve lisans bağlamını doğrula. Değişiklik öncesi profili aç.", "system.asset",
                [Go("İş yükleri aynı fiziksel çekirdekte örtüşüyor", "workload"), Finish("CPU yerleşimi benzer", "PPS, session rate ve NIC kapasitesinin aynı yükle sınanıp sınanmadığını karşılaştır.")]),
            new("workload", "VPN, NIC ve firewall CPU yüklerini ayır", "Aynı anda yüksek olan rolleri ve önceki ölçümlerin paket boyutu/akış sayısını karşılaştır.", null,
                [Finish("VPN veya SND baskısı artmış", "Şifreleme ve paket işleme yükünü ayrı raporla. Mevcut model için desteklenen yerleşimi kontrol et."), Finish("Süreç veya bellek baskısı eşlik ediyor", "Bellek ve swap farkını olayla eşleştir. CPU topolojisi değişimini tek etken saymadan karşılaştır.")])
        ], ["max-power-cache-numa", "max-power-hyperspect-scaling", "max-power-hyperspect-vpn"]),

        new("nic-driver-regression", Nic, "Yükseltme veya NIC değişimi sonrası port hataları başladı", "Daha önce çalışan NIC davranışını yeni sürüm ve sürücüyle karşılaştır.",
        [
            new("compare", "Arayüz ve cihaz envanterini karşılaştır", "Yeni sürüm, NIC modeli, sürücü ve port durumunu son sağlıklı ölçümle karşılaştır. Hatanın hangi portta başladığını belirle.", "system.version",
                [Go("Port ve sürücü değişimiyle örtüşüyor", "driver"), Finish("Hata eş zamanlı birden fazla cihazda", "Ortak switch, trunk ve yük değişimini aynı saatle karşılaştır.")]),
            new("driver", "Sayaç türü ve NIC uyumluluğunu doğrula", "İki uçtaki driver hata, CRC, no-buffer ve pause artışını aynı trafik aralığında karşılaştır. NIC modelini mevcut sürümün üretici desteğiyle eşleştir.", null,
                [Finish("Hata fiziksel veya karşı portta", "İlgili linkin iki ucunu ve hataların başlangıç saatini kaydet."), Finish("Yalnız yeni driver veya NIC’te tekrarlanıyor", "Model, sürüm, sürücü ve sayaç farkı ile uyumluluk kaydını destek talebine ekle.")])
        ], ["max-power-nic-driver", "max-power-nic-errors"]),
        .. TrafficAndOperationsScenarios()
    ];
}
