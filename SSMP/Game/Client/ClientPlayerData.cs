using System.Collections.Generic;
using System.Linq;
using SSMP.Game.Client.Skin;
using SSMP.Internals;
using UnityEngine;

namespace SSMP.Game.Client;

internal class ClientPlayerData {
    internal bool Replaced { get; private set; }

    internal void Join(Dictionary<ushort, ClientPlayerData> players) {
        foreach (var other in players.Values) {
            if (SaveKey.Length > 0 && other.SaveKey == SaveKey || Username.Length > 0 && other.Username == Username) {
                other.Replaced = true;
            }
        }
        players[Id] = this;
    }

    internal static List<ClientPlayerData> InSession(Dictionary<ushort, ClientPlayerData> players) =>
        players.Values.Where(player => !player.Replaced).OrderBy(player => player.Id).ToList();

    public required ushort Id { get; init; }

    public required string Username { get; init; }

    /// <summary>
    /// The key that identifies the player for two-player saves, or an empty string if the server didn't send it.
    /// </summary>
    public string SaveKey { get; init; } = "";

    /// <summary>
    /// The room the player is in, as far as this game has heard, or an empty string while they are in none.
    /// </summary>
    public string Room { get; set; } = "";
    public long LastRoomOrder { get; set; } = long.MinValue;

    public bool IsInLocalScene { get; set; }

    /// <summary>
    /// When an update of this player came last, by Time.unscaledTime: while they are in the room, their game sends
    /// where they are several times a second at the least, whether they move or not (see
    /// ClientManager.StillPositionEvery).
    /// </summary>
    public float HeardAt { get; set; }

    public GameObject? PlayerContainer { get; set; }

    public GameObject? PlayerObject { get; set; }

    internal RemoteMovement Movement { get; } = new();

    public string Skin {
        get;
        set {
            field = value;
            Look = SkinLook.Parse(value);
        }
    } = "";

    internal SkinLook Look { get; private set; }

    public CrestType CrestType { get; set; }
}
