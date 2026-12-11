using System.Xml.Linq;
using Dapper;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.Data.SqlClient;

namespace CACI_Life.Features.Identity.Services;

/// <summary>
/// Persists ASP.NET Core Data Protection keys in CACI.DataProtectionKeys so all *.caci.life
/// applications share one SSO encryption key ring across SmarterASP subsites.
/// </summary>
public sealed class SqlDataProtectionXmlRepository : IXmlRepository
{
    private readonly string _connectionString;
    private volatile bool _tableEnsured;
    private readonly object _initLock = new();

    public SqlDataProtectionXmlRepository(string connectionString)
    {
        _connectionString = connectionString ?? throw new ArgumentNullException(nameof(connectionString));
    }

    public IReadOnlyCollection<XElement> GetAllElements()
    {
        EnsureTable();
        using var conn = new SqlConnection(_connectionString);
        var xmlRows = conn.Query<string>(
            "SELECT Xml FROM CACI.DataProtectionKeys ORDER BY Id ASC");

        var list = new List<XElement>();
        foreach (var xml in xmlRows)
        {
            if (!string.IsNullOrWhiteSpace(xml))
            {
                list.Add(XElement.Parse(xml));
            }
        }
        return list.AsReadOnly();
    }

    public void StoreElement(XElement element, string friendlyName)
    {
        ArgumentNullException.ThrowIfNull(element);
        EnsureTable();

        using var conn = new SqlConnection(_connectionString);
        conn.Execute(
            "INSERT INTO CACI.DataProtectionKeys (FriendlyName, Xml) VALUES (@FriendlyName, @Xml)",
            new
            {
                FriendlyName = string.IsNullOrWhiteSpace(friendlyName) ? Guid.NewGuid().ToString("N") : friendlyName,
                Xml = element.ToString(SaveOptions.DisableFormatting)
            });
    }

    private void EnsureTable()
    {
        if (_tableEnsured) return;

        lock (_initLock)
        {
            if (_tableEnsured) return;

            using var conn = new SqlConnection(_connectionString);
            conn.Execute(@"
                IF OBJECT_ID('CACI.DataProtectionKeys', 'U') IS NULL
                BEGIN
                    CREATE TABLE CACI.DataProtectionKeys (
                        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_CACI_DataProtectionKeys PRIMARY KEY,
                        FriendlyName NVARCHAR(200) NOT NULL,
                        Xml NVARCHAR(MAX) NOT NULL,
                        CreatedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_CACI_DataProtectionKeys_CreatedAtUtc DEFAULT SYSUTCDATETIME()
                    );
                END");

            _tableEnsured = true;
        }
    }
}
