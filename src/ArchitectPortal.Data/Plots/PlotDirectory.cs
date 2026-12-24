using System.Data.Common;
using ArchitectPortal.Domain.Abstractions;
using ArchitectPortal.Domain.Common;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;
using Oracle.ManagedDataAccess.Client;

namespace ArchitectPortal.Data.Plots;

public class PlotSourceOptions
{
    /// <summary>"SqlServer" or "Oracle": where the plot view is.</summary>
    public string Provider { get; set; } = "SqlServer";
    public string ConnectionString { get; set; } = "";
    public string ViewName { get; set; } = "VW_ARCH_PLOT_INFO";

    public bool IsOracle => Provider.Equals("Oracle", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Reads the plot view. The SQL is kept to what SQL Server and older Oracle releases both accept, and it only
/// ever selects. Oracle and SQL Server differ here in the connection type and the parameter prefix.
/// </summary>
public class PlotDirectory : IPlotDirectory
{
    private const int MaxRows = 25;
    private const string Columns =
        "PLOT_REF, PROJECT_ID, PROJECT_NAME, PLOT_NO, BLOCK, PLOT_SIZE, PLOT_AREA_SQFT, PLOT_CATEGORY, CUSTOMER_NAME, CNIC, CONTACT_NO";
    private readonly PlotSourceOptions _options;
    private readonly bool _oracle;

    public PlotDirectory(IOptions<PlotSourceOptions> options)
    {
        _options = options.Value;
        _oracle = _options.IsOracle;
        if (!_oracle && !_options.Provider.Equals("SqlServer", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("PlotSource:Provider must be SqlServer or Oracle.");
        }

        if (
            _options.ViewName.Length == 0
            || !_options.ViewName.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '$' or '#')
        )
        {
            throw new InvalidOperationException("PlotSource:ViewName is not a valid view name.");
        }

        if (_oracle)
        {
            CheckOracleConnection(_options.ConnectionString);
        }
    }

    private static void CheckOracleConnection(string connectionString)
    {
        const string example = "User Id=ARCH_PORTAL_RO;Password=...;Data Source=server:1521/service";
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                $"PlotSource:Provider is Oracle, but PlotSource:ConnectionString is empty. Fill in the Oracle connection, for example: {example}"
            );
        }

        try
        {
            using var connection = new OracleConnection(connectionString);
        }
        catch (ArgumentException ex)
        {
            throw new InvalidOperationException(
                $"PlotSource:ConnectionString is not a valid Oracle connection string. It should look like this: {example}",
                ex
            );
        }
    }

    public async Task<IReadOnlyList<PlotInfo>> SearchAsync(
        string? plotNo,
        string? block,
        string? cnic,
        CancellationToken ct = default
    )
    {
        var plotCode = PlotIdentity.Code(plotNo);
        var blockCode = PlotIdentity.Block(block);
        var cnicDigits = PlotIdentity.Cnic(cnic);
        var where = new List<string>();
        var values = new Dictionary<string, string>();
        void Match(string expression, string name, string value)
        {
            if (value.Length == 0)
            {
                return;
            }

            where.Add($"{expression} = {Prefix}{name}");
            values[name] = value;
        }
        Match("UPPER(LTRIM(RTRIM(PLOT_NO)))", "plotNo", plotCode);
        Match("REPLACE(REPLACE(CNIC, '-', ''), ' ', '')", "cnic", cnicDigits);
        if (where.Count == 0)
        {
            return [];
        }

        Match("UPPER(LTRIM(RTRIM(BLOCK)))", "block", blockCode);
        return await QueryAsync(string.Join(" AND ", where), values, ct);
    }

    public async Task<PlotInfo?> FindAsync(string plotRef, CancellationToken ct = default)
    {
        var values = new Dictionary<string, string> { ["plotRef"] = plotRef };
        var plots = await QueryAsync($"PLOT_REF = {Prefix}plotRef", values, ct);
        return plots.FirstOrDefault();
    }

    private char Prefix => _oracle ? ':' : '@';

    private async Task<IReadOnlyList<PlotInfo>> QueryAsync(
        string where,
        Dictionary<string, string> values,
        CancellationToken ct
    )
    {
        try
        {
            await using DbConnection connection = _oracle
                ? new OracleConnection(_options.ConnectionString)
                : new SqlConnection(_options.ConnectionString);
            await connection.OpenAsync(ct);
            await using var command = connection.CreateCommand();
            command.CommandText =
                $"SELECT {Columns} FROM {_options.ViewName} WHERE {where} ORDER BY PROJECT_NAME, BLOCK, PLOT_NO";
            command.CommandTimeout = 15;
            if (command is OracleCommand oracleCommand)
            {
                oracleCommand.BindByName = true;
            }

            foreach (var (name, value) in values)
            {
                var parameter = command.CreateParameter();
                parameter.ParameterName = name;
                parameter.Value = value;
                command.Parameters.Add(parameter);
            }

            var rows = new List<PlotInfo>();
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (rows.Count < MaxRows && await reader.ReadAsync(ct))
            {
                rows.Add(Read(reader));
            }

            command.Cancel();
            return rows;
        }
        catch (DbException ex)
        {
            throw new PlotDirectoryUnavailableException(ex);
        }
    }

    private static PlotInfo Read(DbDataReader reader)
    {
        string? Text(int i) =>
            reader.IsDBNull(i)
                ? null
                : Convert.ToString(reader.GetValue(i), System.Globalization.CultureInfo.InvariantCulture)!.Trim();
        return new PlotInfo(
            Text(0) ?? "",
            Text(1) ?? "",
            Text(2) ?? "",
            Text(3) ?? "",
            Text(4) ?? "",
            Text(5) ?? "",
            reader.IsDBNull(6) ? 0 : Convert.ToDecimal(reader.GetValue(6)),
            Text(7),
            Text(8) ?? "",
            Text(9) ?? "",
            Text(10)
        );
    }
}
