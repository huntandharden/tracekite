using TraceKite.Application;
using System.IO;

namespace TraceKite.Desktop;

internal sealed record TriageOutcome(string Label, string? NextStep, string? Conclusion);

internal sealed record TriageStep(string Id, string Title, string Instruction, string? EntryId, TriageOutcome[] Outcomes, bool CompareSamples = false);

internal sealed partial record TriageWorkflow(string Id, string Topic, string Title, string Description, TriageStep[] Steps,
    string[]? References = null)
{
    private static TriageOutcome Go(string label, string step) => new(label, step, null);
    private static TriageOutcome Finish(string label, string conclusion) => new(label, null, conclusion);

    public static IReadOnlyList<TriageWorkflow> All { get; } = Validate(
    [
        new("link", "Ağ ve yönlendirme", "Bir hedefe erişilemiyor", "Önce fiziksel bağlantıyı, sonra seçilen rotayı ve dönüş yolunu kontrol et.",
        [
            new("interface", "Arayüz durumunu kontrol et", "Sorunlu ağın fiziksel ve mantıksal arayüzünü bul. Bağlantı durumunu ve adresi beklenen değerlerle karşılaştır.", "network.if",
            [
                Go("Arayüz çalışıyor", "route"),
                Finish("Arayüz kapalı veya adres yanlış", "Cihaz ve karşı switch portunun durumunu birlikte doğrula. Port, VLAN ve adres eşleşmesini düzeltme öncesi kaydet.")
            ]),
            new("route", "Hedefe giden rotayı kontrol et", "En özel eşleşen rotayı, çıkış arayüzünü ve sonraki atlamayı doğrula. Beklenmedik varsayılan rota, çift çıkış veya yakınsama belirtisi ara.", "network.routes",
            [
                Finish("Rota eksik veya yanlış yöne gidiyor", "Beklenen sonraki atlamayı yönlendiriciyle karşılaştır. Statik rota, dinamik yönlendirme ve varsa gerçek VS bağlamını incele."),
                Go("Gidiş rotası beklenen yönde", "return")
            ]),
            new("return", "Dönüş yolunu doğrula", "İki uçtan aynı akışın gidiş ve dönüş yönünü karşılaştır. ARP, STP veya ICMP Redirect bulgularını olay saatiyle eşleştir.", null,
            [
                Finish("Dönüş yolu farklı", "Akışı iki yönlü paket kaydıyla belgeleyip asimetrik rotayı yönlendirme ekibiyle incele."),
                Finish("Yollar tutarlı ya da kanıt yetersiz", "Firewall ve NAT akışını aç. Gerekirse aynı akışın sınırlı bir PCAP kaydını Dosyalar ve PCAP bölümünde incele.")
            ])
        ]),
        new("slow", "Performans ve QoS", "Cihaz yavaş veya kapasiteye ulaşıyor", "CPU, çalışan çekirdekler ve ağ işleme yolu arasında ayrım yap.",
        [
            new("cpu", "CPU yükünü örnekle", "Olay sırasında çekirdek başına kullanım ve boşta kalma oranlarına bak. Tek bir anlık örneği sürekli darboğaz olarak yorumlama.", "system.cpu.read",
            [
                Go("CPU veya tek çekirdek doygun", "workers"),
                Go("CPU’da belirgin baskı yok", "memory")
            ]),
            new("workers", "CoreXL yük dağılımını karşılaştır", "Worker’lar arasında eşzamanlı bağlantı ve işlem yükü farkına bak. SND/IRQ ile worker’ı, mantıksal ve fiziksel çekirdekleri ayrı değerlendir.", "workbook.performance-problems.f9",
            [
                Go("Bir worker ya da trafik yolu öne çıkıyor", "path"),
                Finish("Worker yükü dengeli", "CPView ve IRQ sayaçlarını aynı aralıkta karşılaştır. Ring boyutu veya affinity değiştirmeden önce NIC ve komşu port sayaçlarını incele.")
            ]),
            new("path", "SecureXL işlem yolu sayaçlarını karşılaştır", "İki örnek arasında Firewall Path’e yönlendirme nedenlerinin değişimine bak. PPS, MTU, çalışan blade ve olay saati ile eşleştir.", "max-power-path-violations",
            [
                Finish("İlgili sayaçlar olay anında artıyor", "Artan sayaçla ilgili akışı sınırla. Fragmentasyon, TLS/inspection ve trafik profili kanıtını topla; güvenlik politikasını değiştirmeden önce nedenini doğrula."),
                Finish("Sayaçlar açıklamıyor", "Aynı akışı iki uçla tekrarla. NIC kaybı, tek akış darboğazı ve komşu cihaz kapasitesini ayrı ayrı incele.")
            ], CompareSamples: true),
            new("memory", "Bellek baskısını kontrol et", "Serbest bellek, geri kazanılabilir önbellek ve swap kullanımını ayır. Sürekli sayfalama olup olmadığını geçmiş sayaçlarla karşılaştır.", "system.memory.read",
            [
                Finish("Bellek baskısı süreklilik gösteriyor", "Süreç RSS, aktif bağlantı sayısı ve swap değişimini aynı zaman aralığında kaydet."),
                Finish("CPU ve bellek bulgusu yok", "Ağ kaybı ve NIC akışına geç. Gecikme ve kaybı aynı test yüküyle iki uçtan karşılaştır.")
            ])
        ]),
        new("loss", "Fiziksel ağ ve NIC", "Paket kaybı veya RX hatası var", "Kayıp türünü ayır ve kuyruk ayarı düşünmeden önce hangi portta başladığını bul.",
        [
            new("counters", "Arayüz sayaçlarını iki kez ölç", "Aynı portta RX-ERR, RX-DRP ve RX-OVR farkını aynı yük altında karşılaştır. Tek bir birikimli değer arıza zamanı göstermez.", "workbook.performance-problems.f13",
            [
                Finish("Hata veya carrier artıyor", "Optik/kablo, FEC, duplex ve karşı switch portunu karşılaştır. İki uçtan olay saati ve artış miktarını kaydet."),
                Go("Drop/overrun artıyor ve link kararlı", "queue"),
                Finish("Sayaçlar artmıyor", "Kaybı iki uçtan tekrar ölç. Asimetrik yol, VLAN ve upstream kuyrukları için Ağ ve yönlendirme akışını kullan.")
            ], CompareSamples: true),
            new("queue", "Kuyrukların dağılımını kontrol et", "Desteklenen arayüzlerde fiilî Multi-Queue dağılımını ve kullanımını SND/IRQ yüküyle karşılaştır. Sözdizimi ve çıktı cihaz sürümüne bağlıdır.", "max-power-mq-current",
            [
                Finish("Yük bir kuyruğa veya SND’ye yığılmış", "IRQ, sürücü ve NIC ring sayaçlarını aynı periyotta topla. Sürücü desteği ve ölçülen gecikme ile tahsis seçeneklerini değerlendir."),
                Finish("Kuyruklar açıklamıyor", "Trunk/native VLAN, RX missed/no-buffer ve upstream mikro patlamaları ayrı incele.")
            ])
        ]),
        new("cluster", "ClusterXL ve HA", "Küme üyesi sorunlu veya failover oldu", "Üye durumundan kritik aygıtlara ve senkronizasyon kanıtına ilerle.",
        [
            new("members", "Üye durumunu oku", "Üyenin Active, Standby veya Down durumunu beklenen topolojiyle karşılaştır. Diğer üyede aynı saatte kontrol et.", "cluster.state",
            [Go("Bir üye beklenmedik durumda", "pnotes"), Go("Üyeler doğru rolde, kesinti sürüyor", "interfaces")]),
            new("pnotes", "Kritik aygıtları ve PNOTE’ları oku", "Beklenen durumdan farklı aygıt ve notları failover zamanıyla eşleştir. Aynı olayın karşı üyedeki kaydını ara.", "cluster.pnotes",
            [Finish("Bir PNOTE veya aygıt öne çıkıyor", "İlgili alt sistemi ve olay zamanını kaydet. Üye veya güvenlik grubu rolüne göre aynı kanıtı diğer üyeden al."),
             Go("PNOTE açıklamıyor", "interfaces")]),
            new("interfaces", "Küme arayüzlerini karşılaştır", "Sync, izlenen ve beklenen bağlantıları karşılaştır. Aynı VLAN ve portta link/sayaç değişimi ara.", "cluster.interfaces",
            [Finish("Arayüz veya sync farkı var", "İki uçta link ve sync sayaçlarını aynı aralıkta tekrar al. VLAN, CCP ve üyeler arası yol farkını incele."),
             Finish("Arayüzler tutarlı", "Olay anındaki HA istatistikleri, sync kayıpları ve politikayı karşılaştır.")])
        ]),
        new("policy", "Firewall, bağlantı ve NAT", "Trafik firewall veya NAT’ta takılıyor", "Doğru politikayı ve bağlantı tablosunu doğrula, ardından tek akışa in.",
        [
            new("policy", "Yüklü politikayı doğrula", "Beklenen paket adı, hedef üye ve yükleme saatini olay saatiyle karşılaştır.", "fw.policy.read",
            [Finish("Politika veya yükleme saati uyuşmuyor", "İlgili yönetim paketi ile hedef gateway’i eşleştir. Son yükleme kaydını incele."),
             Go("Politika doğru", "connections")]),
            new("connections", "Bağlantı tablosu özetini al", "Aktif ve tepe bağlantı sayılarını kapasite ve aynı zaman aralığındaki trafik ile kıyasla.", "workbook.performance-problems.f4",
            [Finish("Oturum tablosu baskısı var", "Yeni oturum hızı, bellek ve süre aşımı davranışını karşılaştır; kapasiteyi değiştirmeden önce yük kaynağını belirle."),
             Go("Tablo baskısı görünmüyor", "flow")]),
            new("flow", "Tek akışta yön, kural ve NAT’ı eşleştir", "Olay saati, kaynak, hedef, servis ve NAT öncesi/sonrası adresleri kaydet. İki yönde eşleşen kuralı ve çıkış rotasını incele.", null,
            [Finish("Kural ya da NAT farkı bulundu", "Farkı log veya paket kaydıyla belgeleyip ilgili kural ve nesnenin kapsamını incele."),
             Finish("Eşleşme beklenen gibi", "Olayı iki gözlem noktasından yakala ve paketin görüldüğü son noktayı belirle.")])
        ]),
        new("vpn", "VPN", "VPN tüneli açılmıyor veya yavaş", "IKE bulgusunu veri trafiği, rota ve MTU sorunlarından ayır.",
        [
            new("ike", "IKE sayaçlarını kontrol et", "Hata veya yeniden deneme artışını tünel eşi ve olay saatiyle ilişkilendir. Toplam sayaç artışının hangi eşi etkilediğini ayrıca doğrula.", "vpn.ike.read",
            [Finish("IKE görüşme hatası artıyor", "İki uçta zaman, kimlik, sertifika ya da teklif uyumu ve eşin erişilebilirliğini karşılaştır."),
             Go("Tünel açık ama trafik sorunlu", "mtu")]),
            new("mtu", "Tünel içi yön ve paket boyutunu incele", "Seçiciler, karşı uç rotası ve NAT beklentisini karşılaştır. Küçük paketlerin geçtiği, büyük paketlerin takıldığı örnekte PMTUD ve MSS davranışını ölç.", null,
            [Finish("Büyük paketlerde sorun tekrarlanıyor", "Tünel ek başlıklarını ve iki yönde ICMP geri dönüşünü belgeleyip MTU/MSS hesabını doğrula."),
             Finish("Boyuta bağlı belirti yok", "Tünel içi gidiş/dönüş rotası ve seçiciler için her iki uçtan aynı akışın kayıtlarını al.")])
        ]),
        new("logs", "Yönetim ve günlükler", "Loglar gelmiyor veya gecikiyor", "Önce gateway’in log hedefine bağlandığını doğrula; yönetim sunucusu kontrollerini doğru cihazda yap.",
        [
            new("gateway", "Gateway log bağlantısını kontrol et", "Beklenen hedefi, bağlantı durumunu ve olay saatini doğrula. Bu kontrol gateway oturumunda çalıştırılır.", "logs.connection.read",
            [Finish("Bağlantı kopuk veya hedef farklı", "Log hedefine rota ve erişimi, SIC durumunu ve olayı izleyen yeniden bağlantı zamanını incele."),
             Go("Gateway bağlantısı açık", "server")]),
            new("server", "Alıcı tarafta teslimi doğrula", "Log sunucusundaki zaman aralığını ve gönderici cihazı eşleştir. Kuyruk, disk ve indeksleme durumunu yönetim sunucusundan karşılaştır.", null,
            [Finish("Kayıt sunucuda oluşmuş", "Görünüm filtresi, saat dilimi ve indeksleme gecikmesini incele."),
             Finish("Kayıt sunucuya ulaşmıyor", "Aynı olayı gateway ve log sunucusu tarafında zaman damgasıyla belgeleyip aktarım hattını incele.")])
        ]),
        new("services", "Sistem ve donanım", "Süreç yeniden başlıyor veya cihaz kararsız", "WatchDog durumu ve kaynak baskısından başla.",
        [
            new("watchdog", "WatchDog süreç durumunu oku", "Beklenmeyen yeniden başlama veya çalışmayan süreç olup olmadığına bak. Sürecin rolünü ve olay saatini kaydet.", "system.watchdog",
            [Finish("Bir süreç tekrar tekrar başlıyor", "İlgili süreç logunu ve zamanını topla. Debug açmadan önce mevcut hatayı ve kaynak baskısını belgeleyin."),
             Go("Süreç durumu olağan", "disk")]),
            new("disk", "Dosya sistemi alanını kontrol et", "Özellikle log ve çalışma alanı bölümlerindeki doluluk ile varsa büyüme hızını karşılaştır.", "system.disk.read",
            [Finish("Disk dolu veya hızla doluyor", "Büyüyen bölümü belirle, log saklama ve mevcut yedekleri kontrol et. Silme kararı öncesi dosya sahipliğini doğrula."),
             Finish("Disk baskısı yok", "Bellek, sensör ve yeniden başlama geçmişini olay zamanıyla birlikte karşılaştır.")])
        ]),
        new("capture", "Paket yakalama ve debug", "Paketin nerede kaybolduğunu bul", "Yakalanacak akışı, gözlem noktalarını ve karşılaştırılacak kanıtı belirle.",
        [
            new("scope", "Tek akışı ve yönü belirle", "Kaynak, hedef, port, protokol ve test saatini not et. NAT öncesi ve sonrası adresleri ayrı yaz. Giriş ve çıkış gözlem yerini seç.", null,
            [Go("Akış ve gözlem yerleri hazır", "compare"), Finish("Akış henüz belirli değil", "Uçtan tekrarlanabilir bir bağlantı seç ve yön/port bilgilerini kaydet. Ardından yakalama kapsamını daralt.")]),
            new("compare", "Yakalanan paketleri karşılaştır", "Dosyalar ve PCAP ekranında aynı yönü, zaman damgasını, TCP bayraklarını veya hata paketlerini karşılaştır.", null,
            [Finish("Bir noktadan sonra paket yok", "Son görüldüğü arayüzü ve zamanı kaydet. İlgili rota, policy veya düşme sayaçlarını o cihazda kontrol et."),
             Finish("Paket çıkıyor ama cevap yok", "Dönüş yolu, karşı uç ve upstream filtreleri iki yönlü kanıtla incele.")])
        ]),
        new("blades", "Blade ve kimlik", "Bir blade çalışmıyor veya performansı etkiliyor", "Etkin özellikleri belirle ve gerekiyorsa IPS sayaçlarına in.",
        [
            new("enabled", "Etkin blade’leri kontrol et", "Sorunlu blade’in doğru gateway ve policy kapsamında etkin olduğunu doğrula.", "blade.enabled.read",
            [Finish("Beklenen blade etkin görünmüyor", "Gateway rolünü, uygulanan policy’yi ve blade durumunu yönetimden doğrula."),
             Go("IPS yükü veya koruma davranışı şüpheli", "ips")]),
            new("ips", "IPS sayaçlarını incele", "Olay saatinde artan sayaçları, trafik hacmini ve varsa koruma/log kaydını karşılaştır.", "blade.ips.read",
            [Finish("Sayaç artışı olayla örtüşüyor", "İlgili koruma ve trafik grubunu belirle. Kapsam değişikliğini risk ve gözlem kanıtıyla değerlendir."),
             Finish("Belirgin IPS bulgusu yok", "Blade iş yükünü ve CPU görünümünü aynı zaman diliminde karşılaştır.")])
        ]),
        new("backup", "Yedek, destek ve lisans", "Yedek işi başarısız oldu", "Yedek durumunu ve cihazdaki mevcut kayıtları kontrol et.",
        [
            new("status", "Son yedekleme durumunu oku", "Son işin durumu ile olay saati ve beklenen hedefi karşılaştır.", "backup.status",
            [Go("Başarılı görünen bir kayıt var", "list"), Finish("İş başarısız ya da çalışmamış", "Yerel disk alanı, hedef erişimi ve iş günlüklerinde son hata zamanını kontrol et.")]),
            new("list", "Cihazdaki yedekleri listele", "Beklenen dosya ve tarihi eşleştir. Uzak hedefte tutulan yedek için ayrı hedef tarafı kanıtı kullan.", "backup.list",
            [Finish("Dosya ve tarih beklenen gibi", "Kurtarma hedefi için gereken sürüm, build ve saklama konumunu belgeleyin."),
             Finish("Beklenen dosya listede yok", "Yedek hedefini ve dosya erişimini doğrula. İş durumu ile saklama konumunu karşılaştır.")])
        ]),
        .. SpecificScenarios()
    ]);

    private static IReadOnlyList<TriageWorkflow> Validate(TriageWorkflow[] workflows)
    {
        var catalog = TroubleshootingCatalog.Entries.ToDictionary(entry => entry.Id, StringComparer.Ordinal);
        var workflowIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var flow in workflows)
        {
            if (!workflowIds.Add(flow.Id) || flow.Id.Length > 32 || flow.Steps.Length == 0 ||
                !TroubleshootingTopic.All.Any(topic => topic.Name == flow.Topic) ||
                flow.References?.Any(id => !catalog.ContainsKey(id)) == true)
                throw new InvalidDataException($"Geçersiz sorun giderme akışı: {flow.Id}");
            var steps = flow.Steps.ToDictionary(step => step.Id, StringComparer.Ordinal);
            foreach (var step in steps.Values)
            {
                if (step.Id.Length > 32 || (step.EntryId is { } id && (!catalog.TryGetValue(id, out var entry) || entry.Query is null)) ||
                    (step.CompareSamples && step.EntryId is null) || step.Outcomes.Length < 2 ||
                    step.Outcomes.Any(result => result.NextStep is { } next
                        ? !steps.ContainsKey(next) || result.Conclusion is not null
                        : string.IsNullOrWhiteSpace(result.Conclusion)))
                    throw new InvalidDataException($"Geçersiz sorun giderme adımı: {flow.Id}/{step.Id}");
            }
        }
        return Array.AsReadOnly(workflows);
    }
}
