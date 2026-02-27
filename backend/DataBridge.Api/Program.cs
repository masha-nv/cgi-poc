using Amazon.SQS;
using Amazon.Extensions.NETCore.Setup;
using DataBridge.Api.Services;
using DataBridge.Api.Models;
using System.Text.Json;
using Amazon.SecretsManager;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddAWSService<IAmazonSQS>();
builder.Services.AddScoped<ICopyService, CopyService>();
builder.Services.AddHostedService<SqsWorker>();
builder.Services.AddSingleton<IDbConnectionFactory, DbConnectionFactory>();
builder.Services.AddAWSService<IAmazonSecretsManager>();

builder.WebHost.ConfigureKestrel(options =>
{
    options.ListenAnyIP(80);
});

var app = builder.Build();


using (var scope = app.Services.CreateScope())
{
    var factory = scope.ServiceProvider.GetRequiredService<IDbConnectionFactory>();
    var connString = await factory.GetConnectionString("dev");

    await using var conn = new NpgsqlConnection(connString);
    await conn.OpenAsync();

    var cmd = new NpgsqlCommand(@"
        CREATE TABLE IF NOT EXISTS users (
            id SERIAL PRIMARY KEY,
            username VARCHAR(50) NOT NULL,
            email VARCHAR(100) NOT NULL
        );", conn);

    await cmd.ExecuteNonQueryAsync();
    var insertCmd = new NpgsqlCommand(@"INSERT INTO users (username, email)
        SELECT 'alice', 'alice@example.com'
        WHERE NOT EXISTS (
            SELECT 1 FROM users WHERE username = 'alice'
        )", conn);
    await insertCmd.ExecuteNonQueryAsync();
}

using (var scope = app.Services.CreateScope())
{
    var factory = scope.ServiceProvider.GetRequiredService<IDbConnectionFactory>();
    var connString = await factory.GetConnectionString("test");

    await using var conn = new NpgsqlConnection(connString);
    await conn.OpenAsync();

    var cmd = new NpgsqlCommand(@"
        CREATE TABLE IF NOT EXISTS users (
            id SERIAL PRIMARY KEY,
            username VARCHAR(50) NOT NULL,
            email VARCHAR(100) NOT NULL
        );", conn);

    await cmd.ExecuteNonQueryAsync();
    var insertCmd = new NpgsqlCommand(@"INSERT INTO users (username, email)
        SELECT 'john', 'john@example.com'
        WHERE NOT EXISTS (
            SELECT 1 FROM users WHERE username = 'john'
        )", conn);
    await insertCmd.ExecuteNonQueryAsync();
}

app.MapGet("/", () => Results.Ok("healthy"));

app.MapGet("/api/users", async (IDbConnectionFactory connectionFactory) =>
{
    var devConn = await connectionFactory.GetConnectionString("dev");
    var testConn = await connectionFactory.GetConnectionString("test");

    async Task<List<User>> GetUsers(string connString)
    {
        var users = new List<User>();

        await using var conn = new NpgsqlConnection(connString);
        await conn.OpenAsync();

        await using var cmd = new NpgsqlCommand(
            "SELECT id, username, email FROM users;",
            conn);

        await using var reader = await cmd.ExecuteReaderAsync();

        while (await reader.ReadAsync())
        {
            users.Add(new User
            {
                Id = reader.GetInt32(0),
                Username = reader.GetString(1),
                Email = reader.GetString(2)
            });
        }

        return users;
    }

    var devUsers = await GetUsers(devConn!);
    var testUsers = await GetUsers(testConn!);

    return Results.Ok(new
    {
        dev = devUsers,
        test = testUsers
    });
});

app.MapPost("/api/copy", async (
    IAmazonSQS sqs, IConfiguration config, CopyJob job
) =>
{
    var queUrl = Environment.GetEnvironmentVariable("COPY_QUEUE_URL");

    await sqs.SendMessageAsync(queUrl, JsonSerializer.Serialize(job));

    return Results.Accepted();
});


app.Run();