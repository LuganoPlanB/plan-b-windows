using System.Collections.Generic;
using CairoDesktop.Application.Structs;

namespace CairoDesktop.Application.Interfaces
{
    public interface ICairoCommandInfo
    {
        /// <summary>
        /// Stable, ordinal, case-sensitive identifier (1-128 ASCII letters,
        /// digits, dots, underscores or hyphens). The service snapshots this at
        /// Start. Duplicate identifiers and conflicting aliases reject the
        /// whole registration. Labels and availability remain live.
        /// </summary>
        string Identifier { get; }

        /// <summary>
        /// Short description of the command. May be shown in configuration windows or tooltips.
        /// </summary>
        string Description { get; }

        /// <summary>
        /// Short label which will be the primary visual identification of the command.
        /// </summary>
        string Label { get; }

        /// <summary>
        /// Returns whether or not the command is available to be invoked.
        /// </summary>
        bool IsAvailable { get; }

        /// <summary>
        /// List of parameters that can be passed when invoking the command.
        /// </summary>
        IReadOnlyCollection<CairoCommandParameter> Parameters { get; }
    }
}
