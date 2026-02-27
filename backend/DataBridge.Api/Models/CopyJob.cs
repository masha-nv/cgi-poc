using System;

namespace DataBridge.Api.Models;

public class CopyJob
{
    public string SourceEnvironment { get; set; } = default!;
    public string TargetEnvironment { get; set; } = default!;
    public string SourceTable { get; set; } = default!;
    public string TargetTable { get; set; } = default!;
}
