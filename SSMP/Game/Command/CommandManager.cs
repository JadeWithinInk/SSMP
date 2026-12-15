using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using SSMP.Api.Command;

namespace SSMP.Game.Command;

/// <summary>
/// Abstract base class for client-side command managers.
/// </summary>
internal abstract class CommandManager<TCommand> where TCommand : ICommand {
    /// <summary>
    /// Dictionary mapping command triggers and aliases to their respective commands.
    /// </summary>
    protected readonly Dictionary<string, TCommand> Commands;

    protected CommandManager() {
        Commands = new Dictionary<string, TCommand>();
    }

    /// <summary>
    /// Get the command arguments from the given message. Each string between spaces will be considered as
    /// an argument. Arguments with spaces can be denoted by wrapping them in quotation marks (").
    /// </summary>
    /// <param name="message">The string message.</param>
    /// <returns>A string array containing the arguments.</returns>
    protected string[] GetArguments(string message) {
        var argList = new List<string>();

        var argRegex = new Regex("([^\"\\s]\\S*|\".*?\")");
        var matches = argRegex.Matches(message);

        foreach (var match in matches) {
            argList.Add(match.ToString().Replace("\"", ""));
        }

        return argList.ToArray();
    }

    internal void RegisterCommand(TCommand command) {
        if (Commands.ContainsKey(command.Trigger)) {
            throw new Exception(
                $"Could not register command: {command.Trigger}, another command under that trigger was already registered");
        }

        foreach (var alias in command.Aliases) {
            if (Commands.ContainsKey(alias)) {
                throw new Exception(
                    $"Could not register command alias: {alias} for command: {command.Trigger}, the alias was already registered");
            }
        }

        Commands[command.Trigger] = command;

        foreach (var alias in command.Aliases) {
            Commands[alias] = command;
        }
    }
}
