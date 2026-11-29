namespace TraceKite.Application;

internal static class WorkbookCommandPurpose
{
    private static readonly (string Prefix, string Description)[] Purposes =
    [
        ("show version", "Gaia sürümünü ve seçeneğe bağlı olarak build, kernel ve mimariyi görüntüler."),
        ("show uptime", "Cihazın son açılıştan beri çalışma süresini görüntüler."),
        ("show cluster state", "ClusterXL üye durumlarını ve aktif/standby rollerini gösterir."),
        ("show cluster", "ClusterXL üyeleri, arayüzleri veya durum göstergeleri hakkında bilgi okur."),
        ("cphaprob -a if", "ClusterXL arayüzlerinin durumunu ve HA için gerekli bağlantıları listeler."),
        ("cphaprob syncstat", "ClusterXL senkronizasyon sayaçlarını görüntüler."),
        ("cphaprob", "ClusterXL üye, arayüz, PNOTE veya senkronizasyon bilgilerine erişir. Görüntülenen alanı alt komut belirler."),
        ("fw ctl pstat", "Firewall kernel sayaçlarını, bellek kullanımını ve mevcutsa senkronizasyon istatistiklerini görüntüler."),
        ("fw tab -t connections -s", "Firewall bağlantı tablosunun özet sayaçlarını gösterir."),
        ("fw tab", "Seçilen firewall kernel tablosuna erişir. `-s` özet, `-f` biçimlendirilmiş çıktı içindir."),
        ("fw stat", "Firewall’da etkin politika bilgisini görüntüler."),
        ("fwaccel", "SecureXL hızlandırmasına ilişkin durum, sayaç veya kontrol işlemlerine erişir. İşlevi alt komut belirler."),
        ("fwaccel6", "IPv6 trafiğinin SecureXL hızlandırmasına ilişkin duruma veya sayaçlara erişir."),
        ("fw monitor", "Firewall zincirindeki gözlem noktalarında filtreye uyan paketleri yakalar."),
        ("cppcap", "Belirtilen arayüz ve filtreyle Check Point üzerinden paket yakalar."),
        ("tcpdump", "Arayüzde filtreye uyan paketleri görüntüler veya yakalama dosyasına yazar."),
        ("cpstat", "Belirtilen Check Point bileşeninin durum veya istatistiklerini okur. `-f` çıktı kümesini seçer."),
        ("cpwd_admin list", "WatchDog tarafından izlenen Check Point süreçlerini ve durumlarını listeler."),
        ("mdsstat", "Multi-Domain Server ve yönetim alanlarına ait servislerin durumunu görüntüler."),
        ("vsx stat", "VSX ve sanal sistemlerin durumunu veya ayrıntılarını görüntüler."),
        ("vsenv", "Expert komutlarının uygulanacağı sanal sistem bağlamını değiştirir."),
        ("vpn", "VPN bileşeninin tanılama ve yönetim alt komutlarına erişir. İşlem, seçilen alt komut ve parametrelere bağlıdır."),
        ("cpinfo", "Destek için cihaz bilgisi toplar. `-v` seçeneği sürüm bilgisini görüntüler."),
        ("cpstart", "Check Point servislerini başlatır."),
        ("cpstop", "Check Point servislerini durdurur."),
        ("df", "Bağlı dosya sistemlerinin doluluk oranını ve boş alanını gösterir."),
        ("free", "Kullanılan ve kullanılabilir bellek ile swap miktarlarını gösterir."),
        ("netstat", "Seçeneklere bağlı olarak bağlantı, rota veya protokol sayaçlarını gösterir."),
        ("show", "Belirtilen Gaia ayarını veya durum bilgisini Clish üzerinden görüntüler."),
        ("set", "Komutta belirtilen ayarı değiştirir. Hedefi ve değeri çalıştırmadan önce kontrol edin."),
        ("add", "Belirtilen Gaia nesnesini veya yapılandırma kaydını ekler."),
        ("delete", "Belirtilen Gaia nesnesini veya yapılandırma kaydını siler."),
        ("save", "İlgili yapılandırmayı kalıcı depolamaya yazar.")
    ];

    public static string Describe(string command, string title)
    {
        if (command.StartsWith("[Kimlik bilgisi", StringComparison.Ordinal))
            return "Komutun işlevi ve parametreleri kaynak hücrede açıklanır.";
        string firstLine = command.Split('\n', 2)[0].Trim();
        if (firstLine.StartsWith("#!", StringComparison.Ordinal))
            return "Birden fazla adım içeren çalışma kitabı betiği. Her satırın işlevini ve hedefini kaynakta inceleyin.";
        if (firstLine.StartsWith('-'))
            return "CPPCAP komutuna eklenen seçenektir. Kullanım bağlamı çalışma kitabındaki kaynak hücrede yer alır.";
        string? description = Purposes.FirstOrDefault(item => firstLine.Equals(item.Prefix, StringComparison.OrdinalIgnoreCase) ||
            firstLine.StartsWith(item.Prefix + " ", StringComparison.OrdinalIgnoreCase)).Description;
        if (description is not null)
            return description;
        return firstLine.StartsWith(title, StringComparison.OrdinalIgnoreCase)
            ? "Bu sözdizimi için kaynak hücrede ayrı bir işlev notu bulunmuyor."
            : "";
    }
}
