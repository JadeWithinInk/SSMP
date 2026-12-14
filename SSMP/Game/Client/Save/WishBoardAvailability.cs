using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using SSMP.Networking.Packet.Data;

namespace SSMP.Game.Client.Save;

internal sealed class WishBoardAvailability {
    private readonly Dictionary<string, int> _indices = new(StringComparer.Ordinal);
    private readonly string _catalog;
    private byte[]? _bits;
    private ulong _sequence;

    internal WishBoardAvailability(IEnumerable<string> names) {
        var ordered = names.OrderBy(name => name, StringComparer.Ordinal).ToArray();
        foreach (var name in ordered) {
            _indices.Add(name, _indices.Count);
        }
        using var hash = SHA256.Create();
        _catalog = Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(string.Join("\0", ordered))));
    }

    internal CoopSaveUpdate? Capture(ulong check, Func<string, bool> available, bool resend) {
        var bits = new byte[(_indices.Count + 7) / 8];
        foreach (var pair in _indices) {
            if (available(pair.Key)) bits[pair.Value / 8] |= (byte) (1 << (pair.Value % 8));
        }
        if (!resend && _bits != null && _bits.SequenceEqual(bits)) return null;
        _bits = bits;
        return new CoopSaveUpdate {
            Kind = CoopSaveUpdateKind.WishBoardAvailability, Key = check, Sequence = ++_sequence,
            StateName = _catalog, Bytes = bits
        };
    }

    internal bool Receive(ulong check, CoopSaveUpdate update) {
        if (check == 0 || update.Key != check || update.Sequence <= _sequence ||
            update.StateName != _catalog || update.Bytes.Length != (_indices.Count + 7) / 8) return false;
        _sequence = update.Sequence;
        _bits = update.Bytes;
        return true;
    }

    internal bool? Available(string name) {
        if (_bits == null || !_indices.TryGetValue(name, out var index)) return null;
        return (_bits[index / 8] & (1 << (index % 8))) != 0;
    }
}
