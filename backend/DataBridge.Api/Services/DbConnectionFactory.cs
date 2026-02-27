using System;
using System.Data;
using System.Text.Json;
using Amazon.SecretsManager;
using Amazon.SecretsManager.Model;
using DataBridge.Api.Models;

namespace DataBridge.Api.Services;

public interface IDbConnectionFactory
{
    Task<string> GetConnectionString(string environment);
}

public class DbConnectionFactory : IDbConnectionFactory
{
    private readonly IConfiguration _config;
    private readonly IAmazonSecretsManager _secretsManager;
    private readonly Dictionary<string, string> _cache = new();
    public DbConnectionFactory(IConfiguration config, IAmazonSecretsManager secretsManager)
    {
        _config = config;
        _secretsManager = secretsManager;
    }
    public async Task<string> GetConnectionString(string environment)
    {
        Console.WriteLine($"ENV PARAM: '{environment}'");

        var devArn = Environment.GetEnvironmentVariable("DEV_SECRET_ARN");
        var testArn = Environment.GetEnvironmentVariable("TEST_SECRET_ARN");

        Console.WriteLine($"DEV ARN: {devArn}");
        Console.WriteLine($"TEST ARN: {testArn}");
        environment = environment.ToLower();
        if (_cache.ContainsKey(environment))
        {
            return _cache[environment];
        }
        var secretArn = environment == "dev"
            ? Environment.GetEnvironmentVariable("DEV_SECRET_ARN")
            : Environment.GetEnvironmentVariable("TEST_SECRET_ARN");

        var secreResponse = await _secretsManager.GetSecretValueAsync(new GetSecretValueRequest
        {
            SecretId = secretArn
        });

        var secretJson = secreResponse.SecretString ?? throw new InvalidOperationException("Secret string is null.");

        var secret = JsonSerializer.Deserialize<DbSecret>(secretJson);

        var builder = new Npgsql.NpgsqlConnectionStringBuilder
        {
            Host = secret?.host,
            Port = 5432,
            Database = "postgres",
            Username = secret?.username,
            Password = secret?.password
        };

        var connectionString = builder.ConnectionString;

        _cache[environment] = connectionString;

        return connectionString;
    }
}
