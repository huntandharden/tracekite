namespace TraceKite.Desktop;

public enum CatalogShell { Tümü, Clish, Expert, Rehber }

public sealed record TroubleshootingTopic(string Name, string Guide, string[] Categories)
{
    public bool Includes(string category) => Categories.Length == 0 || Categories.Contains(category, StringComparer.Ordinal);

    public static IReadOnlyList<TroubleshootingTopic> All { get; } =
    [
        new("Tümü", "Bir başlık seçerek ilgili sorguları ve üretici rehberlerini birlikte görün.", []),
        new("Sistem ve donanım", "Sürüm, çalışma süresi ve donanım bilgisiyle başlayın. Ardından yük ve servis durumuna bakın.",
            ["Sistem", "Hardware Information", "FW Health Check Command", "Sheet1"]),
        new("Ağ ve yönlendirme", "Arayüz durumu, rota seçimi, komşuluk ve ISP durumunu inceleyin.",
            ["Ağ ve routing", "Network - Routing Issues", "ISP Redundancy"]),
        new("ClusterXL ve HA", "Önce üyelerin durumunu karşılaştırın. Ardından arayüzler, PNOTE ve senkronizasyon sayaçlarına bakın.",
            ["ClusterXL", "Cluster XL Problems", "ManagementHA-Cluster Problems"]),
        new("Firewall, bağlantı ve NAT", "Etkin politikayı ve bağlantı sayaçlarını kontrol edin. NAT belirtilerini rota ve trafik yönüyle birlikte inceleyin.",
            ["Firewall ve policy", "Bağlantı ve NAT", "NAT Problems", "Traffic Inspection"]),
        new("VPN", "VPN blade ve IKE durumuyla başlayın. Tünelin hangi eşte veya aşamada takıldığını belirleyin.",
            ["VPN", "VPN Problems"]),
        new("Performans ve QoS", "CPU, bellek, disk ve firewall sayaçlarını aynı zaman aralığında karşılaştırın.",
            ["Performans", "Performance Problems", "QoS ThroubleShooting", "Performans ölçümü",
                "CoreXL", "SecureXL", "Multi-Queue ve SMT", "Affinity", "DoS dayanıklılığı"]),
        new("Paket yakalama ve debug", "Trafiğin nerede kaybolduğunu belirlemek için filtre, arayüz ve gözlem noktasını seçin.",
            ["Paket ve debug", "FW Monitor", "CPPCAP", "Debug Management"]),
        new("Blade ve kimlik", "Blade durumunu, güncelleme bilgilerini ve kimlik eşleşmelerini inceleyin.",
            ["Software Blades", "Threat Emulation", "Threat Extraction", "Identity Awareness"]),
        new("Yönetim ve günlükler", "Yönetim süreçlerini ve log bağlantılarını kontrol edin. MDS veya SmartEvent için ilgili çalışma bağlamını belirleyin.",
            ["Management", "Log ve izleme", "MDS ThroubleShooting", "SmartEvent-Reporter Config"]),
        new("VSX ve ölçeklenebilir platformlar", "İşlemden önce sanal sistemi veya güvenlik grubunu belirleyin.",
            ["VSX ve ölçeklenebilir platformlar", "VSX ThroubleShooting"]),
        new("Yedek, destek ve lisans", "Yedek durumunu ve sürüm bilgisini okuyun. Destek ve lisans işlemleri için kaynak kaydını inceleyin.",
            ["Yedek ve destek", "License Settings"]),
        new("Clish ve Expert eşdeğerleri", "Cihazın sürümüne ve kabuğuna göre aynı tanılama amacına hizmet eden komutu seçin.",
            ["Dynamic CLI"]),
        new("Fiziksel ağ ve NIC", "Hız, duplex, RX sayaçları ve ring boyutlarını iki uçtan karşılaştır.", ["Fiziksel ağ ve NIC"]),
        new("Denetim ve betikler", "Denetim sorgularını ve yerel yardımcı komutları, kullanacağınız hedefe göre gözden geçirin.",
            ["CIS", "Scripts", "Incelenecek Komutlar"]),
        new("Sürüm rehberleri", "Check Point sürümüne özgü üretici kaynaklarını açın.", ["Sürüm kaynakları"])
    ];
}
