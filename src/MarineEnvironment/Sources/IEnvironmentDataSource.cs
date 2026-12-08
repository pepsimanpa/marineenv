using System;
using System.Collections.Generic;
using MarineEnvironment.Models;

namespace MarineEnvironment.Sources
{
    internal interface IEnvironmentDataSource : IDisposable
    {
        string Id { get; }
        EnvironmentType Type { get; }
        SourceStatus Status { get; }
        string? StatusMessage { get; }
        EnvironmentValue? Query(EnvironmentQuery query);
        GridResult QueryGrid(GridQuery query);
    }

    /// <summary>
    /// Optional capability implemented by sources that expose a vertical depth axis.
    /// Area SSP analysis uses the native source depth levels rather than inventing levels.
    /// </summary>
    internal interface IDepthAxisDataSource
    {
        IReadOnlyList<double> GetDepthLevels(DateTime? dateTime);
    }
}
