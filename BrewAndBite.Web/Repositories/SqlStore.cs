using System.Data;
using Microsoft.Data.SqlClient;

namespace BrewAndBite.Web.Repositories;

public sealed class SqlStore(IConfiguration configuration)
{
    public async Task<SqlConnection> Open()
    {
        var connection = new SqlConnection(configuration.GetConnectionString("Cafe") ??
            throw new InvalidOperationException("Configure ConnectionStrings:Cafe."));
        try
        {
            await connection.OpenAsync();
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    public async Task<T> Transaction<T>(Func<SqlConnection, SqlTransaction, Task<T>> work)
    {
        for(var attempt=0;;attempt++)
        {
            try
            {
                await using var connection=await Open();
                await using var transaction=connection.BeginTransaction(IsolationLevel.Serializable);
                var result=await work(connection,transaction);
                await transaction.CommitAsync();
                return result;
            }
            catch(SqlException ex) when(ex.Number==1205 && attempt<2)
            {
                // SQL Server has rolled back the deadlock victim.
                await Task.Delay(60*(attempt+1)+Random.Shared.Next(40));
            }
        }
    }
}

internal static class Sql
{
    public static SqlCommand Command(this SqlConnection connection, string query, SqlTransaction? transaction, params (string Name, object? Value)[] arguments)
    {
        var command = new SqlCommand(query, connection, transaction);
        foreach (var (name, value) in arguments)
        {
            if (value is null) command.Parameters.Add(name, SqlDbType.NVarChar).Value = DBNull.Value;
            else command.Parameters.AddWithValue(name, value);
        }
        return command;
    }

    public static async Task<int> Execute(this SqlConnection connection, string query, SqlTransaction? transaction = null, params (string Name, object? Value)[] arguments)
    {
        await using var command = connection.Command(query, transaction, arguments);
        return await command.ExecuteNonQueryAsync();
    }

    public static async Task<T> Scalar<T>(this SqlConnection connection, string query, SqlTransaction? transaction = null, params (string Name, object? Value)[] arguments)
    {
        await using var command = connection.Command(query, transaction, arguments);
        var value = await command.ExecuteScalarAsync();
        return value is null or DBNull ? default! : (T)value;
    }

    public static async Task<List<T>> Read<T>(this SqlConnection connection, string query, Func<SqlDataReader,T> project, SqlTransaction? transaction = null, params (string Name, object? Value)[] arguments)
    {
        await using var command = connection.Command(query, transaction, arguments);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<T>();
        while (await reader.ReadAsync()) rows.Add(project(reader));
        return rows;
    }

    public static async Task Audit(this SqlConnection connection, SqlTransaction transaction, int actor, string message) =>
        await connection.Execute("INSERT ActivityLogs(UserId,Action) VALUES(@actor,@message)", transaction, ("actor",actor), ("message",message));
}
