using System.Security.Cryptography;
using System.Text.Json;

namespace YaacidNext.Windows;

internal sealed class Settings
{
    public string Host {get;set;}="";
    public int Port {get;set;}=5039;
    public string User {get;set;}="";
    public string Secret {get;set;}="";
    public bool Tls {get;set;}=true;
    public bool PlaintextApproved {get;set;}
    public string Did {get;set;}="";
    public string Extension {get;set;}="";
    public bool Internal {get;set;}
    public bool AutoConnect {get;set;}
    public bool AutoStart {get;set;}
    public bool Group {get;set;}
    public string Prefixes {get;set;}="";
    public string Sql {get;set;}="";
    public string Procedure {get;set;}="";
    public string Parameter {get;set;}="@Phone";
    public string IdColumn {get;set;}="Id";
    public string NameColumn {get;set;}="Name";
    public string ExtraNameColumn {get;set;}="";
    public string CountColumn {get;set;}="";
    public int OrganizationAbove {get;set;}=1;
    public string OrganizationIdColumn {get;set;}="";
    public string OrganizationNameColumn {get;set;}="";
    public string OrganizationArgs {get;set;}="";
    public string Exe {get;set;}="";
    public string Args {get;set;}="{id}";
    public bool AutoOpen {get;set;}
    private static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"YaacidNext","settings.dat");
    public static Settings Load()
    {
        if (!File.Exists(FilePath)) return new();
        var plain=ProtectedData.Unprotect(File.ReadAllBytes(FilePath),null,DataProtectionScope.CurrentUser);
        try { return JsonSerializer.Deserialize<Settings>(plain) ?? throw new InvalidDataException("Invalid settings."); }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }
    public void Save()
    {
        var plain=JsonSerializer.SerializeToUtf8Bytes(this);
        string temporary=FilePath+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllBytes(temporary,ProtectedData.Protect(plain,null,DataProtectionScope.CurrentUser));
            File.Move(temporary,FilePath,true);
        }
        finally { CryptographicOperations.ZeroMemory(plain); if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
