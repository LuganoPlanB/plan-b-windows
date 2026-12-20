using System.Collections.Generic;

namespace CairoDesktop.Application.Interfaces
{
    /// <summary>
    /// Optional explicit invocation aliases on command metadata. Aliases do not
    /// grant configurable exposure or change the command's canonical identifier.
    /// The service snapshots these alongside the identifier at Start.
    /// </summary>
    public interface ICairoCommandAliases
    {
        IReadOnlyCollection<string> Aliases { get; }
    }
}
