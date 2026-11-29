using System.Buffers.Binary;
using System.Net;
using System.Text;

namespace TraceKite.Application;

public sealed record PacketCapture(string Format, IReadOnlyList<CapturedPacket> Packets, bool HasMore)
{
    public const int MaxPackets = 50_000;
    public const long MaxFileSize = 128L * 1024 * 1024;

    public static PacketCapture Read(Stream stream, CancellationToken token = default) =>
        new Reader(stream, token).Read();

    private sealed class Reader(Stream stream, CancellationToken token)
    {
        private const int PreviewLength = 512;
        private readonly List<CapturedPacket> packets = [];
        private readonly byte[] header = new byte[24];
        private readonly List<CaptureInterface> interfaces = [];
        private bool little;

        public PacketCapture Read()
        {
            if (stream.Length > MaxFileSize)
                throw new InvalidDataException("Paket inceleyici en fazla 128 MiB boyutunda dosya açabilir.");
            stream.Position = 0;
            ReadHeader(4);
            uint magic = BinaryPrimitives.ReadUInt32BigEndian(header);
            if (magic == 0x0a0d0d0a)
            {
                stream.Position = 0;
                ReadPcapNg();
                return new("PCAPNG", packets, stream.Position < stream.Length);
            }
            if (magic is not (0xa1b2c3d4 or 0xd4c3b2a1 or 0xa1b23c4d or 0x4d3cb2a1))
                throw new InvalidDataException("Dosya PCAP veya PCAPNG biçiminde değil.");
            little = magic is 0xd4c3b2a1 or 0x4d3cb2a1;
            ReadHeader(20);
            if (U16(0) != 2) throw InvalidCapture();
            int link = (int)(U32(16) & 0xffff);
            double units = magic is 0xa1b23c4d or 0x4d3cb2a1 ? 1e9 : 1e6;
            while (stream.Position < stream.Length && packets.Count < MaxPackets)
            {
                token.ThrowIfCancellationRequested();
                ReadHeader(16);
                uint fraction = U32(4);
                if (fraction >= units) throw InvalidCapture();
                ReadPacket(link, 0, U32(8), U32(12), U32(0) + fraction / units, stream.Length);
            }
            return new("PCAP", packets, stream.Position < stream.Length);
        }

        private void ReadPcapNg()
        {
            while (stream.Position < stream.Length && packets.Count < MaxPackets)
            {
                token.ThrowIfCancellationRequested();
                long start = stream.Position;
                ReadHeader(8);
                bool section = BinaryPrimitives.ReadUInt32BigEndian(header) == 0x0a0d0d0a;
                if (section)
                {
                    stream.ReadExactly(header.AsSpan(8, 4));
                    little = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(8)) switch
                    {
                        0x4d3c2b1a => true,
                        0x1a2b3c4d => false,
                        _ => throw InvalidCapture()
                    };
                    interfaces.Clear();
                }
                uint type = U32(0);
                uint size = U32(4);
                long end = start + size - 4;
                if (size < (section ? 28 : 12) || size % 4 != 0 || end > stream.Length - 4)
                    throw InvalidCapture();

                if (section)
                {
                    ReadHeader(12);
                    if (U16(0) != 1) throw InvalidCapture();
                }
                else if (type == 1)
                    ReadInterface(end);
                else if (type is 2 or 3 or 6)
                    ReadPcapNgPacket(type, end);

                stream.Position = end;
                ReadHeader(4);
                if (U32(0) != size) throw InvalidCapture();
            }
        }

        private void ReadInterface(long end)
        {
            Require(end, 8);
            ReadHeader(8);
            int link = U16(0);
            uint snapLength = U32(4);
            double units = 1e6;
            long offset = 0;
            while (stream.Position < end)
            {
                token.ThrowIfCancellationRequested();
                Require(end, 4);
                ReadHeader(4);
                int option = U16(0);
                int length = U16(2);
                if (option == 0)
                {
                    if (length != 0) throw InvalidCapture();
                    break;
                }
                int padded = (length + 3) & ~3;
                Require(end, padded);
                long next = stream.Position + padded;
                if (option == 9 && length == 1)
                {
                    int value = stream.ReadByte();
                    units = (value & 0x80) == 0 ? Math.Pow(10, value) : Math.Pow(2, value & 0x7f);
                }
                else if (option == 14 && length == 8)
                {
                    ReadHeader(8);
                    offset = little ? BinaryPrimitives.ReadInt64LittleEndian(header) : BinaryPrimitives.ReadInt64BigEndian(header);
                }
                stream.Position = next;
            }
            if (interfaces.Count >= 65536) throw InvalidCapture();
            interfaces.Add(new(link, snapLength, units, offset));
        }

        private void ReadPcapNgPacket(uint type, long end)
        {
            Require(end, type == 3 ? 4 : 20);
            ReadHeader(type == 3 ? 4 : 20);
            uint index = type == 3 ? 0 : type == 2 ? U16(0) : U32(0);
            if (index >= interfaces.Count) throw InvalidCapture();
            CaptureInterface adapter = interfaces[(int)index];
            uint original = U32(type == 3 ? 0 : 16);
            uint captured = type == 3 ? Math.Min(original, adapter.SnapLength == 0 ? original : adapter.SnapLength) : U32(12);
            Require(end, ((long)captured + 3) & ~3L);
            double? seconds = type == 3 ? null : ((ulong)U32(4) << 32 | U32(8)) / adapter.Units + adapter.Offset;
            ReadPacket(adapter.Link, (int)index, captured, original, seconds, end);
        }

        private void ReadPacket(int link, int adapter, uint captured, uint original, double? seconds, long end)
        {
            if (captured > original) throw InvalidCapture();
            Require(end, captured);
            long start = stream.Position;
            byte[] preview = new byte[Math.Min((int)captured, PreviewLength)];
            stream.ReadExactly(preview);
            stream.Position = start + captured;
            DateTimeOffset? time = seconds is > -62135596800d and < 253402300799d
                ? DateTimeOffset.UnixEpoch.AddSeconds(seconds.Value) : null;
            packets.Add(CapturedPacket.Decode(packets.Count + 1, time, adapter, link, captured, original, preview));
        }

        private void Require(long end, long size)
        {
            if (size > end - stream.Position) throw InvalidCapture();
        }

        private void ReadHeader(int count) => stream.ReadExactly(header.AsSpan(0, count));
        private ushort U16(int offset) => little ? BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(offset)) :
            BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(offset));
        private uint U32(int offset) => little ? BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(offset)) :
            BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(offset));
        private static InvalidDataException InvalidCapture() => new("Paket dosyasının başlığı veya kayıt uzunluğu geçersiz.");
        private sealed record CaptureInterface(int Link, uint SnapLength, double Units, long Offset);
    }
}

public sealed record CapturedPacket(int Number, DateTimeOffset? Timestamp, int Interface, int LinkType, uint CapturedLength,
    uint OriginalLength, string Source, string Destination, string Protocol, string Info, byte[] Preview)
{
    public string Time => Timestamp?.ToString("HH:mm:ss.ffffff", System.Globalization.CultureInfo.InvariantCulture) ?? "—";

    internal static CapturedPacket Decode(int number, DateTimeOffset? time, int adapter, int link, uint length,
        uint original, byte[] preview)
    {
        ReadOnlySpan<byte> data = preview;
        string from = "—", to = "—", protocol = $"LINKTYPE {link}", info = "";
        int type = 0;
        if (link == 1 && data.Length >= 14)
        {
            from = Mac(data[6..12]);
            to = Mac(data[..6]);
            protocol = "Ethernet";
            type = B16(data[12..]);
            data = data[14..];
            while ((type is 0x8100 or 0x88a8 or 0x9100) && data.Length >= 4)
            {
                int vlan = B16(data) & 0xfff;
                info += $"VLAN {vlan} · ";
                type = B16(data[2..]);
                data = data[4..];
            }
        }
        else if (link is 101 or 228 or 229 && !data.IsEmpty)
            type = (data[0] >> 4) switch { 4 => 0x0800, 6 => 0x86dd, _ => 0 };
        else if (link == 113 && data.Length >= 16)
        {
            type = B16(data[14..]);
            data = data[16..];
            protocol = "Linux SLL";
        }
        else if (link == 276 && data.Length >= 20)
        {
            type = B16(data);
            data = data[20..];
            protocol = "Linux SLL2";
        }

        int next = -1;
        if (type == 0x0800 && data.Length >= 20 && data[0] >> 4 == 4)
        {
            from = new IPAddress(data[12..16]).ToString();
            to = new IPAddress(data[16..20]).ToString();
            protocol = "IPv4";
            int offset = (data[0] & 0x0f) * 4;
            int totalLength = B16(data[2..]);
            if ((B16(data[6..]) & 0x1fff) == 0 && offset >= 20 && offset <= Math.Min(data.Length, totalLength))
            {
                next = data[9];
                data = data[offset..Math.Min(data.Length, totalLength)];
            }
        }
        else if (type == 0x86dd && data.Length >= 40 && data[0] >> 4 == 6)
        {
            from = new IPAddress(data[8..24]).ToString();
            to = new IPAddress(data[24..40]).ToString();
            protocol = "IPv6";
            int payloadLength = B16(data[4..]);
            next = data[6];
            data = data[40..Math.Min(data.Length, 40 + payloadLength)];
            next = SkipIpv6Extensions(next, ref data);
        }
        else if (type == 0x0806)
        {
            protocol = "ARP";
            if (data.Length >= 28 && B16(data[2..]) == 0x0800 && data[4] == 6 && data[5] == 4)
            {
                from = new IPAddress(data[14..18]).ToString();
                to = new IPAddress(data[24..28]).ToString();
                info += B16(data[6..]) switch { 1 => "İstek", 2 => "Yanıt", int op => $"İşlem {op}" };
            }
        }

        if (next is 6 or 17)
        {
            protocol = next == 6 ? "TCP" : "UDP";
            if (data.Length >= 4) info += $"{B16(data)} → {B16(data[2..])}";
            if (next == 6 && data.Length >= 14)
            {
                string[] flags = ["FIN", "SYN", "RST", "PSH", "ACK", "URG", "ECE", "CWR"];
                int bits = data[13];
                info += " " + string.Join(" ", flags.Where((_, bit) => (bits & (1 << bit)) != 0));
            }
        }
        else if (next is 1 or 58)
        {
            protocol = next == 1 ? "ICMP" : "ICMPv6";
            if (data.Length >= 2) info += $"Tip {data[0]} · Kod {data[1]}";
        }
        else if (next >= 0)
            info += $"IP protokol no. {next}";

        return new(number, time, adapter, link, length, original, from, to, protocol, info.TrimEnd(' ', '·'), preview);
    }

    private static int SkipIpv6Extensions(int next, ref ReadOnlySpan<byte> data)
    {
        while (next is 0 or 43 or 44 or 51 or 60)
        {
            if (data.Length < 2) return -1;
            int size = next switch { 44 => 8, 51 => (data[1] + 2) * 4, _ => (data[1] + 1) * 8 };
            if (size > data.Length || (next == 44 && (B16(data[2..]) & 0xfff8) != 0)) return -1;
            next = data[0];
            data = data[size..];
        }
        return next;
    }

    public string Describe()
    {
        var text = new StringBuilder()
            .AppendLine($"Paket {Number}  ·  {Protocol}  ·  {Timestamp?.ToString("O") ?? "Zaman damgası yok"}")
            .AppendLine($"Kaynak {Source}   →   Hedef {Destination}")
            .AppendLine($"Arayüz {Interface}   ·   LINKTYPE {LinkType}   ·   {CapturedLength}/{OriginalLength} bayt")
            .AppendLine(Info).AppendLine();
        if (Preview.Length < CapturedLength)
            text.AppendLine($"İlk {Preview.Length} bayt gösteriliyor.").AppendLine();
        for (int offset = 0; offset < Preview.Length; offset += 16)
        {
            var row = Preview.AsSpan(offset, Math.Min(16, Preview.Length - offset));
            text.Append(offset.ToString("X4")).Append("  ");
            foreach (byte value in row) text.Append(value.ToString("X2")).Append(' ');
            text.Append(' ', 3 * (16 - row.Length) + 1);
            foreach (byte value in row) text.Append(value is >= 32 and < 127 ? (char)value : '.');
            text.AppendLine();
        }
        return text.ToString();
    }

    private static int B16(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadUInt16BigEndian(bytes);
    private static string Mac(ReadOnlySpan<byte> bytes) => Convert.ToHexString(bytes);
}
