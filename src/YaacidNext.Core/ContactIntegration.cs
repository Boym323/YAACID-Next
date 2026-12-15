using System.Diagnostics;
using System.Data.Common;
using System.Data;

namespace YaacidNext.Core;

public sealed record Contact(string Id,string Name);
public interface IContactLookup { Task<Contact?> FindAsync(string phone,CancellationToken ct); }
public sealed class EmptyLookup : IContactLookup
{
    public Task<Contact?> FindAsync(string phone,CancellationToken ct) => Task.FromResult<Contact?>(null);
}
public sealed class SqlLookup(Func<DbConnection> connectionFactory,string procedure,string phoneParameter,string idColumn,string nameColumn) : IContactLookup
{
    public async Task<Contact?> FindAsync(string phone,CancellationToken ct)
    {
        await using var connection=connectionFactory();
        await connection.OpenAsync(ct).ConfigureAwait(false);
        await using var command=connection.CreateCommand();
        command.CommandType=CommandType.StoredProcedure; command.CommandText=procedure; command.CommandTimeout=5;
        var parameter=command.CreateParameter(); parameter.ParameterName=phoneParameter; parameter.DbType=DbType.String;
        parameter.Size=64; parameter.Value=phone; command.Parameters.Add(parameter);
        await using var reader=await command.ExecuteReaderAsync(CommandBehavior.SingleRow,ct).ConfigureAwait(false);
        if (!await reader.ReadAsync(ct).ConfigureAwait(false)) return null;
        var id=Convert.ToString(reader[idColumn]); var name=Convert.ToString(reader[nameColumn]);
        return string.IsNullOrWhiteSpace(id)?null:new Contact(id,name??"");
    }
}
public sealed class ContactLauncher(string executable,string[] arguments)
{
    public void Open(Contact contact)
    {
        if (!Path.IsPathFullyQualified(executable) || !File.Exists(executable) ||
            contact.Id.Length==0 || contact.Id.Length>32 || !contact.Id.All(char.IsAsciiDigit))
            throw new InvalidOperationException("Invalid executable or contact identifier.");
        var start=new ProcessStartInfo(executable){UseShellExecute=false};
        foreach (string argument in arguments) start.ArgumentList.Add(argument.Replace("{id}",contact.Id,StringComparison.Ordinal));
        using var process=Process.Start(start);
    }
}
