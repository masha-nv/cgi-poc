using System;
using System.Text.Json;
using DataBridge.Api.Models;
using Npgsql;

namespace DataBridge.Api.Services;

public interface ICopyService
{
    Task ProcessAsync(string messageBody, CancellationToken token);
}

public class CopyService : ICopyService
{
    private readonly IDbConnectionFactory _connectionFacotry;
    public CopyJob? job { get; set; }
    public CopyService(IDbConnectionFactory connectionFactory)
    {
        _connectionFacotry = connectionFactory;
    }
    public async Task ProcessAsync(string messageBody, CancellationToken token)
    {
        job = JsonSerializer.Deserialize<CopyJob>(messageBody);
        if (job == null)
        {
            throw new InvalidOperationException("Invalid job message.");
        }

        var sourceConnectionString = await _connectionFacotry.GetConnectionString(job.SourceEnvironment);
        var targetConnectionString = await _connectionFacotry.GetConnectionString(job.TargetEnvironment);

        Console.WriteLine($"Copying {job.SourceTable} from {job.SourceEnvironment} to {job.TargetEnvironment}");

        await using var sourceConn = new NpgsqlConnection(sourceConnectionString);
        await using var targetConn = new NpgsqlConnection(targetConnectionString);

        await sourceConn.OpenAsync(token);
        await targetConn.OpenAsync(token);


        var rows = await ReadRowsFromSourceTable(sourceConn, token);
        await InsertRowsToTargetTable(rows, targetConn, token);

        Console.WriteLine($"Read {rows.Count} rows from {job.SourceTable}");

        await Task.CompletedTask;
    }

    private async Task InsertRowsToTargetTable(
    List<Dictionary<string, object>> rows,
    NpgsqlConnection targetConn,
    CancellationToken token)
    {
        foreach (var row in rows)
        {
            var filtered = row
                .Where(kvp => kvp.Key.ToLower() != "id")
                .ToDictionary(k => k.Key, v => v.Value);

            var columnNames = string.Join(", ", filtered.Keys.Select(k => $"\"{k}\""));
            var paramNames = string.Join(", ", filtered.Keys.Select((k, idx) => $"@p{idx}"));
            var insertQuery = $"INSERT INTO \"{job!.TargetTable}\" ({columnNames}) VALUES ({paramNames})";

            await using var insertCmd = new NpgsqlCommand(insertQuery, targetConn);

            int paramIdx = 0;
            foreach (var value in filtered.Values)
            {
                insertCmd.Parameters.AddWithValue($"p{paramIdx}", value ?? DBNull.Value);
                paramIdx++;
            }

            await insertCmd.ExecuteNonQueryAsync(token);
        }
    }

    private async Task<List<Dictionary<string, object>>> ReadRowsFromSourceTable(NpgsqlConnection sourceConn, CancellationToken token)
    {
        var selectQuery = $"SELECT * FROM \"{job!.SourceTable}\"";
        await using var selectCmd = new NpgsqlCommand(selectQuery, sourceConn);
        await using var reader = await selectCmd.ExecuteReaderAsync(token);
        var rows = new List<Dictionary<string, object>>();

        while (await reader.ReadAsync(token))
        {
            var row = new Dictionary<string, object>();
            for (int i = 0; i < reader.FieldCount; i++)
            {
                row[reader.GetName(i)] = reader.GetValue(i);
            }
            rows.Add(row);
        }
        Console.WriteLine($"Read {rows.Count} rows from {job.SourceTable}");

        return rows;
    }
}
