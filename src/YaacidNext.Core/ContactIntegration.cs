using System.Diagnostics;
using System.Data.Common;
using System.Data;
using System.Globalization;

namespace YaacidNext.Core;

public enum ContactKind { Person, Organization }
public sealed record Contact(string Id,string Name,ContactKind Kind=ContactKind.Person);
public interface IContactLookup { Task<Contact?> FindAsync(string phone,CancellationToken ct); }
public sealed class EmptyLookup : IContactLookup
{
    public Task<Contact?> FindAsync(string phone,CancellationToken ct) => Task.FromResult<Contact?>(null);
}

public sealed class InMemoryContactLookup : IContactLookup
{
    private readonly Dictionary<string,Contact> contacts;
    public InMemoryContactLookup(IEnumerable<KeyValuePair<string,Contact>> contacts)
        => this.contacts=new(contacts,StringComparer.Ordinal);
    public Task<Contact?> FindAsync(string phone,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(contacts.GetValueOrDefault(phone));
    }
}

public sealed record ResultMapping(string IdColumn,string NameColumn,string ExtraNameColumn="",
    string CountColumn="",int OrganizationAbove=1,string OrganizationIdColumn="",string OrganizationNameColumn="")
{
    public bool HasOrganizationMapping => CountColumn.Length>0;
    public void Validate()
    {
        if(string.IsNullOrWhiteSpace(IdColumn)||string.IsNullOrWhiteSpace(NameColumn) ||
            (HasOrganizationMapping && (OrganizationAbove<0 || string.IsNullOrWhiteSpace(OrganizationIdColumn) || string.IsNullOrWhiteSpace(OrganizationNameColumn))))
            throw new ArgumentException("Incomplete result mapping.");
    }
    private static string Text(IDataRecord row,string column)
        => column.Length==0?"":Convert.ToString(row[column],CultureInfo.InvariantCulture)?.Trim()??"";
    public Contact? Map(IDataRecord row)
    {
        bool organization=false;
        if(HasOrganizationMapping)
        {
            if(!int.TryParse(Text(row,CountColumn),NumberStyles.Integer,CultureInfo.InvariantCulture,out int count)||count<0)
                throw new InvalidDataException("Invalid match count.");
            if(count==0) return null;
            organization=count>OrganizationAbove;
        }
        string id=Text(row,organization?OrganizationIdColumn:IdColumn);
        if(!long.TryParse(id,NumberStyles.None,CultureInfo.InvariantCulture,out long n)||n<=0) return null;
        string name=organization?Text(row,OrganizationNameColumn):string.Join(" ",new[]{Text(row,NameColumn),Text(row,ExtraNameColumn)}.Where(x=>x.Length>0));
        return new Contact(id,name,organization?ContactKind.Organization:ContactKind.Person);
    }
}

public sealed class SqlLookup : IContactLookup
{
    private readonly Func<DbConnection> connectionFactory;
    private readonly string procedure,phoneParameter;
    private readonly ResultMapping mapping;
    public SqlLookup(Func<DbConnection> connectionFactory,string procedure,string phoneParameter,ResultMapping mapping)
    {
        mapping.Validate();
        if(string.IsNullOrWhiteSpace(procedure)||string.IsNullOrWhiteSpace(phoneParameter)) throw new ArgumentException("Invalid lookup configuration.");
        this.connectionFactory=connectionFactory; this.procedure=procedure; this.phoneParameter=phoneParameter; this.mapping=mapping;
    }
    public async Task<Contact?> FindAsync(string phone,CancellationToken ct)
    {
        await using var connection=connectionFactory();
        await connection.OpenAsync(ct).ConfigureAwait(false);
        await using var command=connection.CreateCommand();
        command.CommandType=CommandType.StoredProcedure; command.CommandText=procedure; command.CommandTimeout=5;
        var parameter=command.CreateParameter(); parameter.ParameterName=phoneParameter; parameter.DbType=DbType.String;
        parameter.Size=64; parameter.Value=phone; command.Parameters.Add(parameter);
        await using var reader=await command.ExecuteReaderAsync(CommandBehavior.SingleRow,ct).ConfigureAwait(false);
        return await reader.ReadAsync(ct).ConfigureAwait(false)?mapping.Map(reader):null;
    }
}
public sealed class ContactLauncher(string executable,string[] arguments,string[]? organizationArguments=null)
{
    public ProcessStartInfo Prepare(Contact contact)
    {
        if (!Path.IsPathFullyQualified(executable) || !File.Exists(executable) ||
            contact.Id.Length==0 || contact.Id.Length>32 || !contact.Id.All(char.IsAsciiDigit))
            throw new InvalidOperationException("Invalid executable or contact identifier.");
        var selected=contact.Kind==ContactKind.Organization?organizationArguments:arguments;
        if(selected is null || selected.Length==0 || !selected.Any(a=>a.Contains("{id}",StringComparison.Ordinal)))
            throw new InvalidOperationException("No matching launch template.");
        var start=new ProcessStartInfo(executable){UseShellExecute=false};
        foreach (string argument in selected) start.ArgumentList.Add(argument.Replace("{id}",contact.Id,StringComparison.Ordinal));
        return start;
    }
    public void Open(Contact contact)
    {
        using var process=Process.Start(Prepare(contact));
    }
}
