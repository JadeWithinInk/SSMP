namespace SSMP.Api.Command;

/// <summary>
/// Optional capability interface for commands that provide a description.
/// </summary>
internal interface ICommandWithDescription {
    /// <summary>
    /// The description of this command.
    /// </summary>
    string Description { get; }
}
