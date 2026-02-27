using System;

namespace DataBridge.Api.Models;

public class DbSecret
{
    public string host { get; set; } = default!;
    public int port { get; set; }
    public string dbname { get; set; } = default!;
    public string username { get; set; } = default!;
    public string password { get; set; } = default!;
}
