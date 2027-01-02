namespace SSMP.Networking.Packet.Data;

internal sealed class ChatMessage : IPacketData {
    internal const int MaxLength = 255;
    internal string Sender { get; set; } = "";
    internal string Text { get; set; } = "";
    public bool IsReliable => true;
    public bool DropReliableDataIfNewerExists => false;

    internal static bool IsValid(string text) {
        if (text.Length is 0 or > MaxLength || text.TrimStart() is "" or ['/', ..]) return false;
        foreach (var c in text) {
            if (char.IsControl(c) || c is '\u2028' or '\u2029') return false;
        }
        return true;
    }

    public void WriteData(IPacket packet) {
        packet.Write(Sender);
        packet.Write(Text);
    }

    public void ReadData(IPacket packet) {
        Sender = packet.ReadString();
        Text = packet.ReadString();
    }
}
