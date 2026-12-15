namespace SSMP.Networking;

/// <summary>
/// Enumeration of connection result values.
/// </summary>
internal enum ServerConnectionResult {
    /// <summary>
    /// The client was accepted.
    /// </summary>
    Accepted = 3,
    /// <summary>
    /// The client was rejected for other reasons.
    /// </summary>
    RejectedOther = 2
}
